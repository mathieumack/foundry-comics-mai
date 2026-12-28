namespace MaiImageGenerator.Web.Services;

public static class StudioInspirations
{
    private static readonly string[] Ideas =
    [
        "Une astronaute découvre une graine sur la Lune. Avec son robot, elle tente de faire pousser le premier jardin de l'espace.",
        "Un facteur livre une lettre sur Mars. L'adresse n'existe plus, mais une petite créature connaît le chemin.",
        "Une jeune botaniste trouve une porte au fond de son jardin. De l'autre côté, chaque pas change la saison."
    ];

    public static int Count => Ideas.Length;

    public static string At(int index) => Ideas[((index % Ideas.Length) + Ideas.Length) % Ideas.Length];
}
