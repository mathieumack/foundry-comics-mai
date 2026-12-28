# Vérification de l’interface de retouche du Studio

Langue : [English](README.md) | **Français**

Le Studio lit le journal persistant des retouches (jusqu’à 64 entrées, les plus récentes d’abord), avec différences, impacts et cinq états. Le Web n’applique rien automatiquement : une retouche légère renvoyée Appliquée par le serveur propose Annuler ; les propositions nécessitent Appliquer ou Refuser. Les propositions importantes/destructives exigent un bouton explicite. « Appliquer et régénérer » applique la retouche enregistrée et prépare seulement une confirmation payante distincte : il ne génère rien par lui-même. Les badges des illustrations sont des avertissements conservateurs issus des retouches appliquées ou d’une différence de révision scénario/illustration, pas une analyse d’image.

Les badges nécessitent une image de case sauvegardée. Les impacts historiques sur le scénario ne suivent pas une illustration dont la révision source du scénario est à jour ; `expected.script` enregistré aide à distinguer les anciennes retouches de cette source. Pour les autres retouches, une planche antérieure à la proposition peut être signalée, mais une date de planche ultérieure ne prouve pas que la retouche a été intégrée (la date de proposition n’est pas celle d’application). Une provenance manquante reste explicitement incertaine. Les propositions payantes affichent également la phrase de confirmation explicite de l’auteur.

Le trombone téléverse par le client de références authentifié existant. Seul l’identifiant opaque `uploadId`, sans métadonnées ni octets du fichier, rejoint la demande de tour. L’association suggérée utilise exactement un personnage sélectionné et exige toujours Envoyer. Le message et la pièce jointe sont conservés en cas d’échec ; une réussite terminale confirmée efface le brouillon/la pièce jointe correspondants. Les réponses rapides de clarification préparent seulement le message/contexte, sans envoyer. L’avertissement sur les limites de lecture des photos reste visible.

Les événements de revue lisent les conseils enregistrés. Seul **Lancer une revue du scénario (appel payant)** utilise l’API de création existante pour la révision affichée ; accepter/refuser un conseil ne modifie ni n’approuve le scénario. La continuité affiche les avertissements enregistrés et les limites liées aux données absentes/obsolètes. Le Studio est le seul point d’entrée de création et de modification des BD et des livres (les anciens liens `/new`, `/projects/{id}` et planche y redirigent). Les parcours que la conversation ne remplace pas restent accessibles par des **Outils de l’auteur** ciblés sous l’assistant (scénario, storyboard, continuité, bible visuelle, planche libre, plan du livre, traces IA en lecture seule) ; l’éditeur de lettrage spatial reste une action contextuelle du panneau.

## Vérifications déterministes (sans Azure ni modèles)

```powershell
dotnet build .\src\MaiImageGenerator.Web\MaiImageGenerator.Web.csproj
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~StudioRenderingTests|FullyQualifiedName~StudioRetouchRenderingTests"
node --test .\src\MaiImageGenerator.Web\Verification\assistant-stream.lifecycle.test.cjs
```

`StudioRetouchRenderingTests.cs` étend le banc Studio existant avec des réponses HTTP simulées. Il couvre la restauration des états, la non-divulgation de l’inverse, les commandes explicites sans corps, les conflits/échecs, l’actualisation, la conservation de la planche/du contexte, les avertissements conservateurs des illustrations, la conservation des références téléversées, les revues présentes/absentes/obsolètes, les décisions explicites sur les conseils, la continuité, les clarifications, les changements de route concurrents, l’annulation et les gardes de navigation.

## Vérification facultative dans un navigateur local

Utilisez un exécutable Edge/Chromium installé et Node avec `WebSocket` natif. Aucune extension ni connexion à l’application n’est nécessaire. Le test Razor crée des **aperçus statiques synthétiques**, pas des données de substitution dans l’application.

```powershell
$env:STUDIO_PREVIEW_DIRECTORY = Join-Path $env:TEMP "studio-retouch-preview"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~StudioRenderingTests.ShellStates_HaveOneLogAndStatus_AndCanProduceSyntheticBrowserPreviews
$env:STUDIO_BROWSER_PATH = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
node --test .\src\MaiImageGenerator.Web\Verification\studio-retouch.browser.test.cjs
```

Le contrôle navigateur bloque HTTP(S) dans la page, utilise seulement les fichiers locaux, vérifie les noms accessibles (dont l’action « Appliquer et régénérer », activée et décrite séparément, l’action de l’éditeur de lettrage conservé et les six boutons d’outils de l’auteur de la BD dont les régions contrôlées existent et sont fermées au départ), le focus clavier, le titre stable du journal après suppression du bouton, un seul journal/statut, l’absence de débordement horizontal à 390/1280 px et les deux thèmes, puis ferme son propre navigateur. Il ne vérifie **pas** le câblage interactif Blazor, les lecteurs d’écran, Entra, la persistance/isolation réelle de l’API, la livraison SSE, la concurrence Cosmos ni l’exécution payante d’une revue. Ces vérifications d’intégration restent à la charge du responsable de fonctionnalité. Ne déployez pas et n’appelez pas de modèles réels pour la validation ordinaire.
