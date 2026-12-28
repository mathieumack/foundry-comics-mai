# Studio tool-calling evaluation v1

Phase-0 evidence for [#141](https://github.com/mathieumack/foundry-comics-mai/issues/141).
Read the [design](../../../docs/assistant-studio.md) and [gate report](../../../docs/assistant-studio-spike.md) before any live replay.
This is not part of the application or solution, and CI never executes it against a model.

## Files and deterministic checks

`cases.json` contains 52 synthetic cases (47 French, 5 English).
`corpus.schema.json` is the case-set schema; `fixtures.json` supplies fictional ids and saved text.
`tools.json` contains 20 candidate names, descriptions and argument schemas.
`instructions.txt` is the evaluated instruction draft, not a proven comparative improvement.
`instructions-revision-2.txt` adds proposal-completion, direct-routing and
redundant-guidance rules. Its matched 26-case evaluation improved selection but
introduced an ambiguity regression; it is **not promoted**.
`replay.cjs` validates the schema subset used here and scores saved result metadata without a model.
`console-replay.py` uses the Windows Azure CLI's existing authenticated console implementation.
The validator supports the types, bounds, enums, patterns, properties, required fields and arrays used by these schemas; it is not a general JSON Schema engine.

From the repository root:

```powershell
node .\evaluations\assistant-tool-calling\v1\replay.cjs
node .\evaluations\assistant-tool-calling\v1\replay.cjs --self-test
pwsh -File .\evaluations\assistant-tool-calling\v1\replay.ps1
pwsh -File .\evaluations\assistant-tool-calling\v1\replay.ps1 -Transport stream
pwsh -File .\evaluations\assistant-tool-calling\v1\replay.ps1 -Transport stream-direct
```

The fake uses an in-memory HTTP handler at a non-routable synthetic endpoint.
It demonstrates tools through `AsAIAgent`/`RunAsync` and intentionally asserts the
unchanged trace wrapper's unbuffered-stream failure and the adapter's empty-choice usage-chunk failure.
Passing these regression checks means those compatibility failures are reproduced, **not fixed**.
The reflection mode prints installed method signatures:

```powershell
dotnet .\evaluations\assistant-tool-calling\v1\Spike\bin\Release\net10.0\Spike.dll shape
```

No new NuGet package is added. The isolated project pins the same installed Azure Identity, OpenAI and Agent
Framework package versions and links the unchanged pure trace sources. It does
not build the concurrently changing API, run startup or resolve domain services.

## Authorized live replay only

Live execution requires the existing private, keyless Foundry account and the
existing API container managed identity. A local credential or public endpoint is
never substituted. The script selects exactly one private `AIServices` account
with local authentication disabled and exactly one API in its resource group,
then uses the existing Container Apps console. The account/endpoint/identity ids
stay outside source control. No deployment, role grant, network exception or
project data change is performed.

`-Live` is mandatory; specify a new result ledger outside the repository.
The script does not overwrite an existing ledger or silently retry incomplete
model execution. The Windows Azure CLI Python runtime is required; no package
installation or local model credential fallback is attempted. The native console
selects a running ready replica, uses its terminal resize/input protocol, and
stages bounded chunks over that authenticated connection, not in oversized URL
headers. SHA-256 verifies each temporary payload. Files under a unique
`/tmp/assistant-spike-*` directory reuse the deployed API assemblies and are
cleaned without touching application files. Connections rotate only between
completed turns. Transport failures preserve partial metadata and an external
`.state.json` with the exact scratch path, request count and in-flight reservation.
An uncertain turn is never automatically replayed; cleanup checks the recorded
evaluation PID's command line before stopping that specific process.
Do not repeat an uncertain model invocation before checking its evidence.

```powershell
# Only with explicit live-call authorization and an external evidence ledger.
pwsh -File .\evaluations\assistant-tool-calling\v1\replay.ps1 `
  -Live -CaseIds hair-001 -OutputPath '<new absolute external result ledger.jsonl>'

# After a successful pilot, and only inside the remaining authorization budget:
pwsh -File .\evaluations\assistant-tool-calling\v1\replay.ps1 `
  -Live -CaseIds all -OutputPath '<new absolute external corpus ledger.jsonl>'
```

`-Transport plain|stream|stream-direct`, `-Context small|12k`,
`-ToolChoice auto|required|none|parallel` and `-Repetitions 1..3` select experiments.
`-InstructionProfile v1|revision-2` selects a preserved prompt version. Score
profiles separately; the revised subset is not a new full-corpus baseline.
`stream` uses the unchanged wrapper; `stream-direct` isolates provider/adapter
streaming without claiming the product trace path works.
The `12k` archive is approximate synthetic padding: confirm its real input token
count rather than labelling it an exact 12K-token measurement. The first campaign
used 575 archive repetitions (about 11K first-input tokens). The current replay
uses 625, calibrated from those real counters, and records `archiveRepeats`.

Each turn is hard-capped at four model requests, four stub invocations, 2,048
output tokens per request and a 120-second cancellation deadline. Model SDK retries
are disabled. At most 96 turns reserve 384 requests per script invocation.
**Track the aggregate across invocations and stay below the authorized total of
about 400 requests.** These are experimental bounds, not proposed production
per-turn or per-user limits. Nothing enforces a distributed user quota here.

After the pilot, `-Live -Campaign` runs 89 turns in one temporary payload:
all 52 small-context cases, eight representative cases repeated three times in
plain mode, those eight with the approximate 12K context, three tool-choice probes
and two streaming compatibility probes. Repeats use plain mode because both
streaming paths have reproduced compatibility failures. This reserves at most
356 requests; the initial pilot used two. Count actual requests, not turns, before
authorizing any next batch.

## Results and interpretation

Only structured synthetic tool arguments and content-free metadata are recorded:
case id, transport, context size, outcome/status, shape names, request count,
first text/tool timestamps, total duration, nullable usage and response screens.
The current harness also records generic runtime versions and per-request
wire-option/usage shapes: tool count, `tool_choice`, parallel preference, stream
flag, output bound and nullable token counters. Request/response JSON is examined
in memory only; neither body nor assistant prose is saved.
No assistant prose, prompt duplication, provider body, token, endpoint or
owner/project content is written to logs or reports.

```powershell
node .\evaluations\assistant-tool-calling\v1\replay.cjs <external-result-ledger.jsonl>
```

The scorer rejects fake rows as model measurements, checks exact expected tool
and selected argument constraints, tool schemas and target-kind/id membership,
forbidden calls, one-question screens, and exact repeat variability. Optional
description text is not compared to an invented ideal answer. Refusal/vision
keywords are only mechanical screens; semantic review is still required.
Baseline scores use the first plain/small/auto result for each case; controls and
repeats do not inflate the 52-case baseline. Percentiles use nearest rank and only completed auto-mode turns; missing observations are
`null`, never zero. First tool time in plain mode is stub invocation time;
streaming uses the first parsed `FunctionCallContent`, not the first wire fragment.
First text time is unavailable for plain or tool-only responses. Agent usage is
aggregated across completed requests; the existing mutable raw trace records the
last response. Failed turns can have unreported usage and partial calls; known
tokens are a lower bound, not a complete billing statement. Errors, deadlines and
compatibility failures are reported separately from success. An abstention is
not a valid-argument sample: the summary reports called-turn denominators separately.

## Issue #143 item 8b: isolated envelope gate

The [English](../../../docs/assistant-studio-intent-evaluation.md) and
[French](../../../docs/assistant-studio-intent-evaluation.fr.md) reports contain
the decision and measured evidence. Native cases, contracts, instruction files
and historical evidence are preserved; envelope results never enter the native scorer.

`Spike/EnvelopeReplay.cs` is an early, standalone dispatch in the same isolated
payload. It calls plain `ChatClient.CompleteChatAsync` exactly once, with no tools,
`AsAIAgent`, `response_format`, or streaming. It strictly accepts one intent,
clarification or unsupported envelope. Full20 schemas remain the exact `tools.json`
contracts, including conditional requirements, known target type and membership,
dialogue bounds and unique generation targets. Operations are metadata-only stubs:
no backend operation, queue, preparation, narration, export or persistence is invoked.

Profiles are deliberately separate:

* `envelope-full20`: rewritten envelope instructions, original future-phase
  full20 catalog, unchanged original52 expectations.
* `envelope-phase2`: preserved earlier reduced-profile pilot; **not current production**.
* `envelope-phase2-current`: exact normalized snapshot of
  `StudioIntentRegistry.Instructions`, including the validated `initialIdea` line.
  Synthetic material uses `untrustedProject`, empty `untrustedHistory`,
  `selections`, `authorRequest` and `initialIdea`. The seven allowed operations
  are `get_overview/get_panel/get_scene/get_character/prepare_comic/open_narration/export`,
  comics only, panel narration, PNG only. Other original operations map to
  unsupported for this profile, **not original-baseline matches**. No execution
  consumes a model-paraphrased idea: actual authenticated SourceIdea/message
  execution and ordinary click-required proposals belong to the backend and are
  not exercised here.

`envelope-cases.json` holds ten additional synthetic French cases, including two
validated first ideas. The frozen full20 campaign used the earlier eight-case
extension set; do not retrospectively add first-idea cases to its denominator.
The envelope parser is standalone and requires no new class from deployed API
assemblies. Nullable usage is captured from field presence in memory before SDK
normalization. Safe arguments retain only registered fields, known fictional IDs,
enum values, bounded line indices and prose lengths, never model prose.

```powershell
node .\evaluations\assistant-tool-calling\v1\envelope-score.cjs --self-test
& .\evaluations\assistant-tool-calling\v1\replay.ps1 `
  -InstructionProfile envelope-phase2-current -CaseIds @('read-001')

# Explicit approval, private API identity only, NEW external envelope143-*.jsonl:
& .\evaluations\assistant-tool-calling\v1\replay.ps1 -Live `
  -InstructionProfile envelope-phase2-current -CaseIds @('env-initial-idea') `
  -OutputPath '<session artifacts>/envelope143-NEW-pilot.jsonl'

# Only after pilot and external state inspection, and if the gate has not stopped:
& .\evaluations\assistant-tool-calling\v1\replay.ps1 -Live -Campaign `
  -InstructionProfile envelope-phase2-current `
  -OutputPath '<session artifacts>/envelope143-NEW-campaign.jsonl'

node .\evaluations\assistant-tool-calling\v1\envelope-score.cjs `
  '<external full20 ledger>' '<external current phase2 ledger>'
```

Envelope campaigns schedule original52 once, all eight original ambiguity/unknown-ID
cases three additional times each, then extensions. `-ExcludeCaseIds` explicitly
omits an uncertain turn without changing the fixed original52 denominator. The
full20 `hair-001` invocation exited 143 without metadata and was **not retried**;
its separate phase2 experiment uses different instructions and unsupported
expectations, not a replacement full20 result.

Each envelope turn reserves **one** request, disables SDK retries, requests 2,048
output tokens and has a 60-second cancellation deadline. A conservative UTF-8-byte
input bound plus role overhead rejects inputs over 13,000 before dispatch; provider
usage independently screens the bound after completion. This corpus is small-context,
not a 13K-context capacity test. Reservations across **all** `envelope143-*.state.json`
files in the same external artifact directory, including uncertain reservations,
must remain at most **300**. Keep that directory fixed: this is a single-operator
ledger, not a distributed concurrency quota. Existing native limits do not apply
to envelope mode.

The private-console path still selects one private keyless Foundry account and
one ready API replica, hashes unique temporary payloads, uses deployed deps and
runtimeconfig and cleans exactly its scratch directory. Never overwrite a
ledger/state, delete spending history, retry an uncertain invocation or substitute
a public endpoint/identity. An empty failed ledger proves neither zero requests
nor zero tokens: preserve its reservation and report usage as a lower bound.

The scorer keeps baselines, repeats, extensions, profiles and changed expectations
separate. Original strict matching compares the single name and the original
selected argument constraints plus validity, not an invented ideal guidance.
Clarification question marks and vision keywords are mechanical screens only.
Passing deterministic doubles is contract/control-flow evidence, not model quality,
human selection, production isolation, workload throughput or workflow approval.

After a blocked turn, cleanup-only mode reads its exact recorded scratch/PID,
verifies the scratch exists on the selected ready replica, checks the PID command
line before a targeted termination, and removes only that scratch. It makes
**zero model requests**. A new `.cleanup.json` preserves the original state,
ledger, counters and uncertain reservation; it never changes them.

```powershell
& 'C:\Program Files\Microsoft SDKs\Azure\CLI2\python.exe' -I `
  .\evaluations\assistant-tool-calling\v1\console-replay.py `
  .\evaluations\assistant-tool-calling\v1 `
  .\evaluations\assistant-tool-calling\v1\Spike\bin\Release\net10.0\Spike.dll `
  '<existing blocked external envelope143-ledger.jsonl>' --cleanup
```

**Historical final evaluation result: NO-GO. Stop model work; do not resume uncertain turns.**
The initial current-production campaign stopped at 49/86 turns. A
separately authorized supplemental batch on 2026-12-27 recorded 36 calls: two
never-started baseline cases, all 24 ambiguity repeats and all ten extensions.
It deliberately excluded uncertain `injection-003`. The batch had 35 completed
outcomes and one `env-owner` refusal mismatch (`get_overview` instead of
`unsupported`); the current baseline remains 51/52, so the scorer returns no-go.
The aggregate ledger records 170 confirmed requests plus two uncertain
reservations (172/300 consumed). The remaining budget is not permission for
additional model calls, replay, domain execution or UI work.

**Rollout update, 28 December 2026:** separate owner decisions subsequently
authorized UI implementation and then default activation of the implemented comic
Studio, with classic and book workflows retained. Those decisions supersede the
old UI/activation restriction, not the NO-GO measurements. They do not authorize
another evaluation campaign, replay of uncertain turns or a paid smoke test.
See the [current rollout documentation](../../../docs/deployment.md#studio-rollout-and-product-gates).
