# Stage the repository-pinned patched HIDAPI. No network or installation; stages only into the explicit destination.
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$DestinationDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repository = Split-Path -Parent $PSScriptRoot
$source = if ($env:HALOBATTERY_HIDAPI_PATH) { [IO.Path]::GetFullPath($env:HALOBATTERY_HIDAPI_PATH) } else { Join-Path $repository 'native/hidapi/bin/win-x64/hidapi.dll' }
$expected = '6D537BC7BFE05AA947177A036309D9C00FA6AB57C28284F9C539F27982B4D627'
if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Missing pinned patched HIDAPI: $source" }
if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -cne $expected) { throw 'Refusing HIDAPI: reviewed patched hash does not match.' }
$directory = [IO.Path]::GetFullPath($DestinationDirectory)
if ($directory.TrimEnd('\','/') -eq [IO.Path]::GetPathRoot($directory).TrimEnd('\','/')) { throw 'Use a dedicated staging directory, not a volume root.' }
function Assert-NoLink([string]$Path) {
    for ($cursor=$Path; $cursor; $cursor=[IO.Path]::GetDirectoryName($cursor)) {
        $item=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
        if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "HIDAPI staging cannot traverse links: $cursor" }
    }
}
Assert-NoLink $directory
foreach ($name in @('hidapi.dll','hidapi-LICENSE-bsd.txt')) { Assert-NoLink (Join-Path $directory $name) }
[IO.Directory]::CreateDirectory($directory) | Out-Null
$dllPath = Join-Path $directory 'hidapi.dll'
if ($source -ine $dllPath) { Copy-Item -LiteralPath $source -Destination $dllPath -Force }
if ((Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash -cne $expected) { throw 'Staged HIDAPI checksum mismatch.' }
Copy-Item -LiteralPath (Join-Path $repository 'native/hidapi/LICENSE-bsd.txt') -Destination (Join-Path $directory 'hidapi-LICENSE-bsd.txt') -Force
Write-Output $dllPath
