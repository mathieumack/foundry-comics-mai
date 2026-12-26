param(
    [switch]$Live,
    [string[]]$CaseIds = @('hair-001'),
    [ValidateSet('plain', 'stream', 'stream-direct')][string]$Transport = 'plain',
    [ValidateSet('small', '12k')][string]$Context = 'small',
    [ValidateSet('auto', 'required', 'none', 'parallel')][string]$ToolChoice = 'auto',
    [ValidateSet('v1', 'revision-2')][string]$InstructionProfile = 'v1',
    [ValidateRange(1, 3)][int]$Repetitions = 1,
    [switch]$Campaign,
    [string]$OutputPath
)
$ErrorActionPreference = 'Stop'
$env:GH_PAGER = ''
& node (Join-Path $PSScriptRoot 'replay.cjs')
if ($LASTEXITCODE) { throw 'Offline corpus validation failed.' }
if ($Campaign -and -not $Live) { throw '-Campaign requires the authorized private live path.' }
$corpus = Get-Content (Join-Path $PSScriptRoot 'cases.json') -Raw | ConvertFrom-Json
if ($CaseIds -contains 'all' -or $Campaign) { $CaseIds = @($corpus.cases.id) }
foreach ($id in $CaseIds) {
    if ($id -notin $corpus.cases.id) { throw "Unknown synthetic case id: $id" }
}
$schedule = @()
if ($Campaign) {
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
if ($schedule.Count -gt 96) { throw 'At most 96 turns (384 reserved requests) per invocation; aggregate authorization remains about 400.' }
foreach ($turn in $schedule) { $turn.Profile = $InstructionProfile }
$project = Join-Path $PSScriptRoot 'Spike\Spike.csproj'
& dotnet build $project -c Release --nologo -v quiet
if ($LASTEXITCODE) { throw 'Isolated spike build failed.' }
$binary = Join-Path $PSScriptRoot 'Spike\bin\Release\net10.0\Spike.dll'
if (-not $Live) {
    foreach ($turn in $schedule) {
        & dotnet $binary fake $PSScriptRoot $turn.Id $turn.Transport $turn.Context $turn.Choice $turn.Profile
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
$azurePython = Join-Path ${env:ProgramFiles} 'Microsoft SDKs\Azure\CLI2\python.exe'
if (-not (Test-Path -LiteralPath $azurePython)) { throw 'The Windows Azure CLI Python runtime is required for this private-console replay.' }
$serialized = ConvertTo-Json -InputObject @($schedule) -Depth 6 -Compress
$serialized | & $azurePython -I (Join-Path $PSScriptRoot 'console-replay.py') $PSScriptRoot $binary $outputFull
if ($LASTEXITCODE) { throw 'Private replay stopped; inspect the partial external ledger and state before any new model call.' }
& node (Join-Path $PSScriptRoot 'replay.cjs') $outputFull
if ($LASTEXITCODE) { throw 'Result scoring failed.' }
