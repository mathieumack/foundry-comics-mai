# Functional guide

Language: **English** | [Français](functional-guide.fr.md)

## Purpose and scope

MAI Comic Studio is a training application for discovering Azure services and MAI models through comic and illustrated-book creation. It is not a production publishing tool. Use synthetic, non-sensitive stories and reference images you are authorized to process. Read the [responsible AI FAQ](responsible-ai.md) before a workshop.

Most interface labels are currently French; the harness execution disclosure uses English. This guide uses English descriptions of the implemented actions.

## Navigate the workshop

After an uncertain Studio send, **Vérifier ce tour sans nouvel appel** reads only the recorded turn with that client ID using an authenticated GET. It restores saved events and whether the turn is still pending, without opening a stream, requesting a model, or starting/applying preparation. A missing reservation is reported explicitly; the original message returns to the composer unless you have already entered new text. Only your separate **Envoyer** action sends a new request with a new ID. Repeated verification never creates a turn. Saved preparation consent without an associated job status is shown as uncertain: refresh to recover the exact reserved stage, not to start another preparation automatically.

Optional synthetic rendering previews (`STUDIO_PREVIEW_DIRECTORY`, for example `files\studio-preview`) embed their CSS, background assets and mobile iframe content. They can be opened independently; they do not prove live authentication or generation.

The Studio is always available, following the owner's rollout decisions on 28 December 2026. The [historical model evaluation remains NO-GO](assistant-studio-intent-evaluation.md); availability is not a new passing evaluation. Studio supports saved-text reads and preparation for both formats, bounded comic and chapter edits, and author-confirmed comic/book generation; it cannot inspect images. **Atelier classique** and the book workspace remain available for full editing. No editor has been retired.

When the authenticated capability lookup succeeds, primary creation links and project cards open Studio for both comics and books. **Créer dans l'atelier classique**, a project's **Atelier classique**, or `/new` remains available for the classic path. A failed capability request is reported and keeps navigation on classic editors; a direct unavailable Studio still links to the classic project or wizard. Studio has no administrator disable setting: it is always available once authenticated, as described in the [deployment guide](deployment.md#studio-rollout-and-product-gates).

`/studio` offers an idea box without wizard fields. The title comes from the leading sentence (capped at 80 characters); explicit manga or watercolour wording selects that style, otherwise clear-line style is used. The initial layout is always a six-panel page in this phase. These choices are announced, not hidden model decisions. **Start and prepare** consents to the original idea's text preparation, not image generation. If navigation/reload happens before a turn was reserved, the saved idea offers an explicit preparation button; an uncertain turn can only be checked using the same client ID, never automatically reissued as a fresh paid request.

`/studio/{projectId}` displays saved storyboard text, missing-photo chips and available artwork independently of pending panels; books display a chapter rail, selected chapter's saved prose, context chips and authenticated illustration. Click a character, panel or chapter to add context; type `@` plus a character's exact name, or choose it in the mention control. At most eight selections are sent. The dock includes quick replies and dictation. On narrow screens it becomes a keyboard-operable peek/expanded bottom sheet. Narration opens without autoplay; PNG and EPUB exports reuse authenticated downloads. **My stories** and **Classic workshop** remain available.

The conversation survives navigation/reload through the owner-scoped project document, not browser storage. Progress cards refresh from the durable preparation checkpoint; a completed kickoff is applied only with previously saved author consent. Use **Refresh conversation and preparation** after a disconnected stream or failed refresh. Erasing the conversation requires confirmation and does not cancel or undo preparation. A failed or uncertain dispatch is not automatically retried. Only synthetic rendering/lifecycle checks are performed here; a live idea-to-prepared-comic smoke test is not authorized or verified.

### Retouch a comic by chatting

Select a panel or character, then ask for a full text replacement, shorter dialogue, a more visual scene, a stronger ending, an appearance description, a cast addition/rename/link/removal or an available layout. For example: “Use a high-angle shot in panel 1”, “Shorten the dialogue in this panel”, “Lea has red hair; keep her blue jacket”, or “Add a cat named Pixel”. Dialogue intent replacements are limited to 200 characters; general text/guidance to 600. Outfit and expression replacements each keep the existing 160-character limit and preserve the other appearance fields. Create written character guidance first if it is missing. Ambiguous requests produce one question and context quick replies, never a guessed edit.

Each change card shows its target, before/after fields, impact and saved state. Only Light changes for which the server policy returns **ApplyWithUndo** apply immediately. Positive artwork impact, unknown impact, layout changes and character removal wait for **Appliquer**; removal explicitly lists affected cast/dialogue links. **Refuser** rejects a pending proposal. **Annuler** uses guarded Undo; newer dependent/external edits can refuse Undo rather than overwrite work. The history drawer retains applied, undone, rejected and stale changes. It is separate from conversation: clearing chat does not erase the journal or undo edits. At most 64 changes/256 KiB are retained; oversized changes fail before application rather than lose Undo.

Use the composer attachment control to upload an authorized PNG/JPEG, then select a character and request attachment. Only the upload ID reaches the assistant, not file bytes or a photo analysis. Check that the reference and written description agree: the assistant cannot detect pixel-level contradictions. Undoing attachment or removing a character never deletes the uploaded asset.

Text/appearance edits do **not** regenerate or select images. Outdated badges warn when saved artwork no longer matches edits; unknown provenance is not zero impact. **Apply and regenerate** applies the edit first, then opens a separate paid proposal; it never starts images by itself. “Check continuity” reads only saved continuity facts and discloses missing/stale facts. “Review script” reads current findings; if none exist, the separate **paid review** button requires your explicit click. Accept/ignore findings only through their buttons; a finding is advice, not a script edit or approval.

### Confirm illustration and keep a version

Ask “Create the board” or “Regenerate panels 1 and 2”, or use the illustration controls. The assistant creates a **Paid proposal only**, including the exact number of images, saved revisions and budget state. Review the scope and click its confirmation control: only this click approves the storyboard and starts the existing guided-generation/targeted-attempt path. No price or delivery time is promised. A stale proposal blocks; refresh and request a new proposal rather than silently illustrating changed inputs.

New board creation retains the current saved script, placements and applicable visual guidance. Targeted candidates retain the board's frozen cast, photos and visual bible. If those changed, create a new whole board instead; the confirmation shows its full image count. Retry a failed case with frozen inputs, or enter a revised prompt, create a proposal and explicitly confirm it. Content-safety rejection requires an appropriate reformulation, not an identical retry. Existing attempts/calls/deadlines remain cumulative; an unknown/exhausted budget does not reset itself.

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
| `/` | Authenticated creative workshop; primary creation opens Studio after a successful capability lookup. |
| `/projects` | Private library; comic and book cards prefer Studio after a successful capability lookup. |
| `/studio`, `/studio/{projectId}` | Idea box for either format, or the selected project's assistant and saved comic/book reading surface. |
| `/new`, `/new?inspire=true` | Explicit classic three-step wizard, including the classic inspiration box. |
| `/new/book` | Existing three-step wizard with Book selected. |
| `/projects/{projectId}` | Explicit classic comic workspace with shared characters and board versions. |
| `/projects/{projectId}/book` | Book workspace with a chapter navigator and active chapter editor. |
| `/boards/new` | Free-form comic generation outside the guided wizard. |

Sign in with Microsoft Entra ID before using the workshop. Project metadata, reference images, generated panels, boards, and book illustrations are accessed through the authenticated API. There is no public artifact-sharing workflow.

Light/dark themes follow the browser preference initially; an explicit selection is stored locally. Library artwork indicates the project format and is not an AI-generated project cover.

## Functional overview

![Functional workflow: private story library, comic scenes with per-image updates, and book planning followed by explicit chapter actions](images/functional-workflow.svg)

The [editable Excalidraw source](images/functional-workflow.excalidraw) accompanies this overview. Detailed processing flows below distinguish what continues in the background from actions that require keeping the book editor open.

## Dictate text in comics and books

When enabled in a supported browser and Azure region, **Dicter** appears beside the shared wizard idea (comic or book); comic script idea, narrative promise, ending, visible action and dialogue; and book chapter summary, character events, continuity, prose (**Votre texte, toujours modifiable**) and illustration prompt. Titles, character names, chapter counts, comic image prompts and lettering are not dictation targets.

Browser support requires a secure origin, AudioWorklet and native undoable text insertion. Otherwise the control is hidden and manual typing remains unchanged.

Place the caret or select text, then activate **Dicter** with the mouse, Enter or Space. It is a toggle: activate **Arrêter la dictée** to finish. Recording shows an elapsed timer and text indicator. A polite announcement warns at 4:30, and capture stops automatically at five minutes. Only one recording/transcription can run at a time. The microphone is stopped before the upload.

MAI-Transcribe inserts readable text at the caret, replacing only the selection, and returns focus to the same field. The normal Blazor/Radzen binding receives the edit. **Ctrl+Z** removes the insertion through the browser's native undo stack; review recognition errors before saving. An existing `maxlength` is respected, with a warning when the transcript is truncated (the wizard idea allows 12,000 characters). Chapter prose has no new artificial text limit. Dictation never saves, prepares, approves or generates anything: use the existing separate actions afterwards.

Microphone refusal, missing microphone/silence, quota and temporary service failures have specific French alerts; typing remains available. On a recoverable failure, choose **Réessayer la transcription**, respecting any `Retry-After`, or **Abandonner**. The recording stays only in browser memory for at most ten minutes and is discarded on success, abandonment, chapter/component removal or navigation. Unsupported browsers or disabled dictation hide the control without changing typing. See [privacy](responsible-ai.md#what-data-does-dictation-process) and [deployment](deployment.md#speech-dictation).

## Listen to a board, panel, or book chapter

In Result, **Écouter la planche** reads the saved board in panel order; **Écouter la case N** reads only the selected panel. The full-screen viewer has the same controls. **Mettre en pause**, **Arrêter**, and **Vitesse** (0.75×, 1×, 1.25×, 1.5×, 2×) control playback without another synthesis request. Only the speed preference is remembered in browser storage. Nothing plays automatically.

**Lire la transcription** exposes the exact spoken text without requiring audio: panel heading, approved depicted instant and visible action, then captions and dialogue in lettering order, with known speaker names. If the script has changed since board approval, the description uses the saved author's panel prompt, never a later script or the system's effective image prompt. The current panel/clip has a textual highlight and `aria-current`; images are linked to their text alternatives. Closing the viewer restores focus and stops playback.

For a book, **Écouter le chapitre** in **Le récit** reads the heading and the selected chapter's **saved prose**, split into clips of at most 4,000 characters without cutting words. Summary, continuity, character events and illustration/prose prompts are not read; illustrations are not described. Save pending edits first. Empty, unsaved or currently generated chapters explain why playback is disabled. A chapter beyond 30,000 normalized characters cannot be narrated.

French alerts distinguish stale content (reload the board/chapter), throttling (wait), browser playback refusal (click again), and temporary unavailability. The transcript remains available when audio is disabled or fails. Changing chapter, navigating, removing the player or `pagehide` stops audio and releases transient clips/object URLs. There is at most one clip prefetched ahead; replay reuses clips only in the current browser session.

The visible **Voix de synthèse (MAI Voice), générée par IA** notice identifies a synthetic voice. MAI-Voice is a public preview without an SLA, not recommended for production. There is no browser-voice fallback, persisted audio, image analysis, or extra narration-writing model call. See [privacy](responsible-ai.md#what-data-does-narration-process) and [deployment](deployment.md#speech-narration).

## Create a comic

1. Start a new story, enter the idea, and select the comic format.
2. Choose [**Prepare everything with MAI** (`Tout préparer avec MAI`)](#prepare-everything-with-mai) for a background script, cast and initial storyboard, or **Open my script** (`Ouvrir mon scénario`) to write manually without a model call. The wizard's context remains art direction (style and optional visual notes), not a legacy prompt scaffold.
3. In **Story** (`Histoire`), write and save the script independently of artwork, or [prepare a proposal in the background](#prepare-my-comic-in-the-background). Under **Characters** (`Personnages`), add named project characters and optionally upload PNG/JPEG reference images.
4. For a guided board, continue to **Storyboard** to [draft the layout](#draft-a-storyboard) from the saved script, then explicitly approve and illustrate that revision.
5. To work free-form instead, open **Board to illustrate** (`Planche à illustrer`), choose a layout, edit or reorder panel prompts, and select the characters. Changing the layout rebuilds the slots. Neither the script nor the editorial storyboard updates these prompts automatically.
6. In free-form mode, choose whether to rewrite prompts, then select **Illustrate in free-form mode** (`Illustrer en mode libre`). Free-form submission does not require a script or approval.
7. In **Board to illustrate**, follow per-panel progress: the selected illustration and layout thumbnails update as each image becomes available, without waiting for the composed board. Changing the selected panel remains your choice.
8. Inspect effective prompts and any panel errors. **Result** (`Résultat`) shows the assembled PNG after composition; download available panel PNGs and the composed board PNG.

Character references guide identity but do not guarantee visual consistency. New submissions freeze the reviewed prompts, context, layout, selected character names/descriptions, reference bytes, and generation settings before queueing. Later character edits or reference replacement/deletion apply only to future submissions. Saved versions display their accepted character selections. Legacy versions without a snapshot keep historical live-metadata behavior and do not claim frozen inputs.

Accepted runs retain private copies of their references until permanent project deletion; removing a source character/reference does not erase those copies. Generation detail responses expose run/attempt IDs, deployment/template versions, settings, and reference content hashes for correlation, without private blob paths. Unknown actual model versions remain unknown. Reproducible inputs do not promise identical model output; provider upgrades and model nondeterminism still apply.

### Prepare everything with MAI

At the comic wizard's final step, **Tout préparer avec MAI** creates the project and starts one durable, text-only `Kickoff` preparation on the existing preparation queue. You can leave and reopen the project: the same stage is retrieved, with automatic refresh while it is pending and **Refresh status** (`Actualiser l’état`) when needed. No photos are sent to preparation. It requests one creator proposal and at most one format repair, not alternatives or optional review. Text calls may be billed; **no image request is made before the final illustration action**.

For this action, the idea is limited to 10,000 UTF-16 code units and the encoded preparation input to 32,768 bytes. The wizard displays the current encoded size: the idea is counted twice alongside the brief and visual context, and some scripts require more bytes. Shorten the idea or visual notes if the budget is exceeded. These limits do not change book planning or manual comic creation.

The worker prepares named characters and a script proposal. When the stage completes and there are no unsaved local edits or conflicting operations, the workshop automatically asks the API to apply it atomically: new characters, script revision 1 and **unapproved** storyboard revision 1. This only succeeds while no script or storyboard has been saved and the saved context and full existing character ID/name set still match. No partial cast is left after failure. The initial storyboard follows the wizard's template and saved reading order, includes framing and provisional text areas only where dialogue exists, and creates neither a visual bible nor continuity facts. It is an editable starting point, not a quality-approved story.

Before any board exists, a card **above the workshop tabs** shows preparation progress, then **Your comic is ready to illustrate** (`Votre BD est prête à être illustrée`). From that card:

1. Choose **Read the script** (`Relire le scénario`) or **Adjust the storyboard** (`Ajuster le storyboard`) to inspect the saved text and layout.
2. Edit character names and choose **Save name** (`Enregistrer le nom`). Each character lists the panels where they appear or speak.
3. Optionally upload PNG/JPEG references through the existing upload control (up to four files per upload, 10 MiB per image). These photos are used only as references for the later illustration, not for text preparation.
4. Choose **Illustrate the board** (`Illustrer la planche`). This explicitly approves the displayed script/storyboard revisions, then submits the existing guided illustration flow. Missing photos are not a blocker: an inline confirmation names the characters without photos and warns that their appearance may vary; choose **Illustrate anyway** (`Illustrer quand même`) or add photos first. Without missing photos, one click performs approval and submission; approval itself calls no model.

Unsaved names or editor changes, running operations and stale revisions disable illustration with visible reasons. Save or discard edits, ensure the storyboard matches the saved script, and **Reload revisions** (`Recharger les révisions`) when requested. An unconfirmed submission requires checking existing boards before another approval/submission. Once a board exists, the card disappears and the submitted board opens the existing **Result** tab, with its normal progress, completeness alerts and downloads; that result experience is unchanged.

Failed, refused, expired, unknown and stale preparations preserve the project's cast, script and storyboard. Unconfirmed/delayed dispatch can explicitly resend the **same** eligible stage; it is not a new text attempt. **Retry** (`Réessayer`) after an unapplied terminal stage can start a **new bounded stage** only while no script or storyboard is saved (revision 0). An `Unknown` attempt may already have been billed; retrying can incur further text calls. A completed apply is remembered and is not reapplied over later edits. If unsaved work prevents application, preserve or discard it deliberately before **Apply preparation** (`Appliquer la préparation`); saved work is never overwritten. See the [creator contract](comic-script-creator.md#wizard-kickoff-preparation) and [recovery/budget limits](architecture.md#background-comic-preparation).

The manual creator, manual storyboard, free-form editor and legacy prompt-scaffold path remain separate and available; Kickoff does not synchronize their prompts or request automatic review.

### Save an editable script

The brief starts with a general audience, adventure tone, the chosen length (six panels by default), and left-to-right reading. Edit the story promise and ending, then open each scene to describe the character's goal, obstacle, and what changes. In each panel, describe a single instant, the visible action, and what the reader should understand. Framing, character positions, continuity, transitions, and separate visual notes are optional. Add dialogue as ordered lines with speakers selected from the project's characters. An unspecified dialogue is distinct from a panel explicitly marked silent.

Save the script in **Story** and reopen the project to pick up the latest saved revision. Each scene needs at least one panel, and the total must match the selected format: a three-panel strip, a five-panel dynamic page, a six-panel page, or a custom length of one to eight panels. Move panels within or between scenes without losing their dialogue or character associations. A stale save is rejected; reload to discard your unsaved changes and see the latest saved version. To delete a character used by the script, first remove their appearances and dialogue references and save.

Older prompt-only boards open as before. If the project has no saved script, open one of its boards and choose **Story → Adapt this board** (`Adapter cette planche`). Adaptation copies saved prompts into the separate visual note fields and carries over available character IDs. It leaves missing positions, story facts, and dialogue unspecified; it does not modify the board. `/boards/new` remains available for free-form prompt-only generation.

### Prepare my comic in the background

This manual Creator-stage action is distinct from the wizard's [Kickoff](#prepare-everything-with-mai). In **Story**, choose **Prepare my comic** (`Préparer ma BD`) to request one text-only proposal from your brief and selected project characters. If there is no draft yet, it uses the project's starting idea and format. To change the brief or enter a missing idea, open the script editor first.

You can leave and return to **Story**: it retrieves the same pending or finished preparation without submitting another request. Progress refreshes automatically while the page is open on **Story**; choose **Refresh preparation** (`Actualiser la préparation`) if needed. If dispatch is unconfirmed or delayed and retry becomes available, **Retry dispatch of this preparation** sends only the same stage. Failed, expired, unknown and stale stages are shown explicitly. A terminal stage is not restarted on that revision; continue editing or save a newer revision before preparing again.

Open the prepared proposal and explicitly choose to replace the displayed draft. Unsaved changes require an additional confirmation; newer saved revisions make old results inapplicable. Save the script yourself, then choose **Continue to storyboard** (`Continuer vers le storyboard`). You can stop at the model-free storyboard: preparation does not request optional review, approve the storyboard or generate images.

### Request script proposals

In the script editor, enter the idea, format/length, audience, tone, and reading direction, then select any project characters to include. **Propose a script** (`Proposer un scénario`) requests one structured proposal with a story promise, ending, scenes, panels, and dialogue. **Request two variants** (`Demander deux variantes`) explicitly requests two alternatives to the first proposal. This uses the text model, not image generation or the older prompt-only scaffold.

Inspect the proposal before choosing **Replace the draft with this proposal**. That action replaces only the displayed draft; save explicitly to replace the saved script. No proposal silently overwrites your work, submits a board, or updates storyboard prompts. Invalid output gets at most one format-repair request; a refusal or persistent failure leaves the existing draft available. A stale revision requires reloading. These foreground calls are outside the comic board run budget and execution ledger; they are not evidence of calibrated story quality.

See [script creator and reviewer](comic-script-creator.md) for request contracts, preview lifetime, and the separate offline reviewer-evaluation procedure.

### Request optional editorial advice

Save your script, then open **Optional editorial review** (`Relecture éditoriale facultative`) and choose **Ask AI for advice** (`Demander l’avis de l’IA`). You may supply up to 800 characters describing intentional creative choices. Review is an explicit, foreground text-model call on the saved revision in separate context, not an automatic illustration gate or an image inspection.

Up to eight located findings can address redundant panels, scenes without change, skipped action, premature reveals, explanatory dialogue, or ambiguous reading order. Each gives a rationale, optional local edit, severity, and indicative confidence. Confidence is an uncalibrated model judgment, not a measured probability. Intentional silence, repetition, ambiguity, flashbacks, and delayed information are not automatically defects; unspecified fields are unknown.

Accepting or rejecting advice records your decision without applying edits, approving the story, or generating images. Make any desired changes yourself and save. No findings does not certify quality; an unavailable/failed review is not an empty successful review. You can continue without advice. A saved review is reused for the same script revision and exception notes; changed notes or stale script/review revisions can return a conflict. The project keeps at most 20 reviews; reaching that limit does not block editing or generation. This advisory history is separate from the harness's explicit panel-candidate selection and is outside the board budget/ledger. No automatic correction or autonomous quality approval is implemented.

### Make targeted editorial changes

Save the script, then open **Targeted editorial actions** in Story. Select a scene and, where needed, a panel. **Make this scene more visual** proposes changes only to the active visual description of panels in that scene (image prompt, visible action, or depicted instant, in that order). **Shorten dialogue** works on existing lines in one panel, preserving their speakers and order. **Strengthen the ending** is available on the final panel only: it can change the script’s ending summary and that panel’s visual description. None of these actions adds, moves, or removes panels. Each proposal is a separate, optional text-model request, not a writing-quality check.

Review the rationale, before/after values, storyboard approval impact, and named boards/panels before choosing **Apply to saved script**. A new script revision makes an approval for the previous revision stale. The artwork list compares the original accepted visual inputs of up to the 25 newest boards for which the source revision and panel mapping are known. Legacy, free-form, and other-revision images with insufficient evidence are marked unknown. A visual input change is not a judgment about the selected artwork. Dialogue and ending-summary-only edits do not change the visual inputs. Applying or rejecting never regenerates images or changes accepted inputs, selected artwork, or lettering.

**Undo last editorial action** restores the preceding text as a new revision, even after reopening the project, as long as no other script save has superseded that action. It does not reactivate an old approval. If another save or a changed impact makes a proposal stale, the editor reports the conflict instead of replacing visible text; reload the saved script or refresh the preview as appropriate. Rejecting a proposal is local and saves nothing.

**Check this scene’s continuity** reads the existing deterministic [continuity rules](#record-panel-continuity) and any saved exceptions for that scene and revision. It uses no model and does not change approvals, facts, or exceptions. Missing or stale facts are not a clean bill of health; to update them, use the continuity editor.

### Draft a storyboard

Save the script, then open **Storyboard → Storyboard draft** (`Brouillon du storyboard`). The preview shows relative panel sizes and numbers slots top to bottom, following the saved left-to-right or right-to-left reading direction within each row. Select a panel to view its dialogue, move it earlier or later in the layout, add framing notes, or mark a provisional text-safe rectangle. Dialogue, script framing, and reading direction are still edited in **Story**. Text-safe rectangles are not rendered lettering.

When switching templates, review the proposed mapping before applying it. Panels keep their relative reading order; smaller templates may leave panels unplaced. The editor names the panels that will be removed and asks you to confirm explicitly. Cancel to leave the draft unchanged. Confirmed removals affect the storyboard, not the script; unplaced script panels can be added to empty slots later. For seven- or eight-panel scripts, the Standard draft layout uses the existing two-column fallback. Save explicitly to persist the draft.

The storyboard shows its own revision and the saved script revision it uses. If the script changes, review a proposed mapping to the new revision before saving again. Surviving panel IDs retain their storyboard notes and text-safe areas. A stale save never replaces a newer draft; reload to open the saved version. Preparing, previewing, editing and saving the storyboard makes no model requests, queues nothing, and does not approve any work.

Choose **Suggest pacing variants** (`Proposer des variantes de rythme`) to compare Fast, Suspense, and Emotion options. These rule-based suggestions use the current saved storyboard’s order if it matches the script revision, or the saved script’s order otherwise. Select an option to see its panel count, suggested framing, silent beat and reveal placement, and compare the original sequence with the proposed layout in your reading direction. Unmapped panels are listed explicitly, including any panels already unplaced. The suggestions do not infer which story beats are essential or change dialogue.

To save a variant, first save any edits in the script and storyboard. Use the slot selectors to place an unmapped script panel in an empty slot or replace a proposed panel. Review the updated reading order and confirm exactly the panels still without a destination, including any panel displaced by a remap. This removes their placements, framing notes and text-safe areas from the storyboard only; the script, including dialogue, stays intact. Then choose **Apply this pacing variant** (`Appliquer cette variante de rythme`). If another save makes the preview stale, reload the saved storyboard and request options again. **Dismiss variants** (`Écarter les variantes`) saves nothing.

**Undo the last pacing variant** (`Annuler la dernière variante de rythme`) restores the previous saved storyboard (or the absence of one) while the applied script and storyboard revisions are still current. Applying and undoing advance the saved revisions without restoring or granting approval. To send a guided board afterward, approve the new storyboard first. Previewing, applying and undoing do not alter accepted board inputs, selected artwork or the separate lettering layer, call a model, or queue work.

Choose **Approve this revision** (`Approuver cette révision`) to approve the saved script, mapping and layout. Resolving editorial findings is not approval. Saving changes to the script or storyboard requires approving the current pair again. Approval makes no model calls. **Illustrate the approved storyboard** (`Illustrer le storyboard approuvé`) is a separate action that queues only the placed panels, preserving their reading direction and leaving unused slots blank. Each placed panel needs a saved visual prompt, visible action or depicted instant (used in that order). The API adds saved script framing and storyboard framing notes and uses the characters selected in the script. It does not rewrite prompts or use structured dialogue or free-form context. Where the prompt limit allows, it requests artwork without text and an uncluttered area in the planned text-safe rectangle, if present. The image model may still include unwanted text or ignore the area.

The guided illustration section lists placed slots missing a visual description and disables submission until they are fixed. Open the script, fill one of those fields for each listed panel and save it; update and save the storyboard for the new script revision, then approve it again.

An approval authorizes one submission. If the request is stale or already used, reload the storyboard. If an upload or queue attempt failed or the response was lost, check the project’s boards before explicitly approving another submission. Open the saved board to monitor images and see its original script/storyboard revisions; later edits do not change its accepted layout or inputs.

### Record panel continuity

Open **Storyboard → Continuity** (`Continuité`) after saving the script. Pick any script panel, even if it is not placed in the storyboard. For each of **Before the panel** and **After the panel**, record only what is known: location, time, visible characters, their on-screen left/right positions, gaze, movement, outfits, and held props. Characters come from the project; locations and props come from the saved visual bible. No fields are filled from prose or canonical guidance. Leave an unknown inventory unspecified; selecting **Record held props** and leaving every prop unchecked explicitly records that the character holds none.

Save to compare the saved **after** facts with the **before** facts of the immediately following panel in the same scene. Warnings name both panels and show explicit prop loss, outfit changes or movement reversals; missing facts do not count as contradictions. For a deliberate crossing, time jump or other intended transition, explain that warning and save the exception. The warning remains visible with your explanation, which you can edit or remove.

Reopening shows the saved facts and current explanations. Changing saved facts invalidates previous exceptions. If the script or bible advances, prior warnings and explanations no longer apply: review the retained facts for surviving IDs and save again. If another save wins, reload the saved version before retrying.

A new guided submission freezes applicable saved facts for each placed panel. If those facts are out of date, review and save them against the current script and bible before submitting again. Facts for omitted panels, warnings and explanations are not sent to the image model. Saving continuity does not edit the script, change approval, queue illustration or change any earlier run; retries continue to use the accepted facts. You can still submit without continuity, and free-form boards do not use it.

### Save and use a visual bible

Open **Story → Visual bible** (`Histoire → Bible visuelle`). Add project characters with canonical appearance, distinguishing details, outfit and expression notes. Add named locations, props, palettes or styles with their own visual constraints. You can link up to four existing images per entry from uploads already attached to this project's characters; create or attach uploads in **Characters**. A bible holds up to 32 entries. Saving or reopening it does not call a model. Each entry keeps its ID and gets a new version when its notes or image links change. If a save conflicts, reload the saved bible before applying your changes again.

After approving a storyboard, choose **Choose guidance from the bible** (`Choisir des repères de la bible`). Expand each applicable panel, tick up to four entries, and choose **Illustrate with selected guidance**. Canonical character entries are only available for panels where that character appears in the saved script. Each panel can use at most 16 distinct images, including its existing character references. The accepted board displays the selected entry versions and uses their exact text and retained image bytes for later attempts, including prompt revisions. Unchecked entries do not contribute guidance; leaving everything unchecked or using free-form illustration preserves the existing behavior.

If the bible has changed, reload the storyboard and refresh the guidance, then review and select again. A missing, detached or replaced upload must be corrected before illustration can be queued; return to the bible to remove or update its link. Editing the bible never regenerates artwork or changes a selected panel version. Visual guidance is not a guarantee of model consistency.

On a saved project board, open **Result → Aller plus loin → Impact de la bible visuelle**, then use **Vérifier les cases**. The report compares only the entries and linked uploads retained for that board, using the last saved bible rather than unsaved edits. It identifies affected panels, shows accepted and current entry versions when available, and lets you inspect the accepted and observed fingerprints for a changed image. An unrelated edit does not flag other panels. Older or incomplete snapshots show **unknown**, not “unchanged.” Run the check again after a save to get a new comparison. Checking does not change approvals, snapshots, selected artwork, or start generation. Existing panel retries and prompt revisions still use their original guidance; to use updated guidance, explicitly submit a new guided board with a new approval.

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
    Wizard[Tout préparer avec MAI] --> PrepQueue[Existing text preparation queue - Kickoff]
    PrepQueue --> Proposal[Worker checkpoints cast and one script proposal]
    Proposal --> Apply[Clean workshop requests atomic application]
    Apply --> Ready[Saved cast, script and unapproved storyboard - no images]
    Ready --> Review[Read, edit and save text, layout and optional photos]
    Review --> Final[Illustrer la planche - confirm named missing photos if needed]
    Final --> Approve[Approve displayed revisions and submit guided board]
    Approve --> Validate
    Idea[Describe and review the story] --> Edit[Edit layout, panels and characters]
    Edit --> Submit[Submit a free-form board version]
    Submit --> Validate{API validation succeeds?}
    Validate -->|No| Correct[Show error and correct inputs]
    Correct --> Edit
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
    Save --> Notify[Notify the owning user's workshop]
    Placeholder --> Notify
    Notify --> Scenes[Refresh saved status and render each available scene and thumbnail]
    Scenes -.-> Poll[While active, refresh status every 5 seconds even without push]
    Notify --> Settled{All panel tasks settled?}
    Settled -->|No| Other[Other panel tasks continue]
    Settled -->|Yes| Compose[Compose and save board PNG]
    Compose --> Completed[Mark Completed and retrieve artifacts through API]
    Poll -.-> Scenes
    Worker -->|Uncaught job or persistence failure| Failed[Save board failure and allow queue redelivery]
```

Processing and output completeness are separate. The existing processing states (`Pending`, `Processing`, `Completed`, `Failed`, `Canceled`) retain their meaning: a board can be `Completed` while individual panels are `Failed`. Those slots contain placeholders; completion does not mean every scene produced an image. An isolated panel failure does not cancel other panels. The separate [creative harness](creative-harness.md) records execution limits, candidate review and intervention without changing these processing states.

The **Result** tab starts with a compact status strip, followed only when needed by author-facing alerts, then the composed board or live generation stage. A partial six-panel board with four images and two failures is labeled **Planche incomplète** with **4 cases illustrées · 2 en échec**; empty slots remain in the composed PNG. Completeness describes artifact availability, not image quality or editorial approval. Explicit selection of a panel candidate is tracked separately; whole-story editorial approval is not implemented. On project boards, lettering, visual-bible impact and operator details are kept in collapsed sections under **Aller plus loin**. These diagnostics are not shown on other tabs.

- **Queue waiting:** the API has saved `Pending`; processing has not started.
- **Provider throttling:** a panel's saved diagnosis indicates the provider request limit, including automatic retry waiting. After retry exhaustion, it suggests trying a new version later.
- **Technical failure:** a fixed, safe explanation suggests generating a new version.
- **Content-safety rejection:** the affected panel explicitly asks you to review the scene and references before creating a new version. Safety controls are not bypassed.

Available illustrations remain visible in Storyboard, with an individual **Download panel** action, even when other panels or board composition fail. The assembled PNG remains downloadable when available, but may contain placeholders. The Result alert names failed panels, preserves the existing per-panel status and safe error text in **Comprendre les échecs**, and links to the first affected scene. Historical records without a saved issue category use a generic technical-failure explanation rather than exposing old provider details.

Board generation continues if the page closes. Reopen the project or generation to retrieve the same durable completeness, counts, and panel diagnoses. Both started and completed progress events only request an API refresh; they cannot change the diagnosis themselves. A notification can arrive before the latest image/status is visible, so the frontend performs bounded refresh retries and explicitly renders each downloaded image. While a board is pending or processing, a five-second status refresh also recovers missed events and detects final composition. Failed artifact downloads do not change saved panel counts or prevent other images from loading; periodic refresh keeps retrying missing downloads. Normal progress does not require a manual refresh.

Uncaught job failures can trigger automatic queue redelivery. Completed panels with existing blobs are reused when an unfinished board resumes; a terminal `Completed` board is not automatically replayed even if it contains failed panels.

### Retry or revise one panel

For saved boards with frozen inputs, the scene editor offers targeted actions:

1. **Retry a failed panel** reuses that failed version's accepted inputs and any saved effective prompt. It sends no image requests for the other panels. A content-safety rejection instead requires an appropriate user revision; unchanged safety retries are unavailable, including earlier technical failures with prompts rejected in a later attempt.
2. **Create another panel version** freezes the revised scene prompt. This text is used literally, without automatic prompt rewriting; the board's accepted characters, reference bytes, settings, and layout remain unchanged. Other unsaved board edits are not included.
3. Inspect the panel's version history, including independent progress/failure and safety guidance. Successful previous artwork remains selected and available while a candidate runs or fails.
4. Explicitly **select a successful version** to use it in the board. The worker recomposes from the selected panels without generating images. You can later select a previous successful version again; none is silently replaced by an arriving candidate.

Only one panel/composition command runs per board at a time. Conflicts ask you to refresh rather than silently overwrite another tab's work. Closing the page does not cancel accepted work; reopening restores version history and selection. If submission or dispatch was interrupted, **resume the accepted command** rather than creating another version. This redispatch uses the saved command ID, including after reopening; ordinary queue duplicate detection may delay a repeated dispatch within ten minutes.

Legacy saved boards without retained inputs remain readable and downloadable. Create a new board version first to enable targeted panel work. A failed recomposition retains the previous assembled PNG; select the desired successful panel version again to request composition. EPUB export waits for successful composition of the current selection so it cannot silently export the older board.

Stable attempt IDs and durable checkpoints avoid additional artifacts for committed duplicate work and reuse saved PNGs after interruption. They do **not** guarantee exactly-once provider requests or billing: a timeout after the provider accepted a request but before its image was saved can have an uncertain outcome, and retrying may incur another request.

### Edit board lettering

On a saved project board, open **Result → Aller plus loin → Lettrage de la planche** (`Résultat → Aller plus loin → Lettrage de la planche`). The status strip's **Modifier le lettrage** shortcut opens the section directly. Start a blank layer or explicitly import dialogue retained when the guided board was submitted. Import uses that board’s approved dialogue and speakers, not the current script. Older and free-form boards without retained dialogue start manually. If dialogue exceeds the editor’s limits, import is unavailable rather than truncating it.

Select a panel, add a speech bubble or caption, and edit its text and placement. Positions and sizes are in thousandths of the panel; the numbered boxes show placement and reading order, not the final typeset result. Speech can show a retained speaker name and point its tail to a separate anchor. Font sizes of 10 to 150 are relative to the shorter side of the panel. Use the reading-order buttons to move blocks earlier or later; later blocks are drawn on top when they overlap. A board supports up to 64 blocks, 16 per panel, 2,000 UTF-16 code units per block and 16,000 across all blocks.

Save explicitly, then reopen the same board to resume. If another save wins, the workshop keeps your local edits visible and asks you to reload before saving again. Saving is unavailable while illustration is in progress. **Result** and **Download PNG** use the same rendered image of the saved layer on the current composition. If the selected artwork changes, wait for recomposition before downloading the updated result. Without blocks the PNG stays unlettered. Lettering does not call a model, queue work, or change the accepted inputs or selected artwork. Individual panel and EPUB exports are unchanged.

The renderer wraps text in the packaged DejaVu Sans fonts, including French accents. Older serif settings fall back to sans serif with a warning; complex shaping and full Unicode coverage are not supported. When the preview reports text cut off by a block, replaced characters, missing artwork or blocks outside the approved text-safe rectangle, **Résultat** shows an attention alert and keeps the individual warnings under **Vérifier le lettrage**. Adjust the placement or font size and save again. If you see text baked into a selected panel, flag it in the illustration editor for review in **Result** during the current visit. This manual flag is not saved and does not detect or remove text.

### Run limits and stage diagnostics

Automatic comic generation has server-controlled model-call, execution-attempt, per-stage retry, and time limits. The same saved budget covers queue redelivery and later candidate-panel corrections; neither retrying a delivery nor reopening the editor replenishes it. The time limit includes queue/backoff time. When exhausted, the board saves a plain-language stop reason and keeps already-created artwork rather than retrying indefinitely. Create a new board run if more model work is needed. You can still select and compose successfully saved panel versions without spending model-call budget.

Open **Result → Aller plus loin → Détails de génération → Étapes et limites de génération** to see reserved calls, execution attempts, the absolute deadline, and each stage's status and last update. A stage left processing with an old timestamp may indicate interrupted work; its persisted metadata and run/stage/attempt correlation let an operator investigate without reading your story or model prompts. Legacy runs disclose unknown historical consumption.

A reservation may correspond to a failed or uncertain provider request, not an available image. Trace details retain **unknown** provider outcomes and unavailable token usage explicitly. Cost remains unavailable: no configured, versioned pricing source backs a monetary estimate. See [durable comic run budgets](architecture.md#durable-comic-run-budgets) for operator settings, rollout, and accounting limits.

### Inspect creative harness execution

Saved comic boards expose **Exécution du harnais créatif** inside the collapsed **Détails de génération** section under **Aller plus loin** on the Result tab. Expand it to see each initial-board, panel-candidate and composition execution, including reserved model calls, started attempts and safe stop guidance. Older boards may have no ledger until new work executes; no historical approval or spending facts are invented.

This additional per-execution ledger does not replace or replenish the shared run budget above; both controls apply. Initial boards permit up to 64 reserved application model calls, targeted candidates 8, and composition 0. Each permits at most 5 started executions across recovery, with a 25-minute deadline per started execution, also bounded by the run's absolute deadline for model work. Counts remain consumed after interruption; they do not represent invoices, token usage, or a project-wide budget. Provider retries reserve another call. Starting a new explicit candidate creates a new bounded execution within the remaining run budget, not a reset of either control.

The status **En attente de votre choix** (`AwaitingReview`) means a usable candidate was saved, not that it has replaced the selected image or passed a creative-quality evaluation. The **Voir les versions** alert opens the owning scene; only explicit selection records `Accepted` and queues model-free composition. **Intervention requise** asks you to inspect the saved issue and versions, then retry/revise only the affected scene. Persistent failure or exhausted limits cannot silently loop forever. Closing the page does not cancel queued work; worker interruption/deadline recovery retains saved progress.

Snapshot-backed board inputs are bounded: 16,000 characters of shared context, 4,000 per scene/effective prompt, 16 selected identities of up to 2,000 characters each, and 16 distinct references per scene. Oversized new input is rejected rather than truncated. The system does not yet have locked visual-attribute bibles, independent dialogue overlays, an automatic quality gate, an owner stop button, or these execution-ledger limits for book stages. The optional script advice above does not fill those gaps.

## Export as an EPUB eBook

Use **Export as EPUB** (`Exporter en EPUB`) in either project workspace. This is an on-demand frontend action: the signed-in user downloads their eBook directly through the authenticated API, without a GitHub workflow or export automation. Finish generation and save edits first; the action is disabled while content is incomplete or there are unsaved changes. Keep the page open until the browser starts downloading `<project-title>.epub`. The filename is sanitized automatically.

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
    Store --> Progress[Notify owner and display this image in Storyboard]
    Store --> Board[Crop to the board slot without distortion]
    Error --> Blank[Use a placeholder in the board]
```

Regular panels request 1024 x 1024 pixels. Full-width slots request 1365 x 768 pixels. Board composition crops to fit the selected slot; preview composition and the generated source image are not identical dimensions.

## Create an illustrated book

1. Enter a source idea and select the book format in the wizard.
2. Create the project and request a plan of 1 to 30 chapters. Planning is queued and can finish while the page is closed.
3. Review chapter titles, summaries, character events, and continuity notes. Save edits explicitly.
4. Select a chapter. Generate its prose, edit it if needed, and save.
5. Enter an illustration prompt or allow the API to construct one from the chapter metadata. Generate one image for that chapter.
6. Repeat chapter by chapter, or use the generate-missing action to coordinate unfinished prose and image stages from the browser.

The prose request includes the current global plan and previously generated chapter prose. This provides context, not a guarantee of consistency. Chapter illustrations use the saved scene and, when present, photos of the characters linked to that chapter. They do not automatically illustrate the complete prose.

### Prepare the book, cast and scenes together

In the wizard's Book mode, **Prepare everything with MAI** (`Tout préparer avec MAI`) is a secondary action beside the unchanged **Prepare my plan** (`Préparer mon plan`). On a book without chapters, it queues one text-only request for the plan, up to six new named characters, their chapter appearances and an illustration scene per chapter. Planning continues after navigation or page closure. No prose or image is generated, and no photo is sent to planning. An empty proposed scene leaves the existing default illustration prompt available.

The readiness card, **Your book is ready to be written and illustrated** (`Votre livre est prêt à être rédigé et illustré`), lists the chapter count, a plan-review link and each character's name, appearances and photos. Save renamed characters using **Save name**, then import up to four PNG/JPEG files per upload, each at most 10 MiB. **Characters and photos** (`Personnages et photos`) stays available after generation. Each chapter's **Characters present** (`Personnages présents`) checkbox group corrects its links; **Keep my changes** saves them along with the other chapter fields.

**Write and illustrate the book** (`Rédiger et illustrer le livre`) uses the existing sequence: save, write unfinished chapters sequentially, then batch their missing illustrations. Keep this page open. Unsaved chapter/name edits and active operations disable the action with a visible reason. A named inline confirmation lets the author proceed when characters have no photo; photos are optional and cannot guarantee identity fidelity. The readiness card disappears as soon as any chapter has text or an image.

If kickoff is still waiting to start after one minute, choose **Resend the same preparation** (`Renvoyer la même préparation`). This resends the existing request, not a new model attempt, using a fresh delivery ID even when the earlier delivery was dead-lettered. The latest resend is saved before sending; an older send failure cannot cancel it. If sending fails, the error is shown, the preparation remains pending and the same action becomes available again after one minute. If a reserved call's outcome remains unconfirmed after five minutes, the provider may already have executed and billed it. On a book still without chapters, choose **Restart preparation** (`Relancer la préparation`) and explicitly confirm the warning to start a new attempt at the same chapter count. This can incur a second charge. Nothing is retried automatically, and a late result from the superseded request cannot replace the new attempt or overwrite your work.

Failed kickoff shows a specific French reason and **Retry** or **Create the plan without characters**. Reopening retains the requested chapter count. Retry starts a new text request, which can incur charges. Invalid output or changed inputs do not partially apply the plan/cast/links or replace author work. Kickoff cannot run over an existing plan; ordinary **Recreate the plan** remains separate. A duplicate completed or terminal delivery does not repeat the reserved call.

### Book and chapter image flow

```mermaid
flowchart TD
    Idea[Create Book project from source idea] --> Plan[Queue chapter planning]
    Plan --> Worker[Dedicated book-plan job]
    Worker --> Review[Poll saved plan, review and edit chapters]
    Review --> Save[Save current plan and prose edits]
    Save --> Choose{Select a chapter action}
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

- **Plan generation:** durable, queued, and polled. A failed queue submission can be retried without creating another project.
- **Plan recreation:** replaces the plan fields. The worker preserves prior chapter IDs, character links, prose, and image work by chapter position where positions still exist; a shorter plan removes later chapters from the current plan. Review preserved work for consistency with the new plan.
- **Prose/image generation:** foreground API calls. Keep the page open until the request completes; generate-missing is not a durable whole-book job.
- **Independent results:** prose and image each have their own status and error. An image failure does not invalidate saved prose, and vice versa.
- **Image regeneration:** overwrites that chapter's stable image path. Previous chapter-image versions are not retained by the application.
- **Unsaved edits:** navigation guards warn about leaving modified content. Unsaved browser edits are not a durable checkpoint.
- **Reopening:** restores saved content and stage statuses. Interrupted requests may require an explicit retry; there is no automatic whole-book process-loss recovery.

## Interpret failures and outputs

| Situation | Expected behavior or action |
| --- | --- |
| Invalid title, panel count, chapter count, or reference | Correct the input before resubmitting. |
| Board Pending for a long time | Work may be queued or waiting for a retry; use the deployment checks to inspect job executions. |
| Provider HTTP `429` | Image retries wait for the provider's requested delay; this is not necessarily a stuck generation. Exhausted retries leave an explicit failed panel. |
| Blocked comic panel | Read the panel error, revise the request appropriately, and create a new version; do not attempt to bypass safety controls. |
| Board technical failure | An isolated image failure can leave a placeholder in a completed board. Uncaught job failures record a board failure and can trigger queue retries that reuse completed panels. |
| Live notifications unavailable | Active generation status refreshes every five seconds. If progress still appears stale, check API connectivity; operators can inspect the Service Bus notification bindings. |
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
