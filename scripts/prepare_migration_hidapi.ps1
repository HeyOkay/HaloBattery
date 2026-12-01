# Fetch the same upstream hidapi version pinned by the Python baseline.
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$DestinationDirectory)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$directory = [IO.Path]::GetFullPath($DestinationDirectory)
[IO.Directory]::CreateDirectory($directory) | Out-Null
$archivePath = Join-Path $directory 'hidapi-win.zip'
$dllPath = Join-Path $directory 'hidapi.dll'
$archiveHash = 'D18C43EC9506A2F6D7FAA9C7E0A342C4B64FBAE521B71B5D4AC0777FD24DDA93'
$dllHash = 'D4C05BA2138CB5259A7F796464B5EAA63B9F8F67BB5CB003F96989244EE01583'

if (-not (Test-Path -LiteralPath $archivePath)) {
    $partial = $archivePath + '.' + [Guid]::NewGuid().ToString('N') + '.part'
    try {
        Invoke-WebRequest -Uri 'https://github.com/libusb/hidapi/releases/download/hidapi-0.15.0/hidapi-win.zip' -OutFile $partial
        if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash -cne $archiveHash) {
            throw 'The downloaded hidapi archive differs from the reviewed pin.'
        }
        [IO.File]::Move($partial, $archivePath)
    }
    finally {
        if (Test-Path -LiteralPath $partial) { Remove-Item -LiteralPath $partial }
    }
}
if ((Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -cne $archiveHash) {
    throw 'The existing hidapi archive differs from the reviewed pin.'
}
if (-not (Test-Path -LiteralPath $dllPath)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($archivePath)
    try {
        $entry = $archive.GetEntry('x64/hidapi.dll')
        if ($null -eq $entry -or $entry.Length -ne 166912) { throw 'Unexpected hidapi x64 payload.' }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dllPath, $false)
    }
    finally { $archive.Dispose() }
}
if ((Get-FileHash -LiteralPath $dllPath -Algorithm SHA256).Hash -cne $dllHash) {
    throw 'The existing hidapi DLL differs from the reviewed x64 pin.'
}
Write-Output $dllPath
