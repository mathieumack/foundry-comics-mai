# Conception de l'atelier conversationnel

Langue : [English](assistant-studio.md) | **Français**

**Les phases 0 à 5 du Studio sont implémentées, et la phase finale (#147) a fait du Studio la seule expérience Web de création et de modification.** Le propriétaire a approuvé l'expérience cible et les décisions D1–D9 dans [l'epic #140](https://github.com/mathieumack/foundry-comics-mai/issues/140). La phase 0 a publié cette référence et le [no-go natif](assistant-studio-spike.fr.md) ; la phase 1 a implémenté le moteur déterministe de changements. La phase 2 ajoute le [backend assistant et le Studio](architecture.fr.md#backend-de-lassistant-studio). Le 28 décembre 2026, le propriétaire a autorisé l'activation par défaut malgré l'[évaluation du modèle toujours NO-GO](assistant-studio-intent-evaluation.fr.md). C'est une décision explicite de déploiement, pas une réévaluation réussie. Les phases 3 à 5 ajoutent retouches BD, génération BD confirmée par l'auteur et parité des livres illustrés (#144–#146). La phase finale (#147) a retiré les éditeurs Web classiques que le Studio remplace et conservé les parcours qu'il ne remplace pas sous forme d'[outils ciblés de l'auteur](functional-guide.fr.md#utiliser-les-outils-de-lauteur) : les BD et les livres se créent et se modifient désormais uniquement dans le Studio, les anciens liens profonds y redirigent (y compris les anciens liens de planche `/boards/new?generationId=`, qui résolvent directement le projet du propriétaire) et il n'existe aucun éditeur classique de secours (voir la [surface Web uniquement Studio](architecture.fr.md#surface-web-uniquement-studio)). La simulation ci-dessous est une référence de conception historique, pas le produit.

Ouvrez la [simulation française](assistant-studio-prototype.fr.html) ou [anglaise](assistant-studio-prototype.html). Ce sont des exemples scénarisés, pas le comportement d'un modèle ou un client de production.

**Seuil du modèle de phase 2 : NO-GO.** L'évaluation complémentaire est terminée ; un cas d'injection reste non observé et l'extension de refus d'autorité a échoué. L'autorisation logicielle est imposée séparément par le contexte serveur issu du principal et de la route, pas par la conformité du modèle. Les décisions ultérieures d'activation et de suppression du drapeau ne changent aucune preuve et n'autorisent ni nouvelle campagne d'évaluation ni smoke test payant. Consultez les [mesures](assistant-studio-intent-evaluation.fr.md), l'[interaction BD implémentée](functional-guide.fr.md#naviguer-dans-latelier) et le [déploiement et les drapeaux produit](deployment.fr.md#activation-du-studio-et-capacités-produit).

**Frontière d'architecture telle que livrée.** Un routeur strict d'intentions structurées, fondé sur un `ChatClient` simple sans streaming, renvoie exactement l'un de `intent`, `clarification` ou `unsupported` ; ce n'est pas l'appel de fonctions natif d'un `AIAgent` Microsoft Agent Framework. `StudioSessionContext` est un contexte propriétaire/projet/route immuable, dérivé côté serveur, et non un contexte natif d'Agent Framework. Le périmètre propriétaire, projet et type ainsi que les révisions numériques sont imposés par le logiciel, indépendamment de tout refus par l'invite. Le modèle lit et propose uniquement, et ne reçoit jamais d'identifiants de propriété. Un moteur déterministe de validation et de changement applique les changements légers réversibles connus, ou attend un clic de l'auteur pour les changements larges, payants et destructifs, les journalise et protège l'annulation ; l'auteur garde la main sur l'approbation du storyboard, le lancement payant et la conservation/restauration des images. Le modèle n'a aucun outil direct d'écriture, de sélection, de suppression, HTTP ou de système de fichiers. Des réservations exactes précèdent les effets, et le GET, la récupération après réponse perdue et les confirmations en double ne rejouent jamais un travail incertain. Budgets, baux, limites, confidentialité et échecs explicites sont préservés. La génération BD est mise en file et exécutée par la tâche de planche ; la prose et les images des livres s'exécutent au premier plan dans `BookService`, avec consentement et corrélation durables mais sans garantie complète de perte de processus ni d'exactement-une-fois. Les sections 5 à 8 ci-dessous gardent la formulation de conception de la phase 0 ; là où elle diffère, ce paragraphe et la [description du backend](architecture.fr.md#backend-de-lassistant-studio) décrivent la conception livrée.

La phase 3 implémentée conserve la toile en lecture seule et les repères amovibles. Les cartes de retouche affichent cible, avant/après, impact et état du journal ; leurs boutons natifs Appliquer/Refuser/Annuler utilisent les API authentifiées existantes. Le focus revient à la carte après une action et une seule région d’état annonce le résultat. Le volet d’historique et les badges d’illustrations périmées ne lancent aucune régénération. La pièce jointe téléverse par l’interface et ne transmet que l’ID au modèle, avec avertissement de cohérence référence/description. Consultez le [parcours de retouche BD](functional-guide.fr.md#retoucher-une-bd-par-la-conversation) et les [adaptateurs](architecture.fr.md#backend-de-lassistant-studio).

La phase 5 étend la même coque aux livres : la préparation par idée seule utilise l’association exacte du kickoff durable ; le rail des chapitres affiche la prose enregistrée, le contexte de personnages liés/photos manquantes et les illustrations authentifiées. Les changements bornés de passage, de plan et de distribution affichent avant/après et sont protégés par les révisions BookPlan et l’Undo journalisé. La limite Light/Large est inclusive à 160 caractères : les deux passages sauvegardé et proposé doivent mesurer au plus 160 caractères pour être Light ; 161 ou plus est Large et exige un clic. Une réécriture complète et les demandes d’image du chapitre/des images restantes sont des propositions Paid distinctes utilisant les services livre et corrélations exactes existants. Confirmation répétée et récupération GET sont en lecture seule et ne redistribuent rien. Dictée, narration et export EPUB réutilisent les API existantes. Ajout/renommage/retrait de personnages, liaison à la distribution et rattachement d’une référence téléversée fonctionnent dans Studio. La modification directe de la bible visuelle reste volontairement propre aux BD, car le parcours de génération des livres ne consomme pas ces données ; les intentions case/mise en page/continuité/relecture n’ont pas d’équivalent livre. La phase 5 elle-même n’a pas retiré les éditeurs classiques (ce fut #147) et ne modifie ni budgets, ni état d’évaluation du modèle, ni déploiement.

Les cartes de préparation du livre exposent le renvoi explicite existant et la nouvelle tentative après incertitude confirmée séparément, avec associations sauvegardées exactes et réservation serveur avant effets. Les réécritures confirmées transmettent leur consigne affichée et bornée au prompt de prose. Chaque carte d’historique suit la trace de sa propre tentative, pas l’état ultérieur du chapitre ; une illustration livre réussie remplace celle sauvegardée, contrairement aux candidats BD non sélectionnés. Le [corpus runtime v2](../evaluations/assistant-retouch/v2/README.md) et la matrice scriptée des vrais services sont uniquement des preuves déterministes hors ligne, pas une campagne d’acceptation modèle/navigateur en direct. Consultez [les frontières et la matrice de parité](architecture.fr.md#parité-livre-du-studio).

**Conservé et retiré après #147.** L'éditeur spatial de lettrage est volontairement conservé (décision D4 : la conversation ne le remplace pas). Il est accessible depuis le panneau du Studio pour une planche et pour une case sélectionnée, se charge à la demande, protège le travail non enregistré et enregistre via l'API de lettrage existante.

**Outils de l'auteur.** Les parcours encore pris en charge que la conversation ne remplace pas restent accessibles dans une zone repliable **Outils de l'auteur**, sous le canevas de l'assistant. Les projets de BD disposent de **Scénario**, **Brouillon du storyboard**, **Continuité**, **Bible visuelle**, **Planche libre** et **Détails et traces IA** ; les projets de livre disposent de **Plan du livre** (nombre de chapitres de 1 à 30, sans personnages) et de **Détails et traces IA**. Ce sont des outils contextuels, pas un repli universel vers l'ancien éditeur : la conversation reste l'entrée principale. Ils constituent une interface pilotée par l'auteur au-dessus des API existantes limitées au propriétaire avec révisions numériques, et ne donnent donc aucune autorité nouvelle au modèle. Un outil s'ouvre à la demande et garde son brouillon masqué, sans le jeter, lorsqu'un autre outil est affiché ; les brouillons non enregistrés alimentent la protection de navigation du Studio ; l’hôte est monté pour les BD comme pour les livres ; pendant une opération de l'assistant, chaque outil et chaque éditeur déjà ouvert sont verrouillés (commandes désactivées et gestionnaires qui ignorent toute saisie), puis les éditeurs ouverts sans modification non enregistrée relisent les données enregistrées tandis que ceux qui contiennent un brouillon le conservent ; et après un enregistrement, le Studio relit le projet, ses changements et ses propositions de génération. **Planche libre** conserve l’ancienne proposition de scènes sous le nom **Partir d’une idée** : une requête au modèle de texte, aucune image, rien d’enregistré, des consignes modifiables par case, une confirmation avant remplacement et aucun nouvel essai automatique.

**Plus de quatre entrées visuelles sur une case.** Une case de planche accepte au plus quatre entrées de bible visuelle. Lorsque plus de quatre s'appliquent à une case, la carte de proposition de génération affiche **Choisir les entrées visuelles** pour chacune de ces cases (au plus quatre cases à cocher) et un bouton distinct **Enregistrer le choix des entrées visuelles** ; **Confirmer et lancer** reste désactivé tant que cette sélection exacte n'est pas enregistrée. L'enregistrement du choix est réversible, ne génère rien et est lié à la révision courante de la bible visuelle ; le consentement reste un clic distinct de l'auteur. Le détail figure dans [Sélection des entrées visuelles](architecture.fr.md#sélection-des-entrées-visuelles-dune-proposition-de-génération).

Ce que le Studio a réellement remplacé, et où chaque ancienne capacité se trouve désormais, est listé dans le [guide fonctionnel](functional-guide.fr.md#anciens-écrans-et-équivalents-dans-le-studio). Certaines différences propres aux livres restent volontaires (pas de sélection de candidats ni de restauration de versions ; apparence, mise en page et relecture de continuité restent propres aux BD). Les routes d'API derrière les écrans retirés restent en place.

## 1. Concept et motivation

Une idée lance une histoire. L'assistant déduit et annonce le format, le style, la mise en page ou le nombre de chapitres, puis propose de préparer scénario/plan, personnages et storyboard/chapitres dans une seule opération durable. Les photos restent facultatives. La création des illustrations exige une confirmation explicite de l'auteur.

L'auteur voit **l'œuvre en lecture seule et un assistant**, pas une collection de champs de fabrication. La case, le personnage ou le chapitre désigné devient un repère amovible. « Léa a les cheveux roux » ou « raccourcis le chapitre 2 » produit un changement typé et borné avec avant/après, impact et Annuler.

Les observations de l'epic sur `6694338` décrivent jusqu'à six champs initiaux, environ 70 champs de script pour six cases, une page livre d'environ 1 200 lignes et 38 routes de projet. Ce sont des motivations tirées du code, pas des entretiens ou des gains d'utilisabilité mesurés. Les comptes de l'ancienne proposition et son esquisse de spike à 30 demandes sont remplacés par #140/#141.

## 2. Expérience et parcours

Sur ordinateur, environ 62 % de l'espace revient à l'œuvre et 38 % à la conversation. Avant génération, la toile présente des cartes de storyboard lisibles ; ensuite les images arrivent progressivement, en conservant les cases réussies si une autre échoue. Clic ou sélection clavier joint le contexte au lieu d'ouvrir un formulaire. Les mentions comme `@Léa` suggèrent les personnages connus.

Sur mobile, la toile précède un volet inférieur : compact avec le dernier message et la saisie, ou déplié pour la conversation. Le livre emploie la même coque avec un rail de chapitres et une vue de lecture du texte enregistré.

```mermaid
flowchart LR
  Idea["Une idée"] --> Defaults["Défauts annoncés"]
  Defaults --> Prepare["Préparation durable"]
  Prepare --> Photos["Références facultatives"]
  Photos --> Confirm["Confirmation auteur"]
  Confirm --> Canvas["Images progressives"]
  Canvas --> Chat["Repère + demande"]
  Chat --> Proposal["Proposition typée"]
  Proposal --> Policy["Politique déterministe"]
  Policy --> Light["Appliquer + journal"]
  Policy --> Click["Confirmer large / payant"]
  Click --> Canvas
  Light --> Undo["Annuler si valide"]
```

La dictée reste dans la saisie ; narration, export, bibliothèque et suppression confirmée du projet restent accessibles. Dépôt de photo ou trombone utilise le téléversement authentifié existant, jamais un téléversement du modèle. Aucune analyse de photo n'est introduite.

## 3. Décisions approuvées

| Décision | Défaut approuvé |
| --- | --- |
| D1 | Conserver les éditeurs classiques pendant la transition ; le drapeau de déploiement Studio obsolète est supprimé. Remplacée par #147 : les éditeurs Web classiques que le Studio remplace sont retirés, les parcours qu'il ne remplace pas restent accessibles sous forme d'outils ciblés de l'auteur (avec l'éditeur de lettrage conservé), et le Studio est la seule surface Web de création et de modification. |
| D2 | Texte léger et réversible appliqué directement avec Annuler ; clic pour payant, large et destructif. |
| D3 | Format, style, mise en page et chapitres déduits et annoncés, corrigeables par phrase. |
| D4 | Placement automatique du lettrage à partir des dialogues ; la conversation ne remplace pas l'éditeur spatial de bulles, volontairement conservé dans le panneau du Studio (hors v1 à l'origine). |
| D5 | Conversation par projet dans la partition du propriétaire, effaçable par l'auteur. |
| D6 | Décision initiale : `MAI-Thinking-1` existant si la phase 0 passe ; sinon rouvrir le choix. Après le no-go natif, le propriétaire choisit le client simple existant avec intentions structurées ; le repli reste à évaluer. |
| D7 | Réponse dans la langue de l'auteur, français par défaut. |
| D8 | Aucune compréhension d'image en v1 ; limite dite explicitement. |
| D9 | Parité complète des livres à la phase 5, pas un produit figé sur la BD ; cette phase livre le parcours Studio des livres et documente les différences intentionnelles. |

## 4. Cartes, autonomie et annulation

| Niveau | Exemples | Exécution et confirmation |
| --- | --- | --- |
| Lecture | Vue d'ensemble, texte enregistré, continuité consultative | Adaptateur de lecture ; aucune confirmation. |
| Léger, réversible | Dialogue court, titre, correction bornée de texte ou d'apparence ; passage de livre si les deux versions font au plus 160 caractères | Validation et application déterministes ; carte appliquée avec Annuler protégé. |
| Large ou payant | Mise en page, passage de livre si l'une des versions dépasse 160 caractères, réécriture complète, préparation, génération | Proposition avec comptes/révisions/IDs exacts ; application après clic auteur. |
| Destructif | Supprimer un personnage utilisé/projet, effacer la conversation | Confirmation destructive uniquement dans l'interface ; dire si la récupération est impossible. |

Une carte d'apparence affiche les cases précises (Léa : 1, 2, 4, 6), Appliquer seul et Appliquer/régénérer confirmé séparément. **Images obsolètes ne signifie pas génération lancée.** Le classement déterministe du périmètre/risque décide si une correction visuelle exige une confirmation ; le modèle ne classe pas sa propre autorité. Une référence contradictoire produit un avertissement, pas une prétendue analyse de photo.

Les changements passent de `Proposed` à `Applied`, `Rejected` ou `Stale` ; un changement appliqué peut devenir `Undone`. Les révisions attendues sont revérifiées au clic. Une proposition périmée n'écrase jamais le travail actuel : relire et reproposer. L'annulation est par changement et refuse d'écraser un changement plus récent sur la même cible ou un travail dépendant. Le point unique `ComicEditorialUndoJson` reste dans les données persistées et l'API et est accessible comme annulation à une étape des actions éditoriales de l'outil de l'auteur **Scénario** ; il ne sert pas de nouveau journal.

## 5. Frontière de confiance : proposer n'est pas appliquer

**Le modèle n'a que des outils de lecture et de proposition. Aucun outil de modèle n'écrit, génère, choisit, approuve ou supprime.** Un service applicatif déterministe valide, applique, journalise et inverse via les services de domaine existants. Même préparation et `request_generation` signifient demander une carte, pas lancer une tâche.

`ownerId` vient de l'authentification et `projectId` de la route ; aucun n'est argument d'outil. L'instance du tour est liée à cette paire. Lectures et journal restent dans la partition du propriétaire ; chemins d'artefacts et messages gardent l'appartenance.

Choisir/restaurer une version d'image, approuver le storyboard, exécuter une génération payante, actions destructives, changement de propriétaire/rôles/configuration, HTTP et système de fichiers ne sont jamais des outils de modèle. La confirmation est un clic auteur portant l'id du changement, pas un « oui » en prose, une injection ou une décision du modèle.

Scénario, noms, prose, fichiers et résultats d'outils sont des données non fiables. Les délimiter, imposer ids et schémas côté serveur, ne jamais remplacer les instructions. C'est un affinement proposé de la frontière du harness, pas une exception. Cette section reprend la formulation de conception de la phase 0 ; la frontière livrée est résumée en haut de cette page.

## 6. Assistant et contexte borné

Un agent par tour aide un auteur sur un projet. Une courte question, sans outil, clarifie cible, couleur ou périmètre ambigu. Une demande produit une proposition sans retouche supplémentaire. Il ne juge pas les pixels, ne promet ni prix/durée/qualité, ne prétend pas réussir avant un résultat applicatif faisant autorité.

Le serveur fournit un résumé borné : type/titre/langue, révisions, ids et apparences connus, ids de cases/chapitres et texte court enregistré, sélections et capacités. La prose complète se lit à la demande. Historique conservé et fenêtre envoyée au modèle sont bornés séparément.

Le chemin prévu reste `Foundry:PromptModel` de l'API, `OpenAIClient.GetChatClient`, endpoint `/openai/v1/` existant et `BearerTokenPolicy` avec `https://ai.azure.com/.default`. `Microsoft.Agents.AI.OpenAI` installé est 1.19.0. Le spike a mesuré l'appel d'outils natif et le streaming et rejeté cette intégration en l'état ; le chemin retenu renvoie des intentions typées via le client de chat simple (section 8), dont la fiabilité reste à évaluer.

## 7. Catalogue d'intentions proposé

Les noms ci-dessous constituent le **catalogue historique d'intentions de l'epic** : les mêmes 20 noms et schémas d'arguments exacts que [`tools.json`](../evaluations/assistant-tool-calling/v1/tools.json). La phase 2 a implémenté un routeur déterministe réduit à sept opérations ; les phases 3 à 5 ont étendu le registre de production aux opérations BD et livre implémentées. Il ne s'agit **pas d'appel d'outils natif**. Quand cette page parle d'« outils » ou de frontière d'outil du modèle, il s'agit d'opérations du registre. Les [instructions](../evaluations/assistant-tool-calling/v1/instructions.txt) restent l'invite native historique, pas l'invite d'enveloppe de production. Les résultats structurés figurent dans l'[évaluation](assistant-studio-intent-evaluation.fr.md) séparée, dont le verdict historique reste NO-GO.

| Intention | Adaptateur / responsabilité | Niveau et phase |
| --- | --- | --- |
| `get_overview`, `get_panel`, `get_scene`, `get_character`, `get_chapter` | Contexte depuis scénario, bible visuelle et plan | Lecture ; phase 2 |
| `check_continuity`, `review_script` | `ComicEditorialService`, `ComicScriptReviewService` ; consultatif | Lecture ; phase 3 |
| `prepare_comic` | Proposition sur `ComicPreparationService.StartKickoffAsync` / `ApplyKickoffAsync` | Large ; phase 2 |
| `prepare_book` | Proposition liée à l'idée exacte sur le kickoff durable livre et `BookService` | Large ; phase 5, consentement initial auteur |
| `propose_panel_edit`, `propose_dialogue_edit` | `ProjectService.SaveComicScriptAsync`, `ComicScriptValidator` | Léger ; phase 3 |
| `propose_editorial_change` | Services éditoriaux proposition/aperçu/application/annulation | Léger ou large selon périmètre ; phase 3 |
| `propose_character_look` | `VisualBibleService.SaveAsync`, `VisualBibleImpactService` | Léger ou large selon impact ; phase 3 |
| `propose_character_change` | Services de personnages ; ajout/renommage seulement | Léger ; phase 3 ; suppression d'un utilisé uniquement dans l'interface |
| `attach_reference` | Id déjà téléversé via `ProjectService.AddReferenceAsync` | Léger ; phase 3 |
| `propose_layout_change` | `ComicPacingService` / modèles de planche | Large ; phase 3 |
| `request_generation` | Proposition pour les services de génération existants ; IDs exacts de chapitres et requêtes BookService corrélées | Payant, clic requis ; phases 4–5 |
| `propose_chapter_edit` | `BookService.UpdatePlanAsync`, adaptateurs prose/distribution ; les deux passages ≤160 sont Light, sinon Large | Light ou Large ; phase 5 |
| `open_narration`, `export` | Suggestions d'interface, pas exécution audio/export serveur | Lecture ; phase 2 |

## 8. Esquisses de code et API

Ces esquisses ne sont pas des endpoints introduits par cette PR.

**Chemin retenu.** Une complétion de chat simple renvoie une enveloppe (`intent`, `clarification` ou `unsupported` ; formes dans le [spike](assistant-studio-spike.fr.md#contrat-dintention-retenu)). Le modèle n'invoque jamais de code. Le serveur analyse strictement, valide le schéma, l'existence/le type de la cible et l'appartenance, puis route de façon déterministe. Cette esquisse est illustrative : le spike n'a pas exercé de complétion à intention structurée.

```csharp
var completion = await chat.CompleteChatAsync(messages, new ChatCompletionOptions { MaxOutputTokenCount = 2048 }, token);

// Rejects malformed JSON, unknown kind/name, and missing or extra properties.
IntentEnvelope envelope = IntentParser.Parse(completion.Value, registry);
switch (envelope)
{
    case Intent intent:
        // ownerId and projectId come from the authenticated turn, never from the model.
        var checkedIntent = validator.Validate(turn, intent);
        await router.RouteAsync(turn, checkedIntent, token); // read adapter or engine.ProposeAsync(...)
        break;
    case Clarification clarification:
        await sink.WriteQuestionAsync(clarification.Question, token);
        break;
    case Unsupported unsupported:
        await sink.WriteNoticeAsync(unsupported.Message, token);
        break;
}
```

Texte et cartes arrivent après l'enveloppe complète, pas en modifications diffusées jeton par jeton ; le flux d'événements ci-dessous rapporte donc progression et résultats, pas du texte partiel du modèle.

**Variante native, mesurée et rejetée.** L'extrait ci-dessous montre la conception d'appel d'outils natif mesurée par le spike. Il ne doit **pas** être implémenté : son streaming a échoué dans le wrapper de trace inchangé et l'adaptateur direct, et `tool_choice=none` n'a pas empêché un appel.

```csharp
// Only requests a proposal; application policy owns validation and execution.
[Description("Propose a character appearance. Never generates images.")]
Task<ChangeSummary> ProposeCharacterLook(
    [Description("Known character id from context")] string characterId,
    [Description("Complete appearance, at most 600 characters")] string guidance,
    CancellationToken token) =>
    engine.ProposeAsync(turn, new VisualGuidanceUpdate(characterId, guidance), token);

AITool tool = AIFunctionFactory.Create(ProposeCharacterLook, "propose_character_look");
var agent = chat.AsAIAgent(instructions: instructions, name: "StudioAssistant", tools: [tool]);
await foreach (var update in agent.RunStreamingAsync(messages, cancellationToken: token))
    await sink.WriteAsync(update, token);
```

La trace en streaming natif n'est **pas** sûre parce que cette surcharge compile ; voir l'échec observé dans le spike. Dans les deux chemins, le moteur enregistre cible, révisions attendues scénario/bible/storyboard/plan, différences de champs, images affectées, risque/état et inverse. La politique est déterministe :

```csharp
ChangeDecision Decide(ChangeRecord record) => record.Risk switch
{
    ChangeRisk.Read => ChangeDecision.Run,
    ChangeRisk.Light when record.Reversible => ChangeDecision.ApplyWithUndo,
    _ => ChangeDecision.AskAuthor
};
```

Le tour proposé, limité au propriétaire, est `POST /api/projects/{projectId}/assistant/turns` avec message borné, `clientTurnId`, sélections et révisions. Événements : `turn.started`, `message.delta`, `change.proposed`, `change.applied`, `job.updated`, `turn.completed` ; erreurs/annulation ne se déguisent pas en réussite. La fin contient l'usage, pas la conversation. Une répétition du même `clientTurnId` est idempotente.

Des routes séparées appliquer/rejeter/annuler prennent l'id de changement ; appliquer renvoie un conflit pour une révision périmée. Lectures du journal/conversation restaurent les cartes ; effacement confirmé explicitement. Tous les endpoints exigent réponses sans cache et taille bornée. Un petit module interop fetch/reader nécessite tests d'arrêt du flux, navigation/destruction et absence d'appels dupliqués.

## 9. Architecture, persistance et télémétrie

Web possède rendu, authentification, téléversement et décisions auteur. API construit le contexte, valide outils/propositions et met les tâches existantes en file. Jobs génèrent toujours les artefacts ; Shared possède contrats et types interprocessus. Préparation et planches/plans restent durables ; le premier plan des chapitres ne devient pas silencieusement une garantie d'arrière-plan.

Conserver une conversation versionnée par projet et un journal par changement dans la partition du propriétaire, avec comptes bornés. Réutiliser magasins/conteneurs lorsque le modèle le permet ; justifier tout nouveau conteneur dans sa phase. Ne pas contourner les validations ou services existants.

Aucun contenu de message dans journaux, télémétrie ou `AiGenerationTrace`. Seulement ids, outils, résultats, transitions, durées et usage nullable. La capture actuelle garde des métadonnées autorisées, pas le contenu ; un adaptateur streaming doit conserver cet invariant et agréger chaque requête modèle.

## 10. Couverture et limites du prototype

Le dossier français validé rapporte 29 groupes Edge headless, zéro erreur console/requête réseau et 40 captures. Ce sont des contrôles antérieurs de simulation, pas des preuves produit nouvelles. La paire traduite a aussi été vérifiée dans cette phase avec 26 groupes Edge : dix corrections anglaises, smoke français, thèmes, reflow 320/390/1440 px, repères clavier, Annuler, confirmations, progression partielle et reprise. Aucune image du propriétaire n'est intégrée ; illustrations SVG originales en ligne.

Les dix corrections couvrent impact des cheveux, dialogue ciblé, cadrage, ambiguïté, absence de vision, annulation, ajout de Pixel, chapitre 3 plus sombre, Marc lié au chapitre 4 et chapitre 2 raccourci. Les autres demandes expliquent les limites. L'idée ouvre l'exemple fictif fixe du Jardin de la Lune, pas son interprétation générée. État uniquement en mémoire, perdu au rechargement ; photos limitées aux noms. L'avertissement de contradiction est scénarisé, pas une preuve de détection automatique. Narration, export, téléversement, paiement, IA, API et persistance sont simulés.

Le panneau de démonstration hors produit fige préparation/génération et présente erreur, limitation et hors ligne. Conserver bandeau de simulation et `?scoutTheme=light|dark` ; le HTML local n'exige ni serveur, framework, CDN, réseau ou ressource externe.

## 11. Accessibilité et évaluation

Une conversation `role="log"` et une région polie, pas d'annonce par fragment. Boutons natifs, ordre toile-conversation-saisie, sélection/retrait de repère clavier, focus visible, cibles d'au moins 44 px, clair/sombre et mouvement réduit. Le storyboard lisible est indispensable sans formulaires.

Lecteurs d'écran réels, VoiceOver/iOS, mobiles physiques, zoom 200 %, contraste élevé, audits complets et vrais auteurs restent non vérifiés. Aucune conformité WCAG ou amélioration d'utilisabilité n'est revendiquée.

Le corpus de 52 cas synthétiques couvre français majoritaire, quelques demandes anglaises, ambiguïté, interdictions, ids inconnus et injections dans histoire/nom/fichier. CI ne contacte jamais de modèle réel. Les tests déterministes ultérieurs couvriront isolation, péremption, annulation dépendante, niveaux de risque, idempotence, plafonds, SSE et cycle navigateur. Modèle et sécurité produit sont des preuves distinctes.

## 12. Livraison et exclusions

Phase 0 : conception/prototypes et décision. Phase 1 : moteur déterministe ; phase 2 : coque, conversation persistée, intentions de lecture et préparation BD ; phase 3 : retouches BD ; phase 4 : génération BD confirmée et choix auteur ; phase 5 : parcours livre décrit ci-dessus ; #147 retire les éditeurs Web classiques que le Studio remplace et conserve les autres parcours sous forme d'outils ciblés de l'auteur, pour que le Studio soit la seule surface de création et de modification.

Vision, speech-to-speech, collaboration, édition de lettrage pilotée par la conversation (l'éditeur spatial lui-même est conservé), fine-tuning, nouveaux modèles d'image et applications mobiles natives sont exclus. Le [spike](assistant-studio-spike.fr.md) documente mesures, schémas initiaux et limites provisoires. Le repli demandé par le propriétaire n'est pas un go natif mesuré.
