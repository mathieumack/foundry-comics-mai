# Guide fonctionnel

Langue : [English](functional-guide.md) | **Français**

## Objectif et périmètre

MAI Comic Studio est une application pédagogique pour découvrir les services Azure et les modèles MAI en créant des BD et des livres illustrés. Ce n’est pas un outil de publication destiné à la production. Utilisez des histoires synthétiques et non sensibles, et uniquement des images de référence que vous êtes autorisé à traiter. Consultez la [FAQ sur l’IA responsable](responsible-ai.md) avant un atelier.

Les libellés de l’interface sont actuellement en français.

## Naviguer dans l’atelier

| Point d’entrée | Expérience utilisateur |
| --- | --- |
| `/` | Atelier créatif authentifié. |
| `/projects` | Bibliothèque privée des BD et livres enregistrés. |
| `/new` | Assistant en trois étapes : décrire l’histoire, choisir un format et préparer le projet. |
| `/projects/{projectId}` | Espace BD avec les personnages partagés et les versions de planches. |
| `/projects/{projectId}/book` | Espace livre avec un navigateur de chapitres et l’éditeur du chapitre actif. |
| `/boards/new` | Génération de BD libre, sans assistant. |

Connectez-vous avec Microsoft Entra ID. Les métadonnées des projets, références, cases, planches et illustrations sont accessibles via l’API authentifiée. Il n’existe pas de partage public des artefacts.

Le thème clair ou sombre suit d’abord la préférence du navigateur. Un choix explicite est enregistré localement. Les illustrations de la bibliothèque représentent le format du projet ; ce ne sont pas des couvertures générées par IA.

## Vue d’ensemble

![Bibliothèque privée, progression des cases de BD et planification des livres suivie d’actions explicites par chapitre](images/functional-workflow.svg)

La [source Excalidraw modifiable](images/functional-workflow.excalidraw) accompagne ce schéma. Les flux ci-dessous distinguent les traitements en arrière-plan des actions qui nécessitent de laisser l’éditeur de livre ouvert.

## Créer une BD

1. Commencez une nouvelle histoire, saisissez l’idée et choisissez le format BD.
2. Choisissez **Ouvrir mon scénario** pour écrire avant de produire les images, ou demandez à MAI de proposer des prompts. Ces suggestions restent en mémoire jusqu’à la soumission d’une planche.
3. Dans **Histoire**, écrivez et enregistrez le scénario indépendamment des images. Dans **Personnages**, ajoutez des personnages nommés au projet et, si vous le souhaitez, téléversez des références PNG ou JPEG.
4. Passez à **Storyboard** pour préparer les prompts visuels et choisir les personnages de chaque case. Le scénario ne les écrit ni ne les modifie automatiquement.
5. Choisissez une mise en page, puis modifiez ou réordonnez les prompts. Une autre mise en page reconstruit les emplacements : vérifiez-les avant de soumettre.
6. Choisissez d’activer ou non la réécriture des prompts, puis générez une nouvelle version de la planche.
7. Dans **Storyboard**, suivez la progression de chaque case. L’illustration sélectionnée et les miniatures s’actualisent à mesure que les images arrivent, sans attendre la composition. Vous gardez le choix de la case sélectionnée.
8. Consultez les prompts effectifs et les erreurs par case. **Résultat** affiche le PNG assemblé après composition ; téléchargez les PNG de cases disponibles ou la planche.

Les références guident l’identité visuelle sans garantir la cohérence. Avant la mise en file, les nouvelles soumissions figent les prompts approuvés, le contexte, la mise en page, les noms et descriptions des personnages sélectionnés, les octets de référence et les paramètres de génération. Modifier un personnage ou remplacer ou supprimer une référence n’affecte que les futures soumissions. Les versions enregistrées affichent les sélections acceptées. Les anciennes versions sans instantané continuent à lire les métadonnées courantes et ne prétendent pas disposer d’entrées figées.

Les exécutions acceptées conservent leurs copies privées des références jusqu’à la suppression définitive du projet. Supprimer le personnage ou la référence source n’efface pas ces copies. Les détails de génération fournissent les identifiants d’exécution et de tentative, les versions du déploiement et du modèle de mise en page, les paramètres et les empreintes des références, sans exposer de chemins de blobs privés. Une version réelle de modèle inconnue reste inconnue. Des entrées reproductibles ne garantissent pas des résultats identiques : les modèles peuvent évoluer et leurs sorties ne sont pas déterministes.

### Enregistrer un scénario modifiable

Le brief propose un public général, un ton d’aventure, le nombre de cases choisi (six par défaut) et une lecture de gauche à droite. Définissez la promesse narrative et la fin. Pour chaque scène, décrivez l’objectif du personnage, l’obstacle et ce qui change. Pour chaque case, décrivez un instant unique, l’action visible et ce que le lecteur doit comprendre. Le cadrage, les positions des personnages, la continuité, les transitions et les notes visuelles séparées sont facultatifs. Ajoutez le dialogue sous forme de répliques ordonnées et choisissez les locuteurs parmi les personnages du projet. Un dialogue non renseigné est distinct d’une case déclarée muette.

Enregistrez le scénario dans **Histoire**. En rouvrant le projet, vous retrouvez sa dernière révision enregistrée. Chaque scène doit contenir au moins une case et le total doit correspondre au format : strip de trois cases, planche dynamique de cinq cases, planche de six cases ou format personnalisé d’une à huit cases. Déplacez les cases au sein d’une scène ou d’une scène à l’autre sans perdre leurs dialogues ni leurs liens avec les personnages. Un enregistrement fondé sur une révision obsolète est refusé ; rechargez pour abandonner vos modifications non enregistrées et voir la dernière version. Pour supprimer un personnage utilisé dans le scénario, retirez d’abord ses apparitions et ses répliques, puis enregistrez.

Les anciennes planches composées uniquement de prompts s’ouvrent comme auparavant. Si le projet n’a pas encore de scénario enregistré, ouvrez une de ses planches et choisissez **Histoire > Adapter cette planche**. L’adaptation copie les prompts enregistrés dans des notes visuelles distinctes et reprend les identifiants de personnages disponibles. Les positions, faits narratifs et dialogues manquants restent non renseignés. La planche n’est pas modifiée. `/boards/new` reste disponible pour la génération libre à partir de prompts.

### Mises en page et limites

| Mise en page | Cases | Disposition |
| --- | ---: | --- |
| Classique | 6 | Trois rangées de deux cases. |
| Strip | 3 | Une rangée de trois cases. |
| Dynamique | 5 | Deux cases, une case pleine largeur, puis deux cases. |
| Ouverture cinéma | 5 | Une case pleine largeur, puis deux rangées de deux cases. |

Sans modèle de mise en page explicite, l’API accepte de un à huit prompts de case non vides. Un modèle explicite impose son nombre exact de cases. L’atelier utilise les emplacements du modèle choisi. La description d’une ébauche accepte de 1 à 10 000 caractères. Les références PNG ou JPEG peuvent atteindre 10 Mio ; la limite de requête HTTP inclut aussi le surcoût multipart.

### Traitement d’une planche

```mermaid
flowchart TD
    Idea[Décrire et relire le récit] --> Edit[Modifier la mise en page, les cases et les personnages]
    Edit --> Submit[Soumettre une nouvelle version]
    Submit --> Validate{Entrées valides pour l’API ?}
    Validate -->|Non| Correct[Afficher l’erreur et corriger]
    Correct --> Edit
    Validate -->|Oui| Queue[Enregistrer la planche Pending et la mettre en file]
    Queue --> Worker[La tâche de fond passe à Processing]
    Worker --> Prepare[Préparer les prompts effectifs et références]
    Prepare --> Panel[Générer les cases en parallèle dans la limite autorisée]
    Panel --> Result{Résultat de la case}
    Result -->|Image produite| Save[Enregistrer le PNG et l’état]
    Result -->|Échec transitoire| Retry{Nouvelle tentative possible ?}
    Retry -->|Oui| Wait[Respecter Retry-After ou attendre un délai borné]
    Wait --> Panel
    Retry -->|Non| Placeholder[Enregistrer l’erreur et un emplacement réservé]
    Result -->|Échec permanent ou rejet de sécurité| Placeholder
    Save --> Notify[Notifier l’atelier du propriétaire]
    Placeholder --> Notify
    Notify --> Scenes[Actualiser l’état et afficher chaque image et miniature disponible]
    Scenes -.-> Poll[Actualiser toutes les 5 secondes pendant le traitement, même sans notification]
    Notify --> Settled{Toutes les cases sont terminées ?}
    Settled -->|Non| Other[Les autres cases continuent]
    Settled -->|Oui| Compose[Composer et enregistrer le PNG de la planche]
    Compose --> Completed[Passer à Completed et récupérer les artefacts via l’API]
    Poll -.-> Scenes
    Worker -->|Échec non géré de la tâche ou de la persistance| Failed[Enregistrer l’échec et permettre une nouvelle livraison]
```

Le traitement et la disponibilité des images sont distincts. Les états `Pending`, `Processing`, `Completed`, `Failed` et `Canceled` conservent leur sens : une planche `Completed` peut contenir des cases `Failed`, remplacées par des emplacements réservés. Un échec isolé n’annule pas les autres cases.

Le diagnostic enregistré apparaît dans tous les onglets et le navigateur de planches. Il compte les cases terminées, échouées et attendues, et distingue un résultat complet, partiel ou sans image exploitable. Une planche de six cases avec quatre images et deux échecs est donc partielle, même après la fin du traitement. Une case de remplacement dans un PNG assemblé ne compte pas comme une image réussie. La disponibilité des artefacts ne mesure ni leur qualité ni leur approbation éditoriale ; la revue éditoriale est distincte.

- **Attente en file :** l’API a enregistré l’état `Pending`, le traitement n’a pas démarré.
- **Quota fournisseur :** le diagnostic de la case signale la limite de requêtes et l’attente entre tentatives. Si les tentatives sont épuisées, il invite à réessayer avec une nouvelle version plus tard.
- **Échec technique :** une explication prédéfinie et sûre propose de générer une nouvelle version.
- **Rejet de sécurité du contenu :** vérifiez la scène et les références avant de créer une version. Les contrôles de sécurité ne sont pas contournés.

Les illustrations accessibles restent dans le storyboard avec un bouton de téléchargement individuel, même si d’autres cases ou la composition échouent. Un PNG de planche disponible peut être téléchargé et contenir des emplacements réservés. Le diagnostic et la case sélectionnée indiquent la marche à suivre en cas d’échec. En l’absence de catégorie historique, une explication technique générique remplace les anciennes informations du fournisseur.

Fermer la page n’interrompt pas la génération. Rouvrez le projet ou la génération pour retrouver les compteurs et diagnostics enregistrés. Les événements de début et de fin ne font que demander une actualisation de l’API. Ils peuvent précéder la visibilité du dernier état ou de la dernière image : le frontend réessaie un nombre limité de fois et affiche chaque image dès son téléchargement. Tant que la planche est en attente ou en traitement, une actualisation toutes les cinq secondes compense les événements manqués et détecte la composition finale. Un téléchargement échoué ne modifie pas les compteurs et ne bloque pas les autres images. L’actualisation périodique réessaie les téléchargements manquants. Aucun rafraîchissement manuel n’est nécessaire en fonctionnement normal.

La file peut redélivrer les tâches dont l’échec n’a pas été géré. Au redémarrage d’une planche inachevée, les cases terminées sont réutilisées si leurs blobs existent. Une planche définitivement `Completed` n’est pas automatiquement rejouée, même si des cases ont échoué.

### Réessayer ou réviser une case

Pour les planches enregistrées avec des entrées figées, l’éditeur propose des actions ciblées :

1. **Réessayer une case en échec** réutilise ses entrées acceptées et le prompt effectif enregistré, sans demander d’images pour les autres cases. Un rejet de sécurité exige une modification appropriée ; les tentatives à l’identique sont interdites, y compris pour un échec technique antérieur dont le prompt a été rejeté depuis.
2. **Créer une autre version de case** fige le prompt révisé et l’utilise littéralement, sans réécriture automatique. Les personnages acceptés, les références, les réglages et la mise en page de la planche sont inchangés. Les autres modifications non enregistrées ne sont pas incluses.
3. Consultez l’historique des versions, leur progression et leurs éventuels échecs ou conseils de sécurité. L’image précédente reste sélectionnée et accessible tant qu’une nouvelle version est en cours ou en échec.
4. **Sélectionnez explicitement une version réussie** pour l’utiliser sur la planche. La tâche recompose la planche sans générer d’images. Vous pouvez revenir à une version réussie antérieure ; aucune n’est remplacée automatiquement.

Une seule commande de case ou de composition peut être active par planche. En cas de conflit, actualisez la page : le travail d’un autre onglet n’est pas écrasé. Fermer puis rouvrir l’éditeur conserve les commandes acceptées, l’historique et la sélection. Après une interruption de soumission ou de mise en file, **reprenez la commande acceptée** plutôt que de créer une version. La commande republiée conserve son identifiant ; la détection des doublons de la file peut retarder une republication dans les dix minutes.

Les anciennes planches sans entrées conservées restent lisibles et téléchargeables. Créez une nouvelle version de planche avant de corriger une case. Si une recomposition échoue, l’ancien PNG reste accessible ; sélectionnez de nouveau la version réussie voulue pour relancer la composition. L’export EPUB attend une composition réussie de la sélection courante pour ne pas exporter silencieusement l’ancienne planche.

Les identifiants de tentative stables et les points de contrôle durables évitent de produire de nouveaux artefacts pour un doublon déjà traité et permettent de réutiliser les PNG sauvegardés. Ils ne garantissent **ni un seul appel au fournisseur ni une seule facturation**. Un délai dépassé après acceptation de la requête mais avant l’enregistrement de l’image laisse un résultat incertain ; réessayer peut déclencher une nouvelle requête.

#### Limites d’exécution et diagnostic des étapes

Le serveur limite les appels aux modèles, les tentatives d’exécution, les nouvelles tentatives par étape et la durée. Le budget enregistré est partagé par les redéliveries et les corrections ultérieures. Réessayer une livraison ou rouvrir l’éditeur ne reconstitue pas le budget. Le délai inclut la file et l’attente entre tentatives. À l’épuisement du budget, la planche enregistre un motif d’arrêt lisible et conserve les images produites. Créez une nouvelle exécution si d’autres appels sont nécessaires. La sélection et la composition des cases déjà enregistrées ne consomment pas le budget d’appels.

Développez **Étapes et limites de génération** dans le diagnostic pour consulter les appels réservés, les tentatives, la date limite absolue, ainsi que l’état et la dernière mise à jour de chaque étape. Un état en cours ancien peut signaler une interruption. La corrélation des exécutions, étapes et tentatives permet de l’analyser sans lire le récit ni les prompts. La consommation historique inconnue est explicitement signalée.

Une réservation peut correspondre à un appel en échec ou d’issue incertaine, pas nécessairement à une image. Les traces distinguent les résultats fournisseur inconnus et l’usage de jetons indisponible. Aucun coût n’est estimé en l’absence d’une source tarifaire configurée et versionnée. Voir les [budgets durables des exécutions de BD](architecture.fr.md#budgets-durables-des-exécutions-de-bd) pour les réglages, le déploiement et les limites de mesure.

## Exporter un livre numérique EPUB

Utilisez **Exporter en EPUB** depuis l’espace de travail du projet. Le téléchargement est effectué à la demande via l’API authentifiée, sans workflow GitHub ni automatisation d’export. Terminez la génération et enregistrez vos modifications : l’action est désactivée si le contenu est incomplet ou modifié sans être enregistré. Laissez la page ouverte jusqu’au début du téléchargement de `<titre-du-projet>.epub`. Le nom du fichier est normalisé automatiquement.

- **Livres illustrés :** EPUB 3.3 à texte redistribuable, avec couverture, titre et identifiant du projet, sommaire, texte dans l’ordre des chapitres enregistrés et illustrations PNG disponibles. La première illustration disponible figure aussi sur la couverture. Toutes les illustrations sont facultatives, mais chaque chapitre exige un texte enregistré. Le texte brut et les sauts de paragraphes et de lignes sont préservés ; le HTML saisi est traité comme du texte.
- **BD :** EPUB 3.3 à mise en page fixe avec une page par planche composée terminée, de la plus ancienne à la plus récente, puis par identifiant en cas d’égalité. Toutes les versions terminées sont incluses. Les versions échouées ou annulées sont ignorées ; une génération réussie rétablit l’export. Il n’existe pas de champ d’ordre éditorial séparé. Chaque page reprend les dimensions, les proportions et la disposition des cases du PNG, y compris les emplacements réservés.
- Les deux formats incluent un document de navigation et une date de modification. La langue est `und` (indéterminée), faute de langue enregistrée dans le projet. Aucun nom d’auteur n’est déduit du compte.
- Les images privées sont intégrées et non liées à des URL d’API. Le téléchargement est autorisé pour le propriétaire, sans mise en cache ni nouvel artefact enregistré. Une fois téléchargé, l’EPUB est un fichier ordinaire non chiffré : gardez-le privé ou partagez-le délibérément.

Un projet vide est rejeté avec des indications. Pour une BD, attendez la fin des traitements et disposez d’au moins une planche terminée. Un PNG de planche manquant nécessite de régénérer la planche ; réessayez en cas d’erreur de stockage transitoire. Les illustrations de livre manquantes sont omises. Si une planche s’est terminée dans un autre onglet, rouvrez l’espace de travail avant d’exporter.

### Compatibilité des liseuses et validation

Les lecteurs réservés au texte redistribuable, dont certaines extensions et anciennes liseuses à encre électronique, peuvent ignorer les zones d’affichage ou les métadonnées de présentation. Utilisez un lecteur prenant en charge la mise en page fixe pour les BD. Le texte d’une planche rasterisée n’est ni sélectionnable ni extractible, et sa police n’est pas redimensionnable. Le texte des livres peut être redistribué ; pagination et placement des illustrations dépendent du lecteur. Kindle n’ouvre pas nativement les EPUB. La conversion et l’envoi à l’appareil ne sont pas garantis.

La grille suivante décrit des **vérifications manuelles, non effectuées en CI**, qui ne dispose pas de liseuses de bureau :

| Lecteur | Livre | BD | Validation |
| --- | --- | --- | --- |
| Apple Books (macOS/iOS) | Ouverture, couverture, sommaire, taille du texte, illustrations, lecture hors ligne | Zone fixe, ordre, adaptation portrait/paysage | À vérifier manuellement |
| Visionneuse Calibre | Ouverture, liens du sommaire, chapitres sans image | Mise en page fixe selon la version installée ; ne pas supposer que la conversion la conserve | À vérifier manuellement |
| Thorium Reader | Ouverture, sommaire, texte et images | Mise en page fixe, navigation et proportions | À vérifier manuellement |
| Lecteur à mise en page fixe (Apple Books ou Thorium) | — | Comparer chaque page à son PNG source et tester des dimensions variées | À vérifier manuellement |

Les tests automatisés couvrent le conteneur ZIP, l’encodage XML, les métadonnées, l’ordre des chapitres et planches, les ressources intégrées, l’isolation des propriétaires, l’annulation et les deux mises en page. Les tests facultatifs EPUBCheck 5.3.0 valident des exemples de livres et de BD sans erreurs ni avertissements, sans exporter les projets utilisateurs. L’API utilise les API .NET ZIP et XML et lit les en-têtes PNG sans décoder les images ; elle n’ajoute pas de bibliothèque d’exécution EPUB.

Pour lancer la validation facultative, installez Java 17 ou ultérieur, téléchargez et extrayez la [version EPUBCheck 5.3.0](https://github.com/w3c/epubcheck/releases/tag/v5.3.0), puis exécutez à la racine du dépôt :

```bash
export EPUBCHECK_JAR=/absolute/path/to/epubcheck-5.3.0/epubcheck.jar
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~Epub
```

Sans `EPUBCHECK_JAR`, seuls les cas d’intégration EPUBCheck sont ignorés ; les tests du paquet et les tests unitaires sont exécutés.

## Production de l’image d’une case

```mermaid
flowchart TD
    Input[Prompt de la case et contexte] --> Rewrite{Réécriture activée ?}
    Rewrite -->|Oui| Thinking[MAI-Thinking-1 prépare le prompt effectif]
    Rewrite -->|Non| Original[Conserver le prompt d’origine]
    Thinking --> Characters[Identifier les personnages sélectionnés]
    Original --> Characters
    Characters --> References{Images de référence disponibles ?}
    References -->|Oui| Sheet[Construire une planche de références et des indications d’identité]
    References -->|Non| TextImage[Demander une image à partir du texte]
    Sheet --> EditImage[Demander une image guidée par les références]
    TextImage --> MAI[MAI-Image-2.5-Pro]
    EditImage --> MAI
    MAI --> Outcome{Résultat}
    Outcome -->|Image| Store[Enregistrer le PNG privé et l’état Completed]
    Outcome -->|Échec transitoire| Retry{Nouvelle tentative possible ?}
    Retry -->|Oui| Delay[Respecter Retry-After ; pour un 429 sans délai, attendre au moins 60 secondes]
    Delay --> MAI
    Retry -->|Non| Error[Enregistrer l’état Failed et une erreur visible]
    Outcome -->|Échec permanent ou rejet de sécurité| Error
    Store --> Progress[Notifier le propriétaire et afficher l’image dans le storyboard]
    Store --> Board[Recadrer à la taille de l’emplacement sans déformation]
    Error --> Blank[Utiliser un emplacement réservé sur la planche]
```

Les cases standard demandent des images de 1 024 × 1 024 pixels et les cases pleine largeur des images de 1 365 × 768 pixels. La composition recadre les images pour les adapter aux emplacements. L’aperçu et l’image source générée n’ont pas nécessairement les mêmes dimensions.

## Créer un livre illustré

1. Saisissez une idée et choisissez le format livre dans l’assistant.
2. Créez le projet et demandez un plan de 1 à 30 chapitres. La planification est mise en file et peut finir après la fermeture de la page.
3. Relisez les titres, résumés, événements liés aux personnages et notes de continuité. Enregistrez explicitement vos modifications.
4. Sélectionnez un chapitre. Générez son texte, modifiez-le au besoin et enregistrez.
5. Saisissez un prompt d’illustration ou laissez l’API le construire à partir des métadonnées du chapitre. Générez une image pour ce chapitre.
6. Répétez chapitre par chapitre ou utilisez l’action de génération des éléments manquants, qui coordonne les étapes inachevées de texte et d’image depuis le navigateur.

La demande de texte inclut le plan global actuel et le texte des chapitres précédemment générés. Ce contexte ne garantit pas la cohérence. Les illustrations de livre utilisent seulement des prompts textuels : elles n’exploitent pas les planches de références de BD et n’illustrent pas automatiquement tout le texte.

### Flux du livre et des illustrations

```mermaid
flowchart TD
    Idea[Créer un projet de livre à partir d’une idée] --> Plan[Mettre la planification en file]
    Plan --> Worker[Tâche dédiée au plan de livre]
    Worker --> Review[Interroger le plan, relire et modifier les chapitres]
    Review --> Save[Enregistrer le plan et les modifications de texte]
    Save --> Choose{Choisir une action pour le chapitre}
    Choose -->|Rédiger| Text[L’API appelle MAI-Thinking-1 avec le plan et le texte précédent]
    Choose -->|Illustrer| Prompt[Utiliser le prompt enregistré ou en construire un pour le chapitre]
    Prompt --> Image[L’API appelle MAI-Image-2.5-Pro sans références]
    Text --> ProseState[Enregistrer l’état du texte, le contenu ou l’erreur]
    Image --> ImageState[Enregistrer l’état de l’image et le PNG privé, ou l’erreur]
    ProseState --> Continue[Relire et relancer séparément les étapes inachevées]
    ImageState --> Continue
    Continue --> Choose
```

### Enregistrer, reprendre et régénérer

- **Planification :** mise en file durable et interrogée par le navigateur. Une soumission échouée peut être répétée sans créer un autre projet.
- **Recréation du plan :** remplace les champs du plan. La tâche conserve les identifiants de chapitres, le texte et les illustrations par position lorsque celle-ci existe encore. Un plan plus court retire les chapitres suivants du plan actuel. Vérifiez la cohérence des éléments conservés.
- **Génération de texte ou d’images :** appels API au premier plan. Gardez la page ouverte jusqu’à la fin. La génération des éléments manquants n’est pas une tâche durable de livre entier.
- **Résultats indépendants :** le texte et l’image ont chacun leur état et leur erreur. L’échec de l’un n’invalide pas le résultat enregistré de l’autre.
- **Régénération d’image :** remplace l’image au chemin stable du chapitre. L’application ne conserve pas les anciennes versions d’illustration.
- **Modifications non enregistrées :** un avertissement s’affiche avant de quitter un contenu modifié. Ces modifications dans le navigateur ne constituent pas un point de contrôle durable.
- **Réouverture :** retrouve le contenu enregistré et l’état des étapes. Une requête interrompue peut nécessiter un nouvel essai explicite ; les interruptions du processus du livre entier ne sont pas reprises automatiquement.

## Comprendre les échecs et les résultats

| Situation | Comportement attendu ou action |
| --- | --- |
| Titre, nombre de cases, nombre de chapitres ou référence invalide | Corrigez la saisie avant de soumettre. |
| Planche en attente prolongée | La tâche peut être en file ou entre deux tentatives. Consultez les contrôles de déploiement pour inspecter les exécutions. |
| Réponse HTTP `429` du fournisseur | Les tentatives attendent le délai demandé. Cela ne signale pas nécessairement un blocage. Une case passe explicitement en échec si les tentatives sont épuisées. |
| Case bloquée | Lisez l’erreur, révisez la demande et créez une version ; ne contournez pas les contrôles de sécurité. |
| Échec technique de planche | Un échec isolé peut laisser un emplacement réservé. Un échec non géré est enregistré et peut provoquer une redélivrance qui réutilise les cases terminées. |
| Notifications indisponibles | Actualisation toutes les cinq secondes pendant la génération. Si l’état reste ancien, vérifiez la connexion API ; l’exploitation peut inspecter les liaisons de notification Service Bus. |
| Échec de planification de livre | Réessayez. Une réponse de modèle invalide ne remplace pas les chapitres enregistrés. |
| Échec du texte ou de l’image d’un chapitre | Consultez l’erreur et relancez seulement l’étape concernée. |
| Identifiant de projet ou d’artefact d’un autre utilisateur | Aucun accès ne doit être accordé : l’API résout les données dans la partition du propriétaire authentifié. |

Il n’existe pas d’export PDF, d’édition collaborative, de workflow de publication ni d’engagement de support de production. L’état `Canceled` peut être enregistré, mais aucune route d’annulation n’est proposée à l’utilisateur.

Consultez le [déploiement](deployment.md) pour le diagnostic opérationnel et l’[architecture](architecture.fr.md) pour les données, files, interfaces HTTP et limites de confiance.

## Référence éditoriale et de fiabilité (E01)

### Corpus fixe et preuves actuelles

Le [corpus v1](../evaluations/comic-baseline/v1/corpus.json) rassemble **20 briefs synthétiques fixes** : récits muets, dialogues, personnages récurrents, continuité de lieux ou d’accessoires, révélations, texte dense, mises en page et exceptions stylistiques délibérées. E01-01 à E01-18 passent par l’assistant BD ; E01-19 et E01-20 conservent le parcours libre. Deux robots géométriques originaux de 96 × 96 pixels sont intégrés sous forme de PNG sans perte avec leur empreinte SHA-256, leur description et une autorisation MIT. Ils ne représentent ni personnes réelles ni personnages externes. L’initialisation extrait `pip.png` et `moss.png`, prêts à téléverser sans conversion ni service d’images.

La [grille fixe](../evaluations/comic-baseline/v1/rubric.json) définit **chaque note de 1 à 5** pour la clarté du récit, l’identité des personnages, la continuité et l’ordre de lecture. Évaluez la fidélité et la lisibilité du texte dans les constats et preuves de clarté et d’ordre de lecture, pas comme réussite technique. Les silhouettes, rêves, flashbacks et éclairages colorés prévus par le brief ne sont pas automatiquement des défauts.

**Aucune référence issue de mesures réelles n’est encore établie.** Le [registre des preuves](../evaluations/comic-baseline/v1/baseline-status.json) consigne les vingt briefs avec des sorties, configurations et notes explicitement indisponibles. Ce n’est pas un rapport d’évaluation terminé. Pour satisfaire les critères de preuves réelles, il faut autoriser les appels payants, conserver les résultats de manière privée, recueillir des notes humaines indépendantes et obtenir les décisions du responsable produit. Ni tests unitaires, ni entrées provisoires, ni notes de LLM ne s’y substituent.

Conservez les briefs v1, les références, la grille et la procédure pour les comparaisons. Ne les modifiez que dans une nouvelle version du corpus, en justifiant la modification et en établissant une nouvelle référence. Ne corrigez pas silencieusement les exemples difficiles. Les sorties restent non déterministes. Chaque exécution ou répétition a son propre répertoire et identifiant. Ne remplacez pas une tentative et ne retenez pas seulement la meilleure.

### Reproduire une exécution

Prérequis : .NET 10 et PowerShell 7, autorisation explicite des appels payants, accès à un déploiement pédagogique autorisé et deux évaluateurs humains indépendants. L’outil hors ligne ne requiert pas d’identifiants Azure, n’appelle aucun modèle et ne modifie ni valeurs par défaut, ni documents, ni files, ni contrats.

Depuis la racine du dépôt :

```powershell
# Only creates pending records and extracts the two authorized reference PNGs.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 -Initialize

# After collecting evidence, validates run.json and artifact hashes, then emits JSON.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 > .artifacts/comic-baseline/baseline-001/summary.json

# Credential-free regression checks; these are not live quality measurements.
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~ComicBaselineTests
```

1. **Figer la configuration.** Dans `run.json`, consignez le `pipelineRevision` réellement déployé, distinct du `harnessRevision` capturé pour la version locale de l’outil. Enregistrez noms de déploiement et versions réelles des modèles de texte et d’image, versions résolues des SDK et paquets, parallélisme, nombre de tentatives, délai de base et révision de la politique de sécurité. Une mise à niveau automatique peut rendre obsolète la version demandée par Bicep. Archivez un instantané assaini par brief comme artefact `configuration`, éventuellement désigné par `sdkVersions`. Les réglages indisponibles restent `null`, avec leur motif ; `configurationComplete` reste alors faux. N’exportez ni points de terminaison, ni variables d’environnement, ni jetons, ni chaînes de connexion, ni identités réelles.
2. **Reprendre les entrées exactes.** Exécutez chaque brief une fois, par identifiant, en anglais, avec la réécriture activée et le modèle de mise en page et le nombre de cases attendus. Pour les cas guidés, saisissez `story` tel quel et archivez la première ébauche sans correction. Pour les cas libres, saisissez `story` comme contexte et `panelPrompts` tels quels, sans ébauche. Ajoutez chaque référence comme personnage nommé avec sa description et son PNG, sélectionnez-les dans toutes les cases et laissez inchangées les métadonnées du projet jusqu’à la fin. Archivez le contexte, le style, les prompts, les sélections et la mise en page soumis comme preuves `approved-input`, y compris tout réglage autre que la valeur par défaut. Si l’ébauche ne respecte pas le brief, conservez-la et annotez-la.
3. **Conserver chaque résultat.** Utilisez un projet ou une planche distincte, limitée au propriétaire, par brief. Archivez le premier résultat, y compris les échecs, rejets de sécurité et planches partielles. Les tentatives normales du worker et du SDK appartiennent à cette exécution ; une nouvelle soumission utilisateur devient une autre exécution versionnée. Conservez la réponse d’ébauche, la réponse authentifiée finale, les prompts d’origine et effectifs, les états et erreurs, et tous les PNG de cases et de planche disponibles. Lisez via l’API du propriétaire connecté, jamais par export non partitionné ou en rendant les blobs publics.
4. **Renseigner le rapport.** Le [contrat d’exécution](../evaluations/comic-baseline/v1/run.schema.json) définit les champs. `technicalOutcome` vaut `succeeded` uniquement si toutes les cases attendues et la planche sont disponibles et valides. Une planche `Completed` avec un emplacement réservé est `partial`. Utilisez `failed`, `safety-rejected` et `canceled` pour les états terminaux correspondants et conservez un `errorCategory` assaini. Ne contournez pas la sécurité et ne modifiez pas le brief pour réussir. Documentez les artefacts manquants, erreurs et lacunes de collecte.
5. **Établir le manifeste.** Placez les fichiers sous le répertoire d’exécution, de préférence sous `<brief-id>/…`. Ajoutez les entrées `artifacts` avec `kind`, un `path` relatif avec des barres obliques et l’empreinte SHA-256 en minuscules obtenue avec `(Get-FileHash -LiteralPath <file> -Algorithm SHA256).Hash.ToLowerInvariant()`. N’utilisez ni URL publique, ni chemin absolu, ni remontée de répertoire, ni lien symbolique. L’outil vérifie les empreintes sans télécharger. Il exige l’entrée approuvée, la réponse de génération, la configuration et, pour les planches réussies, tous les PNG de cases et de planche. Les annotations humaines brutes, la sortie de revue et la télémétrie ont leurs propres types.
6. **Noter indépendamment.** Avant de voir une critique générée, deux personnes examinent la planche à la même résolution native avec le brief, les références et les exceptions. Chaque entrée `ratings` comprend un pseudonyme `evaluator`, quatre `scores` entiers et des éléments `evidence` par dimension citant les cases. Exemple de continuité : « Case 3 : le colis change de couleur après avoir été remis. » Une dimension impossible à évaluer vaut `null` avec une explication, jamais 0 ni une note neutre inventée. Annotez aussi les cas impossibles à examiner. Conservez les deux notes brutes, leurs écarts et l’arbitrage dans un artefact `annotations`, sans les réduire à un consensus.
7. **Valider, figer et approuver.** Générez le résumé et vérifiez les identifiants en attente, les lacunes de configuration, la couverture et les vingt rapports. `pendingEvidenceBriefIds` vérifie la présence de preuves de base, pas leur exactitude ni l’autorisation d’une mise en production. Vérifiez manuellement quantités et diversité des images, provenance humaine, résultats et qualité des annotations. Figez le répertoire, son manifeste, son résumé, la fenêtre UTC, la version du protocole (révision de ce dépôt) et l’approbation dans le stockage privé. Mettez à jour le registre uniquement avec des identifiants de version approuvés et non sensibles et des états réels. Ne commitez ni sorties ni notes.

### Mesures par étape et valeurs inconnues

Renseignez `scaffold`, `rewrite`, `image` et `composition` séparément :

| Champ | Mesure et interprétation |
| --- | --- |
| `traces` | Copiez les `scaffoldTraces` et les `traces` des cases, regroupées par `project-scaffold`, `prompt-rewrite` et `panel-image`. Préservez les compteurs indépendamment nullables et `usageSource` ; ne recopiez pas deux fois les traces d’ébauche. La composition n’a pas de trace de modèle. Conservez les métadonnées autorisées, pas les réponses du fournisseur. |
| `requestCount` | Comptez les tentatives réelles d’appels aux modèles, y compris les nouvelles tentatives de l’application, du SDK, du transport et les redéliveries. Dans `measurementEvidence`, joignez une télémétrie non échantillonnée et isolée pour l’exécution ou une autre source vérifiée. Lectures API, interrogation, notifications et composition locale ne comptent pas. La longueur des traces ne mesure que `capturedInvocationCount`. Laissez le compte `null` si des tentatives masquées ou lacunes persistent. |
| `retryCount` | Comptez les tentatives supplémentaires vérifiées pour chaque demande logique, y compris celles dues aux redéliveries, en citant la source. Pour plusieurs cases, ne soustrayez pas simplement un au nombre de requêtes. Les agrégats partagés ou échantillonnés du coordinateur d’images ne prouvent pas le compte exact par exécution. |
| `wallDurationMs` | Mesurez le temps écoulé de l’étape, attentes comprises, avec une horloge monotone ou des spans corrélés non échantillonnés. Mesurez la durée du lot d’images, pas la somme des appels qui se chevauchent. Conservez `durationMs` par invocation dans les traces. Sans preuve distincte, la durée de composition, de bout en bout ou en file reste `null`. Archivez les durées de la soumission à l’état terminal et de la file dans la télémétrie. |
| `state` | Distinguez `not-run`, `not-applicable`, `completed`, `failed`, `canceled` et `unknown`. Aucune ébauche n’est applicable en parcours libre, et la composition ne fait aucun appel au modèle. Ni l’un ni l’autre n’implique une durée mesurée nulle. |

Toute mesure non nulle exige `measurementEvidence`. Zéro n’est valable que s’il est observé, déclaré par le fournisseur ou que l’absence d’appel est établie, jamais pour une donnée manquante. Une réponse perdue peut laisser inconnus le résultat et la facturation.

Les totaux de requêtes et de nouvelles tentatives ne sont renseignés que si le compte de chaque brief est connu ; sinon le total reste `null` avec sous-total et couverture. Les jetons sont additionnés séparément pour chaque champ à partir des valeurs `provider-reported`. Un `reportedSubtotal` ne constitue pas un total complet. `completeTotal` reste `null` tant qu’une requête comptée n’a pas de compteur correspondant pour ce champ. Ne déduisez pas le total en additionnant entrée et sortie ; conservez les estimations signalées dans les traces brutes.

Les p50 et p95 suivent le **rang le plus proche** (`sorted[ceil(p × n) - 1]`) sur les durées disponibles, y compris les échecs. Publiez le nombre de mesures et de rapports avec étape exécutée. Une couverture partielle ne représente pas tout le corpus ; sans mesure, les percentiles sont `null`. Les médianes éditoriales et leur effectif décrivent les notes humaines brutes disponibles ; elles ne sont pas le calcul de comparaison appariée ci-dessous.

Le coût est `null` ou `unavailable` : ni l’application ni l’outil hors ligne n’importent de factures détaillées. Si une facturation autorisée devient disponible, consignez séparément sa devise, sa période, sa méthode d’affectation, ses exclusions et sa source avant d’annoncer un coût. Les jetons, la capacité provisionnée, les compteurs manquants et l’absence de frais connus ne démontrent ni gratuité ni rentabilité.

### Comparaison appariée en aveugle pour les futures versions

Il s’agit d’un **critère proposé à calibrer après la référence**, pas d’un résultat établi :

1. Figez la configuration candidate et le plan de comparaison avant de voir les résultats. Produisez un résultat candidat pour **chacun** des briefs. Conservez les sorties de référence, sans les régénérer jusqu’à obtenir une paire favorable. Déclarez à l’avance et rapportez toutes les répétitions. Gardez identiques la mise en page, les références, la réécriture, la résolution d’affichage et les autres variables non étudiées. Documentez les différences inévitables.
2. Le coordinateur attribue des libellés A/B opaques pour chaque brief, avec une graine enregistrée et une présentation gauche/droite équilibrée. Masquez le nom du pipeline, l’heure, l’usage, les noms de fichier et les critiques. Ne révélez ni la correspondance ni la graine avant le verrouillage des réponses.
3. Au moins deux personnes notent indépendamment les deux résultats avec la grille fixe et choisissent A, B, égalité ou aucun, avec des raisons par case. Elles voient le brief et ses exceptions, pas les réponses d’autres évaluateurs ni les constats d’un LLM. Conservez préférences, notes, ordres, raisons des valeurs nulles et désaccords. Une troisième personne arbitre en aveugle ; conservez aussi le désaccord.
4. Établissez un résultat par brief par accord ou arbitrage. La cible proposée est **au moins 14 des 20 briefs (≥ 70 %) en faveur du candidat**. Les égalités, absences de préférence, paires non évaluables et candidats échoués ou manquants ne sont pas des victoires et restent au dénominateur. Publiez séparément les réussites techniques, les préférences brutes et arbitrées et les désaccords.
5. Pour chaque dimension, prenez la médiane des deux notes indépendantes par sortie et brief, puis leur médiane globale par pipeline. Aucune dimension ne doit régresser. Publiez aussi les différences appariées médianes et le nombre et l’amplitude des désaccords. Utilisez les mêmes paires évaluables, signalez les notes manquantes et déclarez le critère **non concluant** si une des vingt paires manque d’une dimension évaluable. Ne masquez pas les pertes par une surreprésentation des résultats favorables.
6. Enregistrez la décision humaine et ses limites. Vingt exemples conçus pour l’exercice ne prouvent aucune supériorité générale ni certitude statistique. Élargissez le corpus et sa représentativité avant de généraliser ; conservez v1 pour la comparaison historique.

### Comparer les critiques aux constats humains exploitables

Les revues sont expérimentales. Cette référence n’ajoute ni appel de revue ni correction automatique. Une note du modèle sur lui-même ou d’un autre LLM ne constitue pas une vérité terrain.

- Avant de dévoiler les critiques, deux personnes qualifient indépendamment les constats observables à partir des artefacts et du brief. Consignez dans un JSON `annotations` le `briefId`, un `findingId` stable, les numéros de cases, la dimension et la catégorie, la description, la preuve, le caractère exploitable et une correction concrète et autorisée. Conservez les constats bruts et désaccords et arbitrez le jeu de référence humain. Les exceptions artistiques approuvées et les préférences subjectives ne constituent pas des défauts exploitables.
- Évaluez toute revue proposée sur les entrées et sorties figées, dans un contexte indépendant. Versionnez son modèle, prompt, réglages, critique brute, latence, nombre d’appels et usage déclaré dans `reviewer-output` ou `telemetry`. Cette étape facultative est séparée des quatre étapes de référence ; appliquez les mêmes règles de valeurs inconnues et de couverture.
- Faites correspondre chaque constat atomique de revue à au plus un constat humain exploitable arbitré, pour le même défaut, au même emplacement et avec une correction fondée. C’est la condition d’un vrai positif ; un doublon ne l’augmente pas. Enregistrez `findingId`, l’identifiant humain associé ou `null`, l’arbitrage et une catégorie de faux positif : `unsupported-observation`, `intentional-exception`, `subjective-preference`, `wrong-location-or-character`, `duplicate` ou `unsafe-or-nonactionable-correction`. Un nouveau défaut valide exige une révision documentée de la référence humaine et un nouveau calcul pour toutes les revues comparées, pas un vrai positif automatique.
- Publiez les effectifs du corpus et les résultats par brief : **précision = constats exploitables distincts appariés / constats de revue émis** ; **rappel = constats humains exploitables appariés / constats humains exploitables**. Signalez les faux négatifs, toutes les catégories de faux positifs et les désaccords. Sans constat émis la précision est indéfinie, pas 100 %. Sans positif humain le rappel est indéfini. Une revue échouée ou absente n’est pas une critique vide réussie.
- Le seuil initial proposé est une précision **≥ 80 %** sur les vingt briefs, avec rappel et catégories de faux positifs publiés. Une précision indéfinie ou une évaluation incomplète ne passe pas. Après établissement de la référence, calibrez les seuils et consignez la décision. Même avec une bonne précision, un rappel faible doit rester visible. En cas d’échec, la revue reste facultative et la correction automatique désactivée. La précision ne suffit pas à autoriser de nouveaux appels par défaut ni des modifications créatives automatiques.

### Accès aux artefacts, conservation et décisions de budget

Seul le corpus synthétique fixe est public. Git ignore les fichiers de travail `.artifacts/`, ce qui ne constitue pas un contrôle d’accès. Utilisez un espace de travail chiffré à accès restreint. Lisez les artefacts de l’application seulement via les routes authentifiées et limitées au propriétaire. Archivez les preuves en privé avec un périmètre propriétaire et une version, par exemple sous son préfixe existant avec l’identifiant d’exécution. N’introduisez ni partage public ni requête inter-propriétaires. L’accès des évaluateurs est accordé explicitement par un coordinateur autorisé, sans jeton partagé dans les rapports.

Conservez les instantanés privés jusqu’à la décision de publication, plus **90 jours**, sauf autre durée préalable approuvée et consignée. Inscrivez le pseudonyme du responsable, l’emplacement privé, la liste d’accès, l’échéance et la confirmation de suppression dans l’approbation privée. Retirez les copies de travail après vérification de l’archive. À échéance, le responsable efface exports et annotations et supprime les projets pour nettoyer les artefacts de l’application ; suivez séparément les artefacts annexes d’ébauche liés ou non réclamés. Aucune tâche automatique de rétention n’existe et la suppression du projet n’efface pas les archives téléchargées. Une preuve perdue ou expirée est déclarée indisponible, jamais remplacée par une invention.

Avant d’activer des appels supplémentaires de génération ou de revue par défaut, les responsables produit doivent consigner leur décision et des **plafonds par étape de requêtes par brief et de durée écoulée p95**, mesurés face à cette référence, ainsi que les limites de tentatives, de délai et de budget global. `ceilingApproval` reste `null` sans décision. Ses `stages` doivent couvrir les quatre étapes actuelles et leurs `maxRequestsPerBrief` et `maxP95DurationMs`. De nouvelles étapes nécessitent des plafonds et mesures propres. Le rapport constate la présence d’une approbation sans vérifier son application ni sa validité. L’outil n’active aucune étape. L’absence de facturation mesurée ne justifie ni une estimation de rentabilité ni des appels supplémentaires.
