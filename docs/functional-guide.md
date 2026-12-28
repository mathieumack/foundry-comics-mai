# Functional guide

Language: **English** | [Français](functional-guide.fr.md)

## Purpose and scope

MAI Comic Studio is a training application for discovering Azure services and MAI models through comic and illustrated-book creation. It is not a production publishing tool. Use synthetic, non-sensitive stories and reference images you are authorized to process. Read the [responsible AI FAQ](responsible-ai.md) before a workshop.

Most interface labels are currently French; the AI-trace badges and their details use English. This guide uses English descriptions of the implemented actions.

## Navigate the workshop

After an uncertain Studio send, **Vérifier ce tour sans nouvel appel** reads only the recorded turn with that client ID using an authenticated GET. It restores saved events and whether the turn is still pending, without opening a stream, requesting a model, or starting/applying preparation. A missing reservation is reported explicitly; the original message returns to the composer unless you have already entered new text. Only your separate **Envoyer** action sends a new request with a new ID. Repeated verification never creates a turn. Saved preparation consent without an associated job status is shown as uncertain: refresh to recover the exact reserved stage, not to start another preparation automatically.

Optional synthetic rendering previews (`STUDIO_PREVIEW_DIRECTORY`, for example `files\studio-preview`) embed their CSS, background assets and mobile iframe content. They can be opened independently; they do not prove live authentication or generation.

The Studio is the only creation and editing entry for both comics and books. The classic creation wizards, comic workshop and book workspace were retired in issue #147 (the final phase of epic #140); there is no classic editor to fall back on. The Studio is always on once you are authenticated, following the owner's rollout decisions of 28 December 2026, and has no administrator disable setting (see the [deployment guide](deployment.md#studio-rollout-and-product-gates)). The [historical model evaluation remains NO-GO](assistant-studio-intent-evaluation.md); availability was a separate owner decision, not a new passing evaluation and not permission for paid or live testing. Studio supports saved-text reads and preparation for both formats, bounded comic and chapter edits, and author-confirmed comic/book generation; it cannot inspect images. Workflows that the conversation does not replace stay reachable through the focused [author tools](#use-the-author-tools) and the retained lettering editor; [Former screens and their Studio equivalents](#former-screens-and-their-studio-equivalents) maps each former capability to its path today.

**Mes histoires** (`/projects`) is the private library of comics and books. Each card opens `/studio/{projectId}`, and deleting a project there requires an explicit confirmation. The library offers **+ Une nouvelle BD** and **+ Un livre illustré**, and the Studio header offers **Mes histoires**, **Nouvelle BD** (`/studio`) and **Nouveau livre** (`/studio?type=book`). Studio query parameters are optional: `type=book` (or `comic`) preselects the story type; `inspire=true` puts an ideas starter in the idea box once and never overwrites text you have typed; `board={boardId}` selects that board, and a board that does not belong to the project is refused with a notice while the latest board is shown. These parameters call no API and create nothing by themselves.

If the Studio capability lookup fails, the page says that the Studio is unavailable and that no fallback editor is offered. Only the library (listing and confirmed deletion) and a retry later remain; a transient failure never brings classic forms back. Author actions kept in the Studio are the focused [author tools](#use-the-author-tools), the [spatial lettering editor](#edit-board-lettering) (kept deliberately, decision D4: the chat does not replace it), dictation, narration, PNG and EPUB export, reference-photo upload, draft and navigation guards, chapter/panel selection and real-text accessibility.

`/studio` offers an idea box without wizard fields. The title comes from the leading sentence (capped at 80 characters); explicit manga or watercolour wording selects that style, otherwise clear-line style is used. The initial layout is always a six-panel page in this phase. These choices are announced, not hidden model decisions. **Start and prepare** consents to the original idea's text preparation, not image generation. If navigation/reload happens before a turn was reserved, the saved idea offers an explicit preparation button; an uncertain turn can only be checked using the same client ID, never automatically reissued as a fresh paid request.

`/studio/{projectId}` displays saved storyboard text, missing-photo chips and available artwork independently of pending panels; books display a chapter rail, selected chapter's saved prose, context chips and authenticated illustration. Click a character, panel or chapter to add context; type `@` plus a character's exact name, or choose it in the mention control. At most eight selections are sent. The dock includes quick replies and dictation. On narrow screens it becomes a keyboard-operable peek/expanded bottom sheet. Narration opens without autoplay; PNG and EPUB exports reuse authenticated downloads. **Mes histoires** returns to the library.

The conversation survives navigation/reload through the owner-scoped project document, not browser storage. Progress cards refresh from the durable preparation checkpoint; a completed kickoff is applied only with previously saved author consent. Use **Refresh conversation and preparation** after a disconnected stream or failed refresh. Erasing the conversation requires confirmation and does not cancel or undo preparation. A failed or uncertain dispatch is not automatically retried. Only synthetic rendering/lifecycle checks are performed here: deterministic offline Razor/HtmlRenderer tests and static browser previews do not exercise interactive Blazor handlers or dialogs, live authentication, live media or model calls, screen readers, VoiceOver/iOS, 200 % zoom or high-contrast review. Those reviews have not been done, and nothing here certifies accessibility. A live idea-to-prepared-comic smoke test is not authorized or verified.

### Retouch a comic by chatting

Select a panel or character, then ask for a full text replacement, shorter dialogue, a more visual scene, a stronger ending, an appearance description, a cast addition/rename/link/removal or an available layout. For example: “Use a high-angle shot in panel 1”, “Shorten the dialogue in this panel”, “Lea has red hair; keep her blue jacket”, or “Add a cat named Pixel”. Dialogue intent replacements are limited to 200 characters; general text/guidance to 600. Outfit and expression replacements each keep the existing 160-character limit and preserve the other appearance fields. Create written character guidance first if it is missing. Ambiguous requests produce one question and context quick replies, never a guessed edit.

Each change card shows its target, before/after fields, impact and saved state. Only Light changes for which the server policy returns **ApplyWithUndo** apply immediately. Positive artwork impact, unknown impact, layout changes and character removal wait for **Appliquer**; removal explicitly lists affected cast/dialogue links. **Refuser** rejects a pending proposal. **Annuler** uses guarded Undo; newer dependent/external edits can refuse Undo rather than overwrite work. The history drawer retains applied, undone, rejected and stale changes. It is separate from conversation: clearing chat does not erase the journal or undo edits. At most 64 changes/256 KiB are retained; oversized changes fail before application rather than lose Undo.

Use the composer attachment control to upload an authorized PNG/JPEG, then select a character and request attachment. Only the upload ID reaches the assistant, not file bytes or a photo analysis. Check that the reference and written description agree: the assistant cannot detect pixel-level contradictions. Undoing attachment or removing a character never deletes the uploaded asset.

Text/appearance edits do **not** regenerate or select images. Outdated badges warn when saved artwork no longer matches edits; unknown provenance is not zero impact. **Apply and regenerate** applies the edit first, then opens a separate paid proposal; it never starts images by itself. “Check continuity” reads only saved continuity facts and discloses missing/stale facts. “Review script” reads current findings; if none exist, the separate **paid review** button requires your explicit click. Accept/ignore findings only through their buttons; a finding is advice, not a script edit or approval.

### Confirm illustration and keep a version

Ask “Create the board” or “Regenerate panels 1 and 2”, or use the illustration controls. The assistant creates a **Paid proposal only**, including the exact number of images, saved revisions and budget state. Review the scope and click its confirmation control: only this click approves the storyboard and starts the existing guided-generation/targeted-attempt path. No price or delivery time is promised. A stale proposal blocks; refresh and request a new proposal rather than silently illustrating changed inputs.

New board creation retains the current saved script, placements and applicable visual guidance. Targeted candidates retain the board's frozen cast, photos and visual bible. If those changed, create a new whole board instead; the confirmation shows its full image count. Retry a failed case with frozen inputs, or enter a revised prompt, create a proposal and explicitly confirm it. Content-safety rejection requires an appropriate reformulation, not an identical retry. Existing attempts/calls/deadlines remain cumulative; an unknown/exhausted budget does not reset itself.

A panel accepts at most four visual-bible entries (and at most 16 reference images). When more than four entries apply to a panel of a whole-board proposal, the generation card shows **Choisir les entrées visuelles** for each such panel: tick one to four entries (the rest lock at four), then save the choice with the separate **Enregistrer le choix des entrées visuelles** button. **Confirmer et lancer** stays disabled until the exact selection is saved. Saving a choice generates nothing, can be changed while the proposal is unconfirmed, and is bound to the current visual-bible revision (a changed bible makes the proposal stale); consent remains your separate click. Panel retries reuse the saved board's frozen entries, and books do not use visual-bible entries.

Images arrive independently; one failure does not discard successful artwork. New targeted candidates do not replace the selected image. Use **Keep this one** or **Go back to the previous one** to explicitly call version selection; the assistant cannot choose. Conversation/job cards and the separate generation history restore queued, running, partially failed, completed, canceled and uncertain states after reload. A multi-case request runs one case at a time; after reload, explicitly continue its already-consented remaining cases. Repeated confirmation only checks the same saved IDs. A reserved but unconfirmed dispatch is never sent again: refresh to inspect its known status rather than creating duplicate work. Clearing chat does not cancel jobs or erase their recovery history.

### Work on a book in Studio

Open a saved book in `/studio/{projectId}` or choose **Book** in the idea box. The first-idea action prepares its plan through the existing durable book-planning service; only the initial click on the original idea consents to this exact preparation. Reload/recovery reads its saved request association and never queues a replacement. The chapter rail selects one saved chapter; its reading view shows summary, prose, linked-character chips with missing-photo status, and an illustration downloaded through the authenticated API. **Écouter le chapitre** and EPUB export use the existing narration/download paths.

Ask for a passage replacement, a full replacement of one plan field (title, summary, character events or continuity), or the chapter's cast. The server shows before/after and expected BookPlan revision; changes up to 160 characters are Light and apply with guarded Undo, while a prose passage where either old or new text exceeds 160 characters is Large and waits for an author click. The limit is inclusive: 160 is Light, 161 is Large. A full chapter prose rewrite is a separate Paid proposal and requires author confirmation.

Select a chapter or name its number in the message. The router receives at most two saved chapter excerpts (the first 1,200 characters each); it cannot invent or edit an unavailable passage. A passage outside the excerpt is explicitly refused; a whole-chapter rewrite requires a separate explicit request and confirmation. The existing overall input limit still applies. Before confirming a whole rewrite, check the displayed rewrite guidance: it is passed to that exact chapter's prose generation.

Interrupted preparation cards show the saved error and eligible **resend** or **uncertain retry** action. Resend keeps the same preparation request; retrying an unknown provider outcome asks for separate confirmation because another paid call may occur. The server reserves the replacement association before effects. Repeated clicks/reload observe the same command; an unconfirmed dispatch cannot be silently retried. Unrelated latest preparation is never adopted.

Book illustrations replace the chapter's stored illustration on success, unlike comic candidates that still require **Keep this one**. Verify/refresh loads changed artwork even when its authenticated URL is unchanged; a failed replacement retains the previous success. Switching chapters/projects discards late downloads and their errors. History reports each proposal's own outcome, not the state of a later generation on that chapter.

Chapter illustration and remaining-image requests are also Paid proposals. Review the exact saved chapter IDs and confirm explicitly. The existing book service, image/prose budgets and owner-scoped traces remain in force. Repeated confirmation and refresh observe only the exact correlated request; an uncertain reserved operation is never redispatched. Character add/rename/remove, chapter cast linking and attaching an already uploaded reference are available. Direct appearance-guidance edits remain comic-only because the book generation path does not consume that visual-bible data. Comic panel/layout/continuity/review operations have no book counterpart.

| Entry point | User experience |
| --- | --- |
| `/` | Authenticated workshop home; creation links open the Studio. |
| `/projects` | Private library of comics and books; each card opens the Studio. |
| `/studio`, `/studio?type=book`, `/studio/{projectId}` | Idea box for either format, or the selected project's assistant and saved comic/book reading surface. Optional `inspire` and `board` parameters apply as described above. |
| `/new`, `/new/book` | Legacy links: replace-navigate to `/studio` and `/studio?type=book`; `inspire=true` is preserved. |
| `/projects/{projectId}`, `/projects/{projectId}/book` | Legacy links: replace-navigate to `/studio/{projectId}`. |
| `/projects/{projectId}/boards/{boardId}` | Legacy link: replace-navigate to `/studio/{projectId}?board={boardId}`. |
| `/boards/new`, `/boards/new?generationId={boardId}` | Legacy links. Without an ID: `/studio`. With one, the page asks the owner-scoped `GET /api/generations/{boardId}`, whose response carries an optional `projectId`, and opens `/studio/{projectId}?board={boardId}` directly. A board saved before boards carried a project falls back to scanning your own comic library (no arbitrary scan cap). If none of your projects contains the board, or the lookup fails, an explicit error is shown instead of a guess. |

Legacy redirects require sign-in and are scoped to the signed-in owner. They make no API call for the plain routes; the board lookup above is the only call. Old bookmarks therefore keep working and always open the Studio, which is the only editing entry.

Sign in with Microsoft Entra ID before using the workshop. Project metadata, reference images, generated panels, boards, and book illustrations are accessed through the authenticated API. There is no public artifact-sharing workflow.

Light/dark themes follow the browser preference initially; an explicit selection is stored locally. Library artwork indicates the project format and is not an AI-generated project cover.

### Use the author tools

Under the assistant canvas, **Outils de l'auteur** is a focused, collapsible set of contextual tools for the open project. It is not a universal fallback for the retired screens: the conversation remains the primary entry, and each tool covers one workflow that the conversation does not replace. A comic offers **Scénario**, **Brouillon du storyboard**, **Continuité**, **Bible visuelle**, **Planche libre** and **Détails et traces IA**; a book offers **Plan du livre** and **Détails et traces IA**.

A tool button shows or hides its panel. An opened tool stays mounted and keeps its draft, hidden rather than discarded, when you show another tool, and its button shows **· non enregistré** while the draft has unsaved changes. Unsaved tool drafts feed the Studio navigation guard, so leaving the page asks for confirmation. The tool host is mounted for both comics and books.

While an assistant operation runs, the tools are locked as a whole: the tool buttons, and every editor already open under them (script, storyboard, continuity, visual bible, free board and book plan), disable their controls and their handlers ignore any input, so nothing can be edited, saved or sent mid-operation. When the operation finishes, every open editor with no unsaved edits re-reads the saved data, so it shows what the assistant changed. An editor with an unsaved draft keeps that draft; the revision check still refuses a stale save instead of overwriting the assistant's change, and the continuity editor asks for a reload when its sources changed. Each save uses the same owner-scoped API calls with numeric revisions as before. After a tool saves, the Studio re-reads the project, its changes and its generation proposals. The tools are author-driven screens over existing APIs: they give the model no new authority, and nothing paid starts without its own explicit confirmation.

### Former screens and their Studio equivalents

Each former capability is either replaced by the conversation, covered by a focused author tool, or the retained lettering editor. Items marked retired are not reachable as a screen because the Studio replaces them.

| Former capability | Studio path today |
| --- | --- |
| Creation wizard forms (Create page, readiness cards) | Retired. Conversation: the idea box with **Démarrer et préparer ma BD** or **mon livre**, then the preparation cards ([Prepare everything with MAI](#prepare-everything-with-mai)). |
| Script editor (brief, scenes, panels, dialogue, cast per panel), script proposals and variants, background Creator-stage preparation | Author tool **Scénario**; bounded edits are also available through chat retouches. See [Script, storyboard and visual-bible work in the Studio](#script-storyboard-and-visual-bible-work-in-the-studio). |
| Editorial advice, targeted editorial actions and their editorial Undo | **Scénario** hosts the editorial actions (with their one-step Undo) and the optional review. Chat retouch cards with the journal's guarded Undo, and the chat review request, remain available. |
| Storyboard draft, remapping, pacing variants, approval, guided illustration | Author tool **Brouillon du storyboard**, or the Paid generation proposal in the conversation. |
| Continuity editor and warning decisions | Author tool **Continuité**; the chat check only reads saved facts. |
| Visual-bible editor and impact report | Author tool **Bible visuelle**; the impact report is in **Détails et traces IA**. More than four applicable entries for a panel are resolved on the generation proposal card ([Confirm illustration and keep a version](#confirm-illustration-and-keep-a-version)). |
| Free-board prompt composer, including "Proposer mes scènes" | Author tool **Planche libre** ("Partir d'une idée" / **Proposer mes scènes** is kept there). |
| Book plan with a chapter count and no characters | Author tool **Plan du livre**, mounted on the book's Studio page (a book without characters or a plan is created with kickoff off). |
| AI-trace badges and creative-execution summary | **Détails et traces IA** shows them read-only. |
| Spatial lettering editor | Retained deliberately (decision D4): **Modifier le lettrage de la planche** or **Lettrage de la case N** ([Edit board lettering](#edit-board-lettering)). |
| Comic Home result and version editor (panel versions, retry, reformulate, keep/restore) | Retired. The Studio board panel's version area, with explicit consent ([Retry or revise one panel](#retry-or-revise-one-panel)). |
| Book page forms (chapter fields, prose and image actions) | Retired. Conversation intents with durable proposals ([Work on a book in Studio](#work-on-a-book-in-studio)). |
| Full-screen result viewer | Retired. The Studio board panel and its exports. |
| Illustration (text-edit) editor | Retired. Spatial text belongs to the lettering editor; the manual "text baked into the panel" flag was retired with it. |

Differences that remain: the per-stage table **Étapes et limites de génération**, the **Planche incomplète** banner and individual panel downloads are not displayed in the Web (the saved per-panel diagnosis stays in the API responses, and the Studio board panel shows the count line and the **Budget courant** summary); chat does not place text spatially; books keep their existing limits (prose and images replace saved content, there is no candidate selection or version restoration, and some appearance, layout and continuity-review capabilities intentionally differ).

The conversation works through its intent registry of 22 intents (reads, bounded proposals, preparation, narration/export actions, attachment, continuity reading, script review and generation requests; see the [Studio design](assistant-studio.md)). All API routes and services remain; the deterministic Studio adapters, the author tools, jobs, exports, tests and any other client use them. The Web still does not call `POST /api/generations` or the command-resume route; the only Web caller of the scaffold route (`POST /api/generations/scaffold`) is the free-board action **Proposer mes scènes**.

Projects created before this change open in the Studio without a data reset: first-release scripts with missing fields, implicit free-board projects with no script, partially prepared projects, books without a plan or kickoff state, and missing journals are covered by synthetic persisted-shape tests. An incomplete saved comic script no longer breaks the project overview; layout options are simply not offered until the script is complete. Unsupported saved state (an unknown journal, conversation, preparation or visual-bible schema) fails explicitly with HTTP 409 (`project_data_invalid` or `conversation_invalid`) and is never silently reset.

## Functional overview

![Functional workflow: private story library, Studio idea box, queued comic generation confirmed by the author, and book planning followed by confirmed chapter actions](images/functional-workflow.svg)

The [editable Excalidraw source](images/functional-workflow.excalidraw) accompanies this overview. The diagram describes the Studio-only flow; the text and diagrams below remain authoritative. Detailed processing flows below distinguish what continues in the background from actions that require keeping the page open.

## Dictate text in comics and books

When enabled in a supported browser and Azure region, **Dicter** appears beside the Studio idea box (comic or book, on `/studio`) and beside the message composer of a saved project. Script fields, chapter fields, titles, character names, image prompts and lettering are not dictation targets.

Browser support requires a secure origin, AudioWorklet and native undoable text insertion. Otherwise the control is hidden and manual typing remains unchanged.

Place the caret or select text, then activate **Dicter** with the mouse, Enter or Space. It is a toggle: activate **Arrêter la dictée** to finish. Recording shows an elapsed timer and text indicator. A polite announcement warns at 4:30, and capture stops automatically at five minutes. Only one recording/transcription can run at a time. The microphone is stopped before the upload.

MAI-Transcribe inserts readable text at the caret, replacing only the selection, and returns focus to the same field. The normal Blazor binding receives the edit. **Ctrl+Z** removes the insertion through the browser's native undo stack; review recognition errors before sending. An existing `maxlength` is respected, with a warning when the transcript is truncated (the Studio idea box and message composer allow 2,000 characters). Dictation never saves, prepares, approves or generates anything: use the existing separate actions afterwards.

Microphone refusal, missing microphone/silence, quota and temporary service failures have specific French alerts; typing remains available. On a recoverable failure, choose **Réessayer la transcription**, respecting any `Retry-After`, or **Abandonner**. The recording stays only in browser memory for at most ten minutes and is discarded on success, abandonment, chapter/component removal or navigation. Unsupported browsers or disabled dictation hide the control without changing typing. See [privacy](responsible-ai.md#what-data-does-dictation-process) and [deployment](deployment.md#speech-dictation).

## Listen to a board, panel, or book chapter

In the Studio, **Écouter** in the board panel opens the narration controls for the saved board; **Écouter la planche** reads it in panel order. Asking the assistant to open narration for a panel (the `open_narration` action) opens **Écouter la case N**, which reads only that panel. **Mettre en pause**, **Arrêter**, and **Vitesse** (0.75×, 1×, 1.25×, 1.5×, 2×) control playback without another synthesis request. Only the speed preference is remembered in browser storage. Nothing plays automatically. The former full-screen viewer was retired with the classic Result tab.

**Lire la transcription** exposes the exact spoken text without requiring audio: panel heading, approved depicted instant and visible action, then captions and dialogue in lettering order, with known speaker names. If the script has changed since board approval, the description uses the saved author's panel prompt, never a later script or the system's effective image prompt. The current panel/clip has a textual highlight and `aria-current`; images are linked to their text alternatives. Closing the viewer restores focus and stops playback.

For a book, **Écouter le chapitre** in the Studio chapter view reads the heading and the selected chapter's **saved prose**, split into clips of at most 4,000 characters without cutting words. Summary, continuity, character events and illustration/prose prompts are not read; illustrations are not described. Empty or unsaved chapters explain why playback is disabled. A chapter beyond 30,000 normalized characters cannot be narrated.

French alerts distinguish stale content (reload the board/chapter), throttling (wait), browser playback refusal (click again), and temporary unavailability. The transcript remains available when audio is disabled or fails. Changing chapter, navigating, removing the player or `pagehide` stops audio and releases transient clips/object URLs. There is at most one clip prefetched ahead; replay reuses clips only in the current browser session.

The visible **Voix de synthèse (MAI Voice), générée par IA** notice identifies a synthetic voice. MAI-Voice is a public preview without an SLA, not recommended for production. There is no browser-voice fallback, persisted audio, image analysis, or extra narration-writing model call. See [privacy](responsible-ai.md#what-data-does-narration-process) and [deployment](deployment.md#speech-narration).

## Create a comic

1. Open `/studio` (or choose **Nouvelle BD**), type the idea and keep the comic story type. **Démarrer et préparer ma BD** creates the project and consents to one text-only preparation of your original idea. No image is requested.
2. Follow the **Préparation** card in the conversation (see [Prepare everything with MAI](#prepare-everything-with-mai)). The result is a saved script, named characters and an **unapproved** storyboard, shown read-only in the Studio panel with missing-photo chips.
3. Ask for bounded retouches in the conversation ([Retouch a comic by chatting](#retouch-a-comic-by-chatting)) and attach optional PNG/JPEG references with the paperclip. For whole-script, storyboard, continuity or visual-bible work, open the matching [author tool](#use-the-author-tools); there is no creation form.
4. Ask to create the board. The assistant creates a **Paid proposal only**; your click on its confirmation approves the displayed storyboard and queues the guided board ([Confirm illustration and keep a version](#confirm-illustration-and-keep-a-version)).
5. Follow progress in the Studio panel, which polls the board's saved status every five seconds: each image appears as soon as its panel is saved, without waiting for the composed board. Choosing which version stays selected remains your decision.
6. Review panel versions, edit the optional [lettering layer](#edit-board-lettering), listen to the board, and export the PNG or an [EPUB](#export-as-an-epub-ebook).

The older prompt-scaffold *form* is retired, but its workflow is kept inside the author tool **Planche libre** (**Partir d'une idée** and **Proposer mes scènes**, described below); the Web does not call `POST /api/generations`, which the API still accepts. A saved comic can receive a per-panel free-prompt board through that tool. Boards created either way, including implicit free-board projects, open in the Studio with their versions, narration, lettering and exports.

Character references guide identity but do not guarantee visual consistency. New submissions freeze the reviewed prompts, context, layout, selected character names/descriptions, reference bytes, and generation settings before queueing. Later character edits or reference replacement/deletion apply only to future submissions. Saved versions display their accepted character selections. Legacy versions without a snapshot keep historical live-metadata behavior and do not claim frozen inputs.

Accepted runs retain private copies of their references until permanent project deletion; removing a source character/reference does not erase those copies. Generation detail responses expose run/attempt IDs, deployment/template versions, settings, and reference content hashes for correlation, without private blob paths. Unknown actual model versions remain unknown. Reproducible inputs do not promise identical model output; provider upgrades and model nondeterminism still apply.

### Prepare everything with MAI

The Studio's idea action (**Démarrer et préparer ma BD**) creates the project and starts one durable, text-only `Kickoff` preparation on the existing preparation queue. You can leave and reopen the project: the same stage is retrieved from the saved conversation, with automatic refresh while it is pending and **Actualiser la conversation et les états sauvegardés** when needed. No photos are sent to preparation. If the idea was not sent with the initial click, an assistant proposal shows **Confirmer la préparation**, which is the explicit consent; nothing is queued before it. The preparation requests one creator proposal and at most one format repair, not alternatives or optional review. Text calls may be billed; **no image request is made before you confirm an illustration proposal**.

At the API level, the idea is limited to 10,000 UTF-16 code units and the encoded preparation input to 32,768 bytes (the idea is counted twice alongside the brief and visual context, and some scripts require more bytes); the Studio idea box itself accepts at most 2,000 characters. These limits do not change book planning.

The worker prepares named characters and a script proposal. When the stage completes, the API applies it atomically only through the consent-bound preparation endpoint: new characters, script revision 1 and **unapproved** storyboard revision 1. This only succeeds while no script or storyboard has been saved and the saved context and full existing character ID/name set still match. No partial cast is left after failure. The initial storyboard follows the Studio's template and saved reading order, includes framing and provisional text areas only where dialogue exists, and creates neither a visual bible nor continuity facts. It is a starting point, not a quality-approved story. The Studio panel shows the saved storyboard read-only: ask for retouches in the conversation, or open the **Scénario** and **Brouillon du storyboard** [author tools](#use-the-author-tools) to edit them yourself.

Before any board exists, the **Préparation** card in the conversation shows the preparation status ("Scénario, personnages et storyboard · aucune illustration"). To continue:

1. Read the saved script and storyboard in the Studio panel; missing-photo chips mark characters without references.
2. Optionally upload PNG/JPEG references with the paperclip (up to 10 MB each). Photos are used only as references for the later illustration, not for text preparation.
3. Ask for retouches (for example a character name or a dialogue) as described in [Retouch a comic by chatting](#retouch-a-comic-by-chatting).
4. Ask to create the board and confirm the **Paid** proposal. Only that click approves the displayed script/storyboard revisions and submits the guided illustration flow; approval itself calls no model. Missing photos are not a blocker, but the proposal makes the number of images explicit and appearance may vary.

A stale proposal or a changed revision blocks submission: refresh and request a new proposal. An unconfirmed submission requires checking existing boards before another confirmation. Once a board exists it is shown in the Studio panel with its own progress, completeness alerts and downloads.

Failed, refused, expired, unknown and stale preparations preserve the project's cast, script and storyboard. Refreshing the Studio conversation reads the saved stage and, for a completed one, applies it idempotently with the already saved consent; it never starts a new preparation and never redispatches an unconfirmed send. The conversation does not expose the retired readiness card's explicit resend, retry and apply buttons for the Kickoff preparation; the corresponding API routes remain (see the [creator contract](comic-script-creator.md#wizard-kickoff-preparation) and [recovery/budget limits](architecture.md#background-comic-preparation)). The **Scénario** tool separately offers **Préparer ma BD**, an explicit text-only Creator-stage script proposal with its own refresh and **Réessayer l'envoi de cette préparation** recovery (described in the next section). An `Unknown` attempt may already have been billed; a new bounded Kickoff stage can only start while no script or storyboard is saved (revision 0). A completed apply is remembered and is not reapplied over later edits, and saved work is never overwritten.

### Script, storyboard and visual-bible work in the Studio

The classic comic workshop screens were retired from the Web, but their still-supported workflows are reachable from the comic's [author tools](#use-the-author-tools) under the assistant canvas; the conversation remains the primary entry. API routes, validation rules and persisted data are unchanged (see the [architecture](architecture.md#studio-only-web-surface) for the contracts). Each tool saves only on your explicit action and none regenerates an image by itself.

| Author tool | What it covers |
| --- | --- |
| **Scénario** | **Écrire un scénario**, or **Adapter cette planche** from a saved board (it copies the visual prompts and infers no narrative facts or dialogue). Edit the brief (idea, format and panel count, plus optional audience, genre and reading direction), the story promise and the ending; add, remove and reorder scenes and panels and dialogue lines; mark a panel mute or unset; set the cast and framing per panel. **Proposer un scénario** and **Demander deux variantes** return proposals without saving; **Enregistrer le scénario** saves a new revision. The tool also hosts the editorial actions (scene visual, shorter dialogue, scene continuity check, stronger ending) with preview, apply, reject and a one-step editorial Undo, and the optional script review: its separate **paid** button needs your explicit click, a finding is advice (an uncalibrated model judgment) and never an edit or an approval, a saved review is reused for the same script revision, the project keeps at most 20 reviews, and a failed or unavailable review is not an empty successful one. **Préparer ma BD** starts, on your explicit click, the existing durable text-only Creator-stage preparation of a script proposal for the characters you choose; it makes no image request, text calls may be billed, and it offers a refresh, **Réessayer l'envoi de cette préparation** and a read-only check of an unconfirmed dispatch that never resends. A completed proposal replaces only the displayed draft after a further click (with an extra confirmation if the draft has unsaved edits); you then save. |
| **Brouillon du storyboard** | Prepare or update the storyboard from the saved script; preview and apply the remap of panels to a template (removed panels need an explicit confirmation); edit reading order and text-safe areas; use pacing variants with preview, apply and undo (a new approval is then needed); save the draft. Its **Illustration guidée** section approves exactly the displayed revision pair (no model call) and, with separate explicit confirmations, submits the guided illustration. It offers up to four visual-bible entries per placed panel. |
| **Continuité** | Edit the continuity facts, review the indicative warnings and record an explanation or exception per warning. Saves are revision-checked and a conflict asks you to reload. Warnings are advice, not an approval condition. |
| **Bible visuelle** | Entries of every kind (characters, locations, props, styles) with guidance, outfit and expression, and reference images chosen among those already attached to characters. The save is versioned and a conflict offers a reload. Attach new images through the conversation. Later bible edits never regenerate artwork. |
| **Planche libre** | A board from per-panel free prompts, without script, storyboard or visual bible: a title, a layout (Standard, Storyline, Dynamic 1 or Dynamic 2; the layout fixes the panel count), an optional MAI rewrite of the prompts and the characters per panel. Every slot of the largest layout keeps its own draft: changing the layout hides the extra slots without discarding what was typed or picked, only the visible slots are validated and sent, and the notice says how many hidden slots hold unsent text. A layout change counts as an edit (the button shows **· non enregistré** and a pending confirmation is cancelled). **Partir d'une idée** holds the former scaffold: describe the adventure (up to 10,000 characters) and **Proposer mes scènes** sends it to the text model with one request, no image, no script or storyboard change and nothing saved, then fills the editable prompts of the chosen layout (and the title if it is empty). If prompts are already typed, an inline group asks you to confirm the replacement first; the characters you ticked and the prompts of hidden slots are kept. A failure or a proposal that does not match the layout changes nothing and is never retried automatically. The proposal's description and trace identifier travel with the board request, and its request metadata appears in a **Story scaffold requests** panel. **Préparer l'illustration libre** opens a paid confirmation group; only **Confirmer et lancer la planche libre** sends exactly one request. A failed or lost response is never resent automatically: check the project's boards. The new board is handed to the Studio and tracked like any other. |
| **Détails et traces IA** | Read-only AI request metadata: scaffold, panel image, prompt-rewrite and version traces, the collapsed **Exécution du harnais créatif** summary of the selected board, the visual-bible entries retained for that board and, after an explicit **Vérifier les cases** click, the visual-bible impact report. It relaunches and modifies nothing; unavailable usage and cost are labelled as such, never shown as zero. |

The chat paths remain available beside the tools: asking to review the script reads the saved review, retouch cards keep the journal's guarded Undo, asking to check continuity only reads the saved facts (absence is not a clean bill of health), and a character's written appearance can be changed through chat. The storyboard is approved only by your click, either in a tool or on the confirmation of a Paid generation proposal.

What the Studio's generation confirmation (and the **Illustration guidée** submission) sends is unchanged at the API level. It queues only the placed panels of the saved storyboard, preserving their reading direction and leaving unused slots blank. Each placed panel needs a saved visual prompt, visible action or depicted instant (used in that order); submission is blocked, with the panels named, while one is missing. The API adds saved script framing and storyboard framing notes and uses the characters selected in the script. It does not rewrite prompts or use structured dialogue or free-form context. Where the prompt limit allows, it requests artwork without text and an uncluttered area in the planned text-safe rectangle, if present; the image model may still include unwanted text or ignore the area. An approval authorizes one submission: if the request is stale or already used, refresh; if an upload or queue attempt failed or the response was lost, check the project's boards before confirming again. A saved board keeps its original script/storyboard revisions, and later edits do not change its accepted layout or inputs. Fix a missing visual description in **Scénario** or **Brouillon du storyboard**, or through a chat retouch, then submit again or ask for a new proposal.

### Layouts and limits

| Layout | Panels | Arrangement |
| --- | ---: | --- |
| Standard | 6 | Three rows of two panels. |
| Storyline | 3 | One row of three panels. |
| Dynamic 1 | 5 | Two panels, one full-width panel, then two panels. |
| Dynamic 2 | 5 | One full-width panel, then two rows of two panels. |

For free-form submissions the API supports 1 to 8 non-empty panel prompts when no explicit template is supplied; an explicit template requires its exact panel count. For guided submissions the saved storyboard determines the occupied slots within the layout. Scaffold descriptions accept 1 to 10,000 characters. Reference uploads accept PNG/JPEG files of up to 10 MiB; the HTTP request-size limit also includes multipart overhead.

### Board processing flow

```mermaid
flowchart TD
    Idea[Studio idea box - Démarrer et préparer] --> PrepQueue[Existing text preparation queue - Kickoff]
    PrepQueue --> Proposal[Worker checkpoints cast and one script proposal]
    Proposal --> Apply[Consent-bound apply when the Studio refreshes]
    Apply --> Ready[Saved cast, script and unapproved storyboard - no images]
    Ready --> Review[Read the storyboard, retouch through chat, add optional photos]
    Review --> Final[Ask to create the board - review the Paid proposal]
    Final --> Approve[Confirm: approve displayed revisions and submit guided board]
    Approve --> Validate{API validation succeeds?}
    Validate -->|No| Correct[Show error and correct inputs]
    Correct --> Review
    Validate -->|Yes| Queue[Save Pending board and enqueue work]
    Queue --> Worker[Budgeted background job starts Processing]
    Worker --> Prepare[Prepare effective prompts and character references]
    Prepare --> Panel[Generate panels within run and operation budgets and concurrency limit]
    Panel --> Result{Panel outcome}
    Result -->|Generated| Save[Save PNG and panel status]
    Result -->|Transient provider failure| Retry{Image retries remaining?}
    Retry -->|Yes| Wait[Wait for provider Retry-After or bounded backoff]
    Wait --> Panel
    Retry -->|No| Placeholder[Record panel error and placeholder]
    Result -->|Permanent failure or safety rejection| Placeholder
    Save --> Settled{All panel tasks settled?}
    Placeholder --> Settled
    Settled -->|No| Other[Other panel tasks continue]
    Settled -->|Yes| Compose[Compose and save board PNG]
    Compose --> Completed[Mark Completed and retrieve artifacts through API]
    Save -.-> Poll[Studio polls saved status every 5 seconds while Pending or Processing]
    Poll -.-> Scenes[Studio renders each available saved panel image]
    Worker -->|Uncaught job or persistence failure| Failed[Save board failure and allow queue redelivery]
```

Processing and output completeness are separate. The existing processing states (`Pending`, `Processing`, `Completed`, `Failed`, `Canceled`) retain their meaning: a board can be `Completed` while individual panels are `Failed`. Those slots contain placeholders; completion does not mean every scene produced an image. An isolated panel failure does not cancel other panels. The separate [creative harness](creative-harness.md) records execution limits, candidate review and intervention without changing these processing states.

The Studio's board panel shows the selected saved board with a count line (**illustrations disponibles** and failures) and the current budget summary. A partial six-panel board with four images and two failures keeps the other two slots as placeholders in the composed PNG. These counts describe artifact availability, not image quality or editorial approval. Explicit selection of a panel candidate is tracked separately; whole-story editorial approval is not implemented. The retired Result tab's completeness banner (**Planche incomplète**), failure disclosure and individual panel download are not displayed in the Web UI; the saved per-panel diagnosis remains in the API responses.

- **Queue waiting:** the API has saved `Pending`; processing has not started.
- **Provider throttling:** a panel's saved diagnosis indicates the provider request limit, including automatic retry waiting. After retry exhaustion, it suggests trying a new version later.
- **Technical failure:** a fixed, safe explanation suggests generating a new version.
- **Content-safety rejection:** the Studio's per-panel version area asks you to reformulate the scene; an identical retry is not offered. Safety controls are not bypassed.

Available illustrations remain visible in the Studio storyboard even when other panels or board composition fail. The assembled PNG is downloadable from **Exporter** once composed and may contain placeholders. Historical records without a saved issue category use a generic technical-failure explanation rather than exposing old provider details.

Board generation continues if the page closes. Reopen the project to retrieve the same durable counts and panel diagnoses. The Studio has no push client: while a board is pending or processing it reads the saved status every five seconds, which recovers missed work and detects final composition. The API's notification hub and Service Bus publishers still exist but currently have no Web subscriber. Failed artifact downloads do not change saved panel counts or prevent other images from loading; periodic refresh keeps retrying missing downloads. Normal progress does not require a manual refresh.

Uncaught job failures can trigger automatic queue redelivery. Completed panels with existing blobs are reused when an unfinished board resumes; a terminal `Completed` board is not automatically replayed even if it contains failed panels.

### Retry or revise one panel

For saved boards with frozen inputs, the Studio panel's **Versions, sélection et nouvelles tentatives par case** area offers targeted actions:

1. **Proposer une reprise payante** of a failed case reuses that failed version's accepted inputs and any saved effective prompt. It creates a one-image Paid proposal that you confirm separately and requests no image for the other panels. A content-safety rejection offers no identical retry and requires a reformulation instead, including earlier technical failures whose prompts were rejected in a later attempt.
2. **Reformuler la case** (up to 4,000 characters) then **Proposer cette reformulation payante** prepare another panel version with the revised scene prompt. This text is used literally, without automatic prompt rewriting; the board's accepted characters, reference bytes, settings, and layout remain unchanged. Your draft is kept while you switch board; other pending edits are not included.
3. Inspect each version's status and whether it is selected. Successful previous artwork remains selected and available while a candidate runs or fails.
4. Explicitly choose **Conserver cette version** (or **Restaurer cette version** for the previous selection) to use a successful version in the board. The worker recomposes from the selected panels without generating images. None is silently replaced by an arriving candidate. After an uncertain response, **Vérifier la sélection sauvegardée** reads the saved selection; nothing is resent automatically.

Only one panel/composition command runs per board at a time. Conflicts ask you to refresh rather than silently overwrite another tab's work. Closing the page does not cancel accepted work; reopening restores version history and selection. If a submission or dispatch was interrupted, refresh the read-only generation history: the Studio observes the saved command and never redispatches a reserved but unconfirmed send (ordinary queue duplicate detection may also delay a repeated dispatch within ten minutes).

Legacy saved boards without retained inputs remain readable, narratable and exportable, but the targeted actions above are unavailable for them; create a new board version to enable targeted panel work. A failed recomposition retains the previous assembled PNG; select the desired successful panel version again to request composition. EPUB export waits for successful composition of the current selection so it cannot silently export the older board.

Stable attempt IDs and durable checkpoints avoid additional artifacts for committed duplicate work and reuse saved PNGs after interruption. They do **not** guarantee exactly-once provider requests or billing: a timeout after the provider accepted a request but before its image was saved can have an uncertain outcome, and retrying may incur another request.

### Edit board lettering

The spatial lettering editor is deliberately retained (decision D4): chat does not place text spatially. On a saved board in the Studio panel, choose **Modifier le lettrage de la planche**; with exactly one panel selected that has artwork, **Lettrage de la case N** opens the editor on that panel. The editor loads on demand. Start a blank layer (**Créer un calque vide**) or explicitly import dialogue retained when the guided board was submitted (**Importer les dialogues approuvés**). Import uses that board’s approved dialogue and speakers, not the current script. Older and free-form boards without retained dialogue start manually. If dialogue exceeds the editor’s limits, import is unavailable rather than truncating it.

Select a panel, add a speech bubble or caption, and edit its text and placement. Positions and sizes are in thousandths of the panel; the numbered boxes show placement and reading order, not the final typeset result. Speech can show a retained speaker name and point its tail to a separate anchor. Font sizes of 10 to 150 are relative to the shorter side of the panel. Use the reading-order buttons (**Lire plus tôt**, **Lire plus tard**) to move blocks earlier or later; later blocks are drawn on top when they overlap. A board supports up to 64 blocks, 16 per panel, 2,000 UTF-16 code units per block and 16,000 across all blocks.

Save explicitly with **Enregistrer le lettrage**, then reopen the same board to resume. Unsaved work is protected: while the layer has unsaved changes, the saved-board selector and **Fermer le lettrage** are disabled and leaving the Studio asks for confirmation. If another save wins, the editor keeps your local edits visible and asks you to reload before saving again. Saving is unavailable while illustration is in progress. After a save the Studio refreshes the lettered PNG, and **Télécharger le PNG** (in **Exporter**) uses the same rendered image of the saved layer on the current composition. If the selected artwork changes, wait for recomposition before downloading the updated result. Without blocks the PNG stays unlettered. Lettering is an optional layer: it does not call a model, queue work, or change the accepted inputs or selected artwork. Individual panel and EPUB exports are unchanged.

The renderer wraps text in the packaged DejaVu Sans fonts, including French accents. Older serif settings fall back to sans serif with a warning; complex shaping and full Unicode coverage are not supported. When the preview reports text cut off by a block (**du texte ne tient pas**), replaced characters, missing artwork, a font fallback or blocks outside the approved text-safe rectangle, the Studio shows **Lettrage à vérifier avant de télécharger le PNG** with one line per block. Adjust the placement or font size and save again. The former manual flag for text baked into a selected panel was retired with the illustration editor.

### Run limits and stage diagnostics

Automatic comic generation has server-controlled model-call, execution-attempt, per-stage retry, and time limits. The same saved budget covers queue redelivery and later candidate-panel corrections; neither retrying a delivery nor reopening the project replenishes it. The time limit includes queue/backoff time. When exhausted, the board saves a plain-language stop reason and keeps already-created artwork rather than retrying indefinitely. Create a new board run if more model work is needed. You can still select and compose successfully saved panel versions without spending model-call budget.

The Studio panel shows a **Budget courant** summary: reserved model calls and execution attempts against their maxima, the absolute deadline and the saved stop reason, with the reminder that reservations are not an invoice and that reopening does not reset them. The detailed per-stage table (**Étapes et limites de génération**) was retired from the Web UI. A stage left processing with an old timestamp may indicate interrupted work; its persisted metadata and run/stage/attempt correlation, still returned by the API, let an operator investigate without reading your story or model prompts. Legacy runs disclose unknown historical consumption.

A reservation may correspond to a failed or uncertain provider request, not an available image. Trace details retain **unknown** provider outcomes and unavailable token usage explicitly. The AI-trace badges and their details are shown read-only in the **Détails et traces IA** author tool (see [Use the author tools](#use-the-author-tools)); they relaunch nothing, and the API still persists and returns the same metadata. Cost remains unavailable: no configured, versioned pricing source backs a monetary estimate. See [durable comic run budgets](architecture.md#durable-comic-run-budgets) for operator settings, rollout, and accounting limits.

### Inspect creative harness execution

The **Exécution du harnais créatif** disclosure (the per-execution summary of the selected board) is shown read-only in the **Détails et traces IA** author tool; it is collapsed by default, relaunches nothing and does not edit the ledger. The ledger itself is unchanged: the API persists and returns each initial-board, panel-candidate and composition execution, including reserved model calls, started attempts and safe stop guidance. Older boards may have no ledger until new work executes (the disclosure is then absent); no historical approval or spending facts are invented.

This additional per-execution ledger does not replace or replenish the shared run budget above; both controls apply. Initial boards permit up to 64 reserved application model calls, targeted candidates 8, and composition 0. Each permits at most 5 started executions across recovery, with a 25-minute deadline per started execution, also bounded by the run's absolute deadline for model work. Counts remain consumed after interruption; they do not represent invoices, token usage, or a project-wide budget. Provider retries reserve another call. Starting a new explicit candidate creates a new bounded execution within the remaining run budget, not a reset of either control.

The `AwaitingReview` status means a usable candidate was saved, not that it has replaced the selected image or passed a creative-quality evaluation. In the Studio such a candidate appears in the panel's version area as **candidate non sélectionnée**; only explicit selection records `Accepted` and queues model-free composition. Persistent failure or exhausted limits cannot silently loop forever. Closing the page does not cancel queued work; worker interruption/deadline recovery retains saved progress.

Snapshot-backed board inputs are bounded: 16,000 characters of shared context, 4,000 per scene/effective prompt, 16 selected identities of up to 2,000 characters each, and 16 distinct references per scene. Oversized new input is rejected rather than truncated. The system does not yet have locked visual-attribute bibles, independent dialogue overlays, an automatic quality gate, an owner stop button, or these execution-ledger limits for book stages. The optional script review in the Studio does not fill those gaps.

## Export as an EPUB eBook

Use **Export as EPUB** (`Exporter en EPUB`) in the Studio's export area (**Exporter** for a comic, **Exporter le livre** for a book). This is an on-demand frontend action: the signed-in user downloads their eBook directly through the authenticated API, without a GitHub workflow or export automation. Finish generation first; the action is disabled while content is incomplete or work is in progress. Keep the page open until the browser starts downloading `<project-title>.epub`. The filename is sanitized automatically.

- **Illustrated books:** reflowable EPUB 3.3 with a title-page cover, project title and identifier, table of contents, chapter prose in saved chapter-number order, and available PNG illustrations. The first available illustration also appears on the cover. Missing optional images do not block export, including books with no illustrations. Every chapter must have saved prose. Plain text, paragraph breaks, and line breaks are preserved; typed HTML is text, not markup.
- **Comics:** fixed-layout EPUB 3.3 with one page per completed composed board, oldest creation time first (identifier breaks ties). All completed board versions in the project are included; terminal failed/canceled attempts are skipped so a successful regeneration restores export. There is no separate curated page-order field. Each page uses the actual PNG dimensions and preserves its aspect ratio and panel layout. Any placeholders already in the composed board remain in the export.
- Both formats include a navigation document and modification timestamp. Language is `und` (undetermined) because projects do not currently store a language. No author name is inferred from the user's account.
- Private images are embedded, not linked to authenticated API URLs. The download is owner-authorized and not cached or saved as another project artifact. Once downloaded, the EPUB is an ordinary unencrypted file: keep it private or share it only deliberately.

An empty project is rejected with a message explaining what to generate. Active comic generation must finish before export, and at least one board must be completed. A missing composed PNG requires regenerating that board; a transient storage error can be retried. Missing book illustrations are simply omitted. If a board completed in another tab, reopen the workspace to refresh its state before exporting.

### Reader compatibility and validation

Fixed-layout support varies. Readers that only reflow text, including some browser EPUB extensions and older e-ink software, may ignore viewport or rendition metadata. Use a fixed-layout-capable reader for comics; text selection, font resizing, and accessible text extraction are not available inside rasterized comic boards. Book text can reflow, but illustration placement and pagination remain reader-dependent. Kindle does not natively open EPUB files; conversion/send-to-device behavior is outside this application's guarantees.

The following is a manual smoke-test checklist, **not a claim that these readers have been tested in CI**. Desktop readers are not available in the automated test environment.

| Reader | Book checks | Comic checks | Validation status |
| --- | --- | --- | --- |
| Apple Books (macOS/iOS) | Open, cover, contents, resize prose, illustrations, offline reading | Fixed-layout viewport, page order, portrait/landscape fit | Manual verification pending |
| Calibre e-book viewer | Open, contents links, chapters without images | Check fixed-layout behavior in the installed version; do not assume conversion preserves it | Manual verification pending |
| Thorium Reader | Open, contents, prose and images | Fixed-layout pages, navigation, aspect ratio | Manual verification pending |
| A fixed-layout-capable reader (Apple Books or Thorium) | — | Compare every exported page with its source PNG and test mixed dimensions | Manual verification pending |

Automated tests check ZIP/container structure, XML encoding, metadata, chapter/board order, embedded assets, owner isolation, cancellation, and both layouts. Optional local EPUBCheck 5.3.0 tests validate representative book and comic files without errors or warnings; they do not export user projects. No EPUB runtime library is added: the API uses .NET ZIP/XML APIs and reads PNG headers without decoding images.

To run the optional validator tests locally, install Java 17 or later, download and extract the [EPUBCheck 5.3.0 release](https://github.com/w3c/epubcheck/releases/tag/v5.3.0), then run from the repository root:

```bash
export EPUBCHECK_JAR=/absolute/path/to/epubcheck-5.3.0/epubcheck.jar
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~Epub
```

Without `EPUBCHECK_JAR`, only the EPUBCheck integration cases are skipped; package/unit tests still run.

## How a panel image is produced

```mermaid
flowchart TD
    Input[Scene prompt and project context] --> Rewrite{Prompt rewriting enabled?}
    Rewrite -->|Yes| Thinking[MAI-Thinking-1 prepares the effective prompt]
    Rewrite -->|No| Original[Keep the original prompt]
    Thinking --> Characters[Resolve accepted snapshot characters or legacy live metadata]
    Original --> Characters
    Characters --> References{Reference images available?}
    References -->|Yes| Sheet[Build a reference sheet and identity guidance]
    References -->|No| TextImage[Text-to-image request]
    Sheet --> EditImage[Reference-guided image edit request]
    TextImage --> MAI[MAI-Image-2.7]
    EditImage --> MAI
    MAI --> Outcome{Outcome}
    Outcome -->|Image| Store[Store private panel PNG and Completed status]
    Outcome -->|Transient failure| Retry{Retries remaining?}
    Retry -->|Yes| Delay[Honor Retry-After; 429 without a delay waits at least 60 seconds]
    Delay --> MAI
    Retry -->|No| Error[Store Failed status and visible error]
    Outcome -->|Permanent failure or content safety rejection| Error
    Store --> Progress[Save panel status; the Studio shows this image on its next saved-status read]
    Store --> Board[Crop to the board slot without distortion]
    Error --> Blank[Use a placeholder in the board]
```

Regular panels request 1024 x 1024 pixels. Full-width slots request 1365 x 768 pixels. Board composition crops to fit the selected slot; preview composition and the generated source image are not identical dimensions.

## Create an illustrated book

1. Open `/studio?type=book` (**Nouveau livre**) or choose the book story type in the idea box, type the source idea and choose **Démarrer et préparer mon livre**. That click consents to one text-only preparation of the plan, characters and chapter scenes.
2. The plan of 1 to 30 chapters is queued with the durable book-planning service and can finish while the page is closed. The **Préparation du livre** card shows its saved status.
3. Review chapter titles, summaries, character events, and continuity notes in the chapter rail and reading view. Ask for bounded plan edits in the conversation ([Work on a book in Studio](#work-on-a-book-in-studio)).
4. Select a chapter and ask for its prose or its illustration. Each is a Paid proposal that you confirm; confirmed prose and image work runs in the foreground in the API, not in a worker.
5. Repeat chapter by chapter, or ask for the remaining images, which is also a separate confirmed proposal.

The prose request includes the current global plan and previously generated chapter prose. This provides context, not a guarantee of consistency. Chapter illustrations use the saved scene and, when present, photos of the characters linked to that chapter. They do not automatically illustrate the complete prose.

### Prepare the book, cast and scenes together

With the book story type, **Démarrer et préparer mon livre** queues one text-only request for the plan, up to six new named characters, their chapter appearances and an illustration scene per chapter. Planning continues after navigation or page closure. No prose or image is generated, and no photo is sent to planning. An empty proposed scene leaves the existing default illustration prompt available. The idea action always plans with characters; for an explicit chapter count, or a plan without characters, use the **Plan du livre** author tool described under [Save, resume, and regenerate](#save-resume-and-regenerate).

The **Préparation du livre** card shows the saved status, the requested chapter count and any saved error and code. Reading or refreshing never restarts a preparation. If kickoff is still waiting to start after one minute, the card can offer **Renvoyer le message enregistré**. This resends the existing request, not a new model attempt, using a fresh delivery ID even when the earlier delivery was dead-lettered. The latest resend is saved before sending; an older send failure cannot cancel it. If sending fails, the error is shown, the preparation remains pending and the same action becomes available again after one minute. If a reserved call's outcome remains unconfirmed after five minutes, the provider may already have executed and billed it. On a book still without chapters, **Autoriser une nouvelle préparation** needs two explicit confirmations and starts a new attempt at the same chapter count. This can incur a second charge. Nothing is retried automatically, and a late result from the superseded request cannot replace the new attempt or overwrite your work.

Invalid output or changed inputs do not partially apply the plan/cast/links or replace author work. Kickoff cannot run over an existing plan. A duplicate completed or terminal delivery does not repeat the reserved call. Photos are optional and cannot guarantee identity fidelity; attach already-uploaded references to characters through the conversation.

### Book and chapter image flow

```mermaid
flowchart TD
    Idea[Studio idea box - book type - Démarrer et préparer] --> Plan[Queue chapter planning]
    Plan --> Worker[Dedicated book-plan job]
    Worker --> Review[Studio polls the saved plan; review chapters and retouch through chat]
    Review --> Save[Author confirms a Paid proposal for the chapter action]
    Save --> Choose{Confirmed chapter action}
    Choose -->|Write prose| Text[API calls MAI-Thinking-1 with plan and prior prose]
    Choose -->|Illustrate| Prompt[Use saved image prompt or construct chapter prompt]
    Prompt --> References[Optional photos of linked characters only]
    References --> Image[API calls MAI-Image-2.7 with optional reference sheet]
    Text --> ProseState[Save prose status, content or error]
    Image --> ImageState[Save image status and private PNG, or error]
    ProseState --> Continue[Review and independently retry unfinished stages]
    ImageState --> Continue
    Continue --> Choose
```

### Save, resume, and regenerate

- **Plan generation:** durable, queued, and read from saved state. A failed or unconfirmed dispatch is recovered only through the explicit card actions above, without creating another project.
- **Plan recreation and chapter count:** the **Plan du livre** author tool chooses 1 to 30 chapters (the current count, or 8, by default) and creates or recreates the chapter plan **without characters**, through the same queued planning route with kickoff off. The queued plan is read every five seconds, and a failed request is not replayed automatically. Replacing an existing plan needs an inline destructive confirmation: the tool warns that titles, summaries, events and continuity are replaced, that saved text, illustrations and prompts stay with the chapter of the same number, that surplus chapters are removed with their content, and that the action cannot be undone there. At the worker level the planning fields are replaced while prior chapter IDs, character links, prose, prompts, image references and stage states are kept by chapter position where positions still exist; a shorter plan removes later chapters from the current plan. Review preserved work for consistency with the new plan. The **Détails et traces IA** book tool lists the plan, prose and image request traces read-only.
- **Prose/image generation:** foreground calls in `BookService`, with no worker. Consent and request correlation are durable, but this is not a full process-loss or exactly-once guarantee. Keep the page open until the request completes; generating the remaining images is not a durable whole-book job.
- **Chapter-prose correction context:** at most two selected or numbered chapters, the first 1,200 characters each; unseen passages are refused explicitly. A whole-chapter rewrite shows its guidance, which is bound to the confirmation.
- **Independent results:** prose and image each have their own status and error. An image failure does not invalidate saved prose, and vice versa.
- **Replacement, not candidates:** a successful book image or prose replaces the saved content. There is no book candidate selection and no version restoration; previous chapter-image versions are not retained by the application.
- **Differences from comics:** some appearance, layout and continuity-review capabilities intentionally differ for books because the existing book execution path does not consume them.
- **Unsaved work:** the Studio changes book text only through proposals (Light changes apply with guarded Undo; larger ones wait for your click), so there are no unsaved chapter fields. Navigation guards protect the lettering layer, unsent reformulation drafts and unsaved comic author-tool drafts. Unsaved browser state is not a durable checkpoint.
- **Reopening:** restores saved content and stage statuses. Interrupted requests may require an explicit retry; there is no automatic whole-book process-loss recovery.

## Interpret failures and outputs

| Situation | Expected behavior or action |
| --- | --- |
| Invalid title, panel count, chapter count, or reference | Correct the input before resubmitting. |
| Board Pending for a long time | Work may be queued or waiting for a retry; use the deployment checks to inspect job executions. |
| Provider HTTP `429` | Image retries wait for the provider's requested delay; this is not necessarily a stuck generation. Exhausted retries leave an explicit failed panel. |
| Blocked comic panel | Read the panel error, revise the request appropriately, and create a new version; do not attempt to bypass safety controls. |
| Board technical failure | An isolated image failure can leave a placeholder in a completed board. Uncaught job failures record a board failure and can trigger queue retries that reuse completed panels. |
| Live notifications unavailable | The Web has no push client: the Studio refreshes active generation status every five seconds. If progress still appears stale, check API connectivity; operators can inspect the Service Bus notification bindings, which currently have no Web subscriber. |
| Book plan failure | Retry planning. The invalid model response does not replace the saved chapters. |
| Chapter prose/image failure | Retry only the affected stage after reviewing its error. |
| Another user's project/artifact identifier | It must not grant access; the API resolves records within the authenticated owner's partition. |

There is no implemented PDF export, collaborative editing, publication workflow, or production support commitment. The persisted status type includes `Canceled`, but there is no user-facing cancellation endpoint.

For operational diagnosis, see [deployment](deployment.md). For storage, queues, endpoints, and trust boundaries, see [architecture](architecture.md).

## Editorial and reliability baseline (E01)

### Fixed evaluation pack and current evidence

The [v1 corpus](../evaluations/comic-baseline/v1/corpus.json) contains **20 fixed synthetic briefs** covering silent storytelling, dialogue, recurring characters, spatial/prop continuity, reveals, dense text, layouts, and deliberate stylistic exceptions. E01-01 through E01-18 use the guided comic route; E01-19 and E01-20 preserve the free-form route. Two original 96 × 96 geometric robot references are embedded as lossless PNG data, with SHA-256 hashes, descriptions, and MIT authorization. They depict no real people or external characters. Initialization extracts upload-ready `pip.png` and `moss.png`; no external image service or conversion is needed.

The [fixed rubric](../evaluations/comic-baseline/v1/rubric.json) anchors **each score from 1 to 5** for story clarity, character identity, continuity, and reading order. Evaluate text fidelity/legibility as annotated findings and evidence for clarity/reading order, not as technical image-generation success. Approved exceptions are part of the brief: silhouettes, dreams, flashbacks, and colored lighting are not automatically defects.

**No live baseline has yet been measured.** The [evidence register](../evaluations/comic-baseline/v1/baseline-status.json) tracks all 20 briefs with explicitly unavailable outputs/configuration/ratings. It is not a completed evaluation report. Approved paid generation, privately retained outputs, independent human ratings, and product-owner decisions remain necessary before closing the live-evidence acceptance criteria. Unit tests, placeholder records, and LLM ratings cannot satisfy them.

Keep v1 briefs, reference bytes, rubric, and procedure fixed for comparisons. Change them only in a new corpus version, with a reason and a new baseline; do not silently repair difficult examples. Model output is nondeterministic even with identical inputs. Every run/repetition gets a new directory and run ID; never overwrite or select only the best attempt.

### Reproduce a run

Prerequisites: the repository's .NET 10/PowerShell 7 tools, explicit approval for paid live model calls, access to an authorized training deployment, and two independent human evaluators. The offline tool requires no Azure credentials, makes no model calls, and changes no application defaults, documents, queues, or contracts.

From the repository root:

```powershell
# Only creates pending records and extracts the two authorized reference PNGs.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 -Initialize

# After collecting evidence, validates run.json and artifact hashes, then emits JSON.
pwsh -NoProfile -File ./scripts/comic-baseline.ps1 -RunDirectory .artifacts/comic-baseline/baseline-001 > .artifacts/comic-baseline/baseline-001/summary.json

# Credential-free regression checks; these are not live quality measurements.
dotnet test tests/MaiImageGenerator.Tests/MaiImageGenerator.Main.Tests.csproj --filter FullyQualifiedName~ComicBaselineTests
```

1. **Freeze configuration.** In `run.json`, record the actual deployed `pipelineRevision` (not the evaluator checkout's automatically captured `harnessRevision`), prompt/image deployment names and actual model versions, resolved SDK/package versions, image parallelism, retry count/base delay, and safety-policy revision. Do not assume Bicep's requested model version is still deployed: automatic model upgrades can change it. Archive a sanitized configuration/package snapshot as a `configuration` artifact for each brief. `sdkVersions` may identify that snapshot. Unavailable settings remain `null`, with the reason in that snapshot; `configurationComplete` then remains false. Never export endpoints, environment dumps, tokens, connection strings, or real account identities.
2. **Use the exact inputs.** Run each brief once in ID order, in English, with prompt rewriting enabled. Use its specified template/panel count. For guided cases enter `story` verbatim as the source description, retain the first scaffold without creative edits, and archive its response. For free-form cases enter `story` as context and the exact `panelPrompts`; do not scaffold. Add each listed reference as a named character using its fixed description and PNG, select those characters on every panel, and keep project metadata unchanged until generation finishes. Record the approved submitted context/style/prompts, character selections, and layout as `approved-input` evidence. If the scaffold violates the brief, retain and annotate it rather than silently correcting it. All non-default controls must be captured in this snapshot.
3. **Retain every outcome.** Use a separate owner-scoped project/board for each brief and archive the first result, including failures, safety rejections, and partial boards. Normal worker/SDK retries belong to that attempt. Any user resubmission is a separately versioned run, not a replacement. Persist the scaffold response, final authenticated generation response, original/effective prompts, panel states/errors, all available source panel PNGs, and composed PNG. Read through the signed-in owner's API; never perform unpartitioned database export or make blob containers public.
4. **Fill the report.** The [run contract](../evaluations/comic-baseline/v1/run.schema.json) defines the initialized fields. `technicalOutcome` is `succeeded` only when every expected panel and the composed board are available and valid; `Completed` with a placeholder is `partial`, not success. Use `failed`, `safety-rejected`, or `canceled` for the corresponding unsuccessful terminal outcomes and preserve a sanitized `errorCategory`. Do not bypass safety or change the brief to obtain a passing sample. Missing/error artifacts and any capture gaps remain explicit in the annotations.
5. **Manifest artifacts.** Store files beneath the run directory, preferably `<brief-id>/…`. Add each to that brief's `artifacts` with `kind`, relative forward-slash `path`, and lowercase SHA-256, obtained with `(Get-FileHash -LiteralPath <file> -Algorithm SHA256).Hash.ToLowerInvariant()`. Never use public URLs, absolute paths, traversal, or symbolic links. The tool verifies hashes without fetching anything. Required evidence includes approved input, generation response, configuration, and, for successful boards, every panel plus the composed board. Raw human annotations, reviewer output, and telemetry have their own artifact kinds.
6. **Rate independently.** Before seeing any generated critique, two humans inspect the delivered board at the same native resolution with the brief/references/exceptions available. Each adds a `ratings` entry with a pseudonymous `evaluator`, the four integer `scores`, and per-dimension `evidence` citing panel numbers. For example, a continuity rationale might be “Panel 3: the parcel changes color after handoff.” Unassessable dimensions use `null` with an explanation, never 0 or a fabricated neutral score. Failed/unviewable samples still get annotations explaining the missing scores. Preserve both raw ratings, differences, and subsequent adjudication in an `annotations` artifact; do not replace them with a consensus-only record.
7. **Validate, freeze, sign off.** Generate the summary, review its pending IDs, configuration gaps, measurement coverage, and all 20 case reports. `pendingEvidenceBriefIds` checks basic evidence presence, not correctness or a release gate. Verify expected image counts, distinct panel contents, actual human provenance, all outcomes, and annotation quality manually. Freeze the final run directory with its manifest, summary, UTC collection window, evaluator protocol version (this repository revision), and approval record in the private evidence store. Update the evidence register only with approved, non-sensitive version identifiers and genuine status; do not commit generated outputs or ratings.

### Stage measurements and unknown values

Populate `scaffold`, `rewrite`, `image`, and `composition` separately for every report:

| Field | Collection and interpretation |
| --- | --- |
| `traces` | Copy the API's `scaffoldTraces` and each panel's `traces`, grouped by `project-scaffold`, `prompt-rewrite`, and `panel-image`. Preserve independently nullable counters and `usageSource`; do not duplicate scaffold traces from both project and board. Composition has no model trace. Keep allowlisted trace metadata, not provider payloads. |
| `requestCount` | Count actual outbound model attempts, including application retries, SDK/transport retries, and redelivery. Supply an unsampled, isolated-run telemetry artifact or another verified counting source in `measurementEvidence`. API reads, polling, notification messages, and local composition are not model requests. Trace length is only `capturedInvocationCount`, not proof of total outbound requests; if hidden retries or capture gaps cannot be resolved, leave the count `null`. |
| `retryCount` | Record verified additional attempts after an initial logical request, including redelivery effects; reference the measurement source. Do not calculate retries as requests minus one for a stage containing multiple panels. The existing image coordinator exposes retry/attempt metrics, but shared or sampled aggregates alone cannot establish one run's exact counts. |
| `wallDurationMs` | Measure elapsed stage time with a monotonic timer or correlated unsampled spans, including waits/backoff and stage work. Image-stage elapsed time spans the batch, not the sum of overlapping panel calls. Keep per-invocation `durationMs` in traces separately. Existing traces do not measure composition or complete end-to-end/queue latency; those require separate timing evidence and otherwise stay `null`. Archive submission-to-terminal/queue timings as telemetry too. |
| `state` | Distinguish `not-run`, `not-applicable`, `completed`, `failed`, `canceled`, and uncertain execution (`unknown`). Free-form scaffolding is deliberately not applicable with zero calls; composition deliberately has zero model calls. Neither implies a zero measured duration. |

Any non-null measurement requires `measurementEvidence`. Zero is valid **only for observed/provider-reported zero or a known absence of calls**, never for missing data. Model response loss may mean an unknown provider outcome and charge, not “no request.”

The reporter emits stage request/retry totals only when every brief has a known count; otherwise totals stay `null`, with known subtotals and coverage counts alongside. Reported token fields are summed independently, only from `provider-reported` values. A `reportedSubtotal` is not a complete total; `completeTotal` remains `null` unless all counted requests have matching trace counters for that field. Never infer total tokens from input plus output or treat estimates as reported usage. Preserve estimates in raw traces, clearly labeled.

Stage p50/p95 use **nearest rank** (`sorted[ceil(p × n) - 1]`) over available executed-stage wall durations, including failed attempts. Publish sample count and executed-report count; partial-coverage percentiles must not be presented as full-corpus latency. No duration samples means both percentiles are `null`. Editorial medians in the summary pool available raw human scores and report their count; they are descriptive only, not the paired-release calculation below.

Cost is explicitly `null`/`unavailable`: neither the application nor this offline tool has an itemized billing import. If authorized billing becomes available, retain its currency, time window, allocation method, exclusions, and source in separate evidence before making a cost claim. Token totals, provisioned capacity, missing counters, and zero known charges do not establish free generation or ROI.

### Blind paired comparison for later releases

This is a **proposed gate for calibration after the baseline**, not an existing result:

1. Freeze a candidate configuration and a comparison plan before inspecting results. Generate one candidate output for **every** fixed brief; retain the frozen baseline outputs rather than regenerating until a favorable pair appears. Additional repetitions must be declared in advance and all reported. Keep layout, references, rewrite setting, display resolution, and other non-treatment variables equal; document unavoidable differences and confounders.
2. An evaluation coordinator assigns opaque A/B labels independently per brief using a recorded random seed, with balanced left/right presentation. Strip pipeline names, generation timestamps, usage, filenames, and critiques from evaluator views. Keep the mapping/seed private from evaluators until their responses are locked.
3. At least two independent humans score both outputs using the same fixed rubric, then choose A, B, tie, or neither with panel-level reasons. They see the source brief and approved exceptions, but not each other's answers or LLM findings. Preserve individual preferences, scores, order assignments, null reasons, and disagreements. A third blind human adjudicates differing preferences; retain the disagreement and adjudication rather than erasing it.
4. Compute one outcome per brief from agreement or adjudication. The proposed preference target is **at least 14 of all 20 briefs (≥70%) for the candidate**. Ties, neither, unassessable pairs, and failed/missing candidate outputs are not candidate wins; never drop them from the denominator. Report technical success separately. Publish both raw-rater and adjudicated preference counts and disagreements.
5. For each dimension, take the median of the two independent ratings for each output/brief, then the median across those brief-level scores for each pipeline. Require no candidate median regression in **any** dimension; also publish median paired differences and rater disagreement counts/ranges. Use the same assessable pairs for both pipelines, disclose missing scores, and mark the gate **inconclusive** if any of the 20 pairs lacks an assessable dimension. Do not hide losses by pooling more ratings for favored cases.
6. Record the human release decision and limitations. Twenty designed examples are a formative corpus, not evidence of general superiority or statistical certainty. Expand the corpus and representation before general quality claims; retain v1 for historical comparison.

### Evaluate critiques against human actionable findings

Reviewers are experimental; this baseline adds no reviewer calls or automatic correction. Never use a model's self-rating or another LLM's score as ground truth.

- Before exposing critiques, two humans independently label observable findings against the actual artifacts and brief. In an `annotations` JSON artifact record `briefId`, stable `findingId`, panel numbers, dimension/category, description, evidence, whether actionable, and a concrete permissible correction. Preserve raw labels/disagreements and adjudicate the human reference set. Approved artistic exceptions and subjective preferences are not actionable defects.
- Run any proposed reviewer on the frozen inputs/output in independent context. Version its model, prompt, configuration, raw critique, latency, request counts, and reported usage in `reviewer-output`/`telemetry` artifacts. This optional stage is not part of the current four-stage baseline totals: report its metrics separately using the same unknown/coverage rules.
- Humans match each atomic reviewer finding to at most one adjudicated actionable human finding (same defect, location, and supported correction). A true positive requires that match; duplicate critiques of the same defect do not create more true positives. Record each reviewer `findingId`, matched human ID or null, the adjudication, and a false-positive category: `unsupported-observation`, `intentional-exception`, `subjective-preference`, `wrong-location-or-character`, `duplicate`, or `unsafe-or-nonactionable-correction`. Newly discovered valid defects require a documented human-reference revision and rescoring of all compared reviewers, not an automatic model-earned true positive.
- Report corpus-level counts and per-brief results: **precision = unique matched actionable findings / all emitted reviewer findings**; **recall = matched human actionable findings / all human actionable findings**. Report unmatched human findings (false negatives), every false-positive category, and disagreements. Zero emitted findings makes precision undefined, not 100%; zero human positives makes recall undefined. Review failure/missing output is explicit, never a successful empty critique.
- The proposed initial precision gate is **≥80%** on all 20 briefs, with recall and false-positive categories also reported. Undefined precision or incomplete evaluation cannot pass. Calibrate thresholds only after the baseline and record the decision; poor recall must remain visible even if precision passes. If the gate is missed, review stays **optional** and automatic correction stays **disabled**. Passing precision alone does not authorize either default extra calls or automatic creative changes.

### Artifact access, retention, and budget decisions

Only the synthetic fixed pack is public. Working `.artifacts/` files are ignored by Git; this is not access control. Use an encrypted, access-restricted evaluation workspace. Read application artifacts only through authenticated owner-scoped endpoints. Keep archived evidence private, owner-scoped, and versioned (for example beneath the existing owner's artifact prefix with a run ID), without introducing a public sharing path or cross-owner queries. Evaluators obtain explicit access through an authorized coordinator, not shared access tokens in reports.

For this evaluation, retain complete private run snapshots through the release decision plus **90 days**, unless the owner approves a different recorded retention period before collection. Record the custodian alias, private artifact locator, access list, retention deadline, and deletion confirmation in the private approval record. Remove working copies after verified archival. At expiry the custodian deletes exports/annotations and uses project deletion to clean up application artifacts; track linked/unclaimed scaffold sidecars separately. There is no automatic evaluation retention job, and application project deletion does not delete downloaded archives. Loss or expiry of evidence must be marked unavailable rather than replaced by invented results.

Before any extra generation/reviewer calls become a default, product owners must record a decision and acceptable **per-stage requests-per-brief and p95 wall-duration ceilings**, measured against this baseline, plus retry/deadline and overall budget limits. `ceilingApproval` stays `null` until that decision exists; its `stages` must name all four current stages with `maxRequestsPerBrief` and `maxP95DurationMs`. Proposed additional stages need their own ceilings and measurement evidence. The reporter records approval presence, **not enforcement or approval validity**. No stage is enabled by this tool, and missing billing data must never be used to infer ROI or justify extra calls.
