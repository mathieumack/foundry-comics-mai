# Deploy with Azure Developer CLI

Language: **English** | [Français](deployment.fr.md)

This workflow provisions a billable educational environment solely for discovering Azure services and MAI models. It is not a production deployment recommendation. Read [requirements](requirements.md) and the [responsible AI FAQ](responsible-ai.md) first.

## Studio rollout and product gates

The Studio has no rollout flag: comic and book capabilities are always available in the API and Web. The former `ASSISTANT_STUDIO_ENABLED` setting is removed from the API options and from `infra/main.bicepparam`, `infra/main.parameters.json`, `infra/main.bicep`, the active Container App module and the GitHub deployment workflow, and `AssistantStudio:Enabled` no longer exists. No model, identity, role or resource is added. Studio still requires an authenticated principal, route-scoped project ownership, explicit consent for preparation and other paid or destructive actions, request quotas and the existing prompt deployment. The Web reads authenticated `/api/assistant/capabilities` (`comicsOnly`, `canSeeImages`; `401` without a principal), not a separately compiled flag. On **28 December 2026**, the owner authorized default activation of implemented capabilities and then asked to remove the obsolete switch so Studio is unconditionally available. The historical [model gate remains NO-GO](assistant-studio-intent-evaluation.md): rollout is the owner's decision, not a passing reevaluation or a production-readiness claim.

The Studio is the only Web entry for creating and editing comics and books: the library lists both formats and opens each at `/studio/{projectId}`, and legacy deep links redirect to it (see the [functional guide](functional-guide.md#navigate-the-workshop)). The classic Web editors that the Studio replaces were retired by #147; the workflows it does not replace stay reachable as focused [author tools](functional-guide.md#use-the-author-tools) under the assistant canvas, and the spatial lettering editor is retained inside the Studio. Older `/boards/new?generationId=` links resolve the signed-in owner's project directly through `GET /api/generations/{id}`. There is no classic fallback editor: a failed capability lookup, such as an unreachable or unauthenticated API, displays "Studio indisponible" with only the library and a retry. There is no configuration that hides Studio or denies its API operations.

Remove any leftover `ASSISTANT_STUDIO_ENABLED` value from the selected azd environment, local shell or repository Actions variables, and any `AssistantStudio__Enabled` or JSON `AssistantStudio:Enabled` entry. They are ignored and can no longer disable Studio; the next reviewed provisioning drops the former Container App environment variable, and a leftover one on a serving revision is harmless. **Application-only `azd deploy` does not change Container App environment variables**. No live environment was changed or inspected by this removal, and no new real-model campaign or paid smoke test was run.

| Product gate | Normal deployment default | Availability and action boundaries |
| --- | --- | --- |
| Studio | None; always available | Existing prompt deployment; authenticated capability; comic and book intent families reuse existing services. Preparation and paid generation still require consent. |
| Dictation | `SPEECH_DICTATION_ENABLED=true` (unchanged) | Nine-region guard, configured model/API version, authenticated capabilities and supported browser. |
| Narration | `SPEECH_NARRATION_ENABLED=true` (unchanged) | Fourteen-region guard, configured voice/model and authenticated capabilities; no autoplay. |

No additional global product feature gate was identified for the existing deterministic change engine, lettering editing, preparation, generation or exports. Their validation, explicit author commands, quotas and access checks remain unchanged. This does not enable debug endpoints, raw-content tracing, public networking or additional model/resource deployments.

Optional API settings `AssistantStudio__RequestsPerMinutePerUser` (20; 1–60), `MaxOutputTokens` (2,048; 256–2,048), `MaxInputTokens` (13,000; 2,048–13,000), `DeadlineSeconds` (60; 5–60) and `HistoryTurns` (8; 0–8) can tune initial limits. The actual router uses one request and one operation, no SDK retries. Limits are per instance, not a distributed quota; the input check is conservatively byte-bounded. Invalid settings fail startup.

## Book kickoff rolling upgrade

Deploy the updated `bookplanjob`/Jobs consumer before enabling the updated API's book kickoff producer. The schema-1 message flag and document fields are additive: an older job ignores `Kickoff` and creates a plain plan, which the Web displays without a cast. Existing ordinary plans, chapters and photos require no migration. This ordering does not add infrastructure, a queue or a deployment workflow; see [book kickoff architecture](architecture.md#book-kickoff).

## 1. Authenticate

Azure Developer CLI manages the environment and deployment. Azure CLI is also required by the capability-host detection hook and to resolve the deployment principal.

```powershell
azd auth login
az login
```

Ensure both CLIs target the same tenant and subscription.

For GitHub Actions, see [Configure GitHub Actions](#configure-github-actions) after selecting the local environment.

The checked-in deployment workflow first calls the [credential-free validation workflow](../.github/workflows/validate.yml). Both test projects, the solution build, active Bicep compilation, and local Markdown links must pass before its Azure deployment job starts. PR checks and Copilot setup do not receive deployment credentials; see [agent development](agent-development.md) for branch protection and agent environment setup.

## 2. Create an environment

```powershell
azd env new
azd env set AZURE_LOCATION swedencentral
azd env set IMAGE_GENERATION_MAX_PARALLELISM 3
azd env set GENERATION_JOB_MAX_EXECUTIONS 3
$principalId = az ad signed-in-user show --query id --output tsv
azd env set DEPLOYER_PRINCIPAL_ID $principalId
```

Choose a short environment name because it contributes to Azure resource names. `AZURE_SUBSCRIPTION_ID` is selected by `azd env new` and stored only in the ignored `.azure` directory.

`IMAGE_GENERATION_MAX_PARALLELISM` bounds image-provider requests within each board or book batch (1 to 16, default 3). Lower it when provider quota is constrained.

`GENERATION_JOB_MAX_EXECUTIONS` bounds concurrent board, book-plan, and comic-preparation worker executions independently (1 to 10, default 3). The maximum concurrent board image requests is the product of this value and `IMAGE_GENERATION_MAX_PARALLELISM`; tune both values to provider quota.

## 3. Validate prerequisites

Confirm the model names, versions, capacities, regional availability, and quota listed in [requirements](requirements.md). Confirm permission to create role assignments and, unless reusing an existing authentication application below, Entra applications. Then run:

```powershell
az bicep build --file .\infra\main.bicep --stdout > $null
azd show --output json
dotnet build .\src\MaiImageGenerator.slnx
```

Local compilation does not validate live permissions, model availability, quota, or policies. Review a preflight or what-if result in the intended subscription before provisioning; do not treat this sample as production-ready.

### Choose authentication application management

By default, provisioning creates or updates the Entra authentication application, its service principal, API scope, and SPA redirect URIs through Microsoft Graph. Leave `EXISTING_ENTRA_CLIENT_ID` empty to keep this behavior.

To reuse an application without any Graph application lookup or modification, set its **application (client) ID**, not its object ID or the deployment identity's client ID:

```powershell
azd env set EXISTING_ENTRA_CLIENT_ID <authentication-application-client-id>
```

The existing application must be in the deployment tenant and support both the SPA and API: single-tenant sign-in, v2 access tokens, the delegated `access_as_user` scope, and the required delegated permissions/consent (Microsoft Graph `User.Read` and its own API scope, as in the managed application). Its default API identifier URI is `api://comics-<environment-name>`. If it exposes another URI, also set:

```powershell
azd env set EXISTING_ENTRA_API_AUDIENCE <existing-api-identifier-uri>
```

An administrator must configure SPA redirect URIs separately: `https://<static-web-app-hostname>` and `https://<static-web-app-hostname>/authentication/login-callback`. For local development, also include `http://localhost:5173`, `http://localhost:5173/authentication/login-callback`, and `https://localhost:7148/authentication/login-callback`. Obtain the deployed origin from `SERVICE_WEB_URI`; update redirects if that origin changes.

In reuse mode, neither Graph module runs, including redirect updates and service-principal creation. API authentication and frontend configuration still receive the selected client ID, audience, and scope through the usual outputs. `AZURE_ENTRA_CLIENT_ID` remains an **output**, not the input that selects this mode, so a previous deployment cannot silently disable application management. To return to managed mode, set `EXISTING_ENTRA_CLIENT_ID` to an empty string; only do this for an application managed by this deployment, since it does not adopt arbitrary existing registrations.

## 4. Provision and deploy

```powershell
azd up
```

The command performs these operations:

1. The `preprovision` hook probes both Foundry capability hosts and sets `DEPLOY_FOUNDRY_CAPABILITY_HOST`, or stops on an indeterminate, failed or partial deployment.
2. Bicep creates the resources, private networking, identities, and RBAC assignments, including Azure SignalR Service in Default mode. It manages the authentication application and redirects only when no existing client ID is supplied.
3. `azd` remotely builds and deploys the API, board-generation, book-plan-generation, and comic-preparation containers.
4. The web `prepackage` hook writes `appsettings.Production.json` from Bicep outputs and publishes the Blazor application.
5. `azd` deploys the frontend to Static Web Apps.

The checked-in production appsettings is only a neutral template. Never replace it with tenant-specific values manually.

## 5. Verify

After a deploy, confirm that the new API revision is serving traffic in Container Apps and that Application Insights shows requests handled by that revision. `azd deploy` can complete even if the previous revision is still serving requests. Sign in, open a comic in the Studio, and check that its saved script, storyboard and cast are readable before starting a new generation.

Dapr can receive a `404` from its optional `/dapr/config` startup probe; this is not a browser API failure. The API container sets `COSMOS_DISABLE_IMDS_ACCESS=true` to skip the Cosmos DB SDK's optional VM metadata probe without changing managed-identity authentication.

Use `azd env get-values` locally to inspect deployment outputs. Open `SERVICE_WEB_URI` and sign in. Through the Studio, submit a small board (ask for the board and confirm the Paid proposal) and confirm that the Service Bus `generation-jobs` queue triggers only the board-generation job, panel notification messages reach the API, the job completes, and artifacts are downloadable. Then create a book from the Studio idea box and confirm that `book-plan-jobs` triggers only the book-plan-generation job and that the preparation card progresses from pending to completed. Verify that the browser acquires the API scope, the API accepts the token, jobs use the managed identity, and telemetry reaches Application Insights.

For comic preparation, confirm that `comic-preparation-jobs` has its own Container Apps job and that `ServiceBus__ComicPreparationWorker` is `true` there, not on the book-plan job. An authenticated preparation status read should not enqueue anything. An approved live smoke test can then use a synthetic brief with the [preparation API](architecture.md#background-comic-preparation) and verify that the persisted proposal arrives without creating a board or calling the image model.

Avoid sharing the complete environment output in issues because it contains deployment-specific identifiers and endpoints.

### Functional smoke checks

| Check | Expected result |
| --- | --- |
| Create a comic in the Studio and confirm a board proposal | A saved version appears; panels and final board become accessible through the API. |
| Close and reopen the project in the Studio | The background execution continues and saved progress can be retrieved. |
| Keep the Studio panel open during generation | The Studio polls the saved board status every five seconds, so each completed image appears before board completion without a click or manual refresh. |
| View panel progress | Service Bus notification queues reach the API Dapr callbacks and the API still publishes through SignalR, but the Web has no SignalR subscriber: Studio progress comes from the five-second polling of saved state/artifacts. Check per-panel states as well as the board status. |
| Make the API temporarily unreachable from the browser during an active board | The Studio's polling stops at a failed status read and displays an error (for example that the generation journal could not be verified and shown states may be old); job execution is not affected. |
| Create a book and request a short plan | API returns `202`; only the book-plan job consumes it; polling restores the completed plan. |
| Apply a chapter edit, then confirm the prose and image proposals | The image dependency uses `/mai/v1/images/generations`; the response is `Completed`, and the owner-scoped PNG is retrievable. |
| Reopen the book | Saved plan, prose, image, and stage errors survive navigation. |
| Delete a completed comic and book from the library | Confirmation is required; the card disappears only after all owner-scoped records and blob versions are removed. |
| Use a second authorized test account | The first account's project/artifact IDs do not expose its data. |

Use synthetic inputs and a small chapter/panel count to limit cost. Do not deliberately submit harmful material to exercise safety paths. These are manual smoke checks; [automated unit and rendering tests](architecture.md#development-and-validation) exist, but there is no automated live end-to-end test suite. After deploying a new Web build, reload an already-open browser tab once to load its new assemblies before testing.

The storage account intentionally disables blob soft delete so confirmed project deletion is permanent. Blob versioning remains enabled for ordinary overwrites; the deletion API removes every version and snapshot under the project-owned prefixes before deleting Cosmos records. Re-provision the infrastructure before relying on this behavior in an existing environment.

## Speech dictation

Dictation for comics and books reuses the private, Entra-only Foundry account and API managed identity. **There is no MAI-Transcribe model deployment**, additional resource, queue, secret or role assignment. The documented supported regions are `centralindia`, `centralus`, `eastus`, `northeurope`, `southeastasia`, `swedencentral`, `westeurope`, `westus`, `westus2`; `main.bicep` disables the feature everywhere else.

| azd setting | Default | API configuration |
| --- | --- | --- |
| `SPEECH_DICTATION_ENABLED` | `true`, subject to the region guard | `Speech__Dictation__Enabled` |
| `SPEECH_DICTATION_MODEL` | `MAI-Transcribe-2.5` (`MAI-Transcribe-2` fallback) | `Speech__Dictation__Model` |
| `SPEECH_DICTATION_API_VERSION` | `2025-10-15` | `Speech__Dictation__ApiVersion` |
| Existing Foundry output | Private custom-subdomain endpoint | `Speech__Endpoint` |

The API's local defaults are disabled, five minutes, 500 hints (200 for model 2), and six requests/minute/owner/instance. Optional configuration overrides are bounded by startup validation. Provision before deploying to apply Bicep settings; a rollback/maintenance gate is `azd env set SPEECH_DICTATION_ENABLED false` followed by reviewed provisioning. The Web's `Permissions-Policy` permits `microphone=(self)` while camera/geolocation remain disabled. The browser needs HTTPS or loopback, `getUserMedia`, AudioContext and AudioWorklet; unsupported clients continue typing without a dictation button.

The HTTP adapter starts with `Authorization: Bearer <Entra-token>` for scope `https://cognitiveservices.azure.com/.default`, never a subscription key. **Not verified live:** the exact bearer form, private Speech routing, whether the existing **Cognitive Services User** assignment is sufficient, and a 10 MB multipart upload through Container Apps ingress. From an approved environment inside the private network, verify `GET /api/speech/capabilities` and transcribe synthetic PCM16 mono 16 kHz WAV through the authenticated API. Record status, token form and RBAC sufficiency without recording token/audio/transcript. If service evidence requires the Speech `aad#<resourceId>#<token>` form, adjust only `ISpeechTranscriber`'s adapter and its HTTP-double tests; if a 403 proves the existing role insufficient, review **Cognitive Services Speech User**, never enable keys/public access or add duplicate grants blindly.

The adapter's server-built multipart `definition` is:

```json
{"enhancedMode":{"enabled":true,"model":"MAI-Transcribe-2.5","modelOptions":{"transcribeStyle":"clean","timestamps":"none"}}}
```

Automatic language detection is default; only language-identification failure retries once with `"locales":["fr"]`. Project hints are added by the backend, not the browser. Monitor `MaiStudio.Speech` outcomes, audio seconds and latency for throttling, availability and `auth_failed`. The documented resource defaults are 600 requests/minute and 100 audio hours/day; the per-instance limiter is not a global quota guarantee. Preview/availability, current pricing and real output quality require separate confirmation. See [architecture](architecture.md#speech-dictation) and [privacy](responsible-ai.md#what-data-does-dictation-process).

## Speech narration

Comic/panel and book-chapter narration reuse the existing private Foundry account, custom subdomain and API managed identity. No model deployment, resource, additional role, key, SDK dependency or microphone/autoplay policy change is required. The fourteen supported regions are `francecentral`, `eastasia`, `southeastasia`, `eastus`, `canadacentral`, `eastus2`, `westus`, `westeurope`, `northeurope`, `westus2`, `westus3`, `centralindia`, `swedencentral`, `japaneast`. `main.bicep` combines the explicit flag with that region guard.

| azd setting | Default | API configuration |
| --- | --- | --- |
| `SPEECH_NARRATION_ENABLED` | `true`, subject to the region guard | `Speech__Narration__Enabled` |
| `SPEECH_NARRATION_MODEL` | `MAI-Voice-2.1-Flash` (`MAI-Voice-2.1` selectable) | `Speech__Narration__Model` |
| Existing Foundry output | Private custom-subdomain endpoint | `Speech__Endpoint` |

API local narration defaults are disabled, `fr-FR`, prebuilt `fr-FR-Harper`/`en-US-Harper` with `narrator`, `audio-24khz-96kbitrate-mono-mp3`, 4,000 characters/clip, 30,000 normalized characters/chapter, and 20 synthesis requests/minute/owner/instance. Optional `Speech:Narration` overrides are validated at startup. `GET /api/speech/capabilities` reports audio enablement and allowed locales; transcript plan GETs remain available when synthesis is disabled. Provision before deploying to apply Bicep settings. For a reviewed maintenance rollback, set `SPEECH_NARRATION_ENABLED false` and provision; dictation remains independently configured.

**Observed spike, 25 December 2026:** an authorized console in the existing API container used its current managed identity on **`POST /tts/cognitiveservices/v1`**, with **plain `Authorization: Bearer <Entra-token>`** for Cognitive Services. The account's existing **Cognitive Services User** role was sufficient; no Speech User assignment existed or was added. The requested French Harper Flash voice returned HTTP 200 `audio/mpeg`: 22,464 bytes / 1,872 ms without a style, and 10,080 bytes / 840 ms with `narrator`. Both were decoded and passed stopped/playing/stopped checks through the native Windows MP3 decoder using muted playback. Public access remained disabled and local authentication remained disabled. The first documented variant succeeded, so neither `aad#`/`Speech__ResourceId` nor the SDK fallback was needed. Tokens, resource IDs and private content were not recorded.

The spike is not an end-to-end check of the new deployed routes or a voice-quality evaluation. After the reviewed deployment, use an approved private-network context and authenticated synthetic comic/book to verify capabilities, owner-scoped plan/audio endpoints, saved-text staleness, and a real playlist. Record browser, keyboard and screen-reader evidence separately, including Safari/iOS when available; unit/rendering/JS tests do not prove these. The public-preview model has no SLA and is not recommended for production; failure leaves the transcript usable. Monitor `MaiStudio.Speech` outcomes, synthesized character counts and latency without body logging. See [architecture](architecture.md#on-demand-narration), [user controls](functional-guide.md#listen-to-a-board-panel-or-book-chapter) and [privacy](responsible-ai.md#what-data-does-narration-process).

## Redeploy

Use `azd deploy` for application-only changes and `azd provision` when infrastructure changes. `azd up` performs both.

For the upgrade to `MAI-Image-2.7`, run `azd provision` before `azd deploy` so Foundry creates the new deployment and updates the workload settings. Incremental provisioning leaves the old `MAI-Image-2.5-Pro` deployment name in existing environments. Do not remove that deployment while boards may still need to generate or retry panels using snapshots that reference it.

When upgrading an existing deployment to [visual-bible snapshots](architecture.md#immutable-comic-inputs-and-correlation), deploy the board consumer first with `azd deploy generationjob`, then deploy the new `api` and `web` services. The GitHub deployment workflow uses this ordering. The new job still reads existing snapshots and queue messages. Do not roll back the board worker to a build without v3 support while v3 boards can still be submitted, delivered, or retried.

Foundry project connections become owned by the capability host after the first deployment. The preprovision hook skips those immutable resources only when both hosts are `Succeeded`. Do not remove the hook without replacing this behavior.

### Capability-host detection and overrides

The hook reads the selected azd environment, with process settings taking precedence, and requires a resolved subscription and environment name. It uses `AZURE_RESOURCE_GROUP` or the default `rg-<environment-name>`. Within that group it selects the `AIServices` account by its `azd-env-name` tag **or** its deterministic template name: `<cognitiveServices-prefix>foundry-<environment>-<location-abbreviation>-01-<three-character-suffix>`, with the prefix read from `infra/abbreviations.json` and case-insensitive, regex-escaped environment matching. The account resource does not apply tags, so untagged template-named accounts are supported; `test` never matches `test-dev`. The project remains the fixed `foundry-iq-project`. No match while AIServices accounts exist, or multiple matches, stops provisioning and reports the discovered resource names with sensitive detail redacted. A drift-guard test checks the active Bicep naming contracts; no Azure resource tags are changed.

Both `caphostacc` (account) and `caphostproj` (project) are probed by name (GET) and by LIST using stable ARM API `2025-06-01`. Only an explicit unsupported-API error permits the bounded `2026-03-15-preview` fallback. Every probe reports its level, operation, API version, outcome and `provisioningState`; error details are printed with identifiers and URLs redacted. Empty/malformed JSON, incomplete pagination, inconsistent GET/LIST results, authentication errors, throttling and other indeterminate responses stop provisioning. They never become an automatic `true`.

| Observed state | Automatic decision |
| --- | --- |
| Resource group or account absent; project absent with no account host; both hosts explicitly absent | `true`: create connections and hosts for a first deployment. |
| Both hosts exist and are `Succeeded` | `false`: omit the three BYO connections and both hosts. |
| Only one host exists, including an account host without a project | Stop for owner review; partial deployment. |
| Either host exists in `Failed`, `Canceled`, a transitional or unknown state | Stop for owner review; no resource repair is attempted. |
| Probe result is indeterminate or discovery is ambiguous | Stop with an actionable diagnostic. |

`FOUNDRY_CAPABILITY_HOST_MODE` is a separate, logged input: `auto` by default, `deploy` only for proven-absent hosts, or `skip` to omit connections/hosts explicitly. Overrides still require conclusive probes and never bypass failed/partial-state checks. `deploy` refuses existing hosts. Configure it locally with:

```powershell
azd env set FOUNDRY_CAPABILITY_HOST_MODE auto
```

For CI, use the optional Actions variable of the same name. `DEPLOY_FOUNDRY_CAPABILITY_HOST` is exclusively a computed output, not an override: old persisted or process values are recomputed on each run. The hook saves the decision with `azd env set`, reads that one value back and prints `azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = ...`. Do not dump the complete environment into public logs.

### Upgrade from Storage Queues

This release is a direct transport cutover; it does not copy messages from the former Storage queues. Before provisioning an existing environment, stop new submissions on the old deployment and wait until `generation-jobs`, `book-plan-jobs`, and both panel-notification queues are empty and their persisted operations are terminal. Do not cut over while a worker is processing a message. After the Service Bus deployment is verified, remove orphaned Storage Queue resources only after confirming they contain no recoverable work; incremental ARM provisioning does not delete resources omitted from the new graph.

Provision the active infrastructure before deploying the migrated application. `azd deploy` replaces application images but does not apply the API environment variables declared by Bicep. An API retaining only the former `Storage__JobsQueueName` settings cannot submit Service Bus work, even if the namespace and workers have already been provisioned.

The API requires `ServiceBus__FullyQualifiedNamespace`, `ServiceBus__JobsQueueName`, and `ServiceBus__BookPlanJobsQueueName`; each worker requires the namespace and its own queue name. The namespace has no checked-in fallback: missing configuration stops startup instead of accepting requests that later fail against a placeholder DNS name. For local development, supply `ServiceBus:FullyQualifiedNamespace` through environment variables or user secrets.

If board submission returns `500` with a Service Bus `Name does not resolve` exception, compare the API revision's environment variables with `infra/modules/hosting/container-app.bicep` before changing private DNS. Restore missing settings from the provisioned namespace, or run the reviewed `azd provision` upgrade, then deploy. Check the persisted board status before resubmitting: queue-submission failures leave a failed board with its original prompts. An operator can re-enqueue that exact board with its original owner/project IDs and board ID as the Service Bus message ID; the existing worker resumes it without recreating the project or losing completed panels. Never replay a completed or currently processing board.

For missing progress notifications, verify that both `panel-generation-started` and `panel-generation-completed` Dapr components use `bindings.azure.servicebusqueues`, not `bindings.azure.storagequeues`. Application deployment does not migrate those components. A growing notification queue with no API callback requests indicates an input-binding problem; callback failures instead require inspecting Dapr and SignalR logs. The SignalR SDK uses the API's Azure Identity credential explicitly for Container Apps managed identity.

Distinguish transport from rendering: successful notification callbacks only prove delivery on the API side, and the Web UI has no SignalR subscriber. To diagnose a display problem, verify the saved panel status through the API, that the Studio's five-second status polling is running, and the authenticated image download. Use the Studio-panel smoke check and rendering tests above; do not regenerate an already-successful board just to diagnose browser display.

Image retries honor `retry-after-ms`, `x-ms-retry-after-ms`, and `Retry-After` (seconds or HTTP date). The provider delay is a minimum and is not truncated by the ordinary 30-second exponential-backoff cap. HTTP `429` without a valid delay waits at least one minute before retrying. Retries remain bounded by `Foundry:ImageRetryCount` and cancellation; reduce image parallelism when quota remains constrained. A completed board can contain placeholder panels after individual failures: inspect every panel status, not only the board status, before declaring a generation successful.

## Configure GitHub Actions

Install GitHub CLI and authenticate with `gh auth login`. Select the existing local environment rather than creating a second environment:

```powershell
azd env list
azd env select <environment-name>
azd pipeline config --provider github --auth-type federated -e <environment-name>
```

For a user-assigned managed identity, do not pass `--principal-id` or `--principal-name`: in azd 1.31.1 these options look up an app-registration-backed service principal, not a managed identity. Run the command above without either option. If prompted, select `Federated User Managed Identity (MSI + OIDC)`, then `Use existing User Managed Identity (MSI)`. After selection, azd stores the identity reference in the local `AZURE_PIPELINE_MSI_CLIENT_ID` setting and reuses it on subsequent runs.

Review the proposed role assignments and federated subjects. Accept the subjects detected for this repository, including any owner/repository numeric IDs; do not replace them with a legacy subject format. The workflow does not use a GitHub environment, so branch subjects must match the branch being deployed.

`azd pipeline config` reads variable mappings from `infra/main.parameters.json`; azd 1.31.1 does not discover them from `infra/main.bicepparam`. Both files are intentionally present. Keep all mappings and defaults synchronized. Normal provisioning uses `main.bicepparam`, including the capability-host flag set by the preprovision hook.

Check repository Actions variables after configuration:

| Variable | Value |
| --- | --- |
| `AZURE_ENV_NAME` | The selected local environment name. |
| `AZURE_LOCATION` | The primary region, normally `swedencentral`. |
| `AZURE_RESOURCE_GROUP` | The existing target resource group. Set explicitly when reusing an environment. |
| `AZURE_SUBSCRIPTION_ID` | The target subscription ID. |
| `AZURE_TENANT_ID` | The tenant containing the deployment identity. |
| `AZURE_CLIENT_ID` | The deployment identity's client/application ID. |
| `EXISTING_ENTRA_CLIENT_ID` | Optional repository secret containing the authentication application client ID. When set, skip both Graph modules and manage redirects outside CD. |
| `EXISTING_ENTRA_API_AUDIENCE` | Optional existing API identifier URI; defaults to `api://comics-<environment-name>`. Only used with an existing client ID. |

For example, copy the existing resource group without writing deployment identifiers into tracked files:

```powershell
$resourceGroup = azd env get-value AZURE_RESOURCE_GROUP
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($resourceGroup)) {
    throw 'Select and refresh the existing azd environment before configuring its resource group.'
}
gh variable set AZURE_RESOURCE_GROUP --body $resourceGroup
gh variable list
```

The workflow passes these variables to `azd`, installs .NET 10, and authenticates both `azd` and Azure CLI using OIDC. Azure CLI authentication is required by the preprovision hook; `azd auth login` alone does not authenticate `az`. Deployments to the same environment are serialized to protect capability-host provisioning.

The explicit **Detect Foundry capability hosts** step creates the local CI azd environment and runs the same detector before `azd provision`. Its output is visible even when azd hides successful noninteractive hook output. It exports the computed flag through `GITHUB_ENV` as well as persisting it in azd, so parameter evaluation starts with the decision already available. The retained preprovision hook recomputes it and rejects disagreement with the CI step. This avoids relying on hook/parameter evaluation timing.

If **Provision Infrastructure** fails, **Print failed deployment operations** lists the failed resource-group deployments updated since this run's decision, including nested deployments such as `foundry-capability-host`. It prints each failed operation's resource type/name and error code/message, with identifiers and URLs redacted. It does not print deployment parameters or outputs. A diagnostics query failure is an explicit error, not a successful empty report.

In the next `main` run, look for `Foundry target: account=... project=foundry-iq-project accountHost=caphostacc projectHost=caphostproj`, the GET/LIST outcomes and states, `azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = false`, and `DEPLOY_FOUNDRY_CAPABILITY_HOST = false (both hosts Succeeded; skipping immutable connections and hosts)`. Re-provision progress must **not** list the three BYO connections or either capability host (the module and unrelated monitoring connection can still appear). All five deployments (`generationjob`, `bookplanjob`, `comicpreparationjob`, `api`, `web`) must succeed; each prints `Deployment succeeded: <service>` only after its azd command succeeds. A second consecutive green run on the unchanged environment is the release gate; local checks cannot prove it.

The existing **Validate** workflow runs credential-free stubbed CLI checks for first deployment, explicit absence, healthy hosts, failed/partial states, indeterminate errors, overrides, persistence and CI handoff, alongside the active Bicep compilation. Run them locally with `pwsh -File .\scripts\test-caphost-idempotency.ps1`.

The workflow runs on pushes to `main` and manual dispatches, not on pull requests. The configured federated credential is branch-scoped, so dispatch the workflow from `main`. A dispatch from another branch fails Azure login with `AADSTS700213` unless that exact branch also has a federated credential. Commit and push the workflow and infrastructure mapping only when ready: a push to `main` provisions billable resources and deploys the application.

The pipeline identity always needs Azure deployment/RBAC permissions. It only needs Microsoft Graph permissions when `EXISTING_ENTRA_CLIENT_ID` is empty. Azure Contributor/User Access Administrator assignments do not grant Microsoft Graph application permissions. To keep Graph rights out of CD after an initial privileged deployment, copy the authentication client ID into the repository Actions secret and the audience into the optional repository variable:

```powershell
$authenticationClientId = azd env get-value AZURE_ENTRA_CLIENT_ID
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($authenticationClientId)) {
    throw 'Provision or refresh the selected environment before reading its authentication client ID.'
}
$authenticationAudience = azd env get-value AZURE_ENTRA_API_AUDIENCE
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($authenticationAudience)) {
    throw 'Provision or refresh the selected environment before reading its authentication audience.'
}
gh secret set EXISTING_ENTRA_CLIENT_ID --body $authenticationClientId
gh variable set EXISTING_ENTRA_API_AUDIENCE --body $authenticationAudience
```

These values are public identifiers, but the client ID is stored as a secret to match the repository's deployment configuration. The workflow passes them to azd; it never uses `AZURE_CLIENT_ID` as the application's authentication ID. Redirects and consent must already be configured by an authorized administrator. See [requirements](requirements.md).

Updating azd to the available stable version is recommended, but do not rely on an upgrade alone to repair missing parameter mappings.

## Troubleshooting

### Pipeline configuration cannot find a managed identity passed to `--principal-id`

In azd 1.31.1, `--principal-id` triggers an application lookup even when the supplied client ID belongs to a valid managed identity. An error mentioning `could not find application` therefore does not mean the managed identity was deleted. Remove the option and use the managed-identity selection flow described above. Do not substitute the identity's object ID or resource ID into this option, or create an app registration just to bypass the error.

### Pipeline configuration reports a local prompt without a mapped variable

An error such as `parameter environmentName got its value from a local prompt ...` means that pipeline configuration cannot associate a resolved Bicep parameter with one environment variable. Setting `AZURE_ENV_NAME` alone is insufficient when the mapping file is missing.

Ensure `infra/main.parameters.json` exists and maps `environmentName` to `${AZURE_ENV_NAME}`, then rerun the configuration command for the selected environment. It also maps location, the four container images, and the capability-host flag, preventing the next required parameter from failing in the same way. Defaults match `main.bicepparam`, so old blank image prompt answers are not reused for pipeline configuration.

The command is not transactional: role assignments, federated credentials, and repository variables may already exist when the parameter merge fails. Inspect and reuse the configured identity instead of creating another one. There is no need to delete the local environment, recreate Azure resources, or switch to client secrets.

### `DEPLOYER_PRINCIPAL_ID` is empty

Resolve and set the signed-in user's object ID as shown in step 2. For CI, set the object ID of the automation identity.

### A MAI deployment is unavailable

Confirm the exact model version in the target region and subscription. Availability and quota vary independently. Change Bicep only after choosing a supported replacement and updating the architecture and requirements documentation.

### Capability-host connection is immutable

Run `azd provision` from the repository root so the preprovision hook executes. For `Succeeded` hosts, automatic detection must select `false`. If it stops, inspect the probe level, API, outcome and state; for access/throttling failures resolve the stated read/authentication problem before retrying, not by forcing `deploy`.

For `Failed`/`Canceled` hosts or a partial deployment, stop and give the repository owner the sanitized probe evidence. If ARM returns `UserError: Update of capability is not currently supported`, inspect **Print failed deployment operations** for the exact resource name; do not assume it is the project host solely from azd progress. There is no automated recovery for immutable configuration. Never delete, recreate or rename the account, project, connections, hosts, Cosmos DB, Storage or AI Search to repair this deployment, and never run teardown as a workaround. Any recovery requiring recreation is a separate owner decision, not routine CI maintenance.

### Frontend authentication fails

Run `azd env refresh`, confirm the Entra outputs exist, and redeploy the `web` service. Do not commit generated production values.

When reusing an application, verify `EXISTING_ENTRA_CLIENT_ID`, its tenant, API identifier URI, the `access_as_user` scope/consent, and the SPA login-callback redirect for `SERVICE_WEB_URI`. Provisioning intentionally does not read or repair the registration in this mode.

### Provisioning fails with a Microsoft Graph permission error

If the deployment reports `Authorization_RequestDenied` or insufficient Graph privileges, either use an authorized principal for managed mode or supply `EXISTING_ENTRA_CLIENT_ID` with a preconfigured authentication application. In GitHub Actions, set the repository secret, not just the local azd environment. This only bypasses Graph application management; other failures, including Foundry capability-host errors, must be investigated independently.

### Private service access fails

Check Container Apps VNet integration, private endpoint state, private DNS links, and the managed identity's data-plane roles.

### Projects API returns HTTP 500

Confirm that the configured Cosmos database is `core` and contains the `projects`, `documents`, and `references` containers, each partitioned by `/ownerId`. Re-run `azd provision` after an infrastructure update if a required container is missing.

### SignalR live updates fail

The Web UI no longer subscribes to the notification hub, so a SignalR problem does not affect the Studio's own progress display, which polls saved state every five seconds. It can still matter for other clients or for diagnosing the API's publishing path. Confirm that the API identity has both SignalR App Server and SignalR REST API Owner on the SignalR resource. The first role supports hub negotiation and server connections; the second permits the Dapr output binding to send owner-targeted events. Re-run `azd provision` after changing either assignment.

### Generation remains pending or fails repeatedly

Inspect the correct Service Bus queue, its dead-letter subqueue, job execution history, and Application Insights logs. Each worker receives one message under a five-minute PeekLock and renews the lock every two minutes while processing. On a retryable failure it abandons the message immediately; the fifth failed delivery is dead-lettered. KEDA can run up to `GENERATION_JOB_MAX_EXECUTIONS` workers for each queue.

Check Cosmos status together with queue submission logs: persistence and enqueue are separate operations. A board can remain `Pending` if enqueue fails after persistence. Chapter prose/images are not queued. For a chapter image failure, correlate the API request with its dependency in Application Insights: the dependency path must be `/mai/v1/images/generations`; the API persists `ImageStatus=Failed` and returns sanitized `502` problem details without the prompt or provider response body.

## Remove an environment

Run only when you intend to delete the selected environment and its saved training content:

```powershell
azd down --purge
```

Review the selected environment and resources before confirming. Entra application cleanup and service-specific retention may require separate tenant or service-specific handling. Verify remaining billable resources afterwards. Individual comics and books can be permanently deleted from the authenticated project history.