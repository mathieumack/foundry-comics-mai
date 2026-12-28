# Flux de contrôle du harness créatif

Langue : [English](creative-harness.md) | **Français**

Cette vue montre le parcours BD implémenté. La branche de revue s'applique aux candidats ciblés ; la fin du traitement initial d'une planche ne constitue pas une approbation éditoriale. Les livres conservent leur parcours existant.

```mermaid
flowchart TD
    Author[Auteur] --> API[API authentifiée]
    API --> Inputs[Instantané accepté]
    Inputs --> Queue[Service Bus]
    Queue --> Control[Prise en charge et politique]
    Control --> Context[Contexte de case borné]
    Context --> Creative[Reformulation et images]
    Creative --> Assets[Artefacts privés versionnés]
    Assets --> Checks[Contrôles structurels]
    Checks -->|Candidat ciblé| Human[Sélection ou intervention humaine]
    Checks -->|Planche initiale| Compose[Composition déterministe]
    Control -->|Limites ou échec| Human
    Human -->|Sélection explicite| Compose
    Compose --> Export[Export authentifié]
    Human -->|Nouvelle tentative explicite| API
```

Le diagramme comporte 12 nœuds. La prise en charge, les réservations, les contrôles, la sélection et la composition sont des responsabilités déterministes de l'application. Les adaptateurs de modèles produisent le contenu mais ne l'approuvent jamais. Les points de contrôle Cosmos et les artefacts Blob privés soutiennent ces étapes. Dans le Studio, l'étape **Auteur → API** est le clic de l'auteur qui confirme une proposition Paid, et le choix de conserver ou restaurer une version est un clic distinct ; le modèle de conversation ne fait que proposer et n'appelle jamais l'API ni ne sélectionne de version. L'API publie toujours des notifications qui déclenchent seulement des lectures faisant autorité, mais le Studio Web n'a aucun abonné SignalR et interroge l'état enregistré toutes les 5 secondes tant qu'une génération est en file ou en cours.
