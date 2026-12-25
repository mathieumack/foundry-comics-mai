using System.Security.Cryptography;
using System.Text;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Editorial;

public sealed record BookKickoffChapter(
    string? Title, string? Summary, string? CharacterEvents, string? Continuity,
    string? IllustrationScene, string[]? Characters);

public sealed record BookKickoffResult(
    IReadOnlyList<ProjectCharacter> NewCharacters, IReadOnlyList<BookChapter> Chapters);

public static class BookKickoffResolver
{
    public static BookKickoffResult Resolve(
        IReadOnlyList<CastOutput?> cast, IReadOnlyList<BookKickoffChapter?> chapters,
        IReadOnlyList<ProjectCharacter> existing, string requestId, int chapterCount)
    {
        if (!Guid.TryParseExact(requestId, "N", out _) || chapterCount is < 1 or > 30 ||
            chapters.Count != chapterCount)
            throw new FormatException("The book kickoff requires the requested number of chapters.");

        var members = cast.Select(item => (Key: item?.Key, Name: CharacterName.Normalize(item?.Name))).ToArray();
        var existingIds = existing.Select(character => character.Id).ToHashSet(StringComparer.Ordinal);
        var names = members.Select(member => member.Name)
            .Concat(existing.Select(character => CharacterName.Canonicalize(character.Name))).ToArray();
        if (members.Length > 6 ||
            members.Any(member => member.Key is not { Length: > 0 and <= 24 } key ||
                key.Any(c => c is < 'a' or > 'z') || member.Name is null || existingIds.Contains(key)) ||
            members.Select(member => member.Key).Distinct(StringComparer.Ordinal).Count() != members.Length ||
            existingIds.Count != existing.Count ||
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            throw new FormatException("The book cast is invalid.");

        string StableId(string key) => new Guid(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{requestId}:{key}")).AsSpan(0, 16)).ToString("N");
        var ids = members.ToDictionary(member => member.Key!, member => StableId(member.Key!), StringComparer.Ordinal);
        if (ids.Values.Any(existingIds.Contains) || ids.Values.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new FormatException("The book cast IDs collide.");
        foreach (var character in existing)
            ids.Add(character.Id, character.Id);

        var used = new HashSet<string>(StringComparer.Ordinal);
        var resolved = chapters.Select((chapter, index) =>
        {
            if (chapter is null || string.IsNullOrWhiteSpace(chapter.Title) ||
                string.IsNullOrWhiteSpace(chapter.Summary) || string.IsNullOrWhiteSpace(chapter.CharacterEvents) ||
                string.IsNullOrWhiteSpace(chapter.Continuity) || chapter.Characters is null ||
                chapter.IllustrationScene?.Length > 1500 ||
                chapter.Characters.Distinct(StringComparer.Ordinal).Count() != chapter.Characters.Length)
                throw new FormatException("A book kickoff chapter is invalid.");

            var characters = chapter.Characters.Select(key =>
                key is not null && ids.TryGetValue(key, out var id)
                    ? id : throw new FormatException("A chapter contains an unknown character.")).ToList();
            used.UnionWith(characters);
            return new BookChapter
            {
                Id = StableId($"chapter:{index + 1}"),
                Number = index + 1,
                Title = chapter.Title.Trim(),
                Summary = chapter.Summary.Trim(),
                CharacterEvents = chapter.CharacterEvents.Trim(),
                Continuity = chapter.Continuity.Trim(),
                ImagePrompt = string.IsNullOrWhiteSpace(chapter.IllustrationScene) ? null : chapter.IllustrationScene.Trim(),
                CharacterIds = characters,
                ProseStatus = GenerationStatus.Pending,
                ImageStatus = GenerationStatus.Pending
            };
        }).ToArray();
        if (members.Any(member => !used.Contains(ids[member.Key!])))
            throw new FormatException("A cast member does not appear in any chapter.");

        return new(members.Select(member => new ProjectCharacter
            { Id = ids[member.Key!], Name = member.Name! }).ToArray(), resolved);
    }
}
