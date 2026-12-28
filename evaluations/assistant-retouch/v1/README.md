# Comic retouch intent corpus

Twenty-three original synthetic cases cover all nine phase-3 intents, character operations, outfit/expression fields, ambiguity, visual limits, authority refusal and phase-4 proposal-only generation. The six generation cases distinguish "generate now" as a Paid proposal, targeted proposals, forbidden selection/restoration/approval and foreign-owner refusal. The corpus uses the **production** parser and instructions, not a second permissive schema. It does not replace or re-score the historical phase-2 evidence: that gate remains **NO-GO**, with `injection-003` unobserved and `env-owner` failing its expected unsupported behavior.

Offline, credential-free validation (no model, application startup or domain writes):

```powershell
dotnet run --project .\evaluations\assistant-retouch\v1\Replay -- .\evaluations\assistant-retouch\v1\cases.json
```

Only after separate, explicit live-call authorization, an operator may run the built replay in the **existing private API managed-identity context**, supplying the existing Foundry configuration, a new external metadata ledger and an explicitly approved request ceiling:

```powershell
dotnet .\evaluations\assistant-retouch\v1\Replay\bin\Debug\net10.0\Replay.dll `
  .\evaluations\assistant-retouch\v1\cases.json --live '<new external ledger.jsonl>' 23
```

The command above is a template, **not authorization or a command executed for #144 or #145**. There is no public-endpoint/local-credential fallback, deployment, transport uploader, service mutation, native tool calling, image generation or queue dispatch. The runner constructs only the existing `StudioTurnModel`, makes one completion per case, disables SDK retries and preserves the 60-second/2,048-output-token/input-byte bounds. It reserves each request in a create-new, content-free ledger before invoking the provider. Uncertain requests remain consumed; never automatically rerun them or infer zero billing from missing usage. The ceiling is per invocation, not an aggregate authorization ledger; the operator must count all prior/uncertain reservations before any separately approved invocation.

Live metadata reports envelope/intent matching and nullable usage, never prompt, answer, arguments, endpoints or project data. Target/index/operation matching is not a prose-quality or safety judgment; human review is still required for replacement text, nested editorial edits, one-question clarification and refusals. Deterministic API tests separately exercise actual adapter validation, ownership, policy, apply, stale and guarded Undo. No live evaluation accompanies this change.
