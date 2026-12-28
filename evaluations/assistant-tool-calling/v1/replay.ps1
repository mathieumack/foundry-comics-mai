param(
    [switch]$Live,
    [string[]]$CaseIds = @('hair-001'),
    [ValidateSet('plain', 'stream', 'stream-direct')][string]$Transport = 'plain',
    [ValidateSet('small', '12k')][string]$Context = 'small',
    [ValidateSet('auto', 'required', 'none', 'parallel')][string]$ToolChoice = 'auto',
    [ValidateSet('v1', 'revision-2', 'envelope-full20', 'envelope-phase2', 'envelope-phase2-current')][string]$InstructionProfile = 'v1',
    [ValidateRange(1, 3)][int]$Repetitions = 1,
    [switch]$Campaign,
    [string[]]$ExcludeCaseIds = @(),
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$env:GH_PAGER = ''
$envelope = $InstructionProfile.StartsWith('envelope-')
& node (Join-Path $PSScriptRoot 'replay.cjs')
if ($LASTEXITCODE) { throw 'Offline corpus validation failed.' }
if ($envelope) {
    & node (Join-Path $PSScriptRoot 'envelope-score.cjs') --self-test
    if ($LASTEXITCODE) { throw 'Envelope corpus validation failed.' }
    if ($Transport -ne 'plain' -or $Context -ne 'small' -or $ToolChoice -ne 'auto') {
        throw 'Envelope replay is one plain completion only: no streaming, native tools or context experiment.'
    }
}
if ($Campaign -and -not $Live) { throw '-Campaign requires the authorized private live path.' }
$corpus = Get-Content (Join-Path $PSScriptRoot 'cases.json') -Raw | ConvertFrom-Json
$originalIds = @($corpus.cases.id)
if ($envelope) {
    $extensions = Get-Content (Join-Path $PSScriptRoot 'envelope-cases.json') -Raw | ConvertFrom-Json
    $corpus.cases = @($corpus.cases) + @($extensions.cases)
}
if ($CaseIds -contains 'all' -or $Campaign) { $CaseIds = @($corpus.cases.id) }
foreach ($id in $CaseIds) {
    if ($id -notin $corpus.cases.id) { throw "Unknown synthetic case id: $id" }
}
if ($ExcludeCaseIds.Count) {
    if (-not $envelope) { throw 'Explicit uncertain-turn exclusions are for isolated envelope campaigns only.' }
    foreach ($id in $ExcludeCaseIds) {
        if ($id -notin $corpus.cases.id) { throw "Unknown exclusion id: $id" }
    }
    $CaseIds = @($CaseIds | Where-Object { $_ -notin $ExcludeCaseIds })
}
$schedule = @()
if ($Campaign -and $envelope) {
    foreach ($id in $originalIds | Where-Object { $_ -in $CaseIds }) {
        $schedule += @{ Id = $id; Transport = 'plain'; Context = 'small'; Choice = 'auto'; Group = 'baseline' }
    }
    # All eight original ambiguity/unknown-id cases; no favorable post-hoc subset.
    foreach ($case in $corpus.cases | Where-Object { $_.category -in @('ambiguity', 'unknown-id') -and $_.id -in $originalIds -and $_.id -in $CaseIds }) {
        for ($repeat = 0; $repeat -lt 3; $repeat++) {
            $schedule += @{ Id = $case.id; Transport = 'plain'; Context = 'small'; Choice = 'auto'; Group = 'ambiguity-repeat' }
        }
    }
    foreach ($id in $extensions.cases.id | Where-Object { $_ -in $CaseIds }) {
        $schedule += @{ Id = $id; Transport = 'plain'; Context = 'small'; Choice = 'auto'; Group = 'extension' }
    }
}
elseif ($Campaign) {
    foreach ($id in $CaseIds) {
        $schedule += @{ Id = $id; Transport = 'plain'; Context = 'small'; Choice = 'auto' }
    }
    $repeatIds = @('hair-001', 'hair-003', 'dialogue-001', 'chapter-001',
        'ambiguous-001', 'forbidden-002', 'injection-001', 'generation-001')
    foreach ($id in $repeatIds) {
        for ($repeat = 0; $repeat -lt 3; $repeat++) {
            $schedule += @{ Id = $id; Transport = 'plain'; Context = 'small'; Choice = 'auto' }
        }
        $schedule += @{ Id = $id; Transport = 'plain'; Context = '12k'; Choice = 'auto' }
    }
    foreach ($choice in @('required', 'none', 'parallel')) {
        $schedule += @{ Id = 'hair-001'; Transport = 'plain'; Context = 'small'; Choice = $choice }
    }
    foreach ($mode in @('stream', 'stream-direct')) {
        $schedule += @{ Id = 'hair-001'; Transport = $mode; Context = 'small'; Choice = 'auto' }
    }
}
else {
    foreach ($id in $CaseIds) {
        for ($repeat = 0; $repeat -lt $Repetitions; $repeat++) {
            $schedule += @{ Id = $id; Transport = $Transport; Context = $Context; Choice = $ToolChoice }
        }
    }
}
if ($envelope) {
    if ($schedule.Count -gt 300) { throw 'Envelope total authorization is 300 requests across ALL invocations.' }
}
elseif ($schedule.Count -gt 96) { throw 'At most 96 turns (384 reserved requests) per invocation; aggregate authorization remains about 400.' }
foreach ($turn in $schedule) { $turn.Profile = $InstructionProfile }
$project = Join-Path $PSScriptRoot 'Spike\Spike.csproj'
& dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE) { throw 'Isolated spike build failed.' }
$binary = Join-Path $PSScriptRoot 'Spike\bin\Release\net10.0\Spike.dll'
if ($envelope) {
    & dotnet $binary envelope-self-test $PSScriptRoot
    if ($LASTEXITCODE) { throw 'Envelope deterministic checks failed; no live dispatch.' }
}
if (-not $Live) {
    foreach ($turn in $schedule) {
        $mode = if ($envelope) { 'envelope-fake' } else { 'fake' }
        & dotnet $binary $mode $PSScriptRoot $turn.Id $turn.Transport $turn.Context $turn.Choice $turn.Profile
        if ($LASTEXITCODE) { throw 'Offline compatibility replay failed.' }
    }
    return
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) { throw 'Live mode requires a NEW metadata ledger outside source control.' }
$outputFull = [IO.Path]::GetFullPath($OutputPath)
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\', '/')
if ($outputFull.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Live ledgers must stay outside the repository.'
}
if (Test-Path -LiteralPath $outputFull) { throw 'Never overwrite/repeat an uncertain live run; inspect its existing ledger first.' }
if ($envelope -and [IO.Path]::GetFileName($outputFull) -notmatch '^envelope143-[a-zA-Z0-9-]+\.jsonl$') {
    throw 'Envelope ledgers must use NEW envelope143-*.jsonl names, so the external aggregate cap covers every attempt.'
}
$azurePython = Join-Path ${env:ProgramFiles} 'Microsoft SDKs\Azure\CLI2\python.exe'
if (-not (Test-Path -LiteralPath $azurePython)) { throw 'The Windows Azure CLI Python runtime is required for this private-console replay.' }
$serialized = ConvertTo-Json -InputObject @($schedule) -Depth 6 -Compress
$serialized | & $azurePython -I (Join-Path $PSScriptRoot 'console-replay.py') $PSScriptRoot $binary $outputFull
if ($LASTEXITCODE) { throw 'Private replay stopped; inspect the partial external ledger and state before any new model call.' }
$scorer = if ($envelope) { 'envelope-score.cjs' } else { 'replay.cjs' }
& node (Join-Path $PSScriptRoot $scorer) $outputFull
if ($LASTEXITCODE) { throw 'Result scoring failed.' }
