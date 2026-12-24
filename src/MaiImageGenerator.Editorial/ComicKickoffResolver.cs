using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Editorial;

public sealed record CastOutput(string? Key, string? Name);
public sealed record ComicKickoffResult(IReadOnlyList<ComicKickoffCastMember> Cast, ComicScriptDraft Script);

public static class ComicKickoffResolver
{
    public static ComicKickoffResult Resolve(
        IReadOnlyList<CastOutput?> cast, ComicScriptDraft draft, IReadOnlyList<ProjectCharacter> existing, Guid stageId)
    {
        var members = cast.Select(item => (Key: item?.Key, Name: CharacterName.Normalize(item?.Name))).ToArray();
        var existingIds = existing.Select(character => character.Id).ToHashSet(StringComparer.Ordinal);
        var names = members.Select(member => member.Name)
            .Concat(existing.Select(character => CharacterName.Canonicalize(character.Name))).ToArray();
        if (stageId == Guid.Empty || members.Length > 6 ||
            members.Any(member => member.Key is not { Length: > 0 and <= 24 } key ||
                key.Any(c => c is < 'a' or > 'z') || member.Name is null || existingIds.Contains(key)) ||
            members.Select(member => member.Key).Distinct(StringComparer.Ordinal).Count() != members.Length ||
            existingIds.Count != existing.Count ||
            names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
            throw new FormatException("The cast is invalid.");

        // Stage-scoped IDs are stable even if a conditional checkpoint write must be retried.
        var ids = members.ToDictionary(member => member.Key!, member =>
            new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{stageId:N}:{member.Key}")).AsSpan(0, 16)).ToString("N"),
            StringComparer.Ordinal);
        if (ids.Values.Any(existingIds.Contains) || ids.Values.Distinct(StringComparer.Ordinal).Count() != ids.Count)
            throw new FormatException("The cast IDs collide.");
        foreach (var character in existing)
            ids.Add(character.Id, character.Id);

        // Do not mutate a candidate while validating it.
        var script = JsonSerializer.Deserialize<ComicScriptDraft>(
            JsonSerializer.Serialize(draft, JsonSerializerOptions.Web), JsonSerializerOptions.Web)!;
        string Map(string id) => ids.TryGetValue(id, out var final)
            ? final : throw new FormatException("The script contains an unknown character.");
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var panel in script.Scenes.SelectMany(scene => scene.Panels))
        {
            foreach (var character in panel.Characters)
                used.Add(character.CharacterId = Map(character.CharacterId));
            foreach (var line in panel.Dialogue ?? [])
            {
                used.Add(line.SpeakerId = Map(line.SpeakerId));
                if (!panel.Characters.Any(character => character.CharacterId == line.SpeakerId))
                    throw new FormatException("Every speaker must be linked to its panel.");
            }
        }
        if (members.Any(member => !used.Contains(ids[member.Key!])))
            throw new FormatException("A cast member does not appear in any panel.");
        if (ComicScriptValidator.FindError(script, ids.Values) is { } error)
            throw new FormatException(error);
        var resolved = members.Select(member => new ComicKickoffCastMember(ids[member.Key!], member.Name!, true))
            .Concat(existing.Where(character => used.Contains(character.Id))
                .OrderBy(character => character.Id, StringComparer.Ordinal)
                .Select(character => new ComicKickoffCastMember(character.Id, character.Name, false))).ToArray();
        return new(resolved, script);
    }
}

internal static class CharacterName
{
    internal static string Canonicalize(string raw)
    {
        try
        {
            return string.Join(' ', raw.Normalize(NormalizationForm.FormC)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
        catch (ArgumentException error)
        {
            throw new FormatException("The cast name is invalid.", error);
        }
    }

    internal static string? Normalize(string? raw)
    {
        if (raw is null || raw.Any(char.IsControl))
            return null;
        var name = Canonicalize(raw);
        return name is { Length: > 0 and <= 40 } &&
            name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '\'' or '’' or '-' or '.') ? name : null;
    }
}
