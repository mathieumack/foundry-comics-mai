# Comic-script creator

[Français](comic-script-creator.fr.md)

In a comic project's **Story** (`Histoire`) tab, open or start the script editor. Set the idea, audience, tone, and format. Optionally select project characters to include in the proposal. Choose **Propose a script** (`Proposer un scénario`) to generate one proposal. Only **Request two alternatives** (`Demander deux variantes`) asks for two more; the first proposal stays available for comparison.

Preview each story promise, ending, and sequence of visible actions. **Replace the draft with this proposal** (`Remplacer le brouillon par cette proposition`) explicitly replaces the draft in the editor, not the saved script. Edit the chosen proposal and choose **Save script** (`Enregistrer le scénario`) to store it as the project's next revision. Unselected proposals are temporary. Changing the brief or cast, reloading, or saving clears the previews. Failed generation leaves your current draft and saved script intact. Free-form scaffolding, storyboard prompts, and image generation are unchanged.

## Request and validation

The authenticated `POST /api/projects/{projectId}/comic-script/proposals` matches the current script revision and uses the brief, selected project character IDs and names, and any saved project context. It sends neither reference images nor ownership identifiers to the model. To request two alternatives, include the primary proposal's story promise and ending as `alternativeTo`. The response contains exactly one or two drafts using the existing comic-script contract and the submitted revision; proposal generation itself writes nothing.

The API requires a story promise, an ending, and visible action in every panel. It verifies the format-specific panel count (3, 5, 6, or 1–8 for custom), structure, and references to selected characters. It asks the model to show a payoff that fits the length; structural checks do not judge story quality. Invalid output can trigger one format repair, while provider failure or safety rejection ends the request immediately. Only the existing script save endpoint persists a draft; it checks the revision, project concurrency token, and current character IDs again so a concurrent edit cannot be overwritten.
