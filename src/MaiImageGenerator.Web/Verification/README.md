# Studio retouch UI verification

Language: **English** | [Français](README.fr.md)

The Studio reads the persisted change journal (up to 64 newest-first records), including differences, impact and all five states. The Web never auto-applies: a server-returned Applied light change offers Undo; Proposed changes require Apply or Reject. Large/destructive proposals require an explicit button. “Apply and regenerate” applies the saved change and only prepares a separate paid confirmation: it generates nothing by itself. Artwork badges are conservative warnings from Applied changes or a differing saved script/artwork revision, not an image analysis.

Badges require a saved panel image. Historical script impacts do not follow artwork whose source script revision is current; recorded `expected.script` helps distinguish earlier changes from the displayed source. For other changes, a board predating the proposal can be marked for review, but a later board timestamp alone cannot prove the edit was incorporated (proposal time is not application time). Missing provenance remains explicitly uncertain. Paid proposals also display the explicit author-confirmation sentence.

The paperclip uploads through the existing authenticated reference client. Only the opaque `uploadId`, not file metadata/bytes, joins the turn request. A suggested association uses exactly one selected character and still requires Send. Draft text and the attachment survive failures; confirmed terminal success clears the matching sent draft/attachment. Clarification quick replies only prepare composer/context; they do not send. The photo limitation remains visible.

Review events read saved advice. Only **Lancer une revue du scénario (appel payant)** calls the existing review-creation API for the displayed revision; accepting/rejecting findings does not edit or approve the script. Continuity displays saved warnings and missing/stale-data limits. The Studio is the only creation and editing entry for comics and books (old `/new`, `/projects/{id}` and board links redirect to it). Workflows the conversation does not replace stay reachable through focused **Author tools** under the assistant (script, storyboard, continuity, visual bible, free board, book plan, read-only AI traces); the spatial lettering editor remains a contextual panel action.

## Deterministic checks (no Azure or models)

```powershell
dotnet build .\src\MaiImageGenerator.Web\MaiImageGenerator.Web.csproj
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter "FullyQualifiedName~StudioRenderingTests|FullyQualifiedName~StudioRetouchRenderingTests"
node --test .\src\MaiImageGenerator.Web\Verification\assistant-stream.lifecycle.test.cjs
```

`StudioRetouchRenderingTests.cs` extends the existing Studio fixture with mocked HTTP responses. Coverage includes state restoration, no inverse disclosure, bodyless explicit commands, conflicts/failures, refresh, preserved board/context, conservative artwork warnings, upload retention, saved/missing/stale reviews, explicit finding decisions, continuity, clarification, route races, cancellation and navigation guards.

## Optional local browser check

Use an installed Edge/Chromium executable and Node with native `WebSocket`. No extension or application sign-in is needed. The Razor test creates **synthetic static previews**, not fallback data in the application.

```powershell
$env:STUDIO_PREVIEW_DIRECTORY = Join-Path $env:TEMP "studio-retouch-preview"
dotnet test .\tests\MaiImageGenerator.Tests\MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~StudioRenderingTests.ShellStates_HaveOneLogAndStatus_AndCanProduceSyntheticBrowserPreviews
$env:STUDIO_BROWSER_PATH = "C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
node --test .\src\MaiImageGenerator.Web\Verification\studio-retouch.browser.test.cjs
```

The browser check blocks page HTTP(S), uses only local preview files, verifies accessible action names (including the enabled, separately described apply-and-regenerate action, the retained lettering editor action and the six comic Author tool buttons whose controlled regions exist and start closed), keyboard focus, a stable journal heading after button removal, a single log/status, no horizontal overflow at 390/1280 px and both themes, then closes its own browser. It does **not** exercise interactive Blazor event wiring, screen readers, Entra, live API persistence/ownership, SSE delivery, Cosmos concurrency or paid review execution. Those remain integration checks for the feature owner. Do not deploy or call live models for ordinary validation.
