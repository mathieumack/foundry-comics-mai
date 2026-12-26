using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Tests;

public sealed class StudioChangePolicyTests
{
    [Theory]
    [InlineData(ChangeRisk.Read, null, ChangeDecision.Run)]
    [InlineData(ChangeRisk.Read, 0, ChangeDecision.Run)]
    [InlineData(ChangeRisk.Read, 1, ChangeDecision.Run)]
    [InlineData(ChangeRisk.Light, null, ChangeDecision.ApplyWithUndo)]
    [InlineData(ChangeRisk.Light, 0, ChangeDecision.ApplyWithUndo)]
    [InlineData(ChangeRisk.Light, 1, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Large, null, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Large, 0, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Large, 1, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Paid, null, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Paid, 0, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Paid, 1, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Destructive, null, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Destructive, 0, ChangeDecision.AskAuthor)]
    [InlineData(ChangeRisk.Destructive, 1, ChangeDecision.AskAuthor)]
    public void Decide_CoversRiskAndImpact(ChangeRisk risk, int? images, ChangeDecision expected)
    {
        var impact = images is { } count ? new ChangeImpact([], count) : null;
        var change = new ChangeRecord(
            Guid.NewGuid(), Guid.NewGuid(), "test", risk, new("panel", "1", "Panel 1"),
            new(null, null, null, null), [], impact, ChangeState.Proposed, DateTimeOffset.UtcNow, null);

        Assert.Equal(expected, ChangePolicy.Decide(change));
    }
}
