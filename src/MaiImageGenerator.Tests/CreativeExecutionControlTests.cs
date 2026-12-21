using System.Text.Json;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Services;

namespace MaiImageGenerator.Tests;

public sealed class CreativeExecutionControlTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T12:00:00Z");

    [Fact]
    public void Recovery_DoesNotResetPersistedReservations_AndStopsAtExactLimit()
    {
        var document = new GenerationDocument();
        var execution = CreativeExecutionControl.GetOrCreate(document, "candidate", "panel", Now);
        execution.MaxInvocations = 2;
        CreativeExecutionControl.Start(execution, Now);
        CreativeExecutionControl.ReserveInvocation(execution, Now);
        CreativeExecutionControl.Finish(execution, CreativeExecutionState.Suspended, Now, "canceled");
        var restored = JsonSerializer.Deserialize<GenerationDocument>(JsonSerializer.Serialize(document))!;
        execution = CreativeExecutionControl.GetOrCreate(restored, "candidate", "panel", Now);
        CreativeExecutionControl.Start(execution, Now);
        CreativeExecutionControl.ReserveInvocation(execution, Now);
        var limit = Assert.Throws<CreativeExecutionLimitException>(() =>
            CreativeExecutionControl.ReserveInvocation(execution, Now));
        Assert.Equal("invocation-limit", limit.Reason);
        Assert.Equal(2, execution.ReservedInvocations);
        Assert.Equal(2, execution.StartedAttempts);
    }

    [Fact]
    public void RepeatedRecovery_StopsBeforeSixthAttempt_EvenWithoutProviderCalls()
    {
        var execution = CreativeExecutionControl.GetOrCreate(new(), "board", "board", Now);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            CreativeExecutionControl.Start(execution, Now);
            CreativeExecutionControl.Finish(execution, CreativeExecutionState.Suspended, Now);
        }
        Assert.Equal("attempt-limit", Assert.Throws<CreativeExecutionLimitException>(() =>
            CreativeExecutionControl.Start(execution, Now)).Reason);
        Assert.Equal(5, execution.StartedAttempts);
        Assert.Equal(CreativeExecutionState.NeedsIntervention, execution.State);
        Assert.Equal(0, execution.ReservedInvocations);
    }

    [Fact]
    public void CandidateCannotApproveItself_OrRunAfterReview()
    {
        var document = new GenerationDocument();
        var execution = CreativeExecutionControl.GetOrCreate(document, "candidate", "panel", Now);
        Assert.Throws<InvalidOperationException>(() => CreativeExecutionControl.Accept(document, "candidate", Now));
        CreativeExecutionControl.Start(execution, Now);
        Assert.Throws<InvalidOperationException>(() =>
            CreativeExecutionControl.Finish(execution, CreativeExecutionState.Accepted, Now));
        CreativeExecutionControl.Finish(execution, CreativeExecutionState.AwaitingReview, Now);
        Assert.Throws<CreativeExecutionLimitException>(() => CreativeExecutionControl.Start(execution, Now));
        CreativeExecutionControl.Accept(document, "candidate", Now);
        Assert.Equal(CreativeExecutionState.Accepted, execution.State);
    }

    [Fact]
    public void CompositionHasNoModelBudget_AndUnsupportedPolicyFailsClosed()
    {
        var document = new GenerationDocument();
        var execution = CreativeExecutionControl.GetOrCreate(document, "compose", "compose", Now);
        CreativeExecutionControl.Start(execution, Now);
        Assert.Throws<CreativeExecutionLimitException>(() => CreativeExecutionControl.ReserveInvocation(execution, Now));
        execution.Version = 99;
        Assert.Throws<InvalidDataException>(() =>
            CreativeExecutionControl.GetOrCreate(document, "compose", "compose", Now));
    }

    [Theory]
    [InlineData(CreativeExecutionState.Ready)]
    [InlineData(CreativeExecutionState.Running)]
    [InlineData(CreativeExecutionState.Suspended)]
    public void EnclosingRunStop_RetainsCountersWithoutInventingWork(CreativeExecutionState state)
    {
        var execution = CreativeExecutionControl.GetOrCreate(new(), "candidate", "panel", Now);
        execution.State = state;
        execution.ReservedInvocations = 2;
        execution.StartedAttempts = 1;
        CreativeExecutionControl.RequireIntervention(execution, Now, "run-deadline");
        Assert.Equal(CreativeExecutionState.NeedsIntervention, execution.State);
        Assert.Equal("run-deadline", execution.StopReason);
        Assert.Equal(2, execution.ReservedInvocations);
        Assert.Equal(1, execution.StartedAttempts);
    }

    [Theory]
    [InlineData(CreativeExecutionState.AwaitingReview)]
    [InlineData(CreativeExecutionState.Accepted)]
    [InlineData(CreativeExecutionState.Completed)]
    public void EnclosingRunStop_CannotRevokeReviewedOrAcceptedWork(CreativeExecutionState state)
    {
        var execution = CreativeExecutionControl.GetOrCreate(new(), "candidate", "panel", Now);
        execution.State = state;
        Assert.Throws<InvalidOperationException>(() =>
            CreativeExecutionControl.RequireIntervention(execution, Now, "run-deadline"));
        Assert.Equal(state, execution.State);
    }

    [Fact]
    public void ContextBuilder_SelectsOnlyRelevantFrozenIdentity_AndEnforcesExactBounds()
    {
        var snapshot = new GenerationInputSnapshot
        {
            Context = new string('c', BoardContextBuilder.MaxContextCharacters),
            Panels = [new() { Number = 1, Prompt = new string('p', BoardContextBuilder.MaxPromptCharacters), CharacterIds = ["hero"] }],
            Characters = [new() { Id = "hero", Name = "Locked identity" }, new() { Id = "other", Name = "Not in this scene" }]
        };
        var context = BoardContextBuilder.Build(snapshot, 1);
        Assert.Equal("hero", Assert.Single(context.Characters).Id);
        Assert.Equal(BoardContextBuilder.Version, context.Version);
        Assert.Throws<InvalidDataException>(() =>
            BoardContextBuilder.Build(snapshot, 1, new string('p', BoardContextBuilder.MaxPromptCharacters + 1)));
        snapshot.Panels[0].CharacterIds.Add("missing");
        Assert.Throws<InvalidDataException>(() => BoardContextBuilder.Build(snapshot, 1));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ContextBuilder_RejectsAmbiguousIdentityAndPanelMembership(bool duplicatePanel)
    {
        var snapshot = new GenerationInputSnapshot
        {
            Panels = [new() { Number = 1, Prompt = "Scene", CharacterIds = ["hero"] }],
            Characters = [new() { Id = "hero", Name = "Identity" }]
        };
        if (duplicatePanel) snapshot.Panels.Add(new() { Number = 1, Prompt = "Other scene" });
        else snapshot.Characters.Add(new() { Id = "hero", Name = "Conflicting identity" });
        Assert.Throws<InvalidDataException>(() => BoardContextBuilder.Build(snapshot, 1));
    }
}
