# Stage the repository-pinned patched HIDAPI. No network, installation or D:/Dev mutation.
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$DestinationDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = Split-Path -Parent $PSScriptRoot
$source = if ($env:HALOBATTERY_HIDAPI_PATH) { [IO.Path]::GetFullPath($env:HALOBATTERY_HIDAPI_PATH) } else { Join-Path $repository 'native/hidapi/bin/win-x64/hidapi.dll' }
$expected = '73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2'
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing pinned patched HIDAPI: $source" }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -cne $expected) { throw 'Refusing HIDAPI: reviewed patched hash does not match.' }
$directory = [IO.Path]::GetFullPath($DestinationDirectory)
$globalDependencyRoot = [IO.Path]::GetFullPath('D:\Dev').TrimEnd([IO.Path]::DirectorySeparatorChar)
if ($directory.Equals($globalDependencyRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $directory.StartsWith($globalDependencyRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Use an isolated staging directory; replacing global D:/Dev dependencies is forbidden.'
}
[IO.Directory]::CreateDirectory($directory) | Out-Null
$dllPath = Join-Path $directory 'hidapi.dll'
if ($source -ine $dllPath) { Copy-Item -LiteralPath $source -Destination $dllPath -Force }
if ((Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash -cne $expected) { throw 'Staged HIDAPI checksum mismatch.' }
Copy-Item -LiteralPath (Join-Path $repository 'native/hidapi/LICENSE-bsd.txt') -Destination (Join-Path $directory 'hidapi-LICENSE-bsd.txt') -Force
Write-Output $dllPath
