using System.Net;
using System.Text.Json;
using Azure.Storage.Blobs;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.DatabaseContext;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

namespace MaiImageGenerator.Tests;

public sealed class StudioChangeEngineTests
{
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
            Assert.Equal(ChangeRisk.Light, kind.Risk);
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
            _ => new CharacterUpdate(new(null, null, null, null), "eli", "New name")
        };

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

        public Scope Open() => new(this);

        public sealed class Scope : IAsyncDisposable
        {
            public MaiImageGeneratorDbContext Db { get; }
            public TestStore Store { get; }
            public StudioChangeEngine Engine { get; }

            public Scope(MemoryProject memory)
            {
                Db = new(new DbContextOptionsBuilder<MaiImageGeneratorDbContext>()
                    .UseCosmos("https://localhost:8081", Convert.ToBase64String(new byte[64]), "studio-tests")
                    .AddInterceptors(new Checkpoints(memory)).Options);
                Store = new(memory, Db);
                var projects = new ProjectService(Db, null!);
                var blobs = new BlobServiceClient(new Uri("https://storage.test"));
                var references = new EmptyReferences();
                Engine = new(Store,
                [
                    new ScriptPanelChangeAdapter(projects), new ScriptDialogueChangeAdapter(projects),
                    new VisualGuidanceChangeAdapter(new(Db, references, blobs), new(Db, references, blobs), new Artwork(memory)),
                    new CharacterChangeAdapter(projects)
                ]);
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

            private sealed class EmptyReferences : IReferenceLookup
            {
                public Task<ReferenceDocument?> GetAsync(string ownerId, string referenceId, CancellationToken token) =>
                    throw new InvalidOperationException("This fixture must never access uploaded references.");
            }

            public ValueTask DisposeAsync() => Db.DisposeAsync();
        }

        public sealed class TestStore(MemoryProject memory, MaiImageGeneratorDbContext db) : IStudioChangeJournalStore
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
