# Documentation

Language: **English** | [Français](README.fr.md)

- [Functional guide](functional-guide.md): workshop navigation, comic and book journeys, board/image processing flows, limits, save/resume behavior, and failures.
- [Architecture](architecture.md): application components, Azure resources, data flow, identity, and networking.
- [Comic-script creator](comic-script-creator.md): typed editable scripts, explicit draft proposals, and optional advisory review without approval or image-generation authority.
- [Creative harness](creative-harness.md): implemented comic/book control policy, construction logic, creative-role catalog, bounded context, recovery/budget semantics, capability matrix, and roadmap.
- [Harness design rationale](harness-design-rationale.md): engineering motivation, trade-offs, and a tested failure/recovery example; not a measured production case study.
- [Multi-page comic discovery](multi-page-comic-discovery.md): proposed page contract, continuity and recovery boundaries, and bounded follow-up work; not an implemented feature.
- [Native vertical webtoon discovery](native-webtoon-discovery.md): proposed scroll pacing, mobile storyboard, accessibility and segmented export; not an implemented feature.
- [Requirements](requirements.md): local tools, Azure permissions, model availability, quota, and operational considerations.
- [Deployment](deployment.md): provision, deploy, verify, update, troubleshoot, and remove an environment with `azd`.
- [Agent development](agent-development.md): GitHub Copilot specialists, scoped instructions, skills, task assignment, credential-free validation, and setup.
- [Responsible AI and transparency FAQ](responsible-ai.md): educational purpose, model limitations, human review, data handling, copyright, and MIT licensing.
- [UX redesign proposal](ux-design.md): historical reference for the frontend findings, proposed user journeys, Radzen mapping, and a standalone [interactive HTML prototype](ux-prototype.html); the shipped Web surface is the Studio described in the functional guide and architecture.
- [Conversational studio design](assistant-studio.md): approved target decisions, the Studio as the only Web creation and editing surface for comics and books (classic editors it replaces retired by #147, the other workflows kept as focused author tools, legacy links redirected), the retained lettering editor, the shipped structured-intent boundary and the visual-entry selection for panels with more than four applicable entries.
- [Studio assistant prototype](assistant-studio-prototype.html): historical scripted design reference; its simulated state and actions are not the implemented Studio.
- [Studio tool-calling spike](assistant-studio-spike.md): historical phase-0 gate, synthetic corpus, framework compatibility evidence and measurement limits.
- [Studio intent evaluation](assistant-studio-intent-evaluation.md): historical structured-intent measurements; the model verdict remains NO-GO.

## Diagrams

- [Technical application overview (SVG)](images/solution-architecture.svg) and its [editable Excalidraw source](images/solution-architecture.excalidraw).
- [Functional workflow (SVG)](images/functional-workflow.svg) and its [editable Excalidraw source](images/functional-workflow.excalidraw).
- [Technical topology and sequence diagrams](architecture.md#azure-topology) in Mermaid.
- [Functional board and image flows](functional-guide.md#board-processing-flow) in Mermaid.
- [Creative harness control flow](diagrams/creative-harness.md): a focused, editable Mermaid overview of the implemented comic path.

Each SVG and its Excalidraw source represent the same view; update both together. The technical overview shows application ownership, Service Bus transport and the SignalR hub that has no Web subscriber (the Studio polls saved status). The functional overview describes the Studio-only flow and separates queued comic generation and book planning from foreground chapter actions. The detailed Mermaid diagrams additionally cover infrastructure boundaries, retries, status refresh and composition.

The root [README](../README.md) is the project overview. Keep detailed operational guidance in this directory so the landing page remains concise.

## Publishing languages

Project governance and engineering coordination use English: issues, pull requests, code/comments, commits, agent guidance, and contribution instructions. Every published page in this directory has equivalent English and French versions. English paths remain stable; adjacent `.fr.md` and `.fr.html` pages provide French with reciprocal language navigation. Update both languages in the same change, including section coverage, warnings, examples, and diagram descriptions. Shared SVG/Excalidraw and image assets are not duplicated; page text provides localized context.

Run `pwsh -File .\scripts\validate-doc-links.ps1` from the repository root to check local Markdown links and language pairing/navigation/section coverage. It also checks local HTML resource links under `docs/`. Structural checks do not prove translation quality or live behavior; review equivalent meaning and localized anchors explicitly.