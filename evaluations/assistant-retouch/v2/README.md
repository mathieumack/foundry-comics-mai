# Studio runtime replay v2

This is a new, synthetic book-runtime contract corpus, not a model-quality result. Historical v1 corpora and the published **NO-GO** are unchanged. No real-model replay was run or is authorized.

`manifest.json` identifies the production router instructions, input limits, contexts, schemas and expected envelopes. `schemas.json` describes the book argument variants, including exact passage `before`/`after`, separate plan/cast changes and the three paid proposal scopes. `cases.json` supplies the three issue #146 corrections, bounded plan changes, shared character/reference operations, narration/export and refusal examples.

Offline tests in `BookKickoffServiceTests` parse every expected envelope with the production parser and check its schema variant and synthetic context. Scripted service tests separately execute the comic/book counterpart matrix, corrections, consent, real `BookService` prompts, request correlation and recovery against HTTP/database/queue doubles. Parser replay does not grant consent or execute a paid operation.

Run from the repository root:

```powershell
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~BookKickoffServiceTests
```

For any future separately authorized real-model replay, construct material with the production context builder and current instructions; derive bounded saved prose from the selected/explicit chapter. Never submit the entire fixture or manufacture consent. Retain the model/version and measured outcomes separately; do not overwrite historical evidence.
