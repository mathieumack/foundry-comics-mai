# Conversational studio design

Language: **English** | [Français](assistant-studio.fr.md)

**Studio phases 0–5 are implemented, and the final phase (#147) made the Studio the only Web creation and editing experience.** The owner approved the target experience and decisions D1–D9 in [epic #140](https://github.com/mathieumack/foundry-comics-mai/issues/140). Phase 0 published this reference and the [native tool-calling no-go](assistant-studio-spike.md); phase 1 implemented the deterministic change engine. Phase 2 adds the [assistant backend and Studio shell](architecture.md#studio-assistant-backend). On 28 December 2026 the owner authorized default activation despite the separate [model evaluation remaining NO-GO](assistant-studio-intent-evaluation.md). This is an explicit rollout decision, not a passing reevaluation. Phases 3–5 add comic retouch, author-confirmed comic generation and illustrated-book parity (#144–#146). The final phase (#147) retired the classic Web editors that the Studio replaces and kept the workflows it does not replace as focused [author tools](functional-guide.md#use-the-author-tools): comics and books are now created and edited only in the Studio, legacy deep links redirect to it (including older `/boards/new?generationId=` board links, which resolve the owner's project directly), and there is no classic fallback editor (see [Studio-only Web surface](architecture.md#studio-only-web-surface)). The simulation below is a historical design reference, not the product.

Open the standalone [English simulation](assistant-studio-prototype.html) or [French simulation](assistant-studio-prototype.fr.html). These are scripted examples, not model behavior or a production client.

**Phase-2 model gate: NO-GO.** The supplemental evaluation is complete; one injection case remains unobserved and the authority-refusal extension failed. Software authorization is enforced separately by principal/route-derived server context, not model compliance. The later activation and flag-removal decisions change no evidence and authorize no new evaluation campaign or paid smoke test. See the [measured results](assistant-studio-intent-evaluation.md), [implemented comic interaction](functional-guide.md#navigate-the-workshop) and [rollout and product gates](deployment.md#studio-rollout-and-product-gates).

**Architecture boundary as shipped.** A plain, non-streaming `ChatClient` strict structured-intent router returns exactly one of `intent`, `clarification` or `unsupported`; it is not native Microsoft Agent Framework `AIAgent` function calling. `StudioSessionContext` is an immutable, server-derived owner/project/route context, not native Agent Framework context. Owner, project and type scope and numeric revisions are enforced in software, independently of any prompt refusal. The model only reads and proposes and never receives ownership IDs. A deterministic validation and change engine applies known Light reversible changes, or waits for an author click for Large, Paid and Destructive ones, journals them and guards Undo; the author controls storyboard approval, paid dispatch and image keep/restore. The model has no direct write, select, delete, HTTP or filesystem tool. Exact reservations precede effects, and GET, lost-response recovery and duplicate confirmations never replay uncertain work. Budgets, leases, limits, privacy and explicit failures are preserved. Comic generation is queued and executed by the board job; book prose and images run in the foreground in `BookService` with durable consent and correlation but without a full process-loss or exactly-once guarantee. Sections 5–8 below keep the phase-0 design wording; where it differs, this paragraph and the [backend description](architecture.md#studio-assistant-backend) describe the shipped design.

The implemented phase 3 keeps the canvas read-only and context chips removable. Retouch cards show target, before/after, impact and journal state; native Apply/Reject/Undo buttons use the existing authenticated APIs. Focus returns to the card after an action and one status region announces the result. The history drawer and outdated-artwork badges never launch regeneration. Attachments upload through the UI and pass only an ID to the model, with a reference/description consistency warning. See the [comic retouch workflow](functional-guide.md#retouch-a-comic-by-chatting) and [adapters](architecture.md#studio-assistant-backend).

Phase 5 extends the same shell to books: idea-only preparation uses the exact durable kickoff association; the chapter rail reads saved prose, linked-character/missing-photo context and authenticated illustrations. Bounded prose passage, chapter-plan and cast changes show before/after and are guarded by BookPlan revisions and journaled Undo. The Light/Large boundary is inclusive at 160 characters: a passage change is Light only when both saved and replacement passages are at most 160 characters; 161 or more is Large and requires a click. A full chapter rewrite and chapter/remaining-image generation are separate Paid proposals using the existing book services and exact request correlation. Repeated confirmation and GET recovery are observational, not redispatch. Dictation, chapter narration and EPUB export reuse existing APIs. Book character add/rename/remove, cast linking and uploaded-reference association work in Studio. Direct visual-bible appearance edits intentionally remain comic-only because the book generation path does not consume that data; panel/layout/continuity/review intents likewise have no book counterpart. Phase 5 itself did not retire the classic editors (that was #147) or change budgets, model evaluation status or deployment.

Book preparation cards expose existing explicit resend and separately confirmed uncertain retry, with exact saved associations and server reservation before effects. Confirmed rewrites carry their displayed, bounded guidance into the prose prompt. Each history card follows its own attempt trace rather than a later chapter status; successful book artwork replaces the saved chapter illustration, unlike unselected comic candidates. The [runtime v2 corpus](../evaluations/assistant-retouch/v2/README.md) and real-service scripted counterpart matrix are deterministic offline evidence only, not a live model/browser acceptance campaign. See [the implementation boundaries and parity matrix](architecture.md#book-studio-parity).

**Retained and retired after #147.** The spatial lettering editor is deliberately retained (decision D4: chat does not replace it). It is reachable from the Studio panel for a board and for a selected panel, loads on demand, protects unsaved work and saves through the existing lettering API.

**Author tools.** Still-supported workflows that the conversation does not replace stay reachable in a collapsible **Outils de l'auteur** (Author tools) area under the assistant canvas. Comic projects get **Scénario**, **Brouillon du storyboard**, **Continuité**, **Bible visuelle**, **Planche libre** and **Détails et traces IA**; book projects get **Plan du livre** (a chapter count from 1 to 30, no characters) and **Détails et traces IA**. They are contextual tools, not a universal classic-editor fallback: the conversation stays the primary entry. They are author-driven UI over the existing owner-scoped APIs with numeric revisions, so they give the model no new authority. A tool opens on demand and keeps its draft hidden, not discarded, when another tool is shown; unsaved drafts feed the Studio navigation guard; the host is mounted for both comics and books; while an assistant operation runs every tool and every already-open editor is locked (controls disabled and handlers ignoring input), and afterwards the open editors without unsaved edits re-read the saved data while those with a draft keep it; and after a save the Studio re-reads the project, its changes and its generation proposals. **Planche libre** keeps the former "Proposer mes scènes" scaffold as **Partir d'une idée**: one text-model request, no image, nothing saved, editable per-panel prompts, replace confirmation and no automatic retry.

**More than four visual entries on a panel.** A board panel accepts at most four visual-bible entries. When more than four apply to a panel, the generation proposal card shows **Choisir les entrées visuelles** for each such panel (at most four checkboxes) and a separate **Enregistrer le choix des entrées visuelles** button; **Confirmer et lancer** stays disabled until that exact selection is saved. Saving the choice is reversible, generates nothing and is bound to the current visual-bible revision; consent stays a separate author click. The mechanics are in [Visual-entry selection](architecture.md#visual-entry-selection-for-a-generation-proposal).

What the Studio genuinely replaced, and where each former capability now lives, is listed in the [functional guide](functional-guide.md#former-screens-and-their-studio-equivalents). Some book differences remain intentional (no candidate selection or version restoration; appearance, layout and continuity-review capabilities stay comic-only). The API routes behind the retired screens remain.

## 1. Concept and motivation

One idea starts a story. The assistant infers and announces format, style, layout or chapter count, then proposes preparing the script/plan, cast and storyboard/chapters in one durable operation. Character photos remain optional. Creating artwork requires an explicit author confirmation.

The author sees **the read-only artwork and one assistant**, not a collection of production fields. A selected panel, character or chapter becomes a removable context chip. Requests such as “Lea has red hair” or “shorten chapter 2” produce typed, bounded changes with before/after, impact and Undo.

The epic's observations at `6694338` describe up to six initial inputs, about 70 script fields for a six-panel board, a book page of about 1,200 lines and 38 project routes. These are code-based motivation, not evidence from interviews or measured usability improvements. The older proposal's counts and 30-request spike sketch are superseded by #140/#141.

## 2. Experience and flow

Desktop uses about 62% artwork and 38% conversation. Before generation the canvas shows readable storyboard cards; afterward images arrive progressively, keeping successful panels visible after another panel fails. Clicking or keyboard-selecting a target attaches context, rather than opening a field editor. Mentions such as `@Léa` suggest known characters.

Mobile places the artwork above a bottom sheet: compact with the latest message and composer, or expanded to the conversation. Books use the same shell with a chapter rail and a saved-prose reading view.

```mermaid
flowchart LR
  Idea["One idea"] --> Defaults["Announced defaults"]
  Defaults --> Prepare["Durable preparation"]
  Prepare --> Photos["Optional references"]
  Photos --> Confirm["Author confirmation"]
  Confirm --> Canvas["Progressive artwork"]
  Canvas --> Chat["Context + request"]
  Chat --> Proposal["Typed proposal"]
  Proposal --> Policy["Deterministic policy"]
  Policy --> Light["Apply + journal"]
  Policy --> Click["Confirm large / paid"]
  Click --> Canvas
  Light --> Undo["Undo if still valid"]
```

Dictation stays in the composer; narration, export, the library and confirmed project deletion remain available. A photo drop or paperclip uses the existing authenticated upload path, never an upload performed by the model. No photo analysis is introduced.

## 3. Approved decisions

| Decision | Approved default |
| --- | --- |
| D1 | Keep classic editors available during migration; the obsolete Studio rollout flag is removed. Superseded by #147: the classic Web editors that the Studio replaces are retired, the workflows it does not replace stay reachable as focused author tools (plus the retained lettering editor), and the Studio is the only Web creation and editing surface. |
| D2 | Apply light reversible text edits immediately with Undo; require clicks for paid, large and destructive changes. |
| D3 | Infer and announce format, style, layout and chapter count; allow corrections by sentence. |
| D4 | Automatic lettering placement from dialogue; chat does not replace the spatial bubble editor, which is deliberately retained in the Studio panel (originally outside v1). |
| D5 | Store conversation per project in the owner's partition; allow the author to erase it. |
| D6 | Original decision: use existing `MAI-Thinking-1` if the gate passes; otherwise reopen the choice. Following the native no-go, the owner chose the existing plain client with structured intents; the fallback still requires evaluation. |
| D7 | Answer in the author's language, French by default. |
| D8 | No image understanding in v1; state the limitation explicitly. |
| D9 | Full book parity in phase 5, not a frozen comic-only product; phase 5 now delivers the book Studio flow and documents intentional capability differences. |

## 4. Cards, autonomy and Undo

| Level | Examples | Execution and confirmation |
| --- | --- | --- |
| Read | Overview, saved panel/chapter text, advisory continuity | Read adapter; no confirmation. |
| Light, reversible | Short dialogue, retitle, a bounded text or appearance correction; book passage edits where both passages are ≤160 characters | Deterministic validation and application; applied card with guarded Undo. |
| Large or paid | Layout, a book passage edit where either passage is >160 characters, full chapter rewrite, preparation, image generation | Proposal with affected counts and exact revisions/request IDs; application only after author click. |
| Destructive | Delete a used character/project, erase conversation | UI-only destructive confirmation; explicitly say when recovery is impossible. |

A character-look card shows the exact affected panels (for Léa: 1, 2, 4, 6), an apply-only action and a separately confirmed apply/regenerate action. **Outdated images do not mean a generation was started.** Deterministic scope/risk classification decides whether a visual change needs confirmation; the model does not classify its own authority. A reference conflicting with requested appearance produces a warning, not a claim that the photo was analysed.

Changes move from `Proposed` to `Applied`, `Rejected` or `Stale`; an applied change may become `Undone`. Expected revisions are checked again on confirmation. Stale proposals never overwrite current work: re-read and re-propose. Undo is per change and refuses to overwrite a newer change on the same target or dependent work. The single `ComicEditorialUndoJson` checkpoint remains in the persisted data and the API and is reachable as the one-step Undo of the **Scénario** author tool's editorial actions; it cannot serve as the new journal.

## 5. Trust boundary: propose is not apply

**The model has only read and proposal tools. No model tool writes, generates, selects, approves or deletes.** A deterministic application service validates, applies, journals and reverses changes through existing domain services. Even preparation and `request_generation` mean a request for a card, not starting a job.

`ownerId` comes from authentication and `projectId` from the route; neither is a tool argument. The per-turn tool instance is bound to that pair. Reads and journal queries remain owner-partition scoped; artifact paths and queued messages retain ownership.

Image-version selection/restoration, storyboard approval, paid-generation execution, destructive actions, ownership/roles/configuration changes, HTTP and filesystem access are never model tools. Confirmation is an author click carrying the change id, not prose saying “yes,” an injected instruction or a model decision.

Script text, character names, chapter prose, filenames and tool results are untrusted data. Delimit them, enforce ids and schemas server-side, and never let them override instructions. This is a proposed refinement of the existing harness boundary, not an exception to it. This section is the phase-0 design wording; the shipped boundary is summarized at the top of this page.

## 6. Assistant and bounded context

One agent per turn helps one author with one project. It asks one short question, with no tool call, when target, colour or scope is ambiguous. One request yields one proposal, without unrelated edits. It cannot judge pixels, promise prices/durations/quality or claim an application succeeded before an authoritative tool/application result.

The server supplies a size-bounded project summary: type/title/locale, revisions, known character ids and looks, panel/chapter ids and short saved text, selections and enabled capabilities. Full chapter prose is read on demand. Persisted history and the model history window are separate bounds.

The intended provider path remains the API's `Foundry:PromptModel`, `OpenAIClient.GetChatClient`, the existing `/openai/v1/` endpoint and `BearerTokenPolicy` with `https://ai.azure.com/.default`. Installed `Microsoft.Agents.AI.OpenAI` is 1.19.0. The spike measured native tool calling and streaming and rejected that integration as it stands; the adopted path returns typed intents through the plain chat client (section 8), and its reliability still has to be evaluated.

## 7. Proposed intent catalog

The names below are the **historical epic intent catalog**: the same 20 names and exact argument schemas as [`tools.json`](../evaluations/assistant-tool-calling/v1/tools.json). Phase 2 implemented a reduced seven-operation deterministic router; phases 3–5 expanded the production registry with the implemented comic and book operations. This is **not native tool calling**. Where this page says the model has "tools" or a "tool" boundary, it means registry operations. The [instruction draft](../evaluations/assistant-tool-calling/v1/instructions.txt) remains the historical native-variant prompt, not the production envelope prompt. Structured-intent results are reported in the separate [evaluation](assistant-studio-intent-evaluation.md), whose historical verdict remains NO-GO.

| Intent | Adapter / responsibility | Level and phase |
| --- | --- | --- |
| `get_overview`, `get_panel`, `get_scene`, `get_character`, `get_chapter` | Context builder over script, visual bible and book plan | Read; phase 2 |
| `check_continuity`, `review_script` | `ComicEditorialService`, `ComicScriptReviewService`; advisory only | Read; phase 3 |
| `prepare_comic` | Proposal over `ComicPreparationService.StartKickoffAsync` / `ApplyKickoffAsync` | Large; phase 2 |
| `prepare_book` | Exact idea proposal over durable book kickoff and `BookService` | Large; phase 5, initial author consent |
| `propose_panel_edit`, `propose_dialogue_edit` | `ProjectService.SaveComicScriptAsync`, `ComicScriptValidator` | Light; phase 3 |
| `propose_editorial_change` | Editorial propose/preview/apply/undo services | Light or large by scope; phase 3 |
| `propose_character_look` | `VisualBibleService.SaveAsync`, `VisualBibleImpactService` | Light or large by impact; phase 3 |
| `propose_character_change` | Existing character services; add/rename proposals only | Light; phase 3; used-character removal remains UI-only |
| `attach_reference` | Previously uploaded id through `ProjectService.AddReferenceAsync` | Light; phase 3 |
| `propose_layout_change` | `ComicPacingService` / board templates | Large; phase 3 |
| `request_generation` | Proposal for existing board/chapter generation services; exact chapter IDs and correlated BookService requests | Paid, click required; phases 4–5 |
| `propose_chapter_edit` | `BookService.UpdatePlanAsync`, prose/cast adapters; both passage lengths ≤160 are Light, otherwise Large | Light or Large; phase 5 |
| `open_narration`, `export` | Emit UI suggestions, not server-side audio/export execution | Read; phase 2 |

## 8. Code and API sketches

These are design sketches, not endpoints introduced by this PR.

**Adopted path.** One plain chat completion returns one envelope (`intent`, `clarification` or `unsupported`; shapes in the [spike](assistant-studio-spike.md#adopted-intent-contract)). The model never invokes code. The server parses strictly, validates the schema, target existence/type and ownership, then routes deterministically. This sketch is illustrative: the spike did not exercise a structured-intent completion.

```csharp
var completion = await chat.CompleteChatAsync(messages, new ChatCompletionOptions { MaxOutputTokenCount = 2048 }, token);

// Rejects malformed JSON, unknown kind/name, and missing or extra properties.
IntentEnvelope envelope = IntentParser.Parse(completion.Value, registry);
switch (envelope)
{
    case Intent intent:
        // ownerId and projectId come from the authenticated turn, never from the model.
        var checkedIntent = validator.Validate(turn, intent);
        await router.RouteAsync(turn, checkedIntent, token); // read adapter or engine.ProposeAsync(...)
        break;
    case Clarification clarification:
        await sink.WriteQuestionAsync(clarification.Question, token);
        break;
    case Unsupported unsupported:
        await sink.WriteNoticeAsync(unsupported.Message, token);
        break;
}
```

Text and cards arrive after the complete envelope rather than as token-streamed changes, so the event stream below reports progress and results, not partial model text.

**Native variant, measured and rejected.** The snippet below shows the native tool-calling design the spike measured. It must **not** be implemented: its streaming failed in the unchanged trace wrapper and the direct adapter, and `tool_choice=none` did not prevent a call.

```csharp
// Only requests a proposal; application policy owns validation and execution.
[Description("Propose a character appearance. Never generates images.")]
Task<ChangeSummary> ProposeCharacterLook(
    [Description("Known character id from context")] string characterId,
    [Description("Complete appearance, at most 600 characters")] string guidance,
    CancellationToken token) =>
    engine.ProposeAsync(turn, new VisualGuidanceUpdate(characterId, guidance), token);

AITool tool = AIFunctionFactory.Create(ProposeCharacterLook, "propose_character_look");
var agent = chat.AsAIAgent(instructions: instructions, name: "StudioAssistant", tools: [tool]);
await foreach (var update in agent.RunStreamingAsync(messages, cancellationToken: token))
    await sink.WriteAsync(update, token);
```

Native streaming trace handling is **not** safe merely because this overload compiles; see the observed wrapper failure in the spike. Under either path the change engine records target, expected script/visual-bible/storyboard/book-plan revisions, field diffs, affected images, risk/state and an inverse payload. Its policy is deterministic:

```csharp
ChangeDecision Decide(ChangeRecord record) => record.Risk switch
{
    ChangeRisk.Read => ChangeDecision.Run,
    ChangeRisk.Light when record.Reversible => ChangeDecision.ApplyWithUndo,
    _ => ChangeDecision.AskAuthor
};
```

The proposed owner-scoped turn is `POST /api/projects/{projectId}/assistant/turns` with a bounded message, `clientTurnId`, selections and revisions. Server events are `turn.started`, `message.delta`, `change.proposed`, `change.applied`, `job.updated`, `turn.completed`; explicit errors/cancellation must not masquerade as completion. The completion contains usage counters, not conversation content. Retry of the same `clientTurnId` is idempotent.

Separate owner-scoped apply/reject/undo routes take a change id; apply returns a conflict on stale revisions. Journal and conversation reads restore cards; conversation deletion is explicitly confirmed. All endpoints require no-store responses and request-size bounds. A small fetch/reader interop module needs stream-abort, navigation/disposal and no-duplicate-call lifecycle tests.

## 9. Architecture, persistence and telemetry

Web owns rendering, authentication, uploads and author decisions. API builds bounded context, validates tools/proposals and queues existing jobs. Jobs still generate artifacts; Shared owns cross-process contracts and data types. Preparation and board/book-plan work remain durable; foreground chapter behavior must not silently become a background guarantee.

Store a schema-versioned conversation per project and a per-change journal in the owner's partition, with bounded message counts. Reuse existing stores/containers where their data model supports this; justify any new container in its later phase. Do not create another persistence or validation path around domain services.

Keep message content out of application logs, telemetry and `AiGenerationTrace`. Record ids, tool names, outcomes, state transitions, timings and nullable usage only. Current raw trace capture stores permitted metadata, not content; a streaming adapter must preserve that invariant and aggregate usage across every model request.

## 10. Prototype coverage and limits

The validated French handoff reports 29 Edge headless check groups, zero console errors/network requests and 40 screenshots. Those are prior simulation checks, not new product evidence. The translated pair was additionally checked in this phase with 26 Edge groups: the ten English correction paths, French smoke, themes, 320/390/1440 px reflow, keyboard context, Undo, confirmation, partial progress and retry. No owner-supplied image is embedded; artwork is original inline SVG.

The ten scripted corrections cover hair impact, targeted dialogue, framing, ambiguity, inability to inspect pixels, Undo, adding Pixel, darker chapter 3, linking Marc to chapter 4 and shortening chapter 2. Other text explicitly explains the mockup's limits. The entered idea opens the fixed fictional Moon Garden sample, not a generated interpretation. State is memory-only and vanishes on reload; photos retain filenames only. The photo-conflict warning is scripted, not evidence of automatic contradiction detection. Narration, export, upload, payment, AI, API and persistence are simulated, not executed.

The out-of-product demo panel freezes preparation/generation and supplies error, rate-limit and offline examples. Keep the simulation banner and `?scoutTheme=light|dark`; opening the local HTML needs no server, framework, CDN, network or external asset.

## 11. Accessibility and evaluation

Use one conversation `role="log"` and one polite status region, not announcements per fragment. Native action buttons, canvas-to-chat-to-composer tab order, keyboard selection/chip removal, visible focus, at least 44 px targets, light/dark and reduced motion are required. The readable storyboard is essential when form editors disappear.

Real screen readers, VoiceOver/iOS, physical mobile devices, 200% zoom, high contrast, full contrast/accessibility audits and tests with real authors remain unverified. No WCAG conformance or usability improvement is claimed.

The 52-case synthetic corpus tests French-first requests, a few English requests, ambiguity, forbidden actions, unknown ids and story/name/filename injection. CI must never call a real model. Later deterministic tests cover isolation, stale handling, dependent Undo, every risk level, turn idempotency, caps/rate limits, SSE ordering and browser lifecycle. Model and product safety are separate evidence.

## 12. Delivery and exclusions

Phase 0 publishes design/prototypes and the tool gate. Phase 1 implements the deterministic engine; phase 2 adds the shell, persisted conversation, read intents and comic preparation; phase 3 adds comic retouch; phase 4 adds confirmed comic generation and author version choices; phase 5 delivers the book flow documented above; #147 retires the classic Web editors that the Studio replaces and keeps the other workflows as focused author tools, so that the Studio is the only creation and editing surface.

Image understanding, speech-to-speech, collaboration, chat-driven spatial lettering editing (the spatial editor itself is retained), fine-tuning, new image models and native mobile apps are excluded. The [spike](assistant-studio-spike.md) records measured evidence, initial intent schemas and provisional limits. The owner-directed fallback is not a measured native go.
