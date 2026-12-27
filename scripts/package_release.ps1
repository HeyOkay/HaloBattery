#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('stable','pre-release')][string]$Channel = 'stable',
    [string]$CommitSha,
    [string]$CompilerPath,
    [switch]$RequireInstaller
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = Split-Path $PSScriptRoot -Parent
function Assert-PackagePath([string]$Path) {
    $absolute = [IO.Path]::GetFullPath($Path).TrimEnd('\','/')
    if ($absolute -eq [IO.Path]::GetPathRoot($absolute).TrimEnd('\','/')) { throw 'A volume root is not an artifact directory.' }
    for ($cursor = $absolute; $cursor; $cursor = [IO.Path]::GetDirectoryName($cursor)) {
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked package path: $cursor" }
    }
    return $absolute
}
$PublishDirectory = Assert-PackagePath $PublishDirectory
$OutputDirectory = Assert-PackagePath $OutputDirectory
if ($OutputDirectory.StartsWith($PublishDirectory + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $PublishDirectory.StartsWith($OutputDirectory + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $OutputDirectory.Equals($PublishDirectory, [StringComparison]::OrdinalIgnoreCase)) { throw 'Publish and package directories must not overlap.' }
$verified = & (Join-Path $PSScriptRoot 'verify_release_artifact.ps1') -PublishDirectory $PublishDirectory
$version = $verified.Version
$stem = "HaloBattery-$version"
if ($Channel -eq 'pre-release') {
    if ($CommitSha -notmatch '^[0-9a-fA-F]{40}$') { throw 'Pre-release packaging needs the full source commit SHA.' }
    $stem += '-pre-' + $CommitSha.Substring(0,7).ToLowerInvariant()
}
if ($CompilerPath) {
    $CompilerPath = Assert-PackagePath $CompilerPath
    if (-not (Test-Path -LiteralPath $CompilerPath -PathType Leaf)) { throw 'ISCC.exe does not exist.' }
} elseif ($RequireInstaller) { throw 'This release requires an explicitly supplied existing pinned ISCC.exe.' }
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
$zipPath = Join-Path $OutputDirectory ($stem + '.zip')
$setupPath = Join-Path $OutputDirectory ($stem + '-setup.exe')
foreach ($path in @($zipPath,$setupPath,(Join-Path $OutputDirectory 'SHA256SUMS.txt'),(Join-Path $OutputDirectory 'release-artifacts.json'))) {
    if (Test-Path -LiteralPath $path) { throw "Refusing to overwrite a release artifact: $path" }
}
# Preserve the v1 updater contract: one HaloBattery/ root, sorted entries, fixed
# timestamp, no symlinks, profiles or host-specific last-write timestamps.
$file = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
$archive = [IO.Compression.ZipArchive]::new($file, [IO.Compression.ZipArchiveMode]::Create)
try {
    $sourceNames = [string[]]@(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -File | ForEach-Object { $_.FullName })
    [Array]::Sort($sourceNames, [StringComparer]::Ordinal)
    foreach ($source in $sourceNames) {
        $name = [IO.Path]::GetRelativePath($PublishDirectory,$source).Replace('\','/')
        $entry = $archive.CreateEntry('HaloBattery/' + $name, [IO.Compression.CompressionLevel]::Optimal)
        $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        $inputFile = [IO.File]::OpenRead($source); $outputFile = $entry.Open()
        try { $inputFile.CopyTo($outputFile) } finally { $outputFile.Dispose(); $inputFile.Dispose() }
    }
} finally { $archive.Dispose(); $file.Dispose() }
$zipCheck = [IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $expectedEntries = [Collections.Generic.Dictionary[string,object]]::new([StringComparer]::Ordinal)
    $manifest = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'release-artifact-files.json')) | ConvertFrom-Json
    foreach ($dependency in $manifest.files) { $expectedEntries.Add('HaloBattery/'+$dependency.path,$dependency) }
    $expectedEntries.Add('HaloBattery/ToastGlass.dll',[pscustomobject]@{ bytes=$verified.ToastGlass.Bytes; sha256=$verified.ToastGlass.SHA256 })
    $expectedEntries.Add('HaloBattery/HaloBattery.exe',[pscustomobject]@{ bytes=$verified.Exe.Bytes; sha256=$verified.Exe.SHA256 })
    if ($zipCheck.Entries.Count -ne $expectedEntries.Count) { throw 'Portable archive entry count differs from validated payload.' }
    $readNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($entry in $zipCheck.Entries) {
        if (-not $readNames.Add($entry.FullName) -or -not $expectedEntries.ContainsKey($entry.FullName)) { throw 'Portable archive contains duplicate/unexpected paths.' }
        $expected = $expectedEntries[$entry.FullName]
        if ($entry.Length -ne $expected.bytes) { throw "Portable entry size mismatch: $($entry.FullName)" }
        $content = $entry.Open(); $hash = [Security.Cryptography.SHA256]::Create()
        try { $actualHash = [Convert]::ToHexString($hash.ComputeHash($content)) } finally { $hash.Dispose(); $content.Dispose() }
        if ($actualHash -ine $expected.sha256) { throw "Portable entry bytes differ: $($entry.FullName)" }
    }
} finally { $zipCheck.Dispose() }
$artifacts = [Collections.Generic.List[object]]::new()
$artifacts.Add([pscustomobject]@{ Name = [IO.Path]::GetFileName($zipPath); Path = $zipPath; Bytes = (Get-Item $zipPath).Length; SHA256 = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant() })
if ($CompilerPath) {
    & $CompilerPath /Q "/DAppVersion=$version" "/DSourceDir=$PublishDirectory" "/O$OutputDirectory" "/F$stem-setup" (Join-Path $repository 'installer/HaloBattery.iss') 2>&1 | ForEach-Object { Write-Host $_ }
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $setupPath -PathType Leaf)) { throw "Inno Setup build failed (exit $LASTEXITCODE)." }
    $artifacts.Add([pscustomobject]@{ Name = [IO.Path]::GetFileName($setupPath); Path = $setupPath; Bytes = (Get-Item $setupPath).Length; SHA256 = (Get-FileHash $setupPath -Algorithm SHA256).Hash.ToLowerInvariant() })
}
$sums = (($artifacts | ForEach-Object { "{0} *{1}" -f $_.SHA256,$_.Name }) -join "`n") + "`n"
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'SHA256SUMS.txt'),$sums,[Text.Encoding]::ASCII)
$receipt = [pscustomobject]@{ Schema = 1; Passed = $true; Version = $version; Channel = $Channel; CommitSha = $CommitSha;
    PublishDirectory = $PublishDirectory; Publication = $verified; InstallerBuilt = [bool]$CompilerPath;
    InstallerLimitation = $(if ($CompilerPath) { '' } else { 'No ISCC.exe supplied; portable/checksums built, installer not built.' });
    PortableRoot = 'HaloBattery/'; ZipEntriesVerified = $readNames.Count; ZipEntryTimestampUtc = '2000-01-01T00:00:00Z'; Artifacts = $artifacts.ToArray();
    ChecksumFile = [pscustomobject]@{ Name='SHA256SUMS.txt'; Bytes=(Get-Item (Join-Path $OutputDirectory 'SHA256SUMS.txt')).Length; SHA256=(Get-FileHash (Join-Path $OutputDirectory 'SHA256SUMS.txt')).Hash.ToLowerInvariant() } }
[IO.File]::WriteAllText((Join-Path $OutputDirectory 'release-artifacts.json'),($receipt | ConvertTo-Json -Depth 9),[Text.UTF8Encoding]::new($false))
$receipt
