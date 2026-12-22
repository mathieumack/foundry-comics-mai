using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Api.Contracts;

public sealed record ContinuityVersion(
    [property: JsonRequired] int SchemaVersion, [property: JsonRequired] int Revision,
    [property: JsonRequired] int ScriptRevision, [property: JsonRequired] int BibleRevision);

public sealed record SaveComicContinuityRequest(ContinuityVersion Version, IReadOnlyList<PanelContinuity> States);
public sealed record DecideComicContinuityRequest(
    ContinuityVersion Version, ContinuityWarningKey Warning, [property: JsonRequired] ContinuityExplanation? Explanation);

public sealed record ContinuityPanelSource(Guid SceneId, Guid PanelId, int SceneNumber, int PanelNumber);
public sealed record ContinuityChoice<T>(T Id, string Name);

public sealed record ComicContinuityWorkspace(
    ContinuityVersion Version, bool RequiresReview, IReadOnlyList<ContinuityPanelSource> Panels,
    IReadOnlyList<ContinuityChoice<string>> Characters, IReadOnlyList<ContinuityChoice<Guid>> Locations,
    IReadOnlyList<ContinuityChoice<Guid>> Props, IReadOnlyList<PanelContinuity> States, IReadOnlyList<ContinuityWarning> Warnings);
