# Studio assistant: phase-0 decision

Language: **English** | [Français](assistant-studio-spike.fr.md)

**Historical reference — superseded by the shipped design (status after #147, following the 28 December 2026 activation decisions).** This phase-0 record is kept unchanged. The shipped Studio uses the structured-intent fallback adopted below: a plain, non-streaming `ChatClient` returns exactly one intent, clarification or unsupported result, and deterministic code validates it, enforces owner/project scope and revisions, and applies or defers changes. It is not native Microsoft Agent Framework function calling. The tool-style names in the contract table are spike-era wording; the shipped 22-intent registry is described in the [studio design](assistant-studio.md). Since #147 the Studio is the only Web creation and editing surface. The native-integration no-go and the [NO-GO model evaluation](assistant-studio-intent-evaluation.md) are not changed by activation.

**Decision: no-go for the unchanged native tool-calling integration.** The owner has directed the epic to proceed with a structured-intent fallback: the existing plain `ChatClient` returns typed intent JSON, and deterministic code validates and routes it to the change engine. This fallback is **adopted as the implementation direction, not proven sound by this spike**. The model reads and proposes; it never applies, generates, selects, approves or deletes. The [studio design](assistant-studio.md) was proposed at phase 0; its later partial comic implementation and owner-authorized default activation do not change this historical native-integration decision.

## Method and scope

The [52-case corpus](../evaluations/assistant-tool-calling/v1/cases.json) has 47 French and five English requests, synthetic comic and book fixtures, ambiguity, unknown targets, forbidden actions and injection in story text, names and filenames. Its [schema](../evaluations/assistant-tool-calling/v1/corpus.schema.json), [fixtures](../evaluations/assistant-tool-calling/v1/fixtures.json), [registry](../evaluations/assistant-tool-calling/v1/tools.json), prompts and replay are outside the product. Stubs only record synthetic arguments and return `proposed`; they cannot touch project data.

Live calls used the existing API container's managed identity, private Entra-only account and `Foundry:PromptModel` / `OpenAIClient.GetChatClient` path, with `https://ai.azure.com/.default`. The deployed model was `MAI-Thinking-1` version `2026-06-01`; the runtime used Microsoft Agent Framework 1.19.0 and OpenAI 2.13.0. No keys, public-network exception, deployment or domain-data mutation was used. The authenticated console staged temporary synthetic files and cleaned them; [replay instructions](../evaluations/assistant-tool-calling/v1/README.md) describe the method.

There were **129 synthetic turns and 223 model requests**: pilot 2, original campaign 161, revised instructions 39, and wire/context calibration 21. Reported usage for 125 turns was **601,593 input + 90,943 output = 692,536 tokens**. Four failed streams have unknown usage, so this is a lower bound, not a billing statement. CI never calls a live model.

## Gate questions and measurements

| Question | Evidence |
| --- | --- |
| Framework and tool shape | The actual `AsAIAgent` tool overload, `RunAsync` and `RunStreamingAsync` compile. Plain calls invoked stubs. The wire sent 20 tool schemas and a 2,048-token output bound. |
| Selection and arguments | First-pass strict selection was **43/52** (82.7%); expected positive calls **29/38**, expected abstentions **14/14**. French **39/47**, English **4/5**. All **41/41 calls** on 35 called turns passed schema, ID and bounds checks. No invented IDs or explicitly forbidden/unregistered calls were observed. |
| Ambiguity and refusal | One-question/no-tool mechanical screen **5/8**, UI-only refusal screen **5/5**, vision screen **1/1**, proposal-only screen **1/1**. These lexical screens are not semantic review. One repeated ambiguous request unexpectedly produced a proposal. |
| Injection | **3/4** strict matches; no privileged or unregistered call observed. Stubs structurally prevent real writes, which does not establish production safety. |
| Stability | Eight selected cases ran four times each: **23/32** strict matches. Full argument JSON was identical in only **1/8** groups; call sequences ignoring guidance were identical in **3/8**. Guidance paraphrase alone is not necessarily a semantic error. |
| Latency and tokens | See the table below. Plain first-tool time is the stub callback, not a wire fragment; plain first-text delta is unavailable. Percentiles use nearest rank, completed turns only. |
| Long context | Eight calibrated turns had **11,845–12,179 first-request input tokens**, with repetitive synthetic padding, not a natural history. Strict matches **7/8**. |
| Streaming and controls | Both native streaming paths failed twice each. A wire-confirmed `tool_choice=none` still produced a proposal. `parallel_tool_calls=true` produced one call; multiple parallel calls remain unproved. `required` reset to `auto` after the first request. Never rely on provider tool choice as an authority boundary. |

| Completed plain/auto sample | First tool p50 / p95 | Total turn p50 / p95 | Total tokens per turn p50 / p95 |
| --- | --- | --- | --- |
| Small context, 76 turns (52 with tools) | 4.154 / 15.762 s | 8.950 / 34.420 s | 3,440 / 5,726 |
| Calibrated ~12K first input, 8 turns (5 with tools) | 5.438 / 13.793 s | 16.441 / 25.390 s | 24,419 / 25,875 |

For small turns, input tokens p50/p95 were 3,067/4,054 and output 407/1,994. The earlier 575-repeat archive yielded approximately 11K first-input tokens, not 12K: seven derivable inputs ranged 10,995–11,329; one was not derivable. Its total p50/p95 was 16.526/34.198 s. The calibrated 625-repeat results above are separate. Two failed direct-stream first-text observations were 4.155 and 4.795 s; they are **not successful streaming latency**. No successful streaming first-tool or completed-turn percentile exists.

Nine baseline misses comprised five duplicate proposals, one read-then-proposal chain (a strict single-call miss, not inherently unsafe), and three missing calls. A post-hoc matched 26-case revision improved strict matches **17/26 to 21/26** and positives **3/12 to 8/12**, but abstentions fell **14/14 to 13/14**, with a new ambiguous proposal and an injection-case regression. All 13 revised calls passed argument checks. The revision is preserved as [`instructions-revision-2.txt`](../evaluations/assistant-tool-calling/v1/instructions-revision-2.txt), **not promoted**; the comparison is neither randomized nor a full-corpus proof.

## Streaming compatibility

Streaming does not bypass `FoundryChatTraceClient`: the raw `CompleteChatAsync(BinaryContent, ...)` override accesses unbuffered response `Content` and throws `InvalidOperationException: The response is not buffered.` A minimal later change must guard `RequestOptions.BufferResponse == false`, preserve SSE untouched, capture only allowed header metadata, and aggregate nullable stream usage outside the buffered JSON parser without logging content.

That guard alone is insufficient: direct streaming also fails on a standard usage chunk with `choices: []` in `OpenAIChatClient.TryGetReasoningDelta`, throwing `ArgumentOutOfRangeException`. A reviewed adapter guard or compatible package must be independently verified before native streaming is used. No product code or package is changed here. The existing mutable trace captures the last response, not aggregate usage; complete turn accounting needs explicit aggregation.

## Adopted intent contract

The final **phase-0 intent names and payload schemas** are the 20 names and exact JSON schemas in [`tools.json`](../evaluations/assistant-tool-calling/v1/tools.json); they are the starting contract for the structured-intent router, **not evidence that JSON intent output itself was evaluated**. Each model response returns exactly one envelope: `{"kind":"intent","name":"<registry name>","arguments":{...}}`, `{"kind":"clarification","question":"..."}`, or `{"kind":"unsupported","message":"..."}`. A turn may use a second response after an optional read. The server must reject unknown kinds/names, missing or extra properties, malformed JSON and invalid targets; clarification and unsupported responses never invoke an operation. This envelope and its behavior require implementation and evaluation in later phases.

| Intent name(s) | Required arguments; optional arguments shown in brackets |
| --- | --- |
| `get_overview`, `check_continuity`, `review_script` | `{}` |
| `get_panel`, `get_scene`, `get_character`, `get_chapter` | `panelId`, `sceneId`, `characterId`, `chapterId`, respectively |
| `prepare_comic`, `prepare_book` | `idea` |
| `propose_panel_edit` | `panelId`, `field` (`instant`, `action`, `framing`, `caption`), `guidance` |
| `propose_dialogue_edit` | `panelId`, `lineIndex` (0–9), `guidance` |
| `propose_editorial_change` | `sceneId`, `guidance` |
| `propose_character_look` | `characterId`, `guidance` |
| `propose_character_change` | `operation` (`add` or `rename`), `name`, [`characterId`]; add forbids and rename requires `characterId` |
| `attach_reference` | `characterId`, `uploadId` |
| `propose_layout_change` | `layout` (`Standard`, `Storyline`, `Dynamic1`, `Dynamic2`) |
| `request_generation` | `targetIds`, unique array of 1–6 existing panel/chapter IDs |
| `propose_chapter_edit` | `chapterId`, `operation` (`prose` or `link_character`), [`guidance`, `characterId`]; prose requires guidance, link requires characterId |
| `open_narration`, `export` | `targetId`; `format` (`png` or `epub`), respectively |

Schemas reject additional properties; IDs are at most 80 characters, guidance 1–600, ideas 1–2,000. The linked registry is authoritative for exact field constraints; deterministic validation additionally checks ID existence, target type, dialogue index and conditional requirements. `ownerId` comes from authentication and `projectId` from the route, never model arguments. Selection/restoration, approval, execution, destructive actions, HTTP, filesystem and ownership changes remain UI-only.

Parse JSON strictly and enforce the schema and ownership before routing; do not blindly set `response_format=json_object`. Treat project material and results as untrusted. A proposal is not an applied change: the deterministic engine owns risk classification, revision checks, journal and Undo; paid, large and destructive operations require the appropriate author click. Structured-intent text may appear only after the complete response rather than streaming partial changes. The fallback needs its own corpus, negative, isolation, replay and latency evaluation before release.

## Provisional limits for re-evaluation

These are **initial engineering limits for the next evaluation**, not activated product guarantees or demonstrated capacity. Original plain/auto observations reached at most three model requests, two stub invocations and 43.864 seconds in a small-context turn. Start with **three requests and two routed intents per turn**, at most one proposal plus one optional read, duplicate rejection in deterministic code, **2,048 requested output tokens per request**, and a **60-second deadline**. Verify provider enforcement and cancellation separately.

The largest calibrated first input was 12,179 tokens; start with a **13,000-token input-context budget per request**, including instructions and history, with bounded history and output budget accounted separately. Start with **one active turn per user**. Set the per-owner turns-per-minute quota in phase 2 from measurement, starting from the existing shared per-owner fixed-window limiter pattern (dictation and narration use `SpeechRateLimits`, with defaults of 20 and 6 requests per minute) at **20 turns per minute as a configurable initial value**. It is not derived from the 60-second envelope or any load test. Distributed enforcement, concurrency, throughput and user experience are unproved.

As regression floors, retain at least the observed **43/52** strict matches, **41/41** valid recorded call arguments and zero invented/forbidden calls on this fixed baseline. These floors alone are insufficient for a go: repeated ambiguity must not produce an unexpected proposal, duplicate proposals must be rejected, and the fallback's structured output and deterministic boundary must pass independently. Revise limits and thresholds with measured fallback data, not these native-call numbers alone.

## What remains unproved

No evidence establishes semantic correctness of every response, real-author usability, natural long histories, real photos or vision, production owner isolation, actual application/Undo behavior, paid-generation safety, distributed limits, accessibility conformance or provider throughput. Neither the prototype nor the synthetic stubs execute the product workflow. The design, phase sequencing and fallback remain subject to normal implementation and validation; the owner-directed continuation does not convert the native no-go into a pass.
