using System.Text.Json;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public static class VisualBibleStorage
{
    public static VisualBible Read(ProjectDocument project)
    {
        if (project.VisualBibleJson is not { } json)
            return new(VisualBible.CurrentSchemaVersion, 0, []);
        var bible = JsonSerializer.Deserialize<VisualBible>(json, JsonSerializerOptions.Web);
        return bible is { SchemaVersion: VisualBible.CurrentSchemaVersion, Revision: > 0 }
            ? bible
            : throw new InvalidDataException("This visual bible uses an unsupported schema.");
    }

    public static IEnumerable<string> ReferenceIds(ProjectDocument project) =>
        Read(project).Entries.SelectMany(entry => entry.References).Select(reference => reference.Id);
}
