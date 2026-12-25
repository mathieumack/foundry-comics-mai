using System.Text.Json.Serialization;

namespace MaiImageGenerator.Shared.Speech;

public sealed record NarrationPlanResponse(string Locale, string Hash, IReadOnlyList<NarrationUnitResponse> Units);
public sealed record NarrationUnitResponse(int Number, string Text, string Hash);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record NarrationAudioRequest(
    [property: JsonRequired] int UnitNumber,
    [property: JsonRequired] string Locale,
    [property: JsonRequired] string PlanHash);
