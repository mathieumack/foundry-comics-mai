# Responsible AI and transparency FAQ

Language: **English** | [Français](responsible-ai.fr.md)

## What is the intended use?

This repository exists solely for training, experimentation, and discovery of Azure services, Microsoft Foundry, and MAI models. Comic boards and illustrated books provide a practical learning scenario, not a production publishing service or a commercial product.

It is not intended for consequential decisions, processing sensitive information, or unattended real-world content publication. No suitability, compliance certification, or production readiness is asserted.

## Which models generate content?

`MAI-Thinking-1` prepares comic scripts/cast, provides explicitly requested editorial advice, rewrites panel prompts, creates book plans, and writes chapter prose; the legacy prompt scaffold is an API route that no Web screen calls. `MAI-Image-2.7` creates comic panels and chapter illustrations. Kickoff reuses the configured text deployment; it adds no model. See [architecture](architecture.md#foundry-models) for the configured model versions and upgrade policy.

The application invokes models through explicit service operations. It does not perform web research, verify facts, or retrieve grounding documents from AI Search in these flows.

## What can go wrong?

The experimental Studio assistant (always available, and since #147 the only Web creation and editing surface for comics and books) can misroute a request or ask an unnecessary question. Its [separate intent evaluation](assistant-studio-intent-evaluation.md) remains **NO-GO**, not a safety or usability certification. It is a plain, non-streaming chat client behind a strict structured-intent router, not native Agent Framework function calling: each reply is exactly one intent, clarification or unsupported result, the model only reads and proposes, and it never receives ownership IDs or any direct write, select, delete, HTTP or filesystem tool. It cannot see photos or pixels, generate artwork, select versions, approve or delete files through model intents. For comics and books it can propose bounded, typed text/cast/reference changes; the server validates targets and expected revisions and applies only when `ChangePolicy.Decide` returns `ApplyWithUndo`. A book prose passage edit is Light only when both the exact saved and replacement passages are at most 160 characters; 161 or more is Large and waits for an author click. Full chapter rewrites and chapter/remaining-image requests are separate Paid proposals requiring confirmation. Other high-impact proposals also wait for an author click; removing a character is always Destructive. Initial book preparation requires the idea-box author's consent for the exact saved idea and request association. Book illustration/prose execution uses the existing budgets, leases and traces.

For a selected or explicitly requested book chapter, up to 1,200 saved prose characters are sent as untrusted text context to the configured router (at most two chapters, within the existing overall input budget). Missing/truncated passages cannot be fabricated into edits. The displayed rewrite guidance is sent to prose generation only after author confirmation and a fresh eligibility/revision check. Book illustration confirmation authorizes replacement of the chapter's stored illustration on success, not creation of an unselected candidate. Explicit uncertain preparation retry warns that another paid attempt may occur; observational reload and duplicate clicks never grant consent or replay uncertain dispatch. Exact per-attempt trace outcomes do not establish exactly-once billing or full foreground process-loss recovery.

Appearance changes never regenerate images. A photo reference can contradict written guidance; the assistant cannot inspect the photo to resolve that conflict. The UI warns the author to check consistency. Before/after cards, impact, saved states and guarded Undo expose changes, but Undo can refuse after dependent edits and journal capacity is bounded. Review reads do not call a model: creating a missing paid review and accepting/ignoring findings require separate author actions. No real-model retouch evaluation or paid smoke test was authorized or run; the synthetic replay corpus is not new passing model evidence.

The phase-4 `request_generation` intent creates a **Paid proposal only**. Even “generate it now” cannot approve, start paid images or select a version. The author reviews the image count and budget and confirms with a separate native control; stale revisions block. Apply-and-regenerate first applies the retouch, then opens this confirmation. Keep/restore is also an author click, never a model decision. Successful artwork survives partial failures; candidates are not silently selected. Repeated confirmation/reload restores exact persisted IDs read-only instead of replaying uncertain paid work. A reserved operation may still have incurred charges despite a missing acknowledgement; no exactly-once billing, price, latency or quality guarantee is made. Targeted attempts retain the board's visual inputs; changed cast/photos/look requires a new whole-board proposal with its full count. Existing budgets/leases are reused, never reset to make a retry work. When more than four visual-bible entries apply to a panel, the author's saved choice of at most four is bound to the current visual-bible revision and is validated before consent and reservation are persisted, so an impossible confirmation cannot leave a consented proposal stranded; saving the choice generates nothing and consent remains a separate click. No live model/provider end-to-end generation or paid smoke test accompanies this implementation; the historical evaluation remains NO-GO.

On 28 December 2026 the owner changed the rollout decision to default activation of the implemented Studio despite that historical NO-GO, then removed the obsolete rollout switch so it is unconditionally available. This is not a new successful evaluation, production-readiness claim, or authorization for another real-model campaign or paid smoke test. Classic editors that the Studio replaces were retired by #147 and the workflows it does not replace are focused author tools: there is no classic fallback editor, and legacy links redirect to the Studio; the spatial lettering editor is deliberately retained. The author tools are author-driven UI over the existing owner-scoped APIs with numeric revisions; they give the model no new authority, are locked (buttons and already-open editors) while an assistant operation runs, and the **Planche libre** tool sends exactly one board request after an explicit paid confirmation, requests a text-model scene proposal only on its explicit **Proposer mes scènes** click, and never resends a failed or lost response automatically. The Studio's read-only **Détails et traces IA** tools show the allowlisted AI-trace metadata (and, for a board, the collapsed creative-execution summary); they relaunch and modify nothing. Server-owned principal/project context enforces data access independently of the model's refusal quality; this is not native Agent Framework context or a guarantee of absolute security. Opening narration/export is a UI action, not a model-controlled paid generation. No chat, token or reference image is persisted in browser storage; local theme preference remains separate.

Only a bounded saved-text project summary, validated context selections, the current message and up to eight completed conversation turns are sent to the existing private text model. Old history is dropped to fit the input cap; images, reference files and unrelated projects are not sent. Conversation content is kept in the owner's existing project document (64 turns/256 KiB), not AI traces, application logs or telemetry. Erasing a conversation is irreversible and does not undo preparation or cancel an existing job. Project deletion removes it. Use synthetic non-sensitive content. Real-author, screen-reader, distributed-load and live idea-to-prepared-comic checks remain unverified.

- Text can contain invented facts, stereotypes, bias, contradictions, or unsuitable material.
- Images may contain visual errors, unintended content, unreadable lettering, or inconsistent characters.
- Reference images guide comic and linked book-chapter character identity but cannot guarantee fidelity.
- Chapter context helps continuity but does not ensure it; preserved prose/images can become inconsistent after plan edits.
- Outputs may resemble protected works or brands. Neither the application nor its MIT license guarantees rights to generated content.
- Availability, latency, quotas, model defaults, and behavior can change. Automatic model-version upgrades can change outputs.

Review every result before use or sharing. Do not rely on generated content as factual authority or as a replacement for professional judgment.

## What content-safety controls are present?

The Bicep model deployments select the `GuardrailNoLimits` RAI policy. The presence or name of a policy is not evidence of a complete moderation or compliance solution; inspect the actual policy and applicable service settings before running a workshop.

The board worker recognizes image content-safety rejections, records a panel-level error, and composes a placeholder rather than silently replacing the rejected image. Technical errors use a different failure/retry path. Chapter generation records separate prose/image errors.

The author's storyboard approval records permission to illustrate specified revisions; it is not a moderation decision. There is no separate human moderation/approval service, comprehensive moderation pipeline, rights verification, or abuse-management system. Do not bypass service safeguards. These sample behaviors must not be treated as production safety controls.

## What does “Prepare everything with MAI” authorize?

For comics, the Studio idea action (**Démarrer et préparer ma BD**), or the assistant's **Confirmer la préparation** proposal when the idea was not sent with that click, starts durable text preparation: one creator proposal with at most one format repair, followed by automatic atomic saving of characters, script and an **unapproved** initial storyboard when no script or storyboard has been saved and the saved inputs still match. It does not authorize paid image calls, request optional review/alternatives, certify quality, or create a visual bible or continuity facts. Structural cast/name/reference checks and deterministic layout are not calibrated evaluations of story quality, identity fidelity or safety.

For a book without chapters, the same idea action authorizes one text-only planning call with no repair: the plan, up to six new characters, chapter appearances and illustration scenes are applied atomically. Names are retained from the idea when supplied; otherwise the model invents them. No chapter prose or image is generated at this stage. Chapter prose and illustrations are later separate Paid proposals that the author confirms in the Studio and that run through the existing writing/illustration sequence, using only linked characters' available photos for each image. Missing photos may lead to varying appearances. Invalid or refused output and concurrent edits do not partially apply kickoff work. A deliberate retry can incur another text-model charge; reserved deliveries are not a promise of exactly-once billing or full process-loss recovery.

Before any board exists, the author reads the saved script and storyboard in the Studio panel, asks for retouches in the conversation and can attach references. Asking to create the board produces a **Paid proposal** naming the saved revisions and the number of images; the author's click on its confirmation explicitly approves those revisions and submits guided illustration. Missing photos are shown as chips and are not a blocker, since photos are optional and not a quality guarantee. Stale revisions and unconfirmed sends block submission with visible reasons. The retired readiness card and its dedicated buttons no longer exist in the Web UI. See the [functional workflow](functional-guide.md#prepare-everything-with-mai).

Preparation can incur text-model charges even if no images are requested or no usable result is saved. A failed, expired, refused, stale or unknown attempt does not partially apply cast/script/storyboard. `Unknown` can mean a provider call was accepted or billed before its response/checkpoint was lost. Explicit retry of an unapplied terminal Kickoff at revision 0 grants a new bounded stage and may incur more calls; redispatch of the same reserved stage does not replay a model call. The preparation call reservations are separate from the board budget/execution ledger and are not prices, cost savings or an exactly-once billing promise. These are implementation limits, not live verification of billing or output quality.

## What data is sent and stored?

Story ideas, prompts, creative context, and selected references are sent to the configured Azure model services as needed. Book prose requests include the saved global plan and previous chapter prose. Chapter illustrations send the saved scene and an optional reference sheet containing only photos of linked characters; unlinked photos are excluded. Without links or photos, the existing text-only path remains.

Comic kickoff text preparation sends only the idea/brief, saved art-direction context and existing character IDs/names, without photos, reference bytes or owner/project identifiers. Book kickoff reads the idea from the project at execution and sends it with creative context and at most 32 existing names/IDs, never photos. Its queue message and new call checkpoint do not store another copy of the idea. Cast/proposal and call checkpoints remain owner-scoped in the project. Uploaded PNG/JPEG references enter the later illustration flow only after the author's explicit final action; they are not sent back to text preparation. Upload only images you are authorized to process.

Cosmos DB stores owner-scoped projects, characters, plans, prose, prompts, statuses, errors, and artifact references. Blob Storage holds uploaded references and generated PNGs. Queues carry generation identifiers and ownership/routing metadata. Telemetry and exceptions may contain operational identifiers; review logging and access before using any real data.

Use synthetic, non-sensitive data. Do not upload secrets, personal information, confidential material, or third-party content without authorization. Consult the applicable Azure/model service terms for processing, retention, and regional commitments; the repository makes no additional data-residency promise.

## What data does dictation process?

Voice is personal data. Starting **Dicter** explicitly sends a short recording to MAI-Transcribe through the authenticated backend, for comics and books. Project character names and title words can be recognition hints; books also provide creative-context and chapter-title words. Only authorized, synthetic training inputs should be used. The model can mishear names, punctuation and meaning; the author reviews the inserted draft before saving or generating. Dictation is not a voice command and never submits or approves work.

The microphone is active only while visibly recording (at most five minutes) and every track is stopped on stop/navigation/disposal/`pagehide`. The app does not store audio or returned transcripts in Blob, Cosmos, browser storage, caches or telemetry. Recoverable failures retain audio only in browser memory for retry, for at most ten minutes; success, abandonment and navigation discard it. An ordinary explicit save of the inserted draft uses existing project/script/chapter persistence.

[Azure fast transcription privacy documentation](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/speech-service/speech-to-text/data-privacy-security#fast-transcription) states that audio and transcripts are not retained after the response and processing stays in the resource's region or data zone. Check applicable service terms and availability before use; this repository does not independently certify them. Speech logs/metrics contain only outcome, HTTP status, durations and safe lifecycle metadata. Do not add request-body logging or inspect recordings for diagnostics. See [deployment verification](deployment.md#speech-dictation) for live checks not proven by unit tests.

## What data does narration process?

Activating **Écouter la planche**, **Écouter la case N**, or **Écouter le chapitre** sends only the saved author's descriptions/lettering or chapter heading/prose to the private Speech resource in its configured region. The backend derives this text from the authenticated owner's data, not a client text field. It performs no vision analysis or additional LLM narration-writing call; technical prompts and book authoring metadata are excluded.

The visible **Voix de synthèse (MAI Voice), générée par IA** notice discloses a synthetic voice. [MAI-Voice-2.1/Flash](https://learn.microsoft.com/en-us/azure/ai-services/speech-service/mai-voices) is a **public preview, without an SLA, not recommended for production workloads**. The default prebuilt Harper narrator is not a person's cloned voice; cloning, gated voice prompting and distinct per-character voices are out of scope. Pronunciation, pacing and expressive quality still require human assessment.

[Azure's real-time text-to-speech privacy documentation](https://learn.microsoft.com/en-us/azure/foundry/responsible-ai/speech-service/text-to-speech/data-privacy-security#data-storage-and-retention) states that input text is not retained/stored and generated real-time audio is not stored. This is not the batch/Long Audio API. The app persists no audio in Blob, Cosmos or browser storage; session-memory clips/object URLs are discarded on navigation/disposal. Only speed is stored locally. Logs, traces and metrics exclude narration text, SSML and audio; counters record outcomes/character counts and latency only. Review applicable service terms and any local synthetic-voice disclosure requirements; this repository does not independently certify service retention or legal compliance.

## What generation trace and usage data is retained?

Each image or text request can retain its provider, configured model/deployment name, operation, safe request/correlation identifier, UTC start/completion times, duration, outcome, and the input, output, and total token counts supplied by the provider. Image traces also include requested image count and dimensions. Prompt rewriting, story scaffolding, book planning, chapter prose, and illustrations are tracked separately, including retry attempts where captured.

The compact AI indicator beside generated request metadata (shown read-only in the Studio's **Détails et traces IA** author tools) opens details on hover, keyboard focus, or touch. `Provider-reported` means the model response supplied usage, not that the application independently verified billing. Unavailable counters stay unknown, never zero; an image may instead show its count and size. Partial counters do not imply a known total. The contract distinguishes estimated usage, but no estimates are currently produced. Usage is not a price quote or billing ledger.

Trace records do **not** contain API keys, access tokens, authorization headers, endpoints, raw provider responses, or hidden/internal reasoning. Only allowlisted response metadata is retained; existing owner-scoped prompt storage is unchanged. Metadata capture failures do not deliberately discard otherwise usable generated content.

Cosmos retains traces alongside their owner-scoped project, panel, plan, or chapter. Regeneration can retain multiple request records, and editing text does not erase the history of the original model call or imply that the edited text is unchanged AI output. Permanent project deletion removes its trace records and linked scaffold sidecars along with the other artifacts.

Before a draft becomes a project or board, its scaffold trace is stored in a private, owner-scoped Blob sidecar. The Web UI reaches the scaffold route only from the **Planche libre** author tool's explicit **Proposer mes scènes** action (one text-model request with the story the author typed; no image and no project write); the sidecars also come from other API clients. The authenticated API resolves its opaque ID when the draft is saved; browser-supplied token counts are not accepted as provider usage. Abandoned scaffold sidecars have no automatic expiration: remove the environment to remove these unclaimed records. Other saved trace records also have no automatic expiration; project deletion or environment removal is required. Review this retention model before workshops, and never put sensitive data into prompts or reference images.

## Who can access artifacts?

The application derives the owner from authentication and uses owner-partitioned Cosmos queries and owner-scoped artifact paths. Downloads go through the API; the application does not publish anonymous blob links. Backend data/model services use private endpoints and managed identity.

This is not a security certification or a substitute for reviewing the [actual trust boundaries and limitations](architecture.md#identity-and-secrets). Protect workshop accounts and Azure access. Do not publish deployment outputs or credentials in feedback.

## Who pays, operates, and supports the environment?

The deploying user or organization is responsible for Azure charges, quotas, service terms, monitoring, permissions, and cleanup. Some resources incur charges while idle. See [requirements](requirements.md) and [resource removal](deployment.md#remove-an-environment).

This is an independent community project, not an officially supported Microsoft offering. No warranty, support commitment, uptime commitment, or service-level agreement is provided.

## How do the educational disclaimer, copyright, and MIT license relate?

The root [LICENSE](../LICENSE) contains the standard MIT grant, attribution requirement, warranty disclaimer, and liability limitation, with `Copyright (c) 2026 MACK Mathieu`.

The educational-only statement describes the repository's purpose and the maintainers' intended use. It does not impose an additional license restriction: MIT permissions, including commercial permissions, remain unchanged. Do not describe MIT as a non-commercial license.

Preserve the MIT notice and applicable third-party attribution when redistributing copies or substantial portions. Some existing source/infrastructure headers identify Microsoft Corporation; retain existing notices rather than asserting ownership of third-party material. Such notices do not imply that Microsoft endorses or supports this repository as a whole.

Dependencies, Azure services, models, trademarks, uploaded references, and generated content can have separate terms or rights. MIT applies to the licensed repository material; it does not transfer third-party intellectual-property rights or replace service terms. Microsoft, Azure, Foundry, and MAI names remain subject to their owners' rights.

## What should a workshop facilitator check?

1. Use a disposable training environment, authorized accounts, and synthetic inputs.
2. Confirm model access, quota, policy configuration, budgets, and participant permissions.
3. Explain which work continues in the background and which requires the page to stay open.
4. Review generated content and references for appropriateness, privacy, factual claims, and rights.
5. Avoid including private inputs or full Azure environment outputs in logs, screenshots, or issues.
6. Remove the environment and review remaining resources after the exercise.
