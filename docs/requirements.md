# Requirements

Language: **English** | [Français](requirements.fr.md)

This environment is intended solely for training and discovery of Azure services and MAI models. Read the [educational disclaimer and transparency FAQ](responsible-ai.md) before provisioning.

## Local tools

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [PowerShell 7](https://learn.microsoft.com/powershell/)
- [Docker](https://docs.docker.com/get-docker/)
- [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli)
- [Azure Developer CLI](https://learn.microsoft.com/azure/developer/azure-developer-cli/install-azd)
- Git

`azd` uses remote container builds, but Docker remains useful for local container validation.

GitHub Actions setup additionally requires [GitHub CLI](https://cli.github.com/) locally. The workflow installs .NET 10 and azd, and signs both azd and Azure CLI in with OIDC. Parameter mappings for pipeline configuration are maintained in `infra/main.parameters.json` alongside `infra/main.bicepparam`; see [deployment](deployment.md#configure-github-actions).

Pull-request validation and GitHub Actions-based Copilot setup are separate, credential-free workflows using .NET 10, PowerShell, and Azure CLI/Bicep on Ubuntu. They do not need an azd environment or Azure login. See [agent development](agent-development.md#setup-and-validation) for execution-environment limits and required-check setup.

```powershell
dotnet --version
pwsh --version
docker version
az version
azd version
```

## Azure access

You need an Azure subscription and a Microsoft Entra tenant where you can create the resources declared in `infra/main.bicep` and create role assignments. By default, the deployment also creates or updates an Entra application through the Microsoft Graph Bicep extension, requiring the corresponding Graph permissions.

Alternatively, set `EXISTING_ENTRA_CLIENT_ID` to reuse a preconfigured authentication application in the deployment tenant. Both Graph modules are then skipped, so the deployment identity does not need Graph application-management rights. An authorized administrator must configure the API scope, permissions/consent, and SPA redirect URIs separately. The API identifier URI defaults to `api://comics-<environment-name>`; use `EXISTING_ENTRA_API_AUDIENCE` for a different URI. See [authentication application management](deployment.md#choose-authentication-application-management) for the contract and CD setup.

Organization policies may require an administrator to grant these capabilities. The deployment does not accept a client secret as a substitute.

## Region and model capacity

The default primary location is `swedencentral`. Static Web Apps is explicitly provisioned in `westeurope`, not in the primary location. Before provisioning, confirm that the target subscription and region support:

- `MAI-Thinking-1`, version `2026-06-01`, with `GlobalStandard` capacity 500.
- [`MAI-Image-2.7` (preview)](https://learn.microsoft.com/en-us/azure/foundry/foundry-models/how-to/use-foundry-models-mai-image), version `2026-11-02`, with `GlobalStandard` capacity 2.
- Azure AI Search Standard, Azure SignalR Service Standard, Azure Service Bus Premium, Cosmos DB, Container Apps, Container Registry Premium, and the required private endpoint types. Service Bus Premium is required because this deployment disables public access and uses a private endpoint.

Catalog availability does not reserve capacity. Confirm model quota separately in Microsoft Foundry or through your Azure quota process. If a model version or capacity is unavailable, update and validate the Bicep model definitions before provisioning.

The comic and book Studio are always available (no rollout flag) and reuse the existing `MAI-Thinking-1` prompt deployment; they add no model or Azure resource. This follows the owner's 28 December 2026 rollout decisions despite the [historical intent evaluation remaining NO-GO](assistant-studio-intent-evaluation.md), not a newly passed evaluation. Since #147 the Studio is the only Web creation and editing surface: the classic editors it replaces are retired, and the workflows it does not replace stay reachable as focused [author tools](functional-guide.md#use-the-author-tools) and the retained lettering editor. See [product gates](deployment.md#studio-rollout-and-product-gates). No additional real-model evaluation or paid smoke test was authorized for activation.

Speech dictation for comics and books uses `MAI-Transcribe-2.5` through the fast transcription API, not a new model deployment. The existing private Foundry account/custom subdomain and API managed identity are reused, with no key. The default `swedencentral` is supported; the [region guard and settings](deployment.md#speech-dictation) disable dictation elsewhere. Check current availability/preview status, quota (documented default 600 requests/minute, 100 audio hours/day) and pricing before a workshop. Unit tests/compilation do not establish live Speech RBAC, the bearer form, private routing, ingress upload limits or recognition quality. Microphone capture requires a secure browser origin and AudioWorklet support.

On-demand narration for boards, panels and saved book chapters uses the same private account and identity with `MAI-Voice-2.1-Flash` by default; `MAI-Voice-2.1` is configurable. No model deployment or new dependency is needed. The actual private-account spike established the plain Entra REST path and existing **Cognitive Services User** role with playable French Harper MP3 output. The [narration region guard/settings](deployment.md#speech-narration) enable audio only in fourteen supported regions. This is a public preview without an SLA, not recommended for production. A full deployed application, real screen reader and Safari/iOS still require separate checks.

## Deployment principal

`DEPLOYER_PRINCIPAL_ID` is required because Bicep grants the deploying user data-plane access to provisioned resources. For an interactive Azure CLI user:

```powershell
$principalId = az ad signed-in-user show --query id --output tsv
azd env set DEPLOYER_PRINCIPAL_ID $principalId
```

For automation, use the object ID of the deployment service principal or workload identity and ensure it has equivalent deployment permissions.

## Cost and production readiness

The environment creates billable AI model deployments, AI Search Standard, SignalR Service Standard, Service Bus Premium, Container Registry Premium, networking, storage, Cosmos DB, monitoring, and three event-driven Container Apps Jobs: board generation, book-plan generation, and text-only comic preparation. Review current Azure pricing and quotas before deployment.

Create a budget and cost alerts, use non-sensitive training inputs, and plan environment teardown. Event-driven jobs can scale to zero, but that does not make the complete environment free while idle. AI Search and the Foundry capability host are provisioned even though current generation flows do not use search retrieval or hosted-agent orchestration.

The repository is not intended for production use. Confirmed project deletion removes every stored blob version and the deployment disables blob soft delete, so deleted project artifacts cannot be recovered through the application's storage account. Any independent adaptation would need its own assessment of content safety, private ingress, CORS, availability, backup and retention, alerting, rate limits, image moderation, and lifecycle policies. MIT grants no warranty or production-readiness guarantee.