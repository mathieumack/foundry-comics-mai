# Justification de conception du harness créatif

Langue : [English](harness-design-rationale.md) | **Français**

Cette page explique l'approche technique implémentée dans ce dépôt, ses motivations et ses compromis. Ce n'est ni une étude de cas en production ni la preuve d'améliorations mesurées de qualité ou de coût. Pour les contrats et limites exacts, consultez le [guide du harness créatif](creative-harness.fr.md).

## La question de départ

Il est facile de démontrer la génération d'une illustration. Déterminer si cette illustration appartient à une histoire, si elle peut remplacer une version précédente et si une nouvelle tentative est sûre après une interruption relève de l'application.

Un appel de modèle répond : « Que puis-je produire à partir de cette consigne ? »

Un harness doit aussi répondre :

- Quelle version de l'histoire, des personnages et des références cette requête a-t-elle utilisée ?
- Un autre worker exécutait-il déjà cette opération ?
- Combien d'appels la reprise peut-elle encore effectuer ?
- Que faut-il conserver après un échec ?
- Qui décide si la nouvelle image remplace l'illustration retenue ?
- La réussite signifie-t-elle un fichier valide, une planche complète ou un résultat créatif approuvé par un humain ?

Ces questions expliquent pourquoi ajouter davantage d'agents ne constitue pas, à lui seul, l'étape technique suivante.

## Partir du système qui existe réellement

MAI Comic Studio utilisait déjà .NET, Blazor, les agents conversationnels Agent Framework, des files/jobs Azure, Cosmos DB partitionné par propriétaire et un stockage Blob privé. L'application disposait déjà d'entrées de BD figées, de traces par requête, de nouvelles tentatives d'image bornées, de versions de cases sauvegardées et d'une sélection explicite.

L'évolution ne consistait pas à « remplacer les appels de modèles par un nouveau framework d'orchestration ». Elle consistait à « rendre explicites, persistantes, bornées et observables les décisions de contrôle existantes ».

C'est important pour l'architecture : le harness s'appuie sur la fiabilité déjà présente dans l'application. La persistance, l'autorisation et les nouvelles tentatives ne deviennent pas nouvelles simplement parce qu'on les regroupe sous un autre nom.

## Trois préoccupations, pas une foule d'agents

Le **travail créatif** propose du contenu : une ébauche d'histoire, de la prose, une consigne visuelle reformulée, une illustration.

Le **contrôle d'exécution** détermine ce qui peut s'exécuter : versions d'entrées acceptées, propriété, baux, échéances, réservations d'appels et limites de reprise.

La **qualité et l'acceptation** déterminent ce qui peut être utilisé : validité structurelle, complétude du résultat et sélection humaine. Les futures critiques produites par un modèle doivent servir d'éléments d'appréciation, pas d'autorité.

Le même modèle peut contribuer à plusieurs tâches créatives. Inversement, de nombreuses décisions importantes du harness ne devraient nécessiter aucun modèle. La recomposition à partir des images sélectionnées en est un bon exemple : demander à un LLM de prendre cette décision rendrait une opération déterministe plus lente, plus difficile à reproduire et plus coûteuse.

## Le cheminement technique incrémental

La première décision a été de préserver un parcours vertical fonctionnel. L'application Web garde la responsabilité de l'expérience de création (depuis #147, le Studio conversationnel) ; l'API authentifie et valide ; les workers réalisent les opérations coûteuses mises en file.

La deuxième a été de réutiliser les entrées figées. Le remplacement d'une image de référence dans la bibliothèque du projet ne doit pas modifier silencieusement une exécution déjà acceptée. L'identité de l'instantané, les empreintes des références conservées et les versions de consignes/mises en page rendent cette frontière observable.

La troisième a été d'ajouter une petite politique d'exécution réutilisable plutôt qu'une plateforme abstraite. Un enregistrement persistant suit une planche, un candidat ciblé ou une commande de composition. Il distingue les états en cours, suspendu, en attente de revue, accepté, terminé et nécessitant une intervention.

La quatrième a été de comptabiliser l'autorisation avant de la consommer. Chaque invocation applicative d'un modèle réserve d'abord une unité dans le même agrégat persistant. Si le processus disparaît, la reprise ne remet pas ce compteur à zéro. Cette approche est volontairement prudente : une réservation peut subsister même si la requête n'a jamais quitté le processus.

La cinquième a été de borner le contexte créatif. Une case reçoit le contexte narratif accepté et les identités/références sélectionnées, pas l'historique conversationnel changeant de tout le projet. Une entrée trop volumineuse ou incohérente est rejetée plutôt que résumée silencieusement en une autre instruction créative.

La sixième a été de distinguer un candidat du travail accepté. Produire une nouvelle image ne donne pas au générateur le droit de remplacer l'illustration sélectionnée. Une sélection humaine explicite déclenche une recomposition sans modèle.

Enfin, l'API cloisonnée par propriétaire expose les contrôles. Un opérateur peut examiner les réservations d'appels et les tentatives d'exécution dans la réponse de détail de génération sans les confondre avec l'usage des jetons, des scores de qualité ou une facture. Le volet Web qui les affichait dans l'interface classique a été retiré dans #147 ; l'outil de l'auteur **Détails et traces IA** du Studio, en lecture seule, en montre désormais un résumé replié pour la planche sélectionnée, et la réponse de détail de génération reste la source complète.

L'intégration à l'application actuelle préserve le budget global E05 comme autorité supplémentaire : un registre d'opération ne peut réinitialiser dépenses, reprises ou échéance d'une génération. Les scénarios BD typés E06/E07 et leurs propositions explicites de création restent séparés des entrées d'image immuables (depuis #147, l'éditeur de scénario n'est accessible que dans l'outil de l'auteur **Scénario** du Studio, qui garde disponibles l'édition structurée, les propositions et la relecture consultative ; le Studio travaille aussi sur les scénarios enregistrés via ses intentions bornées et son moteur de changements déterministe). E08 ajoute une relecture facultative consultative dans un contexte distinct ; accepter un conseil enregistre une décision humaine, pas une approbation du scénario ou une autorisation de générer des images. SkiaSharp reste la frontière de rendu déterministe et la télémétrie opérationnelle structurée reste distincte du contenu créatif privé.

## Un scénario concret d'interruption

Prenons une planche de six cases dont la troisième nécessite une image révisée.

L'auteur soumet une seule consigne révisée. Le système fige un candidat, tandis que les six illustrations actuellement sélectionnées et l'ancienne planche composée restent inchangées. Le worker prend la commande en charge, réserve une invocation, génère la troisième illustration et l'enregistre au chemin d'artefact privé immuable propre à cette commande.

Imaginons maintenant que le processus s'arrête après le téléversement de l'image mais avant le point de contrôle du résultat.

Lors d'une nouvelle livraison après expiration du bail, la reprise peut retrouver et décoder exactement cet artefact de commande. Tant qu'il reste des tentatives d'exécution, elle peut enregistrer le candidat sans lancer un autre appel d'illustration. Le candidat attend ensuite une sélection explicite. Le sélectionner recompose la planche à partir des images sauvegardées ; les cinq autres illustrations ne sont pas régénérées.

Ce scénario est couvert par des tests déterministes du worker. Ce n'est pas l'affirmation d'un incident survenu en production.

Une deuxième fenêtre d'interruption est plus difficile : le fournisseur a accepté la requête, mais l'application n'a jamais sauvegardé d'image exploitable. Le harness ne peut pas savoir honnêtement si cette requête a été facturée. La reprise peut nécessiter une nouvelle requête, et la réservation initiale reste consommée. L'implémentation limite donc les nouvelles tentatives plutôt que de promettre une facturation exactement une fois.

Les téléversements d'une planche initiale ont une garantie de reprise plus étroite que les commandes ciblées : les cases dont le point de contrôle est validé sont réutilisables, mais une image téléversée dont le point de contrôle a été perdu peut être redemandée. Expliquer cette asymétrie est plus utile que qualifier l'ensemble du système de « durable » sans précision.

## Pourquoi ces choix dépassent les appels LLM

La valeur ne réside pas dans une nouvelle consigne. Elle réside dans un contrat plus clair autour de l'incertitude créative :

| Préoccupation d'un appel isolé | Décision du harness |
| --- | --- |
| « Réessaie. » | Reprendre l'exécution acceptée, conserver les compteurs, réutiliser les artefacts validés et s'arrêter au plafond. |
| « Utilise la référence du personnage. » | Figer les octets sélectionnés et vérifier leur version de contenu ainsi que leur périmètre propriétaire. |
| « L'image a réussi. » | Distinguer une sortie décodable, la complétude de la planche et une sélection humaine explicite. |
| « Améliore cette scène. » | Générer un candidat sans écraser les autres cases ni l'illustration sélectionnée. |
| « Combien cela a-t-il coûté ? » | Ne rapporter que l'usage disponible du fournisseur ; distinguer les limites prudentes d'appels de la facturation. |
| « Ajoute un agent évaluateur. » | D'abord définir une grille, collecter des éléments indépendants et calibrer les constats par rapport aux humains. |

Un composant créatif probabiliste devient ainsi plus délibérément exploitable par une application. Il ne devient pas déterministe.

## Compromis techniques

L'implémentation ajoute des écritures de persistance avant l'envoi au modèle. Ce surcoût de coordination est volontaire ; ce n'est pas une optimisation de latence démontrée.

Des réservations prudentes peuvent épuiser une limite même si certaines requêtes n'ont jamais atteint le fournisseur. C'est le prix à payer pour ne pas remettre à zéro une consommation incertaine pendant la reprise.

La sélection humaine ajoute une étape intentionnelle. Elle empêche un candidat techniquement valide mais créativement inadapté de remplacer automatiquement le travail sélectionné.

Persister l'état ne crée pas de transaction avec le fournisseur ou la file. Une outbox et des commandes d'intervention plus riches restent à venir.

Le moteur de rendu actuel compose la géométrie des cases et les titres, pas des bulles de dialogue modifiables. L'application ne peut donc pas promettre aujourd'hui une correction du seul dialogue sans nouvel appel d'illustration. La bonne étape suivante est un artefact dialogue/mise en page distinct, pas une affirmation marketing.

Les données actuelles des personnages ne constituent pas encore une bible visuelle complète avec des attributs verrouillés. Les six rôles créatifs proposés sont un modèle utile de responsabilités, pas six agents autonomes déjà déployés.

## Ce qui est étayé aujourd'hui et ce qu'il faut éviter d'affirmer

Le code et les tests étayent la reprise bornée par exécution, les réservations persistantes d'invocations, les entrées de tâche figées, les candidats ciblés, la sélection explicite et la recomposition sans modèle.

Ils n'étayent pas des affirmations d'amélioration de qualité narrative, de cohérence parfaite des personnages, d'économies monétaires, d'évaluation automatique calibrée, de facturation des modèles exactement une fois, d'automatisation complète de bout en bout ou de préparation à la production. Le jeu fixe de 20 briefs d'évaluation du dépôt nécessite encore des résultats réels autorisés et des notes humaines indépendantes.

Le principe directeur est le suivant :

> Un harness d'IA créative ne vise pas d'abord à faire produire davantage au modèle. Il rend explicites ce que le système autorise le modèle à modifier, ce qu'il doit préserver et les moments où un humain doit décider.

Les itérations suivantes doivent gagner des garanties plus fortes, un parcours vertical testé à la fois : véritables bibles versionnées, dépendances explicites des scénarios typés déjà livrés vers les entrées de planche acceptées, composition de texte indépendante, adoption par les étapes du livre, reprise de distribution, puis correction de qualité calibrée et explicitement autorisée. La relecture consultative facultative existe déjà ; la réparation autonome calibrée n'existe pas.
