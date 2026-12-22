using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Contracts;

public enum ComicPacingKind { Fast = 1, Suspense, Emotion }

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComicPacingOption(ComicPacingKind Kind, [property: JsonRequired] BoardTemplate Template,
    IReadOnlyList<Guid> PanelIds);

public sealed record ComicPacingOptions(Guid ProjectId, int ScriptRevision, int StoryboardRevision,
    ComicReadingDirection ReadingDirection, IReadOnlyList<ComicPacingOption> Options, string PreviewVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComicPacingRevision([property: JsonRequired] int ScriptRevision,
    [property: JsonRequired] int StoryboardRevision, string PreviewVersion);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ComicPacingRemap(Guid PanelId, int Slot);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ApplyComicPacingRequest(ComicPacingRevision Revision, ComicPacingOption Option,
    IReadOnlyList<ComicPacingRemap> Remaps, IReadOnlyList<Guid> ConfirmedDiscardedPanelIds);
