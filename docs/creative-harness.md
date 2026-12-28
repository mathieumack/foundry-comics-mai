# Creative AI harness
Language: **English** | [Français](creative-harness.fr.md)

MAI Comic Studio is an educational creative application with a reusable **control-policy foundation**, not a universal autonomous-agent platform. The integrated comic path demonstrates how to surround model calls with accepted inputs, bounded execution, persisted recovery, artifact validation, and human selection. Books retain their existing planning/prose/image flows; they do not yet use the comic execution ledger.

The [design rationale](harness-design-rationale.md) explains the engineering decisions and implementation sequence. The [control-flow diagram](diagrams/creative-harness.md) separates deterministic control, creative work, and review.

## What makes this a harness?

An **agent** produces a creative result. A **workflow** orders work. The **harness** decides whether work may start, what context it receives, how much it may spend in requests, what survives interruption, and whether a result may replace accepted work. None of those decisions should depend on an agent declaring itself successful.

The application already had substantial harness ingredients: owner-scoped Cosmos persistence, Service Bus workers, immutable comic inputs, trace capture, bounded image concurrency/retries, recoverable panel versions, and explicit selection. This increment adds a common persisted execution policy, cumulative limits across recovery, a bounded context contract, initial-board claims/deadlines, and an inspectable execution ledger returned by the owner-scoped API. The Web disclosure that displayed that ledger in the classic UI was retired in #147; the Studio's read-only **Détails et traces IA** author tool now shows a compact, collapsed **Exécution du harnais créatif** summary (reserved and maximum invocations, started and maximum attempts, state and stop messages) for the selected board. It relaunches nothing and does not replace those existing mechanisms.

| Layer | Implemented responsibility | Owning code |
| --- | --- | --- |
| Reusable control | Valid execution transitions, attempt limits, invocation reservations, terminal review/intervention states. No prompts or provider SDK. | Shared `CreativeExecutionControl`, `CreativeExecution`. |
| Domain context | Select relevant accepted panel/identity/reference inputs and enforce shape/size constraints. | Shared `BoardContextBuilder`; API request validation. |
| Creative execution | Rewrite one scene, call the image adapter, prepare references. Agents have no persistence/approval tools. | Board job `FoundryImageClient`; existing Agent Framework agents. |
| Durable coordination | Owner/relationship checks, ETag claims, deadlines, checkpoints, immutable artifacts, queue settlement and recovery. | API, board job, Cosmos, Blob Storage, Service Bus. |
| Quality and intervention | Structural checks, safe failure diagnosis, explicit candidate selection, deterministic recomposition. | Worker, `PanelVersionCommands`, API and the Studio. |

This separation is intentionally smaller than a new workflow framework. Agent Framework remains the chat-agent boundary. The deployed workers remain the durable execution boundary. Shared policy is reusable C#, but its first integrated domain is comic generation, not every operation in the application.

## Construction sequence

The Studio's phase-4 boundary is **the model proposes; the author confirms**. For comics, a plain non-streaming `ChatClient` routes `request_generation` to a separate durable Paid proposal, not to an Agent Framework tool or the change engine's atomic mutation callback. Only author confirmation approves the storyboard and starts the existing guided-board/per-panel Service Bus path. Revisions and exact request/job IDs are persisted before side effects; duplicate confirmation and GET recovery never replay an uncertain paid operation. Multi-panel work uses consent-bound, ETag-fenced continuation for each next never-reserved attempt, preserving existing budgets/leases and successful results. Book generation also uses author-confirmed, exact-chapter proposals through existing foreground book services, with no redispatch after uncertain acknowledgement. Version selection and restoration remain separate author clicks through `SelectPanelVersion`; a generated candidate is not accepted automatically. Apply-and-regenerate opens the same explicit confirmation, not a retouch-triggered generation. Unknown/stale inputs and budgets block, and image counts are not prices or timing guarantees. These flows do not clear the historical NO-GO model evaluation.

1. **Keep the working vertical slice.** Preserve Web authentication and Studio state, API validation/submission, worker ownership of expensive queued work, and Shared contracts. Do not migrate to another language, database, or graph engine simply to resemble an architecture example.
2. **Freeze the accepted creative inputs.** Reuse the versioned comic snapshot: ordered panels, story context, selected identities, retained reference bytes/content hashes, prompt/layout implementation versions, deployment names, optional model-version labels, and generation settings.
3. **Make control a typed contract.** Add a version-1 `CreativeExecution` for each initial board, panel candidate, or composition command. Its identity is the board ID for initial work and the command ID for targeted work. Persist it inside the same owner-partitioned generation aggregate.
4. **Fence execution before side effects.** Persist the execution start, recovery count, unique claim, and 30-minute lease with an ETag before generation. A 25-minute linked deadline ends execution before lease expiry. Busy deliveries schedule a deduplicated wake-up after expiry rather than consuming immediate failure retries.
5. **Reserve before calling.** Every application-level rewrite/image invocation reserves one unit and checkpoints it before dispatch. Provider retries reserve again; redelivery does not reset counters. Disable hidden OpenAI SDK retries in the board worker so image retry policy remains visible at this boundary.
6. **Build bounded task context.** Use the accepted panel, its selected character identities/references, and any frozen visual guidance and authored continuity for that panel. Validate membership, uniqueness, text limits and supported snapshot shape; reject rather than silently truncate creative meaning. Do not accumulate a conversation across recovery or infer a dependency between images.
7. **Checkpoint and evaluate structural outcomes.** Decode generated images before saving them as usable artifacts, preserve effective prompts and successful outputs, and distinguish processing completion from completeness and editorial decisions.
8. **Separate production from acceptance.** A successful targeted image becomes `AwaitingReview`. Only the authenticated user's explicit version selection marks it `Accepted` and queues model-free composition. No agent can select itself.
9. **Expose the controls.** Owner-authenticated generation detail responses return states, reserved calls, execution attempts, and sanitized stop reasons. The earlier **Exécution du harnais créatif** disclosure in the classic Web UI was retired in #147; the Studio's **Détails et traces IA** author tool shows a read-only, collapsed summary of the same fields (without the former per-stage detail), and it does not display pricing or relaunch anything.
10. **Prove control flow before measuring creativity.** Use deterministic failure/recovery tests first. Live quality comparison still requires approved generation and independent evidence; it is not inferred from passing unit tests.

## Execution contract and transitions

`GenerationDocument.Executions` is an additive owned Cosmos JSON collection. Historical documents load with an empty collection; new accepted work gets a record, and older queued work acquires one when executed. Existing document schemas 4/5 and queue schemas 2/3/4 retain their meanings. `CreativeExecution.Version=1` versions the new control contract independently.

Each record contains its operation (`board`, `panel`, `compose`), context-builder version, current state, fixed ceilings, cumulative reserved invocations/started attempts, creation/update timestamps, and a sanitized stop reason. Historical legacy execution is labeled `legacy-live/1`, not attributed a frozen context it never had. Snapshot-backed execution uses `board-context/1` or `board-context/2` for explicit visual-bible selections. Unsupported policy versions, invalid counters, and unsupported context versions fail closed.

| From | To | Authority and meaning |
| --- | --- | --- |
| `Ready` | `Running` | Worker persists a claim/start, if recovery attempts remain. |
| `Running` | `Running` | Expired-claim recovery starts another counted attempt; invocation reservations remain. |
| `Running` | `Suspended` | Cancellation/deadline or recoverable initial-board infrastructure failure; checkpointed work remains. |
| `Suspended` | `Running` | Queue recovery within the same persisted ceilings. |
| `Running` | `AwaitingReview` | A targeted candidate has a decoded, saved image. Not an editorial-quality score. |
| `AwaitingReview` | `Accepted` | Explicit owner-authorized panel selection, never an agent decision. |
| `Running` | `Completed` | Initial board has usable images for every panel, or composition completed. Neither means editorial approval. |
| `Running` | `NeedsIntervention` | Candidate failure, incomplete initial output, invalid input, or exhausted invocation budget. |
| `Ready` / `Suspended` / recoverable `Running` | `NeedsIntervention` | Another start would exceed the execution-attempt ceiling. |

`Accepted`, `Completed`, `AwaitingReview`, and `NeedsIntervention` cannot be restarted by the control policy. A new explicit panel attempt creates a new execution; it does not reset the old one. A completed initial board cannot be reopened by a stray queue delivery. Candidate `Accepted` means selected for the board, not approval of the whole story or permission to publish it. Selecting an older version does not erase the earlier selection history.

Existing `GenerationStatus` and panel status values are unchanged. A board can be processing-`Completed` with partial selected output while its initial harness execution needs intervention. A candidate can be processing-`Completed` and still await selection. The ledger, output completeness, and processing state answer different questions.

## Limits, cancellation, and spending semantics

| Operation | Maximum reserved model invocations | Maximum started executions | Deadline / lease |
| --- | ---: | ---: | --- |
| Initial board | 64 | 5 | 25 / 30 minutes per execution. |
| One panel candidate | 8 | 5 | 25 / 30 minutes per execution. |
| Composition | 0 | 5 | 25 / 30 minutes per execution. |

These are persisted version-1 policy defaults, not user-editable settings or a monetary budget. Image concurrency and per-image retry settings remain frozen in the snapshot; the cumulative ceiling is stronger than their combined theoretical maximum. For example, increasing configured image retries does not grant more than 64 board calls. Each recovery start counts, including composition-only recovery; the ceiling may stop automatic recovery even when an artifact exists. The artifact is not deleted.

The existing E05 `GenerationRunBudget` remains authoritative across the accepted comic run's model work, including later panel generation. Its configurable call/attempt/retry/duration ceilings are not replaced or reset by a new execution record. The harness ledger adds operation-level ceilings and review states; it does not grant additional run allowance. Both controls must authorize model dispatch and checkpoint their reservations together. The earlier of the persisted run deadline and the 25-minute operation timeout governs model work. Explicit selection and model-free composition remain available after run-budget exhaustion; composition retains its own five-start ceiling and 25-minute timeout. See [durable comic run budgets](architecture.md#durable-comic-run-budgets) for configuration and diagnostics. Neither control is a monetary ledger.

Run-budget exhaustion moves the matching `Ready`, `Running` or `Suspended` operation to `NeedsIntervention` without revoking reviewed/accepted/completed outputs. An unconfirmed reservation checkpoint prevents dispatch, with no speculative failure overwrite. An E05 attempt checkpoint precedes the claim/start checkpoint, so an attempt can be consumed without a ledger start. Legacy adoption preserves existing counters and imports the greater of observed historical consumption and harness reservations, not their sum; unknown history stays explicitly a lower bound.

A reservation means **permission to dispatch one application invocation**, not proof of provider acceptance, completion, token use, or a billable request. A crash/cancellation between the reservation checkpoint and dispatch consumes a unit conservatively. An uncertain accepted request also consumes a unit. Reservations are never refunded during recovery. The worker's SDK retries are disabled; the shared image coordinator owns visible retries. Transport behavior outside the application's boundary still cannot establish exactly-once billing.

The ledger limits apply per accepted execution, inside the existing run-wide budget. They are **not** per-owner, per-project, subscription-wide, daily spending, or abuse limits. An owner may deliberately create further attempts only while the run policy permits them. There is no pricing catalog, currency estimate, token-budget enforcement, or automatic price multiplication. Traces keep provider-reported usage when available and null otherwise; reservation counts must never substitute for usage or cost.

Cancellation propagates from worker shutdown, lock-renewal loss, or the execution deadline and interrupts provider/backoff waits. Saved progress remains recoverable within the limits. Closing the browser does not cancel queued work. There is no new owner cancellation endpoint or immediate cross-process stop button; adding one requires persisted intent and fencing, not merely a browser cancellation token.

## Context and memory boundaries

| Kind of information | Current source and scope | Important limit |
| --- | --- | --- |
| Stable creative memory | Project story context, character names/identity guidance, uploaded private references. | Not a complete story/character/style bible. |
| Accepted versioned inputs | Run snapshot plus retained reference SHA-256 versions and implementation/model-setting metadata. | A deployment name is not proof of an actual provider model revision. |
| Working context | `BoardPanelContext`: accepted story context, one panel prompt, selected frozen character records/references. | Rebuilt per task; no chat history, global retrieval, or unrelated character material. |
| Technical state | Execution policy/counters, attempts, traces, leases, revisions, artifact paths, errors. | Never inserted into the creative prompt as story facts. |

Snapshot-backed board context permits at most 16,000 story-context characters, 4,000 prompt/effective-prompt characters, 16 selected characters with identities up to 2,000 characters each, and 16 distinct selected reference images per panel. The existing upload rules still apply. The API rejects oversized new requests; the worker independently validates retained inputs and rewrite results. Duplicate panel/character identities, unknown character membership and unsupported snapshot shapes are errors, not opportunities for the agent to invent replacements. Reference ownership/content hashes are checked separately before use.

`board-context/1` preserves existing prompt/reference order and does not add creative instructions. `board-context/2` and `board-prompts/2` add only the selected, frozen visual-bible entries for the current panel and their reference tile positions. This applies to initial images and later panel attempts; it does not read the current bible or change the selected artwork. Layout versions remain independent.

A future character bible should explicitly store visual identity, locked appearance attributes, allowed variations, style constraints and reference-version IDs. It must not be simulated by relabeling today's `Name` field. Changing those accepted facts should create a new bible/context version and mark specific dependent artifacts stale, not rewrite previous snapshots.

## Creative-role catalog: reality before labels

These are domain responsibilities, **not six new deployed autonomous agents**. The Copilot profiles under `.github/agents` are development specialists and are not this runtime catalog.

| Proposed creative role | Actual implemented path | Boundary / missing capability |
| --- | --- | --- |
| Story Architect | API `ProjectScaffolder` (`ProjectScaffolder` Agent Framework agent); queued `BookPlanGenerationJob`. | Structured comic scaffold or book outline. In the Web only the **Planche libre** author tool's explicit **Proposer mes scènes** action calls the scaffold route (one foreground text-model request, per-panel prompts the author edits, nothing saved). No unified world/story/character bible output. |
| Script Writer | API `BookService` (`BookWriter` agent), versioned editable comic scripts and explicit creator proposals. | Typed scenes/panels/dialogue and project-owned character validation are delivered by E06/E07. Saving a script is separate from accepting immutable board inputs; no automatic script-to-image pipeline. |
| Storyboard Director | Typed script panel membership/order, scaffold panel order, saved scene prompts, and an owner-scoped editorial draft with deterministic template slots and framing notes. [Explicit approval](architecture.md#frontend-workshop) binds a saved script and storyboard revision to guided submission; in the Studio it is the author's click on a Paid generation proposal. | Not an independent runtime director; an unapproved draft does not feed guided generation. Free-form submission remains separate. |
| Visual Director | Board `PromptRewriter`, accepted context, selected identity/reference guidance. | A constrained prompt-rewrite role, not a style-bible authority; literal revised panel prompts are not rewritten. |
| Image Generator | Worker `FoundryImageClient` and API `FoundryImageGenerator`. | Provider adapters, not workflow agents. The worker persists private asset paths and returns authenticated artifact IDs/URIs; adapters currently return bytes. No fully provider-neutral interface is claimed. |
| Quality Evaluator | Domain/shape validation, image decoding, completeness, explicit human selection, and E08 optional saved-script reviewer in a separate context. | Reviewer findings and decisions are persisted but advisory and uncalibrated. They neither approve scripts, gate navigation nor generate images. No automatic critique/repair or approval. |

Current code validates scaffold/plan structured responses and typed comic-script drafts/proposals. The harness adds a typed **input context and execution contract**; unstructured image rewrite text remains separate from the editable script. Creative code cannot write workflow state through model tools. The [script creator and reviewer](comic-script-creator.md) describe their own validation, persistence and explicit human decisions; an uncalibrated reviewer opinion is not an approval or measured quality result.

## Artifacts, dependencies, and targeted changes

The implemented dependency chain is explicit in the existing contracts:

`accepted snapshot -> panel version -> selected panel projection -> selected revision -> composed revision -> EPUB`

The snapshot records ordered panel membership, selected characters and retained reference versions. Each targeted version freezes one revised prompt or a failed source-version ID. Selection changes one projection and increments the board revision. Composition uses selected images without generating siblings. EPUB rejects an uncomposed selection. Prior version images and the previous composed PNG remain available; no broad deletion is an invalidation mechanism.

| Change | Implemented consequence |
| --- | --- |
| Retry a failed scene | New candidate, frozen inputs, saved effective prompt reused, only that panel generated. |
| Revise one visual prompt | New literal-prompt candidate; siblings and selected artwork unchanged until selection. |
| Select a saved candidate / restore an older version | Selected projection changes; deterministic recomposition, zero model calls. |
| Edit live project character/reference/context | Previously accepted snapshots stay unchanged. Submit a new board to adopt new facts. No automatic invalidation graph. |
| Edit dialogue only | Save a new typed script revision without automatically changing board snapshots or generating images. There is no independent rendered dialogue-overlay contract; dialogue baked into an image may require an explicit new illustration. |
| Change narrative structure, character appearance, or style across boards | No automatic dependency traversal. Decide affected work explicitly; future versioned bibles/script dependencies must implement this narrowly. |

The current renderer deterministically crops, lays out panels, draws the title and placeholders. It does **not** render independent speech balloons/captions. Therefore the application cannot yet promise that changing dialogue costs zero illustration calls. The roadmap adds a separate text/layout artifact rather than pretending pixels already contain editable dialogue. Reference-guided generation uses the existing provider image-edit operation for identity guidance; it is not a general masked-edit/inpainting or guaranteed identity-preservation feature.

## Recovery guarantees and failure windows

| Interruption boundary | Behavior and remaining uncertainty |
| --- | --- |
| Before claim/start checkpoint | No model dispatch is authorized. A conflicting ETag never grants execution. |
| While another lease is active | Initial boards and targeted commands defer to a scheduled wake-up. A failed schedule follows normal abandonment; it is not acknowledged as recovered. |
| After reservation checkpoint, before model dispatch | A unit remains consumed even if no provider request occurred. |
| After provider acceptance, before saved usable PNG | Outcome is uncertain; bounded recovery may issue another billed request. |
| Targeted PNG uploaded, result checkpoint unconfirmed | Immutable command path and create-only upload allow recovery to reuse the decoded saved PNG without another image call, while attempts remain. |
| Initial-board PNG uploaded, panel checkpoint lost | Initial paths are attempt-specific. Only committed panel checkpoints are reused; an uncheckpointed upload may leave an orphan and lead to another request. |
| Candidate saved, duplicate delivery | No additional candidate, selection, model call, or artifact. |
| Stale claim/revision/ETag at publication | Do not overwrite another writer's selected result. Panel-command checkpoints fence identity/expiry/revision; initial-board claims rely on ETag and deadline fencing. |
| Persist accepted command, crash before enqueue | Still not an outbox. The owner can redispatch a pending panel/composition command by saved ID. Initial-board dispatch has no new repair endpoint. |
| Persistent failure / exhausted limits | Keep accepted outputs and stop or request explicit user action; no unbounded self-repair. |

There is no transaction spanning Cosmos, Blob Storage, Service Bus and the model provider. A failed write may have committed; no exactly-once provider or billing promise is made. Retained orphan blobs are cleaned with project deletion, not a new periodic retention job. See [architecture](architecture.md#queues-recovery-and-status) for queue settlement/dead-letter behavior and [responsible AI](responsible-ai.md) for private data boundaries.

`GenerationAttempt.ExecutionId` links a worker attempt to the board/command execution. Its attempt UUID links individual invocation traces to that execution. Existing UTC start/end times, durations, deployment labels, safe request IDs and nullable usage remain separate observations; an interrupted attempt can lack an end time. The ledger records current control state, not an immutable audit log of every transition. Raw prompts, provider bodies, owner IDs and retained blob paths are not added to execution telemetry or the API ledger.

## Implemented versus future

| Capability | Delivered / existing | Not yet delivered |
| --- | --- | --- |
| Persisted controls | Comic execution state, attempt/call ceilings, deadlines, initial and targeted leases, owner-scoped API view and a read-only summary in the Studio's **Détails et traces IA** author tool (since #147). | Shared adoption in book planning/prose/images; cross-stage run coordinator. |
| Typed contracts | Scaffold/plan validation; E06/E07 versioned comic scripts and proposals; snapshots/messages; bounded panel context; policy validation; decoded images. | Unified versioned story/visual bibles and explicit accepted script-to-board dependencies. |
| Recovery/idempotency | ETags, completed-panel reuse, candidate command IDs, immutable candidate artifacts, bounded queue recovery. | Transactional outbox, exactly-once provider acceptance, unattended initial-dispatch repair. |
| Memory | Project context/identities/references, frozen run versions. | Locked visual-attribute and style bibles, semantic retrieval, cross-project memory. |
| Human control | Explicit generation/revision, candidate selection, version restoration, clear intervention state. | Whole-story approval/rejection API, persisted cancellation intent, per-role approval gates. |
| Dependencies | Panel/source IDs, snapshot reference hashes, selection/composition revisions, export guard. | Cross-board invalidation graph; dialogue-only composition edits. |
| Quality | Structural checks, human selection, optional E08 advisory review, fixed 20-brief corpus/rubric and offline scoring. | Live measured baseline, calibrated model evaluator, bounded automatic repair authorized by a human. |
| Economics | Conservative request reservations, existing real usage/duration traces. | Monetary budget, tenant-wide quotas, verified price attribution or savings claims. |
| Optimization | Existing bounded independent image concurrency and selective recomposition. | Evidence-backed routing, caching of uncertain requests, automatic model/provider substitution. |

The fixed [evaluation pack and procedure](functional-guide.md#editorial-and-reliability-baseline-e01) remain the quality evidence boundary. Its evidence register is blocked pending approved live generation and independent ratings. A second LLM's opinion is not calibrated ground truth, and none of these unit tests measures creative quality, latency in Azure, or financial benefit.

## Operate and extend

In the Studio, confirm a paid generation proposal for a board or one panel (for example **Proposer cette reformulation payante** or **Proposer une reprise payante de la case en échec** in the panel's versions list), inspect the candidate, then keep it or restore an earlier version with the separate **Conserver cette version** / **Restaurer cette version** buttons. Since #147 the Studio's read-only **Détails et traces IA** author tool shows a collapsed **Exécution du harnais créatif** summary; the full fields are in owner-authenticated `GET /api/generations/{id}`, which returns `Executions`. It contains no pricing or private blob locators.

For intervention, inspect the panel issue and saved versions first. Revise safety-rejected inputs appropriately; do not retry unchanged. Creating another model attempt does not reset either an exhausted execution or the accepted run budget; run-wide terminal limits remain binding. A successful candidate is not selected automatically. Explicit selection and model-free composition remain available after run-budget exhaustion. A composition failure can be retried by selecting the desired successful version again, without an illustration request and within that composition execution's own limits.

Use these credential-free checks from the repository root:

```powershell
dotnet test .\src\MaiImageGenerator.Tests\MaiImageGenerator.Tests.csproj --filter "FullyQualifiedName~CreativeExecutionControlTests|FullyQualifiedName~PanelVersionCommandsTests"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~PanelAttemptWorkerTests|FullyQualifiedName~GenerationSnapshotTests|FullyQualifiedName~StudioGenerationRenderingTests"
dotnet build .\src\MaiImageGenerator.slnx
dotnet test .\src\MaiImageGenerator.slnx --no-build
az bicep build --file .\infra\main.bicep --stdout > $null
pwsh -File .\scripts\validate-doc-links.ps1
```

The symlink-evidence test requires permission to create symbolic links on Windows. EPUBCheck integration is optional and requires `EPUBCHECK_JAR`. Neither a missing permission nor an optional skip is proof that those checks passed. Mocked Razor rendering verifies the Studio's version and confirmation controls, not a live authenticated browser session.

No Azure resource/configuration is added. Roll out the new board worker before enabling the new API behavior, with no older worker executions left active; an old worker does not enforce the new ledger. Do not downgrade workers for documents already using the new controls. This change is source-compatible with existing JSON, not a mixed-version enforcement guarantee.

### Progressive roadmap

1. **Extend the proven control boundary to books.** Add accepted book input snapshots and per-stage execution records without converting foreground operations into fictitious durable jobs. Preserve chapter IDs/prose/images on recovery.
2. **Extend existing typed editorial stages with real bibles.** E06/E07 already provide versioned scripts, scene membership and creator proposals; E08 provides optional advisory review. Add versioned story/character/style memory with locked attributes and references, and explicit accepted script-to-board dependencies. Keep human decisions outside model output.
3. **Separate dialogue from illustration.** Add deterministic captions/balloons/layout artifacts and composition tests; dialogue changes should invalidate composition only. Establish dependency edges before cross-board propagation.
4. **Close dispatch and intervention gaps.** Add an owner-scoped outbox/repair path, persisted cancellation intent, approval/rejection commands, and deliberate budget-authority decisions. Define financial limits from verified prices and actual usage only.
5. **Earn automatic quality correction.** Collect the fixed baseline with approval, calibrate independent evaluator findings against humans, retain disagreements, then authorize narrowly targeted correction with separate request/time ceilings. Stop for intervention instead of retrying the same expensive operation blindly.

Each step should deliver another tested vertical slice, not a set of unused agent descriptions. The success criterion is accepted, recoverable creative work under explicit controls, not the number of agents or model calls.
