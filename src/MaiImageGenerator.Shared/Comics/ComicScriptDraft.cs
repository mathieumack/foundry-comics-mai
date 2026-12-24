using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Shared.Comics;

public sealed record ComicScriptDraft
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;
    public int Revision { get; init; }
    public ComicScriptBrief Brief { get; init; } = new();
    public string? StoryPromise { get; set; }
    public string? Ending { get; set; }
    public List<ComicScriptScene> Scenes { get; init; } = [];
}

public sealed class ComicScriptBrief
{
    public static ComicScriptBrief FromTemplate(string? idea, BoardTemplate template) => new()
    {
        Idea = idea?.Trim(),
        Format = template switch
        {
            BoardTemplate.Storyline => ComicScriptFormat.Strip,
            BoardTemplate.Dynamic1 or BoardTemplate.Dynamic2 => ComicScriptFormat.DynamicPage,
            BoardTemplate.Standard => ComicScriptFormat.Page,
            _ => throw new ArgumentOutOfRangeException(nameof(template))
        },
        TargetPanelCount = BoardTemplateDefinitions.Get(template).Slots.Count
    };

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
