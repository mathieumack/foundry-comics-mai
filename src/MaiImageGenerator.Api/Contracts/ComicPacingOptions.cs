using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Contracts;

public enum ComicPacingKind { Fast = 1, Suspense, Emotion }

public sealed record ComicPacingOption(ComicPacingKind Kind, BoardTemplate Template, IReadOnlyList<Guid> PanelIds);

public sealed record ComicPacingOptions(Guid ProjectId, int ScriptRevision, int StoryboardRevision,
    ComicReadingDirection ReadingDirection, IReadOnlyList<ComicPacingOption> Options);
