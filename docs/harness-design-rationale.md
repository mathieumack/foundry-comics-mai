# Creative harness design rationale

Language: **English** | [Français](harness-design-rationale.fr.md)

This page explains the engineering approach implemented in this repository, its motivation, and its trade-offs. It is not a production case study or evidence of measured quality/cost improvements. For exact contracts and limits, use the [creative harness guide](creative-harness.md).

## The motivating question

Generating an illustration is easy to demonstrate. Deciding whether that illustration belongs in a story, may replace a previous version, and is safe to retry after an interruption is an application problem.

A model call answers: "What can I produce from this prompt?"

A harness must also answer:

- Which version of the story, characters and references did this request use?
- Was another worker already executing it?
- How many calls may recovery still make?
- What should survive a failure?
- Who decides whether the new image replaces accepted artwork?
- Does success mean a valid file, a complete board, or a human-approved creative result?

Those questions explain why adding more agents is not, by itself, the next engineering step.

## Start with the system that actually exists

MAI Comic Studio already used .NET, Blazor, Agent Framework chat agents, Azure queues/jobs, owner-partitioned Cosmos DB and private Blob Storage. It already had frozen comic inputs, per-request traces, bounded image retries, saved panel versions and explicit selection.

The evolution was not "replace model calls with a new orchestration framework." It was "make existing control decisions explicit, persisted, bounded and inspectable."

This matters architecturally: the harness builds on reliability already present in the application. Persistence, authorization and retries are not new simply because we group them under a new name.

## Three concerns, not a crowd of agents

**Creative work** proposes content: a story scaffold, prose, a rewritten visual prompt, an illustration.

**Execution control** determines what may run: accepted input versions, ownership, leases, deadlines, call reservations and recovery limits.

**Quality and acceptance** determines what can be used: structural validity, output completeness and a human's selection. Future model-based criticism belongs here as evidence, not authority.

The same model may help perform several creative tasks. Conversely, many important harness decisions should require no model at all. Recomposition from selected images is a good example: asking an LLM to perform that decision would make a deterministic operation slower, harder to reproduce and more expensive.

## The incremental engineering path

The first decision was to preserve a working vertical slice. The Web application still owns the authoring experience (since #147, the conversational Studio); the API still authenticates and validates; workers still perform queued expensive operations.

The second was to reuse frozen inputs. A reference image replaced in the project library must not silently change a run that was already accepted. Snapshot identity, retained reference hashes and prompt/layout versions make that boundary inspectable.

The third was to add a small, reusable execution policy rather than an abstract platform. A persisted record tracks a board, a targeted candidate or a composition command. It separates running, suspended, awaiting review, accepted, completed and intervention states.

The fourth was to count permission before spending it. Each application model invocation first reserves a unit in the same persisted aggregate. If the process disappears, recovery does not reset that counter. This is intentionally conservative: a reservation can survive even if the request never left the process.

The fifth was to keep creative context bounded. A panel gets the accepted story context and its selected identities/references, not the entire project's changing conversation history. Oversized or inconsistent input is rejected rather than silently summarized into a different creative instruction.

The sixth was to distinguish a candidate from accepted work. Producing a new image does not give the generator authority to replace the selected illustration. An explicit human selection triggers model-free recomposition.

Finally, the owner-scoped API exposes the controls. An operator can inspect call reservations and execution attempts through the generation detail response without mistaking them for token usage, quality scores, or an invoice. The Web disclosure that once displayed them in the classic UI was retired in #147; the Studio's read-only **Détails et traces IA** author tool now shows a collapsed summary of them for the selected board, and the generation detail response remains the complete source.

Integration with the current application preserves the existing E05 run-wide budget as an additional authority: an operation ledger cannot reset a run's spending, retries or deadline. The E06/E07 typed comic scripts and explicit creator proposals remain separate from immutable image inputs (since #147 the script editor is reachable only inside the Studio's **Scénario** author tool, which keeps structured editing, proposals and advisory review available; the Studio also works on saved scripts through its bounded intents and deterministic change engine). E08 adds optional advisory review in a separate context; accepting advice records a human decision, not approval of the script or authority to generate images. SkiaSharp remains the deterministic rendering boundary, and structured operational telemetry stays separate from private creative content.

## A concrete interruption story

Consider a six-panel board whose third panel needs a revised image.

The author submits one revised prompt. The system freezes a candidate, while the six currently selected illustrations and the old composed board remain unchanged. The worker claims the command, reserves a model invocation, generates the third illustration and saves it to that command's immutable private artifact path.

Now imagine the process stops after the image upload but before the result checkpoint.

On redelivery after lease expiry, recovery can find and decode that exact command artifact. While execution attempts remain, it can record the candidate without issuing another illustration call. The candidate then waits for explicit selection. Selecting it recomposes the board from saved images; the five other illustrations are not regenerated.

That scenario is covered by deterministic worker tests. It is not a claim about a production incident.

There is a second, harder interruption window: the provider accepted the request, but the application never saved a usable image. The harness cannot honestly know whether that request was billed. Recovery may need another request, and the original reservation remains consumed. The implementation therefore limits retries instead of promising exactly-once billing.

Initial full-board uploads have a narrower recovery guarantee than targeted commands: committed panels are reusable, but an uploaded image whose checkpoint was lost can be requested again. Explaining that asymmetry is more useful than calling the whole system "durable" without qualification.

## Why these choices go beyond LLM calls

The value is not a new prompt. It is a clearer contract around creative uncertainty:

| Raw-call concern | Harness decision |
| --- | --- |
| "Try again." | Recover the accepted execution, retain counters, reuse committed artifacts, and stop at a ceiling. |
| "Use the character reference." | Freeze selected reference bytes and verify their content version and owner scope. |
| "The image succeeded." | Distinguish decodable output, board completeness and explicit human selection. |
| "Improve this scene." | Generate one candidate without overwriting siblings or selected artwork. |
| "How much did it cost?" | Report only available provider usage; keep conservative call limits distinct from billing. |
| "Add an evaluator agent." | First define a rubric, collect independent evidence and calibrate findings against humans. |

This turns a probabilistic creative component into something an application can operate more deliberately. It does not make the component deterministic.

## Engineering trade-offs

The implementation adds persistence writes before model dispatch. That is deliberate coordination overhead, not a demonstrated latency optimization.

Conservative reservations can exhaust a limit even when some requests never reached the provider. That is the price of not resetting uncertain spending during recovery.

Human selection adds an intentional step. It prevents a technically valid but creatively unsuitable candidate from replacing selected work automatically.

Persisting state does not create a transaction with the provider or queue. An outbox and richer intervention commands remain future work.

The existing renderer composes panel geometry and titles, not editable speech balloons. Therefore the current application cannot promise dialogue-only correction without new illustration calls. A proper next step is a separate dialogue/layout artifact, not a marketing claim.

The existing project character data is not yet a full visual bible with locked attributes. The six proposed creative roles are a useful responsibility model, not six already-deployed autonomous agents.

## Claims supported today, and claims to avoid

The code and tests support bounded per-execution recovery, persisted invocation reservations, frozen task inputs, targeted candidates, explicit selection and model-free recomposition.

They do not support claims of improved narrative quality, perfect character consistency, monetary savings, calibrated automatic evaluation, exactly-once model billing, complete end-to-end automation or production readiness. The repository's fixed 20-brief evaluation pack still needs approved live outputs and independent human ratings.

The governing principle is:

> A creative AI harness is not primarily about making the model do more. It is about making the surrounding system explicit about what the model is allowed to change, what it must preserve, and when a human must decide.

The next iterations should earn stronger guarantees one tested vertical slice at a time: real versioned bibles, explicit dependencies from the already-delivered typed scripts to accepted board inputs, independent text composition, book-stage adoption, dispatch recovery, then calibrated and explicitly authorized quality correction. Optional advisory review already exists; calibrated autonomous repair does not.
