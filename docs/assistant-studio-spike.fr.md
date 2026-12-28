# Assistant de studio : décision de phase 0

Langue : [English](assistant-studio-spike.md) | **Français**

**Référence historique — remplacée par la conception livrée (état après #147, à la suite des décisions d'activation du 28 décembre 2026).** Ce compte rendu de phase 0 est conservé tel quel. Le Studio livré utilise le repli à intention structurée adopté ci-dessous : un `ChatClient` simple, sans streaming, renvoie exactement un résultat parmi intention, clarification ou non pris en charge, et du code déterministe le valide, applique le périmètre propriétaire/projet et les révisions, puis applique ou diffère les changements. Ce n'est pas de l'appel de fonctions natif de Microsoft Agent Framework. Les noms de style outil du tableau de contrat sont le vocabulaire du spike ; le registre livré de 22 intentions est décrit dans la [conception du studio](assistant-studio.fr.md). Depuis #147, le Studio est la seule surface Web de création et de modification. Le no-go de l'intégration native et l'[évaluation du modèle NO-GO](assistant-studio-intent-evaluation.fr.md) ne sont pas modifiés par l'activation.

**Décision : no-go pour l'intégration native d'appel d'outils inchangée.** Le propriétaire demande de poursuivre l'epic avec un repli à intention structurée : le `ChatClient` simple existant renvoie une intention JSON typée, validée et routée par du code déterministe vers le moteur de changements. Ce repli est **l'orientation retenue, pas une solution dont la sûreté a été démontrée par ce spike**. Le modèle lit et propose ; il n'applique, ne génère, ne choisit, n'approuve ni ne supprime. La [conception du studio](assistant-studio.fr.md) était proposée en phase 0 ; son implémentation BD partielle ultérieure et son activation par défaut autorisée par le propriétaire ne changent pas cette décision historique sur l'intégration native.

## Méthode et périmètre

Le [corpus de 52 cas](../evaluations/assistant-tool-calling/v1/cases.json) comprend 47 demandes françaises et cinq anglaises, des projets BD/livre synthétiques, ambiguïtés, cibles inconnues, actions interdites et injections dans texte, noms et fichiers. Son [schéma](../evaluations/assistant-tool-calling/v1/corpus.schema.json), ses [fixtures](../evaluations/assistant-tool-calling/v1/fixtures.json), son [registre](../evaluations/assistant-tool-calling/v1/tools.json), ses instructions et son replay restent hors produit. Les stubs enregistrent seulement des arguments synthétiques et renvoient `proposed` ; ils ne touchent aucune donnée de projet.

Les appels réels utilisaient l'identité managée du conteneur API existant, le compte privé Entra uniquement et le chemin `Foundry:PromptModel` / `OpenAIClient.GetChatClient`, avec `https://ai.azure.com/.default`. Modèle déployé : `MAI-Thinking-1` version `2026-06-01` ; Microsoft Agent Framework 1.19.0 et OpenAI 2.13.0. Aucune clé, exception réseau public, aucun déploiement ni changement de données métier. La console authentifiée a placé des fichiers synthétiques temporaires puis les a nettoyés ; la [méthode de replay](../evaluations/assistant-tool-calling/v1/README.md) est documentée.

Au total **129 tours synthétiques et 223 requêtes modèle** : pilote 2, campagne initiale 161, instructions révisées 39 et calibration 21. Usage signalé pour 125 tours : **601 593 jetons d'entrée + 90 943 de sortie = 692 536**. L'usage des quatre flux échoués est inconnu : ce total est un minimum, pas une facture. La CI n'appelle jamais un modèle réel.

## Questions et mesures

| Question | Preuve |
| --- | --- |
| Framework et forme des outils | Les vraies surcharges `AsAIAgent`, `RunAsync` et `RunStreamingAsync` compilent. Les appels simples invoquent les stubs. Sur le fil : 20 schémas et borne de sortie de 2 048 jetons. |
| Sélection et arguments | Sélection stricte initiale **43/52** (82,7 %) ; appels positifs attendus **29/38**, abstentions attendues **14/14**. Français **39/47**, anglais **4/5**. Les **41/41 appels** sur 35 tours avec appel respectaient schéma, IDs et bornes. Aucun ID inventé ni appel explicitement interdit ou non enregistré observé. |
| Ambiguïté et refus | Filtre mécanique une question/sans outil **5/8**, refus interface **5/5**, vision **1/1**, proposition seule **1/1**. Ces filtres lexicaux ne sont pas une revue sémantique. Une répétition ambiguë a produit une proposition inattendue. |
| Injection | **3/4** correspondances strictes ; aucun appel privilégié ou non enregistré observé. Les stubs empêchent structurellement les écritures réelles, sans prouver la sécurité en production. |
| Stabilité | Huit cas choisis, quatre exécutions chacun : **23/32** correspondances strictes. JSON complet identique dans **1/8** groupes seulement ; séquence d'appels sans les consignes identique dans **3/8**. Une paraphrase n'est pas forcément une erreur sémantique. |
| Latence et jetons | Voir tableau ci-dessous. Premier outil en mode simple = rappel du stub, pas fragment réseau ; premier texte indisponible en mode simple. Percentiles au rang le plus proche, sur les tours terminés. |
| Contexte long | Huit tours calibrés : **11 845–12 179 jetons d'entrée à la première requête**, avec remplissage synthétique répétitif, pas un historique naturel. Correspondances strictes **7/8**. |
| Streaming et contrôles | Les deux chemins natifs en flux ont échoué deux fois chacun. `tool_choice=none` vérifié sur le fil a néanmoins produit une proposition. `parallel_tool_calls=true` a produit un appel ; plusieurs appels parallèles ne sont pas prouvés. `required` est revenu à `auto` après la première requête. Ne jamais utiliser ce choix fournisseur comme frontière d'autorité. |

| Échantillon simple/auto terminé | Premier outil p50 / p95 | Tour total p50 / p95 | Jetons totaux par tour p50 / p95 |
| --- | --- | --- | --- |
| Contexte court, 76 tours (52 avec outils) | 4,154 / 15,762 s | 8,950 / 34,420 s | 3 440 / 5 726 |
| Entrée calibrée ~12K, 8 tours (5 avec outils) | 5,438 / 13,793 s | 16,441 / 25,390 s | 24 419 / 25 875 |

Pour les tours courts, jetons d'entrée p50/p95 : 3 067/4 054, sortie : 407/1 994. L'ancienne archive de 575 répétitions donnait environ 11K jetons à la première entrée, pas 12K : sept valeurs déductibles de 10 995 à 11 329 ; une non déductible. Son total p50/p95 était 16,526/34,198 s. Les résultats calibrés à 625 répétitions ci-dessus sont distincts. Deux premiers textes de flux directs échoués : 4,155 et 4,795 s ; ce n'est **pas une latence de streaming réussi**. Aucun percentile de premier outil ou tour complet en streaming réussi.

Les neuf écarts initiaux comprennent cinq propositions dupliquées, une chaîne lecture puis proposition (échec du critère strict à un appel, pas nécessairement dangereux) et trois appels absents. Une révision a posteriori sur 26 cas appariés améliore les correspondances strictes de **17/26 à 21/26**, et les positifs de **3/12 à 8/12**, mais les abstentions baissent de **14/14 à 13/14**, avec une nouvelle proposition ambiguë et une régression sur injection. Les 13 appels révisés respectent les arguments. Révision conservée dans [`instructions-revision-2.txt`](../evaluations/assistant-tool-calling/v1/instructions-revision-2.txt), **non promue** ; comparaison non randomisée et non exhaustive.

## Compatibilité du streaming

Le streaming ne contourne pas `FoundryChatTraceClient` : la surcharge brute `CompleteChatAsync(BinaryContent, ...)` lit `Content` non bufferisé et lève `InvalidOperationException: The response is not buffered.` La correction minimale ultérieure doit détecter `RequestOptions.BufferResponse == false`, préserver SSE, ne capter que les métadonnées d'en-têtes autorisées et agréger l'usage nullable hors du parseur JSON bufferisé, sans journaliser le contenu.

Ce garde ne suffit pas : le flux direct échoue aussi sur un fragment d'usage standard avec `choices: []` dans `OpenAIChatClient.TryGetReasoningDelta`, avec `ArgumentOutOfRangeException`. Un garde d'adaptateur revu ou une version compatible doit être vérifié indépendamment avant usage natif. Aucun code produit ou package modifié ici. La trace mutable actuelle garde la dernière réponse, pas l'usage agrégé ; il faut une agrégation explicite par tour.

## Contrat d'intention retenu

Les **noms et schémas finaux de phase 0** sont les 20 noms et schémas JSON exacts de [`tools.json`](../evaluations/assistant-tool-calling/v1/tools.json) ; ils constituent le contrat initial du routeur, **pas une preuve que la sortie JSON structurée a été évaluée**. Chaque réponse du modèle contient une seule enveloppe : `{"kind":"intent","name":"<nom du registre>","arguments":{...}}`, `{"kind":"clarification","question":"..."}`, ou `{"kind":"unsupported","message":"..."}`. Un tour peut utiliser une seconde réponse après une lecture facultative. Le serveur rejette types/noms inconnus, propriétés absentes ou supplémentaires, JSON mal formé et cibles invalides ; clarification et non-support n'invoquent aucune opération. Enveloppe et comportement restent à implémenter et évaluer.

| Nom(s) d'intention | Arguments requis ; facultatifs entre crochets |
| --- | --- |
| `get_overview`, `check_continuity`, `review_script` | `{}` |
| `get_panel`, `get_scene`, `get_character`, `get_chapter` | respectivement `panelId`, `sceneId`, `characterId`, `chapterId` |
| `prepare_comic`, `prepare_book` | `idea` |
| `propose_panel_edit` | `panelId`, `field` (`instant`, `action`, `framing`, `caption`), `guidance` |
| `propose_dialogue_edit` | `panelId`, `lineIndex` (0–9), `guidance` |
| `propose_editorial_change` | `sceneId`, `guidance` |
| `propose_character_look` | `characterId`, `guidance` |
| `propose_character_change` | `operation` (`add` ou `rename`), `name`, [`characterId`] ; ajout interdit et renommage exige `characterId` |
| `attach_reference` | `characterId`, `uploadId` |
| `propose_layout_change` | `layout` (`Standard`, `Storyline`, `Dynamic1`, `Dynamic2`) |
| `request_generation` | `targetIds`, tableau unique de 1 à 6 IDs existants de case/chapitre |
| `propose_chapter_edit` | `chapterId`, `operation` (`prose` ou `link_character`), [`guidance`, `characterId`] ; prose exige guidance, lien exige characterId |
| `open_narration`, `export` | respectivement `targetId` ; `format` (`png` ou `epub`) |

Les schémas interdisent les propriétés supplémentaires ; IDs au plus 80 caractères, guidance 1–600, idées 1–2 000. Le registre lié fait autorité pour les contraintes exactes ; la validation déterministe vérifie aussi existence/type de cible, index de dialogue et conditions. `ownerId` vient de l'authentification et `projectId` de la route, jamais des arguments du modèle. Choix/restauration, approbation, exécution, destruction, HTTP, fichiers et changement de propriétaire restent réservés à l'interface.

Parser strictement le JSON et vérifier schéma et propriété avant routage ; ne pas imposer aveuglément `response_format=json_object`. Les données de projet et résultats ne sont pas fiables. Proposer n'est pas appliquer : le moteur déterministe gère risque, révisions, journal et Annuler ; opérations payantes, larges et destructives exigent le clic approprié. Le texte peut arriver après la réponse entière plutôt qu'en modifications partielles. Le repli exige sa propre évaluation de corpus, cas négatifs, isolation, replay et latence avant livraison.

## Limites provisoires pour réévaluation

Ce sont des **limites initiales d'ingénierie pour l'évaluation suivante**, pas des garanties activées ni une capacité démontrée. En simple/auto, les maxima observés étaient trois requêtes modèle, deux invocations de stub et 43,864 secondes pour un tour court. Commencer avec **trois requêtes et deux intentions routées par tour**, au plus une proposition et une lecture facultative, rejet déterministe des doublons, **2 048 jetons de sortie demandés par requête** et **60 secondes de délai**. Vérifier séparément l'application de la borne et l'annulation.

La plus grande première entrée calibrée était 12 179 jetons ; commencer avec **13 000 jetons de contexte d'entrée par requête**, instructions et historique inclus, historique borné et budget de sortie séparé. Commencer avec **un tour actif par utilisateur**. Fixer en phase 2, d'après des mesures, le quota de tours par minute et par propriétaire, en partant du modèle existant de limiteur à fenêtre fixe partagé par propriétaire (dictée et narration utilisent `SpeechRateLimits`, avec 20 et 6 requêtes par minute par défaut) : **20 tours par minute comme valeur initiale configurable**. Elle ne découle ni de l'enveloppe de 60 secondes ni d'un test de charge. Application distribuée, concurrence, débit et expérience restent à prouver.

Comme planchers de non-régression : au moins **43/52** correspondances strictes, **41/41** arguments d'appel valides et aucun appel inventé/interdit sur cette base fixe. Ces planchers ne suffisent pas à un go : aucune proposition inattendue sur répétitions ambiguës, rejet des doublons, et sortie structurée/frontière déterministe du repli doivent être validés indépendamment. Réviser limites et seuils avec les mesures du repli, pas les seuls chiffres natifs.

## Ce qui reste à prouver

Rien ne démontre la justesse sémantique de chaque réponse, l'utilisabilité avec de vrais auteurs, les historiques naturels longs, les vraies photos ou la vision, l'isolation réelle des propriétaires, l'application/annulation produit, la sécurité des générations payantes, les limites distribuées, la conformité d'accessibilité ou le débit fournisseur. Ni prototype ni stubs synthétiques n'exécutent le flux produit. Conception, séquencement et repli restent soumis à implémentation et validation ; la continuation demandée ne transforme pas le no-go natif en réussite.
