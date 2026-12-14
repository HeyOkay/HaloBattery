#Requires -Version 7.2
# Preview is read-only. Only a release PR runs -Prepare in its working tree.
[CmdletBinding(DefaultParameterSetName='Preview')]
param(
    [Parameter(ParameterSetName='Prepare')][switch]$Prepare,
    [Parameter(ParameterSetName='CheckRelease')][switch]$CheckRelease,
    [Parameter(ParameterSetName='PullRequest', Mandatory)][string]$PullRequestEvent
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot -Parent
$directory = Join-Path $root 'changelog.d'
$path = Join-Path $root 'CHANGELOG.md'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$categories = 'Added','Changed','Deprecated','Removed','Fixed','Security'

function Read-Entries([string]$Text, [string]$Source) {
    $groups = @{}
    $section = $null
    foreach ($line in $Text.Replace("`r`n", "`n").Split("`n")) {
        if (!$line.Trim()) { continue }
        if ($line -cmatch '^### (.+)$') {
            $section = $Matches[1]
            if ($section -cnotin $categories -or $groups.ContainsKey($section)) {
                throw "$Source - unknown or repeated heading '$section'."
            }
            $groups[$section] = [Collections.Generic.List[string]]::new()
        } elseif ($section -and $line -cmatch '^- \S') {
            $groups[$section].Add($line.TrimEnd())
        } elseif ($section -and $groups[$section].Count -and $line -cmatch '^  \S') {
            $groups[$section][-1] += "`n" + $line.TrimEnd()
        } else {
            throw "$Source - expected a ### heading, a '- ' bullet or a two-space continuation."
        }
    }
    if (!$groups.Count) { throw "$Source - empty fragment." }
    foreach ($key in $groups.Keys) {
        if (!$groups[$key].Count) { throw "$Source - no entries under '$key'." }
    }
    return $groups
}

function Format-Entries($Groups) {
    $sections = foreach ($key in $categories) {
        if ($Groups.ContainsKey($key)) { "### $key`n`n" + ($Groups[$key] -join "`n") }
    }
    return $sections -join "`n`n"
}

foreach ($item in $directory, $path) {
    if ([IO.File]::GetAttributes($item) -band [IO.FileAttributes]::ReparsePoint) {
        throw "Refusing linked changelog input: $item"
    }
}
$original = [IO.File]::ReadAllText($path, $utf8)
$log = $original.Replace("`r`n", "`n")
if ($log -match '(?m)^## \[Unreleased\]') { throw 'Move [Unreleased] entries into changelog.d/.' }

$files = [IO.Directory]::GetFileSystemEntries($directory)
[Array]::Sort($files, [StringComparer]::Ordinal)
$pending = @{}
$inputs = @{}
foreach ($file in $files) {
    $name = [IO.Path]::GetFileName($file)
    if ([IO.File]::GetAttributes($file) -band ([IO.FileAttributes]::Directory -bor [IO.FileAttributes]::ReparsePoint)) {
        throw "Expected a regular file in changelog.d/: $name"
    }
    if ($name -ceq 'README.md') { continue }
    if ($name -cnotmatch '^[a-z0-9]+(-[a-z0-9]+)*\.md$') { throw "Invalid changelog fragment name: $name" }
    $inputs[$file] = [IO.File]::ReadAllText($file, $utf8)
    $groups = Read-Entries $inputs[$file] $name
    foreach ($key in $groups.Keys) {
        if (!$pending.ContainsKey($key)) { $pending[$key] = [Collections.Generic.List[string]]::new() }
        $pending[$key].AddRange($groups[$key])
    }
}
if ($PullRequestEvent) {
    $pr = (Get-Content -LiteralPath $PullRequestEvent -Raw -Encoding utf8 | ConvertFrom-Json).pull_request
    if ($pr.base.ref -ceq 'main' -and $pr.head.ref -ceq 'pre-release' -and $pr.head.repo.id -eq $pr.base.repo.id) {
        # Promotion consumes previously reviewed notes. No label may bypass this guard.
        $CheckRelease = $true
    } elseif (!($pr.labels | Where-Object { $_.name -ceq 'skip-changelog' })) {
        # A PR event can name an older base than the synthetic merge GitHub checked out.
        # Only the latter's parents are available at depth two. For a direct head
        # checkout (local validation), keep comparing with the event base.
        $base = $pr.base.sha
        if ($base -cnotmatch '^[0-9a-f]{40}$') { throw 'Invalid pull request base SHA.' }
        $parents = git -C $root log -1 --format=%P HEAD
        if ($LASTEXITCODE) { throw 'Cannot compare changelog fragments without the checked-out commit.' }
        if ($parents -cmatch '^([0-9a-f]{40}) ([0-9a-f]{40})$' -and $Matches[2] -ceq $pr.head.sha) {
            $base = $Matches[1]
        }
        $added = @(git -C $root diff --name-only --diff-filter=A --find-renames $base HEAD -- changelog.d/)
        if ($LASTEXITCODE) { throw 'Cannot compare changelog fragments with the pull request base.' }
        $new = @($inputs.Keys | Where-Object { "changelog.d/$([IO.Path]::GetFileName($_))" -cin $added })
        if ($new.Count -ne 1) {
            throw 'Add exactly one new changelog.d/<topic>.md file. See changelog.d/README.md. For internal changes, ask a maintainer to apply skip-changelog.'
        }
    }
}
if (!$inputs.Count) { return }
if ($CheckRelease) { throw 'Pending changelog fragments. Run ./tools/changelog.ps1 -Prepare in the release PR and review the result.' }
if (!$Prepare) { return "## [Unreleased]`n`n$(Format-Entries $pending)`n" }

# Only the leading undated candidate is editable. Never append to a shipped version.
[xml]$props = [IO.File]::ReadAllText((Join-Path $root 'Directory.Build.props'))
$versions = @($props.SelectNodes('/Project/PropertyGroup/HaloBatteryReleaseVersion'))
if ($versions.Count -ne 1 -or $versions[0].InnerText -cnotmatch '^\d+\.\d+\.\d+$') { throw 'Invalid canonical version.' }
$version = $versions[0].InnerText
$heads = [regex]::Matches($log, '(?m)^## \[([^\]]+)\][^\n]*')
if (!$heads.Count) { throw 'Missing changelog history.' }
$first = $heads[0]
$heading = "## [$version] - Unreleased"
$before = $log.Substring(0, $first.Index)
$after = $log.Substring($first.Index)
if ($first.Value -ceq $heading) {
    if ([regex]::Matches($log, '(?m)^## \[' + [regex]::Escape($version) + '\]').Count -ne 1) {
        throw "Duplicate changelog version $version."
    }
    $tail = $after.Substring($heading.Length)
    $end = [regex]::Match($tail, '(?m)^## \[|^\[[^\]]+\]:|\z')
    $existing = Read-Entries $tail.Substring(0, $end.Index) $heading
    $after = $tail.Substring($end.Index)
    foreach ($key in $existing.Keys) {
        if ($pending.ContainsKey($key)) { $existing[$key].AddRange($pending[$key]) }
        $pending[$key] = $existing[$key]
    }
} else {
    $last = $first.Groups[1].Value
    if ($first.Value -cnotmatch '^## \[\d+\.\d+\.\d+\] - \d{4}-\d{2}-\d{2}$' -or [version]$version -le [version]$last) {
        throw "Cannot prepare $version over '$($first.Value)'. Check the canonical version and release date."
    }
    $references = [regex]::Match($after, '(?m)^\[[^\]]+\]:')
    if ($references.Success) {
        $after = $after.Insert($references.Index, "[$version]: ../../compare/v$last...pre-release`n")
    }
}
$body = Format-Entries $pending
$result = "$before$heading`n`n$body`n`n$after"
if ($original.Contains("`r`n")) { $result = $result.Replace("`n", "`r`n") }

# Replace the journal first. Consume only the validated files, never a wildcard.
$temp = "$path.$([Guid]::NewGuid()).tmp"
try {
    [IO.File]::WriteAllText($temp, $result, $utf8)
    if ([IO.File]::ReadAllText($path, $utf8) -cne $original) { throw 'CHANGELOG.md changed during preparation.' }
    [IO.File]::Move($temp, $path, $true)
} finally { [IO.File]::Delete($temp) }
foreach ($file in $inputs.Keys) {
    if ([IO.File]::ReadAllText($file, $utf8) -cne $inputs[$file]) { throw "Fragment changed during preparation: $file" }
    [IO.File]::Delete($file)
}
"Prepared [$version] from $($inputs.Count) file(s). Review the changelog and all What's New translations before updating the manifest pin."
