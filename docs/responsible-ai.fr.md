# FAQ sur l’IA responsable et la transparence

Langue : [English](responsible-ai.md) | **Français**

## Quel est l’usage prévu ?

Ce dépôt existe exclusivement pour la formation, l’expérimentation et la découverte des services Azure, de Microsoft Foundry et des modèles MAI. Les planches de bande dessinée et les livres illustrés constituent un scénario d’apprentissage pratique, et non un service de publication en production ou un produit commercial.

Il n’est pas destiné à des décisions à fort enjeu, au traitement d’informations sensibles ou à la publication sans surveillance de contenus réels. Aucune adéquation à un usage, certification de conformité ou aptitude à la production n’est affirmée.

## Quels modèles génèrent les contenus ?

`MAI-Thinking-1` prépare les ébauches structurées de bandes dessinées, réécrit les prompts des cases, crée les plans de livres et rédige la prose des chapitres. `MAI-Image-2.5-Pro` crée les cases de bande dessinée et les illustrations des chapitres. Consultez l’[architecture](architecture.fr.md#modèles-foundry) pour les versions de modèles configurées et la politique de mise à niveau.

L’application invoque les modèles au moyen d’opérations de service explicites. Elle n’effectue aucune recherche web, ne vérifie pas les faits et ne récupère pas de documents d’ancrage depuis AI Search dans ces flux.

## Quels problèmes peuvent survenir ?

- Le texte peut contenir des faits inventés, des stéréotypes, des biais, des contradictions ou des éléments inappropriés.
- Les images peuvent présenter des erreurs visuelles, du contenu non souhaité, des inscriptions illisibles ou des personnages incohérents.
- Les images de référence guident l’identité des personnages de bande dessinée, sans en garantir la fidélité.
- Le contexte des chapitres favorise la continuité sans l’assurer ; les textes et images conservés peuvent devenir incohérents après des modifications du plan.
- Les résultats peuvent ressembler à des œuvres ou à des marques protégées. Ni l’application ni sa licence MIT ne garantissent de droits sur les contenus générés.
- La disponibilité, la latence, les quotas, les paramètres par défaut des modèles et leur comportement peuvent changer. Les mises à niveau automatiques des versions de modèles peuvent modifier les résultats.

Examinez chaque résultat avant de l’utiliser ou de le partager. Ne considérez pas les contenus générés comme une autorité factuelle ni comme un remplacement du jugement professionnel.

## Quels contrôles de sécurité des contenus sont présents ?

Les déploiements de modèles Bicep sélectionnent la politique RAI `GuardrailNoLimits`. La présence ou le nom d’une politique ne prouve pas l’existence d’une solution complète de modération ou de conformité ; examinez la politique réelle et les paramètres de service applicables avant d’organiser un atelier.

Le worker de génération de planches reconnaît les rejets d’images liés à la sécurité des contenus, enregistre une erreur au niveau de la case et compose une image de remplacement plutôt que de remplacer silencieusement l’image rejetée. Les erreurs techniques suivent un autre parcours d’échec et de nouvelle tentative. La génération de chapitres enregistre séparément les erreurs de prose et d’image.

Il n’existe aucun service applicatif d’approbation humaine, aucune chaîne complète de modération, aucune vérification des droits ni aucun système de gestion des abus. Ne contournez pas les protections des services. Ces comportements d’exemple ne doivent pas être considérés comme des contrôles de sécurité pour la production.

## Quelles données sont envoyées et stockées ?

Les idées d’histoires, prompts, éléments de contexte créatif et références sélectionnées sont envoyés aux services de modèles Azure configurés selon les besoins. Les requêtes de prose de livre incluent le plan global enregistré et la prose des chapitres précédents. Les illustrations de chapitres utilisent actuellement des prompts textuels, et non des fiches de référence.

Cosmos DB stocke les projets, personnages, plans, textes, prompts, états, erreurs et références d’artefacts, dans le périmètre de leur propriétaire. Blob Storage contient les références téléversées et les PNG générés. Les files d’attente transportent les identifiants de génération et les métadonnées de propriété et de routage. La télémétrie et les exceptions peuvent contenir des identifiants opérationnels ; examinez la journalisation et les accès avant d’utiliser des données réelles.

Utilisez des données synthétiques et non sensibles. Ne téléversez pas de secrets, de données personnelles, de documents confidentiels ni de contenus tiers sans autorisation. Consultez les conditions applicables des services Azure et des modèles concernant le traitement, la rétention et les engagements régionaux ; le dépôt ne fournit aucune promesse supplémentaire de résidence des données.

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
