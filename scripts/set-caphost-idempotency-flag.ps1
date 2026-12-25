# Copyright (c) Microsoft Corporation.
# Licensed under the MIT License.
#
# This solution is provided for testing, learning, and evaluation purposes only.
# It is not intended for production use. Microsoft provides no support or guarantees.
# Use at your own risk.

param(
    [switch] $InitializeEnvironment,
    [switch] $Diagnostics,
    [switch] $FunctionsOnly
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

function Protect-CliDetail([string] $Text) {
    foreach ($key in @('AZURE_SUBSCRIPTION_ID', 'AZURE_TENANT_ID', 'AZURE_CLIENT_ID', 'EXISTING_ENTRA_CLIENT_ID')) {
        $value = [Environment]::GetEnvironmentVariable($key)
        if ($value) { $Text = $Text.Replace($value, '[REDACTED]') }
    }
    $Text = $Text -replace '(?i)[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}', '[REDACTED]'
    $Text = $Text -replace 'https?://[^\s"''<>]+', '[REDACTED-URL]'
    $Text = $Text -replace '(?i)(Bearer\s+)\S+', '$1[REDACTED]'
    $Text = $Text -replace 'eyJ[\w-]+\.[\w-]+\.[\w-]+', '[REDACTED]'
    return $Text.Trim()
}

function Invoke-Cli([string] $Command, [string[]] $Arguments) {
    $raw = & $Command @Arguments 2>&1
    return [pscustomobject]@{ ExitCode = $LASTEXITCODE; Text = ($raw | Out-String).Trim() }
}

function Invoke-CheckedCli([string] $Command, [string[]] $Arguments, [string] $Operation) {
    $result = Invoke-Cli $Command $Arguments
    if ($result.ExitCode -ne 0) {
        throw "$Operation failed (exit $($result.ExitCode)): $(Protect-CliDetail $result.Text)"
    }
    return $result.Text
}

function Convert-CliJson([string] $Text, [string] $Operation) {
    try {
        if ([string]::IsNullOrWhiteSpace($Text)) { throw 'Empty response.' }
        return ,(ConvertFrom-Json -InputObject $Text -Depth 100 -NoEnumerate -ErrorAction Stop)
    }
    catch {
        throw "$Operation returned invalid or empty JSON; provisioning stopped."
    }
}

function Invoke-ArmProbe([string] $Path, [string] $Label, [string] $ApiVersion = '2025-06-01') {
    $result = Invoke-Cli 'az' @('rest', '--method', 'get', '--url',
        "https://management.azure.com${Path}?api-version=$ApiVersion", '--only-show-errors', '--output', 'json')
    $status = 'Found'
    $body = $null
    $detail = ''
    if ($result.ExitCode -eq 0) {
        try { $body = Convert-CliJson $result.Text $Label }
        catch {
            $status = 'Indeterminate'
            $detail = $_.Exception.Message
        }
    }
    else {
        $detail = Protect-CliDetail $result.Text
        # Only explicit ARM error codes prove absence; a 404 in arbitrary text does not.
        $code = ''
        if ($result.Text -match '(?i)(?:ERROR:\s*\(|"code"\s*:\s*")(?<code>[a-z0-9]+)') {
            $code = $Matches.code
        }
        $status = switch ($code) {
            { $_ -in 'ResourceNotFound', 'ResourceGroupNotFound', 'NotFound' } { 'NotFound'; break }
            { $_ -in 'InvalidApiVersionParameter', 'UnsupportedApiVersion', 'NoRegisteredProviderFound' } { 'UnsupportedApi'; break }
            default { 'Indeterminate' }
        }
    }
    $state = if ($body.properties.provisioningState) { $body.properties.provisioningState } else { 'n/a' }
    Write-Host "Foundry probe: $Label api=$ApiVersion outcome=$status provisioningState=$state"
    if ($detail) { Write-Host "Foundry probe detail: $detail" }
    return [pscustomobject]@{ Status = $status; Body = $body }
}

function Get-HostProbe([string] $Path, [string] $Name, [string] $Label) {
    $results = @{}
    foreach ($operation in @('GET', 'LIST')) {
        $probePath = if ($operation -eq 'GET') { "$Path/$Name" } else { $Path }
        $probe = Invoke-ArmProbe $probePath "$Label $operation"
        if ($probe.Status -eq 'UnsupportedApi') {
            Write-Host "Foundry probe fallback: $Label $operation api=2026-03-15-preview"
            $probe = Invoke-ArmProbe $probePath "$Label $operation" '2026-03-15-preview'
        }
        if ($probe.Status -notin 'Found', 'NotFound') {
            throw "$Label $operation is indeterminate. Check Azure CLI authentication, ARM read permissions, API support and throttling; provisioning stopped."
        }
        if ($operation -eq 'LIST' -and $probe.Status -eq 'Found') {
            if ($probe.Body.value -isnot [array] -or $probe.Body.nextLink) {
                throw "$Label LIST is incomplete or malformed; provisioning stopped."
            }
            $hosts = @($probe.Body.value)
            foreach ($hostResource in $hosts) {
                $hostName = ($hostResource.name -split '/')[-1]
                Write-Host "Foundry host: $Label name=$hostName provisioningState=$($hostResource.properties.provisioningState)"
                if ($hostName -ne $Name) { throw "$Label has an unexpected host '$hostName'; owner review required." }
            }
            $probe = if ($hosts.Count -eq 0) {
                [pscustomobject]@{ Status = 'NotFound'; Body = $null }
            } else { [pscustomobject]@{ Status = 'Found'; Body = $hosts[0] } }
        }
        if ($probe.Status -eq 'Found' -and ($probe.Body.name -split '/')[-1] -ne $Name) {
            throw "$Label returned an unexpected resource name; provisioning stopped."
        }
        $results[$operation] = $probe
    }
    if ($results.GET.Status -ne $results.LIST.Status -or
        $results.GET.Body.properties.provisioningState -ne $results.LIST.Body.properties.provisioningState) {
        throw "$Label GET and LIST disagree; provisioning stopped. Retry the read after checking ARM state."
    }
    return [pscustomobject]@{
        Status = $results.GET.Status
        State = [string] $results.GET.Body.properties.provisioningState
    }
}

function Get-CapabilityHostDecision($AccountHost, $ProjectHost, [string] $Mode = 'auto') {
    if ($Mode -notin 'auto', 'deploy', 'skip') { throw 'FOUNDRY_CAPABILITY_HOST_MODE must be auto, deploy or skip.' }
    foreach ($hostProbe in @($AccountHost, $ProjectHost)) {
        if ($hostProbe.Status -notin 'Found', 'NotFound') { throw 'Indeterminate host probe; provisioning stopped.' }
        if ($hostProbe.Status -eq 'Found' -and $hostProbe.State -ne 'Succeeded') {
            throw "Capability host provisioningState=$($hostProbe.State); owner review required. Do not delete or recreate it."
        }
    }
    if ($AccountHost.Status -ne $ProjectHost.Status) {
        throw 'Partial capability-host deployment (account/project mismatch); owner review required. Do not delete or recreate resources.'
    }
    if ($Mode -eq 'deploy' -and $AccountHost.Status -eq 'Found') {
        throw 'deploy mode cannot update existing immutable capability hosts; use auto or skip.'
    }
    $value = if ($Mode -eq 'skip' -or $AccountHost.Status -eq 'Found') { 'false' } else { 'true' }
    $reason = if ($Mode -eq 'skip') { 'explicit skip' } elseif ($value -eq 'false') {
        'both hosts Succeeded; skipping immutable connections and hosts'
    } else { 'both hosts absent; first deployment' }
    return [pscustomobject]@{ Value = $value; Reason = $reason }
}

function Get-DeploymentSettings {
    $values = @{}
    $text = Invoke-CheckedCli 'azd' @('env', 'get-values') 'Reading selected azd environment'
    foreach ($line in ($text -split '\r?\n')) {
        if ($line -match '^([A-Z][A-Z0-9_]*)="(.*)"$') { $values[$Matches[1]] = $Matches[2] }
    }
    foreach ($key in @('AZURE_SUBSCRIPTION_ID', 'AZURE_RESOURCE_GROUP', 'AZURE_ENV_NAME', 'FOUNDRY_CAPABILITY_HOST_MODE')) {
        $processValue = [Environment]::GetEnvironmentVariable($key)
        if (-not [string]::IsNullOrWhiteSpace($processValue)) { $values[$key] = $processValue }
    }
    foreach ($key in @('AZURE_SUBSCRIPTION_ID', 'AZURE_ENV_NAME')) {
        if ([string]::IsNullOrWhiteSpace($values[$key])) { throw "$key is unresolved; select and configure the intended azd environment." }
    }
    if (-not $values.AZURE_RESOURCE_GROUP) { $values.AZURE_RESOURCE_GROUP = "rg-$($values.AZURE_ENV_NAME)" }
    if (-not $values.FOUNDRY_CAPABILITY_HOST_MODE) { $values.FOUNDRY_CAPABILITY_HOST_MODE = 'auto' }
    if ($values.FOUNDRY_CAPABILITY_HOST_MODE -notin 'auto', 'deploy', 'skip') {
        throw 'FOUNDRY_CAPABILITY_HOST_MODE must be auto, deploy or skip.'
    }
    return $values
}

function Set-Flag($Decision) {
    if ($env:CI_FOUNDRY_CAPABILITY_HOST_DECISION -and $env:CI_FOUNDRY_CAPABILITY_HOST_DECISION -ne $Decision.Value) {
        throw 'CI pre-step and preprovision decisions disagree; provisioning stopped.'
    }
    Invoke-CheckedCli 'azd' @('env', 'set', 'DEPLOY_FOUNDRY_CAPABILITY_HOST', $Decision.Value) 'Saving capability-host flag' | Out-Null
    $saved = Invoke-CheckedCli 'azd' @('env', 'get-value', 'DEPLOY_FOUNDRY_CAPABILITY_HOST') 'Verifying capability-host flag'
    if ($saved -ne $Decision.Value) { throw 'azd persisted flag differs from the detected decision; provisioning stopped.' }
    $env:DEPLOY_FOUNDRY_CAPABILITY_HOST = $Decision.Value
    Write-Host "azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = $saved"
    Write-Host "DEPLOY_FOUNDRY_CAPABILITY_HOST = $($Decision.Value) ($($Decision.Reason))"
    if ($InitializeEnvironment -and $env:GITHUB_ENV) {
        Add-Content -LiteralPath $env:GITHUB_ENV -Value "DEPLOY_FOUNDRY_CAPABILITY_HOST=$saved"
        Add-Content -LiteralPath $env:GITHUB_ENV -Value "CI_FOUNDRY_CAPABILITY_HOST_DECISION=$saved"
        Add-Content -LiteralPath $env:GITHUB_ENV -Value "DEPLOYMENT_DIAGNOSTICS_SINCE=$([DateTime]::UtcNow.ToString('o'))"
    }
}

function Show-FailedDeploymentOperations {
    if (-not $env:AZURE_RESOURCE_GROUP -or -not $env:AZURE_SUBSCRIPTION_ID -or -not $env:DEPLOYMENT_DIAGNOSTICS_SINCE) {
        throw 'Failed-operation diagnostics require the CI resource group, subscription and start timestamp.'
    }
    $scope = @('--resource-group', $env:AZURE_RESOURCE_GROUP, '--subscription', $env:AZURE_SUBSCRIPTION_ID, '--only-show-errors', '--output', 'json')
    $query = "[?properties.provisioningState=='Failed' && properties.timestamp>='$($env:DEPLOYMENT_DIAGNOSTICS_SINCE)'].name"
    $names = Invoke-CheckedCli 'az' (@('deployment', 'group', 'list', '--query', $query) + $scope) 'Listing failed deployments'
    $deployments = Convert-CliJson $names 'Listing failed deployments'
    if ($deployments -isnot [array]) { throw 'Failed deployment list is malformed.' }
    if ($deployments.Count -eq 0) { Write-Host 'Foundry diagnostics: no failed deployments since the CI decision.' }
    foreach ($name in $deployments) {
        Write-Host "Failed deployment operations: $name"
        $operations = Invoke-CheckedCli 'az' (@('deployment', 'operation', 'group', 'list', '--name', $name,
            '--query', "[?properties.provisioningState=='Failed'].{type:properties.targetResource.resourceType,name:properties.targetResource.resourceName,statusMessage:properties.statusMessage}") + $scope) "Reading failed operations for $name"
        $failed = Convert-CliJson $operations "Reading failed operations for $name"
        if ($failed -isnot [array]) { throw "Failed operation list for $name is malformed." }
        foreach ($operation in $failed) {
            $status = $operation.statusMessage
            if ($status -is [string]) {
                # ARM statusMessage may be an object or a JSON-encoded string.
                $status = Convert-CliJson $status "Reading statusMessage for $name"
            }
            $detail = [ordered]@{
                type = $operation.type
                name = $operation.name
                code = $status.error.code
                message = $status.error.message
            } | ConvertTo-Json -Depth 20
            Write-Host (Protect-CliDetail $detail)
        }
    }
}

function Invoke-CapabilityHostDetection {
    $settings = Get-DeploymentSettings
    $subscriptionId = $settings.AZURE_SUBSCRIPTION_ID
    $resourceGroup = $settings.AZURE_RESOURCE_GROUP
    $envName = $settings.AZURE_ENV_NAME
    $mode = $settings.FOUNDRY_CAPABILITY_HOST_MODE
    Write-Host "Foundry detection: environment=$envName resourceGroup=$resourceGroup mode=$mode"
    $absent = [pscustomobject]@{ Status = 'NotFound'; State = '' }
    $rgExists = Invoke-CheckedCli 'az' @('group', 'exists', '--name', $resourceGroup, '--subscription', $subscriptionId, '--only-show-errors') 'Resource group probe'
    Write-Host "Foundry probe: resource group outcome=$rgExists"
    if ($rgExists -eq 'false') {
        Set-Flag (Get-CapabilityHostDecision $absent $absent $mode)
        return
    }
    if ($rgExists -ne 'true') { throw 'Resource group probe is indeterminate; provisioning stopped.' }
    $raw = Invoke-CheckedCli 'az' @('cognitiveservices', 'account', 'list', '--resource-group', $resourceGroup,
        '--subscription', $subscriptionId, '--only-show-errors', '--output', 'json') 'Foundry account discovery'
    $accounts = Convert-CliJson $raw 'Foundry account discovery'
    if ($accounts -isnot [array]) { throw 'Foundry account discovery is malformed; provisioning stopped.' }
    $foundryAccounts = @($accounts | Where-Object kind -eq 'AIServices')
    $abbreviations = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\infra\abbreviations.json') -Raw | ConvertFrom-Json
    $prefix = [string] $abbreviations.cognitiveServices
    if ([string]::IsNullOrWhiteSpace($prefix)) { throw 'Foundry account naming prefix is unresolved; provisioning stopped.' }
    $namePattern = '^' + [regex]::Escape("${prefix}foundry-$envName") + '-[a-z0-9]+-01-[a-z0-9]{3}$'
    $matches = @($foundryAccounts | Where-Object {
        $_.tags.'azd-env-name' -eq $envName -or $_.name -match $namePattern
    })
    $accountNames = Protect-CliDetail (($foundryAccounts | ForEach-Object name) -join ', ')
    if ($matches.Count -eq 0 -and $foundryAccounts.Count -gt 0) {
        throw "Existing Foundry accounts do not match the environment tag or template name; owner must verify the target. AIServices accounts found: $accountNames. Provisioning stopped."
    }
    if ($matches.Count -gt 1) { throw "Multiple Foundry accounts match the environment; owner must verify the target. AIServices accounts found: $accountNames." }
    if ($matches.Count -eq 0) {
        Write-Host 'Foundry probe: account outcome=NotFound'
        Set-Flag (Get-CapabilityHostDecision $absent $absent $mode)
        return
    }
    $account = $matches[0].name
    $project = 'foundry-iq-project'
    Write-Host "Foundry target: account=$account project=$project accountHost=caphostacc projectHost=caphostproj"
    $path = "/subscriptions/$subscriptionId/resourceGroups/$resourceGroup/providers/Microsoft.CognitiveServices/accounts/$account"
    $accountHost = Get-HostProbe "$path/capabilityHosts" 'caphostacc' 'account/caphostacc'
    $projectProbe = Invoke-ArmProbe "$path/projects/$project" "project/$project"
    if ($projectProbe.Status -notin 'Found', 'NotFound') { throw 'Project probe is indeterminate; check ARM access and API support. Provisioning stopped.' }
    $projectHost = if ($projectProbe.Status -eq 'NotFound') { $absent } else {
        Get-HostProbe "$path/projects/$project/capabilityHosts" 'caphostproj' 'project/caphostproj'
    }
    Set-Flag (Get-CapabilityHostDecision $accountHost $projectHost $mode)
}

if ($FunctionsOnly) { return }
try {
    if ($Diagnostics) {
        Show-FailedDeploymentOperations
    }
    else {
        if ($InitializeEnvironment) {
            if (-not $env:AZURE_ENV_NAME) { throw 'AZURE_ENV_NAME is required to initialize the CI environment.' }
            Invoke-CheckedCli 'azd' @('env', 'new', $env:AZURE_ENV_NAME, '--no-prompt') 'Initializing CI azd environment' | Out-Null
        }
        Invoke-CapabilityHostDetection
    }
}
catch {
    if (-not $Diagnostics) { Write-Host 'DEPLOY_FOUNDRY_CAPABILITY_HOST = blocked (detection failed; provisioning stopped)' }
    throw (Protect-CliDetail $_.Exception.Message)
}
