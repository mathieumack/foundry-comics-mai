# Harnais d’IA créative
Langue : [English](creative-harness.md) | **Français**

MAI Comic Studio est une application créative pédagogique dotée d’un **socle réutilisable de politiques de contrôle**, et non une plateforme universelle d’agents autonomes. Le parcours de bande dessinée intégré montre comment encadrer les appels aux modèles par des entrées acceptées, une exécution bornée, une reprise persistante, une validation des artefacts et une sélection humaine. Les livres conservent leurs flux existants de planification, de prose et d’images ; ils n’utilisent pas encore le registre d’exécution des bandes dessinées.

La [justification de conception](harness-design-rationale.fr.md) explique les décisions d’ingénierie et la séquence d’implémentation. Le [diagramme de contrôle](diagrams/creative-harness.fr.md) distingue le contrôle déterministe, le travail créatif et la revue.

## En quoi s’agit-il d’un harnais ?

Un **agent** produit un résultat créatif. Un **workflow** ordonne les tâches. Le **harnais** décide si une tâche peut démarrer, du contexte qu’elle reçoit, du nombre de requêtes qu’elle peut consommer, de ce qui subsiste après une interruption et de la possibilité qu’un résultat remplace un travail accepté. Aucune de ces décisions ne doit dépendre d’un agent qui déclare lui-même sa tâche réussie.

L’application possédait déjà des éléments importants d’un harnais : persistance Cosmos cloisonnée par propriétaire, workers Service Bus, entrées de bande dessinée immuables, capture de traces, concurrence et tentatives d’image bornées, versions de cases récupérables et sélection explicite. Cet incrément ajoute une politique d’exécution commune persistante, des limites cumulatives lors des reprises, un contrat de contexte borné, des prises en charge et échéances pour les planches initiales, ainsi qu’un registre d’exécution consultable renvoyé par l’API cloisonnée par propriétaire. Le volet Web qui affichait ce registre dans l’interface classique a été retiré dans #147 ; l’outil de l’auteur **Détails et traces IA** du Studio, en lecture seule, affiche désormais un résumé **Exécution du harnais créatif** compact et replié (appels réservés et maximum, tentatives démarrées et maximum, état et messages d’arrêt) pour la planche sélectionnée. Il ne relance rien et ne remplace pas ces mécanismes existants.

| Couche | Responsabilité implémentée | Code responsable |
| --- | --- | --- |
| Contrôle réutilisable | Transitions d’exécution valides, limites de tentatives, réservations d’invocations, états terminaux de revue/intervention. Aucun prompt ni SDK fournisseur. | `CreativeExecutionControl`, `CreativeExecution` dans Shared. |
| Contexte métier | Sélectionner les entrées acceptées pertinentes de case, d’identité et de référence, et imposer des contraintes de forme et de taille. | `BoardContextBuilder` dans Shared ; validation des requêtes API. |
| Exécution créative | Réécrire une scène, appeler l’adaptateur d’image, préparer les références. Les agents n’ont aucun outil de persistance ou d’approbation. | `FoundryImageClient` du job de planche ; agents Agent Framework existants. |
| Coordination durable | Contrôles de propriétaire et de relations, prises en charge par ETag, échéances, points de reprise, artefacts immuables, règlement des messages et reprise. | API, job de planche, Cosmos, Blob Storage, Service Bus. |
| Qualité et intervention | Contrôles structurels, diagnostic d’échec sûr, sélection explicite d’un candidat, recomposition déterministe. | Worker, `PanelVersionCommands`, API et le Studio. |

Cette séparation est volontairement plus limitée qu’un nouveau framework de workflow. Agent Framework reste la frontière des agents conversationnels. Les workers déployés restent la frontière de l’exécution durable. La politique partagée est du C# réutilisable, mais son premier domaine intégré est la génération de bandes dessinées, pas toutes les opérations de l’application.

## Séquence de construction

La frontière Studio de phase 4 est **le modèle propose ; l’auteur confirme**. Pour les BD, un `ChatClient` simple non diffusé route `request_generation` vers une proposition Paid durable distincte, pas vers un outil Agent Framework ni le callback atomique du moteur de changements. Seule la confirmation auteur approuve le storyboard et démarre le parcours Service Bus existant de planche guidée/case. Révisions et IDs exacts de requête/tâche sont persistés avant effets de bord ; confirmation répétée et reprise GET ne rejouent jamais une opération payante incertaine. Le travail multicase continue sous consentement et ETag pour chaque prochaine tentative jamais réservée, en conservant budgets/baux existants et résultats réussis. La génération livre emploie aussi des propositions confirmées par l’auteur, avec IDs de chapitres exacts et services livre existants au premier plan ; aucune redistribution n’a lieu après un accusé incertain. Sélection et restauration restent des clics auteur distincts via `SelectPanelVersion` ; un candidat généré n’est pas accepté automatiquement. Appliquer et régénérer ouvre la même confirmation explicite, sans génération déclenchée par la retouche. Entrées/budgets inconnus ou périmés bloquent ; les nombres d’images ne sont ni prix ni délais garantis. Ces parcours ne lèvent pas le NO-GO historique d’évaluation du modèle.

1. **Conserver la tranche verticale fonctionnelle.** Préserver l’authentification Web et l’état du Studio, la validation et la soumission par l’API, la responsabilité du worker pour les tâches coûteuses en file, et les contrats Shared. Ne pas migrer vers un autre langage, une autre base de données ou un moteur de graphes simplement pour ressembler à un exemple d’architecture.
2. **Figer les entrées créatives acceptées.** Réutiliser l’instantané versionné de bande dessinée : cases ordonnées, contexte narratif, identités sélectionnées, octets de référence conservés et empreintes de contenu, versions d’implémentation des prompts et mises en page, noms de déploiement, étiquettes facultatives de version de modèle et paramètres de génération.
3. **Faire du contrôle un contrat typé.** Ajouter un `CreativeExecution` de version 1 pour chaque planche initiale, candidat de case ou commande de composition. Son identité est l’ID de planche pour le travail initial et l’ID de commande pour le travail ciblé. Le persister dans le même agrégat de génération partitionné par propriétaire.
4. **Protéger l’exécution avant les effets de bord.** Persister le début d’exécution, le compteur de reprises, la prise en charge unique et le bail de 30 minutes avec un ETag avant la génération. Une échéance liée de 25 minutes termine l’exécution avant l’expiration du bail. Les livraisons qui trouvent un travail occupé programment un réveil dédupliqué après l’expiration au lieu de consommer immédiatement des tentatives d’échec.
5. **Réserver avant d’appeler.** Chaque invocation de réécriture ou d’image au niveau applicatif réserve une unité et la persiste avant l’envoi. Les nouvelles tentatives fournisseur réservent de nouveau ; la relivraison ne réinitialise pas les compteurs. Désactiver les tentatives cachées du SDK OpenAI dans le worker de planche afin que la politique de nouvelle tentative d’image reste visible à cette frontière.
6. **Construire un contexte de tâche borné.** Utiliser la case acceptée, les identités et références de ses personnages sélectionnés, ainsi que les consignes visuelles et faits de continuité figés propres à cette case. Valider l’appartenance, l’unicité, les limites de texte et la forme d’instantané prise en charge ; rejeter plutôt que tronquer silencieusement le sens créatif. Ne pas accumuler de conversation au fil des reprises ni déduire une dépendance entre images.
7. **Persister les points de reprise et évaluer les résultats structurels.** Décoder les images générées avant de les enregistrer comme artefacts utilisables, conserver les prompts effectifs et les résultats réussis, et distinguer fin du traitement, complétude et décisions éditoriales.
8. **Séparer production et acceptation.** Une image ciblée réussie devient `AwaitingReview`. Seule la sélection explicite de version par l’utilisateur authentifié la marque `Accepted` et met en file une composition sans modèle. Aucun agent ne peut se sélectionner lui-même.
9. **Exposer les contrôles.** Les réponses de détail de génération, authentifiées pour le propriétaire, renvoient les états, appels réservés, tentatives d’exécution et motifs d’arrêt expurgés. Le volet **Exécution du harnais créatif** de l’ancienne interface Web classique a été retiré dans #147 ; l’outil de l’auteur **Détails et traces IA** du Studio affiche un résumé en lecture seule, replié, des mêmes champs (sans l’ancien détail par étape), sans afficher de prix ni relancer quoi que ce soit.
10. **Prouver le contrôle avant de mesurer la créativité.** Commencer par des tests déterministes d’échec et de reprise. Une comparaison de qualité réelle exige toujours une génération approuvée et des preuves indépendantes ; elle ne se déduit pas de tests unitaires réussis.

## Contrat d’exécution et transitions

`GenerationDocument.Executions` est une collection JSON Cosmos possédée, ajoutée au document. Les documents historiques se chargent avec une collection vide ; les nouveaux travaux acceptés obtiennent un enregistrement et les anciens travaux en file en acquièrent un lors de leur exécution. Les schémas de document 4/5 et de file 2/3/4 existants conservent leur sens. `CreativeExecution.Version=1` versionne indépendamment le nouveau contrat de contrôle.

Chaque enregistrement contient son opération (`board`, `panel`, `compose`), la version du constructeur de contexte, l’état courant, les plafonds fixes, les invocations réservées et tentatives démarrées cumulées, les horodatages de création et de mise à jour et un motif d’arrêt expurgé. L’exécution historique héritée porte l’étiquette `legacy-live/1`, et non un contexte figé qu’elle n’a jamais eu. L’exécution fondée sur un instantané utilise `board-context/1` ou `board-context/2` pour les sélections explicites de la bible visuelle. Les versions de politique non prises en charge, les compteurs invalides et les versions de contexte non prises en charge bloquent l’exécution par défaut.

| Depuis | Vers | Autorité et signification |
| --- | --- | --- |
| `Ready` | `Running` | Le worker persiste une prise en charge et un démarrage si des tentatives de reprise restent disponibles. |
| `Running` | `Running` | La reprise d’une prise en charge expirée démarre une nouvelle tentative comptabilisée ; les réservations d’invocation subsistent. |
| `Running` | `Suspended` | Annulation/échéance ou échec d’infrastructure récupérable d’une planche initiale ; le travail persisté aux points de reprise subsiste. |
| `Suspended` | `Running` | Reprise par la file dans les mêmes plafonds persistés. |
| `Running` | `AwaitingReview` | Un candidat ciblé possède une image décodée et enregistrée. Ce n’est pas une note de qualité éditoriale. |
| `AwaitingReview` | `Accepted` | Sélection explicite d’une case autorisée pour le propriétaire, jamais décision d’un agent. |
| `Running` | `Completed` | La planche initiale possède des images utilisables pour toutes les cases, ou la composition est terminée. Aucun des deux ne signifie approbation éditoriale. |
| `Running` | `NeedsIntervention` | Échec d’un candidat, résultat initial incomplet, entrée invalide ou budget d’invocations épuisé. |
| `Ready` / `Suspended` / `Running` récupérable | `NeedsIntervention` | Un nouveau démarrage dépasserait le plafond de tentatives d’exécution. |

`Accepted`, `Completed`, `AwaitingReview` et `NeedsIntervention` ne peuvent pas être redémarrés par la politique de contrôle. Une nouvelle tentative explicite de case crée une nouvelle exécution ; elle ne réinitialise pas l’ancienne. Une planche initiale terminée ne peut pas être rouverte par une livraison de file intempestive. `Accepted` pour un candidat signifie sélectionné pour la planche, pas approbation de toute l’histoire ni autorisation de la publier. Sélectionner une ancienne version n’efface pas l’historique des sélections précédentes.

Les valeurs existantes de `GenerationStatus` et d’état de case ne changent pas. Une planche peut avoir l’état de traitement `Completed` avec un résultat sélectionné partiel alors que son exécution initiale de harnais nécessite une intervention. Un candidat peut avoir le traitement `Completed` tout en attendant sa sélection. Le registre, la complétude du résultat et l’état du traitement répondent à des questions différentes.

## Limites, annulation et sémantique des dépenses

| Opération | Maximum d’invocations de modèle réservées | Maximum d’exécutions démarrées | Échéance / bail |
| --- | ---: | ---: | --- |
| Planche initiale | 64 | 5 | 25 / 30 minutes par exécution. |
| Un candidat de case | 8 | 5 | 25 / 30 minutes par exécution. |
| Composition | 0 | 5 | 25 / 30 minutes par exécution. |

Ce sont les valeurs par défaut persistées de la politique version 1, pas des paramètres modifiables par l’utilisateur ni un budget monétaire. Les paramètres de concurrence d’images et de tentatives par image restent figés dans l’instantané ; le plafond cumulatif prime sur leur maximum théorique combiné. Par exemple, augmenter les tentatives d’image configurées n’accorde pas plus de 64 appels pour une planche. Chaque démarrage de reprise compte, y compris une reprise limitée à la composition ; le plafond peut arrêter la reprise automatique même lorsqu’un artefact existe. L’artefact n’est pas supprimé.

Le `GenerationRunBudget` E05 existant reste contraignant pour le travail des modèles de la génération BD acceptée, y compris les cases ultérieures. Ses plafonds configurables d'appels, tentatives, reprises et durée ne sont ni remplacés ni réinitialisés par un nouvel enregistrement. Le registre ajoute des plafonds par opération et des états de revue, sans budget supplémentaire. Les deux contrôles doivent autoriser un envoi au modèle et persister leurs réservations ensemble. Le travail des modèles respecte la plus proche des échéances : celle persistée de la génération ou le délai d'opération de 25 minutes. La sélection explicite et la composition sans modèle restent disponibles après épuisement du budget global ; la composition conserve son propre plafond de cinq démarrages et son délai de 25 minutes. Consultez les budgets persistants dans l'[architecture](architecture.fr.md) pour la configuration et les diagnostics. Aucun de ces contrôles n'est un registre monétaire.

L'épuisement du budget global fait passer l'opération correspondante `Ready`, `Running` ou `Suspended` à `NeedsIntervention` sans révoquer les résultats revus, acceptés ou terminés. Un point de contrôle de réservation non confirmé interdit l'envoi, sans écrasement spéculatif d'un échec. Le point de contrôle de tentative E05 précède celui de prise en charge/démarrage ; une tentative peut donc être consommée sans démarrage dans le registre. L'adoption des données héritées préserve les compteurs et importe le maximum entre consommation historique observée et réservations du registre, pas leur somme ; l'historique inconnu reste explicitement une borne inférieure.

Une réservation signifie **l’autorisation d’envoyer une invocation applicative**, pas la preuve de son acceptation par le fournisseur, de son achèvement, de jetons utilisés ou d’une requête facturable. Un arrêt brutal ou une annulation entre la persistance de la réservation et l’envoi consomme une unité par prudence. Une requête acceptée à l’issue incertaine consomme aussi une unité. Les réservations ne sont jamais remboursées pendant la reprise. Les tentatives du SDK du worker sont désactivées ; le coordinateur d’images partagé gère les nouvelles tentatives visibles. Le comportement du transport hors de la frontière applicative ne peut toujours pas établir une facturation exactement une fois.

Les limites du registre s'appliquent par exécution acceptée, à l'intérieur du budget global de cette génération. Ce ne sont **pas** des limites par propriétaire, par projet, à l'échelle de l'abonnement, de dépenses quotidiennes ou de lutte contre les abus. Un propriétaire peut créer d'autres tentatives seulement si la politique globale le permet. Il n'existe ni catalogue de prix, ni estimation en devise, ni contrôle de budget de jetons, ni multiplication automatique par un prix. Les traces conservent l'usage déclaré par le fournisseur lorsqu'il est disponible, et null sinon ; les réservations ne doivent jamais remplacer l'usage ou le coût.

L’annulation se propage depuis l’arrêt du worker, la perte du renouvellement de verrou ou l’échéance d’exécution, et interrompt les attentes fournisseur ou de temporisation. La progression enregistrée reste récupérable dans les limites. Fermer le navigateur n’annule pas le travail en file. Il n’y a ni nouveau point de terminaison d’annulation pour le propriétaire ni bouton d’arrêt immédiat interprocessus ; leur ajout exige une intention persistée et des protections d’exécution, pas seulement un jeton d’annulation du navigateur.

## Frontières du contexte et de la mémoire

| Type d’information | Source et périmètre actuels | Limite importante |
| --- | --- | --- |
| Mémoire créative stable | Contexte narratif du projet, noms de personnages et consignes d’identité, références privées téléversées. | Pas une bible complète d’histoire, de personnages ou de style. |
| Entrées versionnées acceptées | Instantané d’exécution, versions SHA-256 des références conservées et métadonnées d’implémentation et de paramètres de modèle. | Un nom de déploiement ne prouve pas une révision réelle du modèle fournisseur. |
| Contexte de travail | `BoardPanelContext` : contexte narratif accepté, prompt d’une case, enregistrements et références figés des personnages sélectionnés. | Reconstruit pour chaque tâche ; aucun historique de conversation, recherche globale ou contenu de personnages sans rapport. |
| État technique | Politique et compteurs d’exécution, tentatives, traces, baux, révisions, chemins d’artefacts, erreurs. | Jamais inséré dans le prompt créatif comme faits narratifs. |

Le contexte de planche fondé sur un instantané autorise au plus 16 000 caractères de contexte narratif, 4 000 caractères de prompt ou de prompt effectif, 16 personnages sélectionnés avec des identités de 2 000 caractères maximum chacune et 16 images de référence sélectionnées distinctes par case. Les règles de téléversement existantes restent applicables. L’API rejette les nouvelles requêtes surdimensionnées ; le worker valide indépendamment les entrées conservées et les résultats de réécriture. Les identités de case/personnage en double, l’appartenance à un personnage inconnu et les formes d’instantané non prises en charge sont des erreurs, pas des occasions pour l’agent d’inventer des remplacements. La propriété des références et leurs empreintes sont vérifiées séparément avant utilisation.

`board-context/1` conserve l’ordre des prompts et références sans ajouter de consignes créatives. `board-context/2` et `board-prompts/2` ajoutent seulement les entrées figées de la bible visuelle sélectionnées pour la case courante et les positions de leurs tuiles de référence. Cela s’applique aux images initiales et aux tentatives ultérieures, sans lire la bible actuelle ni changer l’illustration sélectionnée. Les versions de mise en page restent indépendantes.

Une future bible de personnage devrait stocker explicitement l’identité visuelle, les attributs d’apparence verrouillés, les variations permises, les contraintes de style et les ID de version des références. Elle ne doit pas être simulée en rebaptisant le champ `Name` actuel. Modifier ces faits acceptés devrait créer une nouvelle version de bible/contexte et marquer certains artefacts dépendants comme obsolètes, sans réécrire les instantanés précédents.

## Catalogue des rôles créatifs : la réalité avant les étiquettes

Il s’agit de responsabilités métier, **pas de six nouveaux agents autonomes déployés**. Les profils Copilot sous `.github/agents` sont des spécialistes du développement et ne constituent pas ce catalogue d’exécution.

| Rôle créatif proposé | Parcours réellement implémenté | Frontière / capacité manquante |
| --- | --- | --- |
| Architecte narratif | `ProjectScaffolder` de l’API (agent Agent Framework `ProjectScaffolder`) ; `BookPlanGenerationJob` en file. | Ébauche structurée de bande dessinée ou plan de livre. Dans le Web, seule l’action explicite **Proposer mes scènes** de l’outil de l’auteur **Planche libre** appelle la route d’ébauche (une requête au premier plan vers le modèle de texte, consignes par case que l’auteur modifie, rien d’enregistré). Aucune sortie unifiée de bible d’univers, d’histoire ou de personnages. |
| Scénariste | `BookService` de l'API (agent `BookWriter`), scénarios BD versionnés modifiables et propositions explicites du créateur. | E06/E07 livrent scènes/cases/dialogues typés et validation des personnages du projet. Sauvegarder un scénario reste distinct d'accepter des entrées de planche immuables ; pas de pipeline automatique vers les images. |
| Directeur de storyboard | Appartenance et ordre des cases du scénario typé, ordre de l’ébauche, prompts enregistrés et brouillon éditorial propre au propriétaire, avec emplacements déterministes et notes de cadrage. [L’approbation explicite](architecture.fr.md#atelier-frontend) lie les révisions sauvegardées du scénario et du storyboard à la soumission guidée ; dans le Studio, c’est le clic de l’auteur sur une proposition de génération Paid. | Pas de directeur indépendant à l’exécution ; un brouillon non approuvé n’alimente pas la génération guidée. La soumission libre reste séparée. |
| Directeur visuel | `PromptRewriter` de planche, contexte accepté, consignes d’identité/référence sélectionnées. | Rôle contraint de réécriture de prompt, pas autorité de bible de style ; les prompts de case révisés littéraux ne sont pas réécrits. |
| Générateur d’images | `FoundryImageClient` du worker et `FoundryImageGenerator` de l’API. | Adaptateurs fournisseur, pas agents de workflow. Le worker persiste les chemins d’assets privés et renvoie des ID/URI d’artefacts authentifiés ; les adaptateurs renvoient actuellement des octets. Aucune interface totalement indépendante du fournisseur n’est revendiquée. |
| Évaluateur de qualité | Validation métier/de forme, décodage d'image, complétude, sélection humaine explicite et relecteur E08 facultatif du scénario sauvegardé dans un contexte distinct. | Constats et décisions persistés mais consultatifs et non calibrés. Ils n'approuvent pas le scénario, ne bloquent pas la navigation et ne génèrent pas d'images. Aucune réparation ou approbation automatique. |

Le code valide les réponses structurées d'ébauche/plan et les brouillons/propositions de scénarios BD typés. Le harnais ajoute un **contrat typé de contexte d'entrée et d'exécution** ; le texte de reformulation d'image reste distinct du scénario modifiable. Le code créatif ne peut pas écrire l'état du workflow via des outils de modèle. Le [créateur et relecteur](comic-script-creator.fr.md) décrit sa validation, sa persistance et ses décisions humaines explicites ; un avis non calibré n'est ni une approbation ni une mesure de qualité.

## Artefacts, dépendances et modifications ciblées

La chaîne de dépendances implémentée est explicite dans les contrats existants :

`accepted snapshot -> panel version -> selected panel projection -> selected revision -> composed revision -> EPUB`

L’instantané enregistre l’appartenance ordonnée des cases, les personnages sélectionnés et les versions de références conservées. Chaque version ciblée fige un prompt révisé ou un ID de version source en échec. La sélection modifie une projection et incrémente la révision de la planche. La composition utilise les images sélectionnées sans générer les autres cases. EPUB rejette une sélection non composée. Les images des versions précédentes et le PNG composé précédent restent disponibles ; une suppression large n’est pas un mécanisme d’invalidation.

| Modification | Conséquence implémentée |
| --- | --- |
| Réessayer une scène en échec | Nouveau candidat, entrées figées, prompt effectif enregistré réutilisé, seule cette case est générée. |
| Réviser un prompt visuel | Nouveau candidat à prompt littéral ; les autres cases et les images sélectionnées restent inchangées jusqu’à la sélection. |
| Sélectionner un candidat enregistré / restaurer une ancienne version | La projection sélectionnée change ; recomposition déterministe, zéro appel de modèle. |
| Modifier le personnage, la référence ou le contexte vivant du projet | Les instantanés déjà acceptés restent inchangés. Soumettre une nouvelle planche pour adopter les nouveaux faits. Aucun graphe d’invalidation automatique. |
| Modifier uniquement le dialogue | Sauvegarder une nouvelle révision du scénario typé sans changer automatiquement les instantanés ou générer des images. Aucun contrat de superposition de dialogue rendu ; du dialogue intégré à une image peut nécessiter une nouvelle illustration explicite. |
| Modifier la structure narrative, l’apparence d’un personnage ou le style sur plusieurs planches | Aucun parcours automatique des dépendances. Décider explicitement du travail affecté ; de futures dépendances versionnées de bibles/scénarios devront l’implémenter de manière ciblée. |

Le moteur de rendu actuel recadre, dispose les cases et dessine le titre et les espaces réservés de façon déterministe. Il ne dessine **pas** de bulles ou légendes indépendantes. L’application ne peut donc pas encore promettre qu’une modification de dialogue ne coûte aucun appel d’illustration. La feuille de route ajoute un artefact séparé de texte/mise en page au lieu de prétendre que les pixels contiennent déjà du dialogue modifiable. La génération guidée par référence utilise l’opération existante d’édition d’image du fournisseur pour guider l’identité ; ce n’est ni une fonction générale d’édition masquée/inpainting ni une garantie de préservation de l’identité.

## Garanties de reprise et fenêtres d’échec

| Frontière d’interruption | Comportement et incertitude restante |
| --- | --- |
| Avant la persistance de la prise en charge/du démarrage | Aucun envoi au modèle n’est autorisé. Un ETag en conflit n’accorde jamais l’exécution. |
| Pendant qu’un autre bail est actif | Les planches initiales et commandes ciblées attendent un réveil programmé. Un échec de programmation suit l’abandon normal ; il n’est pas acquitté comme une reprise réussie. |
| Après la persistance de la réservation, avant l’envoi au modèle | Une unité reste consommée même si aucune requête fournisseur n’a eu lieu. |
| Après acceptation fournisseur, avant l’enregistrement d’un PNG utilisable | Le résultat est incertain ; une reprise bornée peut émettre une autre requête facturée. |
| PNG ciblé téléversé, point de reprise du résultat non confirmé | Le chemin immuable de commande et le téléversement en création seule permettent de réutiliser le PNG enregistré et décodé sans autre appel d’image, tant qu’il reste des tentatives. |
| PNG de planche initiale téléversé, point de reprise de case perdu | Les chemins initiaux sont propres à la tentative. Seuls les points de reprise de case confirmés sont réutilisés ; un téléversement non persisté peut laisser un orphelin et conduire à une autre requête. |
| Candidat enregistré, livraison en double | Aucun candidat, sélection, appel de modèle ou artefact supplémentaire. |
| Prise en charge/révision/ETag obsolète à la publication du résultat | Ne pas écraser le résultat sélectionné par un autre rédacteur. Les points de reprise des commandes de case protègent l’identité, l’expiration et la révision ; les prises en charge de planche initiale reposent sur l’ETag et l’échéance. |
| Commande acceptée persistée, arrêt brutal avant mise en file | Ce n’est toujours pas une outbox. Le propriétaire peut redistribuer une commande de case/composition en attente par son ID enregistré. L’envoi de planche initiale n’a pas de nouveau point de terminaison de réparation. |
| Échec persistant / limites épuisées | Conserver les résultats acceptés et s’arrêter ou demander une action explicite de l’utilisateur ; aucune autoréparation sans borne. |

Il n’existe aucune transaction couvrant Cosmos, Blob Storage, Service Bus et le fournisseur de modèles. Une écriture signalée en échec peut avoir été validée ; aucune promesse d’acceptation fournisseur ou de facturation exactement une fois n’est faite. Les blobs orphelins conservés sont nettoyés à la suppression du projet, pas par un nouveau job périodique de rétention. Voir l’[architecture](architecture.fr.md#files-récupération-et-états) pour le règlement des messages et les files de lettres mortes, et l’[IA responsable](responsible-ai.fr.md) pour les frontières des données privées.

`GenerationAttempt.ExecutionId` relie une tentative de worker à l’exécution de planche/commande. Son UUID de tentative relie les traces d’invocation individuelles à cette exécution. Les heures UTC de début et de fin, durées, étiquettes de déploiement, ID de requête sûrs et usages nullables existants restent des observations séparées ; une tentative interrompue peut ne pas avoir d’heure de fin. Le registre enregistre l’état courant du contrôle, pas un journal d’audit immuable de chaque transition. Les prompts bruts, corps fournisseur, ID de propriétaire et chemins de blobs conservés ne sont pas ajoutés à la télémétrie d’exécution ni au registre API.

## Implémenté ou futur

| Capacité | Livré / existant | Pas encore livré |
| --- | --- | --- |
| Contrôles persistés | État d’exécution de bande dessinée, plafonds de tentatives/appels, échéances, baux initiaux et ciblés, vue API cloisonnée par propriétaire et résumé en lecture seule dans l’outil de l’auteur **Détails et traces IA** du Studio (depuis #147). | Adoption partagée dans la planification, la prose et les images de livres ; coordinateur interétapes. |
| Contrats typés | Validation d'ébauche/plan ; scénarios/propositions BD versionnés E06/E07 ; instantanés/messages ; contexte borné ; politique validée ; images décodées. | Bibles narratives/visuelles versionnées unifiées et dépendances explicites du scénario accepté vers la planche. |
| Reprise/idempotence | ETags, réutilisation des cases terminées, ID de commande de candidat, artefacts candidats immuables, reprise de file bornée. | Outbox transactionnelle, acceptation fournisseur exactement une fois, réparation sans surveillance de l’envoi initial. |
| Mémoire | Contexte/identités/références du projet, versions d’exécution figées. | Bibles d’attributs visuels verrouillés et de style, recherche sémantique, mémoire interprojets. |
| Contrôle humain | Génération/révision explicites, sélection de candidat, restauration de version, état d’intervention clair. | API d’approbation/rejet de toute l’histoire, intention d’annulation persistée, validations par rôle. |
| Dépendances | ID de case/source, empreintes de références d’instantané, révisions de sélection/composition, garde d’export. | Graphe d’invalidation interplanches ; modifications de composition limitées au dialogue. |
| Qualité | Contrôles structurels, sélection humaine, revue consultative E08 facultative, corpus/grille de 20 briefs et notation hors ligne. | Référence mesurée en conditions réelles, évaluateur calibré, réparation automatique bornée autorisée par un humain. |
| Économie | Réservations prudentes de requêtes, traces réelles d’usage/durée existantes. | Budget monétaire, quotas à l’échelle du locataire, attribution de prix vérifiée ou affirmations d’économies. |
| Optimisation | Concurrence bornée existante des images indépendantes et recomposition sélective. | Routage étayé par des preuves, cache des requêtes incertaines, substitution automatique de modèle/fournisseur. |

Le [pack et la procédure d’évaluation](functional-guide.fr.md#référence-éditoriale-et-de-fiabilité-e01) fixes restent la frontière des preuves de qualité. Son registre de preuves est bloqué dans l’attente de générations réelles approuvées et de notes indépendantes. L’avis d’un second LLM n’est pas une vérité de référence calibrée, et aucun de ces tests unitaires ne mesure la qualité créative, la latence dans Azure ou le bénéfice financier.

## Exploiter et étendre

Dans le Studio, confirmer une proposition de génération payante pour une planche ou une case (par exemple **Proposer cette reformulation payante** ou **Proposer une reprise payante de la case en échec** dans la liste des versions de la case), inspecter le candidat, puis le conserver ou restaurer une version antérieure avec les boutons distincts **Conserver cette version** / **Restaurer cette version**. Depuis #147, l’outil de l’auteur **Détails et traces IA** du Studio, en lecture seule, affiche un résumé replié **Exécution du harnais créatif** ; les champs complets se trouvent dans `GET /api/generations/{id}`, authentifié pour le propriétaire, qui renvoie `Executions`. Il ne contient ni prix ni emplacements de blobs privés.

Pour intervenir, inspecter d'abord le problème et les versions sauvegardées. Réviser convenablement les entrées rejetées pour sécurité ; ne pas réessayer à l'identique. Créer une autre tentative de modèle ne réinitialise ni une exécution épuisée ni le budget accepté ; les limites terminales globales restent contraignantes. Un candidat réussi n'est pas sélectionné automatiquement. La sélection explicite et la composition sans modèle restent disponibles après épuisement du budget global. On peut réessayer une composition en sélectionnant de nouveau la version réussie souhaitée, sans requête d'illustration et dans les limites propres à cette exécution de composition.

Utiliser ces vérifications sans identifiants depuis la racine du dépôt :

```powershell
dotnet test .\src\MaiImageGenerator.Tests\MaiImageGenerator.Tests.csproj --filter "FullyQualifiedName~CreativeExecutionControlTests|FullyQualifiedName~PanelVersionCommandsTests"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~PanelAttemptWorkerTests|FullyQualifiedName~GenerationSnapshotTests|FullyQualifiedName~StudioGenerationRenderingTests"
dotnet build .\src\MaiImageGenerator.slnx
dotnet test .\src\MaiImageGenerator.slnx --no-build
az bicep build --file .\infra\main.bicep --stdout > $null
pwsh -File .\scripts\validate-doc-links.ps1
```

Le test de preuve par lien symbolique exige l’autorisation de créer des liens symboliques sous Windows. L’intégration EPUBCheck est facultative et exige `EPUBCHECK_JAR`. Ni une autorisation manquante ni un test facultatif ignoré ne prouve que ces contrôles ont réussi. Le rendu Razor simulé vérifie les contrôles de versions et de confirmation du Studio, pas une session de navigateur authentifiée réelle.

Aucune ressource/configuration Azure n’est ajoutée. Déployer le nouveau worker de planche avant d’activer le nouveau comportement de l’API, sans laisser d’anciennes exécutions de worker actives ; un ancien worker n’applique pas le nouveau registre. Ne pas rétrograder les workers pour des documents utilisant déjà les nouveaux contrôles. Ce changement est compatible au niveau source avec le JSON existant, pas une garantie d’application des contrôles en versions mixtes.

### Feuille de route progressive

1. **Étendre aux livres la frontière de contrôle éprouvée.** Ajouter des instantanés acceptés d’entrée de livre et des enregistrements d’exécution par étape sans transformer des opérations au premier plan en faux jobs durables. Préserver les ID, la prose et les images des chapitres à la reprise.
2. **Étendre les étapes éditoriales typées avec de vraies bibles.** E06/E07 fournissent déjà scénarios versionnés, appartenance aux scènes et propositions du créateur ; E08 fournit une revue consultative facultative. Ajouter une mémoire narrative/personnages/style versionnée avec attributs verrouillés et références, et des dépendances explicites du scénario accepté vers la planche. Garder les décisions humaines hors des sorties du modèle.
3. **Séparer le dialogue de l’illustration.** Ajouter des artefacts déterministes de légendes/bulles/mise en page et des tests de composition ; les modifications de dialogue ne devraient invalider que la composition. Établir les arêtes de dépendance avant la propagation interplanches.
4. **Combler les lacunes d’envoi et d’intervention.** Ajouter une outbox/un parcours de réparation cloisonné par propriétaire, une intention d’annulation persistée, des commandes d’approbation/rejet et des décisions explicites d’autorité budgétaire. Définir les limites financières uniquement à partir de prix vérifiés et d’usage réel.
5. **Mériter la correction automatique de qualité.** Collecter la référence fixe avec approbation, calibrer les constats d’un évaluateur indépendant face aux humains, conserver les désaccords, puis autoriser une correction étroitement ciblée avec des plafonds distincts de requêtes/temps. S’arrêter pour intervention plutôt que répéter aveuglément la même opération coûteuse.

Chaque étape doit livrer une autre tranche verticale testée, pas un ensemble de descriptions d’agents inutilisées. Le critère de réussite est un travail créatif accepté et récupérable sous contrôles explicites, pas le nombre d’agents ou d’appels aux modèles.
