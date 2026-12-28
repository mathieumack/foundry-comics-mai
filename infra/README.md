# Infrastructure

[`main.bicep`](main.bicep) is the active resource-group-scoped deployment entry point selected by the root `azure.yaml`. [`main.bicepparam`](main.bicepparam) maps the `azd` environment to its parameters.

[`main.parameters.json`](main.parameters.json) supplies the environment-variable mappings read by `azd pipeline config`, including in azd 1.31.1, which does not discover them from `.bicepparam`. Keep its mappings and defaults aligned with `main.bicepparam`; normal provisioning still uses `main.bicepparam`.

The deployment creates monitoring, a user-assigned managed identity, virtual networking and private DNS, Storage, Service Bus Premium, AI Search, Cosmos DB, Azure SignalR Service, Microsoft Foundry and its project capability host, Container Registry, the Container Apps API, two separate Container Apps Jobs (board generation and book planning), Static Web Apps, and the required role assignments. Service Bus hosts the board, book-plan and two panel-notification queues; the API's Dapr sidecar consumes notification queues through `bindings.azure.servicebusqueues` and sends owner-targeted SignalR updates. It also manages an Entra application unless `EXISTING_ENTRA_CLIENT_ID` is supplied; reuse mode skips both Microsoft Graph modules, including redirect updates. See [authentication application management](../docs/deployment.md#choose-authentication-application-management).

Application-only `azd deploy` does not apply Bicep environment-variable or Dapr-component changes. Follow the [Storage Queues upgrade sequence](../docs/deployment.md#upgrade-from-storage-queues) when updating an older environment.

The active graph includes the shared **Comics operations** Azure Monitor Workbook, linked to Application Insights. See the [telemetry and access guidance](../docs/architecture.md#async-telemetry) ([Français](../docs/architecture.fr.md#télémétrie-asynchrone)).

Dictation reuses the existing private, Entra-only Foundry account: no Speech model deployment, resource, queue or additional role assignment. `SPEECH_DICTATION_ENABLED` defaults to `true`, but `main.bicep` enables it only in the nine supported MAI-Transcribe regions. `SPEECH_DICTATION_MODEL` defaults to `MAI-Transcribe-2.5` (fallback `MAI-Transcribe-2`); `SPEECH_DICTATION_API_VERSION` is `2025-10-15`. These map to `Speech__Endpoint` and `Speech__Dictation__*` on the API. Provision before deploying to apply them. The Web microphone policy allows only its own origin. See the [Speech deployment checks](../docs/deployment.md#speech-dictation) ([Français](../docs/deployment.fr.md#dictée-vocale)) for private-network, managed-identity/RBAC and ingress checks that compilation cannot establish.

Do not call modules directly for normal deployments. Use the root `azd` workflow described in [the deployment guide](../docs/deployment.md). See [the architecture guide](../docs/architecture.md) for resource relationships and security boundaries.

On-demand comic and book-chapter narration uses the same private account and API identity. `SPEECH_NARRATION_ENABLED` defaults to `true`, subject to the fourteen-region MAI-Voice guard; `SPEECH_NARRATION_MODEL` defaults to `MAI-Voice-2.1-Flash` (`MAI-Voice-2.1` is configurable). They map to `Speech__Narration__Enabled` and `Speech__Narration__Model`. The December 2026 spike succeeded from the existing API container with a plain Cognitive Services Entra bearer on `/tts/cognitiveservices/v1` and its existing **Cognitive Services User** role: HTTP 200, `audio/mpeg`, a natively decoded playable MP3. No `Speech__ResourceId`, additional role, key, public-network exception, SDK dependency or model deployment is needed. Provision before deploying to apply settings. See [narration configuration and remaining live checks](../docs/deployment.md#speech-narration) ([Français](../docs/deployment.fr.md#narration-vocale)).

Validate the active graph with:

`ASSISTANT_STUDIO_ENABLED` defaults to `false` in both parameter mappings and becomes the same API setting. It adds no Azure resource or model. The Web reads authenticated API capabilities instead of an independent build-time flag. The owner approved disabled-flag UI development and synthetic local checks, but the [model evaluation remains NO-GO](../docs/assistant-studio-intent-evaluation.md) ([Français](../docs/assistant-studio-intent-evaluation.fr.md)) and still blocks production activation. See [assistant settings](../docs/deployment.md) ([Français](../docs/deployment.fr.md)) for configurable per-instance caps; this change does not authorize provisioning or a live preparation smoke test.

```powershell
az bicep build --file .\infra\main.bicep
azd show --output json
```