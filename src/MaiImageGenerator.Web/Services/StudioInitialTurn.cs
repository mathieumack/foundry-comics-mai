namespace MaiImageGenerator.Web.Services;

public sealed class StudioInitialTurn
{
    public Guid ProjectId { get; set; }
    public string? Idea { get; set; }
    public Guid TurnId { get; set; }
}
