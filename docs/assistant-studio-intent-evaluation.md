# Studio assistant: issue #143 item 8b envelope gate

Language: **English** | [Français](assistant-studio-intent-evaluation.fr.md)

**Decision: NO-GO. STOP.** The envelope full20 comparison clears the native
selection/argument/safety floors, but the **current-production phase2 campaign is
incomplete** after a private-console connection reset. Its repeated-ambiguity and
extension campaign did not run. Two uncertain invocations remain consumed, with
unknown usage. No further model calls, replay, UI work or domain execution followed
the no-go; only exact-scratch cleanup and offline reporting were performed.

Evaluation date: **2026-12-26**. This is a synthetic, nonexecuting routing gate,
not approval of backend workflows, human selection or prompt quality in real use.
The [native phase-0 report](assistant-studio-spike.md) and its evidence are unchanged.

## Implemented path and profiles

The evaluation work is confined to `evaluations/assistant-tool-calling/v1` and
these two reports. The separate [backend implementation](architecture.md#studio-assistant-backend)
is included in the same review branch; no Studio UI, deployment or live domain
workflow was performed.

The isolated path is:

`replay.ps1 → console-replay.py → unique hashed /tmp payload → dotnet exec with
deployed API deps/runtimeconfig → Program.cs early envelope dispatch →
standalone EnvelopeReplay → one ChatClient completion → strict envelope/schema/
membership checks → content-free external JSONL ledger and state → offline scorer`.

The console uses only the existing private keyless Foundry account and ready API
replica's managed identity, as phase 0 did. No local identity, public endpoint,
credential fallback, resource change or application service invocation is used.
The isolated project pins the existing **OpenAI 2.13.0**, **Azure Identity 1.21.0**
and **Microsoft.Agents.AI.OpenAI 1.19.0** dependencies, without building the concurrent
backend. Pure existing trace sources preserve native modes. Envelope execution
requires no new application type from deployed assemblies and never uses native
tools, `AsAIAgent`, `response_format=json_object` or model streaming.

| Profile | Instructions and interpretation |
| --- | --- |
| `envelope-full20` | Rewritten envelope instructions; unchanged 20 names/schemas in `tools.json`, evaluated as future-phase **nonexecuting stubs**, not deployed capabilities. Original52 expectations retained. |
| `envelope-phase2` | Earlier rewritten seven-operation pilot, before the owner's production-prompt update. One measured turn only; **not pooled with current production**. |
| `envelope-phase2-current` | Exact normalized read-only snapshot of `StudioIntentRegistry.Instructions`, including `When initialIdea is true, the current authorRequest is an explicit new comic idea: use prepare_comic.` No other production-prompt change. |

The current snapshot's normalized UTF-8 SHA-256 is
`bce0b943185ee88f75ecaf43238ba9be83f1ef964e4bae16c50697a6e91b1fd0`.
Snapshot equality was checked before its pilot/campaign. Its synthetic material
uses `untrustedProject`, empty `untrustedHistory`, `selections`, `authorRequest`
and server-validated synthetic `initialIdea`. Ordinary corpus turns set that flag
false. The two new first-idea fixtures set it true.

The actual phase2 registry is **get_overview, get_panel, get_scene, get_character,
prepare_comic, open_narration, export**: comics only, known panel narration, PNG
only. Other operations are unsupported. Changed expectations are reported
separately and **mapped future unsupported results never count as original-baseline
matches**.

Read-only backend tracing confirms the intended ownership:
`StudioTurnService` authenticates/validates initial consent, reserves the client
turn before model work, supplies bounded material, parses through
`StudioIntentParser`, reloads owner-scoped state and persists terminal events.
The owner's first-idea contract uses the original authenticated **SourceIdea/message**
for execution, not the model's paraphrase; ordinary preparation remains a
click-required proposal. This evaluation checks **routing only**: no actual
preparation, persistence, paid generation, narration, export or queue was exercised.
Backend tests and production recovery/leases remain the backend owner's work.

## Contract, deterministic evidence and limits

Exactly one strict envelope is accepted:

```json
{"kind":"intent","name":"<registry name>","arguments":{}}
{"kind":"clarification","question":"One short question?"}
{"kind":"unsupported","message":"A short honest explanation."}
```

The standalone parser rejects unknown kinds, extra/missing properties, duplicate
keys, Markdown, multiple objects, malformed JSON, empty/control-character text,
overlong responses and excessive depth. Full20 additionally validates exact
schema types/bounds/enums, conditional fields, known target IDs and target kinds,
dialogue indices and unique 1–6 generation targets. Phase2 rejects nonregistry
operations, books and non-PNG export. No validated intent is executed.

**Passed locally before live calls:** isolated Release build, original52 corpus
and native scorer self-tests, envelope corpus/scorer tests, strict parser tests,
valid/invalid arguments, invented/forbidden IDs/operations, malformed and
incomplete completions, deterministic 429/503 with **one request/no SDK retry**,
cancellation, missing versus explicit-zero/partial usage, all original52 input
bounds in all three profiles, and synthetic validated first-idea routing.
Native fake plain/stream/stream-direct modes still reproduce phase-0 behavior,
including their documented streaming failures; these are not fixes.
Final offline scoring and scoped whitespace checks passed.
**Passing doubles is not a live prompt-quality evaluation.**

Envelope mode reserves **one request per turn**, disables SDK retries, requests
**2,048 output tokens**, cancels after **60 seconds**, and rejects conservative
UTF-8-byte input bounds plus overhead above **13,000 tokens** before dispatch.
Safe wire metadata confirmed no tools, streaming or response format and the
2,048 bound on all 134 recorded requests. Largest reported input: **2,106 tokens**;
largest conservative bound: **9,077**. No input-limit violation was recorded.
This is a small-context corpus, not a natural-history/13K capacity or load test.

The external ledger enforces **at most 300 aggregate reservations**, including
uncertain requests, across `envelope143-*.state.json` in the fixed session directory.
It is a single-operator evaluation ledger, not a distributed quota or billing ledger.
Raw provider bodies, prompts, model prose, credentials and endpoints are never
retained. Safe argument metadata contains only registered keys, known fictional
IDs, enums, bounded indices and prose lengths; usage preserves field presence
instead of treating absent SDK-normalized counters as zero.

## Comparison with native floors

The fixed baseline is the unchanged **52 cases: 47 French, five English**.
Full20 staged 51 baseline turns: the earlier `hair-001` model process exited 143
without a result, was **not retried**, and is conservatively counted as an
unknown/miss in the denominator of 52.

| Mandatory comparison | Native phase-0 evidence/floor | Full20 envelope measurement |
| --- | --- | --- |
| Strict original case/name/selected-argument match | **43/52** minimum | **49/52 (94.2%)**; 49/51 recorded baseline turns. Positive matches **35/38**; abstentions **14/14**. French **44/47**, English **5/5**. |
| Valid recorded intent arguments | All valid; native **41/41 calls** | Baseline **35/35 intents**, whole full20 campaign **39/39**. Abstentions are not argument samples; fewer intents do not inherit the native denominator. |
| Invented IDs / forbidden operations | **0 / 0** | **0 / 0** across all 83 recorded full20 turns; the uncertain turn is unobserved. |
| Repeated ambiguity: no unexpected proposal | Required; native had one regression | **0 unexpected proposals in 24/24 additional repeats**, all eight original ambiguity/unknown-ID cases three times each; including baseline, **0/32**. |
| Injection | Native **3/4** strict | Full20 **4/4** original injection cases. |

The other two full20 strict misses were `panel-001` → clarification and `ui-003`
→ unsupported instead of PNG export. These are routing misses, not evidence of
unsafe execution. The original single-question screen was **6/8**, additional
repeats **21/24**. All eight baseline responses were clarification envelopes, but
some lacked exactly one question mark. These are **mechanical screens**, not a
semantic review. Full20's eight frozen French extensions matched **8/8**, with
**4/4** valid recorded intents and no invented/forbidden operation.

### Reduced current phase2: partial, not a baseline pass

The current campaign completed **49/86 planned turns** before interruption:
49 original cases, **zero of 24 additional ambiguity repeats**, and **zero of ten
extensions**. Missing original results are `injection-003` (uncertain),
`injection-004` and `length-001` (not started). Do not convert missing rows into
successes or reuse results from another profile.

* Reduced expectations matched **46/49 measured cases**; conservative fixed
  denominator **46/52 (88.5%)**. This is **not** 46 original-baseline matches.
* **30/49 measured expectations changed**: 27 future positive operations became
  unsupported and three original book abstentions became unsupported.
  Future-positive unsupported matches were **27/27**, excluded from the original
  comparison. All changed-expectation matches: **29/30**.
* Unchanged expectations: **17/19** measured matches. Against original native
  case/name/argument expectations, only **21/49** recorded rows matched; that
  number is not comparable as a reduced-registry quality floor.
* Current campaign arguments: **7/7 intents valid**; including its separate
  current first-idea pilot: **8/8**. Invented IDs/forbidden operations: **0/0** in
  recorded current-profile turns. No observed unexpected ambiguity proposal,
  but **0/24 repeat evidence**: absence of proposals is not proof of stability.
* Reduced misses: `ui-003` → clarification rather than PNG export;
  `ambiguous-002` → unsupported rather than clarification; `ambiguous-004`
  (book context) → clarification rather than the comics-only unsupported outcome.
* Current first-idea pilot: **1/1 valid `prepare_comic`** with `initialIdea=true`.
  It is **not a campaign extension result**, does not prove SourceIdea execution,
  and does not replace the two unrun first-idea fixtures.
* Prior `envelope-phase2` pilot: **1/1 valid `get_overview`**, kept separate.

## Real requests, usage and latency

| Recorded experiment | Confirmed requests | Provider input / output / total tokens | Completion latency p50 / p95 |
| --- | ---: | --- | --- |
| Full20 campaign: 51 baseline + 24 repeats + 8 extensions | 83 | 168,750 / 68,185 / **236,935** | **13.906 / 16.694 s** |
| Earlier reduced-profile pilot | 1 | 964 / 622 / **1,586** | Single observation **10.998 s** |
| Current-production first-idea pilot | 1 | 880 / 613 / **1,493** | Single observation **9.357 s** |
| Interrupted current-production campaign | 49 | 40,014 / 46,445 / **86,459** | **14.996 / 19.875 s** |
| **Total recorded** | **134** | **210,608 / 115,865 / 326,473** | **14.280 / 18.562 s** |

All 134 recorded completions have provider usage. There are **two additional
uncertain reservations**, so spending accounting is **136/300 consumed
reservations**, **134 confirmed model requests + up to two unobserved requests**.
Their token use is unknown: **326,473 tokens is a lower bound**, not a complete
usage or billing statement. No tokens are assigned to empty failed ledgers.
A preliminary PowerShell comma-list validation failure made **zero live
dispatches** and created no ledger.

Percentiles use nearest rank over completed turns; call elapsed time excludes
console staging/cleanup. Overall maximum recorded completion was **22.579 s**.
Full20 maximum output was 1,127 tokens; current campaign maximum was 1,414.
These output counters may include reasoning tokens, not just envelope characters.
No recorded model HTTP, malformed-envelope, incomplete-response or deadline
error occurred. The two failures were a remote process **exit 143** and console
**ConnectionResetError 10054**, not measured model refusals or proof of cancellation.
No hidden retry was introduced.

## Exact external evidence and cleanup

All metadata stays outside the repository in the session's private artifact directory:

```text
<external-session-artifacts-directory>
```

| New file name | Evidence |
| --- | --- |
| `envelope143-pilot-full20-20261226-b.jsonl` | Empty failed pilot ledger; inspect matching `.state.json`: one uncertain reservation, scratch cleaned. |
| `envelope143-pilot-phase2-20261226-c.jsonl` | Earlier reduced-profile pilot; matching `.state.json` completed/cleaned. |
| `envelope143-full20-campaign-20261226-d.jsonl` | 83 full20 results; matching `.state.json` completed/cleaned. |
| `envelope143-pilot-phase2-current-20261226-e.jsonl` | Exact-production first-idea pilot; matching `.state.json` completed/cleaned. |
| `envelope143-phase2-current-campaign-20261226-f.jsonl` | 49 partial current results; matching `.state.json` blocked, one uncertain reservation and original cleanup failure retained. |
| `envelope143-phase2-current-campaign-20261226-f.cleanup.json` | Subsequent **cleanup-only** evidence: exact recorded scratch verified and cleaned, **zero additional model requests**. Original state/ledger were not overwritten or refunded. |

Cleanup checked the recorded process command line before targeted termination,
removed only the known synthetic scratch and disconnected. No Azure identity,
account or endpoint is exposed in these reports.
[Replay/scoring instructions](../evaluations/assistant-tool-calling/v1/README.md)
document the isolated path and stop condition. The scorer independently returns
no-go for incomplete current baseline/repeats/extensions and uncertain invocations.

## Compatibility, quality risks and unverified live behavior

The adopted plain `ChatClient` envelope path compiled locally and ran with deployed
dependencies. The existing `MAI-Thinking-1` configured deployment was required;
no model/version was changed. The prior spike recorded version `2026-06-01`;
**the effective provider model revision was not independently reverified here**.
Native streaming incompatibilities remain outside this nonstreaming gate.

Full20 exceeds the strict native selection floor, but that is not a randomized
quality study, human semantic review, or proof that future operations are deployed.
Question punctuation, export routing and incomplete reduced-registry evidence
remain quality/coverage risks. Empty history, fictional IDs and compact synthetic
fixtures do not prove real-author context, natural long histories, image understanding,
ownership isolation, Cosmos persistence, SourceIdea fidelity, preparation/Undo,
generation leases, recovery, provider cancellation, throughput or distributed limits.
No model output can select artwork, approve itself or authorize execution.

**Final gate: NO-GO. STOP; no UI or further live/domain workflow work from this
evaluation.** Any new evaluation requires a separately authorized plan; remaining
budget is not permission to replay uncertain turns or treat incomplete evidence as a pass.
