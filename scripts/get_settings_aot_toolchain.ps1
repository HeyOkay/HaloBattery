#Requires -Version 7.2
# Validate an already provisioned pinned cache. No Python, download, extraction or installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Cache,
    [string]$Lock = (Join-Path $PSScriptRoot 'settings-aot-toolchain.lock.json')
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
function Assert-NoLink([string]$Path) {
    for ($cursor = [IO.Path]::GetFullPath($Path); $cursor; $cursor = [IO.Path]::GetDirectoryName($cursor)) {
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Toolchain reparse point: $cursor" }
    }
}
function Assert-Relative([string]$Name) {
    if (-not $Name -or $Name -match '[\\:<>"|?*\x00-\x1f]' -or $Name.StartsWith('/')) { throw "Unsafe locked archive member: $Name" }
    foreach ($part in $Name.TrimEnd('/').Split('/')) {
        if (-not $part -or $part -in @('.', '..') -or $part -match '[. ]$' -or $part.Split('.')[0] -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') { throw "Unsafe archive segment: $Name" }
    }
}
$Cache = [IO.Path]::GetFullPath($Cache)
Assert-NoLink $Cache
$pin = Get-Content -LiteralPath $Lock -Raw -Encoding utf8 | ConvertFrom-Json
if ($pin.version -ne 1 -or $pin.inputs.Count -eq 0 -or $pin.maxEntries -gt 20000 -or $pin.maxExpandedBytes -gt 1000000000) { throw 'Invalid toolchain lock.' }
Assert-Relative $pin.msvcLayout
$generations = @(Get-ChildItem -LiteralPath $Cache -Directory -Filter 'inputs-*')
if ($generations.Count -ne 1) { throw 'Expected exactly one existing pinned inputs-* generation; provision it separately.' }
$generation = $generations[0].FullName
Assert-NoLink $generation
$expected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[long]$expanded = 0; [int]$count = 0
foreach ($inputPin in $pin.inputs) {
    Assert-Relative $inputPin.name
    if ($inputPin.name.Contains('/') -or -not $names.Add($inputPin.name) -or $inputPin.kind -notin @('msvc','sdk') -or $inputPin.sha256 -cnotmatch '^[a-f0-9]{64}$' -or $inputPin.bytes -le 0 -or $inputPin.bytes -gt 150000000) { throw 'Invalid archive pin.' }
    $archive = Join-Path $Cache ('archives/' + $inputPin.name)
    Assert-NoLink $archive
    if ((Get-Item -LiteralPath $archive).Length -ne $inputPin.bytes -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ine $inputPin.sha256) { throw "Pinned archive size/SHA mismatch: $archive" }
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        foreach ($entry in $zip.Entries) {
            $count++; $expanded += $entry.Length
            if ($count -gt $pin.maxEntries -or $expanded -gt $pin.maxExpandedBytes) { throw 'Locked archive bounds exceeded.' }
            Assert-Relative $entry.FullName
            if ((($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) { throw 'Archive symbolic links are forbidden.' }
            if ($entry.FullName.EndsWith('/')) { continue }
            if ($inputPin.PSObject.Properties['include'] -and $entry.FullName -cnotin $inputPin.include) { continue }
            if ($inputPin.kind -eq 'msvc') {
                if (-not $entry.FullName.StartsWith('Contents/', [StringComparison]::Ordinal)) { continue }
                $relative = 'msvc/' + $entry.FullName.Substring(9)
            } else { $relative = 'windows-sdk-x64/' + $entry.FullName }
            if (-not $expected.Add($relative)) { throw "Duplicate output: $relative" }
            $target = Join-Path $generation $relative
            Assert-NoLink $target
            if ((Get-Item -LiteralPath $target).Length -ne $entry.Length) { throw "Cache member length mismatch: $relative" }
            $source = $entry.Open(); $hash = [Security.Cryptography.SHA256]::Create()
            try { $expectedHash = [Convert]::ToHexString($hash.ComputeHash($source)) } finally { $hash.Dispose(); $source.Dispose() }
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -cne $expectedHash) { throw "Cache bytes differ from locked archive: $relative" }
        }
    } finally { $zip.Dispose() }
}
$files = @(Get-ChildItem -LiteralPath $generation -File -Recurse)
if ($files.Count -ne $expected.Count) { throw 'Toolchain generation has missing or extra files.' }
foreach ($file in $files) {
    Assert-NoLink $file.FullName
    if (-not $expected.Contains([IO.Path]::GetRelativePath($generation,$file.FullName).Replace('\','/'))) { throw "Unexpected cache file: $($file.FullName)" }
}
$native = @($files | Where-Object Extension -In @('.exe','.dll'))
if (-not $native.Count) { throw 'Toolchain has no native executable inputs.' }
foreach ($file in $native) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file.FullName
    if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate -or $signature.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName,$false) -notin @('Microsoft Corporation','Microsoft Windows','Microsoft Windows Software Compatibility Publisher') -or $signature.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') { throw "Microsoft Authenticode validation failed: $($file.FullName)" }
}
$msvc = Join-Path $generation ('msvc/' + $pin.msvcLayout)
$sdk = Join-Path $generation 'windows-sdk-x64'
foreach ($required in @((Join-Path $msvc 'bin/Hostx64/x64/link.exe'),(Join-Path $msvc 'bin/Hostx64/x64/cl.exe'),(Join-Path $msvc 'lib/x64/libcmt.lib'),(Join-Path $msvc 'lib/x64/oldnames.lib'),(Join-Path $msvc 'include/vcruntime.h'),(Join-Path $sdk 'c/um/x64/kernel32.lib'),(Join-Path $sdk 'c/ucrt/x64/ucrt.lib'))) {
    if (-not (Test-Path -LiteralPath $required -PathType Leaf)) { throw "Incomplete toolchain: $required" }
}
[pscustomobject]@{ root = $generation; msvc = $msvc; sdk = $sdk; authenticodeFiles = $native.Count; installed = $false; verifiedFiles = $expected.Count }
