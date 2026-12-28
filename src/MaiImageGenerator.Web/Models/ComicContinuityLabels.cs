namespace MaiImageGenerator.Web.Models;

internal static class ComicContinuityLabels
{
    public static string Describe(ComicContinuityWorkspace workspace, ContinuityWarning warning)
    {
        var character = workspace.Characters.Single(choice => choice.Id == warning.Key.CharacterId).Name;
        return warning.Key.Kind switch
        {
            ContinuityWarningKind.DisappearingProp =>
                $"{character} tient « {workspace.Props.Single(choice => choice.Id == warning.Key.PropId).Name} » après la première case, mais l’accessoire ne figure pas parmi ses accessoires tenus avant la suivante.",
            ContinuityWarningKind.OutfitChange =>
                $"La tenue de {character} passe de « {warning.FromOutfit} » à « {warning.ToOutfit} ».",
            ContinuityWarningKind.DirectionReversal =>
                $"Le déplacement de {character} passe de {Side(warning.FromMovement)} à {Side(warning.ToMovement)}.",
            _ => "Type d’alerte inconnu."
        };
    }

    private static string Side(ContinuitySide? side) => side switch
    {
        ContinuitySide.Left => "la gauche",
        ContinuitySide.Right => "la droite",
        _ => "une direction non renseignée"
    };
}
