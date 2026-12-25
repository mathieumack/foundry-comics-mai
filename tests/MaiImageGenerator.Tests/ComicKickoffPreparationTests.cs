using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MaiImageGenerator.Api.Controllers;
using MaiImageGenerator.Api.Services;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace MaiImageGenerator.Tests;

public sealed partial class ComicPreparationTests
{
    private static readonly ComicKickoffRequest KickoffRequest = new(1, "Léa repairs a beacon.", BoardTemplate.Storyline);

    [Fact]
    public async Task TenThousandCharacterFrenchIdeaWithContextAndCastCompletesPreparation()
    {
        const string sample = "Dans la ville, une aventurière et son ami suivent l’étoile. ";
        var idea = string.Concat(Enumerable.Repeat(sample, 200))[..10_000];
        var fixture = new Fixture(pristine: true);
        fixture.Store.Project.Context = "Ligne claire. Une ville au bord de la mer.";
        fixture.Store.Project.Characters.Add(new() { Id = "keeper", Name = "Gardien" });
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest with { Idea = idea }, default))!;
        var input = ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.KickoffInput!;
        Assert.Equal(10_000, input.Request.Idea.Length);
        Assert.True(input.SerializedByteCount() <= 32 * 1024);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(ComicPreparationState.Completed, (await fixture.ReadAsync()).Kickoff!.State);
        Assert.NotNull(await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
    }

    [Fact]
    public async Task LegacyKickoffInputLoadsAndReplaysWithoutDuplicateWork()
    {
        var fixture = new Fixture(pristine: true);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var legacy = JsonDocument.Parse(fixture.Store.Project.ComicPreparationJson!);
        var input = legacy.RootElement.GetProperty("kickoff").GetProperty("kickoffInput");
        Assert.Equal(KickoffRequest.Idea, input.GetProperty("request").GetProperty("idea").GetString());
        Assert.Equal(KickoffRequest.Idea, input.GetProperty("brief").GetProperty("idea").GetString());
        Assert.Equal(KickoffRequest.Idea, ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.KickoffInput!.Request.Idea);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var applied = await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default);
        Assert.Equal(JsonSerializer.Serialize(applied), JsonSerializer.Serialize(await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default)));
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task KickoffHttpBoundaryAuthenticatesValidatesAndReturnsAccepted()
    {
        var fixture = new Fixture(pristine: true);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(ComicPreparationController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(fixture.Api);
        await using var app = builder.Build();
        app.MapControllers();
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        var url = $"api/projects/{fixture.Id:D}/comic-preparation/kickoff";
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(url, KickoffRequest)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync($"{url}/{Guid.NewGuid()}/apply", null)).StatusCode);
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Foreign);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(url, KickoffRequest)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Owner);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new { idea = "A beacon", template = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, new { schemaVersion = 1, idea = "A beacon" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, KickoffRequest with { SchemaVersion = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(url, KickoffRequest with { Idea = new string('a', 10001) })).StatusCode);
        using var response = await client.PostAsJsonAsync(url, KickoffRequest);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var stage = (await response.Content.ReadFromJsonAsync<ComicPreparationStageStatus>())!;
        Assert.Equal(BoardTemplate.Storyline, stage.Template);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"{url}/{stage.Id}/apply", null)).StatusCode);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"{url}/{stage.Id}/apply", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"{url}/{stage.Id}/apply", null)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-MS-CLIENT-PRINCIPAL-ID");
        client.DefaultRequestHeaders.Add("X-MS-CLIENT-PRINCIPAL-ID", Foreign);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"{url}/{stage.Id}/apply", null)).StatusCode);
        Assert.Single(fixture.Sender.Messages);
    }

    [Fact]
    public async Task KickoffAppliesOneUnapprovedScriptCastAndStoryboardAndReplaysOriginalResponseAfterEdits()
    {
        var fixture = new Fixture(pristine: true);
        fixture.Store.Project.Characters.Add(new() { Id = "keeper", Name = "Keeper",
            References = [new() { Id = "photo", FileName = "private.jpg" }] });
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        Assert.Equal(stage.Id, (await fixture.Api.StartKickoffAsync(Owner, fixture.Id,
            KickoffRequest with { Idea = "An explicitly different idea while pending." }, default))!.Id);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var completed = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(ComicPreparationState.Completed, completed.State);
        Assert.Null(completed.AppliedAt);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Null(fixture.Store.Project.ComicStoryboardJson);
        var id = Assert.Single(completed.Cast!).Id;
        var writes = fixture.Store.Writes;
        var applied = (await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default))!;
        Assert.Equal(writes + 1, fixture.Store.Writes);
        Assert.Equal(1, applied.ScriptRevision);
        Assert.Equal(1, applied.StoryboardRevision);
        Assert.Equal(id, Assert.Single(applied.Characters).CharacterId);
        var saved = ComicScriptStorage.Read(fixture.Store.Project)!;
        Assert.Equal(1, saved.Revision);
        Assert.Equal(id, saved.Scenes[0].Panels[0].Dialogue![0].SpeakerId);
        Assert.Equal(2, fixture.Store.Project.Characters.Count);
        Assert.Equal("private.jpg", fixture.Store.Project.Characters[0].References[0].FileName);
        var board = JsonSerializer.Deserialize<ComicStoryboardDraft>(fixture.Store.Project.ComicStoryboardJson!, JsonSerializerOptions.Web)!;
        Assert.Equal(1, board.Revision);
        Assert.Equal(1, board.ScriptRevision);
        Assert.Null(board.Approval);
        Assert.Equal(3, board.Placements.Count);
        Assert.Empty(board.OmittedPanelIds);
        Assert.Null(fixture.Store.Project.VisualBibleJson);
        Assert.Null(fixture.Store.Project.ComicContinuityJson);
        Assert.Null(fixture.Store.Project.BoardSubmissionId);
        Assert.NotNull((await fixture.ReadAsync()).Kickoff!.AppliedAt);
        Assert.Equal(0, (await fixture.ReadAsync()).Kickoff!.Proposal!.Revision);

        fixture.Store.SaveScript(7);
        fixture.Store.Project.Characters.Single(character => character.Id == id).Name = "Renamed";
        writes = fixture.Store.Writes;
        var replay = (await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default))!;
        Assert.Equal(JsonSerializer.Serialize(applied), JsonSerializer.Serialize(replay));
        Assert.Equal(writes, fixture.Store.Writes);
        Assert.Equal(7, ComicScriptStorage.Read(fixture.Store.Project)!.Revision);
        Assert.Equal(ComicPreparationState.Completed, (await fixture.ReadAsync()).Kickoff!.State);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(1, model.Calls);
        Assert.Equal(writes, fixture.Store.Writes);
    }

    [Theory]
    [InlineData(ComicPreparationState.Failed)]
    [InlineData(ComicPreparationState.Expired)]
    [InlineData(ComicPreparationState.Unknown)]
    [InlineData(ComicPreparationState.Stale)]
    public async Task ExplicitKickoffRetryAtRevisionZeroCreatesANewBoundedStage(ComicPreparationState state)
    {
        var fixture = new Fixture(pristine: true);
        var original = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        var project = (await fixture.Store.FindAsync(Owner, fixture.Id, default))!;
        var checkpoint = ComicPreparationCheckpoint.Read(project);
        await fixture.Store.TrySaveAsync(project, checkpoint.With(checkpoint.Kickoff! with
        {
            State = state, Calls = [new() { Status = "reserved" }, new() { Status = "reserved" }]
        }), default);
        var next = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        Assert.NotEqual(original.Id, next.Id);
        Assert.Equal(0, next.ScriptRevision);
        Assert.Equal(0, next.ReservedCalls);
        Assert.Equal(2, ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.CallLimit);
        Assert.Equal(2, fixture.Sender.Messages.Count);
        using var never = new Model((_, _) => throw new InvalidOperationException("Old stage ran."));
        await fixture.Worker(never).ProcessAsync(fixture.Message with { StageId = original.Id }, default);
        Assert.Equal(0, never.Calls);
    }

    [Theory]
    [InlineData("context")]
    [InlineData("added character")]
    [InlineData("removed character")]
    [InlineData("renamed character")]
    [InlineData("saved script")]
    [InlineData("saved revision zero")]
    [InlineData("storyboard")]
    public async Task KickoffRequiresPristineProjectAndExactFullCharacterSetAtApply(string edit)
    {
        var fixture = new Fixture(pristine: true);
        fixture.Store.Project.Characters.Add(new() { Id = "existing", Name = "Existing" });
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var project = fixture.Store.Project;
        switch (edit)
        {
            case "context": project.Context = "New context"; break;
            case "added character": project.Characters.Add(new() { Id = "new", Name = "New" }); break;
            case "removed character": project.Characters.Clear(); break;
            case "renamed character": project.Characters[0].Name = "Renamed"; break;
            case "saved script": fixture.Store.SaveScript(1); break;
            case "saved revision zero": fixture.Store.SaveScript(0); break;
            case "storyboard": project.ComicStoryboardJson = "Authored storyboard"; break;
        }
        var before = JsonSerializer.Serialize(fixture.Store.Project);
        Assert.Equal(ComicPreparationState.Stale, (await fixture.ReadAsync()).Kickoff!.State);
        await Assert.ThrowsAsync<ComicPreparationConflictException>(() =>
            fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
        Assert.Equal(before, JsonSerializer.Serialize(fixture.Store.Project));
    }

    [Fact]
    public async Task ConcurrentEditDuringApplyReturnsConflictWithNoPartialCastOrStoryboard()
    {
        var fixture = new Fixture(pristine: true);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        fixture.Store.ExtraConflict = () => fixture.Store.SaveScript(1);
        await Assert.ThrowsAsync<ComicPreparationConflictException>(() =>
            fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
        Assert.Empty(fixture.Store.Project.Characters);
        Assert.Null(fixture.Store.Project.ComicStoryboardJson);
        Assert.Null(ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.AppliedAt);
        Assert.Equal(1, ComicScriptStorage.Read(fixture.Store.Project)!.Revision);
    }

    [Fact]
    public async Task ConcurrentIdenticalApplyReturnsTheFirstCommittedResponse()
    {
        var fixture = new Fixture(pristine: true);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        ComicKickoffApplied? concurrent = null;
        fixture.Store.ExtraConflict = () =>
            concurrent = fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default).GetAwaiter().GetResult();
        var writes = fixture.Store.Writes;
        var result = await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default);
        Assert.Equal(writes + 1, fixture.Store.Writes);
        Assert.Equal(JsonSerializer.Serialize(concurrent), JsonSerializer.Serialize(result));
        Assert.Single(fixture.Store.Project.Characters);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApplyWriteFailureIsNotReportedAsSuccessAndUncertainCommitIsReplayable(bool committed)
    {
        var fixture = new Fixture(pristine: true);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        if (committed) fixture.Store.AfterWrite = () => throw new IOException("Synthetic acknowledgment loss.");
        else fixture.Store.BeforeWrite = _ => throw new IOException("Synthetic uncommitted write.");
        await Assert.ThrowsAsync<IOException>(() => fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
        Assert.Equal(committed, fixture.Store.Project.ComicScriptJson is not null);
        Assert.Equal(committed, fixture.Store.Project.ComicStoryboardJson is not null);
        Assert.Equal(committed ? 1 : 0, fixture.Store.Project.Characters.Count);
        fixture.Store.BeforeWrite = null;
        fixture.Store.AfterWrite = null;
        var response = await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default);
        Assert.Equal(1, response!.ScriptRevision);
        Assert.Single(fixture.Store.Project.Characters);
    }

    [Fact]
    public async Task StartRetryRereadsAndRevalidatesTheProjectAfterAnEtagConflict()
    {
        var fixture = new Fixture(pristine: true);
        fixture.Store.ExtraConflict = () => fixture.Store.SaveScript(1);
        await Assert.ThrowsAsync<ComicPreparationConflictException>(() =>
            fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default));
        Assert.Null(ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff);
        Assert.Empty(fixture.Sender.Messages);
    }

    [Fact]
    public async Task PhotosAndCharacterListOrderAreNotKickoffInputs()
    {
        var fixture = new Fixture(pristine: true);
        fixture.Store.Project.Characters.AddRange(
            [new() { Id = "keeper", Name = "Keeper" }, new() { Id = "pixel", Name = "Pixel" }]);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        fixture.Store.Project.Characters.Reverse();
        fixture.Store.Project.Characters[0].References.Add(new() { Id = "photo", FileName = "private.jpg" });
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(ComicPreparationState.Completed, (await fixture.ReadAsync()).Kickoff!.State);
        Assert.NotNull(await fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
        Assert.Equal("private.jpg", fixture.Store.Project.Characters[0].References[0].FileName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KickoffDeadlineAndCancellationDoNotGrantRecoveryCalls(bool cancel)
    {
        var fixture = new Fixture(pristine: true);
        await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default);
        using var cancellation = new CancellationTokenSource();
        using var model = new Model((_, token) =>
        {
            if (cancel)
            {
                cancellation.Cancel();
                token.ThrowIfCancellationRequested();
            }
            fixture.Clock.Advance(ComicPreparationCheckpoint.StageDuration);
            return Task.FromResult(Reply("{invalid first output"));
        });
        await fixture.Worker(model).ProcessAsync(fixture.Message, cancellation.Token);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var status = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(cancel ? ComicPreparationState.Unknown : ComicPreparationState.Expired, status.State);
        Assert.Equal(1, status.ReservedCalls);
        Assert.Null(status.Cast);
        Assert.Null(status.Proposal);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task KickoffStaleDuringGenerationCannotPublishCastOrApply()
    {
        var fixture = new Fixture(pristine: true);
        var stage = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) =>
        {
            fixture.Store.ExtraConflict = () => fixture.Store.SaveScript(1);
            return Task.FromResult(Reply(ValidKickoff));
        });
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(ComicPreparationState.Stale, (await fixture.ReadAsync()).Kickoff!.State);
        Assert.Null(ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.Cast);
        Assert.Empty(fixture.Store.Project.Characters);
        await Assert.ThrowsAsync<ComicPreparationConflictException>(() =>
            fixture.Api.ApplyKickoffAsync(Owner, fixture.Id, stage.Id, default));
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task KickoffConcurrentDeliveryAndRepairReserveAtMostTwoCallsBeforeSideEffects()
    {
        var fixture = new Fixture(pristine: true);
        await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var model = new Model(async (number, token) =>
        {
            var stored = ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!;
            Assert.NotNull(stored.LeaseId);
            Assert.Equal(ComicPreparationState.Running, stored.State);
            Assert.Equal(number, stored.Calls.Length);
            if (number == 1)
            {
                entered.SetResult();
                await release.Task.WaitAsync(token);
            }
            return Reply(number == 1 ? ValidKickoff.Replace("Léa", "<bad>", StringComparison.Ordinal) : ValidKickoff);
        });
        using var never = new Model((_, _) => throw new InvalidOperationException("Duplicate ran."));
        var first = fixture.Worker(model).ProcessAsync(fixture.Message, default);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        try { await fixture.Worker(never).ProcessAsync(fixture.Message, default); }
        finally { release.SetResult(); }
        await first;
        var completed = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(ComicPreparationState.Completed, completed.State);
        Assert.Equal(2, completed.ReservedCalls);
        var cast = JsonSerializer.Serialize(completed.Cast);
        await fixture.Worker(never).ProcessAsync(fixture.Message, default);
        Assert.Equal(cast, JsonSerializer.Serialize((await fixture.ReadAsync()).Kickoff!.Cast));
        Assert.Equal(2, model.Calls);
        Assert.Equal(0, never.Calls);
    }

    [Fact]
    public async Task KickoffLostResultBecomesUnknownAndNeverReplaysTheReservedCall()
    {
        var fixture = new Fixture(pristine: true);
        await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        fixture.Store.BeforeWrite = checkpoint =>
        {
            if (checkpoint.Kickoff?.State == ComicPreparationState.Completed)
                throw new IOException("Synthetic result write interruption.");
        };
        await Assert.ThrowsAsync<IOException>(() => fixture.Worker(model).ProcessAsync(fixture.Message, default));
        fixture.Store.BeforeWrite = null;
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        fixture.Clock.Advance(ComicPreparationCheckpoint.StageDuration);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        Assert.Equal(ComicPreparationState.Unknown, (await fixture.ReadAsync()).Kickoff!.State);
        Assert.Null((await fixture.ReadAsync()).Kickoff!.Cast);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Equal(1, model.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task KickoffProviderOrFormatFailureLeavesProjectUntouchedAndCanExplicitlyRetry(bool provider)
    {
        var fixture = new Fixture(pristine: true);
        var original = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        using var model = new Model((_, _) => Task.FromResult(provider
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
            {
                Content = JsonContent.Create(new { error = new { message = "Synthetic unavailable service" } })
            }
            : Reply("{invalid")));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var failed = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(ComicPreparationState.Failed, failed.State);
        Assert.Equal(provider ? "provider-failed" : "invalid-output", failed.Reason);
        Assert.Equal(provider ? 1 : 2, failed.ReservedCalls);
        Assert.Equal(provider ? 1 : 2, model.Calls);
        Assert.Equal(failed.Reason, ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.Reason);
        Assert.Null(failed.Proposal);
        Assert.Null(failed.Cast);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Null(fixture.Store.Project.ComicStoryboardJson);
        Assert.Empty(fixture.Store.Project.Characters);
        var retry = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        Assert.NotEqual(original.Id, retry.Id);
        Assert.Equal(ComicPreparationState.Queued, retry.State);
        Assert.Equal(0, retry.ReservedCalls);
    }

    [Theory]
    [InlineData("filter")]
    [InlineData("refusal")]
    [InlineData("http filter")]
    public async Task KickoffRefusalPersistsExplicitReasonWithoutRepairOrRepeatingOnRedelivery(string refusal)
    {
        var fixture = new Fixture(pristine: true);
        await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default);
        using var model = new Model((_, _) => Task.FromResult(refusal == "http filter"
            ? new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = JsonContent.Create(new { error = new { code = "content_filter", message = "Synthetic content_filter rejection" } })
            }
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id = "test", @object = "chat.completion", created = 1, model = "test-model",
                    choices = new[] { new { index = 0, finish_reason = refusal == "filter" ? "content_filter" : "stop",
                        message = new { role = "assistant", content = (string?)null,
                            refusal = refusal == "refusal" ? "Synthetic refusal" : null } } }
                })
            }));
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        await fixture.Worker(model).ProcessAsync(fixture.Message, default);
        var failed = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(ComicPreparationState.Failed, failed.State);
        Assert.Equal("content-safety-rejected", failed.Reason);
        Assert.Equal(failed.Reason, ComicPreparationCheckpoint.Read(fixture.Store.Project).Kickoff!.Reason);
        Assert.Equal(1, failed.ReservedCalls);
        Assert.Equal(1, model.Calls);
        Assert.Null(failed.Proposal);
        Assert.Null(failed.Cast);
        Assert.Null(fixture.Store.Project.ComicScriptJson);
        Assert.Null(fixture.Store.Project.ComicStoryboardJson);
        Assert.Empty(fixture.Store.Project.Characters);
    }

    [Fact]
    public async Task KickoffUnconfirmedDispatchCanBeRedispatchedWithoutGrantingANewDeadlineOrStage()
    {
        var fixture = new Fixture(pristine: true);
        fixture.Sender.ThrowOnSend = true;
        var original = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        Assert.Equal(ComicPreparationState.DispatchUnconfirmed, original.State);
        Assert.Equal(original.Id, (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!.Id);
        Assert.Single(fixture.Sender.Messages);
        fixture.Sender.ThrowOnSend = false;
        var retry = (await fixture.Api.RetryDispatchAsync(Owner, fixture.Id, original.Id, default))!;
        Assert.Equal(original.Id, retry.Id);
        Assert.Equal(original.Deadline, retry.Deadline);
        Assert.Equal(2, retry.DispatchAttempts);
        using var model = new Model((_, _) => Task.FromResult(Reply(ValidKickoff)));
        await fixture.Worker(model).ProcessAsync(fixture.Sender.Messages[0].Body.ToObjectFromJson<MaiImageGenerator.Shared.Messages.ComicPreparationMessage>()!, default);
        Assert.Equal(ComicPreparationState.Completed, (await fixture.ReadAsync()).Kickoff!.State);
        Assert.Equal(1, model.Calls);
    }

    [Fact]
    public async Task KickoffStaleCompletionCannotOverwriteANewerRetryStage()
    {
        var fixture = new Fixture(pristine: true);
        var original = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!;
        var message = fixture.Message;
        Guid? replacement = null;
        using var model = new Model(async (_, _) =>
        {
            // The old lease has expired; only an explicit owner action may grant another stage.
            fixture.Clock.Advance(ComicPreparationCheckpoint.StageDuration);
            replacement = (await fixture.Api.StartKickoffAsync(Owner, fixture.Id, KickoffRequest, default))!.Id;
            return Reply(ValidKickoff);
        });
        await fixture.Worker(model).ProcessAsync(message, default);
        Assert.NotEqual(original.Id, replacement);
        var status = (await fixture.ReadAsync()).Kickoff!;
        Assert.Equal(replacement, status.Id);
        Assert.Equal(ComicPreparationState.Queued, status.State);
        Assert.Null(status.Cast);
        Assert.Null(status.Proposal);
    }

    [Theory]
    [InlineData("context")]
    [InlineData("characters")]
    [InlineData("audience")]
    [InlineData("template")]
    public async Task KickoffRejectsOversizedOrUnsupportedInputsBeforeDispatch(string failure)
    {
        var fixture = new Fixture(pristine: true);
        if (failure == "context") fixture.Store.Project.Context = new string('x', 32 * 1024);
        if (failure == "characters")
            fixture.Store.Project.Characters = Enumerable.Range(0, 33).Select(i => new ProjectCharacter { Id = $"{i}", Name = $"Name {i}" }).ToList();
        var request = failure switch
        {
            "audience" => KickoffRequest with { Audience = new string('a', 201) },
            "template" => KickoffRequest with { Template = (BoardTemplate)999 },
            _ => KickoffRequest
        };
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.Api.StartKickoffAsync(Owner, fixture.Id, request, default));
        Assert.Empty(fixture.Sender.Messages);
        Assert.Null((await fixture.ReadAsync()).Kickoff);
    }

    [Fact]
    public void SchemaOneCheckpointsWithoutKickoffStillReadAndSlotsStayIndependent()
    {
        var creator = new ComicPreparationStage(Guid.NewGuid(), ComicPreparationKind.Creator, 0, DateTimeOffset.UtcNow);
        var review = new ComicPreparationStage(Guid.NewGuid(), ComicPreparationKind.Review, 1, DateTimeOffset.UtcNow);
        var json = JsonSerializer.Serialize(new { schemaVersion = 1, creator, review }, JsonSerializerOptions.Web);
        var checkpoint = ComicPreparationCheckpoint.Read(new() { ComicPreparationJson = json });
        Assert.Null(checkpoint.Kickoff);
        var kickoff = new ComicPreparationStage(Guid.NewGuid(), ComicPreparationKind.Kickoff, 0, DateTimeOffset.UtcNow);
        var updated = checkpoint.With(kickoff);
        Assert.Equal(creator.Id, updated.Creator!.Id);
        Assert.Equal(review.Id, updated.Review!.Id);
        Assert.Equal(kickoff.Id, updated.Find(kickoff.Id)!.Id);
        Assert.Equal(1, updated.SchemaVersion);
        Assert.Throws<InvalidDataException>(() => updated.With(kickoff with { Kind = (ComicPreparationKind)999 }));
    }

    private static readonly string ValidKickoff = JsonSerializer.Serialize(new
    {
        cast = new[] { new { key = "lea", name = "Léa" } },
        proposals = new[]
        {
            new { storyPromise = "Restore the beacon.", ending = "The beacon shines.", scenes = new[]
            {
                new { panels = Enumerable.Range(1, 3).Select(number => new
                {
                    depictedInstant = $"Pier {number}", visibleAction = "Léa raises the lamp.", framing = "Close-up",
                    readerTakeaway = "The harbor is closer to safety.",
                    characters = new[] { new { characterId = "lea", position = "left" } },
                    dialogue = new[] { new { speakerId = "lea", text = "There!" } }
                }) }
            } }
        }
    }, new JsonSerializerOptions(JsonSerializerOptions.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}
