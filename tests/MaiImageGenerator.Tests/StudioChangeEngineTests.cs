using System.Net;
using System.Text.Json;
using Azure.Storage.Blobs;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Contracts;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Generation;
using MaiImageGenerator.Shared.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MaiImageGenerator.Api.Configuration;

namespace MaiImageGenerator.Tests;

public sealed class StudioChangeEngineTests
{
    [Theory]
    [InlineData("""{"kind":"intent","name":"propose_character_change","arguments":{"operation":"add","name":"Pixel"}}""", "character.add")]
    [InlineData("""{"kind":"intent","name":"propose_character_change","arguments":{"operation":"rename","characterId":"eli","name":"Elise"}}""", "character.update")]
    [InlineData("""{"kind":"intent","name":"propose_character_change","arguments":{"operation":"remove","characterId":"eli"}}""", "character.remove")]
    [InlineData("""{"kind":"intent","name":"attach_reference","arguments":{"characterId":"eli","uploadId":"upload"}}""", "character.reference.add")]
    public async Task BookSharedRetouchUsesRealServicesAndPersistsGuardedUndo(string json, string kind)
    {
        var memory = new MemoryProject();
        memory.UseBook();
        memory.Edit(project => project.ComicScriptJson = null);
        await using var scope = memory.Open();
        var before = memory.Read();
        var context = StudioSessionContext.FromAuthenticatedRequest(MemoryProject.Owner, memory.Id);
        var envelope = StudioIntentParser.Parse(json);
        var change = await scope.Retouch.ProposeAsync(context, memory.Read(), envelope, Guid.NewGuid(), "upload", default);
        Assert.Equal(kind, change.Kind);
        Assert.Equal(before.BookPlan!.Revision, change.Expected.BookPlan);
        if (change.State == ChangeState.Proposed)
            change = await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(ChangeState.Applied, change.State);
        Assert.Equal(ChangeState.Applied, StudioChangeJournalStore.Read(memory.Read()).Entries.Single().Record.State);
        var applied = memory.Read();
        switch (kind)
        {
            case "character.add": Assert.Contains(applied.Characters, character => character.Name == "Pixel"); break;
            case "character.update": Assert.Equal("Elise", applied.Characters.Single(character => character.Id == "eli").Name); break;
            case "character.remove":
                Assert.DoesNotContain(applied.Characters, character => character.Id == "eli");
                Assert.All(applied.BookPlan!.Chapters, chapter => Assert.DoesNotContain("eli", chapter.CharacterIds));
                break;
            default: Assert.Single(applied.Characters.Single(character => character.Id == "eli").References); break;
        }
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(JsonSerializer.Serialize(before.Characters), JsonSerializer.Serialize(memory.Read().Characters));
        Assert.Equal(ChangeState.Undone, StudioChangeJournalStore.Read(memory.Read()).Entries.Single().Record.State);

        var next = await scope.Retouch.ProposeAsync(context, memory.Read(), envelope, Guid.NewGuid(), "upload", default);
        if (next.State == ChangeState.Proposed)
            next = await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, next.Id, default);
        memory.Edit(project => project.BookPlan!.Chapters[0].Summary = "A later independent author edit.");
        await Assert.ThrowsAsync<StudioChangeConflictException>(() =>
            scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, next.Id, default));
    }

    [Theory]
    [InlineData(160, 160, ChangeRisk.Light)]
    [InlineData(160, 161, ChangeRisk.Large)]
    [InlineData(161, 160, ChangeRisk.Large)]
    public async Task BookChapterProseRiskUsesExactPassageLengthBoundary(
        int beforeLength, int afterLength, ChangeRisk expectedRisk)
    {
        var memory = new MemoryProject();
        memory.UseBook();
        await using var scope = memory.Open();
        var project = memory.Read();
        var chapter = project.BookPlan!.Chapters.Single(item => item.Number == 3);
        var before = new string('a', beforeLength);
        var after = new string('b', afterLength);
        chapter.Prose = $"Opening. {before} Ending.";
        var adapter = scope.Adapters.Single(item => item.Kind == "book.chapter.prose");

        var change = await adapter.BuildAsync(project,
            new BookChapterProseUpdate(new(null, null, null, project.BookPlan.Revision), chapter.Id, before, after), default);

        Assert.Equal(expectedRisk, change.Risk);
        Assert.Equal(expectedRisk == ChangeRisk.Light ? ChangeDecision.ApplyWithUndo : ChangeDecision.AskAuthor,
            ChangePolicy.Decide(change));
    }

    [Fact]
    public async Task BookCorrectionExamplesApplyAndUndoAgainstTheExpectedPlanRevision()
    {
        var memory = new MemoryProject();
        memory.UseBook();
        await using var scope = memory.Open();
        var original = memory.Read().BookPlan!;
        var chapter3 = original.Chapters.Single(item => item.Number == 3);
        var oldProse = chapter3.Prose!;
        var proseChange = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new BookChapterProseUpdate(new(null, null, null, original.Revision), chapter3.Id,
                "The garden was very, very dark.", "The garden was dark."), default);
        Assert.Equal(ChangeRisk.Light, proseChange.Risk);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, proseChange.Id, default);
        Assert.Equal("The garden was dark.", memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter3.Id).Prose);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, proseChange.Id, default);
        Assert.Equal(oldProse, memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter3.Id).Prose);

        var current = memory.Read().BookPlan!;
        var planChange = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new BookChapterPlanUpdate(new(null, null, null, current.Revision), chapter3.Id,
                BookChapterPlanField.Summary, "The garden grows ominous beneath a bruised sky."), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, planChange.Id, default);
        Assert.Equal("The garden grows ominous beneath a bruised sky.",
            memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter3.Id).Summary);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, planChange.Id, default);
        Assert.Equal(chapter3.Summary, memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter3.Id).Summary);

        current = memory.Read().BookPlan!;
        var chapter4 = current.Chapters.Single(item => item.Number == 4);
        var castChange = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new BookChapterCastUpdate(new(null, null, null, current.Revision), chapter4.Id, ["eli", "marc"]), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, castChange.Id, default);
        Assert.Equal(["eli", "marc"], memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter4.Id).CharacterIds);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, castChange.Id, default);
        Assert.Equal(["eli"], memory.Read().BookPlan!.Chapters.Single(item => item.Id == chapter4.Id).CharacterIds);
    }

    public static IEnumerable<object[]> RetouchKinds() =>
        new[] { "character.add", "character.remove", "character.reference.add", "script.editorial", "storyboard.layout", "visual-guidance.create" }
            .Select(kind => new object[] { kind });

    [Theory]
    [MemberData(nameof(RetouchKinds))]
    public async Task RetouchKindsApplyAtomicallyAndHaveGuardedUndo(string kind)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request(kind), default);
        Assert.NotEmpty(change.Diff);
        Assert.Equal(ChangeState.Proposed, change.State);
        if (kind is "character.remove" or "storyboard.layout")
            Assert.Equal(ChangeDecision.AskAuthor, ChangePolicy.Decide(change));
        var applied = await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(ChangeState.Applied, applied.State);
        Assert.Equal(2, memory.Writes);
        var saved = memory.Read();
        switch (kind)
        {
            case "character.add": Assert.Equal("Pixel", saved.Characters[1].Name); break;
            case "character.remove":
                Assert.Empty(saved.Characters);
                Assert.Empty(ComicScriptStorage.Read(saved)!.Scenes[0].Panels[0].Characters);
                Assert.Empty(ComicScriptStorage.Read(saved)!.Scenes[0].Panels[0].Dialogue!);
                break;
            case "character.reference.add": Assert.Equal("upload", Assert.Single(saved.Characters[0].References).Id); break;
            case "script.editorial": Assert.Equal("Short", ComicScriptStorage.Read(saved)!.Scenes[0].Panels[0].Dialogue![0].Text); break;
            case "storyboard.layout": Assert.Equal(BoardTemplate.Storyline, ComicStoryboardService.Read(saved)!.Draft!.Template); break;
            case "visual-guidance.create": Assert.Equal("Red hair", Assert.Single(VisualBibleStorage.Read(saved).Entries).Guidance); break;
        }
        Assert.Equal(ChangeState.Undone, (await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        var restored = memory.Read();
        Assert.Equal("Eli", Assert.Single(restored.Characters).Name);
        Assert.Empty(restored.Characters[0].References);
        Assert.Equal("Original dialogue", ComicScriptStorage.Read(restored)!.Scenes[0].Panels[0].Dialogue![0].Text);
        Assert.Equal("left", ComicScriptStorage.Read(restored)!.Scenes[0].Panels[0].Characters[0].Position);
        Assert.Empty(VisualBibleStorage.Read(restored).Entries);
        Assert.Null(ComicStoryboardService.Read(restored)!.Draft);
        Assert.Equal(3, memory.Writes);
    }

    [Theory]
    [MemberData(nameof(RetouchKinds))]
    public async Task RetouchKindsRejectForeignOwnersStaleApplyAndExternalUndoChanges(string kind)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        await Assert.ThrowsAsync<StudioChangeNotFoundException>(() =>
            scope.Engine.ProposeAsync("foreign", memory.Id, memory.Request(kind), default));
        var stale = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request(kind), default);
        memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].VisibleAction = "External", 8));
        var before = memory.Read().ComicScriptJson;
        Assert.Equal(ChangeState.Stale, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, stale.Id, default)).State);
        Assert.Equal(before, memory.Read().ComicScriptJson);

        var request = memory.Request(kind) with { Expected = new(8, 0, 0, null) };
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, request, default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].Framing = "External framing"));
        await Assert.ThrowsAsync<StudioChangeConflictException>(() =>
            scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default));
    }

    [Theory]
    [InlineData("propose_panel_edit")]
    [InlineData("propose_dialogue_edit")]
    [InlineData("propose_editorial_change")]
    [InlineData("propose_character_look")]
    [InlineData("propose_character_look.outfit")]
    [InlineData("propose_character_look.expression")]
    [InlineData("propose_character_change")]
    [InlineData("attach_reference")]
    [InlineData("propose_layout_change")]
    [InlineData("check_continuity")]
    [InlineData("review_script")]
    public async Task ScriptedTurnsRouteRealAdaptersAndReplayWithoutAnotherModelCall(string intent)
    {
        var memory = new MemoryProject();
        if (intent.StartsWith("propose_character_look.", StringComparison.Ordinal))
            memory.Edit(project => project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 3,
                [new(Guid.NewGuid(), 1, VisualBibleKind.Character, "eli", null, "Old look", "Blue jacket", null, [])]), JsonSerializerOptions.Web));
        await using var scope = memory.Open();
        var context = StudioSessionContext.FromAuthenticatedRequest(MemoryProject.Owner, memory.Id);
        var scene = ComicScriptStorage.Read(memory.Read())!.Scenes[0].Id;
        var args = intent switch
        {
            "propose_panel_edit" => JsonSerializer.SerializeToElement(new { panelId = memory.PanelId, field = "framing", guidance = "High angle" }),
            "propose_dialogue_edit" => JsonSerializer.SerializeToElement(new { panelId = memory.PanelId, lineIndex = 0, guidance = "Short" }),
            "propose_editorial_change" => JsonSerializer.SerializeToElement(new { sceneId = scene, action = "ShortenDialogue",
                panelId = memory.PanelId, rationale = "Concise.", edits = new[] { new { panelId = memory.PanelId, lineOrder = 1, text = "Short" } } }),
            "propose_character_look" => JsonSerializer.SerializeToElement(new { characterId = "eli", guidance = "Red hair" }),
            "propose_character_look.outfit" => JsonSerializer.SerializeToElement(new { characterId = "eli", field = "outfit", guidance = "Red jacket" }),
            "propose_character_look.expression" => JsonSerializer.SerializeToElement(new { characterId = "eli", field = "expression", guidance = "Joyful" }),
            "propose_character_change" => JsonSerializer.SerializeToElement(new { operation = "remove", characterId = "eli" }),
            "attach_reference" => JsonSerializer.SerializeToElement(new { characterId = "eli", uploadId = "upload" }),
            "propose_layout_change" => JsonSerializer.SerializeToElement(new { layout = "Storyline" }),
            _ => JsonSerializer.SerializeToElement(new { })
        };
        var name = intent.Split('.')[0];
        var model = new ScriptedModel(JsonSerializer.Serialize(new { kind = "intent", name, arguments = args }));
        var service = scope.TurnService(model);
        var request = new StudioTurnRequest(Guid.NewGuid(), "Retouch", [memory.PanelId.ToString("D")],
            UploadId: intent == "attach_reference" ? "upload" : null);
        var events = new List<StudioEvent>();
        await service.RunAsync(context, request, (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
        Assert.Equal("turn.completed", events.Last().Type);
        var changes = await scope.Engine.ListAsync(MemoryProject.Owner, memory.Id, default);
        if (StudioRetouchService.IsChange(name))
        {
            var change = Assert.Single(changes);
            Assert.Equal(intent is "propose_character_change" or "propose_layout_change" ? ChangeState.Proposed : ChangeState.Applied, change.State);
            Assert.Equal(change.Id, events.Single(item => item.Type == "change.result").Data.GetProperty("changeId").GetGuid());
        }
        else Assert.Empty(changes);
        var writes = memory.Writes;
        await service.RunAsync(context, request, (_, _) => Task.CompletedTask, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(writes, memory.Writes);
    }

    [Theory]
    [InlineData(VisualGuidanceField.Outfit)]
    [InlineData(VisualGuidanceField.Expression)]
    public async Task AppearanceDetailChangesPreserveOtherFieldsAndHaveGuardedUndo(VisualGuidanceField field)
    {
        var memory = new MemoryProject();
        var entryId = Guid.NewGuid();
        memory.Edit(project => project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 3,
            [new(entryId, 1, VisualBibleKind.Character, "eli", null, "Old look", "Blue jacket", null, [])]), JsonSerializerOptions.Web));
        await using var scope = memory.Open();
        ChangeRequest Request(int script) => new VisualGuidanceUpdate(new(script, 3, 0, null), entryId, "New detail", "eli", field);
        await Assert.ThrowsAsync<StudioChangeNotFoundException>(() =>
            scope.Engine.ProposeAsync("foreign", memory.Id, Request(7), default));
        var stale = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, Request(7), default);
        memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].VisibleAction = "External", 8));
        Assert.Equal(ChangeState.Stale, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, stale.Id, default)).State);
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, Request(8), default);
        Assert.Equal(field.ToString(), Assert.Single(change.Diff).Field);
        Assert.Equal(0, change.Impact!.ImagesToRegenerate);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        var entry = Assert.Single(VisualBibleStorage.Read(memory.Read()).Entries);
        Assert.Equal("Old look", entry.Guidance);
        Assert.Equal(field == VisualGuidanceField.Outfit ? "New detail" : "Blue jacket", entry.Outfit);
        Assert.Equal(field == VisualGuidanceField.Expression ? "New detail" : null, entry.Expression);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        entry = Assert.Single(VisualBibleStorage.Read(memory.Read()).Entries);
        Assert.Equal(("Old look", "Blue jacket", null), (entry.Guidance, entry.Outfit, entry.Expression));
        var next = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            Request(8) with { Expected = new(8, 5, 0, null) }, default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, next.Id, default);
        memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].Framing = "External framing"));
        await Assert.ThrowsAsync<StudioChangeConflictException>(() =>
            scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, next.Id, default));
    }

    [Fact]
    public async Task ReadRecoveryFindsAnAppliedChangeAfterItsResultWasLostWithoutReapplying()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var id = Guid.NewGuid();
        var turnId = Guid.NewGuid();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default, id);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, id, default);
        memory.Edit(project => project.StudioConversationJson = JsonSerializer.Serialize(new StudioConversation(1,
            [new(turnId, "Edit", [], false, DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddMinutes(-1),
                [new(1, "change.reserved", JsonSerializer.SerializeToElement(new { changeId = id }))])])));
        var model = new ScriptedModel("{}");
        var before = memory.Writes;
        var conversation = await scope.TurnService(model).ReadAsync(
            StudioSessionContext.FromAuthenticatedRequest(MemoryProject.Owner, memory.Id), default);
        Assert.Contains(conversation.Turns[0].Events, item => item.Type == "change.result" &&
            item.Data.GetProperty("changeId").GetGuid() == change.Id);
        Assert.Equal(0, model.Calls);
        Assert.Equal(before, memory.Writes);
    }

    private sealed class ScriptedModel(string envelope) : IStudioTurnModel
    {
        public int Calls;
        public Task<StudioModelResult> CompleteAsync(string material, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new StudioModelResult(envelope, 1, 1));
        }
    }

    [Theory]
    [InlineData("link", "unknown")]
    [InlineData("link", "none")]
    [InlineData("link", "known")]
    [InlineData("link", "unrelated")]
    [InlineData("rename", "unknown")]
    [InlineData("rename", "none")]
    [InlineData("rename", "known")]
    [InlineData("rename", "unrelated")]
    public async Task ModelCharacterChangesUseArtworkImpactBeforeAutomaticApplication(string operation, string provenance)
    {
        var memory = new MemoryProject();
        if (provenance != "none") memory.Boards.Add(memory.CharacterArtwork(provenance));
        await using var scope = memory.Open();
        var originalScript = memory.Read().ComicScriptJson;
        var arguments = operation == "link"
            ? JsonSerializer.SerializeToElement(new { operation, characterId = "eli", panelId = memory.PanelId, linked = false })
            : JsonSerializer.SerializeToElement(new { operation, characterId = "eli", name = "Iris" });
        var model = new ScriptedModel(JsonSerializer.Serialize(new
        {
            kind = "intent", name = "propose_character_change", arguments
        }));
        var events = new List<StudioEvent>();
        await scope.TurnService(model).RunAsync(StudioSessionContext.FromAuthenticatedRequest(MemoryProject.Owner, memory.Id),
            new(Guid.NewGuid(), "Change the character"), (item, _) => { events.Add(item); return Task.CompletedTask; }, default);
        Assert.Equal("turn.completed", events.Last().Type);
        Assert.Equal(1, model.Calls);
        var change = Assert.Single(await scope.Engine.ListAsync(MemoryProject.Owner, memory.Id, default));
        var asksAuthor = provenance is "unknown" or "known";
        Assert.Equal(asksAuthor ? ChangeState.Proposed : ChangeState.Applied, change.State);
        Assert.Equal(provenance == "unknown" ? ChangeRisk.Large : ChangeRisk.Light, change.Risk);
        Assert.Equal(asksAuthor ? ChangeDecision.AskAuthor : ChangeDecision.ApplyWithUndo, ChangePolicy.Decide(change));
        if (provenance == "unknown") Assert.Null(change.Impact);
        else
        {
            Assert.NotNull(change.Impact);
            Assert.Equal(provenance == "known" ? 1 : 0, change.Impact.ImagesToRegenerate);
            Assert.Equal(provenance == "known" ? new[] { 1 } : [], change.Impact.OutdatedPanels);
        }
        if (asksAuthor)
        {
            Assert.Equal(originalScript, memory.Read().ComicScriptJson);
            Assert.Equal("Eli", memory.Read().Characters[0].Name);
            Assert.Equal(ChangeState.Applied,
                (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        }
        var applied = memory.Read();
        Assert.Equal(operation == "rename" ? "Iris" : "Eli", applied.Characters[0].Name);
        Assert.Equal(operation != "link", ComicScriptStorage.Read(applied)!.Scenes[0].Panels[0].Characters.Any());
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal("Eli", memory.Read().Characters[0].Name);
        Assert.Equal("left", ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].Characters[0].Position);
    }

    [Theory]
    [InlineData(ChangeRisk.Large, 0)]
    [InlineData(ChangeRisk.Paid, 0)]
    [InlineData(ChangeRisk.Destructive, 0)]
    [InlineData(ChangeRisk.Light, 1)]
    public async Task TurnOnlyAppliesWhenThePurePolicySaysApplyWithUndo(ChangeRisk risk, int images)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var adapters = scope.Adapters.Select(adapter => adapter.Kind == "script.panel.update"
            ? new RiskAdapter(adapter, risk, images) : adapter).ToArray();
        var engine = new StudioChangeEngine(scope.Store, adapters);
        var model = new ScriptedModel(JsonSerializer.Serialize(new
        {
            kind = "intent", name = "propose_panel_edit",
            arguments = new { panelId = memory.PanelId, field = "framing", guidance = "High angle" }
        }));
        await scope.TurnService(model, engine).RunAsync(StudioSessionContext.FromAuthenticatedRequest(MemoryProject.Owner, memory.Id),
            new(Guid.NewGuid(), "Edit"), (_, _) => Task.CompletedTask, default);
        var proposal = Assert.Single(await engine.ListAsync(MemoryProject.Owner, memory.Id, default));
        Assert.Equal(ChangeState.Proposed, proposal.State);
        Assert.Null(ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].Framing);
    }

    private sealed class RiskAdapter(IChangeAdapter inner, ChangeRisk risk, int images) : IChangeAdapter
    {
        public string Kind => inner.Kind;
        public async Task<ChangeRecord> BuildAsync(ProjectDocument project, ChangeRequest request, CancellationToken token) =>
            (await inner.BuildAsync(project, request, token)) with { Risk = risk, Impact = new([1], images) };
        public string Inverse(ChangeRecord record) => inner.Inverse(record);
        public string Version(ProjectDocument project, ChangeRecord record) => inner.Version(project, record);
        public string[] Dependencies(ProjectDocument project, ChangeRecord record) => inner.Dependencies(project, record);
        public Task ApplyAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
            throw new InvalidOperationException("The policy must not apply this proposal.");
        public Task UndoAsync(ProjectDocument project, ChangeRecord record, CancellationToken token) =>
            throw new InvalidOperationException("No applied change exists.");
    }

    [Theory]
    [InlineData("script.panel.update")]
    [InlineData("script.dialogue.update")]
    [InlineData("character.update")]
    public async Task RealAdaptersApplyOnceAndUndoOnlyTheirOwnFields(string kind)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var original = memory.Read();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request(kind), default);
        Assert.Equal(ChangeState.Proposed, change.State);
        Assert.Equal(original.ComicScriptJson, memory.Read().ComicScriptJson);
        Assert.Equal(original.Characters[0].Name, memory.Read().Characters[0].Name);
        var applied = await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(ChangeState.Applied, applied.State);
        Assert.NotNull(applied.InversePayload);
        Assert.Equal(JsonSerializer.Serialize(applied),
            JsonSerializer.Serialize(await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)));
        Assert.Equal(2, memory.Writes);
        var saved = ComicScriptStorage.Read(memory.Read())!;
        if (kind == "script.panel.update")
        {
            Assert.Equal("After", saved.Scenes[0].Panels[0].VisibleAction);
            Assert.Equal("Original dialogue", saved.Scenes[0].Panels[0].Dialogue![0].Text);
            Assert.Equal(8, saved.Revision);
        }
        if (kind == "script.dialogue.update")
        {
            Assert.Equal("After", saved.Scenes[0].Panels[0].Dialogue![0].Text);
            Assert.Equal("Before", saved.Scenes[0].Panels[0].VisibleAction);
            Assert.Equal(8, saved.Revision);
        }
        if (kind == "character.update")
            Assert.Equal("New name", memory.Read().Characters[0].Name);

        var undone = await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(ChangeState.Undone, undone.State);
        Assert.Equal(JsonSerializer.Serialize(undone),
            JsonSerializer.Serialize(await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default)));
        Assert.Equal("Before", ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].VisibleAction);
        Assert.Equal("Original dialogue", ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].Dialogue![0].Text);
        Assert.Equal("Eli", memory.Read().Characters[0].Name);
        Assert.Equal(3, memory.Writes);
        Assert.Equal(ChangeState.Undone, Assert.Single(await scope.Engine.ListAsync(MemoryProject.Owner, memory.Id, default)).State);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CharacterCastLinkIsAtomicAndRestoresPosition(bool linked)
    {
        var memory = new MemoryProject();
        if (linked)
            memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].Characters.Clear()));
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new CharacterUpdate(new(7, null, null, null), "eli", "Renamed", memory.PanelId, linked), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        var applied = memory.Read();
        Assert.Equal(linked, ComicScriptStorage.Read(applied)!.Scenes[0].Panels[0].Characters.Any());
        Assert.Equal("Renamed", applied.Characters[0].Name);
        Assert.Null(applied.ComicEditorialUndoJson);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        var panel = ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0];
        Assert.Equal(!linked, panel.Characters.Any());
        if (!linked)
            Assert.Equal("left", panel.Characters[0].Position);
        Assert.Equal("Eli", memory.Read().Characters[0].Name);
    }

    [Fact]
    public async Task BookRenameKeepsTheExistingExplicitApplyAndUndoBehavior()
    {
        var memory = new MemoryProject();
        memory.Edit(project => { project.Type = ProjectType.Book; project.ComicScriptJson = null; });
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
        Assert.Equal(ChangeRisk.Light, change.Risk);
        Assert.Null(change.Impact);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal("New name", memory.Read().Characters[0].Name);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal("Eli", memory.Read().Characters[0].Name);
    }

    [Fact]
    public async Task UnlinkUndoRestoresTheOriginalCastOrder()
    {
        var memory = new MemoryProject();
        memory.Edit(project =>
        {
            project.Characters.Add(new() { Id = "moss", Name = "Moss" });
            ComicScript(project, script => script.Scenes[0].Panels[0].Characters.Add(new() { CharacterId = "moss", Position = "right" }));
        });
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new CharacterUpdate(new(7, null, null, null), "eli", "Eli", memory.PanelId, false), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(new[] { "eli", "moss" }, ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].Characters.Select(link => link.CharacterId));
    }

    [Fact]
    public async Task StaleChangesOnlyPersistTheStaleJournalAndNeverAlterDomainData()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].VisibleAction = "Later author edit", 8));
        var before = memory.Read();
        Assert.Equal(ChangeState.Stale, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        Assert.Equal(before.ComicScriptJson, memory.Read().ComicScriptJson);
        Assert.Equal(before.ComicEditorialUndoJson, memory.Read().ComicEditorialUndoJson);
        await Assert.ThrowsAsync<StudioChangeConflictException>(() =>
            scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default));
        Assert.Equal(2, memory.Writes);
    }

    [Fact]
    public async Task CharacterWithNoNumericRevisionUsesItsCapturedTargetVersion()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
        memory.Edit(project => project.Characters[0].Name = "Later rename");
        Assert.Equal(ChangeState.Stale, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        Assert.Equal("Later rename", memory.Read().Characters[0].Name);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("external")]
    [InlineData("character")]
    [InlineData("visual")]
    public async Task UndoRefusesLaterTargetAndDependentEdits(string later)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var first = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, first.Id, default);
        if (later == "journal")
        {
            var second = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
                new ScriptDialogueUpdate(new(8, null, null, null), memory.PanelId, 0, "Later"), default);
            await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, second.Id, default);
        }
        if (later == "external")
            memory.Edit(project => ComicScript(project, script => script.Scenes[0].Panels[0].Framing = "Later framing", 9));
        if (later == "character")
        {
            var rename = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
            await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, rename.Id, default);
        }
        if (later == "visual")
            memory.Edit(project => project.VisualBibleJson = JsonSerializer.Serialize(
                new VisualBible(1, 1, [new(Guid.NewGuid(), 1, VisualBibleKind.Character, "eli", null, "New look", null, null, [])]), JsonSerializerOptions.Web));
        var before = JsonSerializer.Serialize(memory.Read());
        await Assert.ThrowsAsync<StudioChangeConflictException>(() => scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, first.Id, default));
        Assert.Equal(before, JsonSerializer.Serialize(memory.Read()));
    }

    [Fact]
    public async Task UndoPreservesAnUnrelatedLaterPanelEdit()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var first = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, first.Id, default);
        var otherId = ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[1].Id;
        var second = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new ScriptPanelUpdate(new(8, null, null, null), otherId, PanelTextField.VisibleAction, "Unrelated"), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, second.Id, default);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, first.Id, default);
        var script = ComicScriptStorage.Read(memory.Read())!;
        Assert.Equal("Before", script.Scenes[0].Panels[0].VisibleAction);
        Assert.Equal("Unrelated", script.Scenes[0].Panels[1].VisibleAction);
        Assert.Equal(10, script.Revision);
    }

    [Fact]
    public async Task FailedAdapterSaveKeepsProposalAndRetryCanApply()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        var before = JsonSerializer.Serialize(memory.Read());
        memory.FailNext = new IOException("Synthetic storage failure");
        await Assert.ThrowsAsync<IOException>(() => scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default));
        Assert.Equal(before, JsonSerializer.Serialize(memory.Read()));
        Assert.Equal(ChangeState.Applied, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        Assert.Equal(2, memory.Writes);
    }

    [Fact]
    public async Task FailedUndoSaveLeavesTheAppliedJournalAndDomainIntact()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        var before = JsonSerializer.Serialize(memory.Read());
        memory.FailNext = new DbUpdateConcurrencyException("Synthetic concurrent undo");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default));
        Assert.Equal(before, JsonSerializer.Serialize(memory.Read()));
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(3, memory.Writes);
    }

    [Fact]
    public async Task ConcurrentApplyUsesTheProjectETagAndCommitsOnlyOnce()
    {
        var memory = new MemoryProject();
        await using var first = memory.Open();
        var change = await first.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        await using var second = memory.Open();
        memory.ApplyGate = new(2);
        var results = await Task.WhenAll(
            first.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default),
            second.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default));
        Assert.All(results, record => Assert.Equal(ChangeState.Applied, record.State));
        Assert.Equal(2, memory.Writes);
        Assert.Equal(8, ComicScriptStorage.Read(memory.Read())!.Revision);
    }

    [Fact]
    public async Task ETagConflictWithAnExternalWinnerMarksProposalStaleWithoutOverwriting()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        memory.BeforeNextSave = () => memory.Edit(project =>
            ComicScript(project, script => script.Scenes[0].Panels[0].VisibleAction = "Concurrent winner", 8));
        Assert.Equal(ChangeState.Stale, (await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default)).State);
        Assert.Equal("Concurrent winner", ComicScriptStorage.Read(memory.Read())!.Scenes[0].Panels[0].VisibleAction);
    }

    [Fact]
    public async Task RejectIsIdempotentAndDoesNotMutateTheProject()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
        var rejected = await scope.Engine.RejectAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal(ChangeState.Rejected, rejected.State);
        Assert.Equal(JsonSerializer.Serialize(rejected),
            JsonSerializer.Serialize(await scope.Engine.RejectAsync(MemoryProject.Owner, memory.Id, change.Id, default)));
        await Assert.ThrowsAsync<StudioChangeConflictException>(() => scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default));
        Assert.Equal("Eli", memory.Read().Characters[0].Name);
        Assert.Equal(2, memory.Writes);
    }

    [Fact]
    public async Task JournalCapacityRefusesNewProposalsWithoutEvictingHistory()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        for (var index = 0; index < StudioChangeJournalStore.MaxEntries; index++)
            await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
        var before = memory.Read().StudioChangeJournalJson;
        await Assert.ThrowsAsync<StudioChangeConflictException>(() =>
            scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default));
        Assert.Equal(before, memory.Read().StudioChangeJournalJson);
        Assert.Equal(StudioChangeJournalStore.MaxEntries, (await scope.Engine.ListAsync(MemoryProject.Owner, memory.Id, default)).Count);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("known")]
    [InlineData("unknown")]
    [InlineData("many")]
    public async Task VisualGuidanceUsesRealImpactAndSaveWithoutGenerating(string provenance)
    {
        var memory = new MemoryProject();
        var entryId = Guid.NewGuid();
        memory.Edit(project => project.VisualBibleJson = JsonSerializer.Serialize(new VisualBible(1, 3,
            [new(entryId, 1, VisualBibleKind.Character, "eli", null, "Old look", null, null, [])]), JsonSerializerOptions.Web));
        if (provenance != "none")
        {
            var board = new GenerationDocument
            {
                Id = Guid.NewGuid().ToString("D"), OwnerId = MemoryProject.Owner, ProjectId = memory.Id.ToString("D"),
                Panels = [new() { Number = 1 }]
            };
            if (provenance == "known")
                board.InputSnapshot = new()
                {
                    Version = 3, RunId = board.Id,
                    Panels = [new() { Number = 1, VisualEntryIds = [entryId.ToString("D")] }],
                    VisualBible = new() { Revision = 3, Entries = [new()
                    {
                        Id = entryId.ToString("D"), Version = 1, Kind = VisualBibleKind.Character,
                        CharacterId = "eli", Name = "Eli", Guidance = "Old look"
                    }] }
                };
            memory.Boards.AddRange(Enumerable.Repeat(board, provenance == "many" ? 26 : 1));
        }
        await using var scope = memory.Open();
        var beforeScript = memory.Read().ComicScriptJson;
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new VisualGuidanceUpdate(new(null, 3, null, null), entryId, "New look"), default);
        Assert.Equal("Old look", VisualBibleStorage.Read(memory.Read()).Entries[0].Guidance);
        if (provenance is "unknown" or "many")
        {
            Assert.Equal(ChangeRisk.Large, change.Risk);
            Assert.Null(change.Impact);
        }
        else
        {
            Assert.Equal(ChangeRisk.Light, change.Risk);
            Assert.Equal(provenance == "known" ? 1 : 0, change.Impact!.ImagesToRegenerate);
            Assert.Equal(provenance == "known" ? new[] { 1 } : [], change.Impact.OutdatedPanels);
        }
        Assert.Equal(provenance == "none" ? ChangeDecision.ApplyWithUndo : ChangeDecision.AskAuthor, ChangePolicy.Decide(change));
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        var bible = VisualBibleStorage.Read(memory.Read());
        Assert.Equal((4, 2, "New look"), (bible.Revision, bible.Entries[0].Version, bible.Entries[0].Guidance));
        Assert.Equal(beforeScript, memory.Read().ComicScriptJson);
        await scope.Engine.UndoAsync(MemoryProject.Owner, memory.Id, change.Id, default);
        Assert.Equal("Old look", VisualBibleStorage.Read(memory.Read()).Entries[0].Guidance);
        Assert.Equal(5, VisualBibleStorage.Read(memory.Read()).Revision);
        Assert.Equal(3, memory.Writes);
    }

    [Theory]
    [InlineData("text")]
    [InlineData("name")]
    [InlineData("revision")]
    [InlineData("line")]
    [InlineData("target")]
    [InlineData("noop")]
    public async Task InvalidRequestsCannotPersistAnyChange(string fault)
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        ChangeRequest request = fault switch
        {
            "text" => new ScriptPanelUpdate(new(7, null, null, null), memory.PanelId, PanelTextField.VisibleAction, new('x', 601)),
            "name" => new CharacterUpdate(new(null, null, null, null), "eli", new('x', 201)),
            "revision" => new ScriptPanelUpdate(new(null, null, null, null), memory.PanelId, PanelTextField.VisibleAction, "After"),
            "line" => new ScriptDialogueUpdate(new(7, null, null, null), memory.PanelId, 10, "After"),
            "target" => new CharacterUpdate(new(null, null, null, null), "foreign", "After"),
            _ => new ScriptPanelUpdate(new(7, null, null, null), memory.PanelId, PanelTextField.VisibleAction, "Before")
        };
        await Assert.ThrowsAsync<ArgumentException>(() => scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, request, default));
        Assert.Equal(0, memory.Writes);
    }

    [Fact]
    public async Task ExactTextAndNameLimitsAreAccepted()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new ScriptPanelUpdate(new(7, null, null, null), memory.PanelId, PanelTextField.VisibleAction, new('x', 600)), default);
        await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new CharacterUpdate(new(null, null, null, null), "eli", new('x', 200)), default);
        Assert.Equal(2, memory.Writes);
    }

    [Fact]
    public void JournalByteCapsRejectWithoutReplacingTheExistingValue()
    {
        var memory = new MemoryProject();
        var project = memory.Read();
        var entries = new List<StudioJournalEntry>();
        var rejected = false;
        for (var index = 0; index < StudioChangeJournalStore.MaxEntries; index++)
        {
            var request = new ScriptPanelUpdate(new(7, null, null, null), memory.PanelId, PanelTextField.VisibleAction, new('x', 600));
            var record = new ChangeRecord(Guid.NewGuid(), memory.Id, "script.panel.update", ChangeRisk.Light,
                new("panel", memory.PanelId.ToString("D"), "Panel"), request.Expected, [new("VisibleAction", new('a', 600), request.Text)],
                null, ChangeState.Proposed, DateTimeOffset.UtcNow, null);
            entries.Add(new(record, request, Enumerable.Range(0, 128).Select(number => $"{number:D3}{new string('d', 85)}").ToArray(),
                new('0', 64), null, null));
            var before = project.StudioChangeJournalJson;
            try
            {
                StudioChangeJournalStore.Stage(project, new(1, 0, entries));
            }
            catch (StudioChangeConflictException)
            {
                Assert.Equal(before, project.StudioChangeJournalJson);
                rejected = true;
                break;
            }
        }
        Assert.True(rejected);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(project.StudioChangeJournalJson!) <= StudioChangeJournalStore.MaxBytes);
        var oversized = entries[0] with { Record = entries[0].Record with { InversePayload = new('\\', 4096) } };
        Assert.Throws<ArgumentException>(() => StudioChangeJournalStore.Stage(project, new(1, 0, [oversized])));
    }

    [Fact]
    public async Task LegacyCheckpointIsClearedOnlyByScriptChangesAndLegacyUndoStillWorks()
    {
        var memory = new MemoryProject();
        var original = ComicScriptStorage.Read(memory.Read())!;
        var checkpoint = JsonSerializer.Serialize(new { SchemaVersion = 1, AppliedRevision = 7,
            PreviousScript = ComicScriptStorage.Serialize(original with { Revision = 6 }) }, JsonSerializerOptions.Web);
        memory.Edit(project => project.ComicEditorialUndoJson = checkpoint);
        await using var scope = memory.Open();
        var rename = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("character.update"), default);
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, rename.Id, default);
        Assert.Equal(checkpoint, memory.Read().ComicEditorialUndoJson);
        var project = await scope.Store.FindAsync(MemoryProject.Owner, memory.Id, default);
        var restored = await new ComicEditorialService(scope.Db).UndoAsync(project!, 7, default);
        Assert.Equal(8, restored.Revision);
        Assert.Null(memory.Read().ComicEditorialUndoJson);
        var panel = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id,
            new ScriptPanelUpdate(new(8, null, null, null), memory.PanelId, PanelTextField.VisibleAction, "After"), default);
        memory.Edit(item => item.ComicEditorialUndoJson = "legacy checkpoint");
        await scope.Engine.ApplyAsync(MemoryProject.Owner, memory.Id, panel.Id, default);
        Assert.Null(memory.Read().ComicEditorialUndoJson);
    }

    [Fact]
    public async Task ControllerReturns401404And409WithoutOwnerFields()
    {
        var memory = new MemoryProject();
        await using var scope = memory.Open();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var controller = new StudioChangesController(http, scope.Engine, NullLogger<StudioChangesController>.Instance);
        Assert.IsType<UnauthorizedResult>((await controller.List(memory.Id, default)).Result);
        Assert.IsType<UnauthorizedResult>((await controller.Propose(memory.Id, memory.Request("character.update"), default)).Result);
        http.HttpContext.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = "other";
        Assert.IsType<NotFoundResult>((await controller.List(memory.Id, default)).Result);
        Assert.IsType<NotFoundResult>((await controller.Apply(memory.Id, Guid.NewGuid(), default)).Result);
        http.HttpContext.Request.Headers["X-MS-CLIENT-PRINCIPAL-ID"] = MemoryProject.Owner;
        Assert.IsType<NotFoundResult>((await controller.Reject(Guid.NewGuid(), Guid.NewGuid(), default)).Result);
        var change = await scope.Engine.ProposeAsync(MemoryProject.Owner, memory.Id, memory.Request("script.panel.update"), default);
        Assert.IsType<NotFoundResult>((await controller.Undo(memory.Id, Guid.NewGuid(), default)).Result);
        memory.Edit(project => ComicScript(project, _ => { }, 8));
        var stale = Assert.IsType<ConflictObjectResult>((await controller.Apply(memory.Id, change.Id, default)).Result);
        Assert.Equal(ChangeState.Stale, Assert.IsType<ChangeRecord>(stale.Value).State);
        var body = """{"kind":"character.update","expected":{},"characterId":"eli","name":"Name","ownerId":"foreign"}""";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ChangeRequest>(body, JsonSerializerOptions.Web));
        var nested = """{"kind":"character.update","expected":{"ownerId":"foreign"},"characterId":"eli","name":"Name"}""";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ChangeRequest>(nested, JsonSerializerOptions.Web));
    }

    [Fact]
    public async Task ProductionJournalLookupAlwaysUsesTheAuthenticatedOwnerPartition()
    {
        using var transport = new ComicContinuityTests.ForeignPartitionTransport();
        await using var db = new MaiImageGeneratorDbContext(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
            .UseCosmos("https://cosmos.test", Convert.ToBase64String(new byte[64]), "studio-tests",
                options => options.ConnectionMode(ConnectionMode.Gateway).LimitToEndpoint().HttpClientFactory(() => transport)).Options);
        Assert.Null(await new StudioChangeJournalStore(db).FindAsync("other-owner", Guid.NewGuid(), default));
        Assert.Equal(1, transport.DocumentReads);
    }

    [Fact]
    public void RegistryCoversEveryTypedKindWithDocumentedRiskAndBoundedRoutes()
    {
        var derived = typeof(ChangeRequest).GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonDerivedTypeAttribute), false)
            .Cast<System.Text.Json.Serialization.JsonDerivedTypeAttribute>().ToArray();
        Assert.Equal(derived.Select(item => item.DerivedType).OrderBy(type => type.Name),
            ChangeKindRegistry.All.Select(item => item.RequestType).OrderBy(type => type.Name));
        Assert.All(ChangeKindRegistry.All, kind =>
        {
            Assert.Equal(kind.Kind switch
            {
                "character.remove" => ChangeRisk.Destructive, "storyboard.layout" => ChangeRisk.Large, _ => ChangeRisk.Light
            }, kind.Risk);
            Assert.False(string.IsNullOrWhiteSpace(kind.RiskReason));
        });
        Assert.NotNull(Attribute.GetCustomAttribute(typeof(StudioChangesController), typeof(ResponseCacheAttribute)));
        foreach (var method in typeof(StudioChangesController).GetMethods().Where(method =>
                     Attribute.IsDefined(method, typeof(HttpPostAttribute))))
            Assert.NotNull(Attribute.GetCustomAttribute(method, typeof(RequestSizeLimitAttribute)));
    }

    private static void ComicScript(ProjectDocument project, Action<ComicScriptDraft> mutate, int? revision = null)
    {
        var script = ComicScriptStorage.Read(project)!;
        mutate(script);
        project.ComicScriptJson = ComicScriptStorage.Serialize(script with { Revision = revision ?? script.Revision });
    }

    private sealed class MemoryProject
    {
        public const string Owner = "owner";
        private readonly object gate = new();
        private ProjectDocument current;
        public Guid Id { get; } = Guid.NewGuid();
        public Guid PanelId { get; } = Guid.NewGuid();
        public int Writes;
        public Exception? FailNext;
        public Action? BeforeNextSave;
        public AsyncGate? ApplyGate;
        public List<GenerationDocument> Boards { get; } = [];

        public MemoryProject()
        {
            current = new()
            {
                Id = Id.ToString("D"), OwnerId = Owner, Type = ProjectType.Comic, ETag = "0",
                Characters = [new() { Id = "eli", Name = "Eli" }]
            };
            current.ComicScriptJson = ComicScriptStorage.Serialize(new()
            {
                Revision = 7, Brief = new() { Format = ComicScriptFormat.Custom, TargetPanelCount = 2 },
                Scenes = [new()
                {
                    Id = Guid.NewGuid(), Order = 1, Panels =
                    [
                        new() { Id = PanelId, Order = 1, VisibleAction = "Before",
                            Characters = [new() { CharacterId = "eli", Position = "left" }],
                            Dialogue = [new() { Order = 1, SpeakerId = "eli", Text = "Original dialogue" }] },
                        new() { Id = Guid.NewGuid(), Order = 2, VisibleAction = "Other", Characters = [] }
                    ]
                }]
            });
        }

        public ChangeRequest Request(string kind) => kind switch
        {
            "script.panel.update" => new ScriptPanelUpdate(new(7, null, null, null), PanelId, PanelTextField.VisibleAction, "After"),
            "script.dialogue.update" => new ScriptDialogueUpdate(new(7, null, null, null), PanelId, 0, "After"),
            "character.add" => new CharacterAdd(new(7, 0, 0, null), "Pixel"),
            "character.remove" => new CharacterRemove(new(7, 0, 0, null), "eli"),
            "character.reference.add" => new CharacterReferenceAdd(new(7, 0, 0, null), "eli", "upload"),
            "script.editorial" => new ScriptEditorialUpdate(new(7, 0, 0, null), ComicScriptStorage.Read(Read())!.Scenes[0].Id,
                ComicEditorialAction.ShortenDialogue, PanelId, new("Concise.", [new(PanelId, 1, "Short")])),
            "storyboard.layout" => new StoryboardLayoutUpdate(new(7, 0, 0, null), "Storyline"),
            "visual-guidance.create" => new VisualGuidanceUpdate(new(7, 0, 0, null), Guid.Empty, "Red hair", "eli"),
            _ => new CharacterUpdate(new(null, null, null, null), "eli", "New name")
        };

        public GenerationDocument CharacterArtwork(string provenance)
        {
            var scene = ComicScriptStorage.Read(Read())!.Scenes[0];
            var id = Guid.NewGuid().ToString("D");
            return new()
            {
                Id = id, OwnerId = Owner, ProjectId = Id.ToString("D"),
                Panels = [new() { Number = 1, ImageBlobName = provenance == "unrelated" ? null : "first.png" },
                    new() { Number = 2, ImageBlobName = "second.png" }],
                InputSnapshot = provenance == "unknown" ? null : new()
                {
                    Version = 2, RunId = id, Template = BoardTemplate.Standard,
                    PromptTemplateVersion = BoardInputVersions.PromptTemplate, LayoutVersion = BoardInputVersions.GuidedLayout,
                    Panels = [new() { Number = 1 }, new() { Number = 2 }],
                    StoryboardApproval = new()
                    {
                        ApprovalId = Guid.NewGuid(), ApprovedAt = DateTimeOffset.UnixEpoch,
                        ScriptRevision = 7, StoryboardRevision = 1, Template = BoardTemplate.Standard, Columns = 2, Rows = 1,
                        Placements = [new(scene.Id, scene.Panels[0].Id, 1, 0, 0, 1, 1),
                            new(scene.Id, scene.Panels[1].Id, 2, 0, 1, 1, 1)]
                    }
                }
            };
        }

        public ProjectDocument Read()
        {
            lock (gate)
                return JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(current))!;
        }

        public void Edit(Action<ProjectDocument> action)
        {
            lock (gate)
            {
                action(current);
                current.ETag = (int.Parse(current.ETag!) + 1).ToString();
            }
        }

        public void UseBook() => Edit(project =>
        {
            project.Type = ProjectType.Book;
            project.Characters = [new() { Id = "eli", Name = "Eli" }, new() { Id = "marc", Name = "Marc" }];
            project.BookPlan = new()
            {
                Revision = 4,
                Status = GenerationStatus.Completed,
                Chapters = Enumerable.Range(1, 4).Select(number => new BookChapter
                {
                    Id = $"chapter-{number}",
                    Number = number,
                    Title = $"Chapter {number}",
                    Summary = $"A summary for chapter {number}.",
                    CharacterEvents = "The cast meets.",
                    Continuity = "The story continues.",
                    Prose = number == 3 ? "The garden was very, very dark." : $"Chapter {number} prose.",
                    ProseStatus = GenerationStatus.Completed,
                    CharacterIds = ["eli"]
                }).ToList()
            };
        });

        public Scope Open() => new(this);

        public sealed class Scope : IAsyncDisposable
        {
            public MaiImageGeneratorDbContext Db { get; }
            public TestStore Store { get; }
            public StudioChangeEngine Engine { get; }
            public IReadOnlyList<IChangeAdapter> Adapters { get; }
            private readonly IReferenceLookup references;
            public StudioRetouchService Retouch => new(Engine, references, new(Db));

            public Scope(MemoryProject memory)
            {
                Db = new(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                    .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "studio-tests")
                    .AddInterceptors(new Checkpoints(memory)).Options);
                Store = new(memory, Db);
                var projects = new ProjectService(Db, null!);
                var blobs = new BlobServiceClient(new Uri("https://storage.test"));
                references = new UploadedReferences();
                Adapters =
                [
                    new ScriptPanelChangeAdapter(projects, new Artwork(memory)), new ScriptDialogueChangeAdapter(projects, new Artwork(memory)),
                    new VisualGuidanceChangeAdapter(new(Db, references, blobs), new(Db, references, blobs), new Artwork(memory)),
                    new CharacterChangeAdapter(projects, new Artwork(memory)), new CharacterAddChangeAdapter(projects),
                    new CharacterRemoveChangeAdapter(projects), new CharacterReferenceChangeAdapter(projects, references),
                    new ScriptEditorialChangeAdapter(projects, new Artwork(memory)), new StoryboardLayoutChangeAdapter(new(Db)),
                    new BookChapterChangeAdapter(new MemoryBookStudioService(Db), "book.chapter.prose"),
                    new BookChapterChangeAdapter(new MemoryBookStudioService(Db), "book.chapter.plan"),
                    new BookChapterChangeAdapter(new MemoryBookStudioService(Db), "book.chapter.cast")
                ];
                Engine = new(Store, Adapters);
            }

            public StudioTurnService TurnService(IStudioTurnModel model, StudioChangeEngine? engine = null) =>
                new(Store, model, new(new NoPreparation(), new NoQueue(), TimeProvider.System,
                    NullLogger<ComicPreparationService>.Instance), new(), Options.Create(new StudioOptions()), TimeProvider.System,
                    NullLogger<StudioTurnService>.Instance, new(engine ?? Engine, references, new(Db)), null!);

            private sealed class NoPreparation : IComicPreparationStore
            {
                public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token) =>
                    throw new InvalidOperationException("Retouch must not start preparation.");
                public Task<bool> TrySaveAsync(ProjectDocument project, ComicPreparationCheckpoint checkpoint, CancellationToken token) =>
                    throw new InvalidOperationException("Retouch must not save preparation.");
            }
            private sealed class NoQueue : IComicPreparationQueue
            {
                public Task EnqueueAsync(MaiImageGenerator.Shared.Messages.ComicPreparationMessage request, CancellationToken token) =>
                    throw new InvalidOperationException("Retouch must not enqueue generation.");
            }

            private sealed class Artwork(MemoryProject memory) : IStudioChangeArtworkStore
            {
                public Task<IReadOnlyList<GenerationDocument>> ReadAsync(string ownerId, string projectId, CancellationToken token)
                {
                    Assert.Equal(Owner, ownerId);
                    Assert.Equal(memory.Id.ToString("D"), projectId);
                    return Task.FromResult<IReadOnlyList<GenerationDocument>>(memory.Boards);
                }
            }

            private sealed class UploadedReferences : IReferenceLookup
            {
                public Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken token) =>
                    Task.FromResult<ReferenceDocument?>(referenceId == "upload" && ownerId == Owner ? new()
                    {
                        Id = "upload", OwnerId = Owner, FileName = "synthetic.png", ContentType = "image/png", Length = 1,
                        BlobName = ArtifactPathBuilder.GetReferenceBlobName(Owner, "upload", ".png")
                    } : null);
            }

            public ValueTask DisposeAsync() => Db.DisposeAsync();

            private sealed class MemoryBookStudioService(MaiImageGeneratorDbContext db) : IBookStudioService
            {
                public Task<BookPlanResponse> GeneratePlanAsync(ProjectDocument project, int chapterCount, CancellationToken token,
                    bool kickoff = false, Guid? requestId = null) => throw new NotSupportedException();
                public Task<BookPlanResponse> UpdatePlanAsync(ProjectDocument project, UpdateBookPlanRequest request,
                    CancellationToken token)
                {
                    var plan = project.BookPlan ?? throw new InvalidOperationException("The test book plan is missing.");
                    foreach (var update in request.Chapters)
                    {
                        var chapter = plan.Chapters.Single(item => item.Id == update.Id);
                        chapter.Number = update.Number;
                        chapter.Title = update.Title;
                        chapter.Summary = update.Summary;
                        chapter.CharacterEvents = update.CharacterEvents;
                        chapter.Continuity = update.Continuity;
                        chapter.Prose = update.Prose;
                        chapter.ImagePrompt = update.ImagePrompt;
                        chapter.CharacterIds = update.CharacterIds?.ToList() ?? [];
                    }
                    plan.Revision = checked(plan.Revision + 1);
                    return SaveAsync(project, plan, token);
                }

                private async Task<BookPlanResponse> SaveAsync(ProjectDocument project, BookPlan plan, CancellationToken token)
                {
                    await db.SaveChangesAsync(token);
                    return new(plan.Status, false, null, []);
                }
                public BookPlanResponse GetPlan(ProjectDocument project) => throw new NotSupportedException();
                public Task<BookPlanResponse> GenerateProseAsync(ProjectDocument project, string chapterId, CancellationToken token,
                    Guid? requestId = null, string? rewriteGuidance = null) => throw new NotSupportedException();
                public Task<BookPlanResponse> ResendKickoffAsync(ProjectDocument project, CancellationToken token) => throw new NotSupportedException();
                public Task<BookPlanResponse> RetryUnconfirmedKickoffAsync(ProjectDocument project, RetryUnconfirmedBookKickoffRequest request,
                    CancellationToken token, Guid? reservedRequestId = null) => throw new NotSupportedException();
                public Task<BookPlanResponse> GenerateImageAsync(ProjectDocument project, string chapterId, CancellationToken token,
                    Guid? requestId = null) => throw new NotSupportedException();
                public Task<BookPlanResponse> GenerateRemainingImagesAsync(ProjectDocument project, IReadOnlyList<string> chapterIds,
                    CancellationToken token, Guid? requestId = null) => throw new NotSupportedException();
                public IReadOnlyList<string> GetRemainingImageChapterIds(ProjectDocument project) => throw new NotSupportedException();
            }
        }

        public sealed class TestStore(MemoryProject memory, MaiImageGeneratorDbContext db) : IStudioChangeJournalStore, IStudioConversationStore
        {
            private readonly StudioChangeJournalStore real = new(db);

            public Task<ProjectDocument?> FindAsync(string ownerId, Guid projectId, CancellationToken token)
            {
                db.ChangeTracker.Clear();
                var project = memory.Read();
                if (project.OwnerId != ownerId || project.Id != projectId.ToString("D"))
                    return Task.FromResult<ProjectDocument?>(null);
                db.Attach(project);
                return Task.FromResult<ProjectDocument?>(project);
            }

            public Task SaveAsync(ProjectDocument project, CancellationToken token) => real.SaveAsync(project, token);
            public Task<ProjectDocument?> FindAsync(StudioSessionContext context, CancellationToken token) =>
                FindAsync(context.OwnerId, context.ProjectId, token);
            public Task<bool> TrySaveAsync(StudioSessionContext context, ProjectDocument project,
                StudioConversation conversation, CancellationToken token) =>
                new StudioConversationStore(db).TrySaveAsync(context, project, conversation, token);
            public Task CommitMutationAsync(ProjectDocument project, Func<Task> mutation, Action finalizeJournal) =>
                real.CommitMutationAsync(project, mutation, finalizeJournal);
            public void Discard() => real.Discard();
        }

        private sealed class Checkpoints(MemoryProject memory) : SaveChangesInterceptor
        {
            public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
                DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                var db = eventData.Context!;
                db.ChangeTracker.DetectChanges();
                var entry = Assert.Single(db.ChangeTracker.Entries<ProjectDocument>());
                Assert.True(entry.Property(project => project.ETag).Metadata.IsConcurrencyToken);
                Assert.Equal("projects", entry.Metadata.GetContainer());
                var project = entry.Entity;
                if (memory.ApplyGate is { } barrier && StudioChangeJournalStore.Read(project).Entries.Any(item => item.Record.State == ChangeState.Applied))
                    await barrier.WaitAsync();
                var before = Interlocked.Exchange(ref memory.BeforeNextSave, null);
                before?.Invoke();
                lock (memory.gate)
                {
                    if (memory.FailNext is { } failure)
                    {
                        memory.FailNext = null;
                        throw failure;
                    }
                    if (entry.Property(item => item.ETag).OriginalValue != memory.current.ETag)
                        throw new DbUpdateConcurrencyException("Another write won the project ETag.");
                    project.ETag = (int.Parse(memory.current.ETag!) + 1).ToString();
                    memory.current = JsonSerializer.Deserialize<ProjectDocument>(JsonSerializer.Serialize(project))!;
                    memory.Writes++;
                }
                return InterceptionResult<int>.SuppressWithResult(1);
            }
        }
    }

    private sealed class AsyncGate(int participants)
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task WaitAsync()
        {
            if (Interlocked.Increment(ref arrivals) == participants)
                ready.TrySetResult();
            return ready.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }
}
