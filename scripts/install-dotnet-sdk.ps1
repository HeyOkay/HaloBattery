#Requires -Version 7.2
# Installs the exact repository SDK locally; never changes PATH or machine registration.
[CmdletBinding(SupportsShouldProcess)]
param([string]$InstallDirectory = (Join-Path (Split-Path $PSScriptRoot -Parent) '.tools/dotnet'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$version = '10.0.404'
$url = 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip'
# SHA-512 from Microsoft's official .NET 10 release metadata for this exact archive.
$expected = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
$pin = Get-Content -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'global.json') -Raw | ConvertFrom-Json
if ($pin.sdk.version -cne $version -or $pin.sdk.rollForward -cne 'disable') { throw 'SDK bootstrap and global.json pins differ.' }
$target = [IO.Path]::GetFullPath($InstallDirectory).TrimEnd('\','/')
if ($target -eq [IO.Path]::GetPathRoot($target).TrimEnd('\','/')) { throw 'Use a dedicated SDK directory, not a volume root.' }
function Assert-NoLink([string]$Path) {
    for ($cursor=$Path; $cursor; $cursor=[IO.Path]::GetDirectoryName($cursor)) {
        $item=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "SDK path traverses a reparse point: $cursor" }
    }
}
Assert-NoLink $target
$dotnet=Join-Path $target 'dotnet.exe'
if (Test-Path -LiteralPath $target) {
    if (-not (Test-Path -LiteralPath (Join-Path $target "sdk/$version/dotnet.dll") -PathType Leaf) -or
        -not (Test-Path -LiteralPath $dotnet -PathType Leaf)) { throw 'Existing destination is not the pinned SDK; use an empty new directory.' }
    $stamp=Join-Path $target "sdk/$version/.version"
    if (-not (Test-Path -LiteralPath $stamp -PathType Leaf) -or
        $version -cnotin @([IO.File]::ReadAllLines($stamp))) { throw 'Existing SDK version metadata does not match the repository pin.' }
    if (-not $WhatIfPreference) {
        $sdks=@(& $dotnet --list-sdks)
        if ($LASTEXITCODE -ne 0 -or -not @($sdks | Where-Object { $_ -cmatch '^10\.0\.404 \[' }).Count) {
            throw 'The existing dotnet host does not recognize SDK 10.0.404.'
        }
    }
    Write-Output $dotnet
    return
}
if (-not $PSCmdlet.ShouldProcess($target,"Download, SHA-512 verify and install .NET SDK $version (win-x64)")) { return }
if (-not $IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne [Runtime.InteropServices.Architecture]::X64) {
    throw 'This bootstrap installs the Windows x64 SDK only.'
}
$parent=[IO.Path]::GetDirectoryName($target)
[IO.Directory]::CreateDirectory($parent)|Out-Null
$stage=Join-Path $parent ('.dotnet-stage-'+[Guid]::NewGuid().ToString('N'))
$archive=$stage+'.zip'
# Failed staging is retained for inspection; no existing SDK or unrelated directory is removed.
Invoke-WebRequest -Uri $url -OutFile $archive
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ine $expected) { throw 'SDK archive SHA-512 mismatch; nothing was installed.' }
$zip=[IO.Compression.ZipFile]::OpenRead($archive)
try {
    $names=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    [long]$bytes=0
    if ($zip.Entries.Count -gt 100000) { throw 'SDK archive entry limit exceeded.' }
    foreach ($entry in $zip.Entries) {
        $name=$entry.FullName
        $bytes+=$entry.Length
        if ($bytes -gt 3000000000 -or -not $name -or $name.StartsWith('/') -or $name -match '[\\:<>"|?*\x00-\x1f]' -or
            (($entry.ExternalAttributes -shr 16) -band 0xF000) -eq 0xA000) { throw 'Unsafe SDK archive entry.' }
        foreach ($part in $name.TrimEnd('/').Split('/')) {
            if (-not $part -or $part -in @('.','..') -or $part -match '[. ]$' -or
                $part.Split('.')[0] -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') { throw 'Unsafe SDK archive path.' }
        }
        if (-not $names.Add($name.TrimEnd('/'))) { throw 'Duplicate SDK archive path.' }
    }
} finally { $zip.Dispose() }
Assert-NoLink $parent
[IO.Compression.ZipFile]::ExtractToDirectory($archive,$stage)
if (-not (Test-Path -LiteralPath (Join-Path $stage "sdk/$version/dotnet.dll") -PathType Leaf)) { throw 'SDK archive lacks the pinned SDK.' }
Assert-NoLink $target
if (Test-Path -LiteralPath $target) { throw 'Destination appeared concurrently; staging retained.' }
[IO.Directory]::Move($stage,$target)
Remove-Item -LiteralPath $archive
Write-Output $dotnet
