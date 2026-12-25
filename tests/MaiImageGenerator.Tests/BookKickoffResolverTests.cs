using System.Text.Json;
using MaiImageGenerator.Editorial;
using MaiImageGenerator.Shared.Data.Entities;
using MaiImageGenerator.Shared.Messages;

namespace MaiImageGenerator.Tests;

public sealed class BookKickoffResolverTests
{
    private const string RequestId = "11111111111111111111111111111111";
    private static readonly BookKickoffChapter Chapter =
        new("Arrival", "A visitor arrives.", "The visitor trusts the keeper.", "Keep the beacon lit.", "A visitor at the beacon.", ["visitor"]);

    [Fact]
    public void ResolvesStableCastChaptersScenesAndExistingLinksWithoutMutatingInputs()
    {
        var existing = new ProjectCharacter { Id = "keeper-id", Name = "Keeper", References = [new() { Id = "photo" }] };
        var source = Chapter with { Characters = ["visitor", existing.Id] };
        BookKickoffResult Run(string id) => BookKickoffResolver.Resolve([new("visitor", "  Léa  ")], [source], [existing], id, 1);
        var first = Run(RequestId);
        var replay = Run(RequestId);
        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(replay));
        Assert.NotEqual(first.NewCharacters[0].Id, Run("22222222222222222222222222222222").NewCharacters[0].Id);
        Assert.NotEqual(first.Chapters[0].Id, Run("22222222222222222222222222222222").Chapters[0].Id);
        Assert.Equal("Léa", first.NewCharacters[0].Name);
        Assert.Equal([first.NewCharacters[0].Id, "keeper-id"], first.Chapters[0].CharacterIds);
        Assert.Equal(Chapter.IllustrationScene, first.Chapters[0].ImagePrompt);
        Assert.Null(first.Chapters[0].Prose);
        Assert.Null(first.Chapters[0].ImageBlobName);
        Assert.Equal(["visitor", "keeper-id"], source.Characters);
        Assert.Equal("photo", Assert.Single(existing.References).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Name\n")]
    [InlineData("Name\u0000")]
    [InlineData("Name/Other")]
    [InlineData("Name<>")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void RejectsInvalidNames(string name) =>
        Assert.Throws<FormatException>(() => BookKickoffResolver.Resolve([new("visitor", name)], [Chapter], [], RequestId, 1));

    [Theory]
    [InlineData("")]
    [InlineData("Visitor")]
    [InlineData("visitor1")]
    [InlineData("visitor-key")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void RejectsInvalidKeys(string key) =>
        Assert.Throws<FormatException>(() => BookKickoffResolver.Resolve([new(key, "Visitor")], [Chapter], [], RequestId, 1));

    [Fact]
    public void RejectsDuplicateKeysNamesExistingNamesAndExcessCast()
    {
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "First"), new("visitor", "Second")]));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "First"), new("other", "first")]));
        Assert.Throws<FormatException>(() => BookKickoffResolver.Resolve([new("visitor", "Keeper")], [Chapter],
            [new() { Id = "keeper-id", Name = "keeper" }], RequestId, 1));
        Assert.Throws<FormatException>(() => Resolve(Enumerable.Range(0, 7)
            .Select(index => (CastOutput?)new CastOutput($"member{(char)('a' + index)}", $"Member {index}")).ToArray()));
        Assert.Throws<FormatException>(() => Resolve([null]));
    }

    [Fact]
    public void RejectsUnknownUnusedDuplicateReferencesAndInvalidChapters()
    {
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Characters = ["unknown"] }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Characters = [] }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Characters = ["visitor", "visitor"] }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Title = "" }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Summary = " " }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { CharacterEvents = null }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { Continuity = "" }));
        Assert.Throws<FormatException>(() => Resolve([new("visitor", "Visitor")], Chapter with { IllustrationScene = new('x', 1501) }));
        Assert.Throws<FormatException>(() => BookKickoffResolver.Resolve([], [], [], RequestId, 1));
    }

    [Fact]
    public void EmptyCastAndSceneAreAllowedAndOldMessagesAndDocumentsKeepDefaults()
    {
        var result = Resolve([], Chapter with { Characters = [], IllustrationScene = " " });
        Assert.Empty(result.NewCharacters);
        Assert.Empty(result.Chapters[0].CharacterIds);
        Assert.Null(result.Chapters[0].ImagePrompt);
        Assert.False(JsonSerializer.Deserialize<BookPlanGenerationRequestMessage>("""{"chapterCount":8}""", JsonSerializerOptions.Web)!.Kickoff);
        var project = JsonSerializer.Deserialize<ProjectDocument>("""{"bookPlan":{"chapters":[{"title":"Old"}]}}""", JsonSerializerOptions.Web)!;
        Assert.False(project.BookPlan!.Kickoff);
        Assert.Null(project.BookPlan.KickoffAppliedAt);
        Assert.Empty(project.BookPlan.Chapters[0].CharacterIds);
    }

    private static BookKickoffResult Resolve(IReadOnlyList<CastOutput?> cast, BookKickoffChapter? chapter = null) =>
        BookKickoffResolver.Resolve(cast, [chapter ?? Chapter], [], RequestId, 1);
}
