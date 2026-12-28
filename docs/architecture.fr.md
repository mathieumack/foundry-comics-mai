# Architecture

Langue : [English](architecture.md) | **Français**

Cette page décrit l’application pédagogique implémentée, et non une architecture de référence pour la production. Consultez le [guide fonctionnel](functional-guide.fr.md) pour les parcours utilisateur et les flux fonctionnels, et la [FAQ sur la transparence](responsible-ai.fr.md) pour l’usage prévu, les limites de l’IA et les licences.

## Composants de l’application

| Composant | Responsabilité |
| --- | --- |
| Blazor WebAssembly | Interface utilisateur, authentification MSAL, bibliothèque de projets limitée au propriétaire, Studio conversationnel (seule surface de création et de modification des BD et des livres), éditeur de lettrage spatial conservé, téléversement de références, interrogation périodique de l’état et client API. |
| API .NET | Frontière HTTP authentifiée, vérifications de propriété, validation, persistance, diffusion en continu des références/artefacts, soumission aux files, création d’ébauches de BD et génération au premier plan des textes/images de chapitres. |
| Tâche de génération de planches | Consomme la file des planches, réécrit éventuellement les prompts, génère les cases, compose les planches, persiste les états et émet les notifications de progression (le Web n’y est pas abonné : il interroge l’état sauvegardé). |
| Tâche de génération de plans de livres | Consomme la file des plans de livres, génère et valide des plans structurés, et persiste les chapitres modifiables et les états. |
| Tâche de préparation de BD | Consomme la file de préparation existante et enregistre les propositions textuelles Creator, les distributions/scénarios Kickoff et les relectures consultatives explicitement demandées. |
| Bibliothèque partagée | Types de données/configuration interprocessus, contexte Cosmos, messages versionnés, politique d’exécution des BD et contexte de case borné. |

Le déploiement comprend cinq services : `web`, `api`, `generationjob`, `bookplanjob` et `comicpreparationjob`. Les deux derniers partagent le code du worker textuel, mais utilisent des files et une mise à l’échelle indépendantes. Des ressources Azure AI Search et de projet/hôte de capacités Foundry sont provisionnées, mais les services de génération actuels n’effectuent pas de récupération fondée sur la recherche et n’utilisent pas d’orchestration par agents hébergés.

Le [harnais créatif](creative-harness.fr.md) s’appuie sur ces composants au lieu de remplacer leur pile technique : des contrôles d’exécution déterministes encadrent les adaptateurs créatifs et la sélection humaine. Son [récit de construction](harness-design-rationale.fr.md) et son [diagramme de flux de contrôle](diagrams/creative-harness.fr.md) expliquent le socle réutilisable et sa première intégration volontairement limitée aux BD.

GitHub Actions déploie le même graphe de ressources `azd` à l’aide d’une identité de déploiement fédérée, distincte de l’identité d’exécution de l’application. Des informations d’identification OIDC limitées à la branche authentifient à la fois azd et Azure CLI ; les correspondances de variables d’environnement dans `infra/main.parameters.json` permettent de configurer le pipeline, tandis que `infra/main.bicepparam` reste la source des paramètres de provisionnement. Les exécutions ciblant le même environnement sont sérialisées. Consultez le [déploiement](deployment.fr.md#configurer-github-actions) pour la configuration et les limites des autorisations.

La gestion de l’application d’authentification est conditionnelle : sans `EXISTING_ENTRA_CLIENT_ID`, deux modules Microsoft Graph créent/mettent à jour l’application et le principal de service, puis configurent les URI de redirection de la SPA déployée. Avec un ID client existant, les deux modules sont ignorés sans interroger Graph ; un administrateur prend en charge l’application, l’étendue/le consentement et la configuration des redirections en dehors du déploiement continu. Dans les deux modes, l’API et le frontend utilisent le même ID client résolu et l’étendue `access_as_user`. Le paramètre facultatif `EXISTING_ENTRA_API_AUDIENCE` remplace l’URI d’identificateur d’API conventionnel uniquement en mode réutilisation. Cela sépare les droits de déploiement Azure/RBAC des droits de gestion des applications Graph sans modifier l’authentification à l’exécution.

![Vue d’ensemble des composants et des traitements de l’application](images/solution-architecture.svg)

La [source Excalidraw modifiable](images/solution-architecture.excalidraw) accompagne cette vue d’ensemble. Elle omet volontairement les dépendances utilisées uniquement pour le provisionnement et les limites réseau détaillées. Le schéma montre la surface Web réduite au Studio et le hub SignalR sans abonné Web, conformément au texte et aux diagrammes Mermaid de cette page.

## Surface Web uniquement Studio

L’issue n° 147 (dernière phase de l’epic n° 140) a retiré l’interface Web classique : assistants de création, compositeur de planche libre, éditeurs de scénario, de storyboard, de distribution/bible visuelle, de continuité, de rythme et éditorial, cartes de préparation, éditeur de versions de case, synthèse d’exécution créative et badges de traces IA, ainsi que le client SignalR du Web. Le Web expose désormais un parcours principal : la bibliothèque (`/` et `/projects`, « Mes histoires ») liste les BD et les livres, et chaque carte ouvre `/studio/{projectId}` ; l’en-tête propose **Nouvelle BD** (`/studio`) et **Nouveau livre** (`/studio?type=book`). `/studio` accepte `type` (`book` ou `comic` présélectionne le type d’histoire d’un nouveau projet), `inspire` (un point de départ d’idées appliqué une seule fois, jamais par-dessus le texte de l’auteur) et `board` (sélectionne cette planche ; une planche étrangère au projet est refusée avec un avis).

```mermaid
flowchart LR
  Browser[Navigateur : Blazor WebAssembly] --> Library[Bibliothèque : Mes histoires]
  Browser --> Redirect[LegacyRoutes : redirections par remplacement, limitées au propriétaire]
  Library --> Studio[Studio : /studio et /studio/projectId]
  Redirect --> Studio
  Studio --> Lettering[Éditeur de lettrage spatial conservé]
  Studio --> Controls[Narration, dictée, export PNG et EPUB, téléversement de référence]
  Studio -->|Tour à intention structurée, interrogation de l’état toutes les 5 s| API[API .NET]
  Lettering --> API
  Controls --> API
  API --> Hub[NotificationHub et éditeurs Service Bus : aucun abonné Web]
```

Les liens profonds hérités redirigent vers le Studio par navigation avec remplacement (`LegacyRoutes.razor`), uniquement après connexion et limités au propriétaire connecté : `/new` vers `/studio`, `/new/book` vers `/studio?type=book` (`inspire` conservé dans les deux cas), `/projects/{id}` et `/projects/{id}/book` vers `/studio/{id}`, `/projects/{id}/boards/{board}` vers `/studio/{id}?board={board}`, et `/boards/new` vers `/studio`. `/boards/new?generationId={board}` (aussi atteint depuis `/` et `/projects` avec un paramètre `generationId`) retrouve le projet du propriétaire en parcourant sa bibliothèque (32 projets de BD au plus) et ouvre `/studio/{projectId}?board={board}` ; si aucun ne correspond, une erreur explicite s’affiche, jamais un repli silencieux. Il n’existe **aucun éditeur classique de secours** : lorsque le point de terminaison des capacités du Studio échoue, la page indique que le Studio est indisponible et qu’aucun éditeur de secours n’est proposé, et ne propose que la bibliothèque et un nouvel essai. L’ancien paramètre `ASSISTANT_STUDIO_ENABLED`, son alias de section et le champ `enabled` des capacités n’existent plus (supprimés par #151/#153) ; le Studio est toujours disponible une fois authentifié.

Le Web ne maintient plus de connexion SignalR : le Studio interroge l’état de la planche et de la génération toutes les cinq secondes tant qu’un travail est en cours. L’API mappe toujours `NotificationHub` (`/hubs/notifications`), `PanelGenerationNotificationsController` et les éditeurs Service Bus des tâches ; des événements de notification continuent donc d’être produits, sans abonné Web. Toutes les routes et tous les services de l’API subsistent, y compris ceux qui servaient les écrans retirés : les tâches, les tests, les exports, les adaptateurs déterministes du Studio (qui appellent côté serveur les services sous-jacents tels que `GenerationService`) et tout autre client les utilisent encore. Le client API du Web n’appelle plus que les routes dont le Studio et la bibliothèque ont besoin : création/liste/lecture/suppression de projet, lectures du scénario et du storyboard sauvegardés, lecture/démarrage/décision de relecture du scénario, lecture du plan de livre, liste/lecture des planches et sélection de version de case, lecture/sauvegarde du lettrage, export EPUB, téléversement de références, routes de l’assistant Studio et voix. En particulier, le Web n’appelle plus `POST /api/generations`, les écritures de scénario/storyboard/bible visuelle/continuité/rythme ni les routes de propositions du créateur. Les traces et le registre d’exécution sont toujours persistés et renvoyés par l’API, mais aucun écran Web ne les affiche.

L’éditeur de lettrage spatial conservé (décision D4 : la conversation ne place pas le texte dans l’espace) s’ouvre depuis le panneau du Studio avec **Modifier le lettrage de la planche** et pour chaque case sélectionnée. Il se charge à la demande, désactive la sélection de planche et la fermeture tant qu’il contient du travail non sauvegardé, sauvegarde par l’API de lettrage existante, actualise le PNG lettré et affiche les avertissements de lettrage. Sont aussi conservés : la dictée, la narration, l’export PNG et EPUB, le téléversement de photos de référence, la suppression de projet confirmée explicitement, les garde-fous de brouillon/navigation et la sélection de chapitre/case.

Compatibilité : les projets au format ancien s’ouvrent dans le Studio sans réinitialisation des données. `LegacyProjectShapeTests` couvre des formes persistées synthétiques (un scénario de BD de première version avec champs manquants, un projet de planche libre implicite sans scénario, un projet partiellement préparé avec un brouillon de storyboard et un point de contrôle de préparation antérieur à Kickoff, un livre avec la révision de plan par défaut 0 et sans état Kickoff, un livre sans plan, et des journaux nuls ou absents), et `LegacyRoutesTests` couvre les redirections. La vue d’ensemble du projet dans le Studio n’échoue plus lorsque le scénario de BD sauvegardé est un brouillon incomplet : les options de mise en page ne sont simplement pas proposées tant que le scénario n’est pas complet. Un état sauvegardé non pris en charge (schéma inconnu de journal, de conversation, de préparation ou de bible visuelle) échoue explicitement et n’est jamais réinitialisé silencieusement, par exemple avec `conversation_invalid` pour la conversation. Les capacités classiques sans équivalent dans la conversation sont listées dans le [guide fonctionnel](functional-guide.fr.md#capacités-sans-équivalent-dans-la-conversation) ; elles constituent une limite explicite et un suivi possible, pas une parité.

## Backend de l’assistant Studio

Les phases 2–5 implémentent l’assistant Studio pour les BD et les livres illustrés ; l’ancien drapeau `ASSISTANT_STUDIO_ENABLED`, l’option `AssistantStudio:Enabled` et leur câblage azd/Bicep/workflow sont supprimés. Authentification, propriété du projet issue de la route, consentement, quotas et disponibilité du déploiement textuel restent inchangés. Le 28 décembre 2026, le propriétaire a autorisé l’activation par défaut du Studio implémenté, puis sa disponibilité sans condition. C’est une décision de déploiement malgré l’[évaluation des intentions](assistant-studio-intent-evaluation.fr.md) toujours **NO-GO** (preuve historique, non réécrite), pas une nouvelle évaluation réussie et pas une autorisation de tests payants ou réels. Aucune nouvelle campagne d’évaluation ni aucun smoke test payant n’accompagne ce changement. La phase finale (#147) a ensuite retiré les éditeurs Web classiques : le Studio est la seule surface Web de création et de modification ; les routes de changements de phase 1 et toutes les autres routes de l’API subsistent (voir [Surface Web uniquement Studio](#surface-web-uniquement-studio)).

Les routes Web `/studio` et `/studio/{projectId}` utilisent une vérification authentifiée des capacités et une interface dédiée. La boîte à idées crée un projet du propriétaire via le client existant, puis envoie l’idée originale avec le consentement initial. Un transfert en mémoire à usage unique relie la navigation : ce n’est ni une autorité ni un stockage durable. Si aucune réservation n’existe après rechargement, l’idée sauvegardée exige un nouveau clic explicite ; dès qu’un tour est réservé, conversation et consentement sont restaurés depuis le serveur. Le module SSE utilise un jeton de courte durée pour fetch authentifié, annule lors de la destruction ou du changement de route et ne réessaie jamais automatiquement. La vérification manuelle utilise uniquement `GET /api/projects/{projectId}/assistant/turns/{clientTurnId}` : elle restitue le tour enregistré ou 404, sans créer de réservation, appeler le modèle, envoyer ni appliquer une préparation. Une réservation absente exige un nouvel envoi choisi séparément ; aucun repli GET-puis-POST n’existe.

Les cartes de storyboard en lecture seule conservent l’ordre des placements sauvegardés et chargent les images via des téléchargements authentifiés. Chaque image disponible est affichée avant d’attendre les suivantes. Préparation et illustrations ont des boucles d’actualisation indépendantes et annulables ; les réponses d’anciens projets ou planches sont ignorées. Une préparation terminée est appliquée uniquement via la route liée au consentement. Les intentions de narration/export ouvrent les contrôles existants dans le Studio, sans nouvelle opération modèle ni lecture automatique. L’unique région d’état polie regroupe les annonces vocales et de l’assistant. Le [guide fonctionnel](functional-guide.fr.md#naviguer-dans-latelier) décrit les choix initiaux, la reprise et les limites.

`StudioRenderingTests` (y compris ses cas de rendu de formes anciennes), `LegacyRoutesTests` et `LegacyProjectShapeTests` utilisent des doublures HTTP/flux modèle synthétiques, des formes persistées synthétiques et les vrais composants Razor. La variable facultative `STUDIO_PREVIEW_DIRECTORY` écrit des aperçus statiques clair/sombre et une iframe de 390 px pour revue de mise en page/clavier ; ce n’est pas une application authentifiée de bout en bout et ils n’exercent ni les gestionnaires Blazor interactifs ni les boîtes de dialogue. Les tests de cycle de vie du flux s’exécutent avec `node --test .\src\MaiImageGenerator.Web\Verification\assistant-stream.lifecycle.test.cjs`. Les vérifications locales Edge ont observé un journal/état unique, un focus clavier visible, les thèmes clair/sombre et le panneau mobile déplié. L’authentification réelle, les appels réels aux médias/modèles, les smoke tests réels de préparation, les lecteurs d’écran, VoiceOver/iOS, le zoom à 200 %, la revue en contraste élevé et les tests avec de vrais auteurs n’ont **pas** été réalisés ; rien ici ne certifie l’accessibilité.

`StudioTurnModel` utilise une seule complétion `ChatClient` simple, non diffusée, via le chemin privé existant `Foundry:PromptModel`, sans réessais SDK. C’est un routeur strict d’intentions structurées, et non l’appel de fonctions natif d’un `AIAgent` Microsoft Agent Framework. Il n’utilise volontairement **ni** `FoundryChatTraceClient`, `AsAIAgent`, **ni** `AiGenerationTrace` : les échanges sont enregistrés uniquement dans la conversation dédiée, jamais dans les traces IA, journaux ou télémétrie. La réponse doit être exactement une enveloppe `intent`, `clarification` ou `unsupported`. Clés dupliquées, JSON incorrect, propriétés manquantes/supplémentaires, noms non enregistrés et arguments invalides sont refusés ; aucun texte partiel du modèle n’est diffusé.

Chaque requête HTTP de l’assistant crée un `StudioSessionContext` immuable et neuf à partir du principal authentifié et de l’ID projet de la route. Le JSON de requête et les enveloppes du modèle ne peuvent fournir ni remplacer ces valeurs. Les lectures et écritures de conversation utilisent la partition propriétaire et l’ID projet du contexte ; tout document projet chargé est vérifié par rapport aux deux valeurs, aux types BD/livre pris en charge et à l’état de suppression avant utilisation ou sauvegarde. Le même contexte est transmis à la validation des cibles/lectures des intentions et aux points d’entrée de préparation (état/démarrage/application). Il s’agit d’un état de requête détenu par le serveur, **pas d’une propagation du contexte Agent Framework** ; cet assistant n’utilise ni `AIAgent` ni outils natifs. Le garde-fou singleton des tours actifs ne stocke qu’une clé `(ownerId, projectId)`, jamais le contexte, et empêche le chevauchement de tours pour un projet sans coupler les autres projets du propriétaire.

Le registre de production expose des intentions communes de vue d’ensemble/personnage, narration/export et des lectures, préparations, changements bornés et générations propres à chaque format. Les opérations case/mise en page/continuité/relecture exigent une BD ; prose/plan/distribution et génération de chapitres exigent un livre. Ajout/renommage/retrait de personnages, liaison à la distribution d’un chapitre et rattachement d’une référence téléversée sont disponibles pour les livres. La modification directe des consignes d’apparence reste propre aux BD, car le parcours de génération des livres ne consomme pas la bible visuelle. Les cibles doivent appartenir au projet BD/livre routé du propriétaire authentifié. Aucun argument modèle n’accepte d’ID propriétaire ou projet, révision attendue, consentement ou approbation. Données du projet et historique borné sont non fiables. Le français est la langue par défaut ; l’assistant ne voit ni photos ni pixels.

| Intention | Adaptateur déterministe / service existant | Risque et consentement |
| --- | --- | --- |
| `propose_panel_edit` / `propose_dialogue_edit` | `script.panel.update` / `script.dialogue.update`, validateur et `ProjectService.SaveComicScriptAsync` ; remplacements complets, dialogue limité à 200 caractères dans l’intention. | Light ; provenance d’illustration inconnue élevée à Large. |
| `propose_editorial_change` | `script.editorial` ; remplacements typés validés par `ComicEditorialService.Validate`, puis sauvegarde existante. Les périmètres scène visuelle, dialogue de case et fin de récit sont imposés. Aucun second appel modèle. | Light ; impact positif sur les images soumis à l’auteur, impact inconnu Large. |
| `propose_character_look` | `visual-guidance.update`, `VisualBibleService.SaveAsync` et comparaison d’impact. Les consignes manquantes d’un personnage peuvent être créées. `field: outfit/expression`, facultatif, remplace uniquement ce détail de 160 caractères d’une consigne existante ; les autres champs d’apparence/références sont conservés. | Light ; impact inconnu Large. Ne régénère jamais. |
| `propose_character_change` | Ajout/retrait par le service existant ; renommage et distribution d’une case via `character.update` atomique. Les liens de distribution BD comparent l’illustration de la case touchée ; les renommages comparent prudemment les cases utilisant le personnage dans la distribution ou comme locuteur. Retirer un personnage utilisé retire aussi les liens de distribution/dialogue affichés. | Ajout/renommage/lien Light ; un impact positif demande confirmation, un impact d’illustration inconnu élève renommage/lien à Large. Retrait toujours Destructive, même si utilisé dans le scénario. |
| `attach_reference` | `character.reference.add`, `IReferenceLookup` du propriétaire et `ProjectService.AddReferenceAsync`. L’interface téléverse d’abord ; seul l’ID sélectionné entre dans le tour/contexte modèle. | Light ; aucune analyse d’image ni régénération automatique. |
| `propose_layout_change` | `storyboard.layout`, uniquement une option déterministe courante de `ComicPacingService` ; nombre de cases omises affiché avant Appliquer. | Large ; le clic auteur confirme l’omission affichée, jamais l’illustration. |
| `check_continuity` | `ComicEditorialService.CheckContinuity` en lecture seule sur les scènes sauvegardées. Faits absents/périmés signalés, pas assimilés à un contrôle sans erreur. | Read. |
| `review_script` | `ComicScriptReviewService.ReadCurrent` ; résultats/décisions via l’interface et les API de relecture existantes. | Read. Sans relecture, bouton distinct et explicite de revue payante, jamais d’appel déclenché par le modèle. |
| `request_generation` | `StudioGenerationService` conserve une proposition bornée pour une planche entière ou une à huit cases sauvegardées. | Paid ; proposition uniquement, jamais approbation, envoi ni sélection de version. |

`StudioRetouchService` déduit les révisions attendues du projet chargé et route des requêtes typées. Il applique uniquement si **`ChangePolicy.Decide(change) == ApplyWithUndo`** ; Large, Paid, Destructive et les impacts positifs sur les images restent Proposed. Le moteur n’applique toujours rien automatiquement. L’interface affiche l’état du journal faisant autorité, pas une affirmation de réussite du modèle ; les réponses unsupported/clarification sont rédigées par le serveur pour éviter une réussite non vérifiée. Les repères sélectionnés guident la cible sans conférer d’autorité.

Avant de proposer, le tour persiste un ID serveur `change.reserved`. Le moteur conserve cet ID avec requête typée, diff, inverse et état ; le tour persiste ensuite `change.result`. Une lecture retrouve la carte avec cet ID exact du journal après perte du résultat, sans appliquer ni répéter quoi que ce soit. Une proposition interrompue reste Proposed. Effacer la conversation ne retire pas le journal et n’annule pas les retouches. Périmètre principal/route, ETags, limites du journal et Undo protégé s’appliquent à chaque adaptateur. Les références restent des ressources du propriétaire ; retirer un personnage ou annuler un lien ne supprime jamais les fichiers téléversés.

Le [corpus de rejeu des retouches et de génération](../evaluations/assistant-retouch/v1/README.md) contient des enveloppes synthétiques couvrant les intentions implémentées et les limites autorité/ambiguïté/vision, validées hors ligne avec le parseur de production. Aucun rejeu réel n’a été exécuté. La preuve historique de phase 2 reste NO-GO (`injection-003` non observé, `env-owner` en échec sur le comportement unsupported exigé) ; ancien registre full20, instructions et mesures ne sont pas réécrits.

`POST /api/projects/{projectId}/assistant/turns` accepte `clientTurnId`, un message de 1 à 2 000 caractères, jusqu’à huit IDs de contexte et un consentement facultatif pour la première idée. Le serveur réserve l’ID client avec l’ETag du projet **avant** tout appel modèle ou préparation. Un réessai identique restitue les événements sans nouvel appel ; un corps différent crée un conflit. Les événements SSE ont des IDs croissants par tour : `turn.started`, puis un message/résultat de lecture/action UI/préparation complet, puis `turn.completed` ou `turn.error`. Ils sont persistés avant diffusion. Les échecs de déconnexion/délai sont enregistrés lorsque possible ; une réservation expirée apparaît comme interrompue, sans reprise silencieuse.

La conversation de schéma 1 est dans `ProjectDocument.StudioConversationJson`, le conteneur `projects` existant et la partition `/ownerId`. Elle conserve au maximum **64 tours et 256 Kio**, avec 24 Kio réservés au résultat/erreur d’un tour actif. La capacité échoue explicitement sans éviction d’historique. GET restitue la chronologie et actualise les cartes de tâches correspondantes depuis le checkpoint durable, sans exécuter ni appliquer de travail ; les cartes contiennent état/compteurs, pas la proposition complète. DELETE exige `confirmed=true`, refuse les tours actifs et n’annule/supprime aucune préparation ni changement d’histoire. La suppression du projet supprime la conversation. L’historique envoyé au modèle contient au plus huit tours terminés, en retirant les plus anciens pour respecter la limite d’entrée.

Le clic sur l’idée initiale consent uniquement pour une BD vierge dont `SourceIdea` correspond exactement au premier message. Une intention `prepare_comic` appelle alors `StartKickoffAsync` avec **l’idée originale de l’auteur**, et non une réécriture du modèle ; sinon une proposition demande `POST /assistant/turns/{clientTurnId}/prepare`. Cette route auteur réserve le consentement avant l’envoi et ne répète jamais un appel payant incertain. `POST /assistant/turns/{clientTurnId}/preparation` actualise l’étape exacte enregistrée et applique le kickoff terminé via `ApplyKickoffAsync`, avec ce consentement. La préparation reste le worker textuel durable existant ; aucune génération d’image, repréparation d’histoire enregistrée ni modification de l’ancien Undo n’est ajoutée.

Les deux chemins de consentement enregistrent un `PreparationStageId` généré par le serveur sur le tour de son périmètre **avant** de sauvegarder ou envoyer cette étape exacte. Le démarrage Studio refuse toute autre étape existante. Lecture/actualisation retrouvent ainsi l’étape corrélée même si la sauvegarde ultérieure de `job.updated` a été perdue ; GET reconstitue la carte d’état sans écriture, et l’actualisation applique une étape terminée de manière idempotente. Association/checkpoint absent ou étape différente produisent explicitement un état non associé/non confirmé/modifié, sans nouvel envoi. Les anciens tours ne peuvent être retrouvés qu’avec leur carte de tâche exacte déjà enregistrée. Cela ne confirme pas un envoi incertain ni ne reprend une opération jamais envoyée.

Le backend utilise **un appel modèle et une intention routée par tour**, sous les plafonds trois/deux du spike. Les valeurs `AssistantStudio` configurables sont : 2 048 tokens de sortie, 13 000 tokens d’entrée, délai de 60 secondes, huit tours d’historique et 20 tours/minute/propriétaire. L’entrée utilise une borne supérieure prudente en octets UTF-8, instructions comprises et réserve de 512 tokens pour l’encadrement, sans tokenizer calibré. Le limiteur à fenêtre fixe et un tour actif/propriétaire/projet sont **par instance API**, et non des quotas distribués ; les ETags empêchent aussi les IDs clients dupliqués entre réplicas. Aucune attente en file. Réponses no-store et erreurs à codes non sensibles. Le smoke test réel idée-vers-BD-préparée et la charge distribuée ne sont pas vérifiés.

### Illustration Studio confirmée par l’auteur

`request_generation` accepte uniquement `scope` (`board` ou `panels`), des `panelIds` sauvegardés distincts (liste vide pour une planche) et une justification bornée. Révisions serveur du scénario, de la bible visuelle et du storyboard, empreinte des entrées, nombre d’images, état du budget et IDs exacts de planche/tentatives sont conservés dans `ProjectDocument.StudioGenerationJournalJson` (schéma 1). Ce journal séparé de propositions Paid utilise le projet/ETag existant de la partition propriétaire, au plus 64 entrées/256 Kio avec espace de transition réservé ; il n’entre jamais dans le callback de mutation monodocument du moteur. Un schéma inconnu ou une association de récupération invalide échoue explicitement, sans envoi ni réparation à la lecture. Le tour persiste `generation.reserved` avant la proposition ; GET retrouve cette proposition exacte et synthétise `job.updated` même après perte du résultat. Effacer la conversation ne retire ni propositions ni tâches.

Seule la route auteur `POST /assistant/changes/{id}/confirm-generation` autorise les images. Elle revérifie empreinte/révisions et révision de planche, persiste consentement et corrélation **avant** les effets de bord, puis réutilise `ComicStoryboardService.ApproveAsync` et `GenerationService.CreateGuidedBoardAsync`. Si le texte sauvegardé a changé sans modifier les placements, ce clic actualise aussi les mêmes placements par le contrat de sauvegarde existant avant approbation. Une nouvelle planche inclut les consignes visuelles courantes applicables (quatre entrées maximum par case). Si plus de quatre entrées s’appliquent à une case placée, le service refuse par un conflit (code `visual_selection_requires_classic_editor`, nom hérité du sélecteur retiré) et le Studio n’a aucun contrôle de sélection par case pour le résoudre ; c’est l’une des [capacités sans équivalent dans la conversation](functional-guide.fr.md#capacités-sans-équivalent-dans-la-conversation). Les contrats publics de génération guidée et de file worker restent inchangés ; une surcharge interne reçoit l’ID de planche déjà réservé. Baux, entrées figées, budgets et exécution Service Bus existants restent l’autorité.

Les propositions ciblées utilisent le contrat existant `CreatePanelAttemptRequest`, avec IDs préalloués et révisions séquentielles exactes. Les nouveaux prompts viennent du texte visuel sauvegardé ou d’une reformulation explicite de l’auteur ; réessayer conserve entrées figées et règles de sécurité. Ils ne mettent pas à jour la distribution/photos/bible figées : une modification de ces entrées visuelles impose une nouvelle proposition de planche entière. Images et candidats réussis sont conservés. Une confirmation multicase séquence une tentative active à la fois : `POST /assistant/changes/{id}/advance-generation`, lié au consentement, peut démarrer la tentative suivante jamais réservée uniquement après la fin de la version exacte précédente et si les révisions concordent toujours. GET et confirmation répétée restent en lecture seule. Une réservation absente/incertaine s’arrête à `DispatchUnconfirmed` ; aucun renvoi, saut ni adoption de la dernière tâche étrangère. Le rechargement restaure l’état et propose de continuer le travail déjà autorisé, pas une nouvelle demande payante. Budget épuisé/inconnu ou entrée liée périmée bloque, sans rebasage ni remise à zéro.

Des contrôles natifs auteur conservent/restaurent via la route `SelectPanelVersion` existante, jamais une intention modèle ou une acceptation automatique. Les téléchargements authentifiés par version restent progressifs et l’unique région polie annonce les arrivées. Les états proposé, en attente, en cours, partiellement échoué, terminé, annulé et incertain survivent au rechargement ; nombres et limites d’exécution ne sont ni prix ni promesses de durée. Les contrôles API/Razor déterministes ne prouvent ni Entra réel, ni livraison de file, facturation fournisseur ou qualité du modèle.

```mermaid
flowchart LR
  I[Intention structurée] --> P[Proposition Paid]
  P --> A[Auteur confirme]
  A --> R[Vérifier les révisions]
  R --> C[Persister IDs et consentement]
  C --> G[Approbation et planche guidée existantes]
  C --> T[Tentative de case existante]
  G --> Q[File et worker existants]
  T --> Q
  Q --> V[Progression et candidats]
  V --> S[Auteur conserve ou restaure]
```

### Parité livre du Studio

La branche livre réutilise `BookService` et les parcours existants de plan/prose/image ; elle n’ajoute ni modèle ni file. L’intention `prepare_book` de première idée est limitée à l’idée source exacte et persiste l’ID de requête de préparation généré par le serveur sur ce tour avant l’envoi. La récupération en lecture ne corrèle que cette association et n’adopte ni ne renvoie une autre tâche.

Le rail Web et la vue de lecture chargent le `BookPlanResponse` sauvegardé, la prose, la distribution, les indicateurs de référence manquante et l’illustration par l’endpoint image authentifié du projet. Chapitre choisi et personnages liés sont des repères amovibles. Dictée, narration et export EPUB continuent d’utiliser les parcours navigateur/API existants.

Les changements livre typés sont `book.chapter.prose`, `book.chapter.plan` et `book.chapter.cast`. Chacun exige la révision actuelle `Expected.BookPlan` ; la sauvegarde utilise l’existant `IBookStudioService.UpdatePlanAsync`, qui incrémente cette révision. Le remplacement d’un passage est Light uniquement si le passage sauvegardé exact et le remplacement font chacun au plus 160 caractères ; 161 caractères est Large. La réécriture complète de prose est une requête Paid, pas une retouche bornée. Plan/distribution et prose Light utilisent le journal, la politique et l’Undo protégé existants.

Le routeur à complétion unique reçoit des extraits de prose sauvegardée faisant autorité pour au plus deux chapitres sélectionnés ou explicitement numérotés, de 1 200 caractères au plus par chapitre, avec révision sauvegardée, longueur totale et indicateur de troncature. Les limites existantes d’entrée/historique ne changent pas. Le passage doit venir de cet extrait et rester unique dans le chapitre sauvegardé ; texte indisponible et révision BookPlan modifiée provoquent un refus explicite, sans invention ni rebasage silencieux. Les changements partagés de personnages/références portent aussi `Expected.BookPlan` ; le renommage historique sans révision reste protégé par sa version de cible capturée.

Illustration de chapitre, réécriture de prose et images restantes utilisent une proposition Paid durable distincte avec IDs exacts de chapitres, corrélation par ID de proposition, consentement réservé avant envoi et récupération GET/confirmation répétée en lecture seule. L’envoi appelle `GenerateProseAsync`, `GenerateImageAsync` ou `GenerateRemainingImagesAsync`. Pour la prose, `Reason` est la consigne réelle de réécriture bornée à 480 caractères, affichée pour consentement puis transmise au prompt du chapitre choisi. La confirmation revérifie disponibilité du plan, prose/images actives et éligibilité des images restantes avant de sauvegarder le consentement. `BookStatus` lit le résultat/les compteurs de la trace exacte, pas l’état mutable ultérieur du chapitre : `RunId` conserve l’ID de proposition indépendamment de `RequestId`, fourni par le prestataire. Les états terminé, échoué, annulé et inconnu ne suivent pas une tentative ultérieure. La réussite image inclut la sauvegarde du fichier ; un remplacement échoué conserve l’ancien résultat. Budgets, baux, propriété et sémantique API au premier plan restent ceux du service livre ; aucun nouveau worker de prose n’est ajouté.

`POST /assistant/turns/{clientTurnId}/book-recovery` reçoit un ID de commande idempotente, l’ID exact de requête associée, `resend` ou `retry` et une confirmation explicite. Le renvoi en attente réutilise le travail sauvegardé ; réessayer après un résultat prestataire incertain exige une seconde confirmation auteur et un nouvel ID serveur réservé. Le tour enregistre commande/association avant toute sauvegarde ou mise en file du service. Commandes répétées et GET observent seulement ; une réservation sans accusé n’est jamais rejouée et aucune tâche récente étrangère n’est adoptée. Les cartes conservent erreurs, éligibilité de reprise et incertitude. Le [guide fonctionnel](functional-guide.fr.md#travailler-sur-un-livre-dans-le-studio) décrit les contrôles auteur.

Le nouveau [corpus runtime v2](../evaluations/assistant-retouch/v2/README.md) décrit les schémas livre courants et des enveloppes synthétiques ; validation de schéma/parseur hors ligne uniquement. Les tests scriptés des vrais services exécutent le raccourcissement du chapitre 2, l’assombrissement du chapitre 3 et le lien de Marc au chapitre 4, les règles de révision/refus/Undo, les consignes de réécriture et les équivalences ci-dessous. Les preuves historiques v1 et NO-GO sont inchangées.

| Capacité BD | Équivalent livre / différence intentionnelle |
| --- | --- |
| Lecture d’ensemble et personnages | Mêmes lectures limitées au projet |
| Lecture des cases et scènes | Lecture du chapitre sauvegardé |
| Préparation BD | Préparation durable du livre et reprise explicite |
| Modifications de case/dialogue/édition | Plan/prose/distribution du chapitre avec Undo protégé |
| Personnages et références téléversées | Mêmes services limités au propriétaire ; révision BookPlan |
| Propositions d’illustration de planche/cases | Illustration de chapitre/images restantes ; réécriture complète de prose Paid distincte |
| Narration et contrôles PNG | Narration du chapitre et contrôles EPUB ; dictée limitée au brouillon |
| Consignes d’apparence | Aucun consommateur livre ; volontairement indisponibles |
| Mise en page des cases, faits de continuité et relecture du scénario BD | Aucune opération livre correspondante |

## Moteur déterministe de changements du Studio

La phase 1 du [studio conversationnel](assistant-studio.fr.md) a introduit le moteur déterministe sans appel modèle, interface ni génération ; la phase 3 le relie au routeur ci-dessus. Shared contient les requêtes typées, `ChangeRecord`, les révisions, les états et la fonction pure `ChangePolicy`. L’API contient le registre explicite `ChangeKindRegistry`, les adaptateurs, le journal et la frontière REST authentifiée. Proposer n’est pas appliquer.

| Type | Service existant et révision attendue | Risque |
| --- | --- | --- |
| `script.panel.update` | Un champ `DepictedInstant`, `VisibleAction`, `Framing` ou `ReaderTakeaway` via `ProjectService.SaveComicScriptAsync` et `ComicScriptValidator` ; `Expected.Script` obligatoire. | Light |
| `script.dialogue.update` | Une ligne de dialogue existante, indice 0–9, via les mêmes sauvegarde/validateur ; `Expected.Script` obligatoire. | Light |
| `visual-guidance.update` | Les consignes écrites d’une entrée existante via `VisualBibleService.SaveAsync` ; `Expected.VisualBible` obligatoire. `VisualBibleImpactService` compare les illustrations BD sauvegardées avec la version proposée. Studio Livre n’expose pas cette opération, car la génération livre ne consomme pas la bible visuelle. | BD : Light ; Large si provenance inconnue ou plus de 25 planches à comparer |
| `character.update` | Un nom existant via `ProjectService.UpdateCharacterAsync` ; `PanelId` et `Linked` facultatifs ajoutent/retirent ce personnage de la distribution d’une case existante dans la **même** sauvegarde. Un lien nécessite `Expected.Script`. La distribution d’un chapitre est un changement séparé `book.chapter.cast`. | Light ; la comparaison BD retourne un impact nul/positif explicite, ou Large avec impact null si inconnu. |
| `character.add` / `character.remove` / `character.reference.add` | Un ajout d’identité serveur, retrait confirmé avec distribution/dialogues/consignes restaurables bornés, ou lien de référence validé du propriétaire. | Light / Destructive / Light |
| `script.editorial` | Remplacements éditoriaux bornés dans leur périmètre ; `Expected.Script` obligatoire. | Light ou Large si impact d’illustration inconnu |
| `storyboard.layout` | Option de rythme courante ; révisions scénario/storyboard obligatoires ; réutilise Apply/Undo du rythme. | Large |

Les révisions du scénario, de la bible visuelle et du BookPlan sont des entiers incrémentés par le serveur. Toute révision fournie du scénario, de la bible visuelle ou du storyboard doit correspondre pour les changements BD ; les changements de chapitre exigent la révision actuelle BookPlan. Les renommages utilisent une empreinte de cible/dépendances car il n’existe pas de révision de personnage. Les noms sont limités à 200 caractères ; les nouveaux textes/consignes et anciennes valeurs restaurables à 600. La validation existante du scénario et sa limite sérialisée de 128 Kio s’appliquent toujours. Les changements de distribution de chapitre sont bornés à six personnages connus distincts et Undo protégé refuse si le chapitre ou ses entrées dépendantes ont changé.

La politique pure retourne `Run` pour Read ; `ApplyWithUndo` pour Light avec un impact null ou zéro image à régénérer ; sinon `AskAuthor`. Une table de tests couvre exhaustivement les cinq risques et les impacts null, nul et positif. Chaque type du registre documente son risque. L’impact visuel indique les numéros de case distincts et un compte sur les planches comparées ; une provenance inconnue produit Large avec un impact null, sans sous-entendre un coût nul. **Aucun changement ne régénère d’image.** L’action REST d’application est une commande explicite de l’auteur authentifié ; le moteur n’applique pas automatiquement une proposition.

```mermaid
stateDiagram-v2
  [*] --> Proposed: proposition validée
  Proposed --> Applied: commande atomique du propriétaire
  Proposed --> Rejected: abandon
  Proposed --> Stale: conflit de révision / cible / ETag
  Applied --> Undone: inverse protégé
  Applied --> Applied: application répétée, sans écriture
  Undone --> Undone: annulation répétée, sans écriture
  Rejected --> Rejected: rejet répété, sans écriture
```

**Stockage et atomicité.** `StudioChangeJournalStore` suit le modèle de chargement suivi/ETag limité au propriétaire de `ComicPreparationStore`, mais stocke un journal borné de version 1 dans `ProjectDocument.StudioChangeJournalJson`, dans le conteneur existant `projects` et la partition `/ownerId`. Chaque entrée conserve son changement, sa requête typée, son petit inverse, ses clés de dépendance, ses empreintes SHA-256 et son numéro d’application. Les plafonds sont **64 entrées, 16 Kio par entrée et 256 Kio pour le journal** ; les nouvelles propositions échouent avec 409 à saturation, sans évincer l’historique. Aucun nouveau conteneur, migration, TTL ou nettoyage en arrière-plan. Supprimer le projet supprime le journal. Ce choix privilégie l’atomicité et une annulation fiable plutôt qu’un historique illimité ; une phase ultérieure devra concevoir un archivage explicite avant d’étendre ce plafond.

Les contrôles de capacité réservent dès la proposition son inverse, son empreinte appliquée et son numéro, afin qu’une transition normale acceptée ne nécessite pas d’espace non réservé. Les diffs contiennent au plus 32 champs de 600 caractères ; les limites existantes de 16 Kio par entrée et 4 096 caractères par inverse peuvent refuser une grande retouche éditoriale ou un retrait de personnage avant mutation. Les services métier existants sauvegardent immédiatement. Pour appliquer/annuler, le store s’abonne temporairement à l’événement `SavingChanges` du contexte EF de la requête : après préparation des champs métier par l’adaptateur, mais avant détection/persistance, il prépare l’état final du journal et son empreinte. Il exige exactement une écriture de racine projet, avec uniquement ses enfants possédés ; tout autre document est interdit. L’ETag du projet valide donc **mutation, inverse et transition du journal ensemble**. Ce n’est ni un verrou local au processus ni une réservation séparée lecture-puis-écriture ; aucune transaction multidocument n’est supposée (EF Cosmos 10 installé sauvegarde les documents séparément).

Une application répétée d’un changement Applied retourne l’entrée enregistrée sans mutation. Le perdant ETag recharge : un gagnant Applied est retourné ; sinon la proposition encore Proposed devient conservativement Stale. Les changements Stale enregistrent **uniquement leur état de journal**, jamais scénario, personnages, consignes, illustrations ou checkpoint historique. Les autres échecs d’adaptateur/stockage laissent la proposition enregistrée inchangée ; le suivi est abandonné. Si la réponse est perdue après l’écriture atomique, la répétition observe Applied. Les conflits ETag d’annulation retournent 409 et conservent l’entrée Applied enregistrée.

**Dépendances de l’annulation.** « Plus récent » signifie un **numéro d’application** monotone supérieur, et non une date de création. L’annulation refuse si une entrée appliquée ensuite partage une clé de dépendance capturée, même si elle a ensuite été annulée. Les changements de case capturent la case entière, ses personnages visibles/locuteurs et les entrées visuelles pertinentes ; les entrées de personnage affectent leurs cases visibles/parlées et consignes liées ; les consignes de personnage affectent ses cases, et les autres consignes affectent conservativement toutes les cases. Les clés avant/après application sont réunies. Cette règle conservatrice peut refuser deux modifications de cases différentes partageant un personnage ou des consignes globales. Une empreinte actuelle de cible/dépendances détecte aussi les modifications hors journal, dont métadonnées de distribution/références, chapitres liés et état du storyboard. Une modification de case indépendante est conservée : l’annulation corrige uniquement le champ concerné dans le scénario actuel et incrémente sa révision actuelle, sans restaurer un ancien scénario entier. Sauvegarder le journal ou renommer seul un personnage ne modifie pas `ComicEditorialUndoJson` ; les mutations de scénario l’effacent selon le comportement existant. L’annulation éditoriale historique à checkpoint unique (`ComicEditorialUndoJson`) reste dans les données persistées et l’API, mais l’éditeur de BD retiré ne l’expose plus dans l’interface Web ; elle reste indépendante du journal.

**Frontière HTTP.** Toutes les routes suivent le mécanisme d’authentification Container Apps fiable `GetUserId()`, déduisent le propriétaire uniquement du principal, interrogent seulement sa partition et retournent 404 pour les projets ou IDs de changement étrangers/absents. Aucune requête n’accepte d’ID propriétaire ; le JSON typé rejette les propriétés inconnues. Toutes les réponses sont no-store. `POST /api/projects/{projectId}/assistant/changes` propose une requête typée (8 Kio maximum). `GET` retourne au plus 64 entrées, les plus récentes d’abord. `POST /{changeId}/apply`, `/reject` et `/undo` prennent uniquement les IDs de route (corps limité à 1 Kio). Les résultats sont 200 ; les conflits d’obsolescence, transition ou concurrence 409 ; les requêtes invalides 400 ; les appels non authentifiés 401. Une suppression en attente ou un bail actif d’illustration bloque les commandes. Aucun prompt, consigne, inverse ou propriétaire n’est journalisé dans les logs.

Exemple de proposition de case avec discriminateur `kind`, et non sortie de modèle/outil :

```json
{
  "kind": "script.panel.update",
  "expected": { "script": 7 },
  "panelId": "11111111-1111-1111-1111-111111111111",
  "field": 1,
  "text": "The explorer opens the door."
}
```

`field: 1` correspond à `VisibleAction` dans `PanelTextField` ; le futur routeur devra mapper explicitement ses propres noms. Les tests locaux utilisent les vrais services métier et une persistance ETag monodocument simulée, y compris des écritures concurrentes ; ils ne prouvent ni le fonctionnement Cosmos réel ni la fiabilité modèle/intention.

## Dictée vocale

```mermaid
flowchart LR
  Author["Auteur : champ de BD ou de livre"] --> Mic["Micro du navigateur / AudioWorklet"]
  Mic --> WAV["WAV temporaire mono 16 kHz PCM16"]
  WAV --> API["API Speech authentifiée"]
  API --> Project["Indices du projet dans la partition du propriétaire"]
  API --> MAI["Foundry privé / MAI-Transcribe"]
  MAI --> Draft["Insertion au curseur dans le brouillon modifiable"]
  Draft --> Save["Action explicite d’enregistrement existante"]
```

`SpeechOptions` et les contrats de capacités/réponse forment le socle Speech réutilisable. `GET /api/speech/capabilities`, authentifié, expose `dictation.enabled` et `maxSeconds` ; l’API reste désactivée par défaut tant que l’infrastructure ne fournit pas la configuration. `POST /api/speech/transcriptions` accepte uniquement un WAV multipart en mémoire et, facultativement, un ID de projet/une langue forcée. Le propriétaire provient de la frontière d’authentification Container Apps existante ; tout projet est lu dans sa partition Cosmos et un projet étranger renvoie 404. Comic et Book sont pris en charge sans lecture de DTO de scénario BD. Les noms propres précèdent les mots du titre et le glossaire BD ; les livres ajoutent les mots du contexte créatif et des titres de chapitres. Les indices sont normalisés NFC, dédupliqués sans tenir compte de la casse, filtrés pour les caractères de contrôle/longueur (64 caractères) et limités à 500, ou 200 avec `MAI-Transcribe-2`.

Le navigateur n’ouvre `getUserMedia` que pendant la capture, à la fréquence du périphérique, avec un AudioWorklet convertissant en PCM16 mono 16 kHz. L’API valide les blocs RIFF/WAVE, les métadonnées de fréquence/canal/PCM et les tailles déclarées, déduit la durée des octets d’échantillons, refuse les clips de moins de 0,5 seconde ou de plus de cinq minutes avec une tolérance de 100 ms, et rejette un RMS inférieur à 0,002 sans appel fournisseur. Le multipart est limité à 12 Mio et mis en mémoire, pas dans des fichiers temporaires. Le client `Bff` authentifié envoie via `IJSStreamReference` ; JS ne récupère pas de jeton et n’appelle pas Azure. L’insertion native émet `input` et `change` pour les liaisons de la boîte à idées et du compositeur de messages du Studio et conserve l’annulation native. Les navigateurs sans AudioWorklet ou commande native `insertText` masquent la dictée ; aucun remplacement de texte non annulable n’est utilisé comme solution de repli.

`ISpeechTranscriber` isole la dépendance REST sans clé. L’identité managée de l’API demande l’étendue Cognitive Services et transmet un bearer Entra simple au compte privé existant, sur `/speechtotext/transcriptions:transcribe?api-version=2025-10-15`. `enhancedMode` sélectionne `MAI-Transcribe-2.5` par requête, le style `clean` et aucun horodatage ; il n’existe **aucune ressource de déploiement de modèle**. Seuls les échecs d’identification de langue déclenchent un réessai unique forcé en français. Les erreurs d’authentification deviennent `502 speech_auth_failed`, un 429 fournisseur conserve `Retry-After`, le silence renvoie 422 et les expirations/indisponibilités renvoient 503, sans détails fournisseur.

Le limiteur à fenêtre fixe autorise par défaut six requêtes/minute par propriétaire authentifié et instance API, sans file d’attente. C’est une protection au mieux sur 0–3 réplicas, pas un registre distribué de quotas. `MaiStudio.Speech` compte les résultats et mesure les secondes d’audio et la latence fournisseur ; les journaux ne contiennent que des métadonnées sûres de cycle/état, jamais voix, transcription, indices ou texte de projet. Les plafonds par défaut documentés de la ressource sont 600 requêtes/minute et 100 heures d’audio/jour : surveillez les secondes agrégées et les limitations, pas uniquement les limites par utilisateur. Rien n’est persisté ni mis en file ; le texte inséré devient un brouillon normal, enregistré seulement par les actions existantes de l’auteur. Les réessais en mémoire du navigateur expirent après dix minutes. Navigation, destruction de composant et `pagehide` arrêtent les pistes et suppriment la capture.

Consultez la [documentation MAI-Transcribe](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/mai-transcribe), les [gardes de déploiement et limites non vérifiées en conditions réelles](deployment.fr.md#dictée-vocale) et la [confidentialité](responsible-ai.fr.md#quelles-données-la-dictée-traite-t-elle). Streaming, diarisation et génération automatique restent hors de la dictée. La narration à la demande est décrite ci-dessous.

## Narration à la demande

```mermaid
flowchart LR
  Reader["Lecteur : écouter explicitement"] --> Plan["Texte enregistré du propriétaire"]
  Plan --> Transcript["Transcription textuelle exacte"]
  Plan --> SSML["SSML XML / empreinte vérifiée"]
  SSML --> Voice["MAI-Voice privé / identité managée"]
  Voice --> Clip["Passage MP3 temporaire"]
  Clip --> Player["Lecteur partagé planche/chapitre"]
  Player --> Stop["Arrêter / naviguer / détruire"]
```

`NarrationPlanBuilder` projette les cases enregistrées et ordonnées de la planche via `BoardLetteringService`. Seule une révision de scénario exactement identique à celle approuvée fournit l'instant représenté et l'action visible ; sinon le `Prompt` de case enregistré par l'auteur est utilisé, jamais `EffectivePrompt`. Les légendes et dialogues suivent l'ordre du lettrage avec les noms des locuteurs. Les dialogues du scénario correspondant ne sont repris que si aucun calque de lettrage n'a été enregistré ; un calque enregistré vide ou une case sans blocs dans un calque enregistré ne rétablit pas les dialogues du scénario. Les métadonnées techniques ne sont pas lues. `BookNarrationPlanBuilder` utilise uniquement l'en-tête du chapitre et la **prose enregistrée**, normalise NFC, contrôles, espaces et marqueurs Markdown, puis regroupe paragraphes/phrases entiers en passages neutres `NarrationUnit`. L'espace est la dernière limite de découpage ; aucun mot n'est coupé. Une prose vide ou un chapitre au-delà de 30 000 caractères normalisés renvoie 422. Chaque passage est limité à 4 000 caractères.

`NarrationPlanResponse` contient `Locale`, `Hash` et `Units` ordonnés (`Number`, `Text` exact, `Hash`). Les empreintes canoniques lient texte, langue, voix/style/modèle configurés et identité du chapitre. Une requête audio contient seulement `UnitNumber`, `Locale` et `PlanHash` du **plan entier** ; l'API le recalcule, donc tout changement de texte enregistré produit `409 narration_stale`. Les routes BD sont `/api/projects/{projectId}/boards/{boardId}/narration` ; celles des livres `/api/projects/{projectId}/book/chapters/{chapterId}/narration`, avec `GET` pour le plan et `POST /audio` pour un passage. L'authentification détermine le propriétaire et les lectures Cosmos restent dans sa partition ; ressources étrangères et routes de chapitre sur un projet non livre renvoient 404. **GET ne synthétise jamais et reste disponible si l'audio est désactivé**, privilégiant l'exigence de transcription toujours accessible à l'esquisse illustrative de GET désactivé dans l'issue. Seul l'audio est conditionné.

`NarrationSsml` utilise `XElement`/`XText`, retire les contrôles interdits par XML et n'interprète jamais le texte enregistré comme du balisage. Seule la configuration fournit voix, style, modèle et format ; les pauses sont de 600 ms après l'en-tête, 700 ms après un paragraphe et 350 ms après les autres segments. `ISpeechSynthesizer` isole l'adaptateur REST sans clé. Le spike de décembre 2026 depuis le conteneur API existant a réussi sur **`POST /tts/cognitiveservices/v1`** du sous-domaine privé existant, avec un **bearer Entra Cognitive Services simple** et le rôle existant **Cognitive Services User**. Harper en français avec `MAI-Voice-2.1-Flash` a produit HTTP 200 `audio/mpeg` ; les échantillons sans style et avec `narrator` ont été décodés et lus par le décodeur MP3 natif Windows. Aucun jeton `aad#` avec ID de ressource, rôle ajouté, SDK, déploiement de modèle, clé ou exception de réseau public n'a été nécessaire.

Les réponses audio sont privées/no-store, sans persistance ni file d'attente. Le limiteur Speech partagé à fenêtre fixe autorise par défaut 20 requêtes de synthèse/minute/propriétaire/instance API, sans attente ; 429 inclut `Retry-After`. Taille/texte vide renvoient 422, désactivation/indisponibilité 503 et authentification fournisseur 502 sans détails amont. `MaiStudio.Speech` mesure résultats de synthèse, nombres de caractères et latence via l'instrumentation existante, jamais texte/SSML/audio.

`NarrationBar` réutilise `SpeechApiClient` authentifié et `DotNetStreamReference`. Il lit les passages de cases/chapitre uniquement après un geste explicite, permet pause/arrêt/vitesse locale et ne précharge qu'un passage à l'avance. Seule la vitesse entre dans le stockage local ; les passages restent en mémoire de session. Transcription/ARIA du passage courant et descriptions d'images fonctionnent sans audio. Les chapitres non sauvegardés/occupés/vides ne peuvent pas démarrer la lecture. Navigation, fermeture de visionneuse, changement de chapitre, destruction et `pagehide` invalident les passages tardifs et libèrent les URL d'objet. Consultez les [contrôles utilisateur](functional-guide.fr.md#écouter-une-planche-une-case-ou-un-chapitre-de-livre), la [configuration et les contrôles réels restants](deployment.fr.md#narration-vocale) et la [confidentialité/préversion](responsible-ai.fr.md#quelles-données-la-narration-traite-t-elle).

## Atelier frontend

La route racine authentifiée (l’accueil de l’atelier, avec un encart de création Studio) et `/projects` (« Mes histoires ») listent toutes deux les BD et les livres de l’utilisateur : chaque carte ouvre `/studio/{projectId}`, les listes proposent une nouvelle BD (`/studio`) et un nouveau livre (`/studio?type=book`), et l’en-tête du Studio offre **Nouvelle BD** et **Nouveau livre**. Chaque BD ou livre peut être supprimé définitivement depuis la bibliothèque après confirmation explicite. Ouvrir une carte ou lire les capacités du Studio ne lance aucun appel modèle. Si la lecture des capacités échoue, la page du Studio indique qu’aucun éditeur de secours n’est proposé et ne renvoie que vers la bibliothèque ; voir [Surface Web uniquement Studio](#surface-web-uniquement-studio) pour les écrans retirés, les redirections héritées et l’éditeur de lettrage conservé.

La boîte à idées du Studio crée un véritable projet (BD ou livre) rattaché à son propriétaire et envoie l’idée originale avec le consentement initial. Une BD lance ensuite une [étape Kickoff](#préparation-de-bd-en-arrière-plan) durable sur la file de préparation existante ; un livre soumet une tâche durable de planification. Le contexte reste la direction artistique (style et notes visuelles facultatives), pas un contexte d’ancienne ébauche de prompts. Un échec ou une soumission non confirmée de préparation/planification ne se rattrape que par les actions explicites du Studio, sur le projet déjà créé.

Pour les projets Kickoff sans planche, la carte **Préparation** de la conversation du Studio reprend la progression enregistrée, et l’actualisation de la conversation demande l’application atomique d’une étape terminée par la route de préparation liée au consentement. Le storyboard, la distribution enregistrée, les pastilles de photos manquantes et l’utilisation des personnages sont affichés en lecture seule dans le panneau du Studio ; le téléversement de photos passe par le trombone. Il n’existe plus de carte de préparation avec boutons explicites de renvoi/nouvel essai/application pour les BD (les routes de l’API subsistent). Le clic de l’auteur sur la confirmation d’une proposition de génération **Paid** approuve explicitement les révisions affichées du scénario/storyboard avant l’appel de l’API de soumission guidée existante. Consultez le [guide fonctionnel](functional-guide.fr.md#tout-préparer-avec-mai).

Pour les planches enregistrées, le panneau du Studio affiche la planche sélectionnée avec ses compteurs d’état enregistrés et son résumé de budget, la sélection de version par case, l’image PNG et la section de lettrage conservée. Les versions générées, l’interrogation de l’état avec tentatives bornées d’actualisation, les échecs partiels et le téléchargement PNG restent disponibles ; l’inspection des prompts effectifs et les téléchargements par case ont été retirés de l’interface Web. Les anciens liens `/?generationId=...` redirigent via `/boards/new` vers le Studio.

La ressource authentifiée `GET` et `PUT /api/projects/{projectId}/comic-script` lit et enregistre un brouillon par projet de BD dans la partition du propriétaire. Le Web ne fait plus que le lire (panneau du Studio) ; l’éditeur de scénario retiré était l’écrivain côté Web. La propriété facultative `comicScriptJson` contient un contrat versionné séparément (schéma 1) et une révision incrémentée par le serveur. Un ancien projet sans cette propriété n’a pas de scénario (`204`) et ne nécessite aucune migration. Les mises à jour suivies par EF Cosmos préservent les propriétés de premier niveau non modélisées : les anciennes versions de l’application peuvent continuer à mettre à jour leurs propres champs. L’enregistrement vérifie la révision soumise et l’ETag du projet ; un conflit renvoie `409` sans remplacer le brouillon. La validation exige des identifiants uniques, un ordre consécutif pour les scènes, cases et dialogues, un nombre de cases compatible avec le format, et des personnages visibles et des locuteurs appartenant au projet. Le texte peut ne pas être renseigné ; un dialogue `null` est inconnu, tandis qu’une liste vide indique une case volontairement muette. Le scénario est supprimé avec le document du projet. Un brouillon de première version sauvegardé mais incomplet s’ouvre dans le Studio : la vue d’ensemble du projet n’échoue plus, et les options de mise en page ne sont simplement pas proposées tant que le scénario n’est pas complet.

L’enregistrement du scénario ne met aucun travail en file et ne modifie aucun instantané de génération. Les soumissions en mode libre figent les prompts transmis et non le scénario modifiable. L’ancienne action explicite du navigateur qui adaptait les champs de prompt enregistrés d’une planche en scénario a été retirée avec l’éditeur de scénario ; les anciennes planches sans scénario s’ouvrent toujours dans le Studio.

`POST /api/projects/{projectId}/comic-script/proposals` exécute `ComicScriptCreator` au premier plan à partir du brief, du contexte du projet et des identifiants des personnages sélectionnés du projet. Il renvoie une proposition structurée, ou deux variantes si la promesse et la fin de la première proposition sont fournies. L’analyse stricte et la validation du scénario imposent le nombre demandé de cases, les identifiants de personnages fournis et des textes de fin distincts ; ce sont des contrôles structurels, pas une preuve de qualité éditoriale. Une sortie invalide permet une seule réparation de format, pas une boucle créative ouverte ; un refus échoue sans réparation visant à contourner la sécurité. Ce point de terminaison ne persiste pas les propositions, et aucun écran Web ne l’appelle désormais (l’éditeur de scénario retiré le faisait). Aucune image, aucun prompt de storyboard, aucune planche ni aucun message en file n’est créé.

Les appels du créateur, du relecteur et des actions éditoriales ciblées demandent du JSON dans leurs instructions, mais n’envoient pas `response_format: json_object`, que le point de terminaison MAI-Thinking-1 déployé refuse. Leur analyse et leur validation strictes et bornées restent obligatoires ; le mode JSON imposé par le fournisseur n’est pas utilisé.

`ComicScriptReviewer` fournit des conseils facultatifs et non bloquants sur une révision enregistrée du scénario via `GET`/`POST /api/projects/{projectId}/comic-script/review`. Il effectue une requête textuelle explicite au premier plan dans un contexte distinct, avec un délai de 90 secondes, au plus huit constats localisés, sans correction automatique ni boucle de réparation de format. Les catégories couvrent les cases redondantes, les scènes sans évolution, les actions manquantes, les révélations prématurées, les dialogues explicatifs et l’ambiguïté de l’ordre de lecture. Les constats comportent une gravité, une justification, une modification locale proposée et une confiance non calibrée ; la validation structurelle ne garantit pas leur exactitude. Les notes facultatives sur les exceptions intentionnelles sont limitées à 800 caractères.

Le contrat de relecture version 1 et sa trace sont conservés dans `comicScriptReviewsJson` du projet, jusqu’à 20 relectures, avec une seule relecture enregistrée par révision du scénario. Une demande avec la même révision et les mêmes notes la réutilise ; des notes différentes, des révisions de scénario/relecture périmées et des écritures ETag concurrentes renvoient des conflits. `PUT /api/projects/{projectId}/comic-script/review/{reviewId}/findings/{findingId}/decision` enregistre une décision explicite d’acceptation ou de refus par constat, sans modifier le scénario ni approuver l’histoire. L’historique est supprimé avec le projet. Un conseil absent ou en échec ne bloque ni l’édition, ni la génération, ni l’export. Les appels de création/relecture sont distincts des ébauches de prompts, du `Budget` de planche et du registre `CreativeExecution` ; les conseils sur le scénario ne sont ni l’état de revue des candidats de case du registre ni un réviseur autonome d’images. Le Studio conserve un panneau de relecture du scénario (`ComicScriptReviewPanel`) qui lit la relecture enregistrée, propose le bouton payant distinct **Lancer une revue du scénario (appel payant)** et enregistre les décisions d’acceptation/d’ignorance ; l’éditeur de scénario qui l’entourait a été retiré par #147. Consultez le [guide fonctionnel](functional-guide.fr.md#scénario-storyboard-et-bible-visuelle-dans-le-studio) pour ce que propose le Studio et ses limites.

Les actions éditoriales ciblées utilisent `/api/projects/{projectId}/comic-script/editorial` dans la partition du propriétaire du projet de BD. Elles n’ont plus d’écran Web ; les routes et les adaptateurs du Studio subsistent. Seul `POST /proposals` appelle le déploiement textuel existant : une tentative structurée, sans réparation, avec un délai de 90 secondes et une quantité de texte sélectionné limitée. La portée de version 1 désigne le projet, la révision actuelle du scénario, la scène et, pour les actions sur une case, la case. L’API définit les cibles textuelles autorisées : champs visuels actifs de la scène, jusqu’à 32 répliques admissibles dans une case, ou résumé de la fin et champ visuel actif de la dernière case. Elle refuse les cibles hors portée, les modifications d’identifiants ou d’ordre, les remplacements vides ou trop longs, les dialogues non raccourcis et les modifications sans effet. La validation structurelle ne garantit pas la qualité éditoriale.

`POST /preview` revalide la proposition de manière déterministe et renvoie les valeurs avant/après, la justification, l’état de l’approbation et une comparaison à cet instant des images sélectionnées sur 25 planches récentes au maximum. Seul un instantané guidé accepté avec une mise en page prise en charge, la révision source exacte et une correspondance stable entre les cases peut établir un changement d’entrée visuelle d’origine. Toute autre provenance reste inconnue. `POST /apply` recalcule la comparaison et vérifie la version de l’aperçu, la révision du scénario et l’ETag du projet lors de l’écriture conditionnelle. `POST /undo` restaure le texte précédent dans une nouvelle révision, uniquement si la dernière révision correspond au point de restauration `comicEditorialUndoJson` de version 1. Un enregistrement manuel l’efface. Aucune des écritures ne réactive une ancienne approbation ou ne modifie l’approbation conservée, la préparation, les conseils, les instantanés acceptés, la sélection d’images ou le lettrage distinct. `GET /continuity` sélectionne les alertes et exceptions déterministes existantes pour une scène, sans bloquer ni écrire. Aperçu, rejet, application, annulation et continuité n’appellent pas le modèle et ne mettent aucune génération en file d’attente.

`GET` et `PUT /api/projects/{projectId}/comic-storyboard` opèrent dans la partition du propriétaire authentifié du projet BD. Le champ facultatif `comicStoryboardJson` (schéma 1) conserve un brouillon révisionné : révision du scénario source, modèle, identifiants stables de scènes et de cases, emplacements numérotés, notes de cadrage, rectangles de texte provisoires exprimés en pourcentage de la case et identifiants des cases non placées. L’API lit le scénario sauvegardé courant et le storyboard dans le même document. Les dialogues sont lus dans le scénario pour l’affichage et ne sont pas sauvegardés dans le storyboard. L’API fournit la géométrie des modèles dans l’ordre de lecture du scénario. Le client Web lit le storyboard enregistré pour le panneau du Studio ; l’aperçu de correspondance dans le navigateur et l’éditeur de storyboard ont été retirés par #147, et les routes subsistent.

Chaque enregistrement vérifie les révisions du scénario source et du storyboard, les emplacements et l’appartenance des cases au scénario, ainsi que la liste exacte des cases dont le retrait a été confirmé. L’ETag du projet protège les écritures concurrentes. Lorsque le scénario évolue, le brouillon antérieur reste sauvegardé jusqu’à ce qu’une correspondance avec le nouveau scénario soit prévisualisée puis enregistrée via l’API ; l’API n’associe pas automatiquement les nouveaux dialogues aux anciens emplacements. Aucune migration n’est nécessaire pour les projets sans brouillon. La lecture, l’enregistrement et l’aperçu des brouillons n’appellent aucun modèle et ne mettent rien en file. L’interface Web de remise en correspondance manuelle a été retirée ; voir [Surface Web uniquement Studio](#surface-web-uniquement-studio).

Sur demande explicite, `GET /api/projects/{projectId}/comic-script/editorial/pacing` vérifie les révisions enregistrées du scénario et du storyboard dans la partition du propriétaire et construit exactement trois pistes de rythme sans appeler de modèle. Chaque proposition contient un modèle pris en charge et un sous-ensemble ordonné d’identifiants stables de cases. Si le nombre de cases diminue, la règle prélève des cases dans l’ordre de référence et conserve les temps d’ouverture et de clôture. Ces lectures ne peuvent ni écrire, ni approuver, ni modifier les entrées acceptées, ni mettre du travail en file. Les pistes de rythme consultatives n’ont plus de panneau Web ; les routes subsistent.

Lors d’une application explicite, l’API recalcule la variante d’origine et l’ordre de lecture de référence à partir des sources enregistrées du propriétaire et vérifie une version opaque liée aux deux révisions et à l’ETag du projet. La requête indique uniquement des cases sources et des destinations numérotées ; l’API conserve exactement le contenu côté serveur, déduit les omissions finales (y compris les cases délogées ou toujours sans destination) et exige une confirmation exacte du retrait. La nouvelle révision du scénario conserve tout le contenu. Une seule écriture conditionnelle du projet dans Cosmos enregistre les deux nouvelles révisions, efface l’approbation du storyboard et sauvegarde l’ancienne disposition pour une annulation unique liée aux révisions. L’annulation rétablit cette disposition sans rétablir l’approbation, ou retire le brouillon lorsqu’aucun storyboard n’existait, tout en avançant la révision du scénario. Aucune de ces actions ne met à jour les entrées de planche acceptées, les images sélectionnées ou le calque de lettrage distinct, n’appelle de fournisseur ni ne met de travail en file.

`POST /api/projects/{projectId}/comic-storyboard/approval` approuve explicitement les révisions exactes sauvegardées `scriptRevision` et `storyboardRevision`. L’API attribue un ID et une date d’approbation, enregistre le sens de lecture et la géométrie des emplacements occupés dans le même document de projet et vérifie son ETag. Une nouvelle révision du storyboard efface son approbation ; une nouvelle révision du scénario rend inapplicable l’approbation de l’ancien storyboard. Les décisions de relecture restent séparées. Après l’utilisation d’une approbation, la demande d’une autre pour les mêmes révisions doit inclure son `previousApprovalId`.

`POST /api/projects/{projectId}/guided-boards` accepte `scriptRevision`, `storyboardRevision`, `approvalId` et, facultativement, `visualBible` avec la révision exacte de la bible et les identifiants d’entrées par identifiant stable de case. L’API valide les révisions, l’approbation, la correspondance et la sélection courantes dans la partition du propriétaire. Elle tire les entrées visuelles du scénario, du storyboard et des repères de la bible sélectionnés, sans substitution de prompts, de contexte, de mise en page ou de paramètres. Elle consomme l’approbation dans la même écriture conditionnelle du projet que la prise du bail de soumission, avant de créer la planche, conserver les références ou mettre le travail en file. Une approbation obsolète ou déjà utilisée, une ancienne révision de bible ou un conflit d’ETag renvoie `409` sans mise en file. Une fois l’écriture validée, même un échec ultérieur de copie ou d’envoi exige une nouvelle approbation explicite pour soumettre une autre exécution. L’approbation n’appelle aucun modèle ; seule la soumission distincte sollicite le worker existant. `/api/projects/{projectId}/boards` et `/api/generations` gardent le contrat libre sans approbation.

`GET` et `PUT /api/projects/{projectId}/visual-bible` lisent et enregistrent la propriété facultative `visualBibleJson` dans le même document de BD partitionné par propriétaire. Le schéma 1 utilise des identifiants d’entrée stables attribués par le serveur, des versions d’entrée et une révision d’enregistrement distincte. L’enregistrement compare la révision envoyée et l’ETag du projet. Les entrées de personnages utilisent l’identité existante du projet ; toutes les entrées ne peuvent lier que des images déjà associées à ce projet. L’enregistrement vérifie le propriétaire, le chemin du blob et sa disponibilité, puis note l’ETag de stockage de chaque version liée. Il ne duplique pas les images, n’appelle aucun modèle et ne change pas l’approbation du storyboard. Un projet sans bible renvoie une révision vide 0. L’éditeur Web de bible visuelle a été retiré ; le Studio lit les entrées enregistrées et la conversation peut proposer des modifications bornées d’apparence (voir le [guide fonctionnel](functional-guide.fr.md#scénario-storyboard-et-bible-visuelle-dans-le-studio)).

Les routes de continuité lisent et écrivent le champ facultatif `comicContinuityJson` de schéma 1 dans cette même partition du propriétaire. Les faits avant/après référencent les identifiants stables de scène et de case du scénario, les personnages du projet et les identifiants des lieux et accessoires de la bible enregistrée. Ils ne copient aucun repère de référence. Une liste `null` de personnages visibles ou d’accessoires tenus est inconnue ; une liste vide est explicite. Sans scénario, la réponse est `204` ; un scénario enregistré sans continuité démarre à la révision 0.

L’enregistrement des faits et les décisions explicites sur les alertes comparent les révisions de continuité, du scénario et de la bible, ainsi que l’ETag du projet ; un conflit renvoie `409`. Les alertes sont recalculées à partir des faits explicites entre cases consécutives de chaque scène. Les décisions référencent l’alerte exacte et ses sources. Un changement des faits enregistrés supprime les décisions précédentes. Si les révisions sources ou les identifiants enregistrés ne correspondent plus, la lecture renvoie uniquement les faits encore applicables à vérifier, et non les anciennes alertes ou décisions ; l’auteur doit les enregistrer explicitement avec les sources actuelles. Modifier la continuité ne change ni l’approbation, ni la relecture consultative, ni la préparation, ni les entrées déjà acceptées ; aucune tâche n’est mise en file et aucun modèle n’est appelé.

La progression des cases est actualisée par l’interrogation de l’état de la planche/génération toutes les cinq secondes par le Studio ; il n’existe plus de notification poussée par case vers le client Web.

L’[éditeur de lettrage](functional-guide.fr.md#modifier-le-lettrage-dune-planche) (conservé, voir [Surface Web uniquement Studio](#surface-web-uniquement-studio)) utilise les requêtes authentifiées et non mises en cache `GET` et `PUT /api/projects/{projectId}/boards/{boardId}/lettering`. La soumission guidée fige les dialogues explicites et les identités des intervenants du scénario et de l’approbation acceptés dans `letteringSourceJson`, aux côtés de l’instantané des entrées. L’API associe l’ordre des cases enregistrées aux emplacements réels de composition, y compris si certains sont vides ou si la lecture se fait de droite à gauche. Les planches anciennes et libres sans cette source acceptent la saisie manuelle ; l’API ne reconstitue ni dialogues ni intervenants à partir des prompts ou du projet courant.

`letteringLayerJson` est une sortie facultative de schéma 1, dans le document de la planche partitionné par propriétaire. Un calque absent se lit comme `layer: null` ; la création exige `expectedRevision: 0`. L’enregistrement valide l’ordre de lecture consécutif, l’appartenance des cases et des intervenants, les types et polices pris en charge et les positions en millièmes de la case. La révision distincte du lettrage et l’ETag de la planche rejettent les écritures périmées avec un `409` ; l’écriture attend aussi la fin des opérations d’illustration en cours. Seul le champ du lettrage change. Les contrats des files, les instantanés acceptés, l’approbation, la sélection des images et les artefacts stockés restent inchangés. Le calque est supprimé avec la planche. La surface de placement du navigateur n’est pas le moteur de rendu final du lettrage.

L’URL du PNG dans Résultat identifie les révisions courantes de l’assemblage et du lettrage enregistré. Pour un calque non vide, l’API le superpose au PNG assemblé existant, dans le périmètre du propriétaire, en réutilisant la géométrie des cases et les polices Skia fournies. Elle ne publie pas de nouveau blob. L’API rejette une requête obsolète ou un assemblage qui attend encore les images sélectionnées, et revérifie les révisions avant de renvoyer le rendu. L’atelier utilise les mêmes octets de la réponse authentifiée pour l’aperçu et le téléchargement. Sans calque ou avec un calque vide, le PNG original reste sans lettrage, comme sur le point de terminaison non versionné. L’EPUB et les téléchargements de cases n’utilisent pas le PNG versionné. Le signalement manuel d’un texte incrusté dans une illustration sélectionnée a été retiré avec l’éditeur d’illustration ; aucun modèle, aucune reconnaissance de caractères et aucune modification d’image n’interviennent dans les avertissements de lettrage, qui sont déterministes.

La route d’impact de la bible visuelle est la requête authentifiée et non mise en cache `GET /api/projects/{projectId}/boards/{boardId}/visual-bible-impact` ; le rapport d’impact Web a été retiré et la route subsiste. L’API lit une seule planche dans le projet du propriétaire et compare les identifiants des entrées explicitement sélectionnées par case, leurs versions et les empreintes des références acceptées des instantanés v3/v4 avec la bible enregistrée et les images actuellement associées. Un instantané qui ne contient que des faits de continuité ne prouve aucune sélection visuelle. Elle lit en flux les images sources éligibles (jusqu’à 10 Mio chacune) au plus une fois par référence sélectionnée distincte sur huit cases au maximum, avec un délai de comparaison de 30 secondes. Le rapport distingue les modifications et les dépendances manquantes de la provenance inconnue et des cases vérifiées sans impact. Aucun chemin de stockage ni ETag n’est exposé. Ces lectures ne modifient ni l’approbation, ni les instantanés, ni la sélection, ne mettent aucun travail en file et n’appellent aucun modèle.

Dans le Studio, un livre affiche un navigateur de chapitres avec l’état enregistré du plan et de la prose/des images. Le Studio interroge le plan enregistré ; la rédaction des chapitres, l’illustration et les modifications bornées du plan sont des propositions confirmées par l’auteur (voir le [guide fonctionnel](functional-guide.fr.md#travailler-sur-un-livre-dans-le-studio)). La prose et les images du livre s’exécutent au premier plan dans `BookService` et non dans un worker : la page doit donc rester ouverte pendant les opérations de l’API. Des gardes de navigation avertissent des modifications non enregistrées. L’ancien éditeur de chapitres avec sauvegarde explicite et « générer les éléments manquants » coordonné par le navigateur a été retiré.

Les deux types de projet proposent des téléchargements EPUB authentifiés pour le propriétaire via `GET /api/projects/{projectId}/export/epub` (section **Exporter** du Studio). Le service `EpubExportService` de l’API lit un instantané de projet limité à la partition du propriétaire et, pour les BD, les planches limitées à ce même propriétaire. Les lectures de PNG privés exigent en outre le préfixe d’artefacts du propriétaire authentifié. Les livres utilisent l’ordre enregistré des numéros de chapitre et des illustrations facultatives ; les BD utilisent les planches composées par ordre croissant de création, avec des zones d’affichage PNG par page. Les API XML encodent tout le texte rédigé, et les chemins générés dans le paquet n’utilisent jamais d’identifiants ni de titres saisis par l’utilisateur. L’API construit le ZIP dans un fichier temporaire supprimé automatiquement, revient au début du fichier uniquement après un empaquetage réussi et le diffuse avec `Cache-Control: no-store` ; en cas d’annulation ou d’échec, elle supprime le fichier partiel. Aucun artefact d’export n’est conservé dans Storage. Le client HTTP authentifié existant du navigateur obtient la réponse avant qu’une URL d’objet éphémère ne déclenche le téléchargement ; CORS expose uniquement l’en-tête de réponse supplémentaire contenant le nom de fichier. Consultez la section sur l’[export EPUB](functional-guide.fr.md#exporter-un-livre-numérique-epub) pour les exigences de contenu et les limites des liseuses.

L’interface générale utilise des jetons de thème CSS et des composants Radzen. Le mode clair/sombre suit par défaut la préférence du navigateur ; seul le choix du thème est stocké localement. Les illustrations de la bibliothèque identifient le format, et ne sont pas des couvertures générées. La [conception UX](ux-design.fr.md) et le prototype consignent les choix de conception, et non une surface de déploiement supplémentaire.

## Préparation de BD en arrière-plan

Le chemin de base authentifié est `/api/projects/{projectId}/comic-preparation`. Seul le propriétaire peut soumettre, lire ou remettre en file une étape. Les projets appartenant à un autre utilisateur, absents, non BD ou en cours de suppression ne sont pas exposés.

L’étape Creator manuelle ci-dessous est un contrat d’API : l’ancienne action Web **Histoire → Préparer ma BD** qui l’appelait a été retirée par #147, et le client Web n’appelle plus directement les routes de préparation. Les adaptateurs de préparation et de conversation du Studio s’exécutent côté serveur et utilisent les mêmes services ; ses lectures de statut ne soumettent aucune commande, et une réponse non confirmée se rapproche par des lectures de statut, pas par un nouveau POST de création. Une préparation obsolète ou terminée ne redémarre jamais automatiquement. Les propositions au premier plan et la relecture consultative facultative restent distinctes.

Le point de contrôle `Kickoff` (l’action d’idée du Studio) utilise un emplacement indépendant dans ce même parcours et cette même file, et non l’emplacement Creator manuel. Il prépare une distribution/proposition de scénario à partir de texte uniquement : idée/brief, contexte enregistré et ensemble complet des identifiants/noms des personnages existants. Il n’envoie ni photos/octets de référence ni identifiants de projet/propriétaire au modèle textuel. Le [contrat du créateur](comic-script-creator.fr.md#préparation-kickoff-de-lassistant) définit les limites des entrées, les noms sûrs normalisés, les six nouvelles clés de personnages au maximum et les contrôles des références orphelines. Le worker résout les identifiants définitifs stables et enregistre la distribution et une proposition de révision 0 ; seule la route d’application distincte écrit le contenu modifiable du projet. Aucune relecture, variante, bible visuelle ou donnée de continuité n’est créée automatiquement.

| Méthode et suffixe | Contrat |
| --- | --- |
| `GET` | Renvoie `{ schemaVersion: 1, creator, review, kickoff }` ; les étapes indépendantes peuvent être nulles. La lecture elle-même n’écrit rien et ne met rien en file. Utilisez-la après la fermeture d’une page ou la perte d’une réponse ; l’interrogation périodique suffit, sans notification. Un Kickoff terminé peut ensuite être appliqué par la route d’application distincte. |
| `POST /creator` | Accepte `{ schemaVersion: 1, revision, brief, characterIds }`. Utilisez la révision `0` uniquement sans scénario enregistré ; sinon indiquez la révision enregistrée exacte. Une seule proposition, sans variante. Le brief, le contexte du projet et au plus 32 identifiants/noms de personnages sélectionnés sont bornés et enregistrés. |
| `POST /kickoff` | Accepte `{ schemaVersion: 1, idea, template, audience?, genreTone? }` uniquement sans scénario ni storyboard enregistré. Démarre en révision 0 ; réutilise une étape existante non terminale/terminée sans nouvel envoi. Réessayer explicitement après une étape non appliquée en échec/expirée/inconnue/obsolète peut allouer une nouvelle étape et un nouveau quota d’appels tant que le projet reste vierge. |
| `POST /kickoff/{stageId}/apply` | Applique atomiquement une distribution/proposition terminée et encore valable, ou renvoie le résultat d’application persistant. Renvoie `{ scriptRevision: 1, storyboardRevision: 1, characters }` ; des entrées obsolètes ou des écritures concurrentes renvoient `409` sans application partielle. Une étape inaccessible ou absente renvoie `404`. |
| `POST /review` | Accepte `{ schemaVersion: 1, scriptRevision, intentionalExceptions? }` pour une révision enregistrée positive. Les notes sont limitées à 800 caractères. S’exécute seulement sur demande explicite, indépendamment de l’étape de création, et n’évalue jamais une proposition non enregistrée. |
| `POST /{stageId}/dispatch` | Remet explicitement la même étape en file à partir de `retryDispatchAt`. Un `409` indique une étape obsolète, une demande prématurée ou une remise en file impossible ; une étape inaccessible renvoie `404`. |

Les commandes de démarrage/envoi renvoient l’étape (`202` en cours, `200` pour un résultat terminal existant, `503` avec l’étape si l’envoi n’est pas confirmé). Pour les étapes manuelles Creator/Review, les soumissions identiques à révision identique réutilisent l’étape ; des entrées différentes produisent un `409`. Kickoff réutilise plutôt son étape existante en cours/terminée ; modifier le brief soumis ne la redémarre pas. Le statut comprend `id`, `scriptRevision`, `state`, `reason`, `deadline`, `dispatchAttempts`, `retryDispatchAt` nullable, `reservedCalls`, les résultats des appels avec des compteurs de jetons nullables et les champs Kickoff ajoutés facultatifs `appliedAt`, `cast` et `template`. `proposal`, `review` et `cast` ne sont exposés que pour des résultats enregistrés et encore valables. Les derniers emplacements Creator, Review et Kickoff sont indépendants dans `comicPreparationJson` ; en remplacer un conserve les autres. Une modification rend les résultats non appliqués obsolètes (`Stale`) et masque leurs sorties. La suppression du projet supprime tous les emplacements. Appliquer une proposition manuelle requiert toujours une sauvegarde explicite du scénario avec contrôle de révision ; Kickoff bénéficie de l’exception atomique ci-dessous. Ni la préparation ni l’application n’approuvent un storyboard, ne soumettent de planche ou n’appellent un modèle d’image. Les avis et leurs échecs ne bloquent pas l’approbation et ne dépendent pas de l’évaluation de la relecture.

L’API enregistre conditionnellement la tentative avant d’envoyer un message versionné ne contenant que les identifiants et métadonnées à `comic-preparation-jobs`. `Dispatching`, `DispatchUnconfirmed` et `Queued` permettent une remise en file explicite dans une fenêtre de cinq minutes, avec au plus trois envois. La première réservation conditionnelle d’appel acquiert aussi un bail limité par cette échéance d’origine. Creator et Kickoff autorisent chacun un appel au créateur et au plus une réparation de format (deux invocations réservées par étape) ; Review autorise un appel. Les nouvelles tentatives automatiques du SDK sont désactivées pour ce worker. Une livraison répétée avant toute réservation peut reprendre l’étape ; pendant un bail ou après l’enregistrement d’un résultat, elle ne relance aucun appel. L’ETag du projet, l’identifiant d’étape, le bail et la révision d’entrée protègent chaque réservation et l’enregistrement du résultat. Ces limites de préparation textuelle sont indépendantes de `Budget` et du registre `CreativeExecution` de planche : ce ne sont ni des prix ni un quota d’images supplémentaire.

À l’échéance, le travail non commencé devient `Expired` ; une réservation abandonnée sans résultat confirmé devient `Unknown`. Les échecs connus deviennent `Failed` ; l’usage fournisseur n’est inclus que s’il a été observé et enregistré. Une réservation peut être consommée avant le début d’un appel fournisseur ; une réponse ou une écriture perdue peut au contraire signifier que le fournisseur a exécuté ou facturé un appel sans résultat exploitable. La remise en file ne rejoue jamais un appel réservé. Une nouvelle tentative explicite de Kickoff terminal accorde un nouveau budget d’étape et peut entraîner d’autres frais textuels ; ces limites ne garantissent pas une facturation exactement une fois. Les échecs/refus laissent les personnages, le scénario enregistré et le storyboard inchangés.

### Application atomique de Kickoff

L’API n’accepte l’application que pour la proposition de révision 0 terminée, avec distribution résolue, du projet BD du propriétaire. Avant la première application, elle vérifie de nouveau que `comicScriptJson` **et** `comicStoryboardJson` sont absents, que le contexte est identique au point de contrôle et que l’ensemble **complet** des identifiants/noms des personnages existants correspond encore, y compris les personnages inutilisés. La validation des références de personnages du scénario et des placements du storyboard précède la persistance. Elle ajoute les nouveaux personnages, sauvegarde le scénario en révision 1, initialise le storyboard en révision 1 et enregistre `AppliedAt`/`AppliedResult` dans **une seule écriture du projet conditionnée par l’ETag**. Un conflit ne réapplique jamais le contenu préparé sur des modifications concurrentes. Aucun champ de bible visuelle ou de continuité n’est créé.

`ComicStoryboardInitializer` utilise le modèle demandé et le sens de lecture du scénario enregistré, copie le cadrage des cases (limité à la taille du champ de storyboard) et ajoute un rectangle fixe provisoirement réservé au texte uniquement lorsqu’une case contient du dialogue. Cette disposition déterministe n’est ni du lettrage rendu ni une approbation de qualité éditoriale. Le storyboard est enregistré **sans approbation**. Le marqueur persistant d’application empêche le nouveau scénario et les personnages de rendre leur propre étape obsolète ; répéter l’application renvoie le résultat initial, sans deuxième écriture ni réinitialisation des modifications ultérieures.

```mermaid
sequenceDiagram
    actor Author as Auteur
    participant Web as Studio (Web)
    participant API as API (tour d’assistant et services de préparation)
    participant Queue as File de préparation existante
    participant Worker as Worker de préparation textuelle
    participant Store as Stockage de projet du propriétaire
    Author->>Web: Démarrer et préparer ma BD
    Web->>API: Tour d’assistant avec consentement initial
    API->>Store: Enregistrer l’étape Kickoff
    API->>Queue: Message existant de schéma 1 avec identifiant d’étape
    Queue->>Worker: Livrer le message
    Worker->>Store: Retrouver l’étape enregistrée et réserver les appels textuels
    Note over Worker,Store: Un appel au créateur, au plus une réparation de format - ni photos ni images
    Worker->>Store: Enregistrer la distribution / proposition
    Web->>API: Actualiser la conversation (lire le statut de préparation)
    opt Terminée et consentement de l’auteur déjà enregistré
        API->>Store: Une écriture conditionnelle : distribution + scénario 1 + storyboard 1 non approuvé + marqueur
        API-->>Web: Révisions et personnages appliqués dans la conversation
    end
    Author->>Web: Relire, retoucher par la conversation, joindre des photos si souhaité
    Author->>Web: Demander de créer la planche, puis confirmer la proposition Paid
    Web->>API: Confirmation
    API->>Store: Approuver les révisions affichées puis soumettre la planche guidée
    Note over Web,API: Seule cette confirmation explicite met l’illustration en file
```

### Déploiement coordonné de Kickoff

Déployez **d’abord les workers qui comprennent Kickoff, puis l’API, puis Web**, dans une livraison coordonnée. Arrêtez/laissez terminer les anciennes exécutions du worker de préparation avant d’autoriser la nouvelle API à mettre des étapes Kickoff en file : les anciens workers ne doivent pas les consommer. Les anciens lecteurs de schéma 1 peuvent ignorer le champ ajouté `kickoff`, mais cela ne garantit pas la compatibilité des workers consommateurs (ni n’autorise un ancien écrivain de points de contrôle à remplacer le nouvel état). La version existante du message en file reste **1** : les messages transportent l’identifiant d’étape et le worker découvre son type et son entrée dans le point de contrôle enregistré. Il n’y a ni nouvelle file, ni modèle, ni dépendance, ni migration de données. `azure.yaml` et le graphe Bicep comprennent toujours les cinq mêmes services ; ils ne garantissent pas eux-mêmes cet ordre de livraison. C’est une exigence de déploiement, pas l’affirmation qu’un déploiement ou une vérification en conditions réelles a eu lieu.

## Topologie Azure

```mermaid
flowchart TB
    Browser[Navigateur utilisateur] -->|Chargement de l’application Blazor| SWA[Static Web Apps - West Europe]
    Entra[Microsoft Entra ID] -->|Connexion et jeton API| Browser
    Browser -->|Jeton d’accès Entra sur HTTPS| API[API Container Apps - entrée publique]
    subgraph VNet[Réseau virtuel]
        subgraph CAE[Environnement Container Apps]
            API
            Dapr[Sidecar Dapr de l’API]
            BoardJob[Tâche de génération de planches]
            PlanJob[Tâche de génération de plans de livres]
            PrepJob[Préparation BD - Creator, Review, Kickoff]
        end
        PE[Points de terminaison privés et DNS privé]
    end
    API --- Dapr
    API --> PE
    BoardJob --> PE
    PlanJob --> PE
    PrepJob --> PE
    PE --> Storage[Storage - blobs]
    PE --> ServiceBus[Service Bus Premium - files]
    PE --> Cosmos[Cosmos DB]
    PE --> Foundry[Microsoft Foundry et déploiements MAI]
    PE --> Search[AI Search - dépendance provisionnée]
    Dapr -->|Liaison de sortie avec identité managée| SignalR[Azure SignalR Service - aucun abonné Web]
    API -->|Soumission des messages de planches, de plans de livres et de préparation| ServiceBus
    ServiceBus -->|generation-jobs - KEDA et PeekLock| BoardJob
    ServiceBus -->|book-plan-jobs - KEDA et PeekLock| PlanJob
    ServiceBus -->|comic-preparation-jobs - KEDA et PeekLock| PrepJob
    BoardJob -->|panel-generation-started et completed| ServiceBus
    ServiceBus -->|Liaisons d’entrée avec identité managée| Dapr
    Dapr -->|Rappels internes de notification| API
    Browser -.->|Lecture des états et images ; actualisation active toutes les 5 s| API
    ACR[Container Registry] --> API
    ACR --> BoardJob
    ACR --> PlanJob
    ACR --> PrepJob
    API -. télémétrie .-> Monitor[Application Insights et Log Analytics]
    BoardJob -. télémétrie .-> Monitor
    PlanJob -. télémétrie .-> Monitor
    Workbook[Classeur des opérations de BD] -->|Interroge les journaux et les métriques| Monitor
```

Le navigateur exécute Blazor et appelle directement l’API ; Static Web Apps n’est pas un proxy d’API. Dans le Studio, une planche enregistrée s’affiche avec son image assemblée et ses versions par case. Static Web Apps est déployé en West Europe, indépendamment de la région principale. L’environnement Container Apps dispose d’une entrée API externe et d’une intégration VNet pour l’accès privé aux services backend. Storage, Cosmos DB, AI Search et Foundry utilisent des points de terminaison privés. Container Registry est public dans le déploiement de référence et dispose aussi d’un point de terminaison privé.

SignalR fonctionne en mode Default : l’API héberge le hub réservé à l’envoi de notifications serveur, tandis que le service gère les connexions clientes. La négociation associe l’identifiant de l’utilisateur authentifié à la connexion. Depuis #147, le Web n’ouvre plus de connexion SignalR : le service, le hub, le contrôleur de notification et la liaison de sortie Dapr restent donc provisionnés et actifs côté API, mais n’ont actuellement aucun abonné Web ; Static Web Apps et l’API authentifiée restent des points d’entrée publics, et SignalR reste un point d’entrée pour tout autre client qui s’y connecterait.

L’API fournit explicitement au SDK SignalR son objet d’authentification Azure Identity partagé, afin que l’authentification par identité managée de Container Apps utilise le point de terminaison d’identité de la plateforme plutôt que l’IMDS des machines virtuelles. Tant qu’une planche est en attente ou en cours de traitement, le Studio recharge l’état persisté toutes les cinq secondes. Cette interrogation est désormais le seul mécanisme par lequel le Web apprend la progression, y compris l’obtention de la planche assemblée après la fin de la dernière case.

## Séquence de génération

```mermaid
sequenceDiagram
    actor User as Utilisateur
    participant Web as Blazor
    participant API
    participant DB as Cosmos DB
    participant Queue as File Service Bus des planches
    participant Job as Tâche de planche
    participant MAI as Modèles MAI de Foundry
    participant Blob
    participant Events as Files Service Bus d’événements de case
    participant Dapr as Sidecar Dapr de l’API et rappels
    participant SignalR as Azure SignalR
    opt Ébauche à partir d’une histoire - route d’API, aucun écran Web ne l’appelle
        User->>Web: Décrire l’histoire
        Web->>API: Demander une ébauche avec un jeton Entra
        API->>MAI: Générer titre, contexte et cases structurés
        MAI-->>API: Renvoyer l’ébauche et les données d’usage disponibles
        API->>Blob: Enregistrer la trace d’ébauche limitée au propriétaire
        API-->>Web: Renvoyer brouillon modifiable, trace et ID d’ébauche
    end
    Web->>API: Créer projet, personnages et références
    API->>DB: Enregistrer les métadonnées limitées au propriétaire
    API->>Blob: Enregistrer les références téléversées
    Note over Web,API: Le Studio envoie des tours de conversation - l’API lit le scénario et le storyboard enregistrés, propose des changements bornés et applique ceux qui sont confirmés (les routes de scénario, de storyboard, de rythme et d’édition ne sont plus appelées par le Web)
    User->>Web: Demander de créer la planche, examiner la proposition Paid
    alt Planche guidée
        Web->>API: L’auteur confirme la proposition
        API->>DB: Approuver les révisions enregistrées du scénario et du storyboard avec l’ETag du projet
        API->>DB: Valider et consommer l’approbation lors de la prise du bail
    else Planche libre - clients API uniquement, aucun écran Web
        Web->>API: Soumettre les prompts modifiables et le modèle de mise en page
        API->>DB: Prendre le bail de soumission
    end
    API->>DB: Persister la génération Pending comme point d’ancrage du nettoyage
    API->>Blob: Conserver les octets de référence privés limités au propriétaire et à l’exécution
    API->>DB: Persister un instantané d’entrée immuable versionné
    API->>Queue: Mettre en file un message de schéma 3 avec l’ID d’exécution
    API-->>Web: Renvoyer la planche enregistrée, et non le résultat généré
    Queue->>Job: Livrer le travail
    Job->>DB: Vérifier propriétaire/cycle de vie, persister tentative budgétée et revendication
    Note over Job,DB: Persister les réservations du budget global et du registre par opération avant chaque appel de modèle
    loop Préparer prompts et références des cases
        opt Réécriture activée
            Job->>MAI: Réécrire le prompt de scène
        end
        Job->>Blob: Lire et vérifier les références conservées de l’instantané
    end
    Note over Web,API: Le Studio interroge l’état toutes les 5 s tant qu’il est Pending ou Processing
    par Chaque image préparée dans la limite de concurrence configurée
        Job->>Events: Mettre en file une notification de début de case
        Job->>MAI: Générer une image à partir du texte seul ou guidée par références
        opt Échec transitoire et tentatives restantes
            MAI-->>Job: Échec et Retry-After facultatif
            Note over Job,MAI: Respecter le délai fournisseur, HTTP 429 sans délai attend au moins 60 s
            Job->>MAI: Retenter la requête d’image
        end
        alt Image disponible
            Job->>Blob: Enregistrer le PNG de la case
            Job->>DB: Enregistrer la case Completed et son chemin
        else Rejet permanent ou tentatives d’image épuisées
            Job->>DB: Enregistrer la case Failed et l’erreur
        end
        Job->>Events: Mettre en file une notification de fin de case
        Events->>Dapr: Livrer l’événement via la liaison d’entrée Service Bus
        Dapr->>SignalR: Liaison de sortie avec ownerId comme user
        Note over SignalR,Web: Aucun abonné Web ne reçoit plus cette notification
    end
    loop Toutes les 5 secondes tant que la planche est Pending ou Processing
        Web->>API: Lire l’état enregistré et les artefacts disponibles
        API-->>Web: État et flux d’images privés disponibles
        Web->>Web: Afficher chaque case téléchargée et la planche finale
    end
    Job->>Blob: Enregistrer la planche composée avec des emplacements réservés si nécessaire
    Job->>DB: Marquer la planche Completed
    Web->>API: Lire l’état et télécharger les artefacts
    API-->>Web: État et flux d’images autorisés pour le propriétaire
```

Le worker demande les cases ordinaires en 1024 x 1024 et les emplacements pleine largeur en 1365 x 768, dans la limite MAI de 1 048 576 pixels. Il prépare les prompts et les références avant de lancer les requêtes d’images indépendantes avec une concurrence bornée, sérialise les points de contrôle Cosmos à mesure que chaque case atteint un état terminal et ne compose qu’une fois tous les traitements de cases terminés. La composition recadre sans déformation selon les emplacements de la planche sélectionnée. Une case en échec laisse un emplacement réservé sans annuler les autres cases ni empêcher l’achèvement de la planche.

### Chemins d’invocation des images

- **Cases de BD :** la tâche de planche réécrit éventuellement le contexte figé et le texte de scène avec un agent conversationnel Agent Framework. Les exécutions fondées sur un instantané résolvent les personnages sélectionnés et les octets de référence conservés depuis leur instantané accepté, et non depuis les métadonnées courantes du projet, puis combinent les références en une planche de référence. Les anciennes exécutions conservent le chemin historique utilisant les références en cours. La génération à partir du texte seul appelle `/mai/v1/images/generations` avec les entiers `width` et `height` ; la génération guidée par références utilise l’opération de retouche d’image du SDK sur `/mai/v1` avec `size` en multipart. Les requêtes d’images utilisent l’étendue de jeton Cognitive Services.
- **Illustrations de chapitres :** `BookService` utilise le prompt d’image enregistré ou en construit un à partir du contexte, du titre, du résumé et de la continuité. Il lit seulement les photos des personnages liés dans la partition du propriétaire et compose une fiche d’identité de référence facultative. Avec une fiche, `FoundryImageGenerator` utilise son parcours d’édition d’image existant ; sans liens/photos, il conserve `/mai/v1/images/generations` et les entiers `width`/`height` pour une image de 1024 x 1024. Le guidage d’identité complète uniquement le prompt envoyé, pas la scène enregistrée. Une photo manquante fait échouer son chapitre indépendamment.
- **Texte :** les agents conversationnels de l’API/des tâches utilisent `/openai/v1/` avec l’étendue de jeton `https://ai.azure.com/.default`.

Les deux chemins d’images enregistrent des artefacts privés dans `generations`. La régénération d’un chapitre écrase un chemin d’image stable ; une nouvelle planche de BD reçoit un nouvel ID de génération.

### Traçabilité des requêtes

Chaque invocation de modèle enregistre une `AiGenerationTrace` : fournisseur, modèle/déploiement configuré, opération, ID de requête/corrélation sûr, heures UTC de début/fin, durée, résultat et nombres de jetons d’entrée/de sortie/totaux pouvant chacun être nuls indépendamment. Les requêtes d’images enregistrent aussi le nombre et les dimensions demandés. Les réécritures de prompts et les images ont des enregistrements distincts sur chaque case ; les requêtes de plan de livre, de texte de chapitre et d’image de chapitre conservent leurs propres listes. Les nouvelles tentatives ajoutent des requêtes au lieu de combiner les données d’usage. Composer une planche n’est pas une invocation de modèle et n’invente aucun enregistrement d’usage supplémentaire.

La capture n’implique pas une conservation durable pour chaque opération : les traces des propositions du créateur sont actuellement locales à la requête, sans être renvoyées ni enregistrées avec les propositions. Une relecture de scénario enregistrée conserve sa trace ; un enregistrement échoué ou conflictuel ne fournit pas de trace durable de tous les appels de relecture tentés. Des demandes concurrentes de relecture peuvent toutes deux atteindre le fournisseur avant qu’une seule soit enregistrée sous le contrôle de l’ETag du projet. Ni les propositions ni l’historique de relecture ne constituent un registre de dépenses exactement une fois.

L’usage n’est `provider-reported` que si la réponse fournit des compteurs. Les compteurs absents restent nuls ; les totaux ne sont ni déduits de données partielles ni additionnés entre requêtes. Le contrat prend aussi en charge un usage explicitement `estimated`, mais l’application n’estime actuellement pas les jetons. Les échecs de capture des métadonnées émettent une télémétrie opérationnelle sans les charges utiles du modèle et ne font pas échouer une génération de contenu par ailleurs réussie.

Les types d’usage du SDK de conversation peuvent normaliser les champs absents à zéro ; un décorateur `ChatClient` par requête capture donc la présence des champs dans la réponse avant la normalisation au niveau de l’agent. Il ne conserve que les compteurs et les ID de corrélation autorisés, jamais la réponse brute. Son code source est lié aux trois projets backend pour réutiliser leur dépendance OpenAI existante sans ajouter cette dépendance à la bibliothèque d’entités partagée.

Les documents de projet utilisent le schéma 3 ; les nouvelles générations de BD utilisent le schéma 4 avec les données intégrées de traces, d’instantané et de tentatives, et passent au schéma 5 lorsque des commandes de versions de case sont acceptées. Les anciens documents se chargent avec des collections de traces/tentatives/versions vides et sans instantané. Les réponses API n’exposent que les champs de trace autorisés. L’interface Web retirée les conservait et affichait des indicateurs compacts pour les images, prompts effectifs, ébauches, plans de livres et textes ; aucun écran Web n’affiche plus les traces IA ni l’usage, de sorte que les données persistées et renvoyées ne sont disponibles que pour les clients de l’API. Un usage inconnu n’est jamais affiché comme zéro.

L’usage de l’ébauche est enregistré immédiatement dans `<sha256-owner-prefix>/<scaffold-id-N>/scaffold-trace.json`, dans le conteneur privé `generations`. L’API renvoie un ID d’ébauche opaque, et non une déclaration d’usage modifiable par le client. Enregistrer l’ébauche dans un nouveau projet ou une nouvelle planche résout ses métadonnées sous le propriétaire authentifié et rattache les traces ainsi que l’ID du fichier annexe dans Cosmos. La suppression du projet inclut les préfixes de ces fichiers annexes liés. Les identifiants de projet et de planche restent générés indépendamment, préservant le comportement de création/nouvelle tentative. Seules les métadonnées de trace figurent dans le fichier annexe ; le texte du brouillon transite toujours par le navigateur jusqu’à son enregistrement. Les fichiers annexes d’ébauches non rattachées n’expirent pas automatiquement et restent présents jusqu’à la suppression de l’environnement. Si la persistance du fichier annexe échoue, le brouillon généré et la trace en mémoire sont tout de même renvoyés, sans ID d’ébauche.

L’historique des requêtes décrit les appels aux modèles, et non la paternité des modifications manuelles ultérieures ni un registre de facturation. Consultez la page sur l’[IA responsable](responsible-ai.fr.md#quelles-traces-de-génération-et-données-dutilisation-sont-conservées-) pour les limites de conservation et de confidentialité.

### Budgets durables des exécutions de BD

L’API enregistre un `Budget` de version 1 sur chaque planche acceptée avant de la mettre en file. L’API et le worker de planches utilisent les limites intégrées en l’absence de la section `GenerationBudget`. Cette section facultative définit `MaxModelCalls` (64 par défaut, de 1 à 1 000), `MaxAttempts` (32, de 1 à 100), `MaxRetriesPerStage` (3, de 0 à 10) et `MaxDurationSeconds` (1 800, de 1 à 86 400). Les variables d’environnement .NET correspondantes sont `GenerationBudget__MaxModelCalls`, `GenerationBudget__MaxAttempts`, `GenerationBudget__MaxRetriesPerStage` et `GenerationBudget__MaxDurationSeconds`. Configurez les valeurs de remplacement sur les deux services pour appliquer une politique cohérente aux exécutions nouvelles et anciennes. Ce sont des valeurs opérationnelles par défaut, pas des critères d’approbation du coût ou de la qualité du produit, ni des seuils de performance par étape pour la mise en production.

La politique et l’échéance absolue sont figées pour cette exécution. Le temps passé en file, les délais de reprise imposés par le fournisseur, les nouvelles livraisons et les corrections ultérieures de cases ne les réinitialisent pas. Chaque exécution génératrice de contenu par modèle réserve une tentative globale avant de commencer ; les commandes de composition sans modèle sont exemptées de l’épuisement du budget global, mais restent soumises aux limites du registre par opération. Chaque réécriture de prompt ou requête d’image incrémente atomiquement le compteur d’appels réservés de l’exécution et celui de son étape logique stable. Elle enregistre également une trace limitée aux champs autorisés **avant** d’appeler le modèle. Un verrou commun protège toutes les réservations et tous les points de contrôle des cases en parallèle ; l’ETag Cosmos du document de génération départage les processus concurrents. Une écriture échouée ou dont le résultat est incertain ne peut pas autoriser l’appel. Les nouvelles tentatives du SDK sont désactivées dans le worker de planches : chaque nouvelle tentative auprès du fournisseur exige donc une autre réservation. Les étapes de génération d’images respectent aussi le paramètre de nouvelle tentative figé pour les images ; le plus petit plafond s’applique. Une réécriture de prompt n’est jamais retentée automatiquement.

Une réservation n’est jamais restituée, même en cas d’annulation, de réponse perdue ou d’arrêt du processus. Les réservations bornent le travail potentiel du fournisseur, pas le nombre d’images réussies ni la facturation. Une trace enregistrée comme `reserved` sans point de contrôle terminal indique un **résultat fournisseur inconnu** : le processus a pu s’arrêter avant l’envoi ou après l’acceptation par le fournisseur. `ProviderOutcome` distingue les résultats inconnus des réponses et des réussites observées. Les compteurs d’utilisation absents restent nuls ou `unavailable`. L’application ne dispose d’aucune source tarifaire versionnée configurée : **le coût est indisponible** et aucune estimation monétaire n’est affichée.

Lorsque le budget est épuisé, le système enregistre `call-limit`, `retry-limit`, `attempt-limit` ou `deadline`, une erreur de génération facile à comprendre et un état d’échec terminal, au lieu de laisser le travail automatique en attente. L’annulation liée à l’arrêt du processus ou au verrou reste récupérable dans les limites du budget initial. Les cases réussies, les versions sélectionnées et les artefacts de planche sont conservés. La génération de candidats supplémentaires exige un solde suffisant ; la sélection explicite et la composition des illustrations déjà enregistrées restent possibles sans appel à un modèle. Pour poursuivre la génération après l’échéance ou l’épuisement des limites cumulées, lancez une nouvelle exécution de planche. Modifier la configuration ne reconstitue pas le budget d’une exécution existante.

Les réponses de détail de génération exposent les limites figées, les compteurs de réservations, l’échéance, l’opération, l’état et l’heure de mise à jour des étapes, ainsi que le motif d’arrêt ; le panneau du Studio n’affiche que son résumé du budget courant, et les anciens diagnostics d’étape dépliables ont été retirés de l’interface Web. Les points de contrôle couvrent le chargement des références conservées, les réécritures de prompts, les images de chaque case, la composition et l’enregistrement de l’artefact final. Une étape `processing` dont l’heure de mise à jour ne change plus indique où le travail s’est bloqué, sans exposer les charges utiles du modèle. Les événements d’étape utilisent les propriétés structurées `RunId`, `StageId`, `Operation`, `AttemptId`, `InputVersion`, `Status`, `ReservedCalls` et `StopReason`. Ils ne journalisent jamais les histoires, les prompts, les octets des références, les corps de réponse du fournisseur ni les informations d’identification. Ces diagnostics durables complètent la [télémétrie asynchrone](#télémétrie-asynchrone).

Les champs de budget et de trace sont additifs. Les messages en file de schémas 2/3/4 et les projets enregistrés restent lisibles. Une ancienne génération sans budget en reçoit un, une seule fois sous le contrôle de son ETag, à sa prochaine exécution. Les tentatives et l’historique de traces dédupliqué alimentent des compteurs prudents. `HistoricalConsumptionKnown=false` signale explicitement que la consommation antérieure à la mise à niveau ne peut pas être entièrement reconstituée. L’échéance démarre à cette initialisation, et non à une date d’acceptation historique supposée. **Remplacez tous les anciens workers de planches avant d’activer le producteur API qui gère les budgets** : les anciens workers ne font pas respecter ces champs additifs. Aucune migration ni rétrogradation des messages en file n’est nécessaire. La création d’ébauches et la génération de chapitres au premier plan, ainsi que les tâches de planification de livres, sont des opérations distinctes qui n’entrent pas dans le budget d’une exécution de planche de BD.

### Entrées de BD immuables et corrélation

Les soumissions libres persistent un `InputSnapshot` version 1 avant la mise en file. Il fige le titre, la description, le contexte, la décision de réécriture, la mise en page, les prompts/sélections ordonnés des cases et les noms/descriptions des personnages sélectionnés (actuellement le champ `Name` du personnage). Les soumissions guidées sans sélection de bible persistent la version 2 avec les mêmes champs d’entrée et `StoryboardApproval` : identifiant et date d’approbation, révisions exactes du scénario et du storyboard, modèle et sens de lecture, dimensions de la grille, identifiants stables de scènes et cases, et géométrie d’origine des emplacements occupés. L’approbation appartient au propriétaire et au projet de l’exécution parente. Seules les cases placées deviennent des cases de génération, numérotées consécutivement dans l’ordre de lecture. La génération initiale, les nouvelles tentatives et les recompositions utilisent la géométrie conservée (`comic-storyboard-layouts/1`), pas le brouillon modifiable ; les emplacements inoccupés restent vides. Les nouvelles consignes guidées excluent les dialogues structurés et demandent, dans la limite de taille du prompt, des illustrations sans texte et peu chargées dans la zone de texte prévue. L’API conserve ces rectangles facultatifs avec la source du lettrage pour signaler les dépassements. Les approbations et entrées déjà acceptées ne sont pas réécrites ; le respect des consignes par le modèle d’image n’est pas garanti.

Les exécutions guidées avec des entrées sélectionnées ajoutent un instantané version 3 et l’implémentation de prompt `board-prompts/2`. Le même ETag de projet protège la mise en page approuvée et la révision exacte de la bible lors de la prise du bail. L’API ne conserve que les identifiants, les versions, les consignes exactes et les versions d’images sélectionnés, avec les identifiants retenus par case. Elle lit les blobs liés explicitement sous condition de leur ETag enregistré et rejette les entrées absentes, étrangères, dissociées, indisponibles ou modifiées avant la mise en file. Le worker combine jusqu’à quatre entrées applicables avec les données existantes des personnages de chaque case, déduplique les tuiles de référence (16 images au plus) et indique leur ordre de lecture, de gauche à droite puis de haut en bas, dans le prompt. Il n’écrase ni le prompt de case, ni l’approbation, ni les illustrations déjà affichées. Les variantes ciblées et nouvelles tentatives réutilisent cette sélection figée ; aucune donnée de bible non sélectionnée n’est envoyée au modèle. Le détail authentifié de l’exécution expose les versions sélectionnées, les liens aux cases, le texte exact et les empreintes des références, sans chemins de stockage.

Lorsque des cases approuvées ont des faits de continuité enregistrés, la soumission guidée utilise l’instantané version 4 et `board-prompts/3`, avec ou sans sélection dans la bible visuelle. La même écriture sous condition d’ETag dans la partition du propriétaire protège les révisions de continuité, de scénario et de bible, consomme l’approbation et prend le bail. Des faits applicables obsolètes ou des identifiants incompatibles renvoient `409` avant cette écriture ; des consignes trop longues renvoient `400`. L’absence de continuité est valide et les alertes et explications restent consultatives, sans conditionner l’approbation. L’instantané conserve les révisions sources, les identifiants approuvés de scène et de case, et les faits explicites avant/après des seules cases placées, avec les noms acceptés des identités référencées. Les faits inconnus restent non précisés ; un ensemble de personnages visibles ou un inventaire explicitement vide reste vide. Une identité de continuité ne sélectionne implicitement ni consigne de bible ni image téléversée.

Le worker ajoute au prompt d’image uniquement les faits acceptés pour la case en cours, lors du rendu initial, de la reprise et des tentatives ciblées. Les consignes sont limitées à 4 000 caractères par case et à 16 personnages visibles distincts par état, sans troncature. Le worker ne lit ni les champs créatifs courants ni l’image de la case précédente. La géométrie approuvée, le parallélisme des images, les illustrations sélectionnées et les limites d’exécution restent inchangés. Les soumissions libres et les soumissions guidées sans faits applicables conservent leurs formats d’instantané existants.

Chaque référence sélectionnée est copiée dans le conteneur privé `generations` sous `<sha256-owner-prefix>/<run-id-N>/input-<reference-id>-<content-sha256>`. L’instantané conserve son nom de fichier/type de contenu d’origine et sa version de contenu SHA-256. Les téléversements n’écrasent pas les entrées conservées ; les workers valident le chemin exact limité au propriétaire/à l’exécution ainsi que les octets. Remplacer, détacher ou supprimer une référence source ne peut pas invalider une exécution acceptée.

L’instantané enregistre aussi les noms configurés des déploiements texte/image, les libellés facultatifs de version de modèle, la taille d’image, le parallélisme, les paramètres de nouvelle tentative et les versions explicites d’implémentation des prompts/mises en page (`board-prompts/1`, `board-layouts/1`). Ces versions couvrent les instructions/enveloppes de réécriture, les indications sur les personnages, la préparation des planches de référence, les dimensions (carré de 1024 ou paysage de 1365 × 768) et les règles de mise en page/composition. Les modifications de ces implémentations exigent une incrémentation de version et une prise en charge explicite par le consommateur ; les instantanés non pris en charge échouent plutôt que d’utiliser silencieusement des entrées différentes. Les workers utilisent les déploiements/paramètres figés, y compris pour la composition. Le point de terminaison, les informations d’identification, la politique de sécurité et l’environnement d’exécution installé restent du ressort des opérations de déploiement, et non des entrées créatives approuvées par l’utilisateur. Les libellés de version de modèle peuvent être nuls ; les versions réelles inconnues ne sont jamais déduites des noms de déploiement. Les mises à niveau des déploiements du fournisseur peuvent toujours modifier le résultat.

`RunId` est égal à l’ID de génération. Chaque exécution qui commence le traitement ajoute un nouvel UUID de tentative persisté et une heure de début ; l’annulation, l’échec et l’achèvement enregistrent une heure de fin/un résultat. Les nouvelles tentatives fournisseur au sein d’une exécution partagent son ID de tentative, mais ajoutent des traces d’invocation distinctes. Une nouvelle livraison par la file crée une autre tentative sous la même exécution logique ; elle réutilise les prompts effectifs correctement enregistrés aux points de contrôle et les cases terminées. Une perte de processus avant le dernier point de contrôle peut laisser une tentative sans heure de fin. Il s’agit de corrélation, et non d’une garantie de traitement exactement une fois ou de résultat déterministe.

Les nouvelles tentatives portent aussi `ExecutionId` : l’ID de la planche initiale ou de la commande ciblée. Cela relie les traces d’invocation par tentative au registre de contrôle additionnel `Executions`, sans inventer de relations pour les tentatives historiques.

Les réponses authentifiées de détail de génération exposent `Run` avec les métadonnées d’instantané/version, les paramètres, les empreintes de contenu des références, l’historique des tentatives et, uniquement pour les exécutions guidées, `StoryboardApproval` ; les traces de case portent `AttemptId`. Elles n’exposent pas les adresses des blobs conservés. Les références de personnages de l’instantané incluent un `ContentUri` authentifié sous `/api/generations/{generationId}/references/{referenceId}/content`, qui valide la portée propriétaire/exécution et les empreintes de contenu sans utiliser les métadonnées sources. Les anciens enregistrements sans références conservées renvoient `404` sur cette route. Les réponses de détail des exécutions fondées sur un instantané utilisent les sélections figées sans interroger les métadonnées créatives courantes du projet. Pour ces exécutions, le worker ne lit le projet parent que pour vérifier le propriétaire, la relation et le cycle de vie de suppression.

Les instantanés et les octets conservés ont la même durée de vie que leur génération/projet, sans expiration automatique. Avant de créer la génération ou de copier les octets, l’API acquiert un bail de soumission de projet protégé par ETag. La suppression et les soumissions concurrentes refusent un bail récent, empêchant une course entre le nettoyage et la conservation des références. La capture/mise en file a un délai d’annulation de trois minutes ; le bail est libéré après la soumission et expire au bout de 30 minutes en cas de perte du processus ou de conflit de libération avec des modifications concurrentes du projet. Un conflit de libération n’écrase jamais ces modifications. Le document de génération est ensuite enregistré comme point d’ancrage du nettoyage ; les échecs de copie des références, d’enregistrement de l’instantané ou de mise en file ne renvoient jamais une acceptation réussie. Ils laissent un état d’échec ou d’attente récupérable et les éventuelles copies partielles sous le préfixe de suppression de cette génération. Un arrêt brutal entre la persistance Cosmos et la mise en file reste soumis à la limite existante de file non transactionnelle. La suppression du projet supprime les instantanés avec les documents de génération et tous les blobs conservés/partiels, même si les personnages sources ont été supprimés. Les ID des références sources restent également repérables via les instantanés pour le nettoyage des références exclusives.

Les anciens documents de génération de schéma 2/3 restent lisibles et exécutables sans reconstitution a posteriori des faits au moment de la soumission : `InputSnapshot` et `Run` dans l’API restent nuls, et l’ancien comportement utilisant les références courantes est explicite. Les consommateurs de planches acceptent le schéma de file 2 (ancien) et le schéma 3 (qui exige un instantané persisté valide et un ID d’exécution correspondant) ; les nouvelles soumissions émettent le schéma 3. **Déployez tous les workers de planches compatibles avec l’instantané v4 avant d’activer les soumissions v4 via l’API.** Les nouveaux workers traitent toujours les instantanés v1 à v3 et les anciennes exécutions ; les anciens refusent la version non prise en charge du contexte ou de l’instantané avant d’appeler un modèle, sans utiliser les entrées modifiables. Aucune migration de file n’est requise. Ne rétrogradez jamais un message fondé sur un instantané ou un instantané pour un ancien worker.

### Versions ciblées des cases et recomposition

Les planches fondées sur un instantané prennent en charge `POST /api/generations/{id}/panels/{number}/attempts` et `PUT /api/generations/{id}/panels/{number}/selection`. L’authentification fournit le propriétaire ; les deux commandes utilisent des lectures limitées à sa partition et un bail de soumission de projet pour se coordonner avec la suppression. Un UUID généré par le client identifie chaque tentative ou sélection acceptée. Les commandes portent `ExpectedRevision` ; l’ETag de la planche arbitre les écritures simultanées. Réutiliser un UUID accepté avec des entrées identiques n’a aucun effet (ou redistribue un travail encore en attente), tandis que des entrées différentes ou des révisions périmées renvoient `409`. Une seule commande s’exécute par planche à la fois.

Une nouvelle tentative sur une case en échec copie le prompt accepté et le prompt effectif préparé de la version en échec spécifiée, en conservant les références, les indications d’identité, les paramètres et la mise en page de l’instantané original. Une version révisée fige le texte de scène explicitement soumis et l’utilise littéralement, sans autre réécriture automatique. Une version rejetée pour des raisons de sécurité ne peut pas être retentée sans modification : l’utilisateur doit réviser le prompt de manière appropriée. Cette protection vérifie l’historique complet des versions de la case, y compris les prompts acceptés et effectifs, pour qu’un ancien échec technique ne puisse pas relancer des entrées rejetées ensuite pour des raisons de sécurité. Aucun rejet ne déclenche de réécriture de prompt destinée à le contourner. Les anciennes planches sans entrées conservées restent lisibles, mais nécessitent une nouvelle planche fondée sur un instantané avant toute génération ciblée.

Le résultat initial de la case est conservé comme version d’UUID `00000000-0000-0000-0000-000000000000` lors de la première utilisation ; les UUID des versions suivantes sont égaux aux ID de commande. Les candidats ont des états, problèmes, traces et chemins d’images privés indépendants. Générer un candidat ne modifie ni la case sélectionnée, ni les autres cases réussies, ni le dernier PNG composé. Seule la sélection explicite d’une version réussie modifie la projection de cette case et met la composition en file ; la sélection délibérée d’une ancienne version est prise en charge. La complétude continue de décrire les illustrations sélectionnées, et non le dernier candidat. Les lectures d’images de version sont authentifiées sur `/api/generations/{id}/panels/{number}/versions/{versionId}/image` ; les réponses ne contiennent aucune adresse de blob privé.

Les messages de file de schéma 4 ajoutent `Operation` (`panel` ou `compose`), `CommandId`, `PanelNumber` et `Revision`, avec les identifiants existants de propriétaire/projet/exécution. Un ID de transport stable de planche/commande protège les nouvelles tentatives ordinaires de soumission. Les consommateurs continuent de traiter les schémas 2/3, mais ignorent les livraisons obsolètes de planches entières après l’acceptation d’une commande de case. **Déployez les workers compatibles avec le schéma 4 avant la nouvelle API ; ne mélangez pas d’anciens workers sur la file une fois le producteur activé.** Les schémas non pris en charge sont refusés par défaut, sans jamais être rétrogradés en régénération de planche entière.

```mermaid
sequenceDiagram
    actor User as Utilisateur
    participant Web
    participant API
    participant DB as Cosmos DB
    participant Queue as File
    participant Job as Tâche
    participant MAI
    participant Blob
    User->>Web: Demander de retenter ou retoucher une case et confirmer la proposition Paid
    Web->>API: Confirmation, puis l’API émet un UUID de tentative et une révision attendue
    API->>DB: Enregistrer le candidat et la commande en attente avec ETag
    API->>Queue: Commande de case de schéma 4
    Queue->>Job: Livrer ou reprendre la commande acceptée
    Job->>DB: Revendiquer l’exécution et enregistrer les entrées préparées
    Job->>MAI: Générer uniquement l’image ciblée si aucun artefact n’est enregistré
    Job->>Blob: Créer le PNG candidat immuable
    Job->>DB: Enregistrer le candidat sans modifier la sélection
    User->>Web: Sélectionner explicitement une version de case réussie
    Web->>API: UUID de sélection et révision attendue
    API->>DB: Enregistrer la sélection et la commande de composition avec ETag
    API->>Queue: Commande compose de schéma 4
    Queue->>Job: Composer les images sélectionnées sans requêtes aux modèles
    Job->>Blob: Créer le PNG immuable de la planche
    Job->>DB: Publier uniquement pour la révision de sélection acceptée
```

Avant d’appeler un fournisseur, le worker enregistre conditionnellement à un point de contrôle une revendication d’exécution unique et un bail de 30 minutes. Son délai d’exécution lié est de 25 minutes, inférieur à l’expiration du bail. Une livraison concurrente planifie un réveil de transport distinct à l’expiration du bail et n’est acquittée qu’après réussite de cette planification ; la contention ne consomme pas les nouvelles tentatives immédiates sur échec. La perte brutale du processus permet la reprise du bail. Chaque point de contrôle/publication est protégé par l’identité de commande, la révision, l’identité d’exécution, l’expiration et l’ETag ; les conflits n’écrasent jamais aveuglément un agrégat périmé.

Les PNG de cases utilisent les noms immuables `<owner-hash>/<run-id-N>/panel-<number>-<command-id-N>.png` et des téléversements conditionnels en création seule. Les résultats initiaux de planche entière utilisent des chemins distincts `initial-panel-<number>-<attempt-id-N>.png` et `initial-board-<attempt-id-N>.png`, afin qu’une exécution de planche entière qui se chevauche ne puisse pas écraser les illustrations conservées dans l’historique des versions ; les ETag rejettent sa publication périmée. La récupération des commandes ciblées recherche un PNG enregistré valide avant de demander une autre image, couvrant un arrêt brutal après le téléversement mais avant le point de contrôle du résultat Cosmos. Un doublon déjà validé ne produit aucun artefact ni aucune version supplémentaire. La récupération de planche initiale réutilise en revanche les cases déjà enregistrées comme terminées avec un PNG existant ; un téléversement perdu avant ce point de contrôle peut rester orphelin et une tentative ultérieure peut demander une autre image dans les budgets restants. La composition lit uniquement les images sélectionnées (avec des emplacements réservés pour les cases en échec), ne demande jamais les images manquantes des autres cases et publie le fichier immuable `board-<command-id-N>.png` uniquement pour sa révision de sélection acceptée. La planche précédente reste disponible en cas d’échec ; l’export EPUB refuse une sélection dont la composition n’a pas encore réussi.

La frontière avec le fournisseur reste **au moins une fois, et non une facturation exactement une fois** : un dépassement de délai ou un arrêt brutal après l’acceptation par le fournisseur, mais avant l’enregistrement d’un artefact exploitable, laisse un résultat incertain. La récupération ou les nouvelles tentatives fournisseur peuvent émettre une autre requête facturée. Les tests déterministes d’arrêt brutal vérifient la récupération aux points de contrôle et cette incertitude, et non des garanties de facturation du fournisseur en conditions réelles.

Cosmos et Service Bus ne constituent toujours pas une boîte d’envoi transactionnelle. Si l’envoi échoue ou si l’API s’arrête brutalement après avoir accepté une commande, `PendingCommandId` reste disponible dans les lectures de détail. `POST /api/generations/{id}/commands/{commandId}/resume` redistribue cette commande acceptée sans réviser les entrées ni créer une autre version. Le client Web n’appelle plus cette route et le Studio n’expose pas de bouton de reprise ; il se contente de bloquer les actions sur les illustrations tant qu’une commande est en attente. La fenêtre de détection des doublons de dix minutes de Service Bus s’applique toujours. Ces opérations ne réparent pas sans intervention la fenêtre d’arrêt brutal entre persistance et mise en file.

### Contrôle persisté de l’exécution créative

Le parcours BD persiste désormais un `CreativeExecution` version 1 pour les planches initiales, les candidats de cases ciblées et les commandes de composition. `CreativeExecutionControl` prend en charge les transitions déterministes et les limites cumulatives ; le worker prend en charge l’orchestration/la persistance ; les adaptateurs créatifs ne reçoivent aucun outil de gestion d’état/d’approbation. Les états distinguent `Ready`, `Running`, `Suspended`, `AwaitingReview`, `Accepted`, `Completed` et `NeedsIntervention`. Ils sont indépendants des états de traitement existants et de la complétude de la sortie.

Ce registre additionnel ne remplace ni ne reconstitue le `Budget` durable de l’exécution logique : les deux contrôles s’appliquent. Les planches initiales utilisent la même enveloppe de revendication de 30 minutes / délai de 25 minutes appuyée sur ETag que les commandes ciblées, avec un réveil planifié en cas de contention ; le travail des modèles est aussi borné par l’échéance absolue de l’exécution logique. La revendication et le compteur d’exécutions commencées sont validés ensemble avant les effets de bord. L’exécution initiale autorise 64 réservations d’invocations de modèles applicatives ; chaque candidat en autorise 8 ; la composition en autorise 0. Chacune autorise au plus 5 exécutions commencées, récupérations comprises. Les compteurs survivent à l’annulation/à la nouvelle livraison ; un travail ayant épuisé ses limites s’arrête pour intervention. Un nouveau candidat possède sa propre entrée de registre, mais consomme toujours le budget restant de l’exécution logique d’origine. Ce sont des plafonds par exécution, et non des budgets monétaires, de jetons, par propriétaire ou par abonnement.

Avant chaque réécriture ou invocation d’image, le worker enregistre une réservation et une trace à un point de contrôle. Le worker de planche désactive les nouvelles tentatives du SDK OpenAI ; les nouvelles tentatives d’images passent par le coordinateur existant et réservent à nouveau. Une réservation peut être consommée avant qu’une requête n’atteigne le fournisseur ; elle ne prouve ni usage ni facturation. Les planches initiales partielles nécessitent une intervention ; les candidats réussis attendent une sélection explicite. Seule la commande de sélection authentifiée marque un candidat `Accepted`. L’achèvement initial/de composition n’est pas une approbation éditoriale.

`BoardContextBuilder` construit un contexte de tâche typé à partir de l’instantané accepté, en ne sélectionnant que les identités/références de la case courante. Il valide l’unicité et l’appartenance des cases/personnages et borne le contexte de l’histoire (16 000 caractères), le prompt/prompt effectif (4 000), les identités sélectionnées (16, chacune jusqu’à 2 000 caractères) et les références sélectionnées distinctes (16 par case). Les nouvelles requêtes API reçoivent une validation correspondante. Les entrées conservées ou résultats de réécriture trop volumineux/incohérents échouent au lieu d’être tronqués silencieusement. Les empreintes de référence/chemins du propriétaire restent vérifiés indépendamment. Les versions existantes des prompts/mises en page restent inchangées, car la sélection du contexte préserve leur sémantique.

Le registre est du JSON intégré dans l’agrégat de génération existant, avec sa propre version ; les anciens enregistrements prennent par défaut une collection vide. Les réponses de détail de génération ajoutent `Executions` ; aucun écran Web ne les affiche désormais (la section repliée **Détails de génération** de l’ancien éditeur de BD a été supprimée par #147). Aucun nouveau conteneur, file, ressource Azure, paramètre de déploiement ni paquet n’est introduit. Déployez d’abord le nouveau worker et arrêtez les anciennes exécutions avant d’activer les nouveaux producteurs ; les anciens workers ne font pas respecter le registre.

Consultez le [guide du harnais](creative-harness.fr.md) pour les transitions exactes, les fenêtres d’arrêt brutal des exécutions initiales et ciblées, les correspondances de rôles, les capacités manquantes et la feuille de route. Il n’existe toujours pas de point de terminaison d’annulation pour le propriétaire, de plafond global de dépenses, de bible complète des personnages, de réviseur autonome, de moteur de rendu des dialogues en surimpression ni d’intégration du registre d’exécution aux étapes des livres.

Les conseils facultatifs sur le scénario constituent une évaluation de modèle distincte et non calibrée, pas un contrôle déterministe ni un seuil de qualité bloquant.

### Livraison des notifications

La tâche de planche écrit des contrats limités au propriétaire dans les files Service Bus `panel-generation-started` et `panel-generation-completed`. Les tâches Container Apps Jobs n’hébergent pas de sidecars Dapr managés. Le sidecar de l’API consomme ces files via des liaisons d’entrée Service Bus à identité managée, appelle le contrôleur de notification et envoie via la liaison de sortie Azure SignalR en utilisant l’ID du propriétaire dans les métadonnées `user`.

Les messages ciblent le hub `notificationhub` dérivé d’ASP.NET, et non une diffusion générale/un groupe, sur `/hubs/notifications` (la négociation exige un jeton Entra destiné à l’API). Le client Web ne négocie ni ne s’abonne plus : le Studio lit l’état durable par une interrogation toutes les cinq secondes tant qu’une génération est active, y compris après le dernier événement de case jusqu’à la fin de la composition. Les sessions Cosmos indépendantes signifient qu’un événement peut précéder la visibilité du dernier artefact/état, ce qui est une raison de plus pour laquelle les événements sont des indications, et non l’enregistrement durable de l’état. Le hub, le contrôleur et les éditeurs subsistent pour d’autres clients ; ils ne constituent pas un flux Web actif.

## Génération de livres

```mermaid
sequenceDiagram
    actor User as Utilisateur
    participant Web as Studio (Web)
    participant API
    participant DB as Cosmos DB
    participant Queue as File des plans de livres
    participant Job as Tâche de plan de livre
    participant Text as MAI-Thinking-1
    participant Image as MAI-Image-2.7
    participant Blob
    User->>Web: Décrire l’idée du livre et démarrer
    Web->>API: Créer un Book à partir de l’idée source avec le consentement initial
    API->>DB: Enregistrer le projet limité au propriétaire
    API->>DB: Enregistrer le plan Pending et l’ID de requête
    API->>Queue: Mettre en file le message de plan de livre de schéma 1
    API-->>Web: Accepté, la conversation affiche la carte Préparation du livre
    Queue->>Job: Livrer le travail
    Job->>DB: Vérifier propriétaire, ID de requête et état
    Job->>Text: Générer un plan global structuré
    Job->>DB: Enregistrer les chapitres modifiables validés et l’état
    loop Pendant la planification
        Web->>API: Interroger le plan enregistré
        API-->>Web: Plan/état courant
    end
    User->>Web: Lire les chapitres, demander des modifications bornées du plan ou de la prose
    Web->>API: Tour de conversation
    API->>DB: Appliquer les changements légers connus ou garder une proposition pour le clic de l’auteur
    opt L’auteur confirme une proposition Paid de prose de chapitre
        Web->>API: Confirmation
        API->>DB: Enregistrer le prompt et l’état Processing
        API->>Text: Envoyer le plan global et la prose des chapitres précédents
        API->>DB: Remplacer la prose enregistrée ou enregistrer l’erreur indépendante
        API-->>Web: Résultat d’étape enregistré
    end
    opt L’auteur confirme une proposition Paid d’illustration de chapitre
        Web->>API: Confirmation
        API->>DB: Enregistrer le prompt d’image et l’état Processing
        opt Les personnages liés ont des photos
            API->>Blob: Lire les photos liées du propriétaire et composer la fiche
        end
        API->>Image: Générer avec une fiche d’identité de référence facultative
        API->>Blob: Enregistrer le PNG stable du chapitre limité au propriétaire
        API->>DB: Enregistrer la référence d’image ou l’erreur indépendante
        API-->>Web: Résultat d’étape enregistré
    end
    opt L’auteur confirme la proposition des images restantes
        Web->>API: Confirmation
        API->>DB: Enregistrer les états Processing
        par Dans la limite de concurrence configurée
            API->>Image: Générer les images de chapitre indépendantes
            API->>Blob: Écraser les PNG stables limités au propriétaire
            API->>DB: Sérialiser chaque point de contrôle terminal
        end
        loop Pendant le traitement du lot
            Web->>API: Interroger la progression enregistrée de chaque image
        end
        API-->>Web: Résultat du lot enregistré
    end
```

Les livres sont des valeurs `ProjectDocument` avec `Type=Book`. Le plan intégré conserve son ID de requête, son prompt, son état, des chapitres stables ordonnés, les champs de planification, le texte, le prompt/la référence d’illustration et les états indépendants du texte/de l’image. La planification est durable et interrogée par le navigateur ; le texte/les images sont des opérations `BookService` au premier plan (sans worker), lancées par une confirmation explicite de l’auteur sur une proposition du Studio, avec un consentement et une corrélation durables mais sans garantie complète face à la perte du processus ni garantie d’exactement une exécution. La demande des images restantes garde séquentiels les textes dépendant de la continuité, puis traite les illustrations manquantes par lots avec une concurrence bornée et une interrogation périodique. Conserver des points de contrôle Cosmos ne transforme pas ces appels en activités de workflow durables. Les images et la prose d’un livre remplacent le contenu enregistré : il n’y a ni sélection de candidats ni restauration de versions pour les livres.

### Préparation initiale des livres

Le message de plan de schéma 1 possède le champ additif `Kickoff=false` ; le point de terminaison de génération existant accepte le même indicateur facultatif. Kickoff exige un livre sans chapitres et renvoie la requête Pending/Processing actuelle au lieu d’en mettre une autre en file. Le document enregistre le mode, le nombre demandé, l’heure de soumission et `KickoffDispatchId` avant l’envoi. La planification/recréation ordinaire reste distincte et ne remplace pas une préparation en attente ou en cours.

Après une minute dans l’état Pending, l’action distincte de renvoi persiste un nouvel ID d’envoi et un horodatage sous l’ETag du projet avant de renvoyer les mêmes ID logique de requête et nombre de chapitres. Chaque renvoi explicite a un `MessageId` distinct côté courtier ; la fenêtre existante de détection des doublons de dix minutes ne peut donc pas le supprimer après une livraison antérieure mise en file de lettres mortes. Le contenu de schéma 1 reste inchangé ; la réservation persistée de la requête logique empêche toujours les appels créatifs répétés. L’échec d’un envoi remplacé ne peut pas écraser un nouvel envoi ou une réservation du worker avec l’état Failed. Un ancien worker qui perd la réservation face à un nouvel envoi explicite laisse cette requête Pending non réservée à la nouvelle livraison, sans appeler le modèle ni la mettre en échec. Les erreurs d’envoi restent visibles ; un renvoi échoué reste Pending et peut être renvoyé explicitement après une minute à compter de la dernière tentative persistée.

Le worker lit `SourceIdea` à l’exécution et envoie une seule requête textuelle avec le contexte et au plus 32 identifiants/noms existants, au moyen d’un client dédié sans réessai automatique. Ni le message ni le nouveau point de contrôle ne stockent une deuxième idée/brief. La trace `book-kickoff` ne conserve que les métadonnées autorisées existantes. Le résolveur applique les règles de distribution/noms des BD (au plus six nouveaux personnages), le nombre exact de chapitres, les notes obligatoires, les liens connus/utilisés et une scène d’illustration textuelle facultative de 1 500 caractères maximum. Une scène vide conserve le prompt d’image par défaut. Les identifiants des personnages et chapitres sont stables pour la requête.

La réservation de traitement/appel est persistée avant le modèle. Chapitres validés, nouveaux personnages, `CharacterIds` résolus, état Completed et `KickoffAppliedAt` sont enregistrés en une seule écriture de projet protégée par ETag. Une livraison déjà appliquée n’est ni refacturée ni réappliquée. En cas de conflit, le worker recharge et conserve les modifications concurrentes ; une sauvegarde d’échec ne peut contenir la proposition rejetée. Les codes stables `provider-failed`, `provider-timeout`, `content-safety-rejected`, `invalid-output`, `inputs-changed` et `queue-failed` correspondent à des messages Web français ; le texte Error anglais assaini reste disponible aux anciens clients. Un échec terminal exige un réessai explicite avec une nouvelle requête ; la réouverture conserve le nombre de chapitres demandé. Après cinq minutes, un appel toujours réservé est affiché comme non confirmé, et non en échec. Ni une nouvelle livraison ni le temps écoulé ne prouvent que le fournisseur n’a rien exécuté. Seule une commande distincte, explicitement confirmée et liée à l’ID de la requête non confirmée actuelle, peut la remplacer sur un livre sans chapitres, avec le même nombre de chapitres. L’ETag protège le remplacement contre les changements concurrents ; le nouvel ID et l’ETag excluent les réussites ou échecs tardifs de l’ancienne requête. Un résultat valide tardif peut s’appliquer avant le remplacement, et un remplacement peut entraîner une deuxième facturation. Il n’y a ni réessai automatique ni garantie de facturation exactement une fois.

`CharacterIds`, métadonnées Kickoff et erreurs sont des champs intégrés additifs. Les anciens messages utilisent la planification simple ; les anciens chapitres n’ont pas de liens. Une ancienne requête de sauvegarde omettant les identifiants de personnages conserve les liens ; une liste explicite les remplace après validation dans le projet. La suppression d’un personnage retire ses liens de chapitres dans la même sauvegarde sans changer les textes ni les illustrations. La recréation ordinaire garde les liens avec le travail existant des chapitres. Dans le Studio, la carte **Préparation du livre** de la conversation affiche la requête Kickoff et propose les actions explicites de vérification en lecture seule, de renvoi et de nouvel essai confirmé décrites ci-dessus ; l’ancienne carte de préparation et sa séquence texte/images coordonnée par le navigateur ont été retirées : la prose et les images des chapitres ne démarrent donc plus que par des confirmations explicites de l’auteur sur des propositions du Studio. Déployez Jobs avant d’activer le producteur API ; un ancien worker ignore le champ et produit un plan ordinaire sans distribution.

Un bail récent de lot de livre persisté, ainsi que l’état `Processing`, l’ID de requête et l’horodatage de début de chaque chapitre, empêchent les écritures concurrentes sur l’agrégat et les appels fournisseur en double ; l’ETag du projet arbitre l’acquisition simultanée du bail. Toutes les mutations de projet par l’API et le worker de plan refusent un bail actif. Un lot au premier plan a un délai de trois minutes, inférieur à la limite d’entrée de quatre minutes de Container Apps ; il renvoie les points de contrôle terminés et réinitialise les chapitres inachevés à `Pending` pour le lot suivant. Le bail de 30 minutes couvre la perte du processus, tandis que l’annulation du navigateur réinitialise immédiatement le travail inachevé.

L’illustration ouvre les photos du propriétaire sous le même verrou que les points de contrôle, car ces lectures partagent le contexte de base de données de la requête. La composition et les appels au modèle restent parallèles. Le prompt envoyé indique la ligne et la colonne réelles de chaque photo dédupliquée et les noms des personnages associés ; ce repérage n’est ni enregistré avec la scène ni journalisé.

Le worker de plan accepte les notes textuelles et normalise les objets imbriqués ou les listes de textes en champs multilignes modifiables, en conservant les libellés/l’ordre. Les notes vides, nulles, non textuelles et les nombres de chapitres incorrects échouent à la validation ; les réponses invalides ne remplacent pas les chapitres enregistrés.

Recréer un plan préserve les anciens ID de chapitres, textes, prompts, références d’images et états d’étapes par position, jusqu’à la longueur du plan le plus court. Cela remplace les champs de planification et retire du plan courant les positions ultérieures. Cela ne réconcilie pas les textes/images préservés avec un plan sémantiquement différent.

### Limite de l’orchestration

Les services actuels utilisent des agents Agent Framework pour des opérations de conversation individuelles, et non pour une persistance autonome ou un workflow durable multi-workers. La [politique de harnais BD](creative-harness.fr.md) implémentée est du C# partagé classique intégré aux tâches/points de contrôle existants, et non un déploiement d’Agent Framework Workflows ou d’agents hébergés. Les étapes des livres conservent leurs contrôles existants et n’utilisent pas encore son registre d’exécution. Le [harnais Agent Framework](https://learn.microsoft.com/agent-framework/concepts/harness) n’est pas un moteur de workflow durable et ne remplace pas le client d’images. Les [workflows et points de contrôle](https://learn.microsoft.com/agent-framework/workflows/checkpoints) constitueraient une conception future distincte, nécessitant un examen de la compatibilité, des dépendances et de l’hébergement.

## Propriété des données

La base de données Cosmos `core` contient `projects`, `documents` et `references`, tous partitionnés par `/ownerId`. Les contrôleurs déduisent la propriété de l’authentification, et non d’ID de propriétaire fournis par le client. Chaque lecture/requête doit préserver cette frontière, y compris les messages en arrière-plan et l’accès aux artefacts.

| Stockage ou message | Contenu et frontière |
| --- | --- |
| Cosmos `projects` | Type de projet, personnages/références, idée source, scénario BD modifiable/historique de relecture, plan/chapitres de livre intégrés et traces IA par requête. |
| Cosmos `documents` | Génération, ID de projet parent, instantané d’entrée immuable, budget durable/diagnostics d’étape, tentatives d’exécution/registre de contrôle, mise en page/prompts, états/versions de cases, noms d’artefacts et traces IA par requête. |
| Cosmos `references` | Métadonnées des références téléversées. |
| Blob `references` | `<sha256-owner-prefix>/<reference-id>.<extension>`. |
| Blob `generations` | `<sha256-owner-prefix>/<generation-or-book-id-N>/panel-NN.png`, `board.png`, PNG immuables des commandes de case/composition, `chapter-<chapter-id>.png` ou entrées conservées `input-<reference-id>-<content-sha256>`. |
| Message de planche, schéma 3 (schéma 2 lisible) | `BoardId`, `RunId`, `OwnerId`, `ProjectId`, `RewritePrompt` ; les valeurs de l’instantané font autorité. |
| Message de case/composition, schéma 4 | ID existants de propriétaire/projet/exécution plus `Operation`, `CommandId`, `PanelNumber`, `Revision` ; les entrées de commande persistées font autorité. |
| Message de plan de livre, schéma 1 | `JobType=book-plan`, `RequestId`, `OwnerId`, `ProjectId`, `ChapterCount`, `Kickoff=false` facultatif. Aucune idée ni photo dans le message. |

L’empreinte du propriétaire évite d’intégrer ses identifiants bruts dans les chemins de blobs ; ce n’est pas une autorisation. Les cases de BD référencent les ID de personnages du projet ; les projets Book refusent la création de planches. Les mises en page sont persistées comme Standard, Storyline, Dynamic 1 ou Dynamic 2. Examinez explicitement la compatibilité des schémas de file, car les révisions déployées de l’API/des workers peuvent se chevaucher.

### Suppression définitive d’un projet

`DELETE /api/projects/{projectId}` résout le propriétaire authentifié et n’accepte jamais d’ID de propriétaire provenant du navigateur. L’API enregistre d’abord un marqueur de suppression, annule les états de génération en file ou en échec et fait ignorer les messages périmés aux deux workers. Si un bail de soumission de planche est actif ou si une planche, un plan, une requête de texte ou d’image est déjà en cours de traitement, la suppression renvoie `409` ; l’utilisateur peut réessayer après la fin de cette opération.

Le nettoyage énumère le préfixe de livre du projet, tous les préfixes de génération de BD (y compris les entrées conservées des instantanés) et chaque préfixe de référence source non partagé par un autre projet du même utilisateur. Il repère les références sources via les personnages courants, les liens de la bible visuelle et les instantanés enregistrés, et protège les sources associées aux autres projets actifs de ce propriétaire. Il supprime les blobs de base, les instantanés et toutes les versions stockées. Les blobs absents sont traités comme des opérations sans effet réussies. Tout échec de stockage est journalisé, renvoyé comme `503` pouvant être retenté et empêche la suppression dans Cosmos.

Après la réussite du stockage, l’API supprime les documents de génération, les documents de références exclusives et enfin le document racine du projet. Cosmos ne peut pas effectuer de transaction entre ces conteneurs ; l’ordre plaçant la racine en dernier préserve donc le marqueur de suppression comme point d’ancrage pour une nouvelle tentative après un échec partiel de base de données. Une réponse réussie signifie ainsi qu’aucun enregistrement de base de données ni blob attribuable ne subsiste. La suppression réversible des blobs est désactivée par le déploiement afin que les artefacts supprimés ne soient pas conservés pour récupération ; la gestion des versions du compte reste activée pour les écrasements normaux, et la suppression retire explicitement toutes les versions.

### Files, récupération et états

| File | Producteur | Consommateur |
| --- | --- | --- |
| `generation-jobs` | API | Tâche de planche. |
| `book-plan-jobs` | API | Tâche de plan de livre. |
| `comic-preparation-jobs` | API | Tâche de préparation textuelle de BD. |
| `panel-generation-started` | Tâche de planche | Liaison d’entrée Dapr de l’API. |
| `panel-generation-completed` | Tâche de planche | Liaison d’entrée Dapr de l’API. |

Chaque tâche reçoit un message Service Bus avec PeekLock. Le verrou de cinq minutes est renouvelé toutes les deux minutes pendant la génération. La réussite acquitte le message ; les livraisons interrompues ou en échec non géré sont abandonnées pour une nouvelle livraison immédiate, et la cinquième livraison en échec est déplacée vers la sous-file intégrée des messages non distribuables. La préparation de BD peut aussi acquitter le message après avoir enregistré un échec terminal ou un résultat inconnu. Bicep configure un délai d’expiration de réplique de six heures, aucune nouvelle tentative au niveau de la réplique, une interrogation toutes les 30 secondes et un maximum configurable d’exécutions simultanées par tâche. Chaque tâche monte en charge indépendamment.

Les quatre files exigent la détection des doublons. Les messages de tâches de l’API et les notifications de cases utilisent des ID de message stables dérivés du métier, réduisant les livraisons en double pendant une fenêtre de détection de dix minutes. L’acquittement et les vérifications de persistance existantes assurent toujours un traitement au moins une fois plutôt qu’exactement une fois.

Une nouvelle livraison de planche ignore les planches terminées ou annulées et réutilise les cases terminées dont les PNG existent ; les PNG manquants sont régénérés. La planification de livres ignore les plans terminés et les ID de requête obsolètes. Les deux workers s’arrêtent lorsque le projet porte un marqueur de suppression. Ces protections ne garantissent pas une exécution exactement une fois.

Les états de génération sont `Pending`, `Processing`, `Completed`, `Failed` et `Canceled` ; les états de case omettent `Canceled`. Il n’existe pas d’API d’annulation. Le registre d’exécution des BD ajoute des états distincts de politique/revue et une récupération bornée sans modifier ces états. Les étapes de texte et d’image des chapitres ont des états/erreurs séparés. L’annulation au premier plan réinitialise l’étape concernée à `Pending` lorsque son gestionnaire s’exécute ; une perte brutale du processus peut laisser un état `Processing` nécessitant une nouvelle tentative explicite.

L’état de traitement d’une planche est indépendant de la complétude de la sortie et n’implique aucune approbation éditoriale. Les réponses API de détail et de résumé ajoutent `Completeness` (`None`, `Partial`, `Complete`) et les nombres de cases terminées/en échec/total (`CompletedPanelCount`, `FailedPanelCount`, `PanelCount`), dérivés des cases enregistrées. Seules les cases terminées avec des références d’images enregistrées comptent comme sortie exploitable ; la planche composée peut contenir des emplacements réservés. Aucun état de revue éditoriale n’est déduit de ces champs. La sélection explicite d’un candidat dans le registre d’exécution est distincte et ne constitue pas une approbation de l’histoire entière.

Un champ de case persisté facultatif `Issue` distingue `ProviderThrottled`, `TechnicalFailure` et `ContentSafetyRejected`. Le worker enregistre la limitation de débit signalée à un point de contrôle avant l’attente de nouvelle tentative, sous son sémaphore de persistance existant, l’efface lors d’une nouvelle tentative/réussite/annulation et enregistre les classifications terminales avant les notifications. La génération d’images et la réécriture des prompts préservent toutes deux l’état du fournisseur pour le diagnostic. Les erreurs API sont des recommandations fixes rédigées par l’application, jamais les corps bruts du fournisseur ni les détails d’exception. Les anciens documents et workers peuvent omettre `Issue` ; les cases en échec reçoivent alors des recommandations techniques génériques. Les valeurs existantes des énumérations d’état restent inchangées, et les anciens documents `Completed` se chargent toujours.

Les notifications ne font que déclencher des lectures. L’interrogation périodique/la réouverture rétablit le diagnostic faisant autorité, même avec des notifications perdues, en double ou retardées (le Web ne s’appuie que sur l’interrogation). Les téléchargements des cases individuelles et de la planche composée restent indépendants du traitement/de la complétude ; un échec de téléchargement d’artefact ne modifie pas les compteurs enregistrés et n’empêche pas de charger les autres images.

La persistance Cosmos et la mise en file sont des opérations distinctes, et non une transaction/boîte d’envoi transactionnelle. Les échecs de mise en file des plans de livres et des planches tentent tous deux de persister `Failed` ; l’erreur de planche est `The generation could not be queued.` Une perte de processus ou l’échec d’écriture du point de contrôle d’échec peuvent toujours laisser un état périmé. Diagnostiquez le travail bloqué à l’aide à la fois des métadonnées durables et de la télémétrie des files/tâches.

Les nouvelles tentatives du fournisseur d’images sont distinctes des nouvelles livraisons Service Bus. Les illustrations de chapitres au premier plan et les images de cases en file propagent toutes deux les en-têtes de nouvelle tentative du fournisseur via leurs exceptions assainies vers le coordinateur partagé. Le délai de nouvelle tentative est le plus grand entre le recul exponentiel (base d’une seconde, plafonné par défaut à 30 secondes) et un délai fournisseur valide. Les en-têtes pris en charge, par ordre de priorité, sont `retry-after-ms`, `x-ms-retry-after-ms` et `Retry-After` (secondes ou date HTTP) ; HTTP `429` sans délai valide attend au moins une minute. Trois nouvelles tentatives sont autorisées par défaut, l’annulation interrompt l’attente et les rejets permanents ne sont pas retentés. L’épuisement des tentatives de case produit des erreurs/emplacements réservés au niveau de la case, et non une nouvelle livraison automatique d’une planche par ailleurs terminée.

### Télémétrie asynchrone

Utilisez le composant partagé `OperationTelemetry` aux frontières asynchrones importantes. Émettez un événement de début et un événement de fin autour de l’opération attendue, avec `OperationName`, `GenerationStage`, `DependencyType`, puis `Outcome` et `ElapsedMs` dans l’événement final. Ajoutez au contexte de journalisation les identifiants générés côté serveur `OperationId`, `GenerationId`, `ProjectId`, `ChapterId` et ceux de la case, selon le cas. Distinguez l’annulation par l’appelant, le délai dépassé, la planification d’une nouvelle tentative, l’échec terminal et le rejet par la politique de sûreté du contenu. `Acknowledged` signifie que Service Bus a acquitté le message, pas que toutes les cases ont réussi. `Attempt` identifie une tentative d’image ; `DeliveryCount` identifie une livraison Service Bus.

Un champ W3C `TraceParent` facultatif, dans les messages de planche, de commande de case, de plan de livre et de notification de case, relie les requêtes API aux activités des tâches et des rappels. Un contexte absent ou invalide n’invalide pas le message. L’API ne transmet pas ce champ dans la notification SignalR qu’elle relaie aux clients connectés. Utilisez `operation_Id` dans Application Insights pour suivre la trace, puis l’identifiant de génération ou d’opération pour le rapprocher de l’état persisté et des diagnostics d’étape.

Pour les appels IA, journalisez le fournisseur, le modèle et la seule autorité du point de terminaison. Relevez l’état HTTP, un identifiant de requête fournisseur validé, un code d’erreur sûr, les types d’exceptions et les traces de pile avant de persister un échec ou de répondre avec une erreur client sûre. Ne copiez pas les messages ou données d’exception, les identifiants d’utilisateur/propriétaire, les prompts, les sorties, les charges utiles d’images, les noms de blobs, les URL signées ou les corps de réponse du fournisseur dans la télémétrie. Attendez l’achèvement des tâches asynchrones ou observez-les explicitement (par exemple, le renouvellement du verrou Service Bus).

**Déploiement et accès :** reprovisionnez l’environnement avec `azd provision` pour ajouter le classeur partagé **Comics operations** ; `azd deploy` ne le provisionne pas seul. Ouvrez-le depuis les classeurs Application Insights ou via la sortie `AZURE_MONITOR_WORKBOOK_ID`. Le sélecteur de période permet de consulter les résultats, la latence, les échecs, les nouvelles tentatives, l’état des dépendances et fournisseurs, les requêtes API et les métriques d’exécution et de génération d’images. La lecture exige un accès au classeur et le droit d’interroger les données Application Insights. Le classeur n’accorde aucune de ces permissions et ne copie pas les données. Les frais habituels d’ingestion et de rétention de télémétrie s’appliquent.

## Identité et secrets

- Web obtient un jeton Entra pour l’étendue API générée.
- L’authentification Container Apps valide l’accès à l’API et l’audience.
- L’API/les tâches utilisent une identité managée affectée par l’utilisateur ; l’API utilise `DefaultAzureCredential`.
- SignalR App Server permet les connexions au hub de l’API ; SignalR REST API Owner permet les envois Dapr ciblés par utilisateur.
- L’accès Azure utilise RBAC, sans clés d’accès au stockage/à la base de données/aux modèles.
- La télémétrie et la configuration client propres au déploiement proviennent des sorties de l’environnement, et non de valeurs enregistrées dans le dépôt.

Ces contrôles ne constituent pas une certification pour la production. L’API a une configuration CORS applicative permissive ; les rappels Dapr sont des points de terminaison d’intégration de services, et non des opérations utilisateur. Il n’existe pas de limitation de débit par utilisateur, de modération complète ni de workflow planifié de conservation implémentés. Examinez l’entrée/l’authentification, l’accessibilité des rappels, CORS, la journalisation et les contrôles d’abus avant toute adaptation indépendante au-delà d’une formation utilisant des ressources jetables.

## Interfaces HTTP

Les chemins sont relatifs à l’origine de l’API ; les ID sont émis par le serveur. Les opérations utilisateur sur les ressources stockées résolvent le propriétaire authentifié. Chaque route listée ici reste implémentée. Depuis #147, le client Web n’appelle que les routes de la bibliothèque, des projets, de lecture du scénario/storyboard enregistrés, de relecture du scénario, de lecture du plan de livre, des planches, du lettrage, de l’EPUB, des références, de l’assistant Studio et de la voix ; les autres routes (sauvegardes de scénario/storyboard, propositions, éditorial, rythme, approbation, continuité, bible visuelle, soumissions guidées/libres, génération de plan/prose/image de livre) servent les adaptateurs déterministes du Studio, les tâches, les exports, les tests et les autres clients de l’API.

| Interface | Opérations et comportement |
| --- | --- |
| `/api/projects` | `POST` crée (`201`) ; `GET` liste les projets du propriétaire. |
| `/api/projects/{projectId}` | `GET` lit ; `PUT` met à jour les métadonnées ; `DELETE` supprime définitivement les données et artefacts du propriétaire. |
| `/api/projects/{projectId}/comic-script` | `GET` lit (`204` si absent) ; `PUT` contrôlé par révision enregistre le scénario sans mettre de travail en file. |
| `/api/projects/{projectId}/assistant/generation-proposals` | Le `GET` propriétaire restaure propositions/états en lecture seule ; `POST` crée une proposition Paid, jamais une génération. |
| `/api/projects/{projectId}/assistant/changes/{id}/{confirm-generation,advance-generation}` | Le `POST` auteur confirme une fois ou continue la prochaine case jamais réservée du travail autorisé. Entrées périmées bloquées ; aucune opération incertaine renvoyée. |
| `/api/projects/{projectId}/comic-script/proposals` | `POST` renvoie des propositions structurées au premier plan sans enregistrer de scénario ni générer d’images. |
| `/api/projects/{projectId}/comic-preparation` | [Contrat de préparation en arrière-plan](#préparation-de-bd-en-arrière-plan) : `GET` lit le statut Creator/Review/Kickoff ; des sous-routes POST démarrent/remettent les étapes en file ou appliquent atomiquement Kickoff sans approbation/images. |
| `/api/projects/{projectId}/comic-script/review` | `GET` lit les conseils courants (`204` si absents) ; un `POST` explicite crée/réutilise les conseils de la révision enregistrée. |
| `/api/projects/{projectId}/comic-script/review/{reviewId}/findings/{findingId}/decision` | `PUT` enregistre une décision explicite d’acceptation/refus, pas une modification du scénario. |
| `/api/projects/{projectId}/comic-script/editorial` | `POST /proposals`, `/preview`, `/apply`, `/undo` et `GET /continuity` proposent des actions ciblées, une comparaison déterministe, une modification conditionnelle, une annulation et des alertes par scène. |
| `/api/projects/{projectId}/characters` | `GET` liste ; `POST` crée ; `/{characterId}` prend en charge `GET`, `PUT`, `DELETE`. |
| `/api/projects/{projectId}/characters/{characterId}/references` | `POST` multipart téléverse des PNG/JPEG ; `GET` sur `/{referenceId}/content` diffuse une référence. |
| `/api/projects/{projectId}/comic-storyboard` | `GET` lit (`204` sans scénario) ; `PUT` enregistre le brouillon avec contrôle de révision. |
| `/api/projects/{projectId}/comic-script/editorial/pacing` | `GET` par le propriétaire construit trois variantes en lecture seule pour les révisions enregistrées demandées. |
| `/api/projects/{projectId}/comic-script/editorial/pacing/{apply,undo}` | `POST` par le propriétaire enregistre sous condition une correspondance prévisualisée ou rétablit la précédente, sans approuver ni mettre de travail en file. |
| `/api/projects/{projectId}/comic-storyboard/approval` | `POST` par le propriétaire approuve une paire de révisions sauvegardées sans modèle ni mise en file. |
| `/api/projects/{projectId}/comic-continuity` et `/decision` | Le `GET` du propriétaire lit les faits et les alertes courantes (`204` sans scénario) ; le `PUT` contrôlé par révision enregistre les faits ou, sur `/decision`, ajoute ou retire une explication explicite. |
| `/api/projects/{projectId}/visual-bible` | Le propriétaire lit (`GET`) et enregistre (`PUT`) les consignes et les liens aux images du projet avec contrôle de révision, sans appel de modèle ni mise en file. |
| `/api/projects/{projectId}/guided-boards` | `POST` consomme l’approbation exacte, fige les entrées guidées avec les entrées de bible sélectionnées et met en file (`201`) ; une révision obsolète ou une approbation déjà utilisée renvoie `409`. |
| `/api/projects/{projectId}/boards` | `GET` liste toutes les planches ; `POST` persiste et met en file les entrées libres sans approbation du storyboard (`201`). |
| `/api/projects/{projectId}/boards/{boardId}/lettering` | `GET` lit les données de placement, la disponibilité de l’importation et le calque facultatif ; `PUT` enregistre uniquement le calque, de manière conditionnelle (`400` invalide, `409` conflit). |
| `/api/generations/scaffold` | `POST` crée une ébauche au premier plan. |
| `/api/generations` | `GET` liste ; le `POST` historique de génération libre crée un projet et met une planche en file (`200`). |
| `/api/generations/{generationId}` | `GET` lit l’état ; `/board` et `/panels/{panelNumber}` diffusent les PNG disponibles. Le PNG de planche versionné peut intégrer le lettrage ; `X-Lettering-Warnings` liste les paires numéro d’ordre du bloc et code d’avertissement. |
| `/api/generations/{generationId}/references/{referenceId}/content` | `GET` diffuse une référence d’instantané conservée sous le propriétaire authentifié ; les anciennes sélections/sélections absentes renvoient `404`. |
| `/api/references` | Ancien `POST` multipart/génération libre ; `GET` sur `/{referenceId}/content`. |
| `/api/projects/{projectId}/book/plan` | `GET` lit ; `PUT` enregistre les modifications de chapitres/le texte. |
| `/api/projects/{projectId}/book/plan/generate` | `POST` met la planification en file (`202`) ; interroger la route du plan. |
| `/api/projects/{projectId}/book/chapters/{chapterId}/prose/generate` | `POST` exécute la génération de texte au premier plan. |
| `/api/projects/{projectId}/book/chapters/{chapterId}/image/generate` | `POST` exécute l’illustration au premier plan ; les échecs fournisseur renvoient `502` ; `GET` sur la route sœur `/image` la diffuse. |
| `/hubs/notifications` | Négociation/connexion SignalR authentifiée ; le client Web n’a aucun abonné depuis #147. |

Une entrée invalide renvoie normalement des détails de problème `400`, une identité absente `401` et des enregistrements absents pour le propriétaire `404`. Un échec du fournisseur d’image de chapitre est persisté comme `ImageStatus=Failed`, journalisé sans prompt ni corps du fournisseur et renvoyé comme détails de problème assainis `502`. Inspectez l’état et l’erreur de l’étape pour les résultats de texte au premier plan. Les rappels Dapr internes utilisent `/panel-generation-started` et `/panel-generation-completed`, et non les API de soumission du navigateur.

## Configuration et dépendances

Bicep injecte les variables d’environnement backend ; les doubles traits de soulignement correspondent aux sections de configuration .NET.

| Configuration | Rôle |
| --- | --- |
| `AZURE_CLIENT_ID` | Sélection de l’identité managée affectée par l’utilisateur. |
| `Foundry__Endpoint`, `Foundry__PromptModel`, `Foundry__ImageModel`, `Foundry__ImageSize` | Point de terminaison, déploiements, taille des images carrées (`1024`). |
| `Foundry__PromptModelVersion`, `Foundry__ImageModelVersion` | Libellés facultatifs de version de modèle vérifiée capturés à la soumission d’une BD ; une valeur non définie signifie inconnue, et non déduite d’un nom de déploiement. Ces libellés ne figent ni ne remplacent les déploiements du fournisseur. |
| `Foundry__MaxParallelImages` | Concurrence des images par lot (1 à 16, par défaut 3) ; Bicep établit la correspondance avec `IMAGE_GENERATION_MAX_PARALLELISM`. |
| `Foundry__ImageRetryCount`, `Foundry__ImageRetryBaseDelayMilliseconds` | Nouvelles tentatives d’images (0 à 10, par défaut 3) et base du recul exponentiel (1 à 30 000 ms, par défaut 1 000). Les délais fournisseur peuvent dépasser le plafond exponentiel de 30 secondes. |
| `CosmosDb__Endpoint`, `CosmosDb__DatabaseName` | Point de terminaison Cosmos et base de données `core`. |
| `StorageAccount__BlobsEndpoint` | Point de terminaison du plan de données Blob Storage. |
| `ServiceBus__FullyQualifiedNamespace` | Nom d’hôte obligatoire de l’espace de noms Service Bus utilisé avec l’identité managée ; aucun espace de noms de repli enregistré dans le dépôt. |
| `ServiceBus__JobsQueueName` | File de planches dans l’API ; file de déclenchement propre à la tâche dans les workers. |
| `ServiceBus__BookPlanJobsQueueName` | File dédiée aux plans dans l’API. |
| `ServiceBus__ComicPreparationQueueName` | File dédiée à la préparation de BD dans l’API. |
| `ServiceBus__ComicPreparationWorker` | Sélectionne le mode de préparation de BD pour la tâche textuelle dédiée. |
| `SignalR__ConnectionString` | Configuration de point de terminaison fondée sur l’identité (`AuthType=azure.msi`), et non un secret de clé d’accès. L’API analyse le point de terminaison et fournit explicitement au SDK son objet d’authentification Azure Identity. |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Télémétrie propre à l’environnement. |
| Web `ApiBaseUrl`, `AzureAd` | Origine API générée, autorité/client Entra et étendue de jeton. |

Le hook frontend exige `SERVICE_API_URI`, `AZURE_TENANT_ID`, `AZURE_ENTRA_CLIENT_ID` et `AZURE_ENTRA_API_SCOPE`. Les identifiants clients sont une configuration publique, et non des informations d’identification secrètes, mais les valeurs générées ne doivent pas être enregistrées dans le dépôt. Gardez les appsettings du dépôt neutres.

Les complétions de conversation conservent le point de terminaison du compte configuré sous `/openai/v1/` avec l’étendue de jeton Azure AI. La génération d’images à partir du texte seul normalise un hôte de compte finissant par `.cognitiveservices.azure.com` en `.services.ai.azure.com`, envoie `model`, `prompt`, `width` et `height` à `/mai/v1/images/generations` et demande l’étendue `https://cognitiveservices.azure.com/.default`. L’image de réponse est décodée depuis `data[].b64_json`.

Tous les projets ciblent .NET 10. Les principales intégrations comprennent Agent Framework/OpenAI, Azure Identity/Storage/Service Bus, EF Core Cosmos, Azure Monitor OpenTelemetry, Dapr/SignalR, SkiaSharp et Radzen. Les versions exactes sont définies par les références de paquets des projets ; la licence MIT ne modifie pas les licences des dépendances.

### Exécution de la composition d’images

L’API et le worker de planches partagent un moteur de rendu SkiaSharp pour les références PNG/JPEG et les planches PNG. Les vignettes de référence ajustent et centrent l’image sans la déformer. Chaque emplacement de planche est rempli par un recadrage centré. Les dimensions des emplacements, les gouttières, l’ordre des cases et les emplacements réservés aux cases manquantes sont inchangés. Le rééchantillonnage et les contours des glyphes peuvent différer. Le worker décode les artefacts des commandes avant de les accepter. L’export EPUB lit toujours l’en-tête PNG directement pour définir la zone d’affichage de la page de BD.

Conservez la même version pour le paquet managé SkiaSharp et son paquet `NativeAssets.Linux.NoDependencies`. L’API Alpine utilise le binaire natif musl ; le worker de planches Debian utilise le binaire glibc. Les deux publient les mêmes fichiers de police [DejaVu Sans 2.37](https://github.com/dejavu-fonts/dejavu-fonts/releases/tag/version_2_37), en normal et en gras, avec leur [licence de redistribution](../src/MaiImageGenerator.Shared/Imaging/Fonts/LICENSE.txt). Le moteur de rendu ouvre précisément ces fichiers : il ne dépend donc ni de Fontconfig ni d’une police installée sur l’hôte. La police choisie détermine les glyphes Unicode disponibles. Validez toute modification des paquets natifs en composant des images dans les deux images conteneur d’exécution, pas seulement en compilant sur l’hôte.

## Modèles Foundry

| Déploiement | Version | SKU | Capacité |
| --- | --- | --- | ---: |
| `MAI-Thinking-1` | `2026-06-01` | `GlobalStandard` | 500 |
| `MAI-Image-2.7` (préversion) | `2026-11-02` | `GlobalStandard` | 2 |

Bicep transmet le nom du déploiement d’image Foundry à l’API et aux tâches de génération. Les instantanés des planches existantes conservent leur nom de déploiement d’origine ; consultez les [instructions de redéploiement](deployment.fr.md#redéployer).

Bicep sélectionne les mises à niveau `OnceNewDefaultVersionAvailable` et la politique RAI `GuardrailNoLimits`. Ce sont des paramètres d’exemple, et non des garanties de sécurité. Inspectez la politique réelle, la disponibilité des modèles et les quotas avant de créer un environnement ; les valeurs par défaut et le comportement peuvent changer.

## Responsabilité de l’infrastructure

[`infra/main.bicep`](../infra/main.bicep) est le graphe faisant autorité ; [`infra/main.bicepparam`](../infra/main.bicepparam) établit la correspondance des paramètres d’environnement ; [`azure.yaml`](../azure.yaml) prend en charge l’empaquetage des services/les hooks. Le hook preprovision détecte les ressources immuables d’hôte de capacités ; le hook prepackage web génère la configuration et publie Blazor. Ne contournez pas ces hooks et ne créez pas manuellement de ressources gérées par le graphe.

## Développement et validation

Consultez le [développement des agents](agent-development.fr.md) pour les rôles GitHub Copilot, les instructions à portée limitée, la configuration et l’administration des vérifications obligatoires. Le workflow de validation sans informations d’identification compile/teste la solution, compile le graphe Bicep actif et vérifie les liens Markdown locaux avant que la tâche de déploiement Azure puisse s’exécuter.

| Répertoire | Responsabilité |
| --- | --- |
| [`MaiImageGenerator.Web`](../src/MaiImageGenerator.Web) | Interface Studio et bibliothèque, authentification, client API, état conservé de l’éditeur de lettrage. |
| [`MaiImageGenerator.Api`](../src/MaiImageGenerator.Api) | HTTP, validation, persistance, files, étapes des livres au premier plan. |
| [`MaiImageGenerator.Jobs.BoardGeneration`](../src/MaiImageGenerator.Jobs.BoardGeneration) | Cases, prompts, composition, nouvelles tentatives, notifications. |
| [`MaiImageGenerator.Jobs.BookPlanGeneration`](../src/MaiImageGenerator.Jobs.BookPlanGeneration) | Planification durable et normalisation des réponses. |
| [`MaiImageGenerator.Shared`](../src/MaiImageGenerator.Shared) | Données/configuration, contexte Cosmos, messages interprocessus. |

Depuis la racine du dépôt :

```powershell
dotnet restore .\src\MaiImageGenerator.slnx
dotnet build .\src\MaiImageGenerator.slnx
az bicep build --file .\infra\main.bicep --stdout > $null
azd show --output json
```

Deux projets xUnit/VSTest sont inclus dans la solution : [`src/MaiImageGenerator.Tests`](../src/MaiImageGenerator.Tests) couvre la coordination partagée de génération, les en-têtes de nouvelle tentative et les baux de génération d’images ; [`tests/MaiImageGenerator.Tests`](../tests/MaiImageGenerator.Tests) couvre les workflows API/données, la capture des traces et le rendu de l’interface. Pour des vérifications de non-régression ciblées :

```powershell
dotnet test .\src\MaiImageGenerator.Tests\MaiImageGenerator.Tests.csproj --filter "FullyQualifiedName~ImageGenerationCoordinatorTests|FullyQualifiedName~ImageGenerationRetryTests"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~StudioRenderingTests|FullyQualifiedName~LegacyRoutesTests|FullyQualifiedName~LegacyProjectShapeTests|FullyQualifiedName~ImageGeneration_PreservesProviderRetryAfter"
```

La tâche de compilation/tests Validate exécute aussi les [vérifications du cycle audio de narration](../src/MaiImageGenerator.Web/Verification/narration.lifecycle.test.cjs), sans informations d'identification. Avec Node.js disponible, exécutez :

```powershell
node --test .\src\MaiImageGenerator.Web\Verification\narration.lifecycle.test.cjs
```

Ces vérifications exécutent le script classique de production avec un média natif simulé ; elles ne remplacent pas les contrôles réels de navigateur ou lecteur d'écran. Node.js est un outil de validation, pas une dépendance d'exécution de l'application.

Les tests de rendu du Studio exercent le véritable balisage Razor avec des réponses API simulées et des formes persistées synthétiques. Les tests des routes héritées et des formes de projets anciens couvrent les redirections et les projets au format ancien. Aucun d’eux n’exerce les gestionnaires Blazor interactifs ni les boîtes de dialogue, l’authentification Entra réelle, les appels réels aux médias ou aux modèles, les lecteurs d’écran, VoiceOver/iOS, le zoom à 200 % ou la revue en contraste élevé, et ils ne prouvent aucune livraison de notification (le Web n’a plus de client SignalR). Il n’existe ni configuration locale complète d’émulation des services Azure ni suite automatisée de bout en bout en conditions réelles. Une compilation ne valide pas les quotas réels, le DNS privé, les autorisations Entra ni la génération. Utilisez les [vérifications de bon fonctionnement du déploiement](deployment.fr.md#5-vérifier) dans un environnement de formation autorisé. Ne déployez ni ne supprimez de ressources uniquement pour valider la documentation.
