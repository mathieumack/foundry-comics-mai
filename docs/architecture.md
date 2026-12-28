# Architecture

Language: **English** | [Français](architecture.fr.md)

This page describes the implemented educational application, not a production reference architecture. See the [functional guide](functional-guide.md) for user journeys and functional flows, and the [transparency FAQ](responsible-ai.md) for intended use, AI limitations, and licensing.

## Application components

| Component | Responsibility |
| --- | --- |
| Blazor WebAssembly | UI, MSAL authentication, owner-scoped project library, the conversational Studio (the only creation/editing entry for comics and books), the focused author tools mounted under its canvas, the retained spatial lettering editor, reference uploads, status polling, and API client. |
| .NET API | Authenticated HTTP boundary, ownership checks, validation, persistence, reference/artifact streaming, queue submission, comic scaffolding, and foreground chapter prose/images. |
| Board generation job | Consumes the board queue, optionally rewrites prompts, generates panels, composes boards, persists status, and emits progress notifications (the Web has no subscriber to them; it polls saved status). |
| Book plan generation job | Consumes the book-plan queue, generates and validates structured plans, and persists editable chapters and status. |
| Comic preparation job | Consumes the existing preparation queue and checkpoints text-only Creator proposals, Kickoff cast/script proposals and explicitly requested advisory reviews. |
| Shared library | Cross-process data/configuration types, Cosmos context, versioned messages, comic execution policy, and bounded panel context. |

The deployment packages five services: `web`, `api`, `generationjob`, `bookplanjob`, and `comicpreparationjob`. The last two use the same text-worker code with independent queues and scaling. Azure AI Search and Foundry project/capability-host resources are provisioned, but current generation services do not perform search-grounded retrieval or use hosted-agent orchestration.

The [creative harness](creative-harness.md) builds on these components instead of replacing their stack: deterministic execution controls surround creative adapters and human selection. Its [construction narrative](harness-design-rationale.md) and [control-flow diagram](diagrams/creative-harness.md) explain the reusable foundation and its intentionally limited first integration in comics.

GitHub Actions deploys the same `azd` resource graph using a federated deployment identity, separate from the application's runtime identity. Branch-scoped OIDC credentials authenticate both azd and Azure CLI; environment-variable mappings in `infra/main.parameters.json` support pipeline configuration while `infra/main.bicepparam` remains the provisioning parameter source. Runs targeting the same environment are serialized. See [deployment](deployment.md#configure-github-actions) for setup and permission boundaries.

Authentication application management is conditional: without `EXISTING_ENTRA_CLIENT_ID`, two Microsoft Graph modules create/update the application and service principal, then configure the deployed SPA redirects. With an existing client ID, both modules are skipped without querying Graph; an administrator owns the application, scope/consent, and redirect configuration outside CD. The API and frontend use the same resolved client ID and `access_as_user` scope in either mode. An optional `EXISTING_ENTRA_API_AUDIENCE` overrides the conventional API identifier URI only in reuse mode. This separates Azure deployment/RBAC rights from Graph application-management rights without changing runtime authentication.

![Application-level component and processing overview](images/solution-architecture.svg)

The [editable Excalidraw source](images/solution-architecture.excalidraw) accompanies this overview. It intentionally omits provisioning-only dependencies and detailed network boundaries. The diagram shows the Studio-only Web entry and the SignalR hub with no Web subscriber, matching the text and Mermaid diagrams on this page; it does not draw the author-tools host or the visual-selection route, which the [Studio-only Web surface](#studio-only-web-surface) diagram below adds.

## Studio-only Web surface

Issue #147 (the final phase of epic #140) retired the classic Web editors that the Studio replaces: the creation wizard forms and readiness cards, the comic Home result/version editor (panel versions, retry, reformulation and keep/restore are now the Studio's version area), the Book page forms, the full-screen result viewer, the illustration (text-edit) editor and the Web SignalR client. The "Proposer mes scènes" scaffold *form* was retired too, but its workflow lives on inside the **Planche libre** author tool. Workflows the conversation does not replace stay reachable as focused [author tools](#author-tools) under the assistant canvas and in the retained lettering editor. The Web exposes one primary flow: the library (`/` and `/projects`, "Mes histoires") lists comics and books, and every card opens `/studio/{projectId}`; the header offers **Nouvelle BD** (`/studio`) and **Nouveau livre** (`/studio?type=book`). `/studio` accepts `type` (`book` or `comic` preselects the story type for a new project), `inspire` (an ideas starter applied once and never over author text) and `board` (selects that board; a board outside the project is refused with a notice).

```mermaid
flowchart LR
  Browser[Browser: Blazor WebAssembly] --> Library[Library: Mes histoires]
  Browser --> Redirect[LegacyRoutes: replace redirects, owner-scoped]
  Library --> Studio[Studio: /studio and /studio/projectId]
  Redirect --> Studio
  Studio --> Tools[Author tools host under the canvas: Scenario, Storyboard, Continuity, Visual bible, Free board, Book plan, AI traces]
  Studio --> Card[Generation proposal card: visual-entry choice, then author consent]
  Studio --> Lettering[Retained spatial lettering editor]
  Studio --> Controls[Narration, dictation, PNG and EPUB export, reference upload]
  Studio -->|Structured-intent turn, status polling every 5 s| API[.NET API]
  Tools -->|Author-driven saves with numeric revisions, no model authority| API
  Card -->|PUT visual-selection, then explicit confirm| API
  Lettering --> API
  Controls --> API
  API --> Hub[NotificationHub and Service Bus publishers: no Web subscriber]
```

Legacy deep links redirect to the Studio with replace navigation (`LegacyRoutes.razor`), only after sign-in and scoped to the signed-in owner: `/new` to `/studio`, `/new/book` to `/studio?type=book` (`inspire` preserved for both), `/projects/{id}` and `/projects/{id}/book` to `/studio/{id}`, `/projects/{id}/boards/{board}` to `/studio/{id}?board={board}`, and `/boards/new` to `/studio`. `/boards/new?generationId={board}` (also reached from `/` and `/projects` carrying a `generationId` query) calls the owner-scoped `GET /api/generations/{board}`; its response carries an optional `projectId` (set when the generation document's project ID parses) and the page opens `/studio/{projectId}?board={board}` directly. A board saved before boards carried a project falls back to scanning the signed-in owner's own comic library, with no arbitrary scan cap. If no project is found, or the lookup fails, an explicit error is shown, never a silent fallback. There is **no classic fallback editor**: when the Studio capability endpoint fails, the page says that the Studio is unavailable and that no fallback editor is offered, and it offers only the library and a retry. The former `ASSISTANT_STUDIO_ENABLED` setting, its section alias and the capabilities `enabled` field no longer exist (removed by #151/#153); the Studio is always available once authenticated.

The Web no longer holds a SignalR connection: the Studio polls its board and generation status every five seconds while work is pending. The API still maps `NotificationHub` (`/hubs/notifications`), `PanelGenerationNotificationsController` and the Service Bus publishers in the jobs, so notification events continue to be produced with no Web subscriber. All API routes and services remain: the jobs, tests, exports, the deterministic Studio adapters (which call the underlying services such as `GenerationService` server-side), the author tools and any other client use them. The Web API client calls the routes the library, the Studio and its author tools need: project create/list/read/delete; comic script read/save, creator proposals and editorial propose/preview/apply/undo/continuity; script-review read/start/decision; comic-preparation read/start/redispatch; storyboard read/save, approval, pacing options/apply/undo and guided boards; continuity read/save/decision; visual-bible read/save and the board impact report; free-form board creation (`POST /api/projects/{projectId}/boards`); book plan read and plan generation (kickoff off); board list/read and panel-version selection; lettering read/save; EPUB export; reference upload; the Studio assistant routes (including the visual-selection route); and speech. The Web still does not call `POST /api/generations` or the command-resume route, and it never calls book prose or image generation directly (those run only from confirmed Studio proposals). The only Web caller of `POST /api/generations/scaffold` is the **Planche libre** author tool. Traces and the execution ledger are persisted and returned by the API and shown read-only in the **Détails et traces IA** author tool.

### Author tools

`StudioAuthorTools.razor` is mounted under the assistant canvas of `/studio/{projectId}` as a collapsible "Outils de l'auteur" block; it is not a universal fallback and the conversation remains the primary entry. A comic offers **Scénario** (`ComicScriptEditor`: script, proposals, editorial actions, optional review and the explicit **Préparer ma BD** Creator-stage preparation), **Brouillon du storyboard** (`ComicStoryboardEditor`: layout, remap, pacing variants, approval and guided illustration), **Continuité** (`ComicContinuityEditor`), **Bible visuelle** (`VisualBibleEditor`), **Planche libre** (`StudioFreeBoardTool`) and **Détails et traces IA** (`StudioBoardTraces`). A book offers **Plan du livre** (`BookPlanTool`: 1 to 30 chapters, planning without characters through `POST /api/projects/{projectId}/book/plan/generate` with kickoff off, polled every five seconds, with an inline destructive confirmation before replacing an existing plan) and **Détails et traces IA** (`StudioBookTraces`).

A tool is mounted when first opened and then hidden, not discarded, so its draft survives switching tools. `AssistantStudio` mounts the host in both branches of the page (comic and book; the book mount uses its own key because the EPUB export button is keyed by the same project id). Unsaved drafts feed the Studio navigation guard (`HasUnsavedWork`).

**Locking and refresh.** The host receives `Locked` while an assistant operation or a generation lookup runs. The tool buttons are disabled, and `Locked` is passed down to every already-mounted editor (`ComicScriptEditor`, `ComicStoryboardEditor`, `ComicContinuityEditor`, `VisualBibleEditor`, `StudioFreeBoardTool` and `BookPlanTool`): each combines it with its own busy state in a `Frozen`/`DraftLocked` condition that disables its controls and is also checked in its handlers (edit, save, reload, propose, apply, add/remove, explain, scaffold, submit), so an event that reaches a handler while locked does nothing. When `Locked` goes from true to false the host increments a `RefreshVersion` passed to the editors: an editor that is loaded and has no unsaved edits re-reads the saved data, and an editor with an unsaved draft keeps it. The numeric-revision check on every save still refuses a stale write, and the continuity editor compares its re-read sources and asks for a reload when they changed. Each save calls the same owner-scoped routes with numeric revisions as before; when a tool saves, the Studio re-reads the project, its changes and its generation proposals, and a board submitted from **Planche libre** or **Illustration guidée** is handed to the Studio and tracked. The tools are author-driven UI: they give the model no new authority and bypass none of the server-side ownership, project-type, revision, consent or reservation checks. A paid dispatch needs its own explicit confirmation, and a failed or lost response is never resent automatically (for example, **Planche libre** sends exactly one `POST /api/projects/{projectId}/boards` after confirmation). **Détails et traces IA** only reads: it relaunches and modifies nothing, and its visual-bible impact report is a read-only `GET` after an explicit click.

**Planche libre.** `StudioFreeBoardTool` keeps one draft per slot of the largest layout (six): changing the layout hides slots without discarding their prompts or character picks, only the slots of the chosen layout are validated, confirmed and serialized, and a layout change goes through the same edit path as any other (dirty flag, pending confirmation cancelled). **Partir d'une idée / Proposer mes scènes** calls `POST /api/generations/scaffold` (`GenerationApiClient.CreateScaffoldAsync`) with the story (at most 10,000 characters) and the layout's panel count: one foreground text-model request through `ProjectScaffolder`, no image, no change to the script or storyboard and no project write (only the owner-scoped trace sidecar is persisted). A reply whose prompt count does not match the layout is rejected without changing anything; a failure keeps the draft and is never retried automatically; replacing prompts that are already typed needs an inline confirmation. The returned description and scaffold ID travel with the board request, which still needs its own paid confirmation.

### Visual-entry selection for a generation proposal

A board panel accepts at most four visual-bible entries (`VisualBible.MaxEntriesPerPanel`) and at most 16 references. When more than four entries apply to a panel, the generation proposal card (`StudioGenerationCard.razor`) shows **Choisir les entrées visuelles** for each such panel and a separate **Enregistrer le choix des entrées visuelles** button; **Confirmer et lancer** stays disabled until the exact selection is saved. `PUT /api/projects/{projectId}/assistant/generation-proposals/{changeId}/visual-selection` (`StudioGenerationController`, `StudioVisualSelection`, `StudioGenerationService`) takes `{bibleRevision, panels:[{panelId, entryIds}]}` (8 KB limit, unknown fields rejected). It is owner- and project-scoped and valid only for the comic `board` scope while the proposal is `Proposed` and unconfirmed. The choice is bound to the current visual-bible revision and must answer exactly the over-limit panels with one to four distinct entries that apply to each; it is saved in the proposal journal as an optional `visualSelection` (older journals without it still load) and generates nothing. Refusals are `409`: `generation_proposal_stale` (changed revision or no longer proposed), `visual_selection_not_required`, `visual_selection_not_applicable` (books or another scope) and `generation_consent_already_recorded`; a malformed answer is `400`. `ConfirmAsync` pre-checks the selection (`visual_selection_required`, `visual_selection_invalid`, `visual_reference_unavailable`, `visual_reference_limit_exceeded`, all `409`) **before** consent and reservation are persisted, so an impossible confirmation cannot leave a consented proposal stranded. Panel attempts reuse the saved board's frozen entries, books do not use the route, and consent remains a separate author click.

### Lettering editor and compatibility

The retained spatial lettering editor (decision D4: chat does not place text spatially) is reached from the Studio panel as **Modifier le lettrage de la planche** and per selected panel. It loads on demand, disables board selection and close while it has unsaved work, saves through the existing lettering API, refreshes the lettered PNG and shows lettering warnings. Also retained are dictation, narration, PNG and EPUB export, reference-photo upload, explicitly confirmed project deletion, draft/navigation guards and chapter/panel selection.

Compatibility: old-format projects open in the Studio without a data reset. `LegacyProjectShapeTests` covers synthetic persisted shapes (a first-release comic script with missing fields, an implicit free-board project with no script, a partially prepared project with a storyboard draft and a preparation checkpoint older than kickoff, a book with the default plan revision 0 and no kickoff state, a book without a plan, and null or missing journals), and `LegacyRoutesTests` covers the redirects. The Studio project overview no longer fails when the saved comic script is an incomplete draft: layout options are simply not offered until the script is complete. An unsupported saved state (an unknown journal, conversation, preparation or visual-bible schema) fails explicitly and is never silently reset, for example with `conversation_invalid` for the conversation. The [functional guide](functional-guide.md#former-screens-and-their-studio-equivalents) maps each former capability to its Studio path (conversation, author tool or retained lettering editor) and lists the remaining differences.

## Studio assistant backend

Phases 2–5 implement the Studio assistant for comics and illustrated books; its former `ASSISTANT_STUDIO_ENABLED` rollout flag, `AssistantStudio:Enabled` option and azd/Bicep/workflow plumbing were removed. Authentication, route-scoped project ownership, consent, quotas and prompt-deployment availability are unchanged. On 28 December 2026 the owner authorized default activation of the implemented Studio and then its unconditional availability. This is a rollout decision despite the separate [intent evaluation](assistant-studio-intent-evaluation.md) remaining **NO-GO** (historical evidence, not rewritten), not a new passing evaluation and not permission for paid or live testing. No new evaluation campaign or paid smoke test accompanies this change. The final phase (#147) then retired the classic Web editors that the Studio replaces and kept the non-replaced workflows as focused author tools, so the Studio is the only Web creation/editing entry; the phase-1 change endpoints and every other API route remain (see [Studio-only Web surface](#studio-only-web-surface)).

Web routes `/studio` and `/studio/{projectId}` use an authenticated capability check and a dedicated shell. The idea box creates an owner-scoped project through the existing client, then sends the original idea with initial consent. An in-memory, single-use handoff bridges navigation only: it is not authority or durable storage. If no reservation exists after reload, the saved idea requires another explicit click; once a turn is reserved, conversation and consent are restored from the server. The SSE module uses a short-lived token for authenticated fetch, aborts on disposal/route changes and never automatically retries. A manual verification uses only `GET /api/projects/{projectId}/assistant/turns/{clientTurnId}`: it returns the recorded turn or 404, never creates a reservation, calls the model, dispatches or applies preparation. A missing reservation requires a separately chosen new send; there is no GET-then-POST fallback.

Read-only storyboard cards preserve saved placement order and load artwork through authenticated downloads. Each available image is published before waiting for further panels. Preparation and artwork have independently cancellable refresh loops; stale project/board responses are discarded. A completed preparation is applied only through the consent-bound preparation endpoint. Narration/export intents open existing in-shell controls, not new model operations or autoplay. The single polite status region aggregates speech and assistant announcements. See the [functional guide](functional-guide.md#navigate-the-workshop) for defaults, recovery and limits.

`StudioRenderingTests` (including its legacy-shape rendering cases), `LegacyRoutesTests` and `LegacyProjectShapeTests` use synthetic HTTP/model-stream doubles, synthetic persisted shapes and the actual Razor components. Optional `STUDIO_PREVIEW_DIRECTORY` writes static light/dark and 390 px iframe previews for layout/keyboard review; these are not an authenticated end-to-end application and do not exercise interactive Blazor handlers or dialogs. Stream lifecycle tests run with `node --test .\src\MaiImageGenerator.Web\Verification\assistant-stream.lifecycle.test.cjs`. Local Edge checks observed one log/status, visible keyboard focus, light/dark layouts and the expanded mobile sheet. Live authentication, live media/model calls, live preparation smoke checks, screen readers, VoiceOver/iOS, 200 % zoom, high-contrast review and real-author testing have **not** been done; nothing here certifies accessibility.

`StudioTurnModel` uses one plain, non-streaming `ChatClient` completion through the existing private `Foundry:PromptModel` path, with SDK retries disabled. It is a strict structured-intent router, not native Microsoft Agent Framework `AIAgent` function calling. It deliberately does **not** use `FoundryChatTraceClient`, `AsAIAgent` or `AiGenerationTrace`: conversation bodies are stored only in the dedicated conversation, never AI traces, logs or telemetry. One response must be exactly an `intent`, `clarification` or `unsupported` envelope. Duplicate keys, malformed JSON, missing/extra properties, unregistered names and invalid arguments are rejected; no partial model text is streamed.

Each assistant HTTP request creates a fresh immutable `StudioSessionContext` from the authenticated principal and the route's project ID. Request JSON and model envelopes cannot supply or override either value. Conversation reads and writes use the context's owner partition and project ID; loaded project documents are checked against both values, supported comic/book type and deletion state before use or save. The same context is carried through intent target/read validation and preparation status/start/apply entry points. It is server-owned request state, **not Agent Framework context propagation**; this assistant does not use `AIAgent` or native tools. The singleton active-turn guard stores only an `(ownerId, projectId)` key, never the context, and prevents overlapping turns for one project without coupling that owner's other projects.

The production registry exposes shared overview/character, narration and export intents plus format-scoped reads, preparation, bounded changes and generation. Comic panel/layout/continuity/review operations require a comic; chapter prose/plan/cast and chapter generation require a book. Book character add/rename/remove, chapter cast linking and uploaded-reference association are supported. Direct appearance-guidance edits remain comic-only because the book generation path does not consume visual-bible data. Targets must exist in the authenticated owner's routed comic or book. No model argument accepts an owner or project ID, expected revision, consent or approval. Project material and bounded history are untrusted data. French is the default; the assistant cannot see photos or pixels.

| Intent | Deterministic adapter / existing service | Risk and consent |
| --- | --- | --- |
| `propose_panel_edit` / `propose_dialogue_edit` | `script.panel.update` / `script.dialogue.update`, script validator and `ProjectService.SaveComicScriptAsync`; full replacements, dialogue capped at 200 characters in the intent. | Light; unknown artwork provenance elevates to Large. |
| `propose_editorial_change` | `script.editorial`; typed replacements validated by `ComicEditorialService.Validate`, then the existing script save. Scene-visual, panel-dialogue and final-ending scopes remain enforced. No second model call. | Light; known positive image impact asks the author, unknown impact is Large. |
| `propose_character_look` | `visual-guidance.update`, `VisualBibleService.SaveAsync` and artwork impact comparison. Missing character guidance can be created. Optional `field: outfit/expression` replaces only that 160-character detail on existing guidance; other appearance/reference fields are preserved. | Light; unknown impact is Large. Never regenerates. |
| `propose_character_change` | Add/remove via the existing character service; rename and existing-panel cast linking use atomic `character.update`. Comic cast links compare the affected panel's artwork; renames conservatively compare panels using the character as cast or speaker. Removing a used character also removes the displayed cast/dialogue links. | Add/rename/link Light; positive artwork impact asks the author, unknown artwork impact elevates rename/link to Large. Removal always Destructive, including when used in the script. |
| `attach_reference` | `character.reference.add`, owner-scoped `IReferenceLookup` and `ProjectService.AddReferenceAsync`. The UI uploads first; only its selected upload ID enters the turn/model context. | Light; no image analysis or automatic regeneration. |
| `propose_layout_change` | `storyboard.layout`, only a current deterministic `ComicPacingService` option; its omitted-panel count is shown before Apply. | Large; author click confirms the displayed omission, never illustration. |
| `check_continuity` | Read-only `ComicEditorialService.CheckContinuity` for saved scenes. Missing facts and stale facts are disclosed, not treated as a clean check. | Read. |
| `review_script` | `ComicScriptReviewService.ReadCurrent`; findings/decisions use the existing review UI and APIs. | Read. A missing review offers a separate explicit paid-review button, never a model-triggered review call. |
| `request_generation` | `StudioGenerationService` persists a bounded proposal for a whole board or one to eight saved panels. | Paid; proposal only, never approval, dispatch or version selection. |

`StudioRetouchService` derives expected revisions from the loaded project and routes typed requests. It applies only when **`ChangePolicy.Decide(change) == ApplyWithUndo`**; Large, Paid, Destructive and positive-image-impact proposals remain Proposed. The engine still never auto-applies. The UI renders authoritative journal state, not model success prose; unsupported/clarification responses are server-authored to prevent an unverified success claim. Selected chips inform target resolution but never confer authority.

Before proposing, the turn persists a server-generated `change.reserved` ID. The engine retains that ID with its typed request, diff, inverse and state; the turn then persists `change.result`. A read can recover the card from that exact journal ID after a lost result, without applying/replaying anything. An interrupted Proposed record stays Proposed. Clearing conversation does not remove the journal or undo changes. Existing principal/route scope, ETags, journal limits and guarded Undo apply to every adapter. References remain owner-scoped assets; removing a character or undoing an attachment never deletes uploaded files.

The [retouch and generation replay corpus](../evaluations/assistant-retouch/v1/README.md) includes synthetic envelopes covering the implemented intents and authority/ambiguity/vision limits, validated offline with the production parser. No live replay was run. Historical phase-2 evidence remains NO-GO (`injection-003` unobserved, `env-owner` refused its required unsupported behavior); the old full20 registry/instructions and measurements are not rewritten.

`POST /api/projects/{projectId}/assistant/turns` accepts `clientTurnId`, a message (1–2,000 characters), up to eight context IDs and optional first-idea preparation consent. The server reserves the client ID with the project's ETag **before** any model or preparation request. Identical retries replay saved events without another call; changed bodies conflict. SSE events have monotonic per-turn IDs: `turn.started`, then one complete message/read/UI/preparation result, then `turn.completed` or `turn.error`. Events are persisted before delivery. Disconnect/deadline failures are recorded when possible; an expired reservation is displayed as interrupted, never silently restarted.

Conversation schema 1 lives in `ProjectDocument.StudioConversationJson`, the existing `projects` container and `/ownerId` partition. It retains at most **64 turns and 256 KiB**, reserving 24 KiB for an active turn's result/error. Capacity fails explicitly and never evicts history. GET restores the timeline and refreshes matching job cards from the durable checkpoint, without running or applying work; cards contain status/counters, not the full preparation proposal. DELETE requires `confirmed=true`, refuses active turns and does not cancel/delete a preparation job or undo story changes. Project deletion removes the conversation. Separate model history is at most eight terminal turns, dropping oldest history to fit the input budget.

An initial idea click grants consent only for a pristine comic whose `SourceIdea` exactly matches that first message. A `prepare_comic` intent then queues `StartKickoffAsync` with the **original author's idea**, not a model rewrite; otherwise it emits a proposal requiring `POST /assistant/turns/{clientTurnId}/prepare`. That author endpoint reserves consent before dispatch and never repeats an uncertain paid call. `POST /assistant/turns/{clientTurnId}/preparation` refreshes the exact saved stage and applies completed kickoff through `ApplyKickoffAsync`, using that saved consent. Preparation remains the existing durable text worker; no image generation, re-preparation of a saved story or legacy undo changes are added.

Both consent paths persist a server-generated `PreparationStageId` on the scoped turn **before** saving or dispatching that exact kickoff stage. The Studio start path refuses to adopt a different existing stage. Read/refresh can therefore recover the correlated stage even if the later `job.updated` save was lost; GET synthesizes its status card without writes, and refresh applies a completed stage idempotently. Missing associations/checkpoints and different stages return explicit unassociated/unconfirmed/changed outcomes, without redispatch. Older turns may recover only from an already persisted exact job card. This does not make an uncertain queue send certain or resume an operation that never dispatched.

The backend uses **one model request and one routed intent per turn**, below the spike's upper bounds of three/two. Configurable `AssistantStudio` defaults are 2,048 output tokens, 13,000 input tokens, a 60-second deadline, eight history turns and 20 turns/minute/owner. Input uses a conservative UTF-8-byte upper bound, including instructions and a 512-token framing reserve, not a calibrated tokenizer. A fixed-window limiter and one active turn/owner/project are **per API instance**, not distributed quotas; project ETags additionally prevent duplicate cross-replica client IDs. No queue waits. All responses are no-store and errors contain safe codes. The live idea-to-prepared-comic smoke test and distributed load behavior are not verified.

### Author-confirmed Studio illustration

`request_generation` accepts only `scope` (`board` or `panels`), distinct saved `panelIds` (empty for a board) and a bounded reason. Server-derived script, visual-bible and storyboard revisions, an input fingerprint, image count, budget snapshot and exact board/attempt IDs are retained in `ProjectDocument.StudioGenerationJournalJson` (schema 1). This separate Paid proposal journal uses the existing owner-partitioned project/ETag, at most 64 entries/256 KiB with transition space reserved; it never enters the change engine's one-document mutation callback. Unknown schemas or invalid recovery associations fail explicitly without dispatch or read-time repair. The turn persists `generation.reserved` before proposing; GET recovers the exact proposal and synthesizes `job.updated` even after a lost result. Clearing conversation does not remove proposals or jobs.

Only the author endpoint `POST /assistant/changes/{id}/confirm-generation` grants image consent. It freshly checks the fingerprint/revisions and board revision, persists confirmation and correlation **before** side effects, then reuses `ComicStoryboardService.ApproveAsync` and `GenerationService.CreateGuidedBoardAsync`. When saved script text changed without changing placement, this click also refreshes the same storyboard placement through the existing save contract before approval. A new board includes the applicable current visual guidance (at most four entries per panel). If more than four entries apply to a placed panel, the author first chooses the entries for that panel and saves the choice through the [visual-entry selection](#visual-entry-selection-for-a-generation-proposal) route; the service pre-checks that saved choice before persisting consent and refuses the confirmation with a `409` conflict (`visual_selection_required`, `visual_selection_invalid`, `visual_reference_unavailable` or `visual_reference_limit_exceeded`) when it is missing or no longer valid. The public guided-generation and worker queue contracts are unchanged; an internal overload accepts the already reserved board ID. Existing leases, frozen inputs, budgets and Service Bus execution remain authoritative.

Panel proposals use the existing `CreatePanelAttemptRequest` contract with preallocated attempt IDs and exact sequential board revisions. New prompts come from saved visual text or an explicit author reformulation; retry retains frozen inputs and safety rules. They do not update a frozen board's cast/photos/visual bible: changed visual inputs require a new whole-board proposal. Successful images and candidates remain intact. A multi-panel confirmation sequences one active attempt at a time: an explicit consent-bound `POST /assistant/changes/{id}/advance-generation` may start the next never-reserved attempt only after the previous exact version is terminal and revisions still match. GET and repeated confirmation remain read-only. Missing/uncertain reservations stop at `DispatchUnconfirmed`; they are never resent, skipped or inferred from a latest unrelated job. Reload restores status and offers continuation of already-consented work, not a new paid request. An exhausted/unknown budget or any stale bound input blocks, without rebasing or resetting counters.

Native author controls select/restore through the existing `SelectPanelVersion` endpoint, never a model intent or automatic candidate acceptance. Authenticated per-version image downloads remain progressive, and the single polite region announces arrivals. Proposed, queued, running, partially failed, completed, canceled and uncertain status survives reload; counts and execution limits are not prices or duration promises. Deterministic API/Razor checks do not prove live Entra, queue delivery, provider billing or model quality.

```mermaid
flowchart LR
  I[Structured intent] --> P[Paid proposal]
  P --> A[Author confirms]
  P -. more than four visual entries on a panel .-> VS[Author saves a visual-entry selection]
  VS --> A
  A --> R[Check saved revisions]
  R --> C[Persist exact IDs and consent]
  C --> G[Existing approval and guided board]
  C --> T[Existing panel attempt]
  G --> Q[Existing queue and worker]
  T --> Q
  Q --> V[Progress and candidates]
  V --> S[Author keep or restore]
```

### Book Studio parity

The book branch reuses `BookService` and the existing plan/prose/image flows; it adds no model or queue. A first-idea `prepare_book` intent is restricted to the exact source idea and persists its server-generated preparation request ID on that turn before dispatch. Read recovery correlates only that association and never adopts or resends another job.

The Web chapter rail and reading view load the saved `BookPlanResponse`, chapter prose, cast, missing-reference indicators and chapter image via the authenticated project image endpoint. Selected chapter and linked characters are removable context chips. Dictation, chapter narration and EPUB export continue through their existing browser/API paths.

Book edits are typed `book.chapter.prose`, `book.chapter.plan` and `book.chapter.cast` changes. Each requires the current `Expected.BookPlan` revision; the existing `IBookStudioService.UpdatePlanAsync` performs the save and increments that revision. Passage replacement is Light only when both the exact saved passage and replacement are at most 160 characters; 161 characters is Large. A full chapter prose rewrite is a Paid request rather than a bounded edit. Plan/cast changes and Light prose edits use the existing journal, change policy and guarded per-change Undo.

The single-completion router receives authoritative saved prose excerpts for at most two selected or explicitly numbered chapters, at most 1,200 characters per chapter, with saved revision, full length and truncation markers. Existing input/history limits are unchanged. A passage must come from that supplied excerpt and remain unique in the saved chapter; unavailable text and a changed BookPlan revision fail explicitly instead of inventing a passage or silently rebasing. Shared book character/reference changes carry `Expected.BookPlan` too; legacy revision-free character rename remains supported with its captured target-version guard.

Book illustration, prose rewrite and remaining-image generation use a separate durable Paid proposal with exact chapter IDs, proposal ID correlation, reserved-before-dispatch consent and observational GET/repeated-confirmation recovery. Dispatch calls the existing `GenerateProseAsync`, `GenerateImageAsync` or `GenerateRemainingImagesAsync`. Prose `Reason` is bounded actual rewrite guidance (480 characters), displayed for consent and passed into the selected chapter's prompt. Confirmation freshly checks plan readiness, active prose/artwork and remaining-image eligibility before saving consent. `BookStatus` reads the exact trace's outcome/counters, not the chapter's later mutable status: `RunId` retains the proposal ID independently of provider-owned `RequestId`. Completed, failed, canceled and unknown outcomes cannot follow a later attempt. Image success includes storage completion; failed replacements retain the previous artifact. Budgets, leases, ownership and foreground API semantics remain those of the book service; no new prose worker is introduced.

`POST /assistant/turns/{clientTurnId}/book-recovery` accepts an idempotent command ID, the exact associated request ID, `resend` or `retry`, and explicit confirmation. Existing pending resend reuses the saved work; an uncertain provider retry requires a second author confirmation and a newly reserved server request ID. The turn records its command/association before service persistence or queue effects. Repeated commands and GET only observe; an unacknowledged reservation is never replayed, and unrelated latest work is never adopted. Cards retain errors, recovery eligibility and uncertainty. The [functional guide](functional-guide.md#work-on-a-book-in-studio) describes the author controls.

The new [runtime v2 corpus](../evaluations/assistant-retouch/v2/README.md) records current book schemas and synthetic envelopes; parser/schema validation is offline only. Real-service scripted tests execute the actual chapter-2 shortening, chapter-3 darkening and chapter-4 Marc link, revision/refusal/Undo rules, rewrite guidance and the following counterparts. Historical v1 and NO-GO evidence are untouched.

| Comic capability | Book counterpart / intentional difference |
| --- | --- |
| Overview and character reads | Same scoped reads |
| Panel and scene reads | Saved chapter read |
| Comic preparation | Durable book preparation and explicit recovery |
| Panel/dialogue/editorial changes | Chapter plan/prose/cast changes with guarded Undo |
| Character and uploaded-reference changes | Same owner-scoped services; BookPlan revision |
| Board/panel illustration proposals | Chapter/remaining illustration proposals; full prose rewrite separately Paid |
| Narration and PNG controls | Chapter narration and EPUB controls; dictation stays draft-only |
| Appearance guidance | No book consumer; intentionally unavailable |
| Panel layout, continuity facts and comic script review | No corresponding book operation |

## Studio deterministic change engine

Phase 1 of the [conversational studio](assistant-studio.md) introduced the deterministic engine without model calls, UI or generation; phase 3 connects it to the router above. Shared owns typed requests, `ChangeRecord`, revisions, states and the pure `ChangePolicy`. The API owns the explicit `ChangeKindRegistry`, adapters, journal and authenticated REST boundary. A proposal is not an application.

| Kind | Existing service and expected revision | Risk |
| --- | --- | --- |
| `script.panel.update` | One `DepictedInstant`, `VisibleAction`, `Framing` or `ReaderTakeaway` field through `ProjectService.SaveComicScriptAsync` and `ComicScriptValidator`; `Expected.Script` required. | Light |
| `script.dialogue.update` | One existing dialogue line, index 0–9, through the same script save/validator; `Expected.Script` required. | Light |
| `visual-guidance.update` | One existing entry's written guidance through `VisualBibleService.SaveAsync`; `Expected.VisualBible` required. `VisualBibleImpactService` compares saved comic artwork with the proposed entry version. Book Studio does not expose this operation because book generation does not consume visual-bible data. | Comic: Light; Large when provenance is unknown or more than 25 boards require comparison |
| `character.update` | An existing name through `ProjectService.UpdateCharacterAsync`; optional `PanelId` and `Linked` add/remove that character's existing-panel cast link in the **same** save. A link requires `Expected.Script`. Chapter cast linking is a separate `book.chapter.cast` update. | Light; comic artwork comparison returns explicit zero/positive impact, or Large with null impact when unknown. |
| `character.add` / `character.remove` / `character.reference.add` | One server-identified cast addition, confirmed removal with bounded restorable cast/dialogue/guidance, or owner-validated reference link. | Light / Destructive / Light |
| `script.editorial` | Bounded, scoped editorial replacements; `Expected.Script` required. | Light or Large when artwork impact is unknown |
| `storyboard.layout` | Current pacing option; script and storyboard revisions required; reuses pacing Apply/Undo. | Large |

Script, visual-bible and BookPlan revisions are server-incremented integers. Any supplied script, visual-bible or storyboard revision must match for comic changes; book chapter changes require the current BookPlan revision. Character renames use a captured target/dependency fingerprint because there is no character revision. Names are limited to 200 characters; new text/guidance and restorable old field values to 600. Existing script validation and the 128 KiB serialized-script limit still apply. Chapter cast updates are bounded to six distinct known characters, and guarded Undo refuses when the chapter or dependency inputs have changed.

The pure policy returns `Run` for Read; `ApplyWithUndo` for Light with null impact or zero images to regenerate; otherwise `AskAuthor`. It is exhaustively table-tested across all five risks and null, zero and positive impact. Registry entries document every implemented kind's risk. Visual impact reports distinct panel numbers and a count across compared boards; unknown provenance yields Large with null impact rather than implying zero cost. **No change regenerates images.** The REST apply action is an explicit authenticated author command; the engine does not auto-apply a proposal.

```mermaid
stateDiagram-v2
  [*] --> Proposed: validated proposal
  Proposed --> Applied: atomic owner command
  Proposed --> Rejected: dismiss
  Proposed --> Stale: revision / target / ETag conflict
  Applied --> Undone: guarded inverse
  Applied --> Applied: retried apply, no write
  Undone --> Undone: retried undo, no write
  Rejected --> Rejected: retried reject, no write
```

**Storage and atomicity.** `StudioChangeJournalStore` follows the owner-scoped tracked-load/ETag pattern of `ComicPreparationStore`, but stores one bounded version-1 journal in `ProjectDocument.StudioChangeJournalJson`, in the existing `projects` container and `/ownerId` partition. Each entry retains its change, typed request, small inverse, dependency keys, SHA-256 fingerprints and applied sequence. The cap is **64 entries, 16 KiB per entry and 256 KiB for the journal**; new proposals fail with 409 at capacity and never evict retained history. There is no new container, migration, TTL or background pruning. Project deletion removes the journal. This deliberately favors atomicity and reliable retained Undo over unlimited history; a later phase must design explicit archival before expanding it.

Capacity checks reserve each proposal's inverse, applied fingerprint and sequence up front, so an accepted proposal's normal transition does not need unreserved journal space. Diffs contain at most 32 fields of 600 characters; the existing 16 KiB entry/4,096-character inverse limits can reject a large editorial edit or character removal before mutation. The existing domain services save immediately. For apply/undo, the store temporarily subscribes to the scoped EF context's `SavingChanges` event: after the adapter stages its domain fields, but before change detection/persistence, it stages the final journal state and fingerprint. It requires exactly one project-root write, with only that root's owned children; another document is forbidden. The project ETag therefore commits the **mutation, inverse and journal transition together**. It is not a process-local lock or a separate read-then-write claim, and does not rely on multi-document transactions (the installed EF Cosmos 10 provider saves documents separately).

A second or retried apply of an Applied change returns the saved record without a mutation. An ETag loser reloads: an Applied winner is returned, otherwise the still-Proposed change is conservatively marked Stale. Stale changes save **only their journal state**, never script, characters, guidance, artwork or the legacy checkpoint. Other adapter/storage failures leave the committed proposal unchanged; tracking is discarded. If a response is lost after the atomic write, retry observes Applied. Undo ETag conflicts return 409 and leave the committed Applied entry intact.

**Undo dependencies.** “Newer” means a greater monotonic **applied sequence**, not creation time. Undo refuses when any later applied entry has an intersecting captured dependency key, even if that later entry was subsequently undone. Panel edits capture the whole panel, visible/speaking characters and relevant visual entries; character entries affect their visible/speaking panels and linked guidance; character guidance affects that character's panels, and non-character guidance conservatively affects all panels. Keys are unioned before/after application. This conservative rule may refuse two edits on different panels that share a character or global guidance. A current target/dependency fingerprint also detects edits outside the journal, including changed cast/reference metadata, linked chapters and storyboard state. A disjoint panel edit is preserved: Undo patches only the changed field into the current script and advances its current revision, never restores an old whole script. Journal saves and character-only renames do not affect `ComicEditorialUndoJson`; script mutations clear it through the existing save behavior. The legacy editorial single-checkpoint Undo (`ComicEditorialUndoJson`) remains in the persisted data and API; the Scénario author tool's editorial panel exposes it as a one-step Undo, and it stays independent of the journal.

**HTTP boundary.** All routes use the existing trusted Container Apps `GetUserId()` authentication pattern, derive ownership only from the principal, query only that partition and return 404 for foreign/missing projects or change IDs. No request accepts an owner ID; typed proposal JSON rejects unknown properties. All responses are no-store. `POST /api/projects/{projectId}/assistant/changes` proposes one typed request (8 KiB maximum). `GET` returns at most 64 records, newest first. `POST /{changeId}/apply`, `/reject` and `/undo` accept route IDs only (1 KiB body limit). Results are 200; stale and transition/concurrency conflicts are 409; invalid requests are 400; unauthenticated calls are 401. Pending deletion or active artwork leases block commands. No prompt, guidance, inverse or owner is logged.

For example, a panel proposal body uses the `kind` discriminator, not model/tool output:

```json
{
  "kind": "script.panel.update",
  "expected": { "script": 7 },
  "panelId": "11111111-1111-1111-1111-111111111111",
  "field": 1,
  "text": "The explorer opens the door."
}
```

`field: 1` is `VisibleAction` in `PanelTextField`; a later intent router must map its own names explicitly. Local tests use real domain services and simulated single-document ETag persistence, including concurrent writers; they do not prove live Cosmos behavior or model/intent reliability.

## Speech dictation

```mermaid
flowchart LR
  Author["Author: comic or book field"] --> Mic["Browser microphone / AudioWorklet"]
  Mic --> WAV["Transient mono 16 kHz PCM16 WAV"]
  WAV --> API["Authenticated Speech API"]
  API --> Project["Owner-partitioned project hints"]
  API --> MAI["Private Foundry / MAI-Transcribe"]
  MAI --> Draft["Caret insertion into editable draft"]
  Draft --> Save["Existing explicit save action"]
```

`SpeechOptions` and the capabilities/response contracts form the reusable Speech foundation. Authenticated `GET /api/speech/capabilities` reports `dictation.enabled` and `maxSeconds`; the API defaults to disabled until infrastructure supplies configuration. `POST /api/speech/transcriptions` accepts only an in-memory multipart WAV and optional project ID/forced locale. It derives the owner through the existing Container Apps authentication boundary, looks up any project in that owner's Cosmos partition, and returns 404 for foreign projects. Comic and Book are supported without reading comic-script DTOs. Proper names precede title words and the comic glossary; books additionally supply creative-context and chapter-title words. Hints are NFC-normalized, case-insensitively deduplicated, control-character/length filtered (64 characters) and capped at 500, or 200 for `MAI-Transcribe-2`.

The browser opens `getUserMedia` only during capture, at the device's sample rate, with an AudioWorklet downsampling to mono 16 kHz PCM16. The API validates RIFF/WAVE chunks, rate/channel/PCM metadata and declared lengths, derives duration from sample bytes, rejects clips shorter than 0.5 seconds or longer than five minutes plus 100 ms tolerance, and rejects RMS below 0.002 without a provider call. Multipart bodies are bounded to 12 MiB and buffered in memory, not temporary files. The authenticated `Bff` client uploads via `IJSStreamReference`; JS does not acquire a token or call Azure. Native insertion raises `input` and `change` for the Studio idea box and message composer bindings and preserves native undo. Browsers without AudioWorklet or native `insertText` support hide dictation; there is no non-undoable text replacement fallback.

`ISpeechTranscriber` isolates the keyless REST dependency. The API managed identity requests the Cognitive Services scope and sends a plain Entra bearer to the existing private account's `/speechtotext/transcriptions:transcribe?api-version=2025-10-15`. `enhancedMode` selects `MAI-Transcribe-2.5` per request, `clean` style and no timestamps; there is **no model deployment resource**. Only language-identification failures trigger one forced-French retry. Authentication failures map to `502 speech_auth_failed`, upstream 429 preserves `Retry-After`, silence is 422, and timeout/availability failures are 503, without upstream details.

The fixed-window limiter defaults to six requests/minute per authenticated owner per API instance, with no waiting queue. It is best effort across 0–3 replicas, not a distributed quota ledger. `MaiStudio.Speech` counts outcomes and records audio seconds and provider latency; logs contain only safe lifecycle/status metadata, never voices, transcript, hints or project text. The resource's documented default ceilings are 600 requests/minute and 100 audio hours/day: monitor aggregate seconds and throttling, not only per-user limits. Nothing is persisted or queued; inserted text becomes an ordinary draft and is saved only through existing author actions. Browser-memory retries expire after ten minutes. Navigation, component disposal and `pagehide` stop tracks and discard capture.

See [MAI-Transcribe documentation](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/mai-transcribe), [deployment gates and unverified live boundaries](deployment.md#speech-dictation) and [privacy](responsible-ai.md#what-data-does-dictation-process). Streaming, diarization and automatic generation are outside dictation. On-demand narration is described below.

## On-demand narration

```mermaid
flowchart LR
  Reader["Reader: explicit listen"] --> Plan["Owner-scoped saved text"]
  Plan --> Transcript["Exact text transcript"]
  Plan --> SSML["Hash-checked XML SSML"]
  SSML --> Voice["Private MAI-Voice / managed identity"]
  Voice --> Clip["Transient MP3 clip"]
  Clip --> Player["Shared board/chapter player"]
  Player --> Stop["Stop / navigate / dispose"]
```

`NarrationPlanBuilder` projects the saved board's ordered panels through `BoardLetteringService`. Only an exactly matching approved script revision supplies the depicted instant and visible action; otherwise the saved author's panel `Prompt` is used, never `EffectivePrompt`. Lettering captions and dialogue follow reading order with speaker names. Dialogue falls back to the matching script only when no lettering layer has been saved; an empty saved layer or a panel without blocks in a saved layer does not restore script dialogue. Technical authoring metadata is not read. `BookNarrationPlanBuilder` uses only the chapter heading and **saved prose**, normalizes NFC, controls, whitespace and Markdown markers, and packs whole paragraphs/sentences into neutral `NarrationUnit` clips. Whitespace is the last split boundary; a word is never cut. Empty prose or a chapter beyond 30,000 normalized characters returns 422. Each clip is bounded to 4,000 characters.

`NarrationPlanResponse` contains `Locale`, `Hash` and ordered `Units` (`Number`, exact `Text`, `Hash`). Canonical hashes bind text, locale, configured voice/style/model and chapter identity. The only audio request fields are `UnitNumber`, `Locale` and the **whole plan** `PlanHash`; the API recomputes it, so any saved-text change gives `409 narration_stale`. Board routes are `/api/projects/{projectId}/boards/{boardId}/narration`; book routes are `/api/projects/{projectId}/book/chapters/{chapterId}/narration`, with `GET` for the plan and `POST /audio` for one clip. Authentication derives the owner and Cosmos lookups remain owner-partitioned; foreign resources and non-book chapter routes return 404. **GET never synthesizes and remains available when audio is disabled**, prioritizing the always-available transcript guardrail over the issue's illustrative disabled-GET sketch. Only audio is gated.

`NarrationSsml` uses `XElement`/`XText`, removes XML-forbidden controls and never interprets stored text as markup. Configuration alone supplies voice, style, model and format; headings pause 600 ms, paragraphs 700 ms, other segments 350 ms. `ISpeechSynthesizer` isolates the keyless REST adapter. The December 2026 spike from the existing API container succeeded on the existing private custom domain's **`POST /tts/cognitiveservices/v1`**, using a **plain Cognitive Services Entra bearer** and the existing **Cognitive Services User** role. French Harper with `MAI-Voice-2.1-Flash` produced HTTP 200 `audio/mpeg`; both plain and `narrator`-style samples were decoded and played by the native Windows MP3 decoder. No `aad#` resource-ID token, added role, SDK dependency, model deployment, key or public-network exception was needed.

Audio responses are private/no-store and nothing is persisted or queued. The shared Speech fixed-window limiter defaults to 20 synthesis requests/minute/owner/API instance, without waiting; 429 includes `Retry-After`. Size/empty errors are 422, disabled/availability failures 503, and upstream authentication failures 502 without provider details. `MaiStudio.Speech` records synthesis outcomes, character counts and latency through the existing lifecycle instrumentation, never text/SSML/audio.

`NarrationBar` reuses authenticated `SpeechApiClient` and `DotNetStreamReference`. It plays ordered panel/chapter clips only after an explicit gesture, pauses/stops, changes speed locally and prefetches at most one clip ahead. Only speed enters local storage; clips remain in session memory. Transcript/current-unit ARIA and image descriptions work without audio. Unsaved/busy/empty book chapters cannot start playback. Navigation, dialog close, chapter switch, disposal and `pagehide` invalidate late clips and release object URLs. See [user controls](functional-guide.md#listen-to-a-board-panel-or-book-chapter), [configuration and remaining live checks](deployment.md#speech-narration) and [privacy/preview disclosure](responsible-ai.md#what-data-does-narration-process).

## Frontend workshop

The authenticated root route (the workshop home, with a Studio creation hero) and `/projects` ("Mes histoires") both list the user's comics and books: each card opens `/studio/{projectId}`, the lists link to a new comic (`/studio`) and a new book (`/studio?type=book`), and the Studio header offers **Nouvelle BD** and **Nouveau livre**. Each comic or book can be permanently deleted from the library after explicit confirmation. Neither opening a card nor reading the Studio capabilities starts a model request. If the capability lookup fails, the Studio page says that no fallback editor is offered and links only to the library; see [Studio-only Web surface](#studio-only-web-surface) for the retired screens, the legacy redirects, the author tools and the retained lettering editor.

The Studio idea box creates a real owner-scoped project (comic or book) and sends the original idea with initial consent. A comic then starts a durable [Kickoff stage](#background-comic-preparation) on the existing preparation queue; a book submits a durable plan job. Context remains art direction (style and optional visual notes), not a legacy scaffold context. A failed or unconfirmed preparation/plan submission is recovered only through the explicit Studio actions, against the already-created project.

For Kickoff projects with no boards, the **Préparation** card in the Studio conversation resumes persisted progress, and refreshing the conversation requests atomic application of a completed stage through the consent-bound preparation endpoint. The storyboard, saved cast, missing-photo chips and character usage are shown read-only in the Studio panel; photo upload uses the paperclip. There is no readiness card with explicit resend/retry/apply buttons for comics any more; the **Scénario** author tool offers the explicit **Préparer ma BD** (a text-only Creator-stage preparation with refresh and re-dispatch recovery), and the API routes remain. The author's click on the confirmation of a **Paid** generation proposal explicitly approves the displayed script/storyboard revisions before the existing guided submission API is called. See the [functional guide](functional-guide.md#prepare-everything-with-mai).

For saved boards, the Studio panel shows the selected board with its saved-status counters and budget summary, per-panel version selection, the PNG image and the retained lettering section. Generated versions, status polling with bounded refresh retries, partial failures and PNG download remain available; effective-prompt inspection and per-panel downloads were retired from the Web UI. Legacy `/?generationId=...` links redirect through `/boards/new`, which resolves the owner's project directly, into the Studio. The **Détails et traces IA** author tool adds read-only AI-trace metadata for the board.

The authenticated `GET` and `PUT /api/projects/{projectId}/comic-script` resource reads and saves one draft per comic project in its existing owner partition. The Studio panel reads it and the **Scénario** author tool writes it, through the same owner-scoped route with the numeric draft revision. The optional `comicScriptJson` project property contains a separately versioned contract (schema 1) and a server-incremented draft revision. A legacy project without the property has no script (`204`); no migration is required. Tracked EF Cosmos updates preserve unmodeled top-level properties, so older project writers can continue to update their fields. Saves check the submitted draft revision and the project ETag; conflicts return `409` without replacing the stored draft. Validation requires unique IDs, consecutive scene/panel/dialogue order, format-compatible panel counts, and project-owned speakers and visible characters. Text may be unspecified; `null` dialogue means unknown and an empty list means deliberately silent. The script is removed with the project document. A saved but incomplete first-release draft opens in the Studio: its project overview no longer fails, and layout options are simply not offered until the script is complete.

Script saves do not queue work or modify a generation snapshot. Free-form submissions freeze their submitted prompts, not the mutable script. The **Adapter cette planche** action of the Scénario author tool is the explicit action that adapts a legacy saved board's prompt fields into a script draft; older boards without a script still open in the Studio.

`POST /api/projects/{projectId}/comic-script/proposals` runs the foreground `ComicScriptCreator` against the brief, project context, and selected project-character IDs. It returns one structured proposal, or two alternatives when supplied the first proposal's promise/ending. Strict parsing and script validation enforce the requested panel count, supplied character IDs, and distinct ending text; these are structural checks, not editorial-quality proof. Invalid output permits one format repair, not an open-ended creative loop; refusals fail without a safety-bypass repair. Proposals are not persisted by this endpoint; the Scénario author tool calls it for its one- or two-variant proposals. No images, storyboard prompts, boards, or queue messages are created.

Creator, reviewer, and targeted editorial calls ask for JSON in their instructions but do not send `response_format: json_object`, which the deployed MAI-Thinking-1 endpoint rejects. Their existing bounded, strict parsing and validation remain mandatory; provider-enforced JSON mode is not used.

`ComicScriptReviewer` provides optional, non-blocking advice on a saved script revision through `GET`/`POST /api/projects/{projectId}/comic-script/review`. It makes an explicit foreground text request in separate context, with a 90-second deadline, at most eight located findings, and no automatic correction or format-repair loop. Categories cover redundant panels, absent scene change, skipped action, premature reveal, explanatory dialogue, and reading-order ambiguity. Findings include severity, rationale, a local proposed edit, and uncalibrated confidence; structural validation does not establish their correctness. Optional intentional-exception notes are limited to 800 characters.

The version-1 review contract and trace are retained in the project's `comicScriptReviewsJson`, up to 20 reviews, with one stored review per saved script revision. Repeating the same revision/notes reuses it; changed notes, stale script/review revisions, and concurrent ETag writes return conflicts. `PUT /api/projects/{projectId}/comic-script/review/{reviewId}/findings/{findingId}/decision` records one explicit accept/reject decision per finding without modifying the script or approving the story. Review history is deleted with the project. Missing/failed advice does not block editing, generation, or export. Creator/reviewer calls are distinct from prompt-only scaffolding, board `Budget`, and the `CreativeExecution` ledger; script advice is not the ledger's panel-candidate review state or an autonomous image reviewer. The Studio keeps a script-review panel (`ComicScriptReviewPanel`) that reads the saved review, offers the separate paid **Lancer une revue du scénario (appel payant)** button and records accept/ignore decisions; the Scénario author tool hosts it as an optional panel. See the [functional guide](functional-guide.md#script-storyboard-and-visual-bible-work-in-the-studio) for what the Studio offers and its limitations.

The targeted editorial actions use `/api/projects/{projectId}/comic-script/editorial` in the owning comic partition. The Scénario author tool's editorial panel calls them (including the one-step Undo), and the Studio adapters remain. `POST /proposals` alone calls the existing text deployment: one structured attempt, no repair, a 90-second deadline, and bounded selected text. The version-1 scope names the project, current script revision, scene and (for panel actions) panel. The API constructs the allowed text targets: active visual fields in the scene, up to 32 eligible lines in one panel, or the ending summary and the final panel’s active visual field. It rejects unauthorized targets, changed IDs or line order, blank or oversized replacements, non-shortening dialogue, and no-op edits. Structural validation does not establish editorial quality.

`POST /preview` deterministically revalidates the proposal and returns before/after entries, rationale, storyboard approval status, and a point-in-time comparison of selected art on up to 25 recent boards. Only an accepted guided snapshot with a supported layout, exact source revision and stable panel mapping can establish changed original visual input. Other provenance is unknown. `POST /apply` recomputes the comparison and checks the preview version, script revision and project ETag in a conditional save. `POST /undo` restores the previous script text as a new revision, only when the latest revision matches the version-1 `comicEditorialUndoJson` checkpoint. Ordinary manual saves clear it. Neither write reactivates an old approval or modifies stored approval, preparation, advice, accepted snapshots, artwork selection or separate lettering. `GET /continuity` selects a scene’s existing deterministic warnings and exceptions, without gating or writing. Preview, reject, apply, undo and continuity do not call the model or queue generation.

`GET` and `PUT /api/projects/{projectId}/comic-storyboard` work within the authenticated comic project's owner partition. The optional schema-1 `comicStoryboardJson` stores one revisioned draft: source script revision, template, stable scene/panel IDs, numbered slots, framing notes, provisional text-safe rectangles in panel percentages, and omitted panel IDs. The API reads the current saved script and storyboard from the same document. Dialogue is projected from the script for display, not saved in the storyboard. The API supplies template geometry in the script's reading order. The Studio panel reads the saved storyboard and the **Brouillon du storyboard** author tool prepares, updates and remaps it through these routes.

Saves validate the source and storyboard revisions, slot and source membership, and exactly which retained panels are confirmed for removal. The project ETag protects writes from concurrent updates. When the source advances, the old draft remains saved until a mapping to the newer script is previewed and saved through the API; the API does not pair older placements with newer dialogue automatically. Projects without drafts need no migration. Reading, saving and previewing drafts does not call models or queue work. The **Brouillon du storyboard** author tool previews and saves the manual remap, with an explicit confirmation for removed panels; see the [author tools](#author-tools).

On explicit request, `GET /api/projects/{projectId}/comic-script/editorial/pacing` checks the saved script and storyboard revisions in the owner’s partition and derives exactly three advisory pacing options without a model. Each option contains a supported template and an ordered subset of stable panel IDs. When reducing the count, the rule samples the reference sequence without reordering it and retains the opening and closing beats. These reads cannot write, approve, alter accepted inputs, or queue work. The **Brouillon du storyboard** author tool presents the advisory pacing options as previewable variants that can be applied and undone; applying one clears storyboard approval, so a new approval is required.

Explicit apply recomputes the original option and canonical reading order from the owner’s saved source and checks an opaque version bound to both revisions and the project ETag. The request names only source panels and numbered destinations; the API keeps the exact server-side content, derives the final omissions (including displaced or still-unmapped panels), and requires an exact discard confirmation. The new script revision retains all content. One conditional Cosmos project write commits the new script/storyboard pair, clears storyboard approval and stores the prior mapping for a single revision-bound undo. Undo restores that mapping without restoring approval, or removes the draft if no storyboard existed, while advancing the script revision. Neither action updates accepted board inputs, selected artwork or the separate lettering layer, or invokes providers or queues.

`POST /api/projects/{projectId}/comic-storyboard/approval` explicitly approves the exact saved `scriptRevision` and `storyboardRevision`. The API assigns an approval ID and timestamp, records the reading direction and occupied slot geometry in the same project document, and checks its ETag. Saving a storyboard revision clears approval; advancing the script makes an old storyboard's approval inapplicable. Reviewer dispositions are separate. After using an approval, requesting another for the same revisions must include the consumed `previousApprovalId`.

`POST /api/projects/{projectId}/guided-boards` accepts `scriptRevision`, `storyboardRevision`, `approvalId`, and optionally `visualBible` with the exact bible revision and entry IDs per stable storyboard panel ID. The API validates the current persisted tuple, mapping and selection in the owner's partition. It derives visual inputs from saved script, storyboard and selected bible fields, not from caller prompts, context, template or settings overrides. It consumes the approval in the same conditional project write as the submission lease, before creating a board, capturing references or enqueueing. A stale/used token, stale bible revision or ETag race returns `409` without queueing the rejected request. Once the write commits, even a later retention or dispatch failure requires a new explicit approval to submit another run. Approval never calls a model; only the separate submission invokes the existing worker. The **Illustration guidée** step of the Brouillon du storyboard author tool (approval, then a separate submission with its own confirmation) and the Studio's generation confirmation both reach this service. `/api/projects/{projectId}/boards` and `/api/generations` retain the free-form contract and need no approval; the **Planche libre** author tool is the Web caller of the former.

`GET` and `PUT /api/projects/{projectId}/visual-bible` read and save the comic project's optional `visualBibleJson` in the same owner-partitioned document. Schema 1 uses server-assigned stable entry IDs, entry versions and a separate save revision. Saves compare the submitted revision and project ETag. Character entries use the existing project identity; all entries can link only uploads currently attached to that project. Saving verifies owner, blob path and availability, and records the storage ETag of each linked version. It does not duplicate uploads, call a model or change storyboard approval. A project with no bible reads as an empty revision 0. The **Bible visuelle** author tool edits it with a versioned save and a reload on conflict; the chat can also propose bounded appearance edits (see the [functional guide](functional-guide.md#script-storyboard-and-visual-bible-work-in-the-studio)).

The continuity routes read and write the optional schema-1 `comicContinuityJson` in that same owner partition. Before/after facts reference stable script scene/panel IDs, project characters, and saved bible location and prop IDs. They never copy canonical guidance. `null` visible-character or held-prop lists mean unknown; an empty list is explicit. No script is `204`; a saved script without continuity starts at revision 0.

Fact saves and explicit warning decisions compare the continuity, script and bible revisions plus the project ETag; conflicts return `409`. Warnings are recomputed from explicit facts at consecutive panel boundaries within each scene. Decisions reference the exact warning and sources. A change to saved facts drops prior decisions. When the source revisions or recorded identities no longer match, reads return only still-applicable facts for review, not old warnings or decisions; the author must explicitly save them against the current sources. Editing continuity does not change approval, advisory script review, preparation or previously accepted inputs, and does not call models or queue work. The **Continuité** author tool edits the facts and records the author's decisions about warnings (revision-checked); the Studio also reads saved continuity facts through its deterministic adapter, and the chat has no counterpart for those decisions.

Panel progress is refreshed by the Studio's 5-second status polling of the board/generation; there is no per-panel push notification to the Web client any more.

The lettering editor (retained, see [Studio-only Web surface](#studio-only-web-surface) and the [functional guide](functional-guide.md#edit-board-lettering)) uses the authenticated, uncached `GET` and `PUT /api/projects/{projectId}/boards/{boardId}/lettering`. Guided submission freezes explicit dialogue and speaker identities from the accepted script/approval into `letteringSourceJson` alongside the input snapshot. The API pairs saved panel-list order with actual composition slots, including sparse and right-to-left layouts. Older and free-form boards without this source support manual text; the API does not reconstruct dialogue or speakers from prompts or the current project.

`letteringLayerJson` is an optional schema-1 output on the owner-partitioned board document. A missing layer reads as `layer: null`; creation requires `expectedRevision: 0`. Saves validate consecutive reading order, panel and speaker membership, supported kinds and fonts, and positions in thousandths of the panel. The separate lettering revision and board ETag reject stale saves with `409`; writes also wait for active artwork operations. Only the lettering field changes. There are no changes to queue contracts, accepted snapshots, approval, image selection or storage artifacts, and the layer is removed with its board. The browser positioning surface is not the final lettering renderer.

The Result PNG URL identifies the current composition and saved lettering revisions. For a nonempty layer the API overlays it on the existing, owner-scoped composed PNG using the same panel slot geometry and packaged Skia fonts. It does not publish a new blob. The API rejects a stale request or a composition still awaiting the selected artwork and rechecks revisions before returning a rendered overlay. The workshop uses the same authenticated response bytes for preview and download. A missing or empty layer keeps the original unlettered PNG, as does the unversioned board endpoint. The versioned PNG is not used by EPUB or per-panel downloads. The manual flag for text baked into a selected artwork was retired with the illustration editor; no model, OCR, or image modification is involved in the lettering warnings, which are deterministic.

The visual-bible impact route is an uncached, authenticated `GET /api/projects/{projectId}/boards/{boardId}/visual-bible-impact`; the Studio's **Détails et traces IA** author tool shows the impact report after an explicit click. The API reads one board within the owner's project and compares the explicitly selected panel-entry IDs, entry versions and accepted reference hashes in snapshots v3/v4 with the saved bible and current attached uploads. A continuity-only snapshot does not establish a visual selection. It streams eligible source images (up to 10 MiB each) at most once per distinct selected reference across up to eight panels, with a 30-second comparison deadline. The report distinguishes changes and missing dependencies from unknown provenance and verified unaffected panels. No storage paths or ETags are exposed. These reads do not modify approval, snapshots or selection, queue work, or call a model.

In the Studio, a book shows a chapter navigator with the saved plan and prose/image states. The Studio polls the saved plan; chapter writing, illustration and bounded plan edits are proposals confirmed by the author (see the [functional guide](functional-guide.md#work-on-a-book-in-studio)). Book prose and images run in the foreground in `BookService` rather than in a worker, so the page must stay open while API operations complete. Navigation guards warn about unsaved edits. The former chapter editor with explicit save and browser-coordinated "generate missing" was retired; the **Plan du livre** author tool creates or recreates the chapter plan (without characters) and **Détails et traces IA** shows read-only plan, prose and image traces.

Both project types offer owner-authenticated EPUB downloads through `GET /api/projects/{projectId}/export/epub` (the Studio **Exporter** section). The API's `EpubExportService` reads an owner-partition-scoped project snapshot and, for comics, its owner-scoped boards. Private PNG reads additionally require the authenticated owner's artifact prefix. Books use saved chapter-number order and optional illustrations; comics use composed boards in ascending creation order with per-page PNG viewports. XML APIs encode all authored text, and generated package paths never use user-authored identifiers or titles. The API builds the ZIP in an automatically deleted temporary file, rewinds it only after successful packaging, and streams it with `Cache-Control: no-store`; cancellation or failure disposes partial output. No export artifact is persisted in Storage. The existing authenticated browser HTTP client obtains the response before a short-lived object URL triggers download; CORS exposes only the additional filename response header. See [EPUB export](functional-guide.md#export-as-an-epub-ebook) for content requirements and reader limitations.

The shell uses CSS theme tokens and Radzen components. Light/dark mode defaults to browser preference; only the theme choice is stored locally. Library artwork identifies the format, not a generated cover. The [UX design](ux-design.md) and prototype record design rationale, not an additional deployment surface.

## Background comic preparation

The authenticated base path is `/api/projects/{projectId}/comic-preparation`. Only the owning user can submit, read, or redispatch. Foreign, missing, non-comic and deleting projects are not exposed.

The manual Creator stage below is an API contract. Its Web successor is the explicit **Préparer ma BD** action of the Scénario author tool (text-only, no images), which starts the Creator stage, reads its status and offers refresh and re-dispatch recovery; the former Web **Story → Prepare my comic** action was retired in #147. The Studio's preparation and chat adapters run server-side and use the same services; status reads submit no command, and an unconfirmed response is reconciled with status reads, not another creator POST. Stale or terminal work never restarts automatically. Foreground proposals and optional advisory review remain separate.

The `Kickoff` checkpoint (the Studio's idea action) uses an independent slot on that same workflow/queue, not the manual Creator slot. It prepares one cast/script proposal from text-only idea/brief, saved context and the full existing character ID/name set. It sends no photos/reference bytes or project/owner identifiers to the text model. The [creator contract](comic-script-creator.md#wizard-kickoff-preparation) defines request bounds, safe normalized names, at most six new cast keys and orphan-reference checks. The worker resolves final stable IDs and checkpoints a revision-0 proposal and cast; only the separate apply endpoint writes the editable project content. No automatic review, alternatives, visual bible or continuity records are created.

| Method and suffix | Contract |
| --- | --- |
| `GET` | Returns `{ schemaVersion: 1, creator, review, kickoff }` with nullable independent stages. The read itself does not write or enqueue. Use it to resume after closing the page or losing a response; polling is sufficient without notifications. A completed Kickoff can then be applied by the separate apply route. |
| `POST /creator` | Accepts `{ schemaVersion: 1, revision, brief, characterIds }`. Use revision `0` only when there is no saved script; otherwise send the exact saved revision. One proposal, no alternatives. The brief, project context, and up to 32 selected character IDs/names are bounded and checkpointed. |
| `POST /kickoff` | Accepts `{ schemaVersion: 1, idea, template, audience?, genreTone? }` only without a saved script or storyboard. Starts at revision 0; reuses an existing nonterminal/completed stage without redispatch. Explicit retry of an unapplied failed/expired/unknown/stale stage can allocate a new stage and call allowance while the project remains pristine. |
| `POST /kickoff/{stageId}/apply` | Applies a completed, current cast/proposal atomically, or replays the persisted applied result. Returns `{ scriptRevision: 1, storyboardRevision: 1, characters }`; stale inputs/concurrent writes return `409` without partial application. An inaccessible or missing stage returns `404`. |
| `POST /review` | Accepts `{ schemaVersion: 1, scriptRevision, intentionalExceptions? }` for a positive saved revision. Notes are limited to 800 characters. It runs only on explicit request, regardless of creator status, and never reviews an unsaved proposal. |
| `POST /{stageId}/dispatch` | Explicitly redispatches that same stage once `retryDispatchAt` is reached. A `409` means it is stale, too early, or no longer retryable; a stage ID the caller cannot access returns `404`. |

Start/dispatch commands return the stage (`202` in progress, `200` for an existing terminal result, `503` with the stage if the send was unconfirmed). For manual Creator/Review stages, identical same-revision submissions reuse the stage; different inputs conflict with `409`. Kickoff instead reuses its existing pending/completed stage; changing the submitted brief does not restart it. Status includes `id`, `scriptRevision`, `state`, `reason`, `deadline`, `dispatchAttempts`, nullable `retryDispatchAt`, `reservedCalls`, call outcomes with nullable token counts, and optional additive Kickoff fields `appliedAt`, `cast` and `template`. `proposal`, `review` and `cast` are exposed only for current checkpointed results. The latest Creator, Review and Kickoff slots are independent in `comicPreparationJson`; replacing one preserves the others. Edits make unapplied obsolete results `Stale` and suppress their outputs. Project deletion removes all slots. Manual proposal application still requires an explicit revision-checked script save; Kickoff has the atomic exception below. Neither preparation nor apply approves a storyboard, submits a board or calls an image model. Advisory results and failures do not gate approval or depend on review evaluation.

The API conditionally checkpoints a dispatch attempt before sending a versioned identity-only message to `comic-preparation-jobs`. `Dispatching`, `DispatchUnconfirmed`, and `Queued` can be redispatched explicitly within five minutes and at most three sends. The worker's first conditional call reservation also acquires a lease bounded by that original deadline. Creator and Kickoff each allow one creator call plus at most one format repair (two reserved invocations per stage); Review allows one call. SDK retries are disabled on this worker. Redelivery before a reservation can pick up the stage; duplicate delivery during a lease or after an output cannot call again. The project ETag, stage ID, lease and input revision fence every reservation and output commit. These text-preparation limits are independent of the board `Budget` and `CreativeExecution` ledger, not prices or additional image allowance.

At the deadline, unstarted work is `Expired`; an abandoned reservation without confirmed output is `Unknown`. Known failures are `Failed`; provider usage is included only when observed and checkpointed. A reservation can be consumed before a provider call starts; a lost response or output checkpoint may instead mean the provider ran or billed even though no usable result exists. Redispatch never replays a reserved call. A new explicit terminal Kickoff retry grants a new stage budget and can incur further text charges; these limits are not an exactly-once billing guarantee. Failures/refusals leave cast, saved script and storyboard unchanged.

### Atomic Kickoff application

The API accepts apply only for the owning comic project's completed revision-0 proposal with resolved cast. Before first application it rechecks that **both** `comicScriptJson` and `comicStoryboardJson` are absent, context is identical to the checkpoint and the **full** existing character ID/name set still matches, including unused characters. Script character-reference validation and storyboard placement validation run before persistence. It appends new cast, saves script revision 1, initializes storyboard revision 1 and stores `AppliedAt`/`AppliedResult` in **one ETag-conditional project write**. A conflict never rebases the prepared content onto concurrent edits. No visual bible or continuity field is created.

`ComicStoryboardInitializer` uses the requested template and the saved script's reading order, copies panel framing (bounded to the storyboard field limit) and adds a fixed provisional text-safe rectangle only when a panel has dialogue. This deterministic layout is not rendered lettering or editorial-quality approval. The storyboard is saved **without approval**. The persistent applied marker prevents the new script/cast from making their own stage stale; repeating apply returns the original applied result, not a second write or a reset of later edits.

```mermaid
sequenceDiagram
    actor Author
    participant Web as Studio (Web)
    participant API as API (assistant turn and preparation services)
    participant Queue as Existing preparation queue
    participant Worker as Text preparation worker
    participant Store as Owner-scoped project store
    Author->>Web: Démarrer et préparer ma BD
    Web->>API: Assistant turn with initial consent
    API->>Store: Checkpoint Kickoff stage
    API->>Queue: Existing schema-1 message with stage ID
    Queue->>Worker: Deliver message
    Worker->>Store: Look up persisted stage and reserve text calls
    Note over Worker,Store: One creator call, at most one format repair - no photos or images
    Worker->>Store: Checkpoint cast / proposal
    Web->>API: Refresh conversation (read preparation status)
    opt Completed and previously saved author consent
        API->>Store: One conditional write: cast + script 1 + unapproved storyboard 1 + marker
        API-->>Web: Applied revisions and characters in the conversation
    end
    Author->>Web: Read, retouch through chat, optionally attach photos
    Author->>Web: Ask to create the board, then confirm the Paid proposal
    Web->>API: Confirmation
    API->>Store: Approve displayed revisions, then submit guided board
    Note over Web,API: Only this explicit confirmation queues illustration
```

### Coordinated Kickoff rollout

Deploy **workers that understand Kickoff first, then API, then Web**, as a coordinated release. Stop/drain old preparation-worker executions before allowing the new API to enqueue Kickoff stages: old workers must not consume them. Older schema-1 readers can ignore the additive `kickoff` field, but that is not worker-consumption compatibility (nor permission to let an older checkpoint writer replace new state). The existing queue message version stays **1**: messages carry the stage ID, and the worker discovers the kind/input from the persisted checkpoint. There is no new queue, model, dependency or data migration. `azure.yaml` and the Bicep graph still package the same five services; they do not themselves guarantee this release order. This is a deployment requirement, not a claim that rollout or live verification has occurred.

## Azure topology

```mermaid
flowchart TB
    Browser[User browser] -->|Load Blazor application| SWA[Static Web Apps - West Europe]
    Entra[Microsoft Entra ID] -->|Sign-in and API token| Browser
    Browser -->|Entra access token over HTTPS| API[Container Apps API - public ingress]
    subgraph VNet[Virtual network]
        subgraph CAE[Container Apps environment]
            API
            Dapr[API Dapr sidecar]
            BoardJob[Board generation job]
            PlanJob[Book plan generation job]
            PrepJob[Comic preparation - Creator, Review, Kickoff]
        end
        PE[Private endpoints and private DNS]
    end
    API --- Dapr
    API --> PE
    BoardJob --> PE
    PlanJob --> PE
    PrepJob --> PE
    PE --> Storage[Storage - blobs]
    PE --> ServiceBus[Service Bus Premium - queues]
    PE --> Cosmos[Cosmos DB]
    PE --> Foundry[Microsoft Foundry and MAI deployments]
    PE --> Search[AI Search - provisioned dependency]
    Dapr -->|Managed identity output binding| SignalR[Azure SignalR Service - no Web subscriber]
    API -->|Submit board, book-plan and preparation messages| ServiceBus
    ServiceBus -->|generation-jobs - KEDA and PeekLock| BoardJob
    ServiceBus -->|book-plan-jobs - KEDA and PeekLock| PlanJob
    ServiceBus -->|comic-preparation-jobs - KEDA and PeekLock| PrepJob
    BoardJob -->|panel-generation-started and completed| ServiceBus
    ServiceBus -->|Managed identity input bindings| Dapr
    Dapr -->|Internal notification callbacks| API
    Browser -.->|Status and image reads; active refresh every 5 s| API
    ACR[Container Registry] --> API
    ACR --> BoardJob
    ACR --> PlanJob
    ACR --> PrepJob
    API -. telemetry .-> Monitor[Application Insights and Log Analytics]
    BoardJob -. telemetry .-> Monitor
    PlanJob -. telemetry .-> Monitor
    Workbook[Comics operations workbook] -->|Queries logs and metrics| Monitor
```

The browser runs Blazor and calls the API directly; Static Web Apps is not an API proxy. In the Studio, a saved board is shown with its composed image and per-panel versions. Static Web Apps is deployed in West Europe, independently of the primary region. The Container Apps environment has external API ingress and VNet integration for private backend access. Storage, Cosmos DB, AI Search, and Foundry use private endpoints. Container Registry is public in the reference deployment and also has a private endpoint.

SignalR runs in Default mode: the API hosts the server-push-only hub while the service handles client connections. Negotiation binds the authenticated user's identifier to the connection. Since #147 the Web no longer opens a SignalR connection, so the service, the hub, the notification controller and the Dapr output binding remain provisioned and active on the API side but currently have no Web subscriber; Static Web Apps and the authenticated API remain public entry points, and SignalR remains an entry point for any other client that connects.

The API supplies its shared Azure Identity credential explicitly to the SignalR SDK, so Container Apps managed-identity authentication uses the platform identity endpoint rather than VM IMDS. While a board is pending or processing, the Studio reloads persisted status every five seconds. This polling is now the only mechanism by which the Web learns of progress, including the assembled board after the last panel completes.

## Generation sequence

```mermaid
sequenceDiagram
    actor User
    participant Web as Blazor
    participant API
    participant DB as Cosmos DB
    participant Queue as Service Bus board queue
    participant Job as Board job
    participant MAI as Foundry MAI models
    participant Blob
    participant Events as Service Bus panel event queues
    participant Dapr as API Dapr sidecar and callbacks
    participant SignalR as Azure SignalR
    opt Scaffold from a story - only the Planche libre author tool calls it
        User->>Web: Describe story in "Partir d'une idée"
        Web->>API: Request scaffold with Entra token
        API->>MAI: Generate structured title, context and panels
        MAI-->>API: Return scaffold and available usage
        API->>Blob: Save owner-scoped scaffold trace
        API-->>Web: Return editable per-panel prompts, trace and scaffold ID
    end
    Web->>API: Create project, characters and references
    API->>DB: Save owner-scoped metadata
    API->>Blob: Save uploaded references
    Note over Web,API: The Studio sends chat turns - the API reads the saved script and storyboard, proposes bounded changes and applies the confirmed ones; the author tools save script, storyboard, pacing and editorial changes through the same owner-scoped routes with numeric revisions
    User->>Web: Ask to create the board, review the Paid proposal
    alt Guided board
        Web->>API: Author confirms the proposal
        API->>DB: Approve the saved script and storyboard revisions with project ETag
        API->>DB: Validate and consume approval in the submission lease write
    else Free-form board - Planche libre author tool, one POST after paid confirmation
        Web->>API: Submit editable prompts and template
        API->>DB: Acquire submission lease
    end
    API->>DB: Persist Pending generation as cleanup anchor
    API->>Blob: Retain private owner/run-scoped reference bytes
    API->>DB: Persist versioned immutable input snapshot
    API->>Queue: Enqueue schema-3 message with run ID
    API-->>Web: Return saved board, not generated output
    Queue->>Job: Deliver work
    Job->>DB: Check owner/project lifecycle, persist budgeted attempt and execution claim
    Note over Job,DB: Checkpoint run-budget and operation-ledger reservations before each model call
    loop Prepare panel prompts and references
        opt Rewrite enabled
            Job->>MAI: Rewrite scene prompt
        end
        Job->>Blob: Read and verify retained snapshot references
    end
    Note over Web,API: Studio polls status every 5 s while Pending or Processing
    par Each prepared image within the configured concurrency limit
        Job->>Events: Enqueue panel-started notification
        Job->>MAI: Generate text-only or reference-guided image
        opt Transient failure and retries remain
            MAI-->>Job: Failure and optional Retry-After
            Note over Job,MAI: Honor provider delay, HTTP 429 without one waits at least 60 s
            Job->>MAI: Retry image request
        end
        alt Image available
            Job->>Blob: Save panel PNG
            Job->>DB: Save Completed panel and path
        else Permanent rejection or exhausted image retries
            Job->>DB: Save Failed panel and error
        end
        Job->>Events: Enqueue panel-completed notification
        Events->>Dapr: Deliver event through Service Bus input binding
        Dapr->>SignalR: Output binding with ownerId as user
        Note over SignalR,Web: No Web subscriber receives this notification any more
    end
    loop Every 5 seconds while Pending or Processing
        Web->>API: Read saved status and available artifacts
        API-->>Web: Status and available private image streams
        Web->>Web: Render each downloaded panel and the final board
    end
    Job->>Blob: Save composed board with placeholders if needed
    Job->>DB: Mark board Completed
    Web->>API: Read status and download artifacts
    API-->>Web: Owner-authorized status and image streams
```

The worker requests regular panels at 1024 x 1024 and full-width slots at 1365 x 768, within MAI's 1,048,576-pixel limit. It prepares prompts and references before running independent image requests with bounded concurrency, serializes Cosmos checkpoints as each panel reaches a terminal state, and composes only after all panel workers settle. Composition crops without distortion to the selected board slots. A failed panel leaves a placeholder without canceling unrelated panels or board completion.

### Image invocation paths

- **Comic panels:** the board job optionally rewrites frozen context and scene text with an Agent Framework chat agent. Snapshot-backed runs resolve selected characters and retained reference bytes from their accepted snapshot, not current project metadata, then combine references into a sheet. Legacy runs retain the historical live-reference path. Text-only generation calls `/mai/v1/images/generations` with integer `width` and `height`; reference-guided generation uses the image-edit SDK operation against `/mai/v1` with multipart `size`. Image requests use the Cognitive Services token scope.
- **Chapter illustrations:** `BookService` uses the saved image prompt or constructs one from context, title, summary, and continuity. It reads only linked characters' photos in the owner's partition and composes an optional identity reference sheet. With a sheet, `FoundryImageGenerator` uses its existing image-edit path; without links/photos it keeps `/mai/v1/images/generations` and integer `width`/`height` for a 1024 x 1024 image. Identity guidance augments only the outgoing prompt, not the saved scene. Missing photos fail their chapter independently.
- **Text:** API/job chat agents use `/openai/v1/` with the `https://ai.azure.com/.default` token scope.

Both image paths save private artifacts in `generations`. Chapter regeneration overwrites a stable image path; a new comic board gets a new generation ID.

### Request traceability

Every model invocation records an `AiGenerationTrace`: provider, configured model/deployment, operation, safe request/correlation ID, UTC start/completion times, duration, outcome, and independently nullable input/output/total token counts. Image requests also record their requested count and dimensions. Prompt rewrites and images have separate records on each panel; book-plan, chapter-prose, and chapter-image requests retain their own lists. Retries append requests rather than combining usage. Composing a board is not a model invocation and does not invent an additional usage record.

Capture does not imply durable retention for every operation: creator-proposal traces are currently local to the request and are not returned or saved with proposals. A successfully saved script review retains its trace with the review; an unsuccessful or conflicting save does not provide a durable record of every attempted review call. Concurrent review requests can both reach the provider before only one saves under the project ETag. Neither proposal nor review history is an exactly-once spending ledger.

Usage is `provider-reported` only when the response supplies counters. Missing counters remain null; totals are not inferred from partial data or summed across requests. The contract also supports explicitly `estimated` usage, but the application does not currently estimate tokens. Metadata capture failures emit operational telemetry without model payloads and do not fail otherwise successful content generation.

Chat SDK usage types can normalize absent fields to zero, so a per-request `ChatClient` decorator captures field presence from the response before agent-level normalization. It retains only allowlisted counters and correlation IDs, never the raw response. Its source is linked into the three backend projects to reuse their existing OpenAI dependency without adding that dependency to the shared entity library.

Project documents use schema 3; new comic generations use schema 4 with owned trace, snapshot, and attempt data, advancing to schema 5 when panel-version commands are accepted. Older documents load with empty trace/attempt/version collections and no snapshot. API responses expose only the allowlisted trace fields. The Studio's **Détails et traces IA** author tool shows them read-only as compact "AI · …" metadata badges for scaffold, panel image, prompt-rewrite and version requests (comics) and for book-plan, chapter-prose and chapter-image requests (books); it relaunches and modifies nothing, and the inline indicators of the retired editors no longer exist. Unknown usage is never presented as zero.

Scaffold usage is saved immediately as `<sha256-owner-prefix>/<scaffold-id-N>/scaffold-trace.json` in the private `generations` container. The API returns an opaque scaffold ID, not a client-editable usage claim. Saving the scaffold into a new project or board resolves its metadata under the authenticated owner and attaches the traces and sidecar ID in Cosmos. Project deletion includes these linked sidecar prefixes. Project and board identifiers remain independently generated, preserving creation/retry behavior. Only trace metadata is in the sidecar; draft text still travels through the browser until saved. Unclaimed scaffold sidecars have no automatic expiration and remain until the environment is removed. If sidecar persistence fails, the generated draft and in-memory trace are still returned without a scaffold ID.

Request history describes the model calls, not authorship of subsequent manual edits or a billing ledger. See [responsible AI](responsible-ai.md#what-generation-trace-and-usage-data-is-retained) for retention and privacy limits.

### Durable comic run budgets

The API persists a version-1 `Budget` on each accepted board before queue submission. The API and board worker use built-in limits when the `GenerationBudget` section is absent. This optional section controls `MaxModelCalls` (default 64, range 1–1000), `MaxAttempts` (32, range 1–100), `MaxRetriesPerStage` (3, range 0–10), and `MaxDurationSeconds` (1800, range 1–86400). Standard .NET environment overrides are `GenerationBudget__MaxModelCalls`, `GenerationBudget__MaxAttempts`, `GenerationBudget__MaxRetriesPerStage`, and `GenerationBudget__MaxDurationSeconds`. Set overrides on both workloads for consistent new/legacy policy. These are operational defaults, not product quality/cost approval or per-stage performance release gates.

The policy and absolute deadline are frozen for that run; queue time, provider backoff, redelivery, and later panel correction rounds do not reset them. Each model-generating execution reserves a run attempt before work; model-free composition commands are exempt from run-budget exhaustion but retain their operation-ledger limits. Each prompt rewrite or image request atomically increments the run's reserved-call count and its stable logical stage's count, and saves an allowlisted trace **before** invoking the model. All parallel panel reservations and checkpoints share one gate; the generation document's Cosmos ETag arbitrates competing processes. Failed or uncertain writes cannot authorize that call. SDK retries are disabled in the board worker so each provider retry must obtain another reservation. Image stages also respect the frozen image retry setting; the smaller retry ceiling applies. A prompt rewrite has no automatic retries.

Reservations are never refunded, including cancellation, lost responses, or process loss. They bound possible provider work, not successful images or billing. A trace saved as `reserved` with no terminal checkpoint has an **unknown provider outcome**: the process may have stopped before sending, or after the provider accepted it. `ProviderOutcome` distinguishes unknown outcomes from observed responses and success; absent usage counters stay null/`unavailable`. The application has no configured versioned pricing source, so **cost is unavailable** and no monetary estimate is displayed.

Exhaustion saves `call-limit`, `retry-limit`, `attempt-limit`, or `deadline`, a plain-language generation error, and terminal failed state rather than leaving automatic work pending. Shutdown/lock cancellation remains recoverable within the original budget. Existing successful panels, selected versions, and board artifacts are retained. Creating more candidates requires remaining run budget; explicitly selecting and composing already-saved artwork is model-free and remains possible after exhaustion. Start a new board run for further generation after its deadline or cumulative limits; changing configuration does not replenish an existing run.

Generation detail responses expose the frozen limits, reservation counts, deadline, stage operation/status/update time, and stop reason; the Studio panel shows its current-budget summary, and the **Détails et traces IA** author tool shows the collapsed, read-only **Exécution du harnais créatif** summary (reserved and maximum calls, started and maximum attempts, state and stop messages); the former expandable per-stage table was retired from the Web UI. Stage checkpoints cover retained-reference loading, prompt rewrites, individual panel images, composition, and final artifact persistence. A `processing` stage whose update time no longer advances identifies where work stalled without exposing model payloads. Stage events use structured `RunId`, `StageId`, `Operation`, `AttemptId`, `InputVersion`, `Status`, `ReservedCalls`, and `StopReason` properties; they never log stories, prompts, reference bytes, provider bodies, or credentials. These durable diagnostics complement the [async telemetry](#async-telemetry).

The budget/trace fields are additive; existing schemas 2/3/4 queue messages and saved projects remain readable. An old generation without a budget receives one once, under its ETag, on its next execution. Existing attempts and non-duplicated trace history seed conservative counters; `HistoricalConsumptionKnown=false` explicitly discloses that pre-upgrade consumption cannot be reconstructed fully. Its deadline starts at that initialization, not an invented historical acceptance time. **Replace all older board workers before enabling the budget-aware API producer**: older workers do not enforce these additive fields. No migration or queue-message downgrade is required. Foreground scaffolding, chapter generation, and book-plan jobs are separate operations and are not part of a comic board run's budget.

### Immutable comic inputs and correlation

Free-form submissions persist `InputSnapshot` version 1 before enqueueing. It freezes the title, description, context, rewrite decision, layout, ordered panel prompts/selections, and selected character names/descriptions (currently the character's `Name` field). Guided submissions without a bible selection persist version 2 with the same input envelope and `StoryboardApproval`: approval ID and time, exact script and storyboard revisions, template, reading direction, grid dimensions, and stable scene/panel IDs with their original occupied slot geometry. Approval belongs to the owner and project of the parent run. Only mapped panels become generation panels, numbered consecutively in reading order. Both initial generation and later retries or recompositions use the retained geometry (`comic-storyboard-layouts/1`), not the mutable draft; unoccupied slots remain blank. New guided prompts omit structured dialogue and, within the prompt limit, ask for artwork without text and quiet space in any planned text-safe rectangle. The API freezes those optional rectangles with the lettering source for placement warnings. Existing approvals and accepted inputs are not rewritten; compliance by the image model is not guaranteed.

Guided runs with selected entries add snapshot version 3 and prompt implementation `board-prompts/2`. The acceptance lease fences the approved layout and exact bible revision with the same project ETag. The API retains only the selected entry IDs, versions, exact guidance and upload versions, with the selected IDs on each mapped panel. It conditionally reads explicitly linked blobs against their saved ETags and rejects absent, foreign, detached, unavailable or changed inputs before enqueueing. The worker combines up to four applicable entries with the existing selected character data per panel, deduplicates reference tiles (16 images at most), and labels their row-major order in the image prompt. The panel prompt, approval, and display of previous artwork are not overwritten. Targeted candidates and retries reuse the same frozen selection; unselected bible data never reaches the model. The authenticated run detail exposes the selected versions, panel mapping, exact text and reference hashes, not storage paths.

When approved placements have authored continuity, guided submission uses snapshot version 4 and `board-prompts/3`, with or without a visual-bible selection. The same owner-scoped ETag write fences the continuity, script and bible revisions, consumes approval and acquires the lease. Stale applicable facts or mismatched identities return `409` before that write; oversized guidance returns `400`. Absence of continuity is valid, and warnings and explanations are advisory, not approval conditions. The snapshot keeps the source revisions, approved scene/panel IDs, and explicit before/after facts only for placed panels, with the accepted names of referenced identities. Unknown facts remain unspecified; explicit empty cast and inventory lists remain empty. A continuity identity does not implicitly select bible guidance or an upload.

The worker appends only the current panel's accepted facts to its image prompt, for initial rendering, recovery and targeted attempts. Guidance is limited to 4,000 characters per panel and 16 distinct visible characters per moment without truncation. It never uses live creative fields or reads the preceding panel's image. The approved geometry, existing parallel image scheduling, selected artwork, and execution limits are unchanged. Free-form submissions and guided submissions without applicable facts keep their existing snapshot shapes.

Each selected reference is copied into the private `generations` container as `<sha256-owner-prefix>/<run-id-N>/input-<reference-id>-<content-sha256>`. The snapshot retains its original filename/content type and SHA-256 content version. Uploads do not overwrite retained inputs; workers validate the exact owner/run-scoped path and bytes. Replacing, detaching, or deleting a source reference cannot invalidate an accepted run.

The snapshot also records configured text/image deployment names, optional model-version labels, image size, parallelism, retry settings, and explicit prompt/layout implementation versions (`board-prompts/1`, `board-layouts/1`). These versions cover rewrite instructions/envelopes, character guidance, reference-sheet preparation, dimensions (1024 square or 1365 × 768 landscape), and layout/composition rules. Changes to these implementations require a version bump and explicit consumer support; unsupported snapshots fail rather than silently using different inputs. Workers use the frozen deployments/settings, including for composition. The endpoint, credentials, safety policy, and installed runtime remain deployment operations, not user-approved creative inputs. Model-version labels are nullable; unknown actual model versions are never inferred from deployment names. Provider deployment upgrades can still change output.

`RunId` equals the generation ID. Every execution that begins processing appends a new persisted attempt UUID and start time; cancellation, failure, and completion record an end time/outcome. Provider retries within an execution share its attempt ID but append separate invocation traces. Queue redelivery creates another attempt under the same run; it reuses successfully checkpointed effective prompts and completed panels. A process lost before its final checkpoint can leave an attempt without an end time. This is correlation, not an exactly-once or deterministic-output guarantee.

New attempts also carry `ExecutionId`: the initial board ID or targeted command ID. This links per-attempt invocation traces to the additive `Executions` control ledger without inventing relationships for historical attempts.

Authenticated generation detail responses expose `Run` with snapshot/version metadata, settings, reference content hashes, attempt history and, for guided runs only, `StoryboardApproval`; panel traces carry `AttemptId`. Responses do not expose retained blob locators. Snapshot character references include an authenticated `ContentUri` under `/api/generations/{generationId}/references/{referenceId}/content`, which validates owner/run scope and content hashes without using source metadata. Legacy records without retained references return `404` on that route. Detail responses for snapshot-backed runs use frozen selections without querying current project creative metadata. For those runs the worker reads the parent project only for ownership, relationship and deletion checks.

Snapshots and retained bytes have the same lifetime as their generation/project, with no automatic expiry. Before creating the generation or copying bytes, the API acquires an ETag-protected project submission lease. Deletion and competing submissions reject a fresh lease, preventing cleanup from racing reference retention. Capture/queueing has a three-minute cancellation deadline; the lease is released after submission and expires after 30 minutes following process loss or a release conflict with concurrent project edits. A release conflict never overwrites those edits. The generation document is then saved as a cleanup anchor; reference-copy, snapshot-save, or enqueue failures never return accepted success. They leave failed or recoverable pending state and any partial copies under that generation's deletion prefix. A crash between Cosmos persistence and enqueue remains subject to the existing non-transactional queue limitation. Project deletion removes snapshots with generation documents and all retained/partial blobs, even if source characters were removed. Source reference IDs also remain discoverable through snapshots for exclusive-reference cleanup.

Legacy schema-2/3 generation documents remain readable and executable without backfilling submission-time facts: `InputSnapshot` and API `Run` remain null, and historical live-reference behavior is explicit. Board consumers accept queue schema 2 (legacy) and schema 3 (requires a valid persisted snapshot and matching run ID); new submissions emit schema 3. **Roll out all board workers with snapshot v4 support before enabling v4 submissions through the API.** New workers still process v1–v3 and legacy runs; older ones reject the unsupported context or snapshot version before model calls rather than falling back to mutable inputs. No queue migration is required. Never downgrade a snapshot-backed message or snapshot for an older worker.

### Targeted panel versions and recomposition

Snapshot-backed boards support `POST /api/generations/{id}/panels/{number}/attempts` and `PUT /api/generations/{id}/panels/{number}/selection`. Authentication supplies the owner; both commands use owner-partition-scoped reads and a project submission lease to coordinate with deletion. A client-generated UUID identifies each accepted attempt or selection. Commands carry `ExpectedRevision`; the board's ETag arbitrates simultaneous writers. Reusing an accepted UUID with identical inputs is a no-op (or redispatch of still-pending work), while different inputs or stale revisions return `409`. Only one command runs per board at a time.

A failed-panel retry copies the specified failed version's accepted prompt and prepared effective prompt, retaining the original snapshot's references, identity guidance, settings, and layout. A revised version freezes the explicitly submitted scene text and uses it literally, without another automatic rewrite. A safety-rejected version cannot be retried unchanged: the user must appropriately revise the prompt. This guard checks the panel's full version history, including accepted and effective prompts, so an earlier technical failure cannot relaunch inputs subsequently rejected for safety. No rejection triggers evasive prompt rewriting. Legacy boards without retained inputs remain readable but require a new snapshot-backed board before targeted generation.

The original panel result is retained as version UUID `00000000-0000-0000-0000-000000000000` on first use; subsequent version UUIDs equal their command IDs. Candidates have independent status, issue, traces, and private image paths. Generating a candidate neither changes the selected panel nor clears successful siblings or the last composed PNG. Only explicit selection of a successful version changes that panel's projection and queues composition; selecting an older version deliberately is supported. Completeness continues to describe selected artwork, not the latest candidate. Version image reads are authenticated at `/api/generations/{id}/panels/{number}/versions/{versionId}/image`; responses contain no private blob locators.

Schema-4 queue messages add `Operation` (`panel` or `compose`), `CommandId`, `PanelNumber`, and `Revision`, with the existing owner/project/run identifiers. A stable board/command transport ID protects ordinary submission retries. Consumers continue to handle schemas 2/3, but ignore obsolete full-board deliveries after a panel command has been accepted. **Deploy the schema-4-capable workers before the new API; do not mix older workers on the queue once the producer is enabled.** Unsupported schemas fail closed, never downgrade to full-board regeneration.

```mermaid
sequenceDiagram
    actor User
    participant Web
    participant API
    participant DB as Cosmos DB
    participant Queue
    participant Job
    participant MAI
    participant Blob
    User->>Web: Ask to retry or retouch a panel and confirm the Paid proposal
    Web->>API: Confirmation, then the API issues an attempt UUID and expected revision
    API->>DB: Save candidate and pending command with ETag
    API->>Queue: Schema 4 panel command
    Queue->>Job: Deliver or resume accepted command
    Job->>DB: Claim execution and checkpoint prepared inputs
    Job->>MAI: Generate only the target image if no saved artifact
    Job->>Blob: Create immutable candidate PNG
    Job->>DB: Save candidate without changing selection
    User->>Web: Explicitly select a successful panel version
    Web->>API: Selection UUID and expected revision
    API->>DB: Save selection and composition command with ETag
    API->>Queue: Schema 4 compose command
    Queue->>Job: Compose selected images without model requests
    Job->>Blob: Create immutable board PNG
    Job->>DB: Publish only for the accepted selection revision
```

Before calling a provider, the worker conditionally checkpoints a unique execution claim and a 30-minute lease. Its linked execution deadline is 25 minutes, below lease expiry. A contending delivery schedules a distinct transport wake-up for lease expiry and is completed only after scheduling succeeds; contention does not consume immediate failure retries. Abrupt process loss allows lease takeover. Every checkpoint/publication is guarded by command identity, revision, execution identity, expiry, and ETag; conflicts never blindly overwrite the stale aggregate.

Panel PNGs use immutable `<owner-hash>/<run-id-N>/panel-<number>-<command-id-N>.png` names and conditional create-only uploads. Initial full-board results use separate `initial-panel-<number>-<attempt-id-N>.png` and `initial-board-<attempt-id-N>.png` paths, so an overlapping full-board execution cannot overwrite artwork retained in version history; ETags reject its stale publication. Targeted-command recovery checks a valid saved PNG before requesting another image, covering a crash after upload but before the Cosmos result checkpoint. A committed duplicate produces no extra artifact or version. Initial-board recovery instead reuses panels already checkpointed as completed with an existing PNG; an upload lost before that checkpoint can remain orphaned and a later attempt can request another image within the remaining budgets. Composition reads only selected images (including placeholders for failed slots), never requests missing sibling images, and publishes immutable `board-<command-id-N>.png` only for its accepted selection revision. The prior board remains available on failure; EPUB export rejects a selection not yet successfully composed.

The provider boundary remains **at least once, not exactly-once billing**: a timeout or crash after provider acceptance but before a usable artifact is saved has an uncertain outcome. Recovery or provider retries may issue another billed request. Deterministic crash tests verify checkpoint recovery and this uncertainty, not live provider billing guarantees.

Cosmos and Service Bus are still not a transactional outbox. If dispatch fails or the API crashes after accepting a command, `PendingCommandId` remains available on detail reads. `POST /api/generations/{id}/commands/{commandId}/resume` redispatches that accepted command without revising inputs or creating another version. The Web client no longer calls this route and the Studio does not expose a resume button; it only blocks artwork actions while a command is pending. Service Bus's ten-minute duplicate-detection window still applies. These operations do not provide unattended repair of a persist-before-enqueue crash gap.

### Persisted creative execution control

The comic path now persists a version-1 `CreativeExecution` for initial boards, targeted panel candidates and composition commands. `CreativeExecutionControl` owns deterministic transitions and cumulative limits; the worker owns orchestration/persistence; creative adapters receive no state/approval tools. States distinguish `Ready`, `Running`, `Suspended`, `AwaitingReview`, `Accepted`, `Completed`, and `NeedsIntervention`. They are independent of existing processing statuses and output completeness.

This additional ledger does not replace or replenish the durable run `Budget`: both controls apply. Initial boards use the same ETag-backed 30-minute claim / 25-minute deadline envelope as targeted commands, with a scheduled wake-up on contention; model work is also bounded by the run's absolute deadline. The claim and started-execution counter commit together before side effects. Initial execution allows 64 reserved application model invocations; each candidate allows 8; composition allows 0. Each permits at most 5 started executions across recovery. Counters survive cancellation/redelivery; exhausted work stops for intervention. A new candidate has its own ledger entry but still consumes the original run's remaining budget. These are per-execution ceilings, not money, token, owner or subscription budgets.

Before each rewrite or image invocation, the worker checkpoints a reservation and trace. The board worker disables OpenAI SDK retries; image retries run through the existing coordinator and reserve again. A reservation can be consumed before a request reaches the provider; it is not usage or billing evidence. Partial initial boards need intervention; successful candidates await explicit selection. Only the authenticated selection command marks a candidate `Accepted`. Initial/composition completion is not editorial approval.

`BoardContextBuilder` constructs typed task context from the accepted snapshot, selecting only the current panel's identities/references. It validates panel/character uniqueness and membership and bounds story context (16,000 characters), prompt/effective prompt (4,000), selected identities (16, each up to 2,000 characters), and distinct selected references (16 per panel). New API requests receive matching validation. Oversized/inconsistent retained inputs or rewrite results fail rather than being silently truncated. Reference hashes/owner paths remain independently verified. Existing prompt/layout versions remain unchanged because context selection preserves their semantics.

The ledger is owned JSON in the existing generation aggregate, with its own version; older records default to an empty collection. Generation detail responses add `Executions`; the Studio's **Détails et traces IA** author tool shows them as a collapsed, read-only **Exécution du harnais créatif** summary (the collapsed **Détails de génération** section of the retired comic editor was removed in #147). The summary relaunches nothing and does not change the ledger. No new container, queue, Azure resource, deployment setting, or package is introduced. Deploy the new worker first and stop older executions before enabling new producers; older workers do not enforce the ledger.

See the [harness guide](creative-harness.md) for exact transitions, initial-versus-targeted crash windows, role mappings, capability gaps and roadmap. There is still no owner cancellation endpoint, global spending limit, complete character bible, autonomous reviewer, dialogue-overlay renderer, or book-stage execution-ledger integration. Optional script advice is a separate, uncalibrated model evaluation, not a deterministic check or a quality gate.

### Notification delivery

The board job writes owner-scoped contracts to the Service Bus `panel-generation-started` and `panel-generation-completed` queues. Container Apps Jobs do not host managed Dapr sidecars. The API's sidecar consumes those queues through managed-identity Service Bus input bindings, calls the notification controller, and sends through the Azure SignalR output binding using the owner ID in `user` metadata.

Messages target the ASP.NET-derived `notificationhub` hub, not a broadcast/group, at `/hubs/notifications` (negotiation requires an API-scoped Entra token). The Web client no longer negotiates or subscribes: the Studio reads durable status by five-second polling while a generation is active, including after the last panel event until composition completes. Independent Cosmos sessions mean an event can precede visibility of the latest artifact/state, which is another reason events are hints, not the durable status record. The hub, controller and publishers remain for other clients; they are not an active Web flow.

## Book generation

```mermaid
sequenceDiagram
    actor User
    participant Web as Studio (Web)
    participant API
    participant DB as Cosmos DB
    participant Queue as Book plan queue
    participant Job as Book plan job
    participant Text as MAI-Thinking-1
    participant Image as MAI-Image-2.7
    participant Blob
    User->>Web: Describe the book idea and start
    Web->>API: Create Book from source idea with initial consent
    API->>DB: Save owner-scoped project
    API->>DB: Save Pending plan and request ID
    API->>Queue: Enqueue schema-1 book-plan message
    API-->>Web: Accepted, the conversation shows the Préparation du livre card
    Queue->>Job: Deliver work
    Job->>DB: Check owner, request ID and status
    Job->>Text: Generate structured global plan
    Job->>DB: Save validated editable chapters and status
    loop While planning
        Web->>API: Poll saved plan
        API-->>Web: Current plan/status
    end
    User->>Web: Read chapters, ask for bounded plan or prose edits
    Web->>API: Chat turn
    API->>DB: Apply known light changes or keep a proposal for the author's click
    opt Author confirms a Paid chapter prose proposal
        Web->>API: Confirmation
        API->>DB: Save prompt and Processing state
        API->>Text: Send global plan and prior chapter prose
        API->>DB: Replace the saved prose or save an independent error
        API-->>Web: Saved stage result
    end
    opt Author confirms a Paid chapter illustration proposal
        Web->>API: Confirmation
        API->>DB: Save image prompt and Processing state
        opt Linked characters have photos
            API->>Blob: Read owner-scoped linked photos and compose reference sheet
        end
        API->>Image: Generate image with optional identity reference sheet
        API->>Blob: Save stable owner-scoped chapter PNG
        API->>DB: Save image reference or independent error
        API-->>Web: Saved stage result
    end
    opt Author confirms the remaining-images proposal
        Web->>API: Confirmation
        API->>DB: Save Processing states
        par Within configured concurrency limit
            API->>Image: Generate independent chapter images
            API->>Blob: Overwrite stable owner-scoped PNGs
            API->>DB: Serialize each terminal checkpoint
        end
        loop While the batch runs
            Web->>API: Poll saved per-image progress
        end
        API-->>Web: Saved batch result
    end
```

Books are `ProjectDocument` values with `Type=Book`. The embedded plan retains its request ID, prompt, status, stable ordered chapters, planning fields, prose, illustration prompt/reference, and independent prose/image states. Planning is durable and browser-polled; prose/images are foreground `BookService` operations (no worker) started by an explicit author confirmation of a Studio proposal, with durable consent and correlation but not a full process-loss or exactly-once guarantee. The remaining-images request keeps continuity-dependent prose sequential, then batches missing illustrations with bounded concurrency and polling. Keeping Cosmos checkpoints does not make those calls durable workflow activities. Book images and prose replace the saved content: there is no candidate selection and no version restoration for books.

### Book kickoff

The schema-1 plan message has additive `Kickoff=false`; the existing generate endpoint accepts the matching optional flag. Kickoff requires a book without chapters and returns a current Pending/Processing request instead of queuing another. The document stores its mode, requested count, submission time and `KickoffDispatchId` before enqueueing. Ordinary planning/recreation remains distinct and does not replace a pending or processing kickoff.

After one minute in Pending, the separate resend action persists a fresh dispatch ID and timestamp under the project ETag before sending the same logical request ID and count. Each explicit resend has a distinct broker `MessageId`, so the existing ten-minute duplicate-detection window cannot discard it after an earlier dead-lettered delivery. The schema-1 payload is unchanged; the worker's persisted logical-request reservation still prevents repeated creative calls. A superseded enqueue failure cannot overwrite a newer dispatch or worker reservation with Failed. An older worker that loses reservation to a newer explicit dispatch leaves that unreserved Pending request to the newer delivery without calling the model or failing it. Enqueue errors remain visible; a failed resend remains Pending and becomes explicitly resendable again after one minute from the latest persisted attempt.

The kickoff worker reads `SourceIdea` at execution and sends one text-only request with context and at most 32 existing character IDs/names, using a dedicated no-automatic-retry client. Neither its message nor its new checkpoint stores another idea/brief. The `book-kickoff` trace retains only existing allowlisted metadata. The resolver applies the comic cast/name rules (up to six new members), exact chapter count, required notes, known/used character links and a plain optional illustration scene of at most 1,500 characters. Empty scenes retain the existing default image prompt. Cast and chapter IDs are stable within the request.

Processing/call reservation is persisted before the model call. Validated chapters, new cast, resolved `CharacterIds`, Completed status and `KickoffAppliedAt` are committed in one ETag-guarded project write. An already-applied delivery does not bill or apply again. On conflict, the worker reloads and preserves concurrent author changes; failure-only saves cannot contain a rejected candidate. Stable `provider-failed`, `provider-timeout`, `content-safety-rejected`, `invalid-output`, `inputs-changed` and `queue-failed` codes map to French Web messages; sanitized English Error text remains for old clients. Terminal failures require explicit retry with a new request; reopening retains the requested chapter count. After five minutes a still-reserved call is shown as unconfirmed, not as failed. Neither redelivery nor elapsed time proves that the provider did not execute. Only a separate, explicitly confirmed command bound to the currently unconfirmed request ID can replace it on a pristine book, at the same chapter count. The ETag fences the replacement against concurrent changes; the new request ID and ETag fence out late successes or failures from the previous request. A late valid result may apply before replacement, and a replacement can incur a second charge. There is no automatic replay or exactly-once billing guarantee.

`CharacterIds`, kickoff metadata and errors are additive owned fields. Old messages default to plain planning; old chapters have no links. Omitted character IDs in an old save request preserve saved links; explicit lists replace them after project-character validation. Deleting a project character removes its chapter links in the same save without changing prose or illustrations. Ordinary plan recreation retains links with prior chapter work. In the Studio, the **Préparation du livre** card in the conversation shows the kickoff request and offers the explicit read-only check, resend and confirmed-retry actions described above; the former readiness card and its browser-coordinated prose/image sequence were retired, so chapter prose and images now start only from explicit author confirmations of Studio proposals. Deploy Jobs before enabling the API producer; an older worker ignores the flag and produces an ordinary plan without a cast.

A fresh persisted book batch lease plus each chapter's `Processing` state, request ID, and start timestamp prevent competing aggregate writers and duplicate provider calls; the project ETag arbitrates simultaneous lease acquisition. All API project mutations and the plan worker reject an active lease. A foreground batch has a three-minute deadline beneath Container Apps' four-minute ingress limit; it returns completed checkpoints and resets unfinished chapters to `Pending` for the next batch. The 30-minute lease covers process loss, while browser cancellation resets unfinished work immediately.

Chapter illustration opens owner-scoped reference photos under the same lock as checkpoints because the lookups share the request's database context. Sheet composition and model calls remain parallel. The outgoing prompt identifies each deduplicated photo by its actual sheet row and column and the associated character names; the saved scene and telemetry do not contain this tile map.

The plan worker accepts textual notes and normalizes nested objects or lists of text into editable multiline fields, retaining labels/order. Empty, null, non-text notes and incorrect chapter counts fail validation; invalid responses do not replace saved chapters.

Recreating a plan preserves prior chapter IDs, prose, prompts, image references, and stage states by position up to the shorter plan length. It replaces planning fields and drops later positions from the current plan. It does not reconcile preserved prose/images with a semantically different plan. The **Plan du livre** author tool is the Web path for creating or recreating a plan (1 to 30 chapters, without characters, kickoff off); because the result replaces planning fields and can drop positions, it asks for an inline destructive confirmation before replacing an existing plan, and its warning states that titles, summaries, events and continuity are replaced, that saved text, illustrations and prompts stay with the chapter of the same number, and that surplus chapters are removed with their content.

### Orchestration boundary

Current services use Agent Framework agents for individual chat operations, not autonomous persistence or a durable multi-worker workflow. The implemented [comic harness policy](creative-harness.md) is ordinary shared C# integrated with existing jobs/checkpoints, not a deployment of Agent Framework Workflows or hosted agents. Book stages retain their existing controls and do not yet use its execution ledger. The [Agent Framework harness](https://learn.microsoft.com/agent-framework/concepts/harness) is not a durable workflow engine and does not replace the image client. [Workflows and checkpoints](https://learn.microsoft.com/agent-framework/workflows/checkpoints) would be a separate future design requiring compatibility, dependency, and hosting review.

## Data ownership

The `core` Cosmos database contains `projects`, `documents`, and `references`, all partitioned by `/ownerId`. Controllers derive ownership from authentication, not client-supplied owner IDs. Every lookup/query must preserve that boundary, including background messages and artifact access.

| Store or message | Contents and boundary |
| --- | --- |
| Cosmos `projects` | Project type, characters/references, source idea, editable comic script/review history, embedded book plan/chapters, and per-request AI traces. |
| Cosmos `documents` | Generation, parent project ID, immutable input snapshot, durable run budget/stage diagnostics, execution attempts/control ledger, layout/prompts, panel states/versions, artifact names, and per-request AI traces. |
| Cosmos `references` | Uploaded-reference metadata. |
| Blob `references` | `<sha256-owner-prefix>/<reference-id>.<extension>`. |
| Blob `generations` | `<sha256-owner-prefix>/<generation-or-book-id-N>/panel-NN.png`, `board.png`, immutable panel/composition command PNGs, `chapter-<chapter-id>.png`, or retained `input-<reference-id>-<content-sha256>`. |
| Board message, schema 3 (schema 2 readable) | `BoardId`, `RunId`, `OwnerId`, `ProjectId`, `RewritePrompt`; snapshot values are authoritative. |
| Panel/composition message, schema 4 | Existing owner/project/run IDs plus `Operation`, `CommandId`, `PanelNumber`, `Revision`; persisted command inputs are authoritative. |
| Book plan message, schema 1 | `JobType=book-plan`, `RequestId`, `OwnerId`, `ProjectId`, `ChapterCount`, optional `Kickoff=false`. No idea or photo payload. |

The owner hash avoids embedding raw owner identifiers in blob paths; it is not authorization. Comic panels reference project character IDs; Book projects reject board creation. Layouts are persisted as Standard, Storyline, Dynamic 1, or Dynamic 2. Review queue-schema compatibility explicitly because deployed API/worker revisions can overlap.

### Permanent project deletion

`DELETE /api/projects/{projectId}` resolves the authenticated owner and never accepts an owner ID from the browser. The API first saves a deletion marker, cancels queued or failed generation state, and makes both workers ignore stale messages. If a board submission lease is active or a board, plan, prose request, or image request is already processing, deletion returns `409`; the user can retry after that operation finishes.

Cleanup enumerates the project's book prefix, every comic-generation prefix (including retained snapshot inputs), and each source reference prefix not shared by another project owned by the same user. It discovers source references from current characters, visual bible links and saved snapshots, and protects sources linked by other live projects of that owner. It deletes base blobs, snapshots, and every stored version. Missing blobs are successful no-ops. Any storage failure is logged, returned as retryable `503`, and prevents Cosmos deletion.

After storage succeeds, the API deletes generation documents, exclusive reference documents, and finally the root project document. Cosmos cannot transact across these containers, so root-last ordering preserves the deletion marker as a retry anchor after a partial database failure. A successful response therefore means that no attributable database record or blob remains. Blob soft delete is disabled by the deployment so deleted artifacts are not retained for recovery; account versioning remains enabled for normal overwrites, and deletion removes all versions explicitly.

### Queues, recovery, and status

| Queue | Producer | Consumer |
| --- | --- | --- |
| `generation-jobs` | API | Board job. |
| `book-plan-jobs` | API | Book-plan job. |
| `comic-preparation-jobs` | API | Text-only comic preparation job. |
| `panel-generation-started` | Board job | API Dapr input binding. |
| `panel-generation-completed` | Board job | API Dapr input binding. |

Each job receives one Service Bus message using PeekLock. The five-minute lock is renewed every two minutes while generation runs. Success completes the message; unhandled or interrupted deliveries are abandoned for immediate redelivery, with the fifth failed delivery moved to the queue's built-in dead-letter subqueue. Comic preparation can also complete a delivery after saving a terminal failure or unknown outcome. Bicep configures a six-hour replica timeout, no replica-level retries, 30-second polling, and a configurable maximum of concurrent executions per job. Each job scales independently.

All four queues require duplicate detection. API job messages and panel notifications use stable business-derived message IDs, reducing duplicate delivery during a ten-minute detection window. Settlement and existing persistence checks still provide at-least-once rather than exactly-once processing.

Board redelivery skips completed or canceled boards and reuses completed panels with existing PNGs; missing PNGs are regenerated. Book planning skips completed plans and obsolete request IDs. Both workers stop when the project has a deletion marker. These safeguards do not guarantee exactly-once execution.

Generation states are `Pending`, `Processing`, `Completed`, `Failed`, and `Canceled`; panel states omit `Canceled`. There is no cancellation API. The comic execution ledger adds separate policy/review states and bounded recovery without changing these statuses. Chapter prose and image stages have separate states/errors. Foreground cancellation resets the affected stage to `Pending` when its handler runs; abrupt process loss can leave `Processing` requiring an explicit retry.

Board processing status is independent of output completeness and does not imply editorial approval. API detail and summary responses add `Completeness` (`None`, `Partial`, `Complete`) and completed/failed/total panel counts (`CompletedPanelCount`, `FailedPanelCount`, `PanelCount`), derived from saved panels. Only completed panels with saved image references count as usable output; the composed board may contain placeholders. No editorial-review status is inferred by these fields. The execution ledger's explicit candidate selection is separate and does not constitute whole-story approval.

An optional persisted panel `Issue` distinguishes `ProviderThrottled`, `TechnicalFailure`, and `ContentSafetyRejected`. The worker checkpoints surfaced throttling before retry backoff under its existing persistence semaphore, clears it on a new attempt/success/cancellation, and saves terminal classifications before notifications. Both image generation and prompt rewriting preserve provider status for diagnosis. API errors are fixed application-authored guidance, never raw provider bodies or exception details. Old documents and workers can omit `Issue`; failed panels then receive generic technical guidance. Existing status enum values remain unchanged, and legacy `Completed` documents still load.

Notifications only trigger reads. Polling/reopening restores the authoritative diagnosis even with lost, duplicate, or delayed notifications (the Web relies on polling alone). Individual panel and composed-board downloads remain independent of processing/completeness; an artifact download failure neither changes saved counts nor prevents loading sibling images.

Cosmos persistence and enqueue are separate operations, not a transaction/outbox. Both book-plan and board enqueue failures attempt to persist `Failed`; the board error is `The generation could not be queued.` A process loss or a failed failure-checkpoint write can still leave stale status. Diagnose stuck work using both durable metadata and queue/job telemetry.

Image-provider retries are separate from Service Bus delivery retries. Both foreground chapter illustrations and queued panel images propagate provider retry headers through their sanitized exceptions to the shared coordinator. The retry delay is the greater of exponential backoff (1-second base, capped at 30 seconds by default) and a valid provider delay. Supported headers, in precedence order, are `retry-after-ms`, `x-ms-retry-after-ms`, and `Retry-After` (seconds or HTTP date); HTTP `429` without a valid delay waits at least one minute. Three retries are allowed by default, cancellation interrupts waiting, and permanent rejections are not retried. Exhausted panel retries produce panel-level errors/placeholders, not automatic redelivery of an otherwise completed board.

### Async telemetry

Use the shared `OperationTelemetry` helper at significant async boundaries. Emit one start and one end event around the awaited operation, with `OperationName`, `GenerationStage`, `DependencyType`, and an end event with `Outcome` and `ElapsedMs`. Add server-generated `OperationId`, `GenerationId`, `ProjectId`, `ChapterId`, and panel identifiers in a logging scope when applicable. Distinguish cancellation by the caller, a timeout, retry scheduling, terminal failure, and content-safety rejection. `Acknowledged` means Service Bus settlement succeeded, not that every panel succeeded. `Attempt` identifies an image retry; `DeliveryCount` identifies a Service Bus delivery.

An optional W3C `TraceParent` in board, panel-command, book-plan, and panel-notification messages links API requests to job and callback activities. Missing or invalid trace context does not invalidate a message. The API does not include that field in the SignalR notification it forwards to connected clients. Use Application Insights `operation_Id` to follow the trace, and the generation or operation ID to compare it to persisted status and stage diagnostics.

For AI calls, log the provider/model and endpoint authority only. Capture HTTP status, a validated provider request ID, a safe error code, and exception types and stack frames before persisting a failure or returning a client-safe error. Do not copy exception messages, exception data, user/owner IDs, prompts, output, image payloads, blob names, signed URLs, or provider response bodies into telemetry. Await async work or explicitly observe it (for example, Service Bus lock renewal).

**Deployment and access:** Re-provision the existing environment with `azd provision` to add the shared **Comics operations** Workbook; `azd deploy` alone does not provision it. Open it from Application Insights Workbooks or via the `AZURE_MONITOR_WORKBOOK_ID` deployment output. Use the time selector to inspect outcomes, latency, failures, retries, dependency/provider health, API requests, and runtime and image-generation metrics. The viewer needs read access to the workbook and query access to its Application Insights data. The workbook grants neither permission and does not copy data. Normal telemetry ingestion and retention charges still apply.

## Identity and secrets

- Web obtains an Entra token for the generated API scope.
- Container Apps authentication validates API access and audience.
- API/jobs use a user-assigned managed identity; API uses `DefaultAzureCredential`.
- SignalR App Server supports API hub connections; SignalR REST API Owner supports Dapr user-targeted sends.
- Azure access uses RBAC, without storage/database/model access keys.
- Telemetry and deployment-specific client configuration come from environment outputs, not committed values.

These controls are not production certification. The API has permissive application CORS; Dapr callbacks are service integration endpoints, not user operations. There is no implemented per-user rate limiting, comprehensive moderation, or scheduled retention workflow. Review ingress/authentication, callback reachability, CORS, logging, and abuse controls before any independent adaptation beyond disposable training.

## HTTP surfaces

Paths are relative to the API origin; IDs are server-issued. User-facing stored-resource operations resolve the authenticated owner. Every route listed here remains implemented. Since #147 the Web client calls the library, project, comic script/storyboard/continuity/visual-bible, script-review, editorial, pacing, guided-board, free-form board, comic-preparation, book-plan, board, lettering, EPUB, reference, Studio assistant and speech routes, the latter groups through the Studio and its [author tools](#author-tools). It still does not call `POST /api/generations`, the command-resume route or the chapter prose and image generation routes directly (the Studio reaches the underlying services only through its confirmed proposals, and those routes serve the jobs, exports, tests and other API clients); the one exception is `/api/generations/scaffold`, which the **Planche libre** author tool calls for its explicit **Proposer mes scènes** action.

| Surface | Operations and behavior |
| --- | --- |
| `/api/projects` | `POST` creates (`201`); `GET` lists owner projects. |
| `/api/projects/{projectId}` | `GET` reads; `PUT` updates metadata; `DELETE` permanently removes owner-scoped data and artifacts. |
| `/api/projects/{projectId}/comic-script` | `GET` reads (`204` when absent); revision-checked `PUT` saves the script without queueing work. |
| `/api/projects/{projectId}/assistant/generation-proposals` | Owner `GET` restores proposals/status read-only; `POST` creates a Paid proposal, never generation. |
| `/api/projects/{projectId}/assistant/changes/{id}/{confirm-generation,advance-generation}` | Author `POST` confirms once, or continues the next never-reserved panel of consented work. A comic `board` proposal with more than four applicable visual entries for a panel needs a saved selection first; stale inputs block; uncertain operations are never resent. |
| `/api/projects/{projectId}/assistant/generation-proposals/{changeId}/visual-selection` | Owner `PUT` saves the author's one-to-four entries per over-limit panel, bound to the visual-bible revision, for an unconfirmed comic `board` proposal (8 KB limit); it generates nothing. See [Visual-entry selection](#visual-entry-selection-for-a-generation-proposal). |
| `/api/projects/{projectId}/comic-script/proposals` | `POST` returns foreground structured proposals without saving a script or generating images. |
| `/api/projects/{projectId}/comic-preparation` | [Background preparation contract](#background-comic-preparation): `GET` reads Creator/Review/Kickoff status; POST subroutes start/redispatch stages or atomically apply Kickoff without approval/images. |
| `/api/projects/{projectId}/comic-script/review` | `GET` reads current advice (`204` when absent); explicit `POST` creates/reuses saved-revision advice. |
| `/api/projects/{projectId}/comic-script/review/{reviewId}/findings/{findingId}/decision` | `PUT` records an explicit accept/reject decision, not a script edit. |
| `/api/projects/{projectId}/comic-script/editorial` | `POST /proposals`, `/preview`, `/apply`, `/undo` and `GET /continuity` provide scoped proposals, a deterministic comparison, conditional edits, one-step undo and scene warnings. |
| `/api/projects/{projectId}/characters` | `GET` lists; `POST` creates; `/{characterId}` supports `GET`, `PUT`, `DELETE`. |
| `/api/projects/{projectId}/characters/{characterId}/references` | Multipart `POST` uploads PNG/JPEG; `GET` on `/{referenceId}/content` streams a reference. |
| `/api/projects/{projectId}/comic-storyboard` | `GET` reads (`204` without a script); revision-checked `PUT` saves the draft. |
| `/api/projects/{projectId}/comic-script/editorial/pacing` | Owner `GET` derives three read-only options for the requested saved revisions. |
| `/api/projects/{projectId}/comic-script/editorial/pacing/{apply,undo}` | Owner `POST` conditionally saves a previewed mapping or restores the previous one; never approves or queues. |
| `/api/projects/{projectId}/comic-storyboard/approval` | Owner `POST` approves one saved revision pair without a model call or queue submission. |
| `/api/projects/{projectId}/comic-continuity` and `/decision` | Owner `GET` reads facts and current warnings (`204` without a script); revision-checked `PUT` saves facts or, at `/decision`, sets/removes an explicit explanation. |
| `/api/projects/{projectId}/visual-bible` | Owner `GET` reads and `PUT` saves revision-checked text guidance and project upload links; no model call or queue submission. |
| `/api/projects/{projectId}/guided-boards` | `POST` consumes an exact approval, freezes guided inputs with any selected bible entries and queues (`201`); stale revisions or used approvals return `409`. |
| `/api/projects/{projectId}/boards` | `GET` lists all boards; `POST` persists and queues free-form inputs without storyboard approval (`201`); the **Planche libre** author tool sends it once after an explicit paid confirmation and never resends a failed or lost response automatically. |
| `/api/projects/{projectId}/boards/{boardId}/lettering` | `GET` reads placement metadata, import availability and the optional layer; `PUT` conditionally saves only the layer (`400` invalid, `409` conflict). |
| `/api/generations/scaffold` | `POST` runs foreground scaffolding. |
| `/api/generations` | `GET` lists; legacy/free-form `POST` creates a project and queued board (`200`). |
| `/api/generations/{generationId}` | `GET` reads status, with an optional `projectId` (when the stored project ID parses) that lets legacy board links open the owner's project directly; `/board` and `/panels/{panelNumber}` stream available PNGs. The versioned board PNG can include lettering, with `X-Lettering-Warnings` listing block-order and warning-code pairs. |
| `/api/generations/{generationId}/references/{referenceId}/content` | `GET` streams a retained snapshot reference under the authenticated owner; legacy/missing selections return `404`. |
| `/api/references` | Legacy/free-form multipart `POST`; `GET` on `/{referenceId}/content`. |
| `/api/projects/{projectId}/book/plan` | `GET` reads; `PUT` saves chapter edits/prose. |
| `/api/projects/{projectId}/book/plan/generate` | `POST` queues planning (`202`); poll the plan route. The **Plan du livre** author tool calls it with kickoff off. |
| `/api/projects/{projectId}/book/chapters/{chapterId}/prose/generate` | `POST` runs foreground prose generation. |
| `/api/projects/{projectId}/book/chapters/{chapterId}/image/generate` | `POST` runs foreground illustration; provider failures return `502`; `GET` on sibling `/image` streams it. |
| `/hubs/notifications` | Authenticated SignalR negotiation/connection; the Web client has no subscriber since #147. |

Invalid input normally returns `400` problem details, missing identity `401`, and missing owner-scoped records `404`. A chapter image provider failure is persisted as `ImageStatus=Failed`, logged without the prompt or provider body, and returned as sanitized `502` problem details. Inspect the stage status and error for foreground prose results. Internal Dapr callbacks use `/panel-generation-started` and `/panel-generation-completed`, not browser submission APIs.

## Configuration and dependencies

Bicep injects backend environment variables; double underscores map to .NET configuration sections.

| Configuration | Purpose |
| --- | --- |
| `AZURE_CLIENT_ID` | User-assigned managed identity selection. |
| `Foundry__Endpoint`, `Foundry__PromptModel`, `Foundry__ImageModel`, `Foundry__ImageSize` | Endpoint, deployments, square image size (`1024`). |
| `Foundry__PromptModelVersion`, `Foundry__ImageModelVersion` | Optional verified model-version labels captured at comic submission; unset means unknown, not a deployment-name inference. These labels do not pin or override provider deployments. |
| `Foundry__MaxParallelImages` | Per-batch image concurrency (1 to 16, default 3); Bicep maps `IMAGE_GENERATION_MAX_PARALLELISM`. |
| `Foundry__ImageRetryCount`, `Foundry__ImageRetryBaseDelayMilliseconds` | Image retries (0 to 10, default 3) and exponential-backoff base (1 to 30,000 ms, default 1,000). Provider delays can exceed the 30-second exponential cap. |
| `CosmosDb__Endpoint`, `CosmosDb__DatabaseName` | Cosmos endpoint and `core` database. |
| `StorageAccount__BlobsEndpoint` | Blob Storage data-plane endpoint. |
| `ServiceBus__FullyQualifiedNamespace` | Required Service Bus namespace hostname used with managed identity; no checked-in namespace fallback. |
| `ServiceBus__JobsQueueName` | Board queue in API; job-specific trigger queue in workers. |
| `ServiceBus__BookPlanJobsQueueName` | Dedicated plan queue in API. |
| `ServiceBus__ComicPreparationQueueName` | Dedicated comic preparation queue in the API. |
| `ServiceBus__ComicPreparationWorker` | Selects comic preparation mode for the dedicated text job. |
| `SignalR__ConnectionString` | Identity-based endpoint configuration (`AuthType=azure.msi`), not an access-key secret. The API parses the endpoint and supplies its Azure Identity credential explicitly to the SDK. |
| `APPLICATIONINSIGHTS_CONNECTION_STRING` | Environment-specific telemetry. |
| Web `ApiBaseUrl`, `AzureAd` | Generated API origin, Entra authority/client, and token scope. |

The frontend hook requires `SERVICE_API_URI`, `AZURE_TENANT_ID`, `AZURE_ENTRA_CLIENT_ID`, and `AZURE_ENTRA_API_SCOPE`. Client identifiers are public configuration, not credentials, but generated values must not be committed. Keep checked-in appsettings neutral.

Chat completions retain the configured account endpoint under `/openai/v1/` with the Azure AI token scope. Text-only image generation normalizes an account host ending in `.cognitiveservices.azure.com` to `.services.ai.azure.com`, posts `model`, `prompt`, `width`, and `height` to `/mai/v1/images/generations`, and requests the `https://cognitiveservices.azure.com/.default` scope. The response image is decoded from `data[].b64_json`.

All projects target .NET 10. Main integrations include Agent Framework/OpenAI, Azure Identity/Storage/Service Bus, EF Core Cosmos, Azure Monitor OpenTelemetry, Dapr/SignalR, SkiaSharp, and Radzen. Exact versions are defined by project package references; MIT does not relicense dependencies.

### Image composition runtime

The API and board worker share a SkiaSharp renderer for PNG/JPEG references and board PNGs. Reference tiles fit and center the image without stretching; each board slot fills from a centered crop. The original slot sizes, gutters, panel order, and missing-panel placeholders are unchanged; resampling and glyph edges can differ. The worker decodes command artifacts before accepting them; EPUB export still reads the PNG header directly to set the comic page viewport.

Keep the managed SkiaSharp package and its `NativeAssets.Linux.NoDependencies` package on the same version. The Alpine API uses the musl native binary; the Debian board worker uses the glibc binary. Both publish the same [DejaVu Sans 2.37](https://github.com/dejavu-fonts/dejavu-fonts/releases/tag/version_2_37) regular and bold files with their [redistribution license](../src/MaiImageGenerator.Shared/Imaging/Fonts/LICENSE.txt). The renderer opens those exact files, so it needs neither Fontconfig nor a host font installation. The chosen typeface determines Unicode glyph coverage. Validate native package changes by composing images in both runtime images, not just by compiling on the host.

## Foundry models

| Deployment | Version | SKU | Capacity |
| --- | --- | --- | ---: |
| `MAI-Thinking-1` | `2026-06-01` | `GlobalStandard` | 500 |
| `MAI-Image-2.7` (preview) | `2026-11-02` | `GlobalStandard` | 2 |

Bicep passes the Foundry image deployment name to the API and generation jobs. Existing board snapshots keep their original deployment name; see [redeployment guidance](deployment.md#redeploy).

Bicep selects `OnceNewDefaultVersionAvailable` upgrades and the `GuardrailNoLimits` RAI policy. These are sample settings, not safety guarantees. Inspect the actual policy, model availability, and quota before a new environment; defaults and behavior can change.

## Infrastructure ownership

[`infra/main.bicep`](../infra/main.bicep) is the authoritative graph; [`infra/main.bicepparam`](../infra/main.bicepparam) maps environment parameters; [`azure.yaml`](../azure.yaml) owns service packaging/hooks. The preprovision hook detects immutable capability-host resources; the web prepackage hook generates configuration and publishes Blazor. Do not bypass these hooks or create graph-owned resources manually.

## Development and validation

See [agent development](agent-development.md) for GitHub Copilot roles, scoped instructions, setup, and required-check administration. The credential-free validation workflow builds/tests the solution, compiles the active Bicep graph, and checks local Markdown links before the Azure deployment job can run.

| Directory | Ownership |
| --- | --- |
| [`MaiImageGenerator.Web`](../src/MaiImageGenerator.Web) | Studio and library UI, the focused author tools, authentication, API client, retained lettering-editor state. |
| [`MaiImageGenerator.Api`](../src/MaiImageGenerator.Api) | HTTP, validation, persistence, queues, foreground book stages. |
| [`MaiImageGenerator.Jobs.BoardGeneration`](../src/MaiImageGenerator.Jobs.BoardGeneration) | Panels, prompts, composition, retries, notifications. |
| [`MaiImageGenerator.Jobs.BookPlanGeneration`](../src/MaiImageGenerator.Jobs.BookPlanGeneration) | Durable planning and response normalization. |
| [`MaiImageGenerator.Shared`](../src/MaiImageGenerator.Shared) | Data/configuration, Cosmos context, cross-process messages. |

From the repository root:

```powershell
dotnet restore .\src\MaiImageGenerator.slnx
dotnet build .\src\MaiImageGenerator.slnx
az bicep build --file .\infra\main.bicep --stdout > $null
azd show --output json
```

Two xUnit/VSTest projects are included in the solution: [`src/MaiImageGenerator.Tests`](../src/MaiImageGenerator.Tests) covers shared generation coordination, retry headers and image-generation leases; [`tests/MaiImageGenerator.Tests`](../tests/MaiImageGenerator.Tests) covers API/data workflows, trace capture and UI rendering. For focused regression checks:

```powershell
dotnet test .\src\MaiImageGenerator.Tests\MaiImageGenerator.Tests.csproj --filter "FullyQualifiedName~ImageGenerationCoordinatorTests|FullyQualifiedName~ImageGenerationRetryTests"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~StudioRenderingTests|FullyQualifiedName~LegacyRoutesTests|FullyQualifiedName~LegacyProjectShapeTests|FullyQualifiedName~ImageGeneration_PreservesProviderRetryAfter"
```

The Validate build/test job also runs the credential-free [narration media lifecycle checks](../src/MaiImageGenerator.Web/Verification/narration.lifecycle.test.cjs). With Node.js available, run:

```powershell
node --test .\src\MaiImageGenerator.Web\Verification\narration.lifecycle.test.cjs
```

These checks execute the production classic script with mocked native media; they do not replace real browser or screen-reader verification. Node.js is a validation tool, not an application runtime dependency.

The Studio rendering tests exercise the real Razor markup with mocked API responses and synthetic persisted shapes. The legacy-route and legacy-project-shape tests cover the redirects and old-format projects. None of them exercises interactive Blazor handlers or dialogs, live Entra authentication, live media or model calls, screen readers, VoiceOver/iOS, 200 % zoom or high-contrast review, and they do not prove any notification delivery (the Web has no SignalR client). There is no complete local Azure-service emulator setup or automated live end-to-end suite. A build does not validate live quota, private DNS, Entra permissions, or generation. Use [deployment smoke checks](deployment.md#5-verify) in an authorized training environment. Do not deploy or remove resources merely to validate documentation.
