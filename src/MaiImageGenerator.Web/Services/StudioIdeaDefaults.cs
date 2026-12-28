namespace MaiImageGenerator.Web.Services;

public sealed record StudioIdeaDefaults(string Title, string Style)
{
    public string Description => $"page de six cases · {Style} · {Title}";

    public static StudioIdeaDefaults From(string idea)
    {
        var text = idea.Trim();
        var end = text.IndexOfAny(['.', '!', '?', '\r', '\n']);
        var title = end > 0 ? text[..end] : text;
        if (title.Length > 80) title = title[..80].TrimEnd() + "…";
        if (title.Length == 0) title = "Votre prochaine histoire";
        var style = text.Contains("manga", StringComparison.OrdinalIgnoreCase) ? "Manga" :
            text.Contains("aquarelle", StringComparison.OrdinalIgnoreCase) ? "Aquarelle" : "Ligne claire";
        return new(title, style);
    }
}
