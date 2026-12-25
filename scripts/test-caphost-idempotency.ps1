$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1') -FunctionsOnly

$keys = @('AZURE_SUBSCRIPTION_ID', 'AZURE_RESOURCE_GROUP', 'AZURE_ENV_NAME', 'FOUNDRY_CAPABILITY_HOST_MODE',
    'DEPLOY_FOUNDRY_CAPABILITY_HOST', 'CI_FOUNDRY_CAPABILITY_HOST_DECISION', 'GITHUB_ENV', 'DEPLOYMENT_DIAGNOSTICS_SINCE')
$original = @{}
foreach ($key in $keys) { $original[$key] = [Environment]::GetEnvironmentVariable($key) }
$githubEnvironment = Join-Path ([IO.Path]::GetTempPath()) "caphost-test-$([Guid]::NewGuid()).env"
$passed = 0

function Assert-Equal($Actual, $Expected, [string] $Label) {
    if ($Actual -cne $Expected) { throw "$Label expected '$Expected', got '$Actual'." }
}

function Assert-Fails([scriptblock] $Action, [string] $Pattern) {
    $message = ''
    try { & $Action | Out-Null } catch { $message = $_.Exception.Message }
    if ($message -notmatch $Pattern) { throw "Expected failure matching '$Pattern', got '$message'." }
}

function Reset-Scenario {
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $null) }
    $env:AZURE_SUBSCRIPTION_ID = 'test-subscription'
    $env:AZURE_RESOURCE_GROUP = 'rg-test'
    $env:AZURE_ENV_NAME = 'test'
    $script:scenario = @{
        Group = 'true'; Accounts = 'present'; Project = 'Found'; AccountHost = 'NotFound'; ProjectHost = 'NotFound'
        AccountState = 'Succeeded'; ProjectState = 'Succeeded'; ErrorCode = 'AuthorizationFailed'
        Mode = 'auto'; SavedFlag = 'true'
    }
    $script:calls = [Collections.Generic.List[string]]::new()
}

function Host-Response([string] $Level, [bool] $List, [bool] $Preview) {
    $status = $scenario["${Level}Host"]
    if ($scenario.Unsupported -and -not $Preview) {
        $global:LASTEXITCODE = 1
        return 'ERROR: (InvalidApiVersionParameter) Unsupported API version.'
    }
    if ($scenario.Error) {
        $global:LASTEXITCODE = 1
        if ($scenario.ErrorText) { return $scenario.ErrorText }
        return "ERROR: ($($scenario.ErrorCode)) ARM read failed."
    }
    if ($scenario.Malformed) { return '' }
    if ($status -eq 'NotFound' -and (-not $List -or $scenario.ListNotFound)) {
        $global:LASTEXITCODE = 1
        return 'ERROR: (ResourceNotFound) Host absent.'
    }
    $name = if ($Level -eq 'Account') { 'caphostacc' } else { 'caphostproj' }
    $hostResource = @{ name = $name; properties = @{ provisioningState = $scenario["${Level}State"] } }
    if ($List) {
        $body = @{ value = @() }
        if ($status -ne 'NotFound' -or $scenario.Disagree) { $body.value = @($hostResource) }
        if ($scenario.UnexpectedHost) { $body.value = @(@{ name = 'another-host'; properties = @{ provisioningState = 'Succeeded' } }) }
        if ($scenario.ListMalformed) { $body.value = $null }
        if ($scenario.Pagination) { $body.nextLink = 'https://management.azure.com/next-page' }
        return ConvertTo-Json -InputObject $body -Depth 10 -Compress
    }
    return ConvertTo-Json -InputObject $hostResource -Depth 10 -Compress
}

function az {
    $global:LASTEXITCODE = 0
    $calls.Add("az $($args -join ' ')")
    if ($args[0] -eq 'group') {
        if ($scenario.GroupError) { $global:LASTEXITCODE = 1; return 'ERROR: (AuthorizationFailed) Resource group read denied.' }
        return $scenario.Group
    }
    if ($args[0] -eq 'cognitiveservices') {
        if ($scenario.AccountJson) { return $scenario.AccountJson }
        switch ($scenario.Accounts) {
            'absent' { return '[]' }
            'ambiguous' { return '[{"name":"one","kind":"AIServices","tags":{"azd-env-name":"test"}},{"name":"two","kind":"AIServices","tags":{"azd-env-name":"test"}}]' }
            'untagged' { return '[{"name":"one","kind":"AIServices"}]' }
            'malformed' { return '{}' }
            default { return '[{"name":"cog-foundry-test-swc-01-abc","kind":"AIServices"}]' }
        }
    }
    if ($args[0] -eq 'deployment') {
        if ($scenario.DiagnosticsError) { $global:LASTEXITCODE = 1; return 'ERROR: (AuthorizationFailed) Cannot read deployments.' }
        if ($args[1] -eq 'group') { return '["main-test","foundry-capability-host"]' }
        $status = @{ error = @{ code = 'UserError'; message = 'Update of capability is not currently supported.' } }
        if ($scenario.StringStatus) { $status = ConvertTo-Json -InputObject $status -Compress }
        return ConvertTo-Json -InputObject @(@{
            type = 'Microsoft.CognitiveServices/accounts/projects/capabilityHosts'
            name = 'cog-foundry-test/foundry-iq-project/caphostproj'
            statusMessage = $status
        }) -Depth 10 -Compress
    }
    if ($args[0] -ne 'rest' -or $args -notcontains '--method' -or $args[2] -ne 'get') { throw 'Unexpected or non-read-only az call.' }
    $url = $args[[Array]::IndexOf($args, '--url') + 1]
    if ($url -notmatch '/capabilityHosts') {
        if ($scenario.Project -eq 'NotFound') { $global:LASTEXITCODE = 1; return 'ERROR: (ResourceNotFound) Project absent.' }
        return '{"name":"cog-foundry-test/foundry-iq-project","properties":{"provisioningState":"Succeeded"}}'
    }
    $level = if ($url -match '/projects/') { 'Project' } else { 'Account' }
    return Host-Response $level ($url -match '/capabilityHosts\?') ($url -match '2026-03-15-preview')
}

function azd {
    $global:LASTEXITCODE = 0
    $calls.Add("azd $($args -join ' ')")
    switch ($args[1]) {
        'get-values' {
            if ($scenario.ReadSettingsError) { $global:LASTEXITCODE = 1; return 'ERROR: Unable to load selected azd environment.' }
            if ($scenario.MissingSubscription) { return @('AZURE_ENV_NAME="test"', 'AZURE_RESOURCE_GROUP="rg-test"') }
            return @('AZURE_SUBSCRIPTION_ID="test-subscription"', 'AZURE_ENV_NAME="test"', 'AZURE_RESOURCE_GROUP="rg-test"',
                "FOUNDRY_CAPABILITY_HOST_MODE=`"$($scenario.Mode)`"", "DEPLOY_FOUNDRY_CAPABILITY_HOST=`"$($scenario.SavedFlag)`"")
        }
        'set' {
            if ($scenario.SaveError) { $global:LASTEXITCODE = 1; return 'ERROR: azd environment could not be saved.' }
            $scenario.SavedFlag = $args[3]
        }
        'get-value' { if ($scenario.ReadBackError) { return 'wrong' }; return $scenario.SavedFlag }
        'new' { return 'New environment created.' }
        default { throw 'Unexpected azd call.' }
    }
}

function Test-Case([string] $Name, [scriptblock] $Test) {
    Reset-Scenario
    & $Test
    $script:passed++
    Write-Host "PASS: $Name"
}

try {
    Test-Case 'empty resource group is first deployment' {
        $scenario.Group = 'false'
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
        Assert-Equal @($calls | Where-Object { $_ -match 'rest|account list' }).Count 0 'Unnecessary probes'
    }
    Test-Case 'missing account is first deployment' {
        $scenario.Accounts = 'absent'
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
    }
    Test-Case 'missing project and account host is first deployment' {
        $scenario.Project = 'NotFound'
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
    }
    Test-Case 'GET NotFound and empty LIST is first deployment' {
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
        Assert-Equal @($calls | Where-Object { $_ -match 'az rest.*capabilityHosts' }).Count 4 'GET and LIST at both levels'
    }
    Test-Case 'NotFound on every host probe is first deployment' {
        $scenario.ListNotFound = $true
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
    }
    Test-Case 'both Succeeded hosts skip immutable resources' {
        $scenario.AccountHost = $scenario.ProjectHost = 'Found'
        $log = Invoke-CapabilityHostDetection 6>&1 | Out-String
        Assert-Equal $scenario.SavedFlag 'false' 'Flag'
        foreach ($line in @('account/caphostacc GET api=2025-06-01 outcome=Found provisioningState=Succeeded',
            'project/caphostproj GET api=2025-06-01 outcome=Found provisioningState=Succeeded',
            'azd persisted DEPLOY_FOUNDRY_CAPABILITY_HOST = false', 'DEPLOY_FOUNDRY_CAPABILITY_HOST = false')) {
            if (-not $log.Contains($line)) { throw "Missing observable line '$line'." }
        }
        if ($log.Contains($env:AZURE_SUBSCRIPTION_ID)) { throw 'Subscription leaked into logs.' }
    }
    foreach ($state in @('Failed', 'Canceled', 'Creating', '')) {
        Test-Case "host state '$state' stops provisioning" {
            $scenario.AccountHost = $scenario.ProjectHost = 'Found'
            $scenario.ProjectState = $state
            Assert-Fails { Invoke-CapabilityHostDetection } 'owner review required'
            Assert-Equal @($calls | Where-Object { $_ -match 'azd env set' }).Count 0 'Unsafe flag writes'
        }
    }
    Test-Case 'account host without project host stops' {
        $scenario.AccountHost = 'Found'
        Assert-Fails { Invoke-CapabilityHostDetection } 'Partial capability-host deployment'
    }
    Test-Case 'account host without project stops' {
        $scenario.AccountHost = 'Found'; $scenario.Project = 'NotFound'
        Assert-Fails { Invoke-CapabilityHostDetection } 'Partial capability-host deployment'
    }
    Test-Case 'project host without account host stops' {
        $scenario.ProjectHost = 'Found'
        Assert-Fails { Invoke-CapabilityHostDetection } 'Partial capability-host deployment'
    }
    foreach ($code in @('AuthorizationFailed', 'TooManyRequests', 'InternalServerError', 'UnknownError')) {
        Test-Case "$code is indeterminate, not absent" {
            $scenario.Error = $true; $scenario.ErrorCode = $code
            Assert-Fails { Invoke-CapabilityHostDetection } 'indeterminate'
            Assert-Equal @($calls | Where-Object { $_ -match 'azd env set|2026-03-15-preview' }).Count 0 'Unsafe write or fallback'
        }
    }
    Test-Case 'unsupported stable API alone permits preview fallback' {
        $scenario.Unsupported = $true
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
        Assert-Equal @($calls | Where-Object { $_ -match 'az rest.*2026-03-15-preview' }).Count 4 'Bounded fallback'
    }
    Test-Case 'empty successful response stops' {
        $scenario.Malformed = $true
        $records = @(Invoke-ArmProbe '/test/capabilityHosts/caphostacc' 'account/caphostacc GET' 6>&1)
        if (($records | Out-String) -notmatch 'outcome=Indeterminate provisioningState=n/a') { throw 'Malformed response outcome was not logged.' }
        Assert-Fails { Invoke-CapabilityHostDetection } 'indeterminate'
    }
    Test-Case 'a 404 mentioned in an unrelated error is not proof of absence' {
        $scenario.Error = $true; $scenario.ErrorText = 'ERROR: (AuthorizationFailed) The documentation mentions 404 and NotFound.'
        Assert-Fails { Invoke-CapabilityHostDetection } 'indeterminate'
    }
    Test-Case 'unsupported preview API also stops' {
        $scenario.Unsupported = $true; $scenario.Error = $true; $scenario.ErrorCode = 'UnsupportedApiVersion'
        Assert-Fails { Invoke-CapabilityHostDetection } 'indeterminate'
    }
    Test-Case 'unexpected immutable host stops' {
        $scenario.UnexpectedHost = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'unexpected host'
    }
    Test-Case 'missing list value stops instead of proving absence' {
        $scenario.ListMalformed = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'incomplete or malformed'
    }
    Test-Case 'GET and LIST disagreement stops' {
        $scenario.Disagree = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'GET and LIST disagree'
    }
    Test-Case 'paginated discovery cannot silently prove absence' {
        $scenario.Pagination = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'incomplete or malformed'
    }
    Test-Case 'group authentication failure stops' {
        $scenario.GroupError = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'Resource group probe failed'
    }
    Test-Case 'empty group response stops' {
        $scenario.Group = ''
        Assert-Fails { Invoke-CapabilityHostDetection } 'indeterminate'
    }
    foreach ($discovery in @('ambiguous', 'untagged', 'malformed')) {
        Test-Case "$discovery account discovery stops" {
            $scenario.Accounts = $discovery
            Assert-Fails { Invoke-CapabilityHostDetection } 'verify|malformed'
        }
    }
    Test-Case 'untagged deterministic-name account is selected' {
            Invoke-CapabilityHostDetection
            if (($calls -join "`n") -notmatch '/accounts/cog-foundry-test-swc-01-abc/') { throw 'Template-name account was not probed.' }
        }
        Test-Case 'tagged account with another name is selected' {
            $scenario.AccountJson = '[{"name":"another-account","kind":"AIServices","tags":{"azd-env-name":"test"}}]'
            Invoke-CapabilityHostDetection
            if (($calls -join "`n") -notmatch '/accounts/another-account/') { throw 'Tagged account was not probed.' }
        }
        Test-Case 'untagged non-matching name stops and reports discovered names' {
            $scenario.AccountJson = '[{"name":"unmatched-account","kind":"AIServices"}]'
            Assert-Fails { Invoke-CapabilityHostDetection } 'AIServices accounts found: unmatched-account'
            Assert-Equal @($calls | Where-Object { $_ -match 'az rest|azd env set' }).Count 0 'Unsafe probes or writes'
        }
        Test-Case 'test cannot cross-match test-dev' {
            $scenario.AccountJson = '[{"name":"cog-foundry-test-dev-swc-01-abc","kind":"AIServices"}]'
            Assert-Fails { Invoke-CapabilityHostDetection } 'do not match'
            $env:AZURE_ENV_NAME = 'test-dev'
            $scenario.AccountJson = '[{"name":"cog-foundry-test-swc-01-abc","kind":"AIServices"}]'
            Assert-Fails { Invoke-CapabilityHostDetection } 'do not match'
        }
        Test-Case 'tag and deterministic-name matches together are ambiguous' {
            $scenario.AccountJson = '[{"name":"tagged-account","kind":"AIServices","tags":{"azd-env-name":"test"}},{"name":"cog-foundry-test-swc-01-abc","kind":"AIServices"}]'
            Assert-Fails { Invoke-CapabilityHostDetection } 'AIServices accounts found: tagged-account, cog-foundry-test-swc-01-abc'
            Assert-Equal @($calls | Where-Object { $_ -match 'az rest|azd env set' }).Count 0 'Unsafe probes or writes'
        }
        Test-Case 'deterministic-name matching is case-insensitive and escapes the environment' {
            $scenario.AccountJson = '[{"name":"COG-FOUNDRY-TEST-SWC-01-ABC","kind":"AIServices"}]'
            Invoke-CapabilityHostDetection
            $env:AZURE_ENV_NAME = 'test.dev'
            $scenario.AccountJson = '[{"name":"cog-foundry-testXdev-swc-01-abc","kind":"AIServices"}]'
            Assert-Fails { Invoke-CapabilityHostDetection } 'do not match'
        }
        Test-Case 'detector assumptions remain aligned with the active Bicep naming contracts' {
            $main = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\infra\main.bicep') -Raw
            $hostModule = Get-Content -LiteralPath (Join-Path $PSScriptRoot '..\infra\modules\foundry\foundry-capability-host.bicep') -Raw
            if (-not $main.Contains('name: ''${abbrs.cognitiveServices}foundry-${environmentName}-${locationAbbreviation}-01-${suffix}''') -or
                -not $main.Contains("projectName: 'foundry-iq-project'") -or
                -not $hostModule.Contains("param accountCapHost string = 'caphostacc'") -or
                -not $hostModule.Contains("param projectCapHost string = 'caphostproj'")) {
                throw 'Active Bicep naming contracts drifted; review capability-host detection before deployment.'
            }
        }
    Test-Case 'skip override is distinct and visible' {
        $scenario.Mode = 'skip'
        $log = Invoke-CapabilityHostDetection 6>&1 | Out-String
        Assert-Equal $scenario.SavedFlag 'false' 'Flag'
        if ($log -notmatch 'mode=skip' -or $log -notmatch 'explicit skip') { throw 'Override not logged.' }
    }
    Test-Case 'deploy override only permits absent hosts' {
        $scenario.Mode = 'deploy'
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Flag'
        $scenario.AccountHost = $scenario.ProjectHost = 'Found'
        Assert-Fails { Invoke-CapabilityHostDetection } 'cannot update existing'
    }
    Test-Case 'skip cannot conceal failed or partial hosts' {
        $scenario.Mode = 'skip'; $scenario.AccountHost = 'Found'
        Assert-Fails { Invoke-CapabilityHostDetection } 'Partial'
        $scenario.ProjectHost = 'Found'; $scenario.ProjectState = 'Failed'
        Assert-Fails { Invoke-CapabilityHostDetection } 'owner review'
    }
    Test-Case 'invalid override stops before ARM reads' {
        $scenario.Mode = 'wrong'
        Assert-Fails { Invoke-CapabilityHostDetection } 'must be auto'
        Assert-Equal @($calls | Where-Object { $_ -match '^az ' }).Count 0 'ARM calls'
    }
    Test-Case 'unresolved subscription does not assume first deployment' {
        $scenario.MissingSubscription = $true; $env:AZURE_SUBSCRIPTION_ID = ''
        Assert-Fails { Invoke-CapabilityHostDetection } 'AZURE_SUBSCRIPTION_ID is unresolved'
        Assert-Equal @($calls | Where-Object { $_ -match '^az ' }).Count 0 'ARM calls'
    }
    Test-Case 'azd environment read failure is not ignored' {
        $scenario.ReadSettingsError = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'Reading selected azd environment failed'
    }
    Test-Case 'automatic decisions ignore stale persisted and process flags' {
        $scenario.SavedFlag = 'false'; $env:DEPLOY_FOUNDRY_CAPABILITY_HOST = 'false'
        Invoke-CapabilityHostDetection
        Assert-Equal $scenario.SavedFlag 'true' 'Recomputed flag'
    }
    Test-Case 'azd save and read-back failures stop' {
        $scenario.SaveError = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'Saving capability-host flag failed'
        $scenario.SaveError = $false; $scenario.ReadBackError = $true
        Assert-Fails { Invoke-CapabilityHostDetection } 'persisted flag differs'
    }
    Test-Case 'CI and hook decision mismatch stops' {
        $env:CI_FOUNDRY_CAPABILITY_HOST_DECISION = 'false'
        Assert-Fails { Invoke-CapabilityHostDetection } 'decisions disagree'
    }
    Test-Case 'CI entry initializes, persists and exports the decision; hook recomputes it' {
        $env:GITHUB_ENV = $githubEnvironment
        & (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1') -InitializeEnvironment
        $exports = Get-Content -LiteralPath $githubEnvironment -Raw
        if ($exports -notmatch 'DEPLOY_FOUNDRY_CAPABILITY_HOST=true' -or
            $exports -notmatch 'CI_FOUNDRY_CAPABILITY_HOST_DECISION=true' -or
            $exports -notmatch 'DEPLOYMENT_DIAGNOSTICS_SINCE=') { throw 'Missing CI exports.' }
        $env:CI_FOUNDRY_CAPABILITY_HOST_DECISION = 'true'
        & (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1')
        Assert-Equal @($calls | Where-Object { $_ -match 'azd env new' }).Count 1 'Environment initialization'
    }
    Test-Case 'diagnostics name the failed resource in this round, including nested deployment' {
        $env:DEPLOYMENT_DIAGNOSTICS_SINCE = [DateTime]::UtcNow.ToString('o')
        $log = & (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1') -Diagnostics 6>&1 | Out-String
        if ($log -notmatch 'foundry-capability-host' -or $log -notmatch 'caphostproj' -or $log -notmatch 'UserError') {
            throw 'Missing resource failure evidence.'
        }
        Assert-Equal @($calls | Where-Object { $_ -match 'deployment operation group list' }).Count 2 'Root and nested diagnostics'
        if ($calls[0] -notmatch [regex]::Escape($env:DEPLOYMENT_DIAGNOSTICS_SINCE)) { throw 'Diagnostics were not time-scoped.' }
    }
    Test-Case 'diagnostics also parse JSON-encoded ARM statusMessage' {
        $env:DEPLOYMENT_DIAGNOSTICS_SINCE = [DateTime]::UtcNow.ToString('o')
        $scenario.StringStatus = $true
        $log = & (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1') -Diagnostics 6>&1 | Out-String
        if ($log -notmatch '"code": "UserError"' -or $log -notmatch 'Update of capability') { throw 'Missing decoded error.' }
    }
    Test-Case 'diagnostics errors remain failures, not empty reports' {
        $env:DEPLOYMENT_DIAGNOSTICS_SINCE = [DateTime]::UtcNow.ToString('o')
        $scenario.DiagnosticsError = $true
        Assert-Fails { & (Join-Path $PSScriptRoot 'set-caphost-idempotency-flag.ps1') -Diagnostics } 'Listing failed deployments failed'
    }
    Test-Case 'errors redact identifiers, URLs and bearer tokens' {
        $identifier = [Guid]::NewGuid().ToString()
        $text = Protect-CliDetail "ERROR: $identifier https://management.azure.com/subscriptions/$identifier Bearer test-token"
        if ($text.Contains($identifier) -or $text.Contains('test-token') -or $text.Contains('https://')) { throw 'Sensitive error detail leaked.' }
    }
    Write-Host "Capability-host checks: $passed passed."
}
finally {
    foreach ($key in $keys) { [Environment]::SetEnvironmentVariable($key, $original[$key]) }
    if (Test-Path -LiteralPath $githubEnvironment) { Remove-Item -LiteralPath $githubEnvironment }
}

# Expected stub failures must not leak into GitHub's PowerShell shell wrapper.
exit 0
