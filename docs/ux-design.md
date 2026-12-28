# UX redesign

Language: **English** | [Français](ux-design.fr.md)

**Historical reference (status after #147).** This page records the UX redesign proposal and its prototype. Since #147 the Web application's only creation and editing surface is the conversational Studio; the creation wizards, the comic result/version editor, the Book page forms, readiness cards and SignalR live updates that earlier versions of this page described as implemented were retired, and the workflows the conversation does not replace stay reachable as focused [author tools](functional-guide.md#use-the-author-tools). Sections below are updated where they state current behavior; the findings, principles, prototype paths and Blazor/Radzen mapping tables remain the historical redesign record. For current behavior, see the [functional guide](functional-guide.md) and the [Studio-only Web surface](architecture.md#studio-only-web-surface).

## Scope and preview

### Planned direction: conversational studio

The owner-approved [conversational studio design](assistant-studio.md) and historical [standalone simulation](assistant-studio-prototype.html) explore one read-only artwork canvas plus one assistant for comics and books. The implemented Studio is always available following the owner's 28 December 2026 rollout decisions; comic retouching, confirmed comic generation and book parity are implemented. The [historical model evaluation remains NO-GO](assistant-studio-intent-evaluation.md), not a newly passed gate. Since #147 the Studio is the single entry for comics and books: the library, **Nouvelle BD** and **Nouveau livre** open it, and legacy classic links (including older `/boards/new?generationId=` board links, which resolve the owner's project directly) redirect to it. No classic editor or fallback remains; if the authenticated capability lookup fails, the page says so and offers only the library and a retry.

The implementation uses approximately 62/38 desktop columns, a narrow-screen bottom sheet with peek/expanded states, native context buttons, exact-name `@` mentions, quick replies, dictation and in-shell narration/export. Saved panel images render independently of pending panels; selection never applies changes. One non-chat polite status region aggregates assistant, dictation and narration announcements, while the single conversation log does not stream model text. Controls use 44 px minimum heights, theme tokens, visible focus and reduced-motion rules. Rendering/lifecycle tests are deterministic; they do not certify screen-reader or real-author usability.

Books expose keyboard-focusable chapter/context buttons, saved prose as text and linked-character/missing-photo badges. Preparation cards retain errors and explicit resend/uncertain-retry controls; uncertain retry needs a separate warning/confirmation and never runs on reload. Paid cards distinguish full prose rewrite guidance, chapter illustration replacement and comic storyboard approval/candidate selection. Verified artwork is refreshed even at a stable URL, while chapter/project switches reject late downloads. Deterministic rendering/download fixtures cover these controls; local headless checks cover the saved Razor preview's rail/focus and narrow light/dark layouts, not live Entra, microphone, playback or providers.

### Approved palette

The approved palette is applied to both the mockup and the Blazor frontend, reusing the existing light/dark comic background images. The light palette uses pale-blue primary buttons, slate-grey labels and cool paper surfaces. The dark palette uses electric-blue primary buttons, violet secondary labels and borders, and navy surfaces. Primary-action fills are separate from link and focus colors to preserve readable contrast. Radzen controls share the same semantic theme variables.

Open [the English interactive HTML prototype](ux-prototype.html) or its [French counterpart](ux-prototype.fr.html) directly in a modern browser. Both UI proposals embed original SVG illustrations and relative links to the two background images under the Web project's assets. Keep the repository folder structure when opening them; there are no external dependencies, network calls, or authentication. Use `?scoutTheme=light` or `?scoutTheme=dark` to select the initial theme.

The prototype covers the project library, guided creation, comic scene editing, project characters and references, board preview and simulated generation, and a separate illustrated-book workspace. It is not a replacement for the production Blazor frontend. All edits are held in memory and disappear on reload. Reference selection only retains the filename; it does not read or upload the file.

## Implementation status

The Blazor frontend implements the responsive shell, the library, the Studio, help and theme switching, plus the retained spatial lettering editor. The library (**Mes histoires**, at `/` and `/projects`) lists comics and books with title search and type filters, opens each at `/studio/{projectId}` and keeps explicitly confirmed deletion; **+ Une nouvelle BD** and **+ Un livre illustré** start a project, and the Studio header offers **Nouvelle BD** (`/studio`) and **Nouveau livre** (`/studio?type=book`). The creation wizards, the comic result/version editor, the Book page forms, the full-screen viewer, the scaffold form (its idea-to-prompts workflow lives on in the **Planche libre** tool) and the illustration editor described by earlier versions of this page were retired in #147 because the Studio replaces them; the workflows it does not replace stay reachable through the [author tools or the retained lettering editor](functional-guide.md#former-screens-and-their-studio-equivalents). Studio supports chapter reading/context, bounded plan/prose/cast edits, author-confirmed chapter prose/images, book narration and EPUB export through existing services. Existing API routes, board history, private references, PNG export and generation operations are preserved. The prototype remains a standalone simulation, not a production client.

Drafts are not autosaved. Navigation guards protect unsaved edits, including the lettering editor, whose board selection and close actions are disabled while it holds unsaved work. Save and generation labels reflect successful API operations. See [the frontend architecture](architecture.md#frontend-workshop) for routes and persistence boundaries.

The earlier comic detail workspace (three step buttons, **Scenes** and **The board** views) was retired in #147. In the Studio the saved storyboard text, missing-photo chips and available artwork are shown read-only; selecting a panel only adds chat context, and retouching, generation confirmation and keep/restore choices remain explicit author clicks. Pending panels do not hide saved images.

Under the assistant canvas, a collapsible **Outils de l'auteur** (Author tools) area offers contextual tools: for comics **Scénario**, **Brouillon du storyboard**, **Continuité**, **Bible visuelle**, **Planche libre** and **Détails et traces IA**; for books **Plan du livre** and **Détails et traces IA**. It is not a universal classic-editor fallback and the conversation stays the primary entry. A tool is mounted when first opened and keeps its draft hidden, not discarded, when another tool is shown; unsaved drafts trigger the Studio navigation guard; the tools are mounted for comics and books; while an assistant operation runs, the tool buttons and every already-open editor are disabled, and when it ends the open editors without unsaved edits re-read the saved data while those with a draft keep it; and the Studio re-reads the project after a save. **Planche libre** also offers **Partir d'une idée** with **Proposer mes scènes** (one text-request, no image, nothing saved, replace confirmation before overwriting typed prompts). The **Détails et traces IA** tools are read-only. When more than four visual-bible entries apply to a panel, the generation proposal card asks the author to choose at most four with **Choisir les entrées visuelles** and **Enregistrer le choix des entrées visuelles**; **Confirmer et lancer** stays disabled until the choice is saved, and consent remains a separate click. No browser-driven or assistive-technology review of these tools has been done; see the validation limits below.

The Studio has no Web SignalR client: it polls its board and generation status every five seconds while a generation is queued or running. If a status read fails, polling stops and an error says the displayed states may be out of date. The API notification hub and Service Bus publishers still exist but currently have no Web subscriber.

Validation includes the Web build, theme-script syntax, deterministic offline Razor/HtmlRenderer tests and synthetic static browser previews (see the [Web verification notes](../src/MaiImageGenerator.Web/Verification/README.md)). These do not exercise interactive Blazor handlers or dialogs, live authentication, live media or model calls, screen readers, VoiceOver/iOS, 200% zoom or high-contrast review; none of those checks has been done, and no usability study or accessibility certification is claimed.

## Book kickoff interaction

In the Studio, **Démarrer et préparer mon livre** (or a confirmed **Confirmer la préparation** proposal) starts one text-only preparation of the plan, characters and chapter scenes. The **Préparation du livre** card shows the persisted status without a percentage, distinct from the foreground prose/image sequence. Known failure codes have French explanations, with an explicit resend of the saved message and a separate warning and confirmation before any uncertain retry; reading or reloading never restarts it. See [Work on a book in the Studio](functional-guide.md#work-on-a-book-in-studio).

The Book page's readiness region, its **Personnages et photos** disclosure and the **Rédiger et illustrer le livre** action described by earlier versions of this page were retired in #147. Book prose and chapter illustrations are now Paid proposals that the author confirms in the Studio; they execute in the foreground through the existing book services and replace the saved content, with no candidate selection or version restoration for books. Reference photos are uploaded with the composer's paperclip, and missing photos appear as chips. Controls use existing light/dark tokens, keyboard focus and at least 44 px targets, with wrapping at 390 px. The standalone prototype does not implement this flow; rendering and browser evidence must be reported separately.

## Dictation interaction

The implemented Blazor control is reusable across comic and book text fields; the standalone prototype does not simulate Speech. A visible text-labelled toggle is at least 44 px, keyboard operable, and exposes `aria-pressed` and a linked no-retention disclosure. Controls are siblings of labels, not nested buttons inside labels. Idle, recording, transcribing, successful insertion and recoverable failure are distinct states. A text recording indicator accompanies the timer; the decorative level meter is `aria-hidden`, with transitions removed by `prefers-reduced-motion`.

The polite live region announces start, the 30-second warning, transcription and inserted word count, not the elapsed time every second. Specific French errors use `role="alert"`; recoverable errors retain browser-memory audio and expose retry/abandon for at most ten minutes. Other controls are disabled while a dictation owns the page. Typing and existing saves/generation remain independent, and focus returns to the target after insertion. Controls wrap on narrow screens and use the existing light/dark theme tokens. See the [supported fields and keyboard behavior](functional-guide.md#dictate-text-in-comics-and-books); a real microphone permission prompt and screen-reader behavior still need human verification.

## Narration interaction

The shared narration bar appears under the assembled board, beside the selected-panel controls, in the viewer dialog, and in the book chapter's **Le récit** section. It separates idle/loading/playing/paused/error states, keeps Stop available during loading/playback, and exposes only configured language choices. Book playback is disabled for empty saved prose, unsaved changes, or busy/generating chapters, with an explanation. It never saves a draft implicitly.

The exact server-derived transcript is an ordered disclosure available without audio, including when synthesis is disabled. The current unit has `aria-current="true"` and a non-colour-only indication; board/panel images reference transcript items with `aria-describedby`. One polite status region announces only the current panel/clip, not each segment; French failures use `role="alert"`. The visible synthetic-voice/preview notice remains next to playback.

Controls use at least 44 px targets, visible focus, wrapping at 390 px, and existing light/dark tokens. No autoplay or animated highlight; reduced motion avoids smooth scrolling. Viewer closure returns focus to its opener and stops audio. Navigation, chapter switches, component disposal and `pagehide` invalidate pending clips and revoke object URLs. Keyboard, screen-reader, high-contrast, 200% zoom, 320 px reflow and Safari/iOS checks remain distinct from deterministic rendering/JS checks; do not infer WCAG conformance from those tests alone.

## Findings before the redesign

| Existing surface | Observation | User need | Proposed treatment |
| --- | --- | --- | --- |
| `MainLayout.razor` | The primary entry is “New board”; project navigation is separate, while the header emphasizes technical browser connectivity. | Understand where to start and how to resume work. | Make the personal workshop the entry point; foreground stories and a single creation action. Keep technical diagnostics out of the primary header. |
| `Projects.razor` | Comic and Book projects have generic thumbnails; creation exposes project type and metadata immediately. | Recognize a story visually and understand the two formats. | Illustrated cards, explicit format labels, title search and type filters. Describe the outcome of each format before asking for metadata. |
| `Home.razor` | Story scaffolding, metadata, layout, panel prompts, references and generation share a long control rail. The preview is already a useful second column. | Get a first result without filling out an intimidating form. | Idea → universe → review. Then edit one selected scene beside its board preview. Keep full manual editing; collapse advanced model settings. |
| Comic panel editing | Reordering and character assignment exist, but prompts dominate the page. | Connect each description to its visual position. | Numbered scene selectors and clickable preview cells, previous/next ordering, explicit character selection. |
| Character references | References are shared at project level, but the current UI restricts additions to the initial creation flow. | Establish recognizable characters without losing project context. | A project-level character tab. Wiring additions for existing projects is a separate Blazor implementation task. |
| Generation and export | The app already has panel progress, error details, final prompts and PNG download. | Know what is happening, what failed, and what to do next. | Persistent progress near the primary action; successful panels remain visible after a partial failure; label full-board regeneration accurately. Preserve technical prompt inspection in the production implementation. |
| `Book.razor` | Every chapter exposes summary, continuity, prose, prompt and generation actions in one long page. | Navigate a plan, focus on one chapter, distinguish text from image status. | Chapter navigator and one active editor. Separate writing and illustration actions and status. Collapse continuity fields. |
| Authentication / not found | Authentication is delegated to `RemoteAuthenticatorView`; the not-found page provides minimal guidance. | Recover without losing orientation. | Retain the Entra flow. Later add a consistent signed-out welcome screen and a not-found action back to the workshop; these are not simulated authentication features. |

These are code-based observations, not findings from user interviews, analytics, or a live usability study.

## Design principles

- **Story first:** use plain creative language rather than implementation vocabulary such as scaffolding.
- **One next action:** guide initial creation, then let experienced users adjust every scene.
- **Make the artifact tangible:** original editorial-style illustrations, comic backgrounds, numbered pages, theme-specific blue accents and generous whitespace. Violet secondary accents connect the dark UI to its background artwork.
- **Progressive disclosure:** show creative decisions first; reveal prompts and technical controls on demand.
- **Separate formats, consistent shell:** a comic has boards and panels; a book has a plan, chapters, prose and one illustration per chapter.
- **Trust over magic:** distinguish simulation, saved state, generation, partial failure and export. Never imply that an unimplemented action succeeded.
- **Accessible by default:** native buttons and dialogs, visible focus, dialog Escape handling, labelled inputs, live feedback, text accompanying statuses, reduced-motion support and responsive navigation. A full accessibility audit is still required.

## Try these prototype paths

1. Filter the story cards, search for a title, and reset an empty search.
2. Create a story; submit an empty idea to see validation, pick an inspiration, choose a format and style, then review.
3. In a comic, select a preview cell, edit its description, reorder it and assign characters.
4. Add a character and select a local PNG/JPEG reference. Only the filename is retained.
5. Simulate board generation. Leave for the library and reopen the project while it runs.
6. Enable the case-2 incident scenario, generate, inspect the partial result, then relaunch without the incident.
7. Export a completed example. The downloaded SVG contains the selected layout and an explicit demonstration label. Production PNG export remains unchanged.
8. Open the book, select a chapter, edit its summary, generate example prose and display the example illustration independently.
9. Switch between light and dark themes; try a narrow/mobile viewport and keyboard-only navigation.

## Blazor and Radzen implementation mapping

| UI responsibility | Suggested building blocks | Integration notes |
| --- | --- | --- |
| Shared shell | `RadzenLayout`, `RadzenSidebar`, `RadzenPanelMenu`, `RadzenButton` | Replace layout and navigation together; retain authorized-route boundaries and Entra/MSAL. |
| Story library | `RadzenCard`, `RadzenTextBox`, filter buttons, CSS Grid | Keep current type-specific routes. Reuse owner-scoped list responses; a true cover thumbnail may require a separately reviewed API response addition. |
| Guided creation | `RadzenDialog`, `RadzenSteps`, `RadzenTemplateForm`, validators | Comic: reuse the scaffold operation and editable draft. Book: create the project then request its asynchronous plan. Preserve drafts when navigating between steps or when an API call fails. |
| Scene workspace | `RadzenTabs`, `RadzenTextArea`, multi-select `RadzenDropDown` | Bind to the existing panel drafts and reorder operations. The preview follows the selected slot definition, not an independent layout model. |
| Layout choices | Existing `BoardTemplateDefinitions` | Standard has 6 slots; Storyline 3; Dynamic1 and Dynamic2 5, with the full-width slot in the middle or first row respectively. The prototype matches those counts and placements. |
| Characters | `RadzenCard`, `RadzenTextBox`, existing `InputFile` flow | Reuse the authenticated project-character/reference endpoints. Keep owner isolation and private artifact access unchanged. |
| Progress and errors | `RadzenProgressBar`, `RadzenAlert`, `NotificationService` | Reuse board SignalR notifications and durable status refresh. Preserve bounded refresh retries, panel-level safety failures, effective-prompt inspection, and PNG streaming. Do not infer accurate time estimates from the prototype timer. |
| Book workspace | Chapter navigation, `RadzenTextArea`, `RadzenAccordion`, separate buttons | Preserve plan polling, explicit save, regeneration warnings, independent prose/image errors, and generate-remaining coordination. Do not promise background chapter generation: existing chapter operations are API-coordinated, unlike durable plan and board jobs. |

Reuse the installed Radzen package; this proposal adds no dependencies. Native HTML controls in the mockup illustrate interaction contracts, not a requirement to replace Radzen.

## Deliberate prototype limits

- Sample scenes, chapter plans, prose and illustrations are fixed local examples; they do not interpret the entered idea.
- One active board per comic is simulated. Creating another explicitly confirms replacement. Production must retain all existing board routes and history.
- Style examples are illustrative, not guaranteed model outputs.
- The comic incident scenario is synthetic. Retrying regenerates the entire board, not a single panel; per-panel retry would require separate backend work.
- The book prototype omits plan regeneration, the complete set of independent error states, and “generate remaining chapters.” These existing capabilities must not be removed when implementing the redesign.
- Session memory is not autosave. Production must show actual saved/unsaved state and guard against losing edits; it must not display a saved badge before persistence succeeds.
- No pricing, generation-time promises, public sharing, collaborative editing, PDF export or additional production formats are introduced.

## Suggested delivery order and acceptance checks

1. Introduce shell, library, responsive cards and accessible empty/loading/error states without changing API contracts.
2. Add guided creation and contextual scene editing; preserve current templates, manual inputs, rewrite switch, project associations and reference uploads.
3. Add the chapter navigator while preserving every existing book operation and recovery path.
4. Validate keyboard and screen-reader flows, mobile layouts, real generation failures, reconnects, save failures and reopening durable jobs.

Measure success with representative first-time and returning users: can they distinguish comics from books, reach an editable storyboard without assistance, find an existing story, and recover from a failed image? Record completion rate, time on task and points of confusion before setting improvement targets. No usability improvements are claimed as measured by this mockup.
