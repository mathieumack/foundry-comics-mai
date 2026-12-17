param(
    [string[]] $Paths,
    [string] $DocumentationRoot = (Join-Path $PSScriptRoot '..\docs')
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot

if (-not $Paths) {
    $Paths = @(git -C $repositoryRoot ls-files --cached --others --exclude-standard -- '*.md')
    if ($LASTEXITCODE -ne 0) {
        throw 'Unable to list repository Markdown files.'
    }
}

$failures = [System.Collections.Generic.List[string]]::new()
$checkedLinks = 0
$pages = @()
if (Test-Path -LiteralPath $DocumentationRoot -PathType Container) {
    $pages = @(Get-ChildItem -LiteralPath $DocumentationRoot -Recurse -File |
        Where-Object { $_.Extension -in '.md', '.html' })
    $Paths = @(@($Paths) + @($pages | Where-Object Extension -eq '.md' | ForEach-Object FullName) |
        ForEach-Object {
            if ([System.IO.Path]::IsPathRooted($_)) { [System.IO.Path]::GetFullPath($_) }
            else { [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot $_)) }
        } | Sort-Object -Unique)
}

function Remove-FencedExamples([string] $Content) {
    return [regex]::Replace($Content, '(?ms)^(`{3,}|~{3,})[^\r\n]*\r?\n.*?^\1[ \t]*\r?$', '')
}

function Test-LocalTarget([string] $File, [string] $Target) {
    if ($Target -match '^(?:[a-zA-Z][a-zA-Z0-9+.-]*:|//|#)') {
        return
    }

    $relativePath = [System.Uri]::UnescapeDataString(($Target -split '[?#]', 2)[0])
    if (-not $relativePath) {
        return
    }

    $resolvedPath = Join-Path (Split-Path -Parent $File) $relativePath
    $script:checkedLinks++
    if (-not (Test-Path -LiteralPath $resolvedPath)) {
        $failures.Add("${File}: missing link target '$Target'")
    }
}

foreach ($path in $Paths) {
    $file = if ([System.IO.Path]::IsPathRooted($path)) { $path } else { Join-Path $repositoryRoot $path }
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        $failures.Add("Markdown file does not exist: $path")
        continue
    }

    $content = Get-Content -LiteralPath $file -Raw
    $content = Remove-FencedExamples $content
    $links = [regex]::Matches($content, '!?\[[^\]\r\n]*\]\((?<target><[^>\r\n]+>|[^\s)]+)(?:\s+"[^"\r\n]*")?\)')

    foreach ($link in $links) {
        Test-LocalTarget $file $link.Groups['target'].Value.Trim('<', '>')
    }
}

$checkedPairs = 0
if (-not (Test-Path -LiteralPath $DocumentationRoot -PathType Container)) {
    $failures.Add("Documentation directory does not exist: $DocumentationRoot")
}
else {
    foreach ($page in $pages) {
        $isFrench = $page.BaseName.EndsWith('.fr', [System.StringComparison]::Ordinal)
        $counterpartName = if ($isFrench) {
            $page.BaseName.Substring(0, $page.BaseName.Length - 3) + $page.Extension
        } else {
            $page.BaseName + '.fr' + $page.Extension
        }
        $counterpart = Join-Path $page.DirectoryName $counterpartName
        if (-not (Test-Path -LiteralPath $counterpart -PathType Leaf)) {
            $failures.Add("$($page.FullName): missing language counterpart '$counterpartName'")
            continue
        }

        $content = Get-Content -LiteralPath $page.FullName -Raw
        if ($page.Extension -eq '.md') {
            $content = Remove-FencedExamples $content
            $navigation = if ($isFrench) {
                '(?m)^Langue : \[English\]\(' + [regex]::Escape($counterpartName) + '\) \| \*\*Français\*\*\s*$'
            } else {
                '(?m)^Language: \*\*English\*\* \| \[Français\]\(' + [regex]::Escape($counterpartName) + '\)\s*$'
            }
            if ($content -notmatch $navigation) {
                $failures.Add("$($page.FullName): missing reciprocal language navigation")
            }
            if (-not $isFrench) {
                $translation = Remove-FencedExamples (Get-Content -LiteralPath $counterpart -Raw)
                $headings = @([regex]::Matches($content, '(?m)^(#{1,6})\s+').ForEach({ $_.Groups[1].Value }))
                $translatedHeadings = @([regex]::Matches($translation, '(?m)^(#{1,6})\s+').ForEach({ $_.Groups[1].Value }))
                if (($headings -join ',') -cne ($translatedHeadings -join ',')) {
                    $failures.Add("$($page.FullName): language section hierarchy differs")
                }
            }
        } else {
            $language = if ($isFrench) { 'fr' } else { 'en' }
            if ($content -notmatch ('(?i)<html\b[^>]*\blang=["'']' + $language + '["'']')) {
                $failures.Add("$($page.FullName): HTML language must be '$language'")
            }
            if ($content -notmatch ('(?i)<a\b[^>]*\bhref=["'']' + [regex]::Escape($counterpartName) + '["'']')) {
                $failures.Add("$($page.FullName): missing reciprocal language navigation")
            }
            foreach ($link in [regex]::Matches($content, '(?i)\b(?:href|src)=["''](?<target>[^"'']+)["'']')) {
                Test-LocalTarget $page.FullName $link.Groups['target'].Value
            }
        }
        if (-not $isFrench) { $checkedPairs++ }
    }
}

if ($failures.Count -gt 0) {
    throw ("Documentation validation failed:`n" + ($failures -join "`n"))
}

Write-Output "Validated $checkedLinks local link targets in $($Paths.Count) Markdown files and $checkedPairs English/French documentation pairs. External URLs and fragments were not checked; structural parity does not verify translation quality."
