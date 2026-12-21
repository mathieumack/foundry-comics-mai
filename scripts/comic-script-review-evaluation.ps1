param([string] $EvidenceFile)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repositoryRoot = Split-Path -Parent $PSScriptRoot
$corpus = Get-Content -LiteralPath (Join-Path $repositoryRoot 'evaluations/comic-baseline/v1/corpus.json') -Raw |
    ConvertFrom-Json -AsHashtable
$categories = @('unsupported-observation', 'intentional-exception', 'subjective-preference',
    'wrong-location-or-character', 'duplicate', 'unsafe-or-nonactionable-correction')
$cases = @{}
if ($EvidenceFile) {
    $evidence = Get-Content -LiteralPath $EvidenceFile -Raw | ConvertFrom-Json -AsHashtable
    if ($evidence.schemaVersion -ne 1 -or $evidence.corpusId -cne $corpus.corpusId -or $evidence.cases -isnot [array]) {
        throw 'Expected schema 1 evidence for the E01 v1 corpus.'
    }
    $eligibleIds = @($corpus.briefs | Where-Object route -EQ 'guided' | ForEach-Object id)
    foreach ($sample in $evidence.cases) {
        if ($sample.briefId -cnotin $eligibleIds -or $cases.ContainsKey($sample.briefId)) {
            throw 'Evidence must use distinct guided E01 brief IDs.'
        }
        $cases[$sample.briefId] = $sample
    }
}

function Get-FindingSet($Values, [string] $Label) {
    if ($Values -isnot [array]) { throw "$Label must be an array, even if empty." }
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($value in $Values) {
        if ($value -isnot [string] -or [string]::IsNullOrWhiteSpace($value) -or -not $set.Add($value)) {
            throw "$Label must contain distinct nonempty string IDs."
        }
    }
    return ,$set
}

$totals = [ordered]@{ matched = 0; emitted = 0; humanActionable = 0; scored = 0; failed = 0; eligible = 0; reviewed = 0 }
$falsePositives = [ordered]@{}
foreach ($category in $categories) { $falsePositives[$category] = 0 }
$reports = @(foreach ($brief in $corpus.briefs) {
    $report = [ordered]@{ briefId = $brief.id; outcome = 'not-run'; scored = $false }
    if ($brief.route -ne 'guided') {
        $report.outcome = 'not-applicable'
        $report
        continue
    }
    $totals.eligible++
    if (-not $cases.ContainsKey($brief.id)) {
        $report
        continue
    }

    $sample = $cases[$brief.id]
    if ($sample.outcome -cnotin @('reviewed', 'failed') -or
        [string]::IsNullOrWhiteSpace($sample.scriptVersion) -or
        [string]::IsNullOrWhiteSpace($sample.configurationVersion)) {
        throw "$($brief.id): record reviewed/failed outcome and private script/configuration version IDs."
    }
    $report.outcome = $sample.outcome
    $totals[$sample.outcome]++
    $human = Get-FindingSet $sample.humanActionableFindingIds 'Human actionable finding IDs'
    $emitted = Get-FindingSet $sample.reviewerFindingIds 'Reviewer finding IDs'
    if ($sample.matches -isnot [array] -or $sample.matches.Count -ne $emitted.Count -or
        ($sample.outcome -ceq 'failed' -and $emitted.Count -ne 0)) {
        throw "$($brief.id): supply exactly one adjudicated match entry per emitted finding; failed reviews have none."
    }
    $unmatched = [Collections.Generic.HashSet[string]]::new($human, [StringComparer]::Ordinal)
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $caseFalsePositives = [ordered]@{}
    foreach ($match in $sample.matches) {
        if (-not $emitted.Contains($match.reviewerFindingId) -or -not $seen.Add($match.reviewerFindingId)) {
            throw "$($brief.id): match entries must cover distinct emitted IDs."
        }
        if ($null -ne $match.humanFindingId) {
            if ($null -ne $match.falsePositiveCategory -or -not $unmatched.Remove($match.humanFindingId)) {
                throw "$($brief.id): only one reviewer finding can match each actionable human finding; categorize duplicates."
            }
        } else {
            $category = $match.falsePositiveCategory
            if ($category -cnotin $categories) { throw "$($brief.id): every unmatched review finding needs an E01 false-positive category." }
            if (-not $caseFalsePositives.Contains($category)) { $caseFalsePositives[$category] = 0 }
            $caseFalsePositives[$category]++
            $falsePositives[$category]++
        }
    }
    $matched = $human.Count - $unmatched.Count
    $report.scored = $true
    $report.matched = $matched
    $report.emitted = $emitted.Count
    $report.humanActionable = $human.Count
    $report.unmatchedHumanFindingIds = @($unmatched | Sort-Object)
    $report.falsePositiveCategories = $caseFalsePositives
    $totals.scored++
    $totals.matched += $matched
    $totals.emitted += $emitted.Count
    $totals.humanActionable += $human.Count
    $report
})

[ordered]@{
    schemaVersion = 1
    corpusId = $corpus.corpusId
    measurementStatus = if ($totals.scored -eq 0) { 'unmeasured' } elseif ($totals.scored -lt $totals.eligible) { 'partial' } else { 'measured' }
    totals = $totals
    precision = if ($totals.emitted -gt 0) { $totals.matched / $totals.emitted } else { $null }
    recall = if ($totals.humanActionable -gt 0) { $totals.matched / $totals.humanActionable } else { $null }
    falsePositiveCategories = if ($totals.scored -gt 0) { $falsePositives } else { $null }
    cases = $reports
} | ConvertTo-Json -Depth 10
