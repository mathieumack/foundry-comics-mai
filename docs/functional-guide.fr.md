# Guide fonctionnel
Langue : [English](functional-guide.md) | **Français**

## Objectif et périmètre

MAI Comic Studio est une application de formation pour découvrir les services Azure et les modèles MAI en créant des bandes dessinées et des livres illustrés. Ce n’est pas un outil de publication de production. Utilisez des histoires synthétiques et non sensibles, ainsi que des images de référence que vous êtes autorisé à traiter. Lisez la [FAQ sur l’IA responsable](responsible-ai.fr.md) avant un atelier.

L’interface utilise actuellement des libellés français. Ce guide décrit les actions implémentées.

## Naviguer dans l’atelier

| Point d’entrée | Expérience utilisateur |
| --- | --- |
| `/` | Atelier créatif authentifié. |
| `/projects` | Bibliothèque privée des projets de bandes dessinées et de livres enregistrés. |
| `/new` | Assistant narratif en trois étapes : décrire, choisir un format et préparer le projet. |
| `/projects/{projectId}` | Espace de bande dessinée avec personnages partagés et versions de planches. |
| `/projects/{projectId}/book` | Espace de livre avec navigateur de chapitres et éditeur du chapitre actif. |
| `/boards/new` | Génération libre de bande dessinée hors de l’assistant guidé. |

Connectez-vous avec Microsoft Entra ID avant d’utiliser l’atelier. Les métadonnées de projet, images de référence, cases générées, planches et illustrations de livre sont accessibles via l’API authentifiée. Il n’existe aucun parcours de partage public des artefacts.

Les thèmes clair/sombre suivent initialement la préférence du navigateur ; une sélection explicite est conservée localement. Les visuels de la bibliothèque indiquent le format du projet et ne sont pas des couvertures de projet générées par IA.

## Vue d’ensemble fonctionnelle

![Parcours fonctionnel : bibliothèque privée d’histoires, scènes de bande dessinée mises à jour image par image et planification de livre suivie d’actions explicites par chapitre](images/functional-workflow.svg)

La [source Excalidraw modifiable](images/functional-workflow.excalidraw) accompagne cette vue d’ensemble. Les flux détaillés ci-dessous distinguent ce qui continue en arrière-plan des actions qui exigent de garder l’éditeur de livre ouvert.

## Créer une bande dessinée

1. Démarrez une nouvelle histoire, saisissez l’idée et sélectionnez le format bande dessinée.
2. Laissez l’assistant préparer un titre, un contexte, un style et des prompts de scènes, puis relisez-les et modifiez-les.
3. Ouvrez l’éditeur de planches du projet créé. L’ébauche est un brouillon en mémoire, pas une planche enregistrée : soumettez une génération pour la persister.
4. Ajoutez des personnages nommés au projet et téléversez éventuellement des images de référence PNG/JPEG. Sélectionnez les personnages présents dans chaque scène.
5. Choisissez une mise en page et modifiez ou réordonnez les prompts des scènes. Changer la mise en page reconstruit les emplacements de scènes ; vérifiez l’éditeur avant de soumettre.
6. Choisissez de réécrire ou non les prompts, puis générez une nouvelle version de planche.
7. Dans **Les scènes** (`1. Les scènes`), suivez la progression de chaque case : l’illustration sélectionnée et les miniatures de mise en page sont actualisées dès qu’une image devient disponible, sans attendre la planche composée. Le changement de scène sélectionnée reste votre choix.
8. Inspectez les prompts effectifs et les éventuelles erreurs de case. **La planche** (`3. La planche`) affiche le PNG assemblé après composition ; téléchargez les PNG de cases disponibles et le PNG de la planche composée.

Les références de personnages guident l’identité sans garantir la cohérence visuelle. Les nouvelles soumissions figent les prompts relus, le contexte, la mise en page, les noms/descriptions des personnages sélectionnés, les octets de référence et les paramètres de génération avant mise en file. Les modifications ultérieures des personnages ou le remplacement/la suppression de références ne s’appliquent qu’aux soumissions futures. Les versions enregistrées affichent leurs sélections de personnages acceptées. Les anciennes versions sans instantané conservent le comportement historique de métadonnées vivantes et ne revendiquent pas d’entrées figées.

Les exécutions acceptées conservent des copies privées de leurs références jusqu’à la suppression définitive du projet ; retirer un personnage ou une référence source n’efface pas ces copies. Les réponses de détail de génération exposent les ID d’exécution/tentative, les versions de déploiement/modèle de mise en page, les paramètres et les empreintes de contenu des références pour la corrélation, sans chemins de blobs privés. Les versions réelles de modèle inconnues restent inconnues. Des entrées reproductibles ne promettent pas une sortie de modèle identique ; les mises à niveau du fournisseur et le non-déterminisme des modèles s’appliquent toujours.

### Mises en page et limites

| Mise en page | Cases | Disposition |
| --- | ---: | --- |
| Standard | 6 | Trois rangées de deux cases. |
| Storyline | 3 | Une rangée de trois cases. |
| Dynamic 1 | 5 | Deux cases, une case pleine largeur, puis deux cases. |
| Dynamic 2 | 5 | Une case pleine largeur, puis deux rangées de deux cases. |

L’API accepte de 1 à 8 prompts de case non vides lorsqu’aucun modèle de mise en page explicite n’est fourni ; un modèle explicite exige son nombre exact de cases. L’atelier utilise les emplacements du modèle sélectionné. Les descriptions d’ébauche acceptent de 1 à 10 000 caractères. Les téléversements de références acceptent des fichiers PNG/JPEG jusqu’à 10 Mio ; la limite de taille de requête HTTP inclut également le surcoût multipart.

### Flux de traitement des planches

```mermaid
flowchart TD
    Idea[Décrire et relire l’histoire] --> Edit[Modifier mise en page, cases et personnages]
    Edit --> Submit[Soumettre une nouvelle version de planche]
    Submit --> Validate{Validation API réussie ?}
    Validate -->|Non| Correct[Afficher l’erreur et corriger les entrées]
    Correct --> Edit
    Validate -->|Oui| Queue[Enregistrer la planche Pending et mettre le travail en file]
    Queue --> Worker[Le job en arrière-plan démarre Processing]
    Worker --> Prepare[Préparer les prompts effectifs et références de personnages]
    Prepare --> Panel[Générer les cases indépendantes dans la limite de concurrence]
    Panel --> Result{Résultat de la case}
    Result -->|Générée| Save[Enregistrer le PNG et l’état de case]
    Result -->|Échec fournisseur transitoire| Retry{Reste-t-il des tentatives d’image ?}
    Retry -->|Oui| Wait[Attendre Retry-After du fournisseur ou une temporisation bornée]
    Wait --> Panel
    Retry -->|Non| Placeholder[Enregistrer l’erreur de case et un espace réservé]
    Result -->|Échec permanent ou rejet de sécurité| Placeholder
    Save --> Notify[Notifier l’atelier du propriétaire]
    Placeholder --> Notify
    Notify --> Scenes[Actualiser l’état enregistré et afficher chaque scène et miniature disponible]
    Scenes -.-> Poll[Tant que le travail est actif, actualiser toutes les 5 secondes même sans notification]
    Notify --> Settled{Toutes les tâches de case sont-elles terminées ?}
    Settled -->|Non| Other[Les autres tâches de case continuent]
    Settled -->|Oui| Compose[Composer et enregistrer le PNG de planche]
    Compose --> Completed[Marquer Completed et récupérer les artefacts via l’API]
    Poll -.-> Scenes
    Worker -->|Échec non intercepté du job ou de persistance| Failed[Enregistrer l’échec de planche et permettre la relivraison de file]
```

Le traitement et la complétude du résultat sont distincts. Les états de traitement existants (`Pending`, `Processing`, `Completed`, `Failed`, `Canceled`) conservent leur sens : une planche peut être `Completed` alors que certaines cases sont `Failed`. Ces emplacements contiennent des espaces réservés ; la fin du traitement ne signifie pas que chaque scène a produit une image. L’échec isolé d’une case n’annule pas les autres. Le [harnais créatif](creative-harness.fr.md) distinct enregistre les limites d’exécution, la revue des candidats et l’intervention sans changer ces états de traitement.

Le diagnostic enregistré du résultat apparaît dans chaque onglet de planche et dans le navigateur de planches. Il indique le nombre de cases terminées, en échec et total, avec un résultat **Complet**, **Partiel** ou **Aucune image utilisable**. Par exemple, quatre images générées et deux échecs sur une planche de six cases apparaissent comme **Partiel**, **4 terminées / 2 en échec / 6 au total**, même après la fin du traitement. Un PNG composé avec des espaces réservés ne compte pas comme des images de case réussies. La complétude décrit la disponibilité des artefacts, pas la qualité d’image ni l’approbation éditoriale. La sélection explicite d’un candidat de case est suivie séparément ; l’approbation éditoriale de toute l’histoire n’est pas implémentée.

- **Attente en file :** l’API a enregistré `Pending` ; le traitement n’a pas commencé.
- **Limitation du fournisseur :** le diagnostic enregistré d’une case indique la limite de requêtes du fournisseur, y compris l’attente automatique avant nouvelle tentative. Après épuisement des tentatives, il suggère d’essayer une nouvelle version plus tard.
- **Échec technique :** une explication fixe et sûre suggère de générer une nouvelle version.
- **Rejet de sécurité du contenu :** la case affectée vous demande explicitement de revoir la scène et les références avant de créer une nouvelle version. Les contrôles de sécurité ne sont pas contournés.

Les illustrations disponibles restent visibles dans Les scènes, avec une action individuelle **Télécharger la case**, même si les autres cases ou la composition échouent. Le PNG assemblé reste téléchargeable lorsqu’il est disponible, mais peut contenir des espaces réservés. Les cases en échec disposent de conseils exploitables dans le diagnostic et à côté de la scène sélectionnée. Les enregistrements historiques sans catégorie de problème enregistrée utilisent une explication générique d’échec technique plutôt que d’exposer d’anciens détails du fournisseur.

La génération de planche continue si la page se ferme. Rouvrez le projet ou la génération pour retrouver la même complétude durable, les mêmes compteurs et diagnostics de cases. Les événements de début comme de fin de progression demandent uniquement une actualisation API ; ils ne peuvent pas modifier eux-mêmes le diagnostic. Une notification peut arriver avant que la dernière image ou le dernier état soit visible ; le frontend effectue donc des tentatives bornées d’actualisation et affiche explicitement chaque image téléchargée. Tant qu’une planche est en attente ou en traitement, une actualisation d’état toutes les cinq secondes récupère aussi les événements manqués et détecte la composition finale. Les échecs de téléchargement d’artefacts ne changent pas les compteurs enregistrés des cases et n’empêchent pas les autres images de se charger ; l’actualisation périodique continue de réessayer les téléchargements manquants. La progression normale ne demande pas d’actualisation manuelle.

Les échecs non interceptés de job peuvent déclencher une relivraison automatique par la file. Les cases terminées dont les blobs existent sont réutilisées lorsqu’une planche inachevée reprend ; une planche terminale `Completed` n’est pas automatiquement rejouée même si elle contient des cases en échec.

### Réessayer ou réviser une case

Pour les planches enregistrées avec entrées figées, l’éditeur de scène propose des actions ciblées :

1. **Réessayer une case en échec** réutilise les entrées acceptées de cette version en échec et tout prompt effectif enregistré. Aucune requête d’image n’est envoyée pour les autres cases. Un rejet de sécurité du contenu exige au contraire une révision appropriée par l’utilisateur ; les nouvelles tentatives de sécurité à l’identique sont indisponibles, y compris pour des échecs techniques antérieurs dont les prompts ont été rejetés lors d’une tentative ultérieure.
2. **Créer une autre version de case** fige le prompt révisé de la scène. Ce texte est utilisé littéralement, sans réécriture automatique ; les personnages, octets de référence, paramètres et mise en page acceptés de la planche restent inchangés. Les autres modifications non enregistrées de la planche ne sont pas incluses.
3. Inspectez l’historique des versions de la case, y compris la progression/l’échec indépendant et les conseils de sécurité. L’image précédente réussie reste sélectionnée et disponible pendant qu’un candidat s’exécute ou échoue.
4. **Sélectionnez explicitement une version réussie** pour l’utiliser dans la planche. Le worker recompose à partir des cases sélectionnées sans générer d’images. Vous pouvez ensuite sélectionner de nouveau une ancienne version réussie ; aucune n’est silencieusement remplacée par un candidat qui arrive.

Une seule commande de case/composition s’exécute par planche à la fois. Les conflits vous demandent d’actualiser plutôt que d’écraser silencieusement le travail d’un autre onglet. Fermer la page n’annule pas le travail accepté ; la réouverture restaure l’historique des versions et la sélection. Si la soumission ou l’envoi a été interrompu, **reprenez la commande acceptée** plutôt que de créer une autre version. Cette redistribution utilise l’ID de commande enregistré, y compris après réouverture ; la détection ordinaire des doublons de file peut retarder un envoi répété dans les dix minutes.

Les anciennes planches enregistrées sans entrées conservées restent lisibles et téléchargeables. Créez d’abord une nouvelle version de planche pour activer le travail ciblé sur les cases. Une recomposition en échec conserve le PNG assemblé précédent ; sélectionnez de nouveau la version de case réussie souhaitée pour demander la composition. L’export EPUB attend la composition réussie de la sélection actuelle afin de ne pas exporter silencieusement l’ancienne planche.

Des ID de tentative stables et des points de reprise durables évitent des artefacts supplémentaires pour les doublons déjà validés et réutilisent les PNG enregistrés après interruption. Ils ne garantissent **pas** des requêtes fournisseur ou une facturation exactement une fois : une expiration après acceptation de la requête par le fournisseur, mais avant enregistrement de l’image, peut avoir une issue incertaine, et réessayer peut engendrer une autre requête.

### Inspecter l’exécution du harnais créatif

Les planches de bande dessinée enregistrées exposent **Creative harness execution** au-dessus du diagnostic de résultat. Développez ce volet pour voir chaque exécution de planche initiale, de candidat de case et de composition, y compris les appels de modèle réservés, les tentatives démarrées et les conseils d’arrêt sûrs. Les anciennes planches peuvent ne pas avoir de registre avant l’exécution de nouveaux travaux ; aucun fait historique d’approbation ou de dépense n’est inventé.

Les nouvelles planches initiales autorisent jusqu’à 64 appels applicatifs de modèle réservés, les candidats ciblés 8 et la composition 0. Chacune autorise au plus 5 exécutions démarrées sur l’ensemble des reprises, avec une échéance de 25 minutes par exécution. Les compteurs restent consommés après interruption ; ils ne représentent ni des factures, ni l’usage de jetons, ni un budget global de projet. Les nouvelles tentatives fournisseur réservent un autre appel. Démarrer un nouveau candidat explicite crée une nouvelle décision de dépense, pas une réinitialisation de l’ancienne exécution.

**En attente de votre sélection** signifie qu’un candidat utilisable a été enregistré, pas qu’il a remplacé l’image sélectionnée ni réussi une évaluation de qualité créative. La sélection explicite enregistre **Explicitement sélectionné** et met en file une composition sans modèle. **Intervention nécessaire** vous demande d’inspecter le problème et les versions enregistrés, puis de réessayer/réviser uniquement la scène affectée. Un échec persistant ou des limites épuisées ne peuvent pas provoquer une boucle silencieuse infinie. Fermer la page n’annule pas le travail en file ; la reprise après interruption du worker ou échéance conserve la progression enregistrée.

Les entrées de planche fondées sur un instantané sont bornées : 16 000 caractères de contexte partagé, 4 000 par scène/prompt effectif, 16 identités sélectionnées de 2 000 caractères maximum chacune et 16 références distinctes par scène. Toute nouvelle entrée surdimensionnée est rejetée plutôt que tronquée. Le système ne possède pas encore de bibles d’attributs visuels verrouillés, de surimpressions de dialogue indépendantes, de réviseur automatique de qualité, de bouton d’arrêt pour le propriétaire, ni ces limites de registre d’exécution pour les étapes de livre.

## Exporter un livre numérique EPUB

Utilisez **Exporter en EPUB** (`Exporter en EPUB`) dans l’un ou l’autre espace de projet. Il s’agit d’une action frontend à la demande : l’utilisateur connecté télécharge directement son livre numérique via l’API authentifiée, sans workflow GitHub ni automatisation d’export. Terminez d’abord la génération et enregistrez les modifications ; l’action est désactivée lorsque le contenu est incomplet ou que des modifications ne sont pas enregistrées. Gardez la page ouverte jusqu’au début du téléchargement de `<project-title>.epub` par le navigateur. Le nom de fichier est automatiquement assaini.

- **Livres illustrés :** EPUB 3.3 à mise en page recomposable avec une couverture de page de titre, le titre et l’identifiant du projet, une table des matières, la prose des chapitres dans l’ordre des numéros enregistrés et les illustrations PNG disponibles. La première illustration disponible apparaît également sur la couverture. Les images facultatives manquantes ne bloquent pas l’export, y compris pour les livres sans illustration. Chaque chapitre doit avoir une prose enregistrée. Le texte brut, les séparations de paragraphes et les sauts de ligne sont conservés ; le HTML saisi est du texte, pas du balisage.
- **Bandes dessinées :** EPUB 3.3 à mise en page fixe avec une page par planche composée terminée, de la plus ancienne à la plus récente selon la date de création (l’identifiant départage les égalités). Toutes les versions de planche terminées du projet sont incluses ; les tentatives terminales en échec/annulées sont ignorées afin qu’une régénération réussie rétablisse l’export. Il n’existe aucun champ distinct d’ordre de pages éditorialisé. Chaque page utilise les dimensions réelles du PNG et conserve son rapport d’aspect et la disposition des cases. Les espaces réservés déjà présents dans la planche composée restent dans l’export.
- Les deux formats incluent un document de navigation et un horodatage de modification. La langue est `und` (indéterminée), car les projets ne stockent actuellement pas de langue. Aucun nom d’auteur n’est déduit du compte utilisateur.
- Les images privées sont intégrées, pas liées à des URL d’API authentifiées. Le téléchargement est autorisé pour le propriétaire et n’est ni mis en cache ni enregistré comme autre artefact du projet. Une fois téléchargé, l’EPUB est un fichier ordinaire non chiffré : gardez-le privé ou partagez-le uniquement délibérément.

Un projet vide est rejeté avec un message expliquant quoi générer. La génération de bande dessinée active doit se terminer avant l’export, et au moins une planche doit être terminée. Un PNG composé manquant exige de régénérer cette planche ; une erreur de stockage transitoire permet de réessayer. Les illustrations de livre manquantes sont simplement omises. Si une planche s’est terminée dans un autre onglet, rouvrez l’espace de travail pour actualiser son état avant l’export.

### Compatibilité des liseuses et validation

La prise en charge des mises en page fixes varie. Les lecteurs qui recomposent uniquement le texte, dont certaines extensions EPUB de navigateur et d’anciens logiciels pour écrans à encre électronique, peuvent ignorer les métadonnées de fenêtre d’affichage ou de rendu. Utilisez un lecteur prenant en charge les mises en page fixes pour les bandes dessinées ; la sélection de texte, le redimensionnement de police et l’extraction de texte accessible ne sont pas disponibles dans les planches de bande dessinée matricielles. Le texte des livres peut se recomposer, mais le placement des illustrations et la pagination dépendent du lecteur. Kindle n’ouvre pas nativement les fichiers EPUB ; la conversion ou l’envoi vers un appareil dépasse les garanties de cette application.

La liste suivante décrit des tests de bon fonctionnement manuels, **pas une affirmation que ces lecteurs ont été testés en CI**. Les lecteurs de bureau ne sont pas disponibles dans l’environnement de test automatisé.

| Lecteur | Vérifications pour les livres | Vérifications pour les bandes dessinées | État de validation |
| --- | --- | --- | --- |
| Apple Books (macOS/iOS) | Ouverture, couverture, sommaire, redimensionnement de la prose, illustrations, lecture hors ligne | Fenêtre d’affichage fixe, ordre des pages, ajustement portrait/paysage | Vérification manuelle en attente |
| Visionneuse de livres numériques Calibre | Ouverture, liens du sommaire, chapitres sans images | Vérifier le comportement de mise en page fixe de la version installée ; ne pas supposer que la conversion le préserve | Vérification manuelle en attente |
| Thorium Reader | Ouverture, sommaire, prose et images | Pages à mise en page fixe, navigation, rapport d’aspect | Vérification manuelle en attente |
| Lecteur compatible avec la mise en page fixe (Apple Books ou Thorium) | — | Comparer chaque page exportée à son PNG source et tester des dimensions mixtes | Vérification manuelle en attente |

Les tests automatisés vérifient la structure ZIP/conteneur, l’encodage XML, les métadonnées, l’ordre des chapitres/planches, les ressources intégrées, l’isolation des propriétaires, l’annulation et les deux mises en page. Des tests locaux facultatifs EPUBCheck 5.3.0 valident des fichiers représentatifs de livre et de bande dessinée sans erreurs ni avertissements ; ils n’exportent pas les projets utilisateur. Aucune bibliothèque EPUB d’exécution n’est ajoutée : l’API utilise les API ZIP/XML de .NET et lit les en-têtes PNG sans décoder les images.

Pour exécuter localement les tests facultatifs du validateur, installez Java 17 ou ultérieur, téléchargez et extrayez la [version EPUBCheck 5.3.0](https://github.com/w3c/epubcheck/releases/tag/v5.3.0), puis lancez depuis la racine du dépôt :

```bash
export EPUBCHECK_JAR=/absolute/path/to/epubcheck-5.3.0/epubcheck.jar
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~Epub
```

Sans `EPUBCHECK_JAR`, seuls les cas d’intégration EPUBCheck sont ignorés ; les tests de package et unitaires s’exécutent toujours.

## Comment une image de case est produite

```mermaid
flowchart TD
    Input[Prompt de scène et contexte du projet] --> Rewrite{Réécriture des prompts activée ?}
    Rewrite -->|Oui| Thinking[MAI-Thinking-1 prépare le prompt effectif]
    Rewrite -->|Non| Original[Conserver le prompt original]
    Thinking --> Characters[Résoudre les personnages sélectionnés du projet]
    Original --> Characters
    Characters --> References{Images de référence disponibles ?}
    References -->|Oui| Sheet[Construire une planche de références et des consignes d’identité]
    References -->|Non| TextImage[Requête de génération texte vers image]
    Sheet --> EditImage[Requête d’édition d’image guidée par référence]
    TextImage --> MAI[MAI-Image-2.5-Pro]
    EditImage --> MAI
    MAI --> Outcome{Résultat}
    Outcome -->|Image| Store[Stocker le PNG privé de case et l’état Completed]
    Outcome -->|Échec transitoire| Retry{Reste-t-il des tentatives ?}
    Retry -->|Oui| Delay[Respecter Retry-After ; un 429 sans délai attend au moins 60 secondes]
    Delay --> MAI
    Retry -->|Non| Error[Stocker l’état Failed et l’erreur visible]
    Outcome -->|Échec permanent ou rejet de sécurité du contenu| Error
    Store --> Progress[Notifier le propriétaire et afficher cette image dans Les scènes]
    Store --> Board[Recadrer à l’emplacement de planche sans déformation]
    Error --> Blank[Utiliser un espace réservé dans la planche]
```

Les cases ordinaires demandent 1024 x 1024 pixels. Les emplacements pleine largeur demandent 1365 x 768 pixels. La composition de planche recadre pour remplir l’emplacement sélectionné ; la composition d’aperçu et l’image source générée n’ont pas les mêmes dimensions.

## Créer un livre illustré

1. Saisissez une idée source et sélectionnez le format livre dans l’assistant.
2. Créez le projet et demandez un plan de 1 à 30 chapitres. La planification est mise en file et peut se terminer pendant que la page est fermée.
3. Relisez les titres, résumés, événements de personnages et notes de continuité des chapitres. Enregistrez explicitement les modifications.
4. Sélectionnez un chapitre. Générez sa prose, modifiez-la si nécessaire et enregistrez.
5. Saisissez un prompt d’illustration ou laissez l’API en construire un à partir des métadonnées du chapitre. Générez une image pour ce chapitre.
6. Répétez chapitre par chapitre, ou utilisez l’action de génération des éléments manquants pour coordonner depuis le navigateur les étapes inachevées de prose et d’image.

La requête de prose inclut le plan global courant et la prose des chapitres précédemment générés. Cela fournit du contexte, pas une garantie de cohérence. Les illustrations de chapitre utilisent actuellement uniquement des prompts textuels ; elles ne consomment pas les planches de références de personnages de bande dessinée et n’illustrent pas automatiquement l’intégralité de la prose.

### Flux du livre et des images de chapitre

```mermaid
flowchart TD
    Idea[Créer un projet Book depuis une idée source] --> Plan[Mettre la planification des chapitres en file]
    Plan --> Worker[Job dédié au plan du livre]
    Worker --> Review[Interroger le plan enregistré, relire et modifier les chapitres]
    Review --> Save[Enregistrer les modifications du plan et de la prose]
    Save --> Choose{Sélectionner une action de chapitre}
    Choose -->|Rédiger la prose| Text[L’API appelle MAI-Thinking-1 avec le plan et la prose précédente]
    Choose -->|Illustrer| Prompt[Utiliser le prompt d’image enregistré ou construire celui du chapitre]
    Prompt --> Image[L’API appelle MAI-Image-2.5-Pro sans références]
    Text --> ProseState[Enregistrer état, contenu ou erreur de prose]
    Image --> ImageState[Enregistrer état d’image et PNG privé, ou erreur]
    ProseState --> Continue[Relire et réessayer indépendamment les étapes inachevées]
    ImageState --> Continue
    Continue --> Choose
```

### Enregistrer, reprendre et régénérer

- **Génération du plan :** durable, en file et interrogée périodiquement. Un échec de soumission à la file peut être réessayé sans créer un autre projet.
- **Recréation du plan :** remplace les champs du plan. Le worker conserve les ID de chapitre, la prose et le travail d’image antérieurs par position de chapitre lorsque ces positions existent encore ; un plan plus court retire les chapitres suivants du plan actuel. Vérifiez la cohérence du travail conservé avec le nouveau plan.
- **Génération de prose/d’image :** appels API au premier plan. Gardez la page ouverte jusqu’à la fin de la requête ; la génération des éléments manquants n’est pas un job durable de livre entier.
- **Résultats indépendants :** la prose et l’image ont chacune leur état et leur erreur. Un échec d’image n’invalide pas la prose enregistrée, et réciproquement.
- **Régénération d’image :** écrase le chemin stable d’image de ce chapitre. Les anciennes versions d’image de chapitre ne sont pas conservées par l’application.
- **Modifications non enregistrées :** les gardes de navigation avertissent avant de quitter un contenu modifié. Les modifications non enregistrées dans le navigateur ne sont pas un point de reprise durable.
- **Réouverture :** restaure le contenu enregistré et les états des étapes. Les requêtes interrompues peuvent nécessiter une nouvelle tentative explicite ; il n’existe pas de reprise automatique de tout le livre après perte de processus.

## Interpréter les échecs et les résultats

| Situation | Comportement ou action attendu |
| --- | --- |
| Titre, nombre de cases, nombre de chapitres ou référence invalide | Corriger l’entrée avant de soumettre de nouveau. |
| Planche Pending pendant longtemps | Le travail peut être en file ou attendre une nouvelle tentative ; utiliser les contrôles de déploiement pour inspecter les exécutions de jobs. |
| HTTP `429` du fournisseur | Les nouvelles tentatives d’image attendent le délai demandé par le fournisseur ; cela ne signifie pas nécessairement que la génération est bloquée. Des tentatives épuisées laissent une case explicitement en échec. |
| Case de bande dessinée bloquée | Lire l’erreur de case, réviser convenablement la demande et créer une nouvelle version ; ne pas tenter de contourner les contrôles de sécurité. |
| Échec technique de planche | Un échec isolé d’image peut laisser un espace réservé dans une planche terminée. Les échecs non interceptés de job enregistrent un échec de planche et peuvent déclencher des nouvelles tentatives de file qui réutilisent les cases terminées. |
| Notifications en direct indisponibles | L’état de génération active est actualisé toutes les cinq secondes. Si la progression paraît toujours obsolète, vérifier la connectivité API ; les opérateurs peuvent inspecter les liaisons de notification Service Bus. |
| Échec du plan de livre | Réessayer la planification. La réponse invalide du modèle ne remplace pas les chapitres enregistrés. |
| Échec de prose/d’image de chapitre | Réessayer uniquement l’étape affectée après avoir examiné son erreur. |
| Identifiant de projet/d’artefact d’un autre utilisateur | Il ne doit pas accorder l’accès ; l’API résout les enregistrements dans la partition du propriétaire authentifié. |

Il n’existe pas d’export PDF implémenté, d’édition collaborative, de parcours de publication ni d’engagement de support de production. Le type d’état persisté inclut `Canceled`, mais il n’y a pas de point de terminaison d’annulation accessible à l’utilisateur.

Pour le diagnostic opérationnel, voir le [déploiement](deployment.fr.md). Pour le stockage, les files, les points de terminaison et les frontières de confiance, voir l’[architecture](architecture.fr.md).

## Référence éditoriale et de fiabilité (E01)

### Pack d’évaluation fixe et preuves actuelles

Le [corpus v1](../evaluations/comic-baseline/v1/corpus.json) contient **20 briefs synthétiques fixes** couvrant narration muette, dialogue, personnages récurrents, continuité spatiale/des accessoires, révélations, texte dense, mises en page et exceptions stylistiques délibérées. E01-01 à E01-18 utilisent le parcours guidé de bande dessinée ; E01-19 et E01-20 préservent le parcours libre. Deux références originales de robots géométriques de 96 × 96 pixels sont intégrées comme données PNG sans perte, avec empreintes SHA-256, descriptions et autorisation MIT. Elles ne représentent ni personnes réelles ni personnages externes. L’initialisation extrait `pip.png` et `moss.png`, prêts à téléverser ; aucun service externe d’image ni conversion n’est nécessaire.

La [grille fixe](../evaluations/comic-baseline/v1/rubric.json) définit des repères pour **chaque note de 1 à 5** concernant la clarté de l’histoire, l’identité des personnages, la continuité et l’ordre de lecture. Évaluez la fidélité/lisibilité du texte comme constats annotés et preuves de clarté/d’ordre de lecture, pas comme réussite technique de génération d’image. Les exceptions approuvées font partie du brief : silhouettes, rêves, retours en arrière et éclairages colorés ne sont pas automatiquement des défauts.

**Aucune référence en conditions réelles n’a encore été mesurée.** Le [registre de preuves](../evaluations/comic-baseline/v1/baseline-status.json) suit les 20 briefs avec des sorties, configurations et notes explicitement indisponibles. Ce n’est pas un rapport d’évaluation terminé. Une génération payante approuvée, des résultats conservés en privé, des notes humaines indépendantes et des décisions du responsable produit restent nécessaires avant de clôturer les critères d’acceptation des preuves réelles. Des tests unitaires, des enregistrements d’attente et des notes de LLM ne peuvent pas les satisfaire.

Conservez les briefs v1, les octets de référence, la grille et la procédure inchangés pour les comparaisons. Ne les modifiez que dans une nouvelle version du corpus, avec un motif et une nouvelle référence ; ne corrigez pas silencieusement les exemples difficiles. La sortie du modèle est non déterministe même avec des entrées identiques. Chaque exécution/répétition reçoit un nouveau répertoire et un nouvel ID d’exécution ; n’écrasez jamais une tentative et ne retenez pas uniquement la meilleure.

### Reproduire une exécution

Prérequis : les outils .NET 10/PowerShell 7 du dépôt, une approbation explicite des appels payants aux modèles réels, l’accès à un déploiement de formation autorisé et deux évaluateurs humains indépendants. L’outil hors ligne ne nécessite aucun identifiant Azure, n’appelle aucun modèle et ne change aucun paramètre par défaut, document, file ou contrat de l’application.

Depuis la racine du dépôt :

```powershell
# Only creates pending records and extracts the two authorized reference PNGs.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 -Initialize

# After collecting evidence, validates run.json and artifact hashes, then emits JSON.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 > .artifacts/comic-baseline/baseline-001/summary.json

# Credential-free regression checks; these are not live quality measurements.
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~ComicBaselineTests
```

1. **Figer la configuration.** Dans `run.json`, enregistrez la `pipelineRevision` réellement déployée (pas la `harnessRevision` du dépôt de l’évaluateur capturée automatiquement), les noms des déploiements de prompt/d’image et les versions réelles de modèle, les versions résolues des SDK/packages, le parallélisme d’image, le nombre de tentatives et leur délai de base, ainsi que la révision de la politique de sécurité. Ne supposez pas que la version de modèle demandée par Bicep est encore déployée : les mises à niveau automatiques peuvent la modifier. Archivez pour chaque brief un instantané expurgé de configuration/packages comme artefact `configuration`. `sdkVersions` peut identifier cet instantané. Les paramètres indisponibles restent `null`, avec leur motif dans cet instantané ; `configurationComplete` reste alors false. N’exportez jamais de points de terminaison, de copies d’environnement, de jetons, de chaînes de connexion ou d’identités de comptes réels.
2. **Utiliser les entrées exactes.** Exécutez chaque brief une fois dans l’ordre des ID, en anglais, avec la réécriture des prompts activée. Utilisez son modèle de mise en page/nombre de cases spécifié. Pour les cas guidés, saisissez `story` tel quel comme description source, conservez la première ébauche sans modification créative et archivez sa réponse. Pour les cas libres, saisissez `story` comme contexte et les `panelPrompts` exacts ; ne générez pas d’ébauche. Ajoutez chaque référence listée comme personnage nommé avec sa description et son PNG fixes, sélectionnez ces personnages dans chaque case et gardez les métadonnées du projet inchangées jusqu’à la fin de la génération. Enregistrez le contexte/style/prompts soumis approuvés, les sélections de personnages et la mise en page comme preuve `approved-input`. Si l’ébauche enfreint le brief, conservez-la et annotez-la plutôt que de la corriger silencieusement. Tous les contrôles non par défaut doivent être capturés dans cet instantané.
3. **Conserver chaque résultat.** Utilisez un projet/une planche distincts cloisonnés par propriétaire pour chaque brief et archivez le premier résultat, y compris les échecs, les rejets de sécurité et les planches partielles. Les nouvelles tentatives normales du worker/SDK appartiennent à cette tentative. Toute nouvelle soumission utilisateur est une exécution versionnée séparément, pas un remplacement. Persistez la réponse d’ébauche, la réponse finale authentifiée de génération, les prompts originaux/effectifs, les états/erreurs de cases, tous les PNG source de cases disponibles et le PNG composé. Lisez via l’API du propriétaire connecté ; n’effectuez jamais d’export de base non partitionné et ne rendez pas publics les conteneurs de blobs.
4. **Remplir le rapport.** Le [contrat d’exécution](../evaluations/comic-baseline/v1/run.schema.json) définit les champs initialisés. `technicalOutcome` vaut `succeeded` uniquement si toutes les cases attendues et la planche composée sont disponibles et valides ; `Completed` avec un espace réservé est `partial`, pas une réussite. Utilisez `failed`, `safety-rejected` ou `canceled` pour les résultats terminaux infructueux correspondants et conservez une `errorCategory` expurgée. Ne contournez pas la sécurité et ne changez pas le brief pour obtenir un exemple réussi. Les artefacts manquants/en erreur et toute lacune de capture restent explicites dans les annotations.
5. **Établir le manifeste des artefacts.** Stockez les fichiers sous le répertoire d’exécution, de préférence `<brief-id>/…`. Ajoutez chacun aux `artifacts` de ce brief avec `kind`, un `path` relatif à barres obliques et une empreinte SHA-256 en minuscules obtenue avec `(Get-FileHash -LiteralPath <file> -Algorithm SHA256).Hash.ToLowerInvariant()`. N’utilisez jamais d’URL publique, de chemin absolu, de traversée de répertoires ou de lien symbolique. L’outil vérifie les empreintes sans rien récupérer. Les preuves requises incluent l’entrée approuvée, la réponse de génération, la configuration et, pour les planches réussies, chaque case et la planche composée. Les annotations humaines brutes, la sortie du réviseur et la télémétrie ont leurs propres types d’artefacts.
6. **Noter indépendamment.** Avant de voir une critique générée, deux humains inspectent la planche livrée à la même résolution native avec le brief, les références et les exceptions disponibles. Chacun ajoute une entrée `ratings` avec un `evaluator` pseudonyme, les quatre `scores` entiers et des `evidence` par dimension citant les numéros de cases. Par exemple, un motif de continuité pourrait être « Case 3 : le colis change de couleur après le passage de main. » Les dimensions impossibles à évaluer utilisent `null` avec une explication, jamais 0 ni une note neutre fabriquée. Les exemples en échec/non visualisables reçoivent tout de même des annotations expliquant les notes absentes. Conservez les deux évaluations brutes, les écarts et l’arbitrage ultérieur dans un artefact `annotations` ; ne les remplacez pas par un enregistrement de consensus seul.
7. **Valider, figer, approuver.** Générez la synthèse, examinez ses ID en attente, les lacunes de configuration, la couverture des mesures et les 20 rapports de cas. `pendingEvidenceBriefIds` vérifie la présence élémentaire des preuves, pas leur exactitude ni un critère de mise en production. Vérifiez manuellement les nombres d’images attendus, les contenus distincts des cases, la provenance humaine réelle, tous les résultats et la qualité des annotations. Figez le répertoire final d’exécution avec son manifeste, sa synthèse, la fenêtre UTC de collecte, la version du protocole d’évaluation (cette révision du dépôt) et l’enregistrement d’approbation dans le stockage privé de preuves. Ne mettez à jour le registre de preuves qu’avec des identifiants de version approuvés, non sensibles, et un état authentique ; ne commitez pas les sorties générées ni les notes.

### Mesures par étape et valeurs inconnues

Renseignez séparément `scaffold`, `rewrite`, `image` et `composition` pour chaque rapport :

| Champ | Collecte et interprétation |
| --- | --- |
| `traces` | Copier les `scaffoldTraces` de l’API et les `traces` de chaque case, regroupées par `project-scaffold`, `prompt-rewrite` et `panel-image`. Préserver les compteurs indépendamment nullables et `usageSource` ; ne pas dupliquer les traces d’ébauche depuis le projet et la planche. La composition n’a pas de trace de modèle. Conserver les métadonnées de trace autorisées, pas les charges utiles du fournisseur. |
| `requestCount` | Compter les tentatives réelles sortantes vers le modèle, y compris les nouvelles tentatives applicatives, SDK/transport et la relivraison. Fournir dans `measurementEvidence` un artefact de télémétrie non échantillonnée d’exécution isolée ou une autre source vérifiée de comptage. Les lectures API, interrogations périodiques, messages de notification et la composition locale ne sont pas des requêtes de modèle. La longueur des traces est seulement `capturedInvocationCount`, pas une preuve du total des requêtes sortantes ; si des tentatives cachées ou des lacunes de capture ne peuvent pas être résolues, laisser le compteur à `null`. |
| `retryCount` | Enregistrer les tentatives supplémentaires vérifiées après une requête logique initiale, y compris les effets de relivraison ; référencer la source de mesure. Ne pas calculer les nouvelles tentatives comme les requêtes moins un pour une étape contenant plusieurs cases. Le coordinateur d’images existant expose des métriques de nouvelles tentatives/tentatives, mais des agrégats partagés ou échantillonnés seuls ne peuvent pas établir les nombres exacts d’une exécution. |
| `wallDurationMs` | Mesurer le temps écoulé de l’étape avec un chronomètre monotone ou des spans corrélés non échantillonnés, y compris attentes, temporisations et travail de l’étape. Le temps écoulé de l’étape image couvre le lot, pas la somme des appels de cases qui se chevauchent. Conserver séparément `durationMs` par invocation dans les traces. Les traces existantes ne mesurent ni la composition ni la latence complète de bout en bout/de file ; elles exigent des preuves temporelles distinctes et restent sinon `null`. Archiver aussi comme télémétrie les temps de soumission jusqu’à l’état terminal et de file. |
| `state` | Distinguer `not-run`, `not-applicable`, `completed`, `failed`, `canceled` et l’exécution incertaine (`unknown`). L’ébauche du parcours libre est délibérément non applicable avec zéro appel ; la composition a délibérément zéro appel de modèle. Aucun des deux n’implique une durée mesurée nulle. |

Toute mesure non nulle exige `measurementEvidence`. Zéro est valide **uniquement pour un zéro observé/déclaré par le fournisseur ou une absence d’appels connue**, jamais pour des données manquantes. La perte d’une réponse de modèle peut signifier un résultat fournisseur et une facturation inconnus, pas « aucune requête ».

Le générateur de rapport n’émet les totaux de requêtes/tentatives supplémentaires d’étape que si chaque brief a un nombre connu ; sinon les totaux restent `null`, avec les sous-totaux connus et les compteurs de couverture à côté. Les champs de jetons déclarés sont additionnés indépendamment, uniquement à partir des valeurs `provider-reported`. Un `reportedSubtotal` n’est pas un total complet ; `completeTotal` reste `null` à moins que toutes les requêtes comptées aient des compteurs de trace correspondants pour ce champ. Ne déduisez jamais les jetons totaux de l’entrée plus la sortie et ne traitez pas les estimations comme un usage déclaré. Conservez les estimations dans les traces brutes, clairement étiquetées.

Les p50/p95 d’étape utilisent le **rang le plus proche** (`sorted[ceil(p × n) - 1]`) sur les durées écoulées disponibles des étapes exécutées, tentatives en échec incluses. Publiez le nombre d’échantillons et de rapports exécutés ; les percentiles à couverture partielle ne doivent pas être présentés comme la latence du corpus complet. Sans échantillon de durée, les deux percentiles valent `null`. Les médianes éditoriales de la synthèse regroupent les notes humaines brutes disponibles et indiquent leur nombre ; elles sont uniquement descriptives et ne constituent pas le calcul de comparaison appariée de versions ci-dessous.

Le coût est explicitement `null`/`unavailable` : ni l’application ni cet outil hors ligne n’importent une facturation détaillée. Si une facturation autorisée devient disponible, conservez sa devise, sa fenêtre temporelle, sa méthode d’allocation, ses exclusions et sa source dans des preuves distinctes avant d’affirmer un coût. Les totaux de jetons, la capacité provisionnée, les compteurs manquants et l’absence de frais connus n’établissent ni une génération gratuite ni un retour sur investissement.

### Comparaison appariée à l’aveugle pour les versions ultérieures

Il s’agit d’un **critère proposé à calibrer après la référence**, pas d’un résultat existant :

1. Figez une configuration candidate et un plan de comparaison avant d’inspecter les résultats. Générez une sortie candidate pour **chaque** brief fixe ; conservez les sorties figées de référence plutôt que de régénérer jusqu’à obtenir une paire favorable. Les répétitions supplémentaires doivent être déclarées à l’avance et toutes rapportées. Gardez la mise en page, les références, le réglage de réécriture, la résolution d’affichage et les autres variables hors traitement identiques ; documentez les différences inévitables et les facteurs de confusion.
2. Un coordinateur d’évaluation attribue des étiquettes opaques A/B indépendamment pour chaque brief avec une graine aléatoire enregistrée et une présentation gauche/droite équilibrée. Retirez des vues des évaluateurs les noms de pipelines, horodatages de génération, usages, noms de fichiers et critiques. Gardez la correspondance et la graine cachées aux évaluateurs jusqu’au verrouillage de leurs réponses.
3. Au moins deux humains indépendants notent les deux sorties avec la même grille fixe, puis choisissent A, B, égalité ou aucune, avec des motifs au niveau des cases. Ils voient le brief source et les exceptions approuvées, mais ni les réponses de l’autre ni les constats de LLM. Conservez les préférences individuelles, notes, ordres attribués, motifs des valeurs nulles et désaccords. Un troisième humain à l’aveugle arbitre les préférences divergentes ; conservez le désaccord et l’arbitrage plutôt que de les effacer.
4. Calculez un résultat par brief à partir de l’accord ou de l’arbitrage. La cible de préférence proposée est **au moins 14 des 20 briefs (≥70 %) pour le candidat**. Les égalités, le choix d’aucune sortie, les paires impossibles à évaluer et les sorties candidates en échec/manquantes ne sont pas des victoires du candidat ; ne les retirez jamais du dénominateur. Rapportez séparément la réussite technique. Publiez les décomptes de préférences brutes et arbitrées, ainsi que les désaccords.
5. Pour chaque dimension, prenez la médiane des deux notes indépendantes pour chaque sortie/brief, puis la médiane de ces notes par brief pour chaque pipeline. Exigez qu’aucune médiane candidate ne régresse dans **aucune** dimension ; publiez aussi les différences appariées médianes et le nombre/l’étendue des désaccords entre évaluateurs. Utilisez les mêmes paires évaluables pour les deux pipelines, divulguez les notes manquantes et marquez le critère **non concluant** si l’une des 20 paires a une dimension impossible à évaluer. Ne masquez pas les pertes en regroupant davantage de notes pour les cas favorisés.
6. Enregistrez la décision humaine de version et ses limites. Vingt exemples conçus sont un corpus formatif, pas une preuve de supériorité générale ni de certitude statistique. Élargissez le corpus et la représentation avant toute affirmation générale de qualité ; conservez v1 pour la comparaison historique.

### Évaluer les critiques face aux constats humains exploitables

Les réviseurs sont expérimentaux ; cette référence n’ajoute ni appel de revue ni correction automatique. N’utilisez jamais l’autoévaluation d’un modèle ni la note d’un autre LLM comme vérité de référence.

- Avant de présenter les critiques, deux humains étiquettent indépendamment les constats observables à partir des artefacts réels et du brief. Dans un artefact JSON `annotations`, enregistrez `briefId`, un `findingId` stable, les numéros de cases, la dimension/catégorie, la description, les preuves, le caractère exploitable et une correction concrète permise. Conservez les étiquettes brutes et les désaccords et arbitrez l’ensemble de référence humain. Les exceptions artistiques approuvées et les préférences subjectives ne sont pas des défauts exploitables.
- Exécutez tout réviseur proposé sur les entrées/sorties figées dans un contexte indépendant. Versionnez son modèle, son prompt, sa configuration, sa critique brute, sa latence, ses nombres de requêtes et son usage déclaré dans des artefacts `reviewer-output`/`telemetry`. Cette étape facultative ne fait pas partie des totaux actuels de référence à quatre étapes : rapportez ses métriques séparément selon les mêmes règles d’inconnues et de couverture.
- Les humains associent chaque constat atomique du réviseur à au plus un constat humain exploitable arbitré (même défaut, emplacement et correction étayée). Un vrai positif exige cette correspondance ; des critiques en double du même défaut ne créent pas davantage de vrais positifs. Enregistrez chaque `findingId` du réviseur, l’ID humain correspondant ou null, l’arbitrage et une catégorie de faux positif : `unsupported-observation`, `intentional-exception`, `subjective-preference`, `wrong-location-or-character`, `duplicate` ou `unsafe-or-nonactionable-correction`. Les nouveaux défauts valides découverts exigent une révision documentée de la référence humaine et une renotation de tous les réviseurs comparés, pas un vrai positif automatiquement acquis par le modèle.
- Rapportez les décomptes au niveau du corpus et les résultats par brief : **précision = constats exploitables uniques appariés / tous les constats émis par le réviseur** ; **rappel = constats humains exploitables appariés / tous les constats humains exploitables**. Rapportez les constats humains non appariés (faux négatifs), chaque catégorie de faux positif et les désaccords. Zéro constat émis rend la précision indéfinie, pas égale à 100 % ; zéro positif humain rend le rappel indéfini. Un échec de revue/une sortie manquante est explicite, jamais une critique vide réussie.
- Le seuil initial de précision proposé est **≥80 %** sur les 20 briefs, avec rappel et catégories de faux positifs également rapportés. Une précision indéfinie ou une évaluation incomplète ne peut pas satisfaire ce critère. Ne calibrez les seuils qu’après la référence et enregistrez la décision ; un mauvais rappel doit rester visible même si la précision passe. Si le critère n’est pas atteint, la revue reste **facultative** et la correction automatique reste **désactivée**. Réussir le seul critère de précision n’autorise ni des appels supplémentaires par défaut ni des modifications créatives automatiques.

### Accès aux artefacts, rétention et décisions budgétaires

Seul le pack synthétique fixe est public. Les fichiers de travail `.artifacts/` sont ignorés par Git ; ce n’est pas un contrôle d’accès. Utilisez un espace d’évaluation chiffré à accès restreint. Lisez les artefacts applicatifs uniquement par des points de terminaison authentifiés cloisonnés par propriétaire. Gardez les preuves archivées privées, cloisonnées par propriétaire et versionnées (par exemple sous le préfixe d’artefacts existant du propriétaire avec un ID d’exécution), sans introduire de partage public ni de requêtes interpropriétaires. Les évaluateurs obtiennent un accès explicite via un coordinateur autorisé, pas par des jetons d’accès partagés dans les rapports.

Pour cette évaluation, conservez les instantanés privés complets d’exécution jusqu’à la décision de version puis **90 jours**, sauf si le propriétaire approuve une autre durée enregistrée avant la collecte. Enregistrez l’alias du dépositaire, l’emplacement privé des artefacts, la liste d’accès, l’échéance de rétention et la confirmation de suppression dans l’enregistrement privé d’approbation. Retirez les copies de travail après vérification de l’archivage. À l’échéance, le dépositaire supprime les exports/annotations et utilise la suppression du projet pour nettoyer les artefacts applicatifs ; suivez séparément les artefacts annexes d’ébauche liés/non rattachés. Il n’existe aucun job automatique de rétention d’évaluation, et la suppression de projet applicative ne supprime pas les archives téléchargées. La perte ou l’expiration de preuves doit être marquée indisponible plutôt que remplacée par des résultats inventés.

Avant que des appels supplémentaires de génération/revue deviennent une valeur par défaut, les responsables produit doivent enregistrer une décision et des **plafonds acceptables de requêtes par brief et de durée écoulée p95 par étape**, mesurés face à cette référence, ainsi que des limites de nouvelles tentatives, d’échéance et de budget global. `ceilingApproval` reste `null` tant que cette décision n’existe pas ; ses `stages` doivent nommer les quatre étapes actuelles avec `maxRequestsPerBrief` et `maxP95DurationMs`. Les étapes supplémentaires proposées ont besoin de leurs propres plafonds et preuves de mesure. Le générateur de rapport enregistre la présence d’une approbation, **pas son application ni sa validité**. Aucune étape n’est activée par cet outil et des données de facturation manquantes ne doivent jamais servir à déduire un retour sur investissement ni à justifier des appels supplémentaires.
