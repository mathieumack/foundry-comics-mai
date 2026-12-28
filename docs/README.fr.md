# Documentation

Langue : [English](README.md) | **Français**

- [Guide fonctionnel](functional-guide.fr.md) : navigation dans l'atelier, parcours BD et livre, traitements des planches et images, limites, sauvegarde/reprise et échecs.
- [Architecture](architecture.fr.md) : composants applicatifs, ressources Azure, flux de données, identité et réseau.
- [Créateur de scénario BD](comic-script-creator.fr.md) : scénarios typés modifiables, propositions explicites de brouillon et relecture facultative consultative, sans autorité d'approbation ou de génération d'images.
- [Harness créatif](creative-harness.fr.md) : politique de contrôle des BD implémentée, logique de construction, catalogue des rôles créatifs, contexte borné, sémantique de reprise et de budget, matrice des capacités et feuille de route.
- [Justification de conception du harness](harness-design-rationale.fr.md) : motivations techniques, compromis et exemple testé d'échec/reprise ; ce n'est pas une étude de production mesurée.
- [Étude sur les BD multipages](multi-page-comic-discovery.fr.md) : proposition de contrat de page, limites de continuité et de reprise, et étapes ultérieures bornées ; la fonctionnalité n'est pas implémentée.
- [Étude sur le webtoon vertical natif](native-webtoon-discovery.fr.md) : proposition de rythme de défilement, de storyboard mobile, d'accessibilité et d'export segmenté ; la fonctionnalité n'est pas implémentée.
- [Prérequis](requirements.fr.md) : outils locaux, autorisations Azure, disponibilité des modèles, quotas et considérations opérationnelles.
- [Déploiement](deployment.fr.md) : provisionner, déployer, vérifier, mettre à jour, diagnostiquer et supprimer un environnement avec `azd`.
- [Développement avec les agents](agent-development.fr.md) : spécialistes GitHub Copilot, instructions ciblées, compétences, attribution des tâches, validation sans identifiants et préparation.
- [FAQ sur l'IA responsable et la transparence](responsible-ai.fr.md) : finalité pédagogique, limites des modèles, validation humaine, traitement des données, droits d'auteur et licence MIT.
- [Proposition de refonte UX](ux-design.fr.md) : constats sur le frontend, parcours proposés, correspondance avec Radzen et [prototype HTML interactif](ux-prototype.fr.html) autonome.
- [Conception de l'atelier conversationnel](assistant-studio.fr.md) : décisions cibles approuvées, Studio BD toujours disponible, repli classique explicite et retouches/génération/livres restant à livrer.
- [Prototype de l'assistant](assistant-studio-prototype.fr.html) : référence historique de conception scénarisée, avec retouches, confirmations et annulation non encore livrées dans le Studio.
- [Spike d'appel d'outils](assistant-studio-spike.fr.md) : décision de phase 0, corpus synthétique, compatibilité du framework et limites des mesures.

## Diagrammes

- [Vue technique de l'application (SVG)](images/solution-architecture.svg) et sa [source Excalidraw modifiable](images/solution-architecture.excalidraw).
- [Parcours fonctionnel (SVG)](images/functional-workflow.svg) et sa [source Excalidraw modifiable](images/functional-workflow.excalidraw).
- [Topologie technique et diagrammes de séquence](architecture.fr.md#topologie-azure) en Mermaid.
- [Flux de traitement des planches et images](functional-guide.fr.md#flux-de-traitement-des-planches) en Mermaid.
- [Flux de contrôle du harness créatif](diagrams/creative-harness.fr.md) : vue Mermaid ciblée et modifiable du parcours BD implémenté.

Chaque SVG et sa source Excalidraw représentent la même vue ; mettez-les à jour ensemble. La vue technique montre la répartition des responsabilités, le transport Service Bus et la progression par image. La vue fonctionnelle distingue la génération asynchrone des BD et des plans de livres des actions de chapitre au premier plan. Les diagrammes Mermaid détaillent aussi les frontières d'infrastructure, les nouvelles tentatives, l'actualisation des états et la composition.

Le [README](../README.md) racine présente le projet. Conservez les consignes opérationnelles détaillées dans ce répertoire pour garder une page d'accueil concise.

## Langues de publication

La gouvernance et la coordination technique du projet utilisent l'anglais : issues, pull requests, code/commentaires, commits, consignes aux agents et instructions de contribution. Chaque page publiée dans ce répertoire dispose de versions anglaise et française équivalentes. Les chemins anglais restent stables ; les pages adjacentes `.fr.md` et `.fr.html` proposent le français avec une navigation réciproque. Mettez les deux langues à jour dans la même modification, y compris les sections, avertissements, exemples et descriptions des diagrammes. Les ressources SVG/Excalidraw et images restent partagées ; les pages fournissent un contexte localisé.

Exécutez `pwsh -File .\scripts\validate-doc-links.ps1` depuis la racine du dépôt pour vérifier les liens Markdown locaux ainsi que l'appariement, la navigation et la couverture des sections par langue. Ce contrôle vérifie aussi les liens de ressources HTML locales sous `docs/`. Ces vérifications structurelles ne prouvent ni la qualité de traduction ni le fonctionnement réel ; examinez explicitement l'équivalence du sens et les ancres localisées.
