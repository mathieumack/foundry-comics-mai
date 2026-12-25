namespace MaiImageGenerator.Web.Models;

public sealed record SpeechCapabilities(DictationCapability Dictation, NarrationCapability? Narration = null);
public sealed record DictationCapability(bool Enabled, int MaxSeconds);
public sealed record TranscriptionResponse(string Text, string? Language, long DurationMilliseconds);
public sealed record NarrationCapability(bool Enabled, IReadOnlyList<string> Locales);
public sealed record NarrationPlanResponse(string Locale, string Hash, IReadOnlyList<NarrationUnitResponse> Units);
public sealed record NarrationUnitResponse(int Number, string Text, string Hash);
public sealed record NarrationAudioRequest(int UnitNumber, string Locale, string PlanHash);

// Identity only: neither authoring text nor illustration prompts can enter an audio request.
public sealed record NarrationSource(Guid ProjectId, Guid? BoardId = null, string? ChapterId = null, int? PanelNumber = null)
{
    public bool IsChapter => ChapterId is not null;
    public string Route => IsChapter
        ? $"api/projects/{ProjectId:D}/book/chapters/{Uri.EscapeDataString(ChapterId!)}/narration"
        : $"api/projects/{ProjectId:D}/boards/{BoardId:D}/narration";
    public string ListenLabel => IsChapter ? "Écouter le chapitre" :
        PanelNumber is { } number ? $"Écouter la case {number}" : "Écouter la planche";
}

public enum NarrationState { Idle, Loading, Playing, Paused }
