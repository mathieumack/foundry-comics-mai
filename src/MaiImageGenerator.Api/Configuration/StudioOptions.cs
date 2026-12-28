namespace MaiImageGenerator.Api.Configuration;

public sealed class StudioOptions
{
    public bool Enabled { get; set; } = true;
    public int RequestsPerMinutePerUser { get; set; } = 20;
    public int MaxOutputTokens { get; set; } = 2048;
    public int MaxInputTokens { get; set; } = 13000;
    public int DeadlineSeconds { get; set; } = 60;
    public int HistoryTurns { get; set; } = 8;
}
