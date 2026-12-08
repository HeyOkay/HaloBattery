#Requires -Version 7.2
# Explicit provisioning for an ephemeral CI cache. Ordinary local release builds
# only validate an existing cache; downloads/extraction require -AllowDownload.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Cache, [switch]$AllowDownload)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$lockPath = Join-Path $PSScriptRoot 'settings-aot-toolchain.lock.json'
$Cache = [IO.Path]::GetFullPath($Cache).TrimEnd('\','/')
function Assert-CachePath([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if ($full -ne $Cache -and -not $full.StartsWith($Cache+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'Toolchain output escaped the cache.' }
    for ($cursor=$full; $cursor; $cursor=[IO.Path]::GetDirectoryName($cursor)) {
        $item=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked toolchain cache path: $cursor" }
    }
    return $full
}
if ($Cache -eq [IO.Path]::GetPathRoot($Cache).TrimEnd('\','/') -or ($env:GITHUB_ACTIONS -ne 'true' -and $Cache -notmatch '^[dD]:\\')) { throw 'Use a dedicated D: cache for local toolchain provisioning.' }
$null=Assert-CachePath $Cache
$existing=@(Get-ChildItem -LiteralPath $Cache -Directory -Filter 'inputs-*' -ErrorAction SilentlyContinue)
if ($existing.Count) { & (Join-Path $PSScriptRoot 'get_settings_aot_toolchain.ps1') -Cache $Cache; exit }
if (-not $AllowDownload) { throw 'Pinned cache is missing. Explicit -AllowDownload is required to provision it.' }
$pin=[IO.File]::ReadAllText($lockPath)|ConvertFrom-Json
if ($pin.version -ne 1 -or $pin.inputs.Count -eq 0 -or $pin.inputs.Count -gt 16 -or $pin.maxEntries -gt 20000 -or $pin.maxExpandedBytes -gt 1000000000) { throw 'Invalid native toolchain lock.' }
[IO.Directory]::CreateDirectory($Cache)|Out-Null
$archives=Assert-CachePath (Join-Path $Cache 'archives'); [IO.Directory]::CreateDirectory($archives)|Out-Null
$generation=Assert-CachePath (Join-Path $Cache ('inputs-'+(Get-FileHash $lockPath -Algorithm SHA256).Hash.ToLowerInvariant()))
$stage=Assert-CachePath (Join-Path $Cache ('stage-'+[Guid]::NewGuid().ToString('N')))
[IO.Directory]::CreateDirectory($stage)|Out-Null
$paths=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$inputNames=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[int]$entries=0; [long]$expanded=0
foreach ($inputPin in $pin.inputs) {
    if ($inputPin.name -notmatch '^[A-Za-z0-9_.-]+$' -or -not $inputNames.Add($inputPin.name) -or $inputPin.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $inputPin.kind -notin @('msvc','sdk') -or $inputPin.bytes -le 0 -or $inputPin.bytes -gt 150000000) { throw 'Invalid toolchain input pin.' }
    $uri=[Uri]$inputPin.url
    if ($uri.Scheme -cne 'https' -or $uri.Host -notin @('download.visualstudio.microsoft.com','api.nuget.org')) { throw 'Unapproved toolchain download origin.' }
    $archivePath=Assert-CachePath (Join-Path $archives $inputPin.name)
    if (-not (Test-Path -LiteralPath $archivePath)) {
        $download=Assert-CachePath ($archivePath+'.download-'+[Guid]::NewGuid().ToString('N'))
        Invoke-WebRequest -Uri $uri -OutFile $download
        if ((Get-Item -LiteralPath $download).Length -ne $inputPin.bytes -or (Get-FileHash $download -Algorithm SHA256).Hash -ine $inputPin.sha256) { throw "Pinned toolchain download mismatch: $($inputPin.name). Untrusted download retained for inspection." }
        [IO.File]::Move($download,$archivePath)
    }
    if ((Get-Item -LiteralPath $archivePath).Length -ne $inputPin.bytes -or (Get-FileHash $archivePath -Algorithm SHA256).Hash -ine $inputPin.sha256) { throw "Existing native archive differs from its pin: $archivePath" }
    $zip=[IO.Compression.ZipFile]::OpenRead($archivePath)
    try { foreach ($entry in $zip.Entries) {
        $entries++; $expanded+=$entry.Length
        if ($entries -gt $pin.maxEntries -or $expanded -gt $pin.maxExpandedBytes) { throw 'Native archive expansion exceeds locked bounds.' }
        $member=$entry.FullName
        if (-not $member -or $member -match '[\\:<>"|?*\x00-\x1f]' -or $member.StartsWith('/')) { throw 'Unsafe native archive path.' }
        foreach ($part in $member.TrimEnd('/').Split('/')) { if (-not $part -or $part -in @('.','..') -or $part -match '[. ]$' -or $part.Split('.')[0] -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') { throw 'Unsafe native archive segment.' } }
        if ((($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) { throw 'Native archive contains a symbolic link.' }
        if ($member.EndsWith('/')) { continue }
        if ($inputPin.PSObject.Properties['include'] -and $member -cnotin $inputPin.include) { continue }
        if ($inputPin.kind -eq 'msvc') { if (-not $member.StartsWith('Contents/',[StringComparison]::Ordinal)) { continue }; $relative='msvc/'+$member.Substring(9) }
        else { $relative='windows-sdk-x64/'+$member }
        if (-not $paths.Add($relative)) { throw "Duplicate native toolchain output: $relative" }
        $target=Assert-CachePath (Join-Path $stage $relative)
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target))|Out-Null
        $source=$entry.Open(); $destination=[IO.File]::Open($target,'CreateNew','Write','None')
        try { $source.CopyTo($destination) } finally { $destination.Dispose(); $source.Dispose() }
    } } finally { $zip.Dispose() }
}
# Promotion is same-volume and creates one generation. Existing cache trees and
# failed staging folders are never recursively deleted by this provisioning step.
if (Test-Path -LiteralPath $generation) { throw 'Generation appeared concurrently; staging retained, no overwrite.' }
[IO.Directory]::Move($stage,$generation)
& (Join-Path $PSScriptRoot 'get_settings_aot_toolchain.ps1') -Cache $Cache
