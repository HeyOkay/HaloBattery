#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [string]$BuildRoot,
    [string]$ReceiptPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = Split-Path $PSScriptRoot -Parent
function Assert-NoReleaseLink([string]$Path) {
    for ($cursor = [IO.Path]::GetFullPath($Path); $cursor; $cursor = [IO.Path]::GetDirectoryName($cursor)) {
        $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked release path: $cursor" }
    }
}
function Read-NativeReleasePe([string]$Path) {
    $stream = [IO.File]::OpenRead($Path); $reader = [IO.BinaryReader]::new($stream)
    try {
        if ($reader.ReadUInt16() -ne 0x5A4D) { throw 'Missing MZ header.' }
        $stream.Position = 0x3C; $pe = $reader.ReadUInt32()
        if ([long]$pe + 264 -gt $stream.Length -or $pe -lt 64) { throw 'Invalid PE header bounds.' }
        $stream.Position = $pe
        if ($reader.ReadUInt32() -ne 0x4550) { throw 'Missing PE signature.' }
        $machine = $reader.ReadUInt16(); $stream.Position = $pe + 20; $size = $reader.ReadUInt16()
        $optional = $pe + 24; $stream.Position = $optional; $magic = $reader.ReadUInt16()
        if ($machine -ne 0x8664 -or $magic -ne 0x20B -or $size -lt 240) { throw 'Expected AMD64 PE32+.' }
        $stream.Position = $optional + 108
        if ($reader.ReadUInt32() -lt 15) { throw 'Missing PE data directories.' }
        $stream.Position = $optional + 112 + 14 * 8
        $clrRva = $reader.ReadUInt32(); $clrSize = $reader.ReadUInt32()
        if ($clrRva -ne 0 -or $clrSize -ne 0) { throw 'Release EXE has a CLR directory; NativeAOT required.' }
        return [pscustomobject]@{ Machine = 'AMD64'; ClrRva = $clrRva; ClrSize = $clrSize }
    } finally { $reader.Dispose(); $stream.Dispose() }
}
[xml]$props = [IO.File]::ReadAllText((Join-Path $repository 'Directory.Build.props'))
$version = $props.SelectSingleNode('/Project/PropertyGroup/HaloBatteryReleaseVersion').InnerText
if ($version -notmatch '^\d+\.\d+\.\d+$' -or $version -cne '2.1.1') { throw 'Release verification requires canonical version 2.1.1.' }
$whatsNew = & (Join-Path $PSScriptRoot 'verify_whats_new.ps1') -RepositoryRoot $repository -Version $version
$PublishDirectory = [IO.Path]::GetFullPath($PublishDirectory).TrimEnd('\','/')
Assert-NoReleaseLink $PublishDirectory
$entries = @(Get-ChildItem -LiteralPath $PublishDirectory -Recurse -Force)
if (@($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw 'Release contains linked files/directories.' }
$files = @($entries | Where-Object { -not $_.PSIsContainer })
$executables = @($files | Where-Object Extension -IEQ '.exe')
$exe = Join-Path $PublishDirectory 'HaloBattery.exe'
if ($executables.Count -ne 1 -or $executables[0].Name -cne 'HaloBattery.exe' -or -not $executables[0].DirectoryName.Equals($PublishDirectory,[StringComparison]::OrdinalIgnoreCase)) { throw 'Release must contain exactly one root HaloBattery.exe.' }
$pe = Read-NativeReleasePe $exe
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
if ($info.FileVersionRaw -ne [version]"$version.0") { throw "EXE version differs from $version.0." }
$bad = @($files | Where-Object {
    $_.Name -match '(?i)^(coreclr|clrjit|hostfxr|hostpolicy|python\d*|pythonw\d*)\.(dll|exe)$' -or
    $_.Extension -match '(?i)^\.(pdb|py|pyw|pyc|pyo|spec|trx|etl|dmp)$' -or
    $_.Name -match '(?i)^(HaloBattery\.Tests|testhost|vstest|Microsoft\.TestPlatform)' -or
    [IO.Path]::GetRelativePath($PublishDirectory, $_.FullName).Replace('\','/') -match '(?i)(^|/)(_internal|__pycache__|tests?|TestResults|obj|bin)(/|$)'
})
if ($bad.Count) { throw "Forbidden release files: $($bad.FullName -join ', ')" }
$allowedExtensions = @('.exe','.dll','.winmd','.pri','.xbf','.mui','.json','.gz','.html','.ico','.md','.png','.svg','.ttf','.txt')
$unknown = @($files | Where-Object { $_.Extension.ToLowerInvariant() -notin $allowedExtensions })
if ($unknown.Count) { throw "Unreviewed release file types: $($unknown.FullName -join ', ')" }
$manifest = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'release-artifact-files.json')) | ConvertFrom-Json
if ($manifest.schema -ne 1 -or $manifest.version -cne $version) { throw 'Release dependency/resource manifest version mismatch.' }
$seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
foreach ($entry in $manifest.files) {
    if ($entry.path -match '[\\:]|(^|/)\.\.(/|$)|^/' -or -not $seen.Add($entry.path)) { throw 'Unsafe or duplicate pinned artifact path.' }
    $path = Join-Path $PublishDirectory $entry.path
    if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or
        (Get-Item -LiteralPath $path).Length -ne $entry.bytes -or
        (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $entry.sha256) { throw "Release dependency/resource differs from reviewed payload: $($entry.path)" }
}
# Built from this revision, like the executable. Keep all external resources pinned.
$toastPath = Join-Path $PublishDirectory 'ToastGlass.dll'
$toastPe = Read-NativeReleasePe $toastPath
$toast = [pscustomobject]@{ Name='ToastGlass.dll'; Bytes=(Get-Item -LiteralPath $toastPath).Length; SHA256=(Get-FileHash -LiteralPath $toastPath -Algorithm SHA256).Hash; PE=$toastPe }
$actualDependencies = @($files | Where-Object { $_.FullName -ine $toastPath -and -not $_.FullName.Equals($exe,[StringComparison]::OrdinalIgnoreCase) } | ForEach-Object { [IO.Path]::GetRelativePath($PublishDirectory, $_.FullName).Replace('\','/') })
if ($actualDependencies.Count -ne $seen.Count -or @($actualDependencies | Where-Object { -not $seen.Contains($_) }).Count) { throw 'Release contains extra/missing dependencies or resource assets.' }
$required = @('HaloBattery.exe','hidapi.dll','hidapi-LICENSE-bsd.txt','libSkiaSharp.dll','libHarfBuzzSharp.dll',
    'HaloBattery.pri','HaloBattery.UI.pri','Microsoft.UI.Xaml.Controls.pri','Microsoft.ui.xaml.dll',
    'Microsoft.WindowsAppRuntime.dll','Microsoft.WindowsAppRuntime.Insights.Resource.dll')
foreach ($name in $required) { if (-not (Test-Path -LiteralPath (Join-Path $PublishDirectory $name) -PathType Leaf)) { throw "Missing release dependency/resource: $name" } }
$hidHash = (Get-FileHash -LiteralPath (Join-Path $PublishDirectory 'hidapi.dll') -Algorithm SHA256).Hash
if ($hidHash -cne '6D537BC7BFE05AA947177A036309D9C00FA6AB57C28284F9C539F27982B4D627') { throw 'Release HIDAPI differs from reviewed patched hidapi 0.15.0 (windows-lifetime.patch, upstream #133 and thread-local error fix).' }
foreach ($extension in @('.ttf','.mui','.gz','.xbf')) { if (-not @($files | Where-Object Extension -IEQ $extension).Count) { throw "Missing release resource family: $extension" } }
$dependencyChecks = [Collections.Generic.List[object]]::new()
foreach ($name in @('HaloBattery.Core','HaloBattery.Tray')) {
    $projectPath = Join-Path $repository "src/$name/$name.csproj"
    [xml]$project = [IO.File]::ReadAllText($projectPath)
    if (@($project.SelectNodes('//UseWinUI') | Where-Object { $_.InnerText -match '(?i)^\s*true\s*$' }).Count -or
        @($project.SelectNodes('//PackageReference') | Where-Object { $_.Include -match '(?i)^(Microsoft\.WindowsAppSDK|Microsoft\.UI\.Xaml|WinRT\.Runtime)' }).Count) { throw "$name references WinUI/AppSDK." }
    $transitive = 'not requested'
    if ($BuildRoot) {
        $asset = Join-Path ([IO.Path]::GetFullPath($BuildRoot)) "obj/$name/project.assets.json"
        $json = [IO.File]::ReadAllText($asset) | ConvertFrom-Json -AsHashtable
        $forbidden = @($json.libraries.Keys | Where-Object { $_ -match '(?i)^(Microsoft\.WindowsAppSDK|Microsoft\.WindowsAppRuntime|Microsoft\.UI\.Xaml|WinRT\.Runtime)(/|\.|$)' })
        foreach ($target in $json.targets.Values) { foreach ($library in $target.Values) {
            foreach ($section in @('compile','runtime','runtimeTargets')) { if ($library.ContainsKey($section)) {
                $forbidden += @($library[$section].Keys | Where-Object { [IO.Path]::GetFileName($_) -match '(?i)^(Microsoft\.UI\.Xaml|Microsoft\.WindowsAppRuntime|WinRT\.Runtime).*\.dll$' })
            } }
        } }
        if ($forbidden.Count) { throw "$name has forbidden transitive managed inputs: $($forbidden -join ', ')" }
        $transitive = 'checked project.assets.json'
    }
    $dependencyChecks.Add([pscustomobject]@{ Project = $name; UseWinUI = $false; ForbiddenDirectReferences = 0; Transitive = $transitive })
}
$receipt = [pscustomobject]@{ ToastGlass = $toast; Schema = 1; Passed = $true; Version = $version; PublishDirectory = $PublishDirectory;
    Exe = [pscustomobject]@{ Name = 'HaloBattery.exe'; Bytes = (Get-Item -LiteralPath $exe).Length; SHA256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash; PE = $pe };
    HidSHA256 = $hidHash; ExecutableCount = 1; FileCount = $files.Count; TotalBytes = ($files | Measure-Object Length -Sum).Sum;
    ForbiddenFiles = @(); PinnedDependencyResourceFiles = $seen.Count; DependencyChecks = $dependencyChecks.ToArray(); WhatsNew = $whatsNew; VendorRuntimeClosure = 'Pinned self-contained WindowsAppSDK payload retained; no guessed DLL pruning.' }
if ($ReceiptPath) {
    $ReceiptPath = [IO.Path]::GetFullPath($ReceiptPath)
    Assert-NoReleaseLink $ReceiptPath
    if ([IO.Path]::GetExtension($ReceiptPath) -ine '.json' -or $ReceiptPath.StartsWith($PublishDirectory+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $ReceiptPath)) { throw 'Use a fresh JSON receipt outside the publication directory.' }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($ReceiptPath)) | Out-Null
    $encoded = [Text.UTF8Encoding]::new($false).GetBytes(($receipt | ConvertTo-Json -Depth 7))
    $output = [IO.File]::Open($ReceiptPath,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
    try { $output.Write($encoded,0,$encoded.Length) } finally { $output.Dispose() }
}
$receipt
