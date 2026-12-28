# Creative harness control flow

Language: **English** | [Français](creative-harness.fr.md)

This overview shows the implemented comic path. The review branch applies to targeted candidates; initial board completion is not editorial approval. Books retain their existing flow.

```mermaid
flowchart TD
    Author[Author] --> API[Authenticated API]
    API --> Inputs[Accepted snapshot]
    Inputs --> Queue[Service Bus]
    Queue --> Control[Claim and execution policy]
    Control --> Context[Bounded panel context]
    Context --> Creative[Rewrite and image adapters]
    Creative --> Assets[Private versioned assets]
    Assets --> Checks[Structural checks]
    Checks -->|Targeted candidate| Human[Human selection or intervention]
    Checks -->|Initial board| Compose[Deterministic composition]
    Control -->|Limits or failure| Human
    Human -->|Explicit selection| Compose
    Compose --> Export[Authenticated export]
    Human -->|Explicit new attempt| API
```

There are 12 nodes. Claims, reservations, checks, selection and composition are deterministic application responsibilities. Model adapters produce content but never approve it. Cosmos checkpoints and private Blob artifacts back these steps. In the Studio, the **Author → API** step is the author's click confirming a Paid proposal, and the keep/restore choice is a separate click; the chat model only proposes and never calls the API or selects a version. The API still publishes notifications that only trigger authoritative reads, but the Web Studio has no SignalR subscriber and polls the saved status every 5 seconds while a generation is queued or running.
