using 'main.bicep'

// Keep mappings and defaults aligned with main.parameters.json for azd pipeline config.
param environmentName = readEnvironmentVariable('AZURE_ENV_NAME', 'demo')
param location = readEnvironmentVariable('AZURE_LOCATION', 'swedencentral')
param existingEntraClientId = readEnvironmentVariable('EXISTING_ENTRA_CLIENT_ID', '')
param existingEntraApiAudience = readEnvironmentVariable('EXISTING_ENTRA_API_AUDIENCE', '')
param imageGenerationMaxParallelism = int(readEnvironmentVariable('IMAGE_GENERATION_MAX_PARALLELISM', '3'))
param generationJobMaxExecutions = int(readEnvironmentVariable('GENERATION_JOB_MAX_EXECUTIONS', '3'))
param speechDictationRequested = toLower(readEnvironmentVariable('SPEECH_DICTATION_ENABLED', 'true')) == 'true'
param speechDictationModel = readEnvironmentVariable('SPEECH_DICTATION_MODEL', 'MAI-Transcribe-2.5')
param speechDictationApiVersion = readEnvironmentVariable('SPEECH_DICTATION_API_VERSION', '2025-10-15')
param speechNarrationRequested = toLower(readEnvironmentVariable('SPEECH_NARRATION_ENABLED', 'true')) == 'true'
param speechNarrationModel = readEnvironmentVariable('SPEECH_NARRATION_MODEL', 'MAI-Voice-2.1-Flash')
param assistantStudioEnabled = toLower(readEnvironmentVariable('ASSISTANT_STUDIO_ENABLED', 'false')) == 'true'

param apiContainerImage = readEnvironmentVariable(
	'SERVICE_API_IMAGE_NAME',
	'mcr.microsoft.com/dotnet/samples:aspnetapp@sha256:b8e94412a96b19ac12c78a7064af1bb0a6f584e752b9de7cc31ca4d45ead36b0'
)
param generationJobContainerImage = readEnvironmentVariable(
	'SERVICE_GENERATIONJOB_IMAGE_NAME',
	'mcr.microsoft.com/dotnet/samples:dotnetapp'
)
param bookPlanGenerationJobContainerImage = readEnvironmentVariable(
	'SERVICE_BOOKPLANJOB_IMAGE_NAME',
	'mcr.microsoft.com/dotnet/samples:dotnetapp'
)
param comicPreparationJobContainerImage = readEnvironmentVariable(
	'SERVICE_COMICPREPARATIONJOB_IMAGE_NAME',
	'mcr.microsoft.com/dotnet/samples:dotnetapp'
)

// Deploy the Foundry BYO connections and Agents capability host.
// This value is auto-managed by the 'set-caphost-idempotency-flag' preprovision hook
// (scripts/set-caphost-idempotency-flag.ps1): it is set to 'true' on the first deployment
// and automatically flipped to 'false' on subsequent re-provisions once the capability host
// exists (the connections become locked once owned by the capability host). This makes
// 'azd provision' idempotent. The distinct FOUNDRY_CAPABILITY_HOST_MODE setting
// selects auto, deploy (absent hosts only), or skip; this flag is never an override.
param deployFoundryCapabilityHost = toLower(readEnvironmentVariable('DEPLOY_FOUNDRY_CAPABILITY_HOST', 'true')) == 'true'
