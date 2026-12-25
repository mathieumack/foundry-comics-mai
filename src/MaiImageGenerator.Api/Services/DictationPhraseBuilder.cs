using System.Text;
using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Services;

public static class DictationPhraseBuilder
{
    private static readonly string[] Glossary =
    [
        "bande dessinée", "planche", "case", "vignette", "bulle", "phylactère", "onomatopée",
        "cadrage", "plan large", "gros plan", "contre-plongée", "hors-champ", "storyboard", "scénario", "dialogue"
    ];

    public static IReadOnlyList<string> Build(string? title, IEnumerable<string> names, DictationOptions options)
        => BuildCore(title, names, [], options);

    public static IReadOnlyList<string> Build(ProjectDocument project, DictationOptions options)
        => BuildCore(project.Title, project.Characters.Select(character => character.Name),
            project.Type == ProjectType.Book
                ? Words(project.Context).Concat(project.BookPlan?.Chapters.SelectMany(chapter => Words(chapter.Title)) ?? [])
                : [], options);

    private static IEnumerable<string> Words(string? value) =>
        (value ?? "").Split([' ', '.', ',', ';', ':', '!', '?'], StringSplitOptions.RemoveEmptyEntries);

    private static IReadOnlyList<string> BuildCore(string? title, IEnumerable<string> names,
        IEnumerable<string> additional, DictationOptions options)
    {
        var limit = Math.Min(options.MaxPhrases, options.Model == "MAI-Transcribe-2" ? 200 : 500);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var candidate in names.Concat(Words(title)).Concat(additional).Concat(Glossary))
        {
            if (candidate.Any(char.IsControl)) continue;
            var phrase = candidate.Trim().Normalize(NormalizationForm.FormC);
            if (phrase.Length is 0 or > 64 || !seen.Add(phrase)) continue;
            if (result.Count >= limit) break;
            result.Add(phrase);
        }
        return result;
    }
}
