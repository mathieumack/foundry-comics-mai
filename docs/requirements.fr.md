# Prérequis

Langue : [English](requirements.md) | **Français**

Cet environnement est destiné exclusivement à la formation et à la découverte des services Azure et des modèles MAI. Lisez l’[avertissement pédagogique et la FAQ sur la transparence](responsible-ai.fr.md) avant de provisionner les ressources.

## Outils locaux

- [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0)
- [PowerShell 7](https://learn.microsoft.com/powershell/)
- [Docker](https://docs.docker.com/get-docker/)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- [Azure Developer CLI](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd)
- Git

`azd` utilise des builds de conteneurs distants, mais Docker reste utile pour valider les conteneurs localement.

La configuration de GitHub Actions nécessite également [GitHub CLI](https://cli.github.com/) en local. Le workflow installe .NET 10 et azd, et authentifie azd et Azure CLI avec OIDC. Les correspondances de paramètres pour la configuration du pipeline sont maintenues dans `infra/main.parameters.json`, à côté de `infra/main.bicepparam` ; voir le [déploiement](deployment.fr.md#configurer-github-actions).

La validation des pull requests et la préparation de Copilot via GitHub Actions sont des workflows distincts, sans informations d’identification, qui utilisent .NET 10, PowerShell et Azure CLI/Bicep sur Ubuntu. Ils ne nécessitent ni environnement azd ni connexion Azure. Consultez le [développement avec les agents](agent-development.fr.md#configuration-et-validation) pour les limites de l’environnement d’exécution et la configuration des vérifications obligatoires.

```powershell
dotnet --version
pwsh --version
docker version
az version
azd version
```

## Accès à Azure

Vous avez besoin d’un abonnement Azure et d’un locataire Microsoft Entra dans lesquels vous pouvez créer les ressources déclarées dans `infra/main.bicep` et les attributions de rôles. Par défaut, le déploiement crée ou met également à jour une application Entra au moyen de l’extension Bicep Microsoft Graph, ce qui nécessite les autorisations Graph correspondantes.

Vous pouvez aussi définir `EXISTING_ENTRA_CLIENT_ID` pour réutiliser une application d’authentification préconfigurée dans le locataire du déploiement. Les deux modules Graph sont alors ignorés : l’identité de déploiement n’a donc pas besoin de droits de gestion des applications Graph. Un administrateur autorisé doit configurer séparément l’étendue d’API, les autorisations et le consentement, ainsi que les URI de redirection SPA. L’URI d’identificateur d’API est par défaut `api://comics-<environment-name>` ; utilisez `EXISTING_ENTRA_API_AUDIENCE` pour une autre URI. Consultez la [gestion de l’application d’authentification](deployment.fr.md#choisir-la-gestion-de-lapplication-dauthentification) pour le contrat à respecter et la configuration du déploiement continu (CD).

Les politiques de votre organisation peuvent exiger qu’un administrateur accorde ces capacités. Le déploiement n’accepte pas de secret client comme solution de remplacement.

## Région et capacité des modèles

La région principale par défaut est `swedencentral`. Static Web Apps est explicitement provisionné dans `westeurope`, et non dans la région principale. Avant le provisionnement, confirmez que l’abonnement et la région cibles prennent en charge :

- `MAI-Thinking-1`, version `2026-06-01`, avec une capacité `GlobalStandard` de 500.
- [`MAI-Image-2.7` (préversion)](https://learn.microsoft.com/fr-fr/azure/foundry/foundry-models/how-to/use-foundry-models-mai-image), version `2026-11-02`, avec une capacité `GlobalStandard` de 2.
- Azure AI Search Standard, Azure SignalR Service Standard, Azure Service Bus Premium, Cosmos DB, Container Apps, Container Registry Premium et les types de points de terminaison privés requis. Service Bus Premium est nécessaire, car ce déploiement désactive l’accès public et utilise un point de terminaison privé.

La disponibilité au catalogue ne réserve pas de capacité. Confirmez séparément les quotas des modèles dans Microsoft Foundry ou au moyen de votre procédure de gestion des quotas Azure. Si une version de modèle ou une capacité n’est pas disponible, modifiez et validez les définitions de modèles Bicep avant le provisionnement.

Les Studios BD et livre sont toujours disponibles (aucun drapeau de déploiement) et réutilisent le déploiement textuel `MAI-Thinking-1` existant ; ils n’ajoutent ni modèle ni ressource Azure. Cela suit les décisions du propriétaire du 28 décembre 2026 malgré l’[évaluation historique des intentions toujours NO-GO](assistant-studio-intent-evaluation.fr.md), pas une nouvelle évaluation réussie. Depuis #147, le Studio est la seule surface Web de création et de modification : les éditeurs classiques qu’il remplace sont retirés, et les parcours qu’il ne remplace pas restent accessibles sous forme d’[outils ciblés de l’auteur](functional-guide.fr.md#utiliser-les-outils-de-lauteur) et d’éditeur de lettrage conservé. Consultez les [drapeaux produit](deployment.fr.md#activation-du-studio-et-capacités-produit). Aucune nouvelle évaluation réelle ni aucun smoke test payant n’a été autorisé pour l’activation.

La dictée des BD et livres utilise `MAI-Transcribe-2.5` via l’API de transcription rapide, pas un nouveau déploiement de modèle. Le compte Foundry privé/sous-domaine personnalisé existant et l’identité managée de l’API sont réutilisés, sans clé. La région par défaut `swedencentral` est compatible ; la [garde régionale et les paramètres](deployment.fr.md#dictée-vocale) désactivent la fonction ailleurs. Vérifiez disponibilité/statut de préversion, quotas (600 requêtes/minute, 100 heures d’audio/jour par défaut documenté) et tarifs avant un atelier. Tests unitaires/compilation ne prouvent pas le RBAC Speech réel, la forme du bearer, le routage privé, les limites d’envoi de l’ingress ni la qualité de reconnaissance. La capture du micro nécessite une origine sécurisée et AudioWorklet.

La narration à la demande de planches, cases et chapitres enregistrés utilise le même compte privé et la même identité avec `MAI-Voice-2.1-Flash` par défaut ; `MAI-Voice-2.1` est configurable. Aucun déploiement de modèle ni nouvelle dépendance n'est nécessaire. Le spike réel du compte privé a établi le parcours REST Entra simple et le rôle existant **Cognitive Services User**, avec un MP3 Harper français lisible. La [garde régionale et les paramètres de narration](deployment.fr.md#narration-vocale) activent l'audio uniquement dans quatorze régions compatibles. Il s'agit d'une préversion publique sans SLA, non recommandée pour la production. L'application entièrement déployée, un lecteur d'écran réel et Safari/iOS nécessitent encore des contrôles distincts.

## Principal de déploiement

`DEPLOYER_PRINCIPAL_ID` est obligatoire, car Bicep accorde à l’utilisateur qui déploie un accès au plan de données des ressources provisionnées. Pour un utilisateur interactif Azure CLI :

```powershell
$principalId = az ad signed-in-user show --query id --output tsv
azd env set DEPLOYER_PRINCIPAL_ID $principalId
```

Pour l’automatisation, utilisez l’ID d’objet du principal de service de déploiement ou de l’identité de charge de travail, et assurez-vous qu’il dispose d’autorisations de déploiement équivalentes.

## Coût et aptitude à la production

L’environnement crée des déploiements de modèles d’IA facturables, AI Search Standard, SignalR Service Standard, Service Bus Premium, Container Registry Premium, des ressources réseau, du stockage, Cosmos DB, de la supervision et trois Container Apps Jobs événementiels : génération de planches, génération de plans de livres et préparation textuelle de BD. Consultez les tarifs et quotas Azure en vigueur avant le déploiement.

Créez un budget et des alertes de coût, utilisez des données de formation non sensibles et prévoyez la suppression de l’environnement. Les jobs événementiels peuvent descendre à zéro instance, mais cela ne rend pas l’ensemble de l’environnement gratuit lorsqu’il est inactif. AI Search et l’hôte de capacités Foundry sont provisionnés, même si les flux de génération actuels n’utilisent ni recherche documentaire ni orchestration par des agents hébergés.

Le dépôt n’est pas destiné à un usage en production. La suppression confirmée d’un projet retire toutes les versions de blobs stockées, et le déploiement désactive la suppression réversible des blobs : les artefacts des projets supprimés ne peuvent donc pas être récupérés via le compte de stockage de l’application. Toute adaptation indépendante nécessiterait sa propre évaluation de la sécurité des contenus, de l’entrée réseau privée, de CORS, de la disponibilité, de la sauvegarde et de la rétention, des alertes, des limites de débit, de la modération des images et des politiques de cycle de vie. La licence MIT n’accorde aucune garantie ni assurance d’aptitude à la production.
