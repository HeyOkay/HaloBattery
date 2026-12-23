#Requires -Version 7.2
# Prepare the native test includes or verify an existing build. Never load a DLL here.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('prepare', 'verify')][string]$Action,
    [Parameter(Mandatory)][string]$OutputRoot,
    [Parameter(Mandatory)][string]$OfficialDll,
    [string]$Patch,
    [string]$Dumpbin
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$pin = Get-Content -LiteralPath "$PSScriptRoot/pinned-artifact.json" -Raw | ConvertFrom-Json
$officialSha = 'd4c05ba2138cb5259a7f796464b5eaa63b9f8f67bb5cb003f96989244ee01583'
$sourceDirectory = 'hidapi-hidapi-0.15.0'
$utf8 = [Text.UTF8Encoding]::new($false, $true)

function Get-Sha256([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-Hash([string]$Path, [string]$Expected) {
    if ((Get-Sha256 $Path) -ne $Expected) { throw "SHA-256 mismatch: $Path" }
}

function Read-Source([string]$Path) {
    $utf8.GetString([IO.File]::ReadAllBytes($Path)).Replace("`r`n", "`n").Replace("`r", "`n")
}

function Write-Report([string]$Name, $Value) {
    $json = ConvertTo-Json -InputObject $Value -Depth 20
    [IO.File]::WriteAllText((Join-Path $root $Name), $json.Replace("`r`n", "`n") + "`n", $utf8)
}

function Get-FileManifest([string]$Directory, [switch]$Artifacts) {
    $files = [Collections.Specialized.OrderedDictionary]::new([StringComparer]::Ordinal)
    foreach ($file in (Get-ChildItem -LiteralPath $Directory -File -Force -Recurse | Sort-Object FullName)) {
        $path = [IO.Path]::GetRelativePath($Directory, $file.FullName).Replace('\', '/')
        if ($Artifacts -and ($file.Name -eq 'preparation-receipt.json' -or ($path.Split('/') -contains 'temp'))) {
            continue
        }
        $files.Add($path, [ordered]@{ bytes = $file.Length; sha256 = Get-Sha256 $file.FullName })
    }
    return $files
}

# Apply the single-file unified diff literally. No offsets, fuzzy matching or external patch tool.
function Get-PatchedSource([string]$Source, [string]$Diff) {
    $lines = [regex]::Split($Source, '(?<=\n)(?!\z)')
    $hunks = [regex]::Split($Diff, '(?<=\n)(?!\z)')
    if ($hunks[0] -cne "--- a/windows/hid.c`n" -or $hunks[1] -cne "+++ b/windows/hid.c`n") {
        throw 'Patch must target only windows/hid.c'
    }
    $result = [Collections.Generic.List[string]]::new()
    $cursor = 0
    $i = 2
    while ($i -lt $hunks.Length) {
        $header = [regex]::Match($hunks[$i], '\A@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@.*\n\z')
        if (-not $header.Success) { throw "Invalid unified patch hunk: $($hunks[$i])" }
        $start = [int]$header.Groups[1].Value - 1
        if ($start -lt $cursor -or $start -gt $lines.Length) { throw 'Overlapping/out-of-range patch hunk' }
        while ($cursor -lt $start) { $result.Add($lines[$cursor++]) }
        if ($result.Count + 1 -ne [int]$header.Groups[3].Value) { throw 'Unexpected patch destination line' }
        $old = if ($header.Groups[2].Success) { [int]$header.Groups[2].Value } else { 1 }
        $new = if ($header.Groups[4].Success) { [int]$header.Groups[4].Value } else { 1 }
        $i++
        while ($i -lt $hunks.Length -and !$hunks[$i].StartsWith('@@ ')) {
            $line = $hunks[$i++]
            if ($line -cnotmatch '^[ +\-]') { throw 'Unexpected patch content' }
            $body = $line.Substring(1)
            if ($line[0] -ne '+') {
                if ($cursor -ge $lines.Length -or !$lines[$cursor].Equals($body)) {
                    throw "Patch context mismatch at upstream line $($cursor + 1)"
                }
                $cursor++
                $old--
            }
            if ($line[0] -ne '-') {
                $result.Add($body)
                $new--
            }
        }
        if ($old -ne 0 -or $new -ne 0) { throw 'Unified patch hunk length mismatch' }
    }
    while ($cursor -lt $lines.Length) { $result.Add($lines[$cursor++]) }
    return $result -join ''
}

function Get-Declaration([string]$Source, [string]$Pattern) {
    $block = [regex]::Match($Source, '(?ms)' + $Pattern)
    if (!$block.Success) { throw "Declaration not found: $Pattern" }
    return $block.Value
}

function Get-FunctionBody([string]$Source, [string]$Name) {
    $signature = [regex]::Match($Source, '(?m)^.*\b' + [regex]::Escape($Name) + '\([^\n]*\)\n\{')
    if (!$signature.Success) { throw "Function not found: $Name" }
    $depth = 1
    for ($i = $signature.Index + $signature.Length; $i -lt $Source.Length; $i++) {
        if ($Source[$i] -eq '{') { $depth++ }
        if ($Source[$i] -eq '}') { $depth-- }
        if ($depth -eq 0) { return $Source.Substring($signature.Index, $i + 1 - $signature.Index) }
    }
    throw "Unterminated function: $Name"
}

function Get-TestInclude([string]$Source, [bool]$Baseline, [string]$Suite) {
    $structure = Get-Declaration $Source 'struct hid_device_ \{.*?\n\};'
    if ($Suite -eq 'lifetime') {
        # The upstream bodies ignore this field. It lets both variants use the same harness.
        if ($Baseline) { $structure = $structure.Replace("`n};", "`nBOOL write_pending;`n};") }
        $parts = @($structure)
        $names = @('free_hid_device', 'hid_write', 'hid_close')
        if (!$Baseline) { $names = @('cancel_and_drain_io') + $names }
    } else {
        $parts = @($structure, (Get-Declaration $Source '^static BOOLEAN hidapi_initialized = FALSE;$'))
        if ($Baseline) {
            $parts += Get-Declaration $Source '^static wchar_t \*last_global_error_str = NULL;$'
        } else {
            $parts += Get-Declaration $Source '^/\* Local thread-safety fix: hid_enumerate.*?^static SRWLOCK hidapi_init_lock = SRWLOCK_INIT;$'
            $parts += Get-Declaration $Source '^/\* Local thread-safety fix: the global .*?^static HIDAPI_THREAD_LOCAL wchar_t \*last_global_error_str = NULL;$'
        }
        $names = @('register_winapi_error_to_buffer', 'register_string_error_to_buffer',
            'register_global_winapi_error', 'register_global_error', 'hid_init', 'hid_exit', 'hid_error')
        if (!$Baseline) { $names += 'DllMain' }
    }
    foreach ($name in $names) { $parts += Get-FunctionBody $Source $name }
    return ($parts -join "`n`n") + "`n"
}

function Expand-PinnedArchive {
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            $parts = $entry.FullName.Split('/')
            if ($parts[0] -cne $sourceDirectory -or $parts -contains '..' -or $entry.FullName -match '[\\:]') {
                throw "Unsafe archive member: $($entry.FullName)"
            }
            if ((($entry.ExternalAttributes -shr 16) -band 0xf000) -eq 0xa000 -or
                ($entry.ExternalAttributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Archive link forbidden: $($entry.FullName)"
            }
        }
        [IO.Compression.ZipFileExtensions]::ExtractToDirectory($zip, "$root\upstream")
    } finally { $zip.Dispose() }
}

function Read-TestReport([string]$Name, [hashtable]$Expected) {
    $text = [IO.File]::ReadAllText("$root\$Name", $utf8)
    # Check keys and JSON types exactly. PowerShell comparison alone coerces "0" and false to 0.
    $document = [Text.Json.JsonDocument]::Parse($text)
    try {
        $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        foreach ($field in $document.RootElement.EnumerateObject()) {
            if (!$seen.Add($field.Name) -or $Expected.Keys -cnotcontains $field.Name -or
                $field.Value.GetRawText() -cne (ConvertTo-Json -InputObject $Expected[$field.Name])) {
                throw "Unexpected value in $Name for $($field.Name)"
            }
        }
        if ($seen.Count -ne $Expected.Count) { throw "Incomplete test results in $Name" }
    } finally { $document.Dispose() }
    return ConvertFrom-Json -InputObject $text
}

function Get-BinaryReport([string]$Role, [string]$Binary) {
    $report = @{}
    foreach ($kind in 'exports', 'dependents', 'headers') {
        $lines = & $Dumpbin "/$kind" $Binary
        if ($LASTEXITCODE -ne 0) { throw "dumpbin /$kind failed for $Role" }
        $text = ($lines -join "`n") + "`n"
        [IO.File]::WriteAllText("$root\$Role-$kind.txt", $text, $utf8)
        switch ($kind) {
            'exports' {
                $report.exports = @(foreach ($line in $lines) {
                    if ($line -cmatch '^\s+(\d+)\s+[0-9A-F]+\s+[0-9A-F]+\s+(hid_\S+)') {
                        "$($Matches[1]) $($Matches[2])"
                    }
                })
            }
            'dependents' {
                $report.dependencies = @(foreach ($line in $lines) {
                    if ($line -match '^\s+(\S+\.dll)\s*$') { $Matches[1] }
                })
                if ($report.dependencies.Count -ne 1 -or $report.dependencies[0] -cne 'KERNEL32.dll') {
                    throw "Imported DLL dependencies differ for $Role"
                }
            }
            'headers' {
                if ($text -cnotmatch '8664 machine \(x64\)') { throw "Expected x64 PE for $Role" }
            }
        }
    }
    return $report
}

if ($OutputRoot -notmatch '^[A-Za-z]:[\\/]' -or $OutputRoot.Split([char[]]'\/') -contains '..') {
    throw 'OutputRoot must be an absolute local path without parent traversal'
}
$root = [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($OutputRoot))
if ($root -eq [IO.Path]::GetPathRoot($root)) { throw 'OutputRoot cannot be a drive root' }
for ($path = $root; $path; $path = [IO.Path]::GetDirectoryName($path)) {
    if ([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint) {
        throw "OutputRoot parent is a reparse point: $path"
    }
}
foreach ($item in (Get-ChildItem -LiteralPath $root -Force -Recurse -Attributes ReparsePoint)) {
    throw "Reparse point under OutputRoot: $($item.FullName)"
}
$OfficialDll = (Resolve-Path -LiteralPath $OfficialDll).Path
$archive = "$root\hidapi-0.15.0-source.zip"
$upstream = "$root\upstream\$sourceDirectory"
$candidate = "$root\candidate-source"
$dll = "$root\build\hidapi.dll"
Assert-Hash $archive $pin.SourceArchiveSHA256
Assert-Hash $OfficialDll $officialSha

if ($Action -eq 'prepare') {
    if (!$Patch) { throw 'prepare requires -Patch' }
    $Patch = (Resolve-Path -LiteralPath $Patch).Path
    if ((Test-Path -LiteralPath "$root\upstream") -or (Test-Path -LiteralPath $candidate)) {
        throw 'Use a fresh output directory'
    }
    Expand-PinnedArchive
}
Assert-Hash "$upstream\windows\hid.c" $pin.OriginalWindowsHidCSHA256
$original = Read-Source "$upstream\windows\hid.c"
if ($Action -eq 'prepare') {
    Copy-Item -LiteralPath $upstream -Destination $candidate -Recurse -Force
    $patched = Get-PatchedSource $original (Read-Source $Patch)
    [IO.File]::WriteAllText("$candidate\windows\hid.c", $patched, $utf8)
}
Assert-Hash "$candidate\windows\hid.c" $pin.PatchedWindowsHidCSHA256
$patched = Read-Source "$candidate\windows\hid.c"
$originals = Get-FileManifest $upstream
foreach ($variant in 'production', 'upstream') {
    $baseline = $variant -eq 'upstream'
    $source = if ($baseline) { $original } else { $patched }
    foreach ($suite in 'lifetime', 'thread-error') {
        $include = "$root\$variant-$suite.inc"
        $expected = Get-TestInclude $source $baseline $suite
        if ($Action -eq 'prepare') {
            [IO.File]::WriteAllText($include, $expected, $utf8)
        } elseif (!$expected.Equals((Read-Source $include))) {
            throw "Test fixture differs from production function bodies: $include"
        }
    }
}
if ($Action -eq 'prepare') {
    Copy-Item -LiteralPath "$candidate\LICENSE-bsd.txt" -Destination "$root\build\LICENSE-bsd.txt"
    Write-Report 'source-provenance.json' ([ordered]@{
        upstream_url = $pin.SourceArchive; archive_sha256 = $pin.SourceArchiveSHA256
        upstream_hid_c_sha256 = $pin.OriginalWindowsHidCSHA256
        candidate_hid_c_sha256 = $pin.PatchedWindowsHidCSHA256
        patch_sha256 = Get-Sha256 $Patch; source_files = $originals
        licenses = @('LICENSE.txt', 'LICENSE-bsd.txt', 'LICENSE-orig.txt', 'LICENSE-gpl3.txt')
    })
    return
}

if (!$Dumpbin) { throw 'verify requires -Dumpbin' }
$modified = Get-FileManifest $candidate
if ($originals.Count -ne $modified.Count) { throw 'Candidate source membership changed' }
$changed = @(foreach ($path in $originals.Keys) {
    if (!$modified.Contains($path)) { throw "Missing candidate source file: $path" }
    if ($originals[$path].sha256 -ne $modified[$path].sha256 -or $originals[$path].bytes -ne $modified[$path].bytes) {
        $path
    }
})
if ($changed.Count -ne 1 -or $changed[0] -cne 'windows/hid.c') { throw "Unexpected source changes: $changed" }

$reference = Get-BinaryReport 'official' $OfficialDll
$built = Get-BinaryReport 'candidate' $dll
if ($built.exports.Count -ne 28 -or ![Linq.Enumerable]::SequenceEqual([string[]]$reference.exports, [string[]]$built.exports)) {
    throw 'Export name/ordinal ABI mismatch'
}

$results = Read-TestReport 'test-results.json' @{
    passed = 16; failed = 0; hardware = $false; production_bodies_extracted = $true
}
$threadResults = Read-TestReport 'thread-error-results.json' @{
    passed = 5; failed = 0; hardware = $false; production_bodies_extracted = $true; debug_heap_checked = $true
}
$dllResults = Read-TestReport 'dll-thread-error-results.json' @{
    passed = 2; failed = 0; hardware = $false; threads = 16; iterations = 300; exiting_threads = 512
}
$exits = Read-TestReport 'test-exit-codes.json' @{
    candidate = 0; upstream_write = 1; upstream_close = 1; thread_error = 0
    upstream_thread_error = 1; dll_thread_error = 0; dll_without_exit_hook = 1
}
$controls = @{
    'upstream-negative-control.log' = 'pending_write == 0'
    'upstream-close-negative-control.log' = 'pending_read == 0 && pending_write == 0'
    'upstream-thread-error-negative-control.log' = 'wcscmp(hid_error(NULL), mine) == 0'
    'dll-without-exit-hook-control.log' = 'leaked < 16 * 1024'
}
foreach ($name in $controls.Keys) {
    if (![IO.File]::ReadAllText("$root\$name", $utf8).Contains($controls[$name])) {
        throw "Missing expected negative-control assertion in $name"
    }
}

$record = [ordered]@{
    utc = [DateTimeOffset]::UtcNow.ToString('o')
    status = 'PREPARED_NOT_DEPLOYED'; candidate_dll = $dll
    candidate_sha256 = Get-Sha256 $dll; official_dll_unchanged_sha256 = Get-Sha256 $OfficialDll
    changed_source_files = $changed; exact_production_function_bodies_verified = $true
    tests = $results; thread_error_tests = $threadResults; dll_thread_error_tests = $dllResults
    test_exit_codes = $exits; export_name_ordinal_pairs_equal = $true; exports_count = $built.exports.Count
    dependencies = [ordered]@{ official = $reference.dependencies; candidate = $built.dependencies }
    crt = 'MSVC /MT static'; deployment_or_hardware_test = $false
}
$summary = ConvertTo-Json -InputObject $record -Depth 5
$record.build_inputs = Get-Content -LiteralPath "$root\build-inputs.json" -Raw | ConvertFrom-Json
$record.repository_inputs = Get-FileManifest $PSScriptRoot
$record.artifacts = Get-FileManifest $root -Artifacts
Write-Report 'preparation-receipt.json' $record
Write-Output $summary
