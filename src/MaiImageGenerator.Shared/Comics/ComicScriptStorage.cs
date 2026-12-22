using System.Text;
using System.Text.Json;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MaiImageGenerator.Shared.Comics;

public static class ComicScriptStorage
{
    public static ComicScriptDraft? Read(ProjectDocument project) =>
        project.ComicScriptJson is { } json
            ? JsonSerializer.Deserialize<ComicScriptDraft>(json, JsonSerializerOptions.Web)
            : null;

    public static bool Matches(ProjectDocument project, int revision) => Read(project) switch
    {
        null => revision == 0,
        { SchemaVersion: ComicScriptDraft.CurrentSchemaVersion } script => script.Revision == revision,
        _ => false
    };

    public static void EnsureRevision(ProjectDocument project, int revision)
    {
        if (!Matches(project, revision))
            throw new DbUpdateConcurrencyException();
    }

    public static string Serialize(ComicScriptDraft draft)
    {
        var json = JsonSerializer.Serialize(draft, JsonSerializerOptions.Web);
        if (Encoding.UTF8.GetByteCount(json) > 128 * 1024)
            throw new ArgumentException("The comic script is too long. Shorten it before saving.");
        return json;
    }
}
