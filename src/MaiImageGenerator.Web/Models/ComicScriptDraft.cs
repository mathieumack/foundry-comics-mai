namespace MaiImageGenerator.Web.Models;

public sealed record ComicScriptDraft
{
    public int SchemaVersion { get; init; } = 1;
    public int Revision { get; init; }
    public ComicScriptBrief Brief { get; init; } = new();
    public string? StoryPromise { get; set; }
    public string? Ending { get; set; }
    public List<ComicScriptScene> Scenes { get; init; } = [];

    public static ComicScriptDraft Start(
        string? idea, BoardTemplate template, GenerationResponse? board, IReadOnlyList<CharacterDraft> characters)
    {
        var source = board?.Panels.OrderBy(panel => panel.Number).ToArray();
        var format = (board?.Template ?? template) switch
        {
            BoardTemplate.Storyline => ComicScriptFormat.Strip,
            BoardTemplate.Dynamic1 or BoardTemplate.Dynamic2 => ComicScriptFormat.DynamicPage,
            _ => ComicScriptFormat.Page
        };
        var count = source?.Length ?? (int)format;
        var scene = new ComicScriptScene { Id = Guid.NewGuid(), Order = 1 };
        var ids = characters.Select(character => character.Id).ToHashSet(StringComparer.Ordinal);
        for (var index = 0; index < count; index++)
        {
            var panel = source?[index];
            scene.Panels.Add(new()
            {
                Id = Guid.NewGuid(),
                Order = index + 1,
                ImagePrompt = panel?.Prompt,
                Characters = panel?.CharacterIds.Distinct(StringComparer.Ordinal).Where(ids.Contains)
                    .Select(id => new ComicScriptCharacter { CharacterId = id }).ToList() ?? []
            });
        }
        return new()
        {
            Brief = new()
            {
                Idea = idea,
                Format = count == (int)format ? format : ComicScriptFormat.Custom,
                TargetPanelCount = count
            },
            Scenes = [scene]
        };
    }
}

public sealed record ComicScriptProposalRequest(
    int SchemaVersion,
    int Revision,
    ComicScriptBrief Brief,
    IReadOnlyList<string> CharacterIds,
    ComicScriptProposalSummary? AlternativeTo = null);

public sealed record ComicScriptProposalSummary(string StoryPromise, string Ending);

public sealed class ComicScriptBrief
{
    public string? Idea { get; set; }
    public string Audience { get; set; } = "General audience";
    public string GenreTone { get; set; } = "Adventure";
    public ComicScriptFormat Format { get; set; } = ComicScriptFormat.Page;
    public int TargetPanelCount { get; set; } = 6;
    public ComicReadingDirection ReadingDirection { get; set; }
}

public enum ComicScriptFormat { Custom = 0, Strip = 3, DynamicPage = 5, Page = 6 }
public enum ComicReadingDirection { LeftToRight, RightToLeft }

public sealed class ComicScriptScene
{
    public Guid Id { get; init; }
    public int Order { get; set; }
    public string? Goal { get; set; }
    public string? Obstacle { get; set; }
    public string? Change { get; set; }
    public List<ComicScriptPanel> Panels { get; init; } = [];
}

public sealed class ComicScriptPanel
{
    public Guid Id { get; init; }
    public int Order { get; set; }
    public string? DepictedInstant { get; set; }
    public string? VisibleAction { get; set; }
    public string? ReaderTakeaway { get; set; }
    public string? NarrativeFunction { get; set; }
    public string? Framing { get; set; }
    public List<ComicScriptCharacter> Characters { get; init; } = [];
    public string? Continuity { get; set; }
    public List<ComicScriptLine>? Dialogue { get; set; }
    public string? Transition { get; set; }
    public string? ImagePrompt { get; set; }
}

public sealed class ComicScriptCharacter
{
    public string CharacterId { get; set; } = string.Empty;
    public string? Position { get; set; }
}

public sealed class ComicScriptLine
{
    public int Order { get; set; }
    public string SpeakerId { get; set; } = string.Empty;
    public string Text { get; set; } = string.Empty;
}
