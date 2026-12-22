using MaiImageGenerator.Shared.Comics;

namespace MaiImageGenerator.Shared.Data.Entities;

public sealed record GenerationInputContinuity(
    int Revision, int ScriptRevision, int BibleRevision, IReadOnlyList<GenerationInputPanelContinuity> Panels);

public sealed record GenerationInputPanelContinuity(
    int Number, Guid SceneId, Guid PanelId, GenerationInputContinuityMoment? Before, GenerationInputContinuityMoment? After);

public sealed record GenerationInputContinuityMoment(
    GenerationInputContinuityEntry? Location, string? Time, IReadOnlyList<GenerationInputContinuityCharacter>? VisibleCharacters);

public sealed record GenerationInputContinuityCharacter(
    string CharacterId, string Name, ContinuitySide? Position, ContinuitySide? Gaze, ContinuitySide? Movement,
    string? Outfit, IReadOnlyList<GenerationInputContinuityEntry>? HeldProps);

public sealed record GenerationInputContinuityEntry(Guid Id, string Name);
