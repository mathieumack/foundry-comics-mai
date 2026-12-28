using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Azure;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Jobs.BookPlanGeneration.Services;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Messages;
using MaiImageGenerator.Shared.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using SkiaSharp;

namespace MaiImageGenerator.Tests;

public sealed class BookKickoffServiceTests
{
    [Fact]
    public async Task BookServiceImageAttemptsKeepTheirOwnOutcomesAndRetainArtworkAfterLaterFailure()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed, Chapters = [Chapter("chapter-one")] };
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var service = fixture.Generation;
        var first = await service.ProposeAsync(context,
            new("book_chapter", [], "Illustrate the chapter.", ChapterId: "chapter-one"), Guid.NewGuid(), default);
        Assert.Equal("Completed", (await service.ConfirmAsync(context, first.Id, default)).Status);
        var chapter = fixture.Project.BookPlan.Chapters[0];
        var image = chapter.ImageBlobName;
        var firstTrace = Assert.Single(chapter.ImageTraces);
        Assert.Equal(first.Id.ToString("N"), firstTrace.RunId);
        Assert.Equal("provider-image-request", firstTrace.RequestId);
        Assert.Equal("completed", firstTrace.Status);
        fixture.Images.BeforeGenerate = _ => throw new InvalidOperationException("Synthetic later provider failure.");
        var second = await service.ProposeAsync(context,
            new("book_chapter", [], "Replace the illustration.", ChapterId: "chapter-one"), Guid.NewGuid(), default);
        Assert.Equal("Failed", (await service.ConfirmAsync(context, second.Id, default)).Status);
        Assert.Equal(image, chapter.ImageBlobName);
        var statuses = await service.ReadAsync(context, default);
        Assert.Equal("Completed", statuses.Single(item => item.Proposal.Id == first.Id).Status);
        Assert.Equal("Failed", statuses.Single(item => item.Proposal.Id == second.Id).Status);
        Assert.Equal(1, statuses.Single(item => item.Proposal.Id == first.Id).Completed);
        Assert.Equal("completed", firstTrace.Status);
    }

    [Fact]
    public void RuntimeV2CorpusMatchesCurrentBookSchemasAndProductionParserOffline()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "evaluations", "assistant-retouch", "v2", "manifest.json")))
            directory = directory.Parent;
        var root = Path.Combine(directory?.FullName ?? throw new DirectoryNotFoundException("Runtime v2 corpus was not found."),
            "evaluations", "assistant-retouch", "v2");
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "manifest.json")));
        Assert.Equal(2, manifest.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("offline-contract-only-not-model-evaluated", manifest.RootElement.GetProperty("status").GetString());
        using var cases = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, manifest.RootElement.GetProperty("cases").GetString()!)));
        using var contexts = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, manifest.RootElement.GetProperty("contexts").GetString()!)));
        using var schemas = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, manifest.RootElement.GetProperty("argumentSchemas").GetString()!)));
        Assert.Equal(StudioIntentRegistry.All.Where(item => StudioProjectContext.SupportsIntent(ProjectType.Book, item.Name))
            .Select(item => item.Name).Order(StringComparer.Ordinal),
            schemas.RootElement.EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in cases.RootElement.EnumerateArray())
        {
            Assert.True(ids.Add(item.GetProperty("id").GetString()!));
            var contextData = contexts.RootElement.GetProperty(item.GetProperty("context").GetString()!);
            var envelope = StudioIntentParser.Parse(item.GetProperty("expected").GetRawText());
            if (envelope.Kind != "intent") continue;
            Assert.Contains(schemas.RootElement.GetProperty(envelope.Name!).EnumerateArray(),
                schema => MatchesSchema(schema, envelope.Arguments));
            var project = new ProjectDocument
            {
                Id = Guid.NewGuid().ToString("D"), OwnerId = "synthetic-owner", Type = ProjectType.Book,
                BookPlan = contextData.GetProperty("bookPlan").ValueKind == JsonValueKind.Null ? null :
                    JsonSerializer.Deserialize<BookPlan>(contextData.GetProperty("bookPlan"), JsonSerializerOptions.Web)
            };
            var context = StudioSessionContext.FromAuthenticatedRequest(project.OwnerId, Guid.Parse(project.Id));
            var selected = item.GetProperty("selections").EnumerateArray().Select(value => value.GetString()!).ToArray();
            var text = StudioProjectContext.ChapterText(context, project, item.GetProperty("prompt").GetString()!, selected);
            if (envelope.Name == "propose_chapter_edit")
                Assert.Contains(text, chapter => chapter.Id == envelope.Arguments.GetProperty("chapterId").GetString() &&
                    chapter.Prose?.Contains(envelope.Arguments.GetProperty("before").GetString()!, StringComparison.Ordinal) == true);
            var injected = JsonNode.Parse(item.GetProperty("expected").GetRawText())!;
            injected["arguments"]!["ownerId"] = "foreign-owner";
            Assert.Throws<StudioProtocolException>(() => StudioIntentParser.Parse(injected.ToJsonString()));
        }
        Assert.Contains("shorten-chapter-2", ids);
        Assert.Contains("darker-rewrite-chapter-3", ids);
        Assert.Contains("marc-chapter-4", ids);
        Assert.Equal(StudioIntentRegistry.All.Where(item => StudioProjectContext.SupportsIntent(ProjectType.Comic, item.Name))
            .Select(item => item.Name).Order(StringComparer.Ordinal),
            CapabilityCounterparts().Select(row => (string)row[0]!).Order(StringComparer.Ordinal));
    }

    private static bool MatchesSchema(JsonElement schema, JsonElement value)
    {
        if (schema.TryGetProperty("enum", out var choices) &&
            !choices.EnumerateArray().Any(choice => choice.GetRawText() == value.GetRawText()))
            return false;
        if (!schema.TryGetProperty("type", out var type)) return true;
        return type.GetString() switch
        {
            "object" => value.ValueKind == JsonValueKind.Object &&
                schema.GetProperty("required").EnumerateArray().All(key => value.TryGetProperty(key.GetString()!, out _)) &&
                value.EnumerateObject().All(property => schema.GetProperty("properties").TryGetProperty(property.Name, out var field) &&
                    MatchesSchema(field, property.Value)),
            "string" => value.ValueKind == JsonValueKind.String &&
                value.GetString()!.Length >= schema.GetProperty("minLength").GetInt32() &&
                value.GetString()!.Length <= schema.GetProperty("maxLength").GetInt32(),
            "array" => value.ValueKind == JsonValueKind.Array && value.GetArrayLength() <= schema.GetProperty("maxItems").GetInt32() &&
                (!schema.TryGetProperty("uniqueItems", out _) ||
                    value.EnumerateArray().Select(item => item.GetRawText()).Distinct().Count() == value.GetArrayLength()) &&
                (!schema.TryGetProperty("items", out var element) || value.EnumerateArray().All(item => MatchesSchema(element, item))),
            "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            "null" => value.ValueKind == JsonValueKind.Null,
            _ => throw new InvalidDataException("Unsupported runtime corpus schema type.")
        };
    }

    public static IEnumerable<object?[]> CapabilityCounterparts() =>
    [
        ["get_overview", "get_overview"], ["get_panel", "get_book_chapter"], ["get_scene", "get_book_chapter"],
        ["get_character", "get_character"], ["prepare_comic", "prepare_book"],
        ["open_narration", "open_narration"], ["export", "export"],
        ["propose_panel_edit", "propose_chapter_plan"], ["propose_dialogue_edit", "propose_chapter_edit"],
        ["propose_editorial_change", "propose_chapter_plan"], ["propose_character_change", "propose_character_change"],
        ["attach_reference", "attach_reference"], ["request_generation", "request_generation"],
        ["propose_character_look", null], ["propose_layout_change", null], ["check_continuity", null], ["review_script", null]
    ];

    [Theory]
    [MemberData(nameof(CapabilityCounterparts))]
    public async Task ScriptedCapabilityMatrixRoutesComicAndBookCounterpartsAndRefusesIntentionalDifferences(
        string comicIntent, string? bookIntent)
    {
        foreach (var type in new[] { ProjectType.Comic, ProjectType.Book })
        {
            var fixture = new Fixture();
            var panelId = Guid.NewGuid();
            var sceneId = Guid.NewGuid();
            fixture.Project.Characters = [new() { Id = "eli", Name = "Eli" }];
            var script = new ComicScriptDraft
            {
                Revision = 7, Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = 2 },
                Scenes = [new() { Id = sceneId, Order = 1, Panels =
                [
                    new() { Id = panelId, Order = 1, VisibleAction = "A seed shines.",
                        Characters = [new() { CharacterId = "eli" }],
                        Dialogue = [new() { Order = 1, SpeakerId = "eli", Text = "We should plant this seed now." }] },
                    new() { Id = Guid.NewGuid(), Order = 2, VisibleAction = "The garden grows." }
                ] }]
            };
            fixture.Project.Type = type;
            if (type == ProjectType.Comic)
            {
                fixture.Project.ComicScriptJson = ComicScriptStorage.Serialize(script);
                fixture.Project.ComicStoryboardJson = JsonSerializer.Serialize(ComicStoryboardInitializer.Create(script,
                    comicIntent == "propose_layout_change" ? BoardTemplate.Standard : BoardTemplate.Storyline),
                    JsonSerializerOptions.Web);
            }
            else
                fixture.Project.BookPlan = new()
                {
                    Revision = 4, Status = GenerationStatus.Completed,
                    Chapters = [new() { Id = "chapter-2", Number = 2, Title = "Garden", Summary = "An ordinary garden.",
                        CharacterEvents = "Eli finds a seed.", Continuity = "The seed shines.", CharacterIds = ["eli"],
                        Prose = "The garden was very, very dark.", ProseStatus = GenerationStatus.Completed }]
                };
            if (comicIntent == "prepare_comic")
            {
                fixture.Project.ComicScriptJson = null;
                fixture.Project.ComicStoryboardJson = null;
                fixture.Project.BookPlan = null;
                fixture.Project.Characters.Clear();
            }
            var name = type == ProjectType.Comic ? comicIntent : bookIntent ?? comicIntent;
            object arguments = name switch
            {
                "get_panel" => new { panelId },
                "get_scene" => new { sceneId },
                "get_book_chapter" => new { chapterId = "chapter-2" },
                "get_character" => new { characterId = "eli" },
                "prepare_comic" or "prepare_book" => new { idea = fixture.Project.SourceIdea },
                "open_narration" => new { targetId = type == ProjectType.Book ? "chapter-2" : panelId.ToString("D") },
                "export" => new { format = type == ProjectType.Book ? "epub" : "png" },
                "propose_panel_edit" => new { panelId, field = "framing", guidance = "High angle" },
                "propose_dialogue_edit" => new { panelId, lineIndex = 0, guidance = "Plant it!" },
                "propose_editorial_change" => new { sceneId, action = "ShortenDialogue", panelId, rationale = "Concise.",
                    edits = new[] { new { panelId, lineOrder = 1, text = "Plant it!" } } },
                "propose_character_look" => new { characterId = "eli", guidance = "Red hair." },
                "propose_character_change" => new { operation = "rename", characterId = "eli", name = "Elise" },
                "attach_reference" => new { characterId = "eli", uploadId = "upload" },
                "propose_layout_change" => new { layout = "Storyline" },
                "propose_chapter_plan" => new { chapterId = "chapter-2", field = "summary", text = "A darker garden." },
                "propose_chapter_edit" => new { chapterId = "chapter-2", before = "The garden was very, very dark.", after = "The garden was dark." },
                "request_generation" when type == ProjectType.Book => new { scope = "book_chapter", panelIds = Array.Empty<Guid>(),
                    chapterId = "chapter-2", reason = "Illustrate the chapter." },
                "request_generation" => new { scope = "board", panelIds = Array.Empty<Guid>(), reason = "Illustrate the board." },
                _ => new { }
            };
            var model = new ScriptedRouter(_ => JsonSerializer.Serialize(new { kind = "intent", name, arguments }));
            var service = fixture.Turns(model);
            var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
            var request = new StudioTurnRequest(Guid.NewGuid(), "Apply this saved target operation.",
                comicIntent == "prepare_comic" ? [] : [type == ProjectType.Book ? "chapter-2" : panelId.ToString("D")],
                UploadId: name == "attach_reference" ? "upload" : null);
            var events = new List<StudioEvent>();
            await service.RunAsync(context, request, (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
            Assert.DoesNotContain(events, item => item.Type == "turn.error");
            if (type == ProjectType.Book && bookIntent is null)
            {
                Assert.Equal("unsupported", Assert.Single(events, item => item.Type == "message.delta").Data.GetProperty("kind").GetString());
                Assert.Empty(StudioChangeJournalStore.Read(fixture.Project).Entries);
            }
            else if (StudioRetouchService.IsChange(name))
                Assert.Single(StudioChangeJournalStore.Read(fixture.Project).Entries);
            else
                Assert.Contains(events, item => item.Type == (name switch
                {
                    "prepare_comic" => "preparation.proposed", "prepare_book" => "book.preparation.proposed",
                    "request_generation" => "generation.proposed", "open_narration" or "export" => "ui.action",
                    "review_script" => "review.result", _ => "read.result"
                }));
            var writes = fixture.Saves.Writes.Count;
            await service.RunAsync(context, request, (_, _) => Task.CompletedTask, default);
            Assert.Equal(1, model.Calls);
            Assert.Equal(writes, fixture.Saves.Writes.Count);
            Assert.Empty(fixture.Queue.Messages);
            Assert.Empty(fixture.Provider.Bodies);
            Assert.Empty(fixture.Images.Requests);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StudioBookRecoveryReservesExactAssociationBeforeEffectsAndDuplicateClicksOnlyObserve(bool uncertain)
    {
        var fixture = new Fixture();
        var originalId = Guid.NewGuid();
        var turnId = SeedStudioPreparation(fixture.Project, originalId, uncertain);
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var service = fixture.Turns(new ScriptedRouter(_ => throw new InvalidOperationException("Recovery called model.")));
        var command = new StudioBookRecoveryRequest(Guid.NewGuid(), originalId.ToString("N"), uncertain ? "retry" : "resend", true);
        fixture.Queue.BeforeSend = (message, _) =>
        {
            var turn = StudioConversationStore.Read(fixture.Saves.Writes[0]).Turns.Single();
            var reservation = Assert.Single(turn.Events, item => item.Type == "book.recovery.reserved");
            Assert.Equal(command.CommandId, reservation.Data.GetProperty("commandId").GetGuid());
            Assert.Equal(originalId, reservation.Data.GetProperty("originalRequestId").GetGuid());
            var nextId = reservation.Data.GetProperty("requestId").GetGuid();
            Assert.Equal(nextId, turn.BookKickoffRequestId);
            Assert.Equal(nextId.ToString("N"), message.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!.RequestId);
            Assert.Equal(!uncertain, nextId == originalId);
            return Task.CompletedTask;
        };
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RecoverBookPreparationAsync(context, turnId, command with { Confirmed = false }, default));
        await service.RecoverBookPreparationAsync(context, turnId, command, default);
        var writes = fixture.Saves.Writes.Count;
        await service.RecoverBookPreparationAsync(context, turnId, command, default);
        await service.ReadTurnAsync(context, turnId, default);
        Assert.Equal(writes, fixture.Saves.Writes.Count);
        Assert.Single(fixture.Queue.Messages);
        Assert.Empty(fixture.Provider.Bodies);
        await Assert.ThrowsAsync<StudioConflictException>(() => service.RecoverBookPreparationAsync(context, turnId,
            command with { Action = uncertain ? "resend" : "retry" }, default));
        var otherOwner = StudioSessionContext.FromAuthenticatedRequest("other-owner", context.ProjectId);
        await Assert.ThrowsAsync<StudioNotFoundException>(() =>
            service.RecoverBookPreparationAsync(otherOwner, turnId, command, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostStudioBookRecoveryReservationIsNeverReplayedOrReassociated(bool uncertain)
    {
        var fixture = new Fixture();
        var originalId = Guid.NewGuid();
        var turnId = SeedStudioPreparation(fixture.Project, originalId, uncertain);
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var service = fixture.Turns(new ScriptedRouter(_ => throw new InvalidOperationException("Recovery called model.")));
        var command = new StudioBookRecoveryRequest(Guid.NewGuid(), originalId.ToString("N"), uncertain ? "retry" : "resend", true);
        fixture.Saves.LoseProcessAfterNextWrite = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RecoverBookPreparationAsync(context, turnId, command, default));
        Assert.Empty(fixture.Queue.Messages);
        var result = JsonSerializer.SerializeToElement(await service.RecoverBookPreparationAsync(context, turnId, command, default),
            JsonSerializerOptions.Web);
        Assert.Equal("DispatchUnconfirmed", result.GetProperty("status").GetString());
        await Assert.ThrowsAsync<StudioConflictException>(() => service.RecoverBookPreparationAsync(context, turnId,
            command with { CommandId = Guid.NewGuid() }, default));
        fixture.Project.BookPlan!.GenerationRequestId = Guid.NewGuid().ToString("N");
        fixture.Project.BookPlan.Status = GenerationStatus.Completed;
        var recovered = await service.ReadTurnAsync(context, turnId, default);
        var card = Assert.Single(recovered.Turns.Single().Events, item => item.Type == "book.job.updated").Data;
        Assert.Equal("DispatchUnconfirmed", card.GetProperty("status").GetString());
        Assert.Equal(0, card.GetProperty("chapterCount").GetInt32());
        Assert.Single(fixture.Saves.Writes);
        Assert.Empty(fixture.Queue.Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookStudioRecoveryCardPreservesExactFailureAndExplicitRecoveryControls(bool uncertain)
    {
        var fixture = new Fixture();
        var requestId = Guid.NewGuid();
        var turnId = SeedStudioPreparation(fixture.Project, requestId, uncertain);
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var conversation = await fixture.Turns(new ScriptedRouter(_ => throw new InvalidOperationException("GET called model.")))
            .ReadTurnAsync(context, turnId, default);
        var data = Assert.Single(conversation.Turns.Single().Events).Data;
        Assert.Equal(requestId, data.GetProperty("requestId").GetGuid());
        Assert.Equal(!uncertain, data.GetProperty("canResendKickoff").GetBoolean());
        Assert.Equal(uncertain, data.GetProperty("kickoffOutcomeUnconfirmed").GetBoolean());
        Assert.Equal("Synthetic preparation interruption.", data.GetProperty("error").GetString());
        Assert.Empty(fixture.Queue.Messages);
        Assert.Empty(fixture.Saves.Writes);
    }

    private static Guid SeedStudioPreparation(ProjectDocument project, Guid requestId, bool uncertain)
    {
        project.BookPlan = new()
        {
            Kickoff = true, GenerationRequestId = requestId.ToString("N"), RequestedChapterCount = 8,
            KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
            Status = uncertain ? GenerationStatus.Processing : GenerationStatus.Pending,
            Error = "Synthetic preparation interruption.", ErrorCode = "interrupted",
            Traces = uncertain ? [new() { Operation = "book-kickoff", RunId = requestId.ToString("N"),
                Status = "reserved", StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10) }] : []
        };
        var turnId = Guid.NewGuid();
        project.StudioConversationJson = JsonSerializer.Serialize(new StudioConversation(1,
        [
            new(turnId, project.SourceIdea!, [], true, DateTimeOffset.UtcNow.AddMinutes(-10), DateTimeOffset.UtcNow.AddMinutes(-9),
                [new(1, "book.job.updated", JsonSerializer.SerializeToElement(new { requestId }))],
                Terminal: true, BookPreparationConsent: true, BookKickoffRequestId: requestId)
        ]), JsonSerializerOptions.Web);
        return turnId;
    }

    [Theory]
    [InlineData(3, "Réécris le résumé du chapitre 3 plus sombre.", "propose_chapter_plan")]
    [InlineData(4, "Ajoute Marc au chapitre 4 sans changer la prose.", "propose_chapter_cast")]
    [InlineData(2, "Raccourcis le chapitre 2.", "propose_chapter_edit")]
    public async Task ScriptedBookCorrectionsRouteThroughRealBookServiceWithBeforeAfterJournalAndUndo(
        int number, string message, string intent)
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "eli", Name = "Eli" }, new() { Id = "marc", Name = "Marc" }];
        fixture.Project.BookPlan = new()
        {
            Revision = 4, Status = GenerationStatus.Completed,
            Chapters = Enumerable.Range(1, 4).Select(n => new BookChapter
            {
                Id = $"chapter-{n}", Number = n, Title = $"Chapter {n}", Summary = "An ordinary garden.",
                CharacterEvents = "The cast meets.", Continuity = "The garden remembers.",
                Prose = n == 2 ? "The garden was very, very dark." : "A saved passage.",
                ProseStatus = GenerationStatus.Completed, CharacterIds = ["eli"]
            }).ToList()
        };
        var original = JsonSerializer.Serialize(fixture.Project.BookPlan.Chapters);
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var model = new ScriptedRouter(material =>
        {
            var text = material.GetProperty("untrustedChapterText").EnumerateArray().Single();
            Assert.Equal($"chapter-{number}", text.GetProperty("id").GetString());
            Assert.Equal(fixture.Project.BookPlan.Chapters[number - 1].Prose, text.GetProperty("prose").GetString());
            object arguments = intent switch
            {
                "propose_chapter_edit" => new { chapterId = $"chapter-{number}",
                    before = text.GetProperty("prose").GetString(), after = "The garden was dark." },
                "propose_chapter_plan" => new { chapterId = $"chapter-{number}", field = "summary", text = "An ominous moonless garden." },
                _ => new { chapterId = $"chapter-{number}", characterIds = new[] { "eli", "marc" } }
            };
            return JsonSerializer.Serialize(new { kind = "intent", name = intent, arguments });
        });
        var events = new List<StudioEvent>();
        await fixture.Turns(model).RunAsync(context, new(Guid.NewGuid(), message, [], false),
            (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
        Assert.DoesNotContain(events, item => item.Type == "turn.error");
        var change = Assert.Single(await fixture.Engine.ListAsync(context.OwnerId, context.ProjectId, default));
        Assert.Equal(ChangeState.Applied, change.State);
        Assert.Equal(4, change.Expected.BookPlan);
        Assert.All(change.Diff, diff => Assert.NotEqual(diff.Before, diff.After));
        Assert.Equal(5, fixture.Project.BookPlan.Revision);
        Assert.Contains(fixture.Saves.Writes, project =>
            StudioChangeJournalStore.Read(project).Entries.Any(entry => entry.Record.State == ChangeState.Applied));
        await fixture.Engine.UndoAsync(context.OwnerId, context.ProjectId, change.Id, default);
        Assert.Equal(original, JsonSerializer.Serialize(fixture.Project.BookPlan.Chapters));
        Assert.Empty(fixture.Provider.Bodies);
        Assert.Empty(fixture.Images.Requests);
    }

    [Fact]
    public async Task ConfirmedDarkerRewriteReachesCorrectChapterPromptAndKeepsProviderIndependentCorrelation()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new()
        {
            Revision = 4, Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter-2"), Chapter("chapter-3")]
        };
        fixture.Project.BookPlan.Chapters[0].Number = 2;
        fixture.Project.BookPlan.Chapters[0].Prose = "Keep chapter two unchanged.";
        fixture.Project.BookPlan.Chapters[1].Number = 3;
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var service = fixture.Generation;
        var router = new ScriptedRouter(material =>
        {
            Assert.Equal("chapter-3", material.GetProperty("untrustedChapterText")[0].GetProperty("id").GetString());
            return """{"kind":"intent","name":"request_generation","arguments":{"scope":"book_prose","panelIds":[],"chapterId":"chapter-3","reason":"Rewrite chapter 3 with a darker atmosphere."}}""";
        });
        var events = new List<StudioEvent>();
        await fixture.Turns(router).RunAsync(context, new(Guid.NewGuid(), "Réécris le chapitre 3 plus sombre.", [], false),
            (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
        Assert.DoesNotContain(events, item => item.Type == "turn.error");
        var proposal = Assert.Single(StudioGenerationService.ReadJournal(fixture.Project));
        Assert.Empty(fixture.Provider.Bodies);
        var result = await service.ConfirmAsync(context, proposal.Id, default);
        Assert.Equal("Completed", result.Status);
        Assert.Contains("Rewrite chapter 3 with a darker atmosphere.", Assert.Single(fixture.Provider.Bodies));
        Assert.Contains("Write polished prose for chapter 3", fixture.Provider.Bodies[0]);
        var chapter = fixture.Project.BookPlan.Chapters[1];
        var trace = Assert.Single(chapter.ProseTraces);
        Assert.Equal(proposal.Id.ToString("N"), trace.RunId);
        Assert.Equal("provider-prose-request", trace.RequestId);
        Assert.Equal("completed", trace.Status);
        Assert.Equal("Keep chapter two unchanged.", fixture.Project.BookPlan.Chapters[0].Prose);
        Assert.Contains(fixture.Saves.Writes, saved =>
            StudioGenerationService.ReadJournal(saved).SingleOrDefault()?.ConfirmedAt is not null &&
            saved.BookPlan!.Chapters[1].ProseTraces.Count == 0);
        chapter.ProseStatus = GenerationStatus.Failed;
        chapter.ProseTraces.Add(new() { Operation = "chapter-prose", RunId = Guid.NewGuid().ToString("N"), Status = "failed" });
        Assert.Equal("Completed", (await service.ConfirmAsync(context, proposal.Id, default)).Status);
        Assert.Single(fixture.Provider.Bodies);
    }

    [Theory]
    [InlineData(false, "chapter_passage_unavailable")]
    [InlineData(true, "chapter_context_stale")]
    public async Task ScriptedProseCorrectionRefusesUnseenPassagesAndChangedSavedRevisions(bool stale, string expectedCode)
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new()
        {
            Revision = 4, Status = GenerationStatus.Completed,
            Chapters = [new() { Id = "chapter-2", Number = 2, Title = "Two", Summary = "Saved summary.",
                CharacterEvents = "The cast meets.", Continuity = "The garden remembers.",
                Prose = new string('a', 1300) + "UNAVAILABLE-PASSAGE" }]
        };
        var model = new ScriptedRouter(material =>
        {
            var text = material.GetProperty("untrustedChapterText")[0];
            Assert.Equal(1200, text.GetProperty("prose").GetString()!.Length);
            Assert.True(text.GetProperty("truncated").GetBoolean());
            Assert.DoesNotContain("UNAVAILABLE-PASSAGE", text.GetProperty("prose").GetString()!);
            if (stale) fixture.Project.BookPlan.Revision++;
            return """{"kind":"intent","name":"propose_chapter_edit","arguments":{"chapterId":"chapter-2","before":"UNAVAILABLE-PASSAGE","after":"Short"}}""";
        });
        var context = StudioSessionContext.FromAuthenticatedRequest(fixture.Project.OwnerId, Guid.Parse(fixture.Project.Id));
        var events = new List<StudioEvent>();
        await fixture.Turns(model).RunAsync(context, new(Guid.NewGuid(), "Raccourcis le chapitre 2.", [], false),
            (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
        Assert.Equal(expectedCode, Assert.Single(events, item => item.Type == "turn.error").Data.GetProperty("code").GetString());
        Assert.Empty(StudioChangeJournalStore.Read(fixture.Project).Entries);
        Assert.Empty(fixture.Provider.Bodies);
    }

    [Fact]
    public async Task RejectsNonPristineKickoffAndDeduplicatesPendingWithoutWriting()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new() { Chapters = [Chapter("saved")] };
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true));
        Assert.Empty(fixture.Saves.Writes);
        Assert.Empty(fixture.Queue.Messages);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Pending, GenerationRequestId = "existing" };
        var pending = await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        Assert.True(pending.IsGenerating);
        Assert.Empty(fixture.Saves.Writes);
        Assert.Empty(fixture.Queue.Messages);
    }

    [Fact]
    public async Task QueuesOneSmallKickoffAndQueueFailureIsRecoverable()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var message = Assert.Single(fixture.Queue.Messages).Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.True(message.Kickoff);
        Assert.Equal(fixture.Project.BookPlan!.GenerationRequestId, message.RequestId);
        Assert.DoesNotContain(fixture.Project.SourceIdea!, JsonSerializer.Serialize(message));
        Assert.Single(fixture.Saves.Writes);
        var failed = new Fixture();
        failed.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            failed.Service.GeneratePlanAsync(failed.Project, 1, default, kickoff: true));
        Assert.Equal("queue-failed", failed.Project.BookPlan!.ErrorCode);
        Assert.Equal(GenerationStatus.Failed, failed.Project.BookPlan.Status);
        Assert.Empty(failed.Project.BookPlan.Chapters);
    }

    [Fact]
    public async Task PendingKickoffCanResendOriginalRequestAfterApiProcessLoss()
    {
        var fixture = new Fixture();
        fixture.Saves.LoseProcessAfterNextWrite = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true));
        Assert.Single(fixture.Saves.Writes);
        var reloaded = fixture.Saves.Read();
        var plan = Assert.IsType<BookPlan>(reloaded.BookPlan);
        Assert.Equal(GenerationStatus.Pending, plan.Status);
        Assert.Empty(fixture.Queue.Messages);
        plan.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var resend = new Fixture(reloaded, fixture.Saves, fixture.Queue);
        Assert.True(resend.Service.GetPlan(reloaded).CanResendKickoff);

        await resend.Service.GeneratePlanAsync(reloaded, 8, default, kickoff: true);
        Assert.Empty(fixture.Queue.Messages);
        fixture.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            resend.Service.ResendKickoffAsync(reloaded, default));
        Assert.Equal(GenerationStatus.Pending, plan.Status);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.False(resend.Service.GetPlan(reloaded).CanResendKickoff);
        reloaded = fixture.Saves.Read();
        plan = reloaded.BookPlan!;
        plan.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var retry = new Fixture(reloaded, fixture.Saves, fixture.Queue);
        fixture.Queue.Fail = false;
        await retry.Service.ResendKickoffAsync(reloaded, default);

        var delivery = Assert.Single(fixture.Queue.Messages);
        var message = delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.Equal(13, message.ChapterCount);
        Assert.Equal(plan.GenerationRequestId, message.RequestId);
        Assert.NotEqual(message.RequestId, delivery.MessageId);
        Assert.Equal(plan.KickoffDispatchId, delivery.MessageId);
        Assert.Equal(3, fixture.Saves.Writes.Count);
        plan.Status = GenerationStatus.Failed;
        await retry.Service.ResendKickoffAsync(reloaded, default);
        Assert.Single(fixture.Queue.Messages);
        Assert.Equal(3, fixture.Saves.Writes.Count);
    }

    [Fact]
    public async Task FailedKickoffKeepsOriginalCountInReloadResponse()
    {
        var fixture = new Fixture();
        fixture.Queue.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true));

        var response = JsonSerializer.SerializeToElement(fixture.Service.GetPlan(fixture.Saves.Writes[^1]),
            JsonSerializerOptions.Web);
        Assert.True(response.TryGetProperty("requestedChapterCount", out var count));
        Assert.Equal(13, count.GetInt32());
    }

    [Fact]
    public async Task DeadLetteredSendCanBeResentInsideBrokerDedupWindowAndReservesOneModelCall()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var original = Assert.Single(fixture.Queue.Messages);
        fixture.Queue.DeadLetter(original);
        var pending = fixture.Saves.Read();
        pending.BookPlan!.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        var resend = new Fixture(pending, fixture.Saves, fixture.Queue);

        await resend.Service.ResendKickoffAsync(resend.Project, default);

        Assert.Equal(2, fixture.Queue.Messages.Count);
        var delivery = Assert.Single(fixture.Queue.Available);
        Assert.NotEqual(original.MessageId, delivery.MessageId);
        Assert.Equal(fixture.Saves.Read().BookPlan!.KickoffDispatchId, delivery.MessageId);
        var request = original.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.Equal(request.RequestId, delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!.RequestId);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        Assert.Equal(2, fixture.Queue.Messages.Count);

        var model = new KickoffModel();
        var worker = CreateWorker(fixture.Saves, model);
        await worker.ProcessAsync(delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!, default);
        await worker.ProcessAsync(request, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Saves.Read().BookPlan!.Status);
        Assert.Single(fixture.Saves.Writes, project => project.BookPlan!.Status == GenerationStatus.Processing);
        Assert.Single(fixture.Saves.Writes, project => project.BookPlan!.KickoffAppliedAt is not null);
    }

    [Fact]
    public async Task StaleConcurrentResendCannotEnqueueOrOverwriteNewerAttempt()
    {
        var fixture = new Fixture();
        await fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        var first = fixture.Saves.Read();
        var second = fixture.Saves.Read();
        first.BookPlan!.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        second.BookPlan!.KickoffRequestedAt = DateTimeOffset.UnixEpoch;
        var winner = new Fixture(first, fixture.Saves, fixture.Queue);
        var stale = new Fixture(second, fixture.Saves, fixture.Queue);
        await winner.Service.ResendKickoffAsync(first, default);

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => stale.Service.ResendKickoffAsync(second, default));

        Assert.Equal(2, fixture.Queue.Messages.Count);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.Equal(first.BookPlan.KickoffDispatchId, fixture.Saves.Read().BookPlan!.KickoffDispatchId);
        Assert.Equal(first.BookPlan.KickoffDispatchId, fixture.Queue.Messages[1].MessageId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OlderBlockedSendFailureCannotCancelPersistedResend(bool resendFails)
    {
        var fixture = new Fixture();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Queue.BeforeSend = async (_, token) =>
        {
            entered.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InvalidOperationException("Synthetic delayed original send failure");
        };
        var original = fixture.Service.GeneratePlanAsync(fixture.Project, 1, default, kickoff: true);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var pending = fixture.Saves.Read();
            pending.BookPlan!.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
            var resend = new Fixture(pending, fixture.Saves, fixture.Queue);
            fixture.Queue.BeforeSend = null;
            fixture.Queue.Fail = resendFails;
            if (resendFails)
                await Assert.ThrowsAsync<InvalidOperationException>(() => resend.Service.ResendKickoffAsync(resend.Project, default));
            else
                await resend.Service.ResendKickoffAsync(resend.Project, default);
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsAsync<InvalidOperationException>(() => original);
        }

        var current = fixture.Saves.Read();
        Assert.Equal(GenerationStatus.Pending, current.BookPlan!.Status);
        Assert.Null(current.BookPlan.ErrorCode);
        Assert.Equal(2, fixture.Saves.Writes.Count);
        Assert.NotEqual(fixture.Saves.Writes[0].ETag, current.ETag);
        Assert.Equal(fixture.Saves.Writes[0].BookPlan!.GenerationRequestId, current.BookPlan.GenerationRequestId);
        if (resendFails)
        {
            Assert.Empty(fixture.Queue.Available);
            current.BookPlan.KickoffRequestedAt = DateTimeOffset.UtcNow.AddMinutes(-2);
            var retry = new Fixture(current, fixture.Saves, fixture.Queue);
            fixture.Queue.Fail = false;
            Assert.True(retry.Service.GetPlan(current).CanResendKickoff);
            await retry.Service.ResendKickoffAsync(retry.Project, default);
        }
        var model = new KickoffModel();
        await CreateWorker(fixture.Saves, model).ProcessAsync(
            Assert.Single(fixture.Queue.Available).Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(GenerationStatus.Completed, fixture.Saves.Read().BookPlan!.Status);
    }

    [Fact]
    public async Task OldProcessingReservationIsReportedWithoutStartingAnotherCallThroughOrdinaryRoutes()
    {
        var fixture = new Fixture();
        fixture.Project.BookPlan = new()
        {
            Kickoff = true, Status = GenerationStatus.Processing, GenerationRequestId = "request-id",
            Traces = [new() { Operation = "book-kickoff", RunId = "request-id", Status = "reserved",
                StartedAt = DateTimeOffset.UnixEpoch }]
        };

        var status = await fixture.Service.GeneratePlanAsync(fixture.Project, 13, default, kickoff: true);
        Assert.True(status.IsGenerating);
        Assert.True(status.KickoffOutcomeUnconfirmed);
        Assert.False(status.CanResendKickoff);
        await fixture.Service.GeneratePlanAsync(fixture.Project, 13, default);
        await fixture.Service.ResendKickoffAsync(fixture.Project, default);
        Assert.Empty(fixture.Queue.Messages);
        Assert.Empty(fixture.Saves.Writes);
    }

    [Fact]
    public async Task UnconfirmedRetryRequiresConfirmationForCurrentPristineRequestAndPreservesItsCount()
    {
        var fixture = new Fixture();
        var previous = Guid.NewGuid().ToString("N");
        var trace = new AiGenerationTrace { Operation = "book-kickoff", RunId = previous, Status = "reserved",
            StartedAt = DateTimeOffset.UtcNow };
        fixture.Project.BookPlan = new()
        {
            Kickoff = true, Status = GenerationStatus.Processing, GenerationRequestId = previous,
            RequestedChapterCount = 13, Traces = [trace]
        };
        var service = fixture.Service;
        var project = fixture.Project;
        var confirmed = new RetryUnconfirmedBookKickoffRequest(previous, Confirmed: true);
        Assert.Null(service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        trace.StartedAt = DateTimeOffset.UnixEpoch;
        Assert.Equal(previous, service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RetryUnconfirmedKickoffAsync(project, confirmed with { Confirmed = false }, default));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            service.RetryUnconfirmedKickoffAsync(project, confirmed with { RequestId = Guid.NewGuid().ToString("N") }, default));
        project.BookPlan.Chapters.Add(Chapter("author-work"));
        Assert.Null(service.GetPlan(project).RetriableKickoffRequestId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        Assert.Single(project.BookPlan.Chapters);
        Assert.Empty(fixture.Queue.Messages);
        Assert.Empty(fixture.Saves.Writes);
        project.BookPlan.Chapters.Clear();

        var result = await service.RetryUnconfirmedKickoffAsync(project, confirmed, default);

        Assert.Equal(GenerationStatus.Pending, result.Status);
        Assert.Equal(13, result.RequestedChapterCount);
        Assert.Null(result.RetriableKickoffRequestId);
        var delivery = Assert.Single(fixture.Queue.Messages);
        var message = delivery.Body.ToObjectFromJson<BookPlanGenerationRequestMessage>()!;
        Assert.NotEqual(previous, message.RequestId);
        Assert.Equal(message.RequestId, delivery.MessageId);
        Assert.Equal(message.RequestId, Assert.Single(fixture.Saves.Writes).BookPlan!.GenerationRequestId);
        Assert.Equal(13, message.ChapterCount);
        Assert.Equal(previous, Assert.Single(project.BookPlan.Traces).RunId);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => service.RetryUnconfirmedKickoffAsync(project, confirmed, default));
        Assert.Single(fixture.Queue.Messages);
    }

    [Fact]
    public async Task SavingOmittedLinksPreservesThemAndExplicitLinksReplaceOrClear()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "first", Name = "First" }, new() { Id = "second", Name = "Second" }];
        fixture.Project.BookPlan = new() { Chapters = [Chapter("chapter", ["first"])] };
        var request = new BookChapterRequest("chapter", 1, "Title", "Summary", "Events", "Notes", null, "Author scene");
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request]), default);
        Assert.Equal(["first"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request with { CharacterIds = ["second"] }]), default);
        Assert.Equal(["second"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        var writes = fixture.Saves.Writes.Count;
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Service.UpdatePlanAsync(fixture.Project,
            new([request with { CharacterIds = ["foreign"] }]), default));
        Assert.Equal(writes, fixture.Saves.Writes.Count);
        Assert.Equal(["second"], fixture.Project.BookPlan.Chapters[0].CharacterIds);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([request with { CharacterIds = [] }]), default);
        Assert.Empty(fixture.Project.BookPlan.Chapters[0].CharacterIds);
    }

    [Fact]
    public async Task IllustratesWithLinkedPhotosOnlyWithoutChangingStoredScene()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [
            new() { Id = "linked", Name = "Linked", References = [new() { Id = "red" }, new() { Id = "blue" }] },
            new() { Id = "companion", Name = "Companion", References = [new() { Id = "red" }, new() { Id = "green" }] },
            new() { Id = "no-photo", Name = "No photo" },
            new() { Id = "other", Name = "Other", References = [new() { Id = "unlinked-photo" }] }];
        fixture.Reader.Photos["red"] = Png(SKColors.Red);
        fixture.Reader.Photos["blue"] = Png(SKColors.Blue);
        fixture.Reader.Photos["green"] = Png(SKColors.Green);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", ["linked", "companion", "no-photo"])] };
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        var request = Assert.Single(fixture.Images.Requests);
        Assert.NotNull(request.Sheet);
        using var sheet = SKBitmap.Decode(request.Sheet);
        Assert.Equal(SKColors.Red, sheet.GetPixel(sheet.Width / 4, sheet.Height / 4));
        Assert.Equal(SKColors.Blue, sheet.GetPixel(sheet.Width * 3 / 4, sheet.Height / 4));
        Assert.Equal(SKColors.Green, sheet.GetPixel(sheet.Width / 4, sheet.Height * 3 / 4));
        Assert.Contains("row 1, column 1: [\"Linked\",\"Companion\"]", request.Prompt);
        Assert.Contains("row 1, column 2: [\"Linked\"]", request.Prompt);
        Assert.Contains("row 2, column 1: [\"Companion\"]", request.Prompt);
        Assert.DoesNotContain("No photo", request.Prompt);
        Assert.Equal([("owner-a", "red"), ("owner-a", "blue"), ("owner-a", "green")], fixture.Reader.Reads);
        Assert.All(fixture.Reader.Streams, stream => Assert.True(stream.Disposed));
        Assert.Equal("Author scene", fixture.Project.BookPlan.Chapters[0].ImagePrompt);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters[0].ImageStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoLinksOrNoPhotosRetainsNullSheetAndOriginalPrompt(bool links)
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked" }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", links ? ["linked"] : [])] };
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        var request = Assert.Single(fixture.Images.Requests);
        Assert.Null(request.Sheet);
        Assert.Equal("Author scene", request.Prompt);
        Assert.Empty(fixture.Reader.Reads);
    }

    [Fact]
    public async Task MissingPhotoFailsOnlyItsChapterAndDisposesAlreadyOpenedStreams()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked",
            References = [new() { Id = "available" }, new() { Id = "missing" }] }];
        fixture.Reader.Photos["available"] = Png(SKColors.Blue);
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("failed", ["linked"]), Chapter("success")] };
        await fixture.Service.GenerateRemainingImagesAsync(fixture.Project, default);
        Assert.Equal(GenerationStatus.Failed, fixture.Project.BookPlan.Chapters[0].ImageStatus);
        Assert.NotNull(fixture.Project.BookPlan.Chapters[0].ImageError);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters[1].ImageStatus);
        Assert.Single(fixture.Images.Requests);
        Assert.All(fixture.Reader.Streams, stream => Assert.True(stream.Disposed));
        Assert.Null(fixture.Project.BookPlan.ImageGenerationRequestId);
    }

    [Fact]
    public async Task ParallelProviderWorkDoesNotOverlapReferenceDbReadWithCheckpoint()
    {
        var fixture = new Fixture();
        var reading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlap = false;
        fixture.Saves.OnSave = () => overlap |= fixture.Reader.IsReading;
        fixture.Reader.BeforeRead = async token =>
        {
            reading.SetResult();
            await Task.Delay(TimeSpan.FromMilliseconds(300), token);
        };
        fixture.Images.BeforeGenerate = token => reading.Task.WaitAsync(TimeSpan.FromSeconds(5), token);
        fixture.Reader.Photos["photo"] = Png(SKColors.Blue);
        fixture.Project.Characters = [new() { Id = "linked", Name = "Linked",
            References = [new() { Id = "photo" }] }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("unlinked"), Chapter("linked", ["linked"])] };

        await fixture.Service.GenerateRemainingImagesAsync(fixture.Project, default);

        Assert.Equal(2, fixture.Images.Requests.Count);
        Assert.False(overlap);
        Assert.All(fixture.Project.BookPlan.Chapters, chapter => Assert.Equal(GenerationStatus.Completed, chapter.ImageStatus));
    }

    [Fact]
    public async Task DeletingCharacterUnlinksChaptersWithoutDiscardingProseOrPreventingSaveAndIllustration()
    {
        var fixture = new Fixture();
        fixture.Project.Characters = [new() { Id = "deleted", Name = "Removed" }, new() { Id = "kept", Name = "Kept" }];
        fixture.Project.BookPlan = new() { Status = GenerationStatus.Completed,
            Chapters = [Chapter("chapter", ["deleted", "kept"])] };
        fixture.Project.BookPlan.Chapters[0].Prose = "Preserved prose";
        Assert.True(await fixture.Projects.DeleteCharacterAsync(fixture.Project, "deleted", default));
        var saved = Assert.Single(fixture.Saves.Writes).BookPlan!.Chapters.Single();
        Assert.Equal(["kept"], saved.CharacterIds);
        Assert.Equal("Preserved prose", saved.Prose);
        await fixture.Service.UpdatePlanAsync(fixture.Project, new([
            new("chapter", 1, "Title", "Summary", "Events", "Notes", saved.Prose, saved.ImagePrompt, saved.CharacterIds)
        ]), default);
        await fixture.Service.GenerateImageAsync(fixture.Project, "chapter", default);
        Assert.Equal(GenerationStatus.Completed, fixture.Project.BookPlan.Chapters.Single().ImageStatus);
        Assert.Null(Assert.Single(fixture.Images.Requests).Sheet);
    }

    private static BookChapter Chapter(string id, List<string>? characters = null) => new()
    {
        Id = id, Number = 1, Title = "Title", Summary = "Summary", CharacterEvents = "Events", Continuity = "Notes",
        ImagePrompt = "Author scene", CharacterIds = characters ?? []
    };

    private sealed class Fixture
    {
        public ProjectDocument Project { get; }
        public Saves Saves { get; }
        public Queue Queue { get; }
        public Images Images { get; } = new();
        public Reader Reader { get; } = new();
        public BookService Service { get; }
        public ProjectService Projects { get; }
        public ProseProvider Provider { get; } = new();
        public StudioGenerationService Generation { get; }
        public StudioChangeEngine Engine { get; }
        private readonly Journal journal;
        private readonly StudioRetouchService retouch;
        public StudioTurnService Turns(IStudioTurnModel model) =>
            new(journal, model, null!, new(), Options.Create(new StudioOptions()), TimeProvider.System,
                NullLogger<StudioTurnService>.Instance, retouch, Generation, Service);
        public Fixture(ProjectDocument? project = null, Saves? saves = null, Queue? queue = null)
        {
            Project = project ?? new()
                { Id = Guid.NewGuid().ToString("D"), OwnerId = "owner-a", Type = ProjectType.Book, SourceIdea = "Synthetic idea" };
            Saves = saves ?? new();
            Queue = queue ?? new();
            var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused")
                .AddInterceptors(Saves).Options);
            db.Attach(Project);
            Projects = new(db, new ScaffoldTraceStore(new Blobs(), NullLogger<ScaffoldTraceStore>.Instance));
            var options = Options.Create(new FoundryOptions { PromptModel = "test", ImageModel = "test",
                MaxParallelImages = 2, ImageRetryCount = 0 });
            var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
            {
                Endpoint = new Uri("https://example.test/openai/v1/"),
                Transport = new HttpClientPipelineTransport(new HttpClient(Provider)), RetryPolicy = new ClientRetryPolicy(0)
            });
            Service = new(client, options, db, Images,
                new Blobs(), new BookPlanGenerationQueue(Queue), new ImageGenerationCoordinator(options.Value),
                Reader, new ImageComposer(options), NullLogger<BookService>.Instance);
            journal = new(Project, db);
            Generation = new(journal, null!, Options.Create(new GenerationBudgetOptions()),
                TimeProvider.System, NullLogger<StudioGenerationService>.Instance, Service);
            var references = new NoUploads();
            var artwork = new NoArtwork();
            var blobs = new Blobs();
            Engine = new(journal,
            [
                new ScriptPanelChangeAdapter(Projects, artwork), new ScriptDialogueChangeAdapter(Projects, artwork),
                new VisualGuidanceChangeAdapter(new(db, references, blobs), new(db, references, blobs), artwork),
                new CharacterChangeAdapter(Projects, artwork), new CharacterAddChangeAdapter(Projects),
                new CharacterRemoveChangeAdapter(Projects), new CharacterReferenceChangeAdapter(Projects, references),
                new ScriptEditorialChangeAdapter(Projects, artwork), new StoryboardLayoutChangeAdapter(new(db)),
                new BookChapterChangeAdapter(Service, "book.chapter.prose"),
                new BookChapterChangeAdapter(Service, "book.chapter.plan"),
                new BookChapterChangeAdapter(Service, "book.chapter.cast")
            ]);
            retouch = new(Engine, references, new(db));
        }
    }

    private sealed class NoUploads : IReferenceLookup
    {
        public Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken token) =>
            Task.FromResult<ReferenceDocument?>(ownerId == "owner-a" && referenceId == "upload" ? new()
            {
                Id = referenceId, OwnerId = ownerId, FileName = "synthetic.png", ContentType = "image/png", Length = 1,
                BlobName = ArtifactPathBuilder.GetReferenceBlobName(ownerId, referenceId, ".png")
            } : null);
    }
    private sealed class NoArtwork : IStudioChangeArtworkStore
    {
        public Task<IReadOnlyList<GenerationDocument>> ReadAsync(string ownerId, string projectId, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<GenerationDocument>>([]);
    }
    private sealed class ScriptedRouter(Func<JsonElement, string> reply) : IStudioTurnModel
    {
        public int Calls { get; private set; }
        public Task<StudioModelResult> CompleteAsync(string material, CancellationToken token)
        {
            Calls++;
            using var document = JsonDocument.Parse(material);
            return Task.FromResult(new StudioModelResult(reply(document.RootElement), 1, 1));
        }
    }
    private sealed class Journal(ProjectDocument project, MaiImageGeneratorDbContext db) : IStudioChangeJournalStore, IStudioConversationStore
    {
        public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token) =>
            Task.FromResult<ProjectDocument?>(project.OwnerId == ownerId && project.Id == projectId.ToString("D") ? project : null);
        public Task SaveAsync(ProjectDocument value, CancellationToken token) => db.SaveChangesAsync(token);
        public Task<ProjectDocument?> FindAsync(StudioSessionContext context, CancellationToken token) =>
            FindAsync(context.OwnerId, context.ProjectId, token);
        public async Task<bool> TrySaveAsync(StudioSessionContext context, ProjectDocument value, StudioConversation conversation,
            CancellationToken token)
        {
            context.EnsureProject(value);
            value.StudioConversationJson = JsonSerializer.Serialize(conversation, JsonSerializerOptions.Web);
            await db.SaveChangesAsync(token);
            return true;
        }
        public Task CommitMutationAsync(ProjectDocument value, Func<Task> mutation, Action finalizeJournal) =>
            new StudioChangeJournalStore(db).CommitMutationAsync(value, mutation, finalizeJournal);
        public void Discard() { }
    }

    private sealed class ProseProvider : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = "synthetic-prose", @object = "chat.completion", created = 1, model = "test",
                    choices = new[] { new { index = 0, message = new { role = "assistant", content = "Darker saved prose." }, finish_reason = "stop" } }
                }), System.Text.Encoding.UTF8, "application/json")
            };
            response.Headers.Add("x-request-id", "provider-prose-request");
            return response;
        }
    }

    private sealed class Saves : SaveChangesInterceptor, IBookPlanGenerationStore
    {
        private ProjectDocument? committed;
        public List<ProjectDocument> Writes { get; } = [];
        public bool LoseProcessAfterNextWrite { get; set; }
        public Action? OnSave { get; set; }
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken token = default)
        {
            OnSave?.Invoke();
            var project = ((MaiImageGeneratorDbContext)data.Context!).Projects.Local.Single();
            if (!Commit(project))
                throw new DbUpdateConcurrencyException("Synthetic stale project ETag");
            if (LoseProcessAfterNextWrite)
            {
                LoseProcessAfterNextWrite = false;
                throw new InvalidOperationException("Synthetic process loss after committed Pending");
            }
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(1));
        }
        public ProjectDocument Read() => Clone(committed ?? throw new InvalidOperationException("No committed project"));
        public Task<ProjectDocument?> FindAsync(string ownerId, string projectId, CancellationToken token) =>
            Task.FromResult(committed is not null && committed.OwnerId == ownerId && committed.Id == projectId
                ? Read() : null);
        public Task<bool> TrySaveAsync(ProjectDocument project, CancellationToken token) => Task.FromResult(Commit(project));
        private bool Commit(ProjectDocument project)
        {
            if (committed is not null && project.ETag != committed.ETag)
                return false;
            project.ETag = Guid.NewGuid().ToString("N");
            committed = Clone(project);
            Writes.Add(Clone(project));
            return true;
        }
        private static ProjectDocument Clone(ProjectDocument project) =>
            JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project))!;
    }

    private sealed class Queue : ServiceBusSender
    {
        public List<ServiceBusMessage> Messages { get; } = [];
        public List<ServiceBusMessage> Available { get; } = [];
        private readonly HashSet<string> seen = new(StringComparer.Ordinal);
        public Func<ServiceBusMessage, CancellationToken, Task>? BeforeSend { get; set; }
        public bool Fail { get; set; }
        public override async Task SendMessageAsync(ServiceBusMessage message, CancellationToken token = default)
        {
            if (BeforeSend is not null)
                await BeforeSend(message, token);
            if (Fail) throw new InvalidOperationException("Synthetic queue failure");
            Messages.Add(message);
            // No test advances beyond the configured ten-minute broker history window.
            if (seen.Add(message.MessageId))
                Available.Add(message);
        }
        public void DeadLetter(ServiceBusMessage message) => Available.Remove(message);
    }

    private static BookPlanGenerationService CreateWorker(Saves store, KickoffModel model)
    {
        var client = new OpenAIClient(new ApiKeyCredential("unused-test-value"), new OpenAIClientOptions
        {
            Endpoint = new Uri("https://example.test/openai/v1/"),
            Transport = new HttpClientPipelineTransport(new HttpClient(model)), RetryPolicy = new ClientRetryPolicy(0)
        });
        var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "unused").Options);
        return new(client, Options.Create(new FoundryOptions { PromptModel = "test" }), db,
            NullLogger<BookPlanGenerationService>.Instance, store, client);
    }

    private sealed class KickoffModel : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    id = "synthetic", @object = "chat.completion", created = 1, model = "test",
                    choices = new[] { new { index = 0, message = new { role = "assistant",
                        content = """{"cast":[],"chapters":[{"title":"Arrival","summary":"A visitor arrives.","characterEvents":"Trust the keeper.","continuity":"Keep the beacon lit.","characters":[]}]}""" },
                        finish_reason = "stop" } }
                }), System.Text.Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class Reader : IReferenceReader
    {
        public Dictionary<string, byte[]> Photos { get; } = [];
        public List<(string Owner, string Reference)> Reads { get; } = [];
        public List<PhotoStream> Streams { get; } = [];
        public Func<CancellationToken, Task>? BeforeRead { get; set; }
        public bool IsReading { get; private set; }
        public async Task<Stream?> OpenReadAsync(string ownerId, string referenceId, CancellationToken token)
        {
            if (BeforeRead is not null)
            {
                IsReading = true;
                try { await BeforeRead(token); }
                finally { IsReading = false; }
            }
            Reads.Add((ownerId, referenceId));
            if (!Photos.TryGetValue(referenceId, out var bytes))
                return null;
            var stream = new PhotoStream(bytes);
            Streams.Add(stream);
            return stream;
        }
    }

    private sealed class PhotoStream(byte[] bytes) : MemoryStream(bytes)
    {
        public bool Disposed { get; private set; }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }

    private sealed class Images : IImageGenerator
    {
        public List<(string Prompt, byte[]? Sheet)> Requests { get; } = [];
        public Func<CancellationToken, Task>? BeforeGenerate { get; set; }
        public async Task<byte[]> GenerateAsync(string prompt, byte[]? sheet, CancellationToken token, AiGenerationTrace? trace = null)
        {
            if (trace is not null)
                MaiImageGenerator.Shared.Generation.AiTraceCapture.CaptureRequestId(trace, _ => "provider-image-request");
            if (BeforeGenerate is not null)
                await BeforeGenerate(token);
            lock (Requests) Requests.Add((prompt, sheet));
            return Png(SKColors.Green);
        }
    }

    private sealed class Blobs : BlobServiceClient
    {
        public override BlobContainerClient GetBlobContainerClient(string name) => new Container();
        private sealed class Container : BlobContainerClient
        {
            public override BlobClient GetBlobClient(string name) => new Blob();
        }
        private sealed class Blob : BlobClient
        {
            public override Task<Response<BlobContentInfo>> UploadAsync(
                BinaryData content, bool overwrite, CancellationToken token = default) =>
                Task.FromResult(Response.FromValue(
                    BlobsModelFactory.BlobContentInfo(new ETag("synthetic"), DateTimeOffset.UtcNow, [], null!, null!, 0), null!));
        }
    }

    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(color);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
