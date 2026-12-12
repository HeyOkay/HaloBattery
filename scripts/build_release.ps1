#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$IntermediateDirectory,
    [Parameter(Mandatory)][string]$ToolchainCache,
    [string]$PackagesDirectory,
    [ValidateSet('stable','pre-release')][string]$Channel = 'stable',
    [string]$CommitSha,
    [string]$CompilerPath,
    [switch]$PublishOnly,
    [switch]$RequireInstaller
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $PackagesDirectory) {
    $PackagesDirectory = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path (Split-Path $PSScriptRoot -Parent) '.build/packages' }
}
foreach ($path in @($PublishDirectory,$OutputDirectory,$IntermediateDirectory,$ToolchainCache,$PackagesDirectory)) {
    $full = [IO.Path]::GetFullPath($path)
    if ($full.TrimEnd('\','/') -eq [IO.Path]::GetPathRoot($full).TrimEnd('\','/')) { throw 'Use a dedicated release directory, not a volume root.' }
    for ($cursor=$full; $cursor; $cursor=[IO.Path]::GetDirectoryName($cursor)) {
        $item=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked release path: $cursor" }
    }
}
$environmentBefore = @{}
foreach ($entry in Get-ChildItem Env: | Where-Object Name -Like 'HALOBATTERY_*') { $environmentBefore[$entry.Name] = $entry.Value }
foreach ($name in $environmentBefore.Keys) { [Environment]::SetEnvironmentVariable($name,$null,'Process') }
$logs = [Collections.Generic.List[string]]::new()
try {
    [IO.Directory]::CreateDirectory([IO.Path]::GetFullPath($OutputDirectory)) | Out-Null
    # Explicit parameters replace every ambient HALOBATTERY_* override. The
    # publisher sets only its own bounded build-root internally, then restores it.
    & (Join-Path $PSScriptRoot 'build_settings.ps1') -Configuration Release -PublishMode Aot -SelfContained $true -ReleaseChannel $Channel `
        -OutputDirectory $PublishDirectory -IntermediateDirectory $IntermediateDirectory -ToolchainCache $ToolchainCache -PackagesDirectory $PackagesDirectory *>&1 |
        ForEach-Object { if ($_ -is [Management.Automation.ErrorRecord]) { throw $_ }; $line = $_.ToString(); $logs.Add($line); Write-Host $line }
    if ($LASTEXITCODE -ne 0) { throw "NativeAOT publisher failed (exit $LASTEXITCODE)." }
    [IO.File]::WriteAllLines((Join-Path $OutputDirectory 'native-publish.log'),$logs,[Text.UTF8Encoding]::new($false))
    $warnings = @($logs | Where-Object { $_ -match '(?i)\bwarning\s+(?:[A-Z]+\d+|IL[23]\d+)\b' })
    if ($warnings.Count) { throw "NativeAOT publication emitted warnings: $($warnings -join ' | ')" }
    $verified = & (Join-Path $PSScriptRoot 'verify_release_artifact.ps1') -PublishDirectory $PublishDirectory -BuildRoot $IntermediateDirectory -ReceiptPath (Join-Path $OutputDirectory 'publication-verification.json')
    $result = if ($PublishOnly) { $verified } else {
        & (Join-Path $PSScriptRoot 'package_release.ps1') -PublishDirectory $PublishDirectory -OutputDirectory $OutputDirectory -Channel $Channel -CommitSha $CommitSha -CompilerPath $CompilerPath -RequireInstaller:$RequireInstaller
    }
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'release-build-environment.json'),([ordered]@{
        Schema=1; RemovedHaloEnvironmentNames=@($environmentBefore.Keys | Sort-Object); UncontrolledHaloOverridesAtPublishEntry=0;
        PublishedFromCleanExplicitInputs=$true; HidOverrideUsed=$false; NativeAotWarnings=$warnings; PublishOnly=[bool]$PublishOnly;
        IntermediateDirectory=[IO.Path]::GetFullPath($IntermediateDirectory); PackagesDirectory=[IO.Path]::GetFullPath($PackagesDirectory)
    } | ConvertTo-Json -Depth 4),[Text.UTF8Encoding]::new($false))
    $result
} finally {
    foreach ($entry in @(Get-ChildItem Env: | Where-Object Name -Like 'HALOBATTERY_*')) { [Environment]::SetEnvironmentVariable($entry.Name,$null,'Process') }
    foreach ($entry in $environmentBefore.GetEnumerator()) { [Environment]::SetEnvironmentVariable($entry.Key,$entry.Value,'Process') }
}
