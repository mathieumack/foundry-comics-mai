# FAQ sur l’IA responsable et la transparence

Langue : [English](responsible-ai.md) | **Français**

## Quel est l’usage prévu ?

Ce dépôt existe exclusivement pour la formation, l’expérimentation et la découverte des services Azure, de Microsoft Foundry et des modèles MAI. Les planches de bande dessinée et les livres illustrés constituent un scénario d’apprentissage pratique, et non un service de publication en production ou un produit commercial.

Il n’est pas destiné à des décisions à fort enjeu, au traitement d’informations sensibles ou à la publication sans surveillance de contenus réels. Aucune adéquation à un usage, certification de conformité ou aptitude à la production n’est affirmée.

## Quels modèles génèrent les contenus ?

`MAI-Thinking-1` prépare les scénarios/distributions de BD et les anciennes ébauches, fournit les conseils éditoriaux explicitement demandés, réécrit les prompts des cases, crée les plans de livres et rédige la prose des chapitres. `MAI-Image-2.7` crée les cases de bande dessinée et les illustrations des chapitres. Kickoff réutilise le déploiement textuel configuré ; il n’ajoute aucun modèle. Consultez l’[architecture](architecture.fr.md#modèles-foundry) pour les versions de modèles configurées et la politique de mise à niveau.

L’application invoque les modèles au moyen d’opérations de service explicites. Elle n’effectue aucune recherche web, ne vérifie pas les faits et ne récupère pas de documents d’ancrage depuis AI Search dans ces flux.

## Quels problèmes peuvent survenir ?

L’assistant BD expérimental (toujours disponible) peut mal router une demande ou poser une question inutile. Son [évaluation d’intentions séparée](assistant-studio-intent-evaluation.fr.md) reste **NO-GO**, pas une certification de sécurité ou d’utilisabilité. Il ne voit ni photos ni pixels, ne génère pas d’illustration, ne sélectionne pas de version, n’approuve et ne supprime aucun fichier via les intentions modèle. Il peut proposer des retouches BD bornées de texte/distribution/référence/disposition ; le serveur valide cibles et révisions attendues et applique uniquement si `ChangePolicy.Decide` retourne `ApplyWithUndo`. Toute autre proposition attend un clic auteur ; retirer un personnage, avec ses liens/dialogues affichés, reste toujours Destructive. La préparation initiale exige le consentement de l’auteur dans la boîte à idées ; toute autre proposition de préparation demande un clic. La préparation est facturable même sans génération d’image.

Les modifications d’apparence ne régénèrent jamais d’image. Une photo peut contredire les consignes écrites ; l’assistant ne peut pas examiner la photo pour résoudre ce conflit. L’interface avertit l’auteur de vérifier la cohérence. Cartes avant/après, impact, états sauvegardés et Undo protégé exposent les retouches, mais l’annulation peut être refusée après des modifications dépendantes et le journal est borné. Lire une relecture n’appelle aucun modèle : créer une revue payante manquante et accepter/ignorer les constats exigent des actions auteur distinctes. Aucun rejeu réel des retouches ni smoke test payant n’a été autorisé ou exécuté ; le corpus synthétique n’est pas une nouvelle preuve de réussite du modèle.

Le 28 décembre 2026, le propriétaire a changé la décision de déploiement pour activer par défaut le Studio implémenté malgré ce NO-GO historique, puis supprimé l’interrupteur de déploiement obsolète pour le rendre disponible sans condition. Ce n’est ni une nouvelle évaluation réussie, ni une affirmation d’aptitude à la production, ni l’autorisation d’une autre campagne de modèle réel ou d’un smoke test payant. Les éditeurs classiques et parcours livre restent disponibles tant que la parité Studio est incomplète. Le contexte serveur issu du principal et du projet impose l’accès aux données indépendamment de la qualité des refus du modèle ; ce n’est ni le contexte natif Agent Framework ni une garantie de sécurité absolue. Ouvrir narration/export est une action d’interface, pas une génération payante contrôlée par le modèle. Aucune conversation, aucun jeton ni aucune image de référence ne sont persistés dans le stockage du navigateur ; la préférence locale de thème reste séparée.

Seuls un résumé borné du texte enregistré, les sélections de contexte validées, le message courant et jusqu’à huit tours terminés sont envoyés au modèle textuel privé existant. L’historique ancien est retiré pour respecter la limite d’entrée ; images, fichiers de référence et projets étrangers ne sont pas envoyés. Les échanges sont dans le document existant du projet du propriétaire (64 tours/256 Kio), pas dans les traces IA, journaux applicatifs ou télémétrie. Effacer la conversation est irréversible et n’annule ni préparation ni tâche existante. La suppression du projet l’efface. Utilisez du contenu synthétique non sensible. Les vérifications avec auteurs réels, lecteur d’écran, charge distribuée et smoke test réel idée-vers-BD-préparée restent non vérifiées.

- Le texte peut contenir des faits inventés, des stéréotypes, des biais, des contradictions ou des éléments inappropriés.
- Les images peuvent présenter des erreurs visuelles, du contenu non souhaité, des inscriptions illisibles ou des personnages incohérents.
- Les images de référence guident l’identité des personnages de BD et des personnages liés aux chapitres de livres, sans en garantir la fidélité.
- Le contexte des chapitres favorise la continuité sans l’assurer ; les textes et images conservés peuvent devenir incohérents après des modifications du plan.
- Les résultats peuvent ressembler à des œuvres ou à des marques protégées. Ni l’application ni sa licence MIT ne garantissent de droits sur les contenus générés.
- La disponibilité, la latence, les quotas, les paramètres par défaut des modèles et leur comportement peuvent changer. Les mises à niveau automatiques des versions de modèles peuvent modifier les résultats.

Examinez chaque résultat avant de l’utiliser ou de le partager. Ne considérez pas les contenus générés comme une autorité factuelle ni comme un remplacement du jugement professionnel.

## Quels contrôles de sécurité des contenus sont présents ?

Les déploiements de modèles Bicep sélectionnent la politique RAI `GuardrailNoLimits`. La présence ou le nom d’une politique ne prouve pas l’existence d’une solution complète de modération ou de conformité ; examinez la politique réelle et les paramètres de service applicables avant d’organiser un atelier.

Le worker de génération de planches reconnaît les rejets d’images liés à la sécurité des contenus, enregistre une erreur au niveau de la case et compose une image de remplacement plutôt que de remplacer silencieusement l’image rejetée. Les erreurs techniques suivent un autre parcours d’échec et de nouvelle tentative. La génération de chapitres enregistre séparément les erreurs de prose et d’image.

L’approbation du storyboard par l’auteur enregistre l’autorisation d’illustrer des révisions précises ; ce n’est pas une décision de modération. Il n’existe aucun service distinct de modération/approbation humaine, aucune chaîne complète de modération, aucune vérification des droits ni aucun système de gestion des abus. Ne contournez pas les protections des services. Ces comportements d’exemple ne doivent pas être considérés comme des contrôles de sécurité pour la production.

## Qu’autorise « Tout préparer avec MAI » ?

Pour les BD, dans l’assistant, **Tout préparer avec MAI** lance une préparation textuelle durable : une proposition du créateur avec au plus une réparation de format, puis l’enregistrement atomique automatique des personnages, du scénario et d’un storyboard initial **non approuvé** lorsque l’atelier n’a pas de modifications non enregistrées et que les entrées sauvegardées correspondent encore. Cette action n’autorise pas d’appels d’images payants, ne demande ni relecture facultative ni variantes, ne certifie pas la qualité et ne crée ni bible visuelle ni faits de continuité. Les contrôles structurels des personnages, noms et références et la disposition déterministe ne sont pas des évaluations calibrées de la qualité narrative, de la fidélité des identités ou de la sécurité.

Pour un livre sans chapitres, la même action autorise un seul appel textuel de planification, sans réparation : le plan, au plus six nouveaux personnages, leurs apparitions et les scènes à illustrer sont appliqués atomiquement. Les noms fournis par l’idée sont conservés ; sinon le modèle les invente. Aucun texte de chapitre ni aucune image n’est généré à cette étape. **Rédiger et illustrer le livre** lance ensuite la séquence existante de rédaction/illustration, utilisant seulement les photos disponibles des personnages liés à chaque image. Sans photo, les apparences peuvent varier. Une sortie invalide ou refusée et des modifications concurrentes n’appliquent pas partiellement la préparation. Un réessai explicite peut occasionner de nouveaux frais textuels ; les livraisons réservées ne promettent ni une facturation exactement une fois ni une reprise complète après perte de processus.

Avant qu’une planche existe, la carte de préparation permet à l’auteur de relire le scénario, d’ajuster le storyboard, d’enregistrer les noms et d’ajouter des références. **Illustrer la planche** approuve explicitement les révisions affichées du scénario/storyboard et soumet l’illustration guidée. Une confirmation intégrée nomme les personnages sans photo et permet de continuer malgré les variations visuelles possibles ; les photos sont facultatives, pas une garantie de qualité. Les modifications non enregistrées, les opérations en cours et les révisions obsolètes bloquent la soumission avec des raisons visibles. Consultez le [parcours fonctionnel](functional-guide.fr.md#tout-préparer-avec-mai).

La préparation peut occasionner des frais de modèle textuel même si aucune image n’est demandée ou aucun résultat exploitable n’est enregistré. Une tentative en échec, expirée, refusée, obsolète ou inconnue n’applique pas partiellement les personnages, le scénario ou le storyboard. `Unknown` peut signifier qu’un appel fournisseur a été accepté ou facturé avant la perte de sa réponse ou de son enregistrement. Une nouvelle tentative explicite de Kickoff terminal non appliqué à la révision 0 accorde une nouvelle étape bornée et peut occasionner d’autres appels ; remettre en file la même étape réservée ne rejoue pas un appel de modèle. Les réservations d’appels de préparation sont distinctes du budget/registre d’exécution de planche : ce ne sont ni des prix, ni des économies, ni une promesse de facturation exactement une fois. Ce sont des limites d’implémentation, pas une vérification en conditions réelles de la facturation ou de la qualité des sorties.

## Quelles données sont envoyées et stockées ?

Les idées d’histoires, prompts, éléments de contexte créatif et références sélectionnées sont envoyés aux services de modèles Azure configurés selon les besoins. Les requêtes de prose de livre incluent le plan global enregistré et la prose des chapitres précédents. Les illustrations transmettent la scène enregistrée et une fiche de référence facultative contenant seulement les photos des personnages liés ; les photos non liées sont exclues. Sans liens ou photos, le parcours textuel existant est conservé.

La préparation textuelle Kickoff des BD transmet uniquement l’idée/brief, le contexte de direction artistique enregistré et les identifiants/noms des personnages existants, sans photos, octets de référence ni identifiants de propriétaire/projet. Pour les livres, l’idée est lue depuis le projet à l’exécution et envoyée avec le contexte créatif et au plus 32 noms/identifiants existants, jamais avec les photos. Le message en file et le nouveau point de contrôle d’appel ne conservent pas une deuxième copie de l’idée. La distribution/proposition et les points de contrôle restent dans le projet, dans le périmètre du propriétaire. Les références PNG/JPEG téléversées n’entrent dans le parcours d’illustration ultérieur qu’après l’action finale explicite de l’auteur ; elles ne sont pas renvoyées à la préparation textuelle. Ne téléversez que des images que vous êtes autorisé à traiter.

Cosmos DB stocke les projets, personnages, plans, textes, prompts, états, erreurs et références d’artefacts, dans le périmètre de leur propriétaire. Blob Storage contient les références téléversées et les PNG générés. Les files d’attente transportent les identifiants de génération et les métadonnées de propriété et de routage. La télémétrie et les exceptions peuvent contenir des identifiants opérationnels ; examinez la journalisation et les accès avant d’utiliser des données réelles.

Utilisez des données synthétiques et non sensibles. Ne téléversez pas de secrets, de données personnelles, de documents confidentiels ni de contenus tiers sans autorisation. Consultez les conditions applicables des services Azure et des modèles concernant le traitement, la rétention et les engagements régionaux ; le dépôt ne fournit aucune promesse supplémentaire de résidence des données.

## Quelles données la dictée traite-t-elle ?

La voix est une donnée personnelle. Activer **Dicter** envoie explicitement un court enregistrement à MAI-Transcribe via le backend authentifié, pour les BD et les livres. Les noms de personnages et mots du titre peuvent servir d’indices de reconnaissance ; les livres ajoutent les mots du contexte créatif et des titres de chapitres. Utilisez uniquement des données pédagogiques synthétiques et autorisées. Le modèle peut mal reconnaître les noms, la ponctuation et le sens ; l’auteur relit le brouillon inséré avant de sauvegarder ou générer. La dictée n’est pas une commande vocale et ne soumet ni n’approuve de travail.

Le micro n’est actif que pendant l’enregistrement visible (cinq minutes au plus) et chaque piste est arrêtée à l’arrêt/navigation/destruction/`pagehide`. L’application ne stocke ni l’audio ni les transcriptions retournées dans Blob, Cosmos, le stockage navigateur, des caches ou la télémétrie. Un échec récupérable conserve uniquement l’audio en mémoire du navigateur pour réessayer, au plus dix minutes ; réussite, abandon et navigation le suppriment. Une sauvegarde explicite normale du brouillon inséré utilise la persistance existante de projet/scénario/chapitre.

La [documentation de confidentialité de transcription rapide Azure](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/speech-service/speech-to-text/data-privacy-security#fast-transcription) indique que l’audio et les transcriptions ne sont pas conservés après la réponse et que le traitement reste dans la région ou zone de données de la ressource. Vérifiez les conditions applicables et la disponibilité avant usage ; ce dépôt ne les certifie pas indépendamment. Les journaux/métriques Speech ne contiennent que résultats, codes HTTP, durées et métadonnées sûres de cycle. N’ajoutez pas de journalisation des corps de requêtes et n’inspectez pas les enregistrements pour diagnostiquer. Consultez les [vérifications de déploiement](deployment.fr.md#dictée-vocale) pour les contrôles réels non prouvés par les tests unitaires.

## Quelles données la narration traite-t-elle ?

Activer **Écouter la planche**, **Écouter la case N** ou **Écouter le chapitre** transmet seulement les descriptions/lettrages enregistrés de l'auteur ou l'en-tête/la prose du chapitre à la ressource Speech privée dans sa région configurée. Le backend construit le texte depuis les données du propriétaire authentifié, pas depuis un champ textuel client. Il n'effectue ni analyse d'image ni appel LLM supplémentaire pour écrire une narration ; les prompts techniques et métadonnées de rédaction du livre sont exclus.

La mention visible **Voix de synthèse (MAI Voice), générée par IA** signale une voix synthétique. [MAI-Voice-2.1/Flash](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/mai-voices) est une **préversion publique, sans SLA, non recommandée pour la production**. La voix préconstruite Harper, de style narrateur par défaut, n'est pas une voix personnelle clonée ; clonage, consignes vocales à accès limité et voix distinctes par personnage sont hors périmètre. Prononciation, rythme et qualité expressive nécessitent encore une évaluation humaine.

La [documentation Azure de confidentialité de synthèse temps réel](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/speech-service/text-to-speech/data-privacy-security#data-storage-and-retention) indique que le texte n'est ni conservé ni stocké et que l'audio généré en temps réel n'est pas stocké. Il ne s'agit pas de l'API batch/Long Audio. L'application ne persiste aucun audio dans Blob, Cosmos ou le stockage navigateur ; passages/URL d'objet en mémoire de session sont supprimés à la navigation/destruction. Seule la vitesse est enregistrée localement. Journaux, traces et métriques excluent texte de narration, SSML et audio ; les compteurs enregistrent uniquement résultats/nombres de caractères et latence. Vérifiez les conditions applicables et les obligations locales de mention de voix synthétique ; ce dépôt ne certifie indépendamment ni la rétention du service ni la conformité juridique.

## Quelles traces de génération et données d’utilisation sont conservées ?

Chaque requête d’image ou de texte peut conserver son fournisseur, le nom du modèle ou du déploiement configuré, l’opération, un identifiant de requête ou de corrélation ne contenant pas de données sensibles, les heures UTC de début et de fin, la durée, le résultat et les nombres de tokens d’entrée, de sortie et totaux fournis par le fournisseur. Les traces d’images incluent également le nombre d’images demandé et leurs dimensions. La réécriture des prompts, les ébauches structurées d’histoires, la planification des livres, la prose des chapitres et les illustrations sont suivies séparément, y compris les nouvelles tentatives lorsqu’elles sont capturées.

Le petit indicateur d’IA à côté du contenu généré ouvre les détails au survol, au focus clavier ou au toucher. `Provider-reported` signifie que la réponse du modèle a fourni les données d’utilisation, et non que l’application a vérifié la facturation de manière indépendante. Les compteurs indisponibles restent inconnus, jamais à zéro ; une image peut plutôt afficher son nombre et sa taille. Des compteurs partiels n’impliquent pas un total connu. Le contrat distingue les estimations d’utilisation, mais aucune estimation n’est actuellement produite. Les données d’utilisation ne constituent ni un devis ni un registre de facturation.

Les enregistrements de traces ne contiennent **pas** de clés API, de jetons d’accès, d’en-têtes d’autorisation, de points de terminaison, de réponses brutes du fournisseur ni de raisonnement caché ou interne. Seules les métadonnées de réponse explicitement autorisées sont conservées ; le stockage existant des prompts par propriétaire reste inchangé. Les échecs de capture des métadonnées n’entraînent pas délibérément l’abandon d’un contenu généré par ailleurs exploitable.

Cosmos conserve les traces avec le projet, la case, le plan ou le chapitre de leur propriétaire. Une régénération peut conserver plusieurs enregistrements de requêtes, et la modification d’un texte n’efface pas l’historique de l’appel initial au modèle et n’implique pas que le texte modifié soit une sortie d’IA inchangée. La suppression définitive du projet retire ses traces et les fichiers annexes d’ébauche liés, ainsi que les autres artefacts.

Avant qu’un brouillon ne devienne un projet ou une planche, la trace de son ébauche est stockée dans un fichier annexe Blob privé, propre au propriétaire. L’API authentifiée résout son identifiant opaque lors de l’enregistrement du brouillon ; les nombres de tokens fournis par le navigateur ne sont pas acceptés comme des données d’utilisation du fournisseur. Les fichiers annexes d’ébauches abandonnées n’expirent pas automatiquement : supprimez l’environnement pour supprimer ces enregistrements non rattachés. Les autres traces enregistrées n’expirent pas non plus automatiquement ; il faut supprimer le projet ou l’environnement. Examinez ce modèle de rétention avant les ateliers et n’insérez jamais de données sensibles dans les prompts ou les images de référence.

## Qui peut accéder aux artefacts ?

L’application déduit le propriétaire à partir de l’authentification et utilise des requêtes Cosmos partitionnées par propriétaire ainsi que des chemins d’artefacts propres au propriétaire. Les téléchargements passent par l’API ; l’application ne publie pas de liens anonymes vers les blobs. Les services de données et de modèles du backend utilisent des points de terminaison privés et une identité managée.

Il ne s’agit pas d’une certification de sécurité ni d’un substitut à l’examen des [frontières de confiance et limites réelles](architecture.fr.md#identité-et-secrets). Protégez les comptes d’atelier et les accès Azure. Ne publiez pas de sorties de déploiement ni d’informations d’identification dans les retours.

## Qui paie, exploite et prend en charge l’environnement ?

L’utilisateur ou l’organisation qui déploie est responsable des frais Azure, des quotas, des conditions des services, de la supervision, des autorisations et du nettoyage. Certaines ressources engendrent des frais même lorsqu’elles sont inactives. Consultez les [prérequis](requirements.fr.md) et la [suppression des ressources](deployment.fr.md#supprimer-un-environnement).

Il s’agit d’un projet communautaire indépendant, et non d’une offre officiellement prise en charge par Microsoft. Aucune garantie, aucun engagement de support ou de disponibilité, ni aucun accord de niveau de service n’est fourni.

## Quel est le lien entre l’avertissement pédagogique, le droit d’auteur et la licence MIT ?

Le fichier [LICENSE](../LICENSE) à la racine contient l’autorisation standard MIT, l’obligation d’attribution, l’exclusion de garantie et la limitation de responsabilité, avec `Copyright (c) 2026 MACK Mathieu`.

La mention d’un usage exclusivement pédagogique décrit la finalité du dépôt et l’usage prévu par les mainteneurs. Elle n’impose aucune restriction de licence supplémentaire : les autorisations MIT, y compris commerciales, restent inchangées. Ne présentez pas MIT comme une licence non commerciale.

Conservez la notice MIT et les attributions tierces applicables lors de la redistribution de copies ou de parties substantielles. Certains en-têtes existants du code source ou de l’infrastructure mentionnent Microsoft Corporation ; conservez les notices existantes au lieu de revendiquer la propriété de contenus tiers. Ces notices n’impliquent pas que Microsoft approuve ou prend en charge ce dépôt dans son ensemble.

Les dépendances, les services Azure, les modèles, les marques, les références téléversées et les contenus générés peuvent être soumis à des conditions ou à des droits distincts. MIT s’applique aux éléments du dépôt couverts par cette licence ; elle ne transfère pas les droits de propriété intellectuelle de tiers et ne remplace pas les conditions des services. Les noms Microsoft, Azure, Foundry et MAI restent soumis aux droits de leurs propriétaires.

## Que doit vérifier la personne qui anime un atelier ?

1. Utiliser un environnement de formation jetable, des comptes autorisés et des données synthétiques.
2. Confirmer l’accès aux modèles, les quotas, la configuration des politiques, les budgets et les autorisations des participants.
3. Expliquer quels traitements se poursuivent en arrière-plan et lesquels nécessitent que la page reste ouverte.
4. Examiner les contenus générés et les références sous l’angle de leur caractère approprié, de la confidentialité, des affirmations factuelles et des droits.
5. Éviter d’inclure des données privées ou les sorties complètes de l’environnement Azure dans les journaux, captures d’écran ou issues.
6. Supprimer l’environnement et examiner les ressources restantes après l’exercice.
