# Développement avec les agents GitHub Copilot

Langue : [English](agent-development.md) | **Français**

Ce dépôt versionne les consignes aux agents pour que les sessions de développement GitHub ne dépendent pas des extensions VS Code, compétences personnelles ou configurations Azure locales d'un contributeur. Les agents de développement Copilot sont distincts des agents Microsoft Agent Framework exécutés par l'application.

Le [catalogue des rôles créatifs](creative-harness.fr.md#catalogue-des-rôles-créatifs--la-réalité-avant-les-étiquettes) relie les responsabilités de Story Architect, Script Writer, Storyboard Director, Visual Director, Image Generator et Quality Evaluator au code existant et aux manques explicites. Ce ne sont ni six profils Copilot supplémentaires ni six agents autonomes déjà déployés. Lisez le [guide de construction du harness](creative-harness.fr.md) avant d'étendre le contrôle d'exécution ; un fichier de consigne seul n'est pas un agent implémenté.

## Carte de configuration

| Mécanisme | Responsabilité |
| --- | --- |
| [Instructions globales](../.github/copilot-instructions.md) | Invariants concis de responsabilité, sécurité, documentation et validation à l'échelle du dépôt. |
| [Instructions par chemin](../.github/instructions) | Règles Web, API, workers, Shared, infrastructure/automatisation et tests appliquées aux fichiers concernés, quel que soit le spécialiste choisi. |
| [Agents personnalisés](../.github/agents) | Rôles spécialisés bornés avec accès explicite aux outils. |
| [Compétences](../.github/skills) | Procédures à la demande réutilisées par Copilot et les spécialistes. |
| [Modèle de tâche de développement](../.github/ISSUE_TEMPLATE/coding-task.yml) | Résultats observables, critères d'acceptation, périmètre, dépendances, vérifications, documentation et contraintes. |
| [Workflow de validation](../.github/workflows/validate.yml) | Compilation, tests, compilation Bicep et contrôle des liens locaux sans identifiants. |
| [Préparation de Copilot](../.github/workflows/copilot-setup-steps.yml) | Préparation des outils et restauration des dépendances des sessions d'agents basées sur GitHub Actions. |

Conservez les règles obligatoires dans les instructions, les procédures dans les compétences et les frontières des rôles dans les profils d'agents. Évitez de recopier l'architecture dans chaque profil.

## Politique linguistique

Utilisez l'anglais pour la gouvernance et la coordination technique : titres et descriptions d'issues/PR, code et commentaires, messages de commit, descriptions/instructions des agents et consignes de contribution. La documentation publiée dans `docs/` constitue l'exception bilingue : conservez chaque chemin anglais et une page adjacente `.fr.md` ou `.fr.html` avec un contenu français équivalent et une navigation réciproque. Mettez les deux versions à jour ensemble, y compris les avertissements, exemples, limites techniques et liens d'ancres traduites ; partagez les ressources binaires/diagrammes plutôt que les dupliquer inutilement. La version française du présent guide explique la politique de contribution en anglais sans la modifier.

Utilisez les champs anglais du modèle de tâche et identifiez les deux versions documentaires dans la tâche. Ne réécrivez pas les issues ou commits historiques uniquement pour appliquer cette politique.

## Choisir un agent

Utilisez Copilot ordinaire comme responsable de fonctionnalité pour les évolutions transversales. Sélectionnez un spécialiste lorsque l'essentiel de la tâche relève de son périmètre :

| Profil | À utiliser pour | Compétences associées |
| --- | --- | --- |
| [Frontend](../.github/agents/frontend.agent.md) | Blazor, état de l'éditeur, clients API, accessibilité, rendu et téléchargements. | Développement et vérification frontend. |
| [Backend](../.github/agents/backend.agent.md) | HTTP, persistance, mise en file, contrats, reprise des workers et états. | Développement ; modifications de génération si des fournisseurs sont concernés. |
| [Generation](../.github/agents/generation.agent.md) | Microsoft Agent Framework, consignes, sorties structurées, intégration fournisseur et traces. | Développement et modifications de génération. |
| [Infrastructure](../.github/agents/infrastructure.agent.md) | Graphe Bicep actif, hooks azd, identité, réseau et configuration de déploiement. | Déploiement et documentation. |
| [Documentation](../.github/agents/documentation.agent.md) | Guides canoniques, diagrammes et cohérence entre code et documentation. | Documentation. |

Le profil Documentation possède des outils de lecture/recherche/édition, mais pas de shell. Son responsable de fonctionnalité exécute la validation des liens. Les profils d'implémentation disposent du shell pour la validation ; ce n'est pas un bac à sable de sécurité et leurs listes d'outils ne définissent pas des frontières d'édition du système de fichiers.

Pour les changements du harness, le responsable intègre la politique Shared à la persistance API/worker et à l'observabilité Web. Backend possède les prises en charge/réservations persistantes et les commandes humaines explicites ; Generation possède le comportement des contrats créatifs/fournisseurs, jamais l'autorité d'approbation ; Frontend affiche l'état faisant autorité sans déduire une acceptation de `Completed` ; Documentation distingue les capacités implémentées, les expérimentations et les futurs rôles. Aucun profil ne doit remettre à zéro les budgets persistés, effacer l'illustration sélectionnée ou étendre silencieusement le périmètre narratif pour faire réussir une exécution.

Tous les profils omettent une surcharge de modèle afin de respecter la configuration par défaut de la session. Aucun profil n'exige d'extension locale ou de serveur MCP. Ajoutez des intégrations externes seulement lorsqu'une tâche les exige réellement, avec des outils minimaux et un accès approuvé.

### Sous-agents

Un sous-agent est une délégation bornée dans une session, pas une deuxième issue GitHub ou un coordinateur automatique entre PR. La configuration des agents personnalisés GitHub prend en charge l'alias d'outil `agent` pour la délégation. Le responsable ordinaire peut consulter des spécialistes lorsque la session expose cette capacité ; les profils spécialisés n'activent volontairement pas la délégation récursive.

Déléguez seulement lorsque l'isolation du contexte est utile, par exemple pour examiner les implications de nouvelles tentatives pendant que le responsable traite un sujet indépendant. Précisez la question, les surfaces autorisées, le résultat attendu et la condition d'arrêt. Préférez la recherche en lecture seule aux modifications concurrentes. Renvoyez les constats et besoins d'intégration au responsable.

Ne déléguez pas chaque petite tâche, ne construisez pas de hiérarchies profondes et ne faites pas modifier les mêmes contrats, enregistrements de services ou entités par plusieurs agents. Le responsable reste garant de l'intégration complète, des tests et de la documentation.

## Flux de travail GitHub

1. Fusionnez la configuration dans la branche par défaut. Actualisez le sélecteur d'agents GitHub et sélectionnez ce dépôt et l'agent personnalisé approprié au démarrage ou à l'attribution de la tâche.
2. Utilisez le formulaire d'issue de développement. Définissez les résultats visibles, les parcours nominal/d'échec/d'annulation, l'isolation propriétaire, les exclusions et les vérifications mesurables. N'incluez que des exemples synthétiques.
3. Conservez une fonctionnalité fortement couplée dans une seule issue/PR même si elle traverse UI et backend. Séparez les résultats indépendants en issues distinctes avec leurs prérequis explicitement liés.
4. Établissez les contrats partagés avant l'implémentation parallèle. Fusionnez les prérequis avant de démarrer les sessions dépendantes ; évitez les chevauchements de responsabilité sur les fichiers.
5. Laissez l'agent choisi implémenter le résultat et sa couverture de régression. Demandez un compte rendu mentionnant le comportement modifié, les vérifications réussies/échouées/ignorées, la documentation et le fonctionnement réel non vérifié.
6. Examinez le diff et les preuves de validation. Demandez les corrections dans le contexte existant si possible ; fusionnez seulement après les vérifications pertinentes et une revue humaine.

Les étiquettes ne sélectionnent pas automatiquement les spécialistes. Ce dépôt n'installe ni attribution automatique d'issues, ni routage par étiquette, ni orchestration multi-agent.

Exemple de tâche, volontairement en anglais :

> Preserve the selected panel in the Studio when a different panel's generated image arrives. Cover partial progress while another image download is pending, preserve explicit API error handling, update the functional guide if behavior changes, and report focused rendering tests. Do not deploy or call live models.

## Personnalisation GitHub et locale

Les profils et compétences du dépôt accompagnent le code source. Les agents personnalisés du profil utilisateur, extensions Azure locales, paramètres MCP VS Code et plugins personnels ne deviennent pas automatiquement disponibles sur GitHub.

- Utilisez les métadonnées et alias d'outils pris en charge par GitHub. Les `handoffs` et `argument-hint` VS Code ne sont pas un mécanisme d'orchestration cloud et ne sont pas utilisés ici.
- Configurez explicitement toute intégration MCP nécessaire pour GitHub ; ne supposez pas la disponibilité des extensions locales.
- Gardez les secrets hors des issues, profils, exemples et journaux. La validation ordinaire ne nécessite ni identifiants Azure ni appels payants aux modèles.
- Les évaluations réelles des modèles, déploiements, changements de données réelles et suppressions d'environnement exigent une approbation explicite pour l'opération.

## Configuration et validation

### Environnement des agents

Pour les sessions exécutées sur GitHub Actions, le workflow de préparation doit être sur la branche par défaut et son job doit se nommer `copilot-setup-steps`. Il prépare .NET 10, vérifie PowerShell, installe Bicep via Azure CLI, restaure les deux projets de tests via la solution et met les paquets NuGet en cache selon les empreintes des fichiers projet. Il ne se connecte pas à Azure et ne provisionne rien.

Le workflow utilise PowerShell et Azure CLI d'Ubuntu. Ses déclenchements manuels et PR/push ciblés permettent de tester les changements de préparation. Vérifiez la réussite du journal de préparation avant d'attribuer un échec de compilation à l'agent.

Ce workflow ne configure **pas** les sessions cloud-sandbox ou les environnements autogérés. Vérifiez l'environnement d'exécution choisi dans GitHub. Pour un autre environnement, fournissez une préparation équivalente de .NET 10, PowerShell, Azure CLI/Bicep et de la restauration via son mécanisme pris en charge. Ne supposez pas la présence des caches GitHub Actions ou de l'état local.

### Vérifications requises

Le workflow de validation s'exécute pour les pull requests, groupes de fusion, requêtes manuelles et comme workflow réutilisable avant le [déploiement Azure](../.github/workflows/azure-dev.yml). Il dispose d'autorisations de dépôt en lecture seule, ne reçoit aucun secret de déploiement et exécute :

- **Build and test :** restauration, compilation Release de la solution et des deux projets xUnit/VSTest ; les résultats TRX sont téléversés.
- **Compile Bicep :** compilation du graphe actif `infra/main.bicep` sans connexion ni artefact ARM généré versionné.
- **Documentation links :** vérification des cibles locales de liens/images Markdown en ligne, des liens HTML locaux sous `docs/`, et de l'appariement anglais/français, de la navigation réciproque et de la couverture des sections Markdown.

Les vérifications ne sont pas filtrées par chemin pour ne pas laisser des vérifications requises en attente parce qu'un workflow a été ignoré. Le job de déploiement dépend d'une validation réussie pour les exécutions depuis la branche principale comme pour les déploiements manuels. Son provisionnement Azure/OIDC reste distinct des vérifications sans identifiants.

Un administrateur doit activer les trois vérifications comme obligatoires dans les règles/protections de la branche par défaut après leur première exécution, lorsque GitHub propose leurs noms. Préservez les protections existantes, limitez les push directs/contournements selon le besoin et exigez une revue humaine. Les fichiers de workflow ne configurent pas à eux seuls les règles du dépôt. N'exigez pas le workflow Copilot de préparation, filtré par chemin, pour chaque PR. La prise en charge des groupes de fusion n'active pas à elle seule une file de fusion.

Exécutez les équivalents locaux depuis la racine du dépôt :

```powershell
dotnet build .\src\MaiImageGenerator.slnx --configuration Release
dotnet test .\src\MaiImageGenerator.slnx --configuration Release --no-build
az bicep build --file .\infra\main.bicep --stdout > $null
pwsh -File .\scripts\validate-doc-links.ps1
```

Pendant le développement, utilisez les [commandes ciblées et frontières de couverture](architecture.fr.md#développement-et-validation) et la [matrice de la compétence de développement](../.github/skills/foundry-comics-development/SKILL.md#completion). Compilez la solution et le graphe Bicep actif pour les changements partagés/de déploiement.

Le contrôleur de liens ignore les exemples clôturés, URL externes et fragments ; il ne vérifie ni les ancres de titres, ni les liens par référence, ni la disponibilité distante. L'intégration EPUBCheck facultative exige `EPUBCHECK_JAR` ; signalez honnêtement les vérifications ignorées. Aucun workflow ne prouve le fonctionnement réel d'Entra, SignalR, du réseau privé, des quotas ou de la génération. Utilisez les [vérifications de déploiement](deployment.fr.md#5-vérifier) autorisées pour ces frontières.

### Qualité de génération et preuves navigateur

Utilisez la [compétence de modification de génération](../.github/skills/generation-changes/SKILL.md) pour les régressions déterministes de fournisseur/normalisation. La réussite de tests unitaires n'est pas une évaluation de qualité de prose ou d'image ; les évaluations réelles autorisées doivent utiliser des entrées synthétiques fixes et des critères explicites.

Utilisez la [compétence de vérification frontend](../.github/skills/frontend-verification/SKILL.md) pour les régressions de rendu et les vérifications locales disponibles dans le navigateur. Le dépôt ne possède pas d'émulateur Azure complet ni de harness réel de bout en bout. Signalez les vérifications navigateur/authentification indisponibles plutôt que d'inventer une réussite.

## Mesurer l'efficacité

Suivez la réussite CI dès le premier passage, les reprises demandées en revue humaine et le temps entre attribution et fusion sur une période cohérente. Comparez des tâches similaires et distinguez les échecs de préparation de ceux du code. Gardez un spécialiste ou une compétence s'ils améliorent ces résultats ; réduisez les consignes ou rôles redondants lorsque le coût de routage et de maintenance dépasse le bénéfice. Le nombre d'agents invoqués n'est pas une mesure de réussite.

## Références

- [Configuration des agents personnalisés GitHub](https://docs.github.com/en/copilot/reference/custom-agents-configuration)
- [Création d'agents personnalisés](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/customize-cloud-agent/create-custom-agents)
- [Compétences des agents](https://docs.github.com/en/copilot/concepts/customizations/agent-skills)
- [Préparation de l'environnement basé sur GitHub Actions](https://docs.github.com/en/copilot/how-tos/copilot-on-github/customize-copilot/customize-cloud-agent/customize-the-agent-environment)
