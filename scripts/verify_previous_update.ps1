#Requires -Version 7.4
# Run in a read-only build job, before the final release artifact is uploaded.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$AssetsDirectory,
    [switch]$Preview
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows) { throw 'The Windows PowerShell update handoff requires Windows.' }
$repo = 'HeyOkay/HaloBattery'
$project = [xml](Get-Content -LiteralPath "$PSScriptRoot/../Directory.Build.props" -Raw)
$version = $project.SelectSingleNode('/Project/PropertyGroup/HaloBatteryReleaseVersion').InnerText
if ($version -cnotmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version.' }
$assets = (Resolve-Path -LiteralPath $AssetsDirectory).ProviderPath
$zips = @(Get-ChildItem -LiteralPath $assets -File -Filter '*.zip')
if ($zips.Count -ne 1) { throw 'Expected exactly one candidate ZIP.' }
$zip = $zips[0]
$suffix = if ($Preview) { '(?:-pre-[0-9a-f]{7}|-signpath-test)?' } else { '' }
if ($zip.Name -cnotmatch "^HaloBattery-$([regex]::Escape($version))$suffix\.zip$") { throw "Unexpected candidate $($zip.Name)" }
$hash = (Get-FileHash -LiteralPath $zip.FullName).Hash.ToLowerInvariant()
$sums = Get-Content -LiteralPath "$assets/SHA256SUMS.txt"
if ($sums -notcontains "$hash *$($zip.Name)") { throw 'Candidate SHA-256 mismatch.' }

$latest = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/latest" -TimeoutSec 30 -MaximumRetryCount 2
if ($latest.draft -or $latest.prerelease -or -not $latest.immutable -or $latest.tag_name -cnotmatch '^v(\d+\.\d+\.\d+)$') {
    throw 'Expected an immutable published stable baseline.'
}
$prior = $Matches[1]
if ([version]$version -lt [version]$prior -or (!$Preview -and [version]$version -eq [version]$prior)) {
    throw "Candidate $version must advance the previous stable release $prior."
}
$previousName = "HaloBattery-$prior.zip"
$previous = @($latest.assets | Where-Object name -CEQ $previousName)
$url = "https://github.com/$repo/releases/download/v$prior/$previousName"
if ($previous.Count -ne 1 -or $previous[0].browser_download_url -cne $url -or
    $previous[0].digest -cnotmatch '^sha256:([a-f0-9]{64})$') { throw "Missing trusted ZIP for v$prior." }
$previousHash = $Matches[1]
$run = [IO.Directory]::CreateTempSubdirectory('halo-upgrade-').FullName
Write-Host "Previous stable v$prior -> $($zip.Name) ($hash). Sandbox: $run"
$baseline = Join-Path $run $previousName
Invoke-WebRequest -Uri $url -OutFile $baseline -TimeoutSec 150 -MaximumRetryCount 2
if ((Get-FileHash -LiteralPath $baseline).Hash -ne $previousHash) { throw 'Previous stable ZIP digest mismatch.' }
[IO.Compression.ZipFile]::ExtractToDirectory($baseline, "$run/installed")
$app = Join-Path $run 'installed\HaloBattery'
$exe = Join-Path $app 'HaloBattery.exe'
if ([version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne [version]"$prior.0") { throw 'Previous EXE version mismatch.' }

# The shipped NativeAOT EXE has no endpoint for injecting an unpublished offer.
# Build its updater from the same immutable tag, outside the candidate checkout.
git clone --quiet --depth 1 --no-checkout --branch "v$prior" "https://github.com/$repo.git" "$run/tag"
if ($LASTEXITCODE) { throw "Cannot fetch v$prior." }
git -C "$run/tag" checkout HEAD -- src/HaloBattery.Core/Updates
if ($LASTEXITCODE) { throw 'Cannot read previous updater sources.' }
Write-Host "Updater source: $(git -C "$run/tag" rev-parse HEAD)"
$source = New-Item -ItemType Directory -Path "$run/host"
Copy-Item -Path "$run/tag/src/HaloBattery.Core/Updates/*.cs" -Destination $source
Copy-Item -LiteralPath "$PSScriptRoot/../tests/qa/PreviousUpdateHost.cs" -Destination $source

# Alter only the test restart destination's launch options. Exercise the original
# installer, PowerShell transaction and quoting. No hardware or normal user profile.
$command = Join-Path $source 'UpdateCommandLine.cs'
$line = Get-Content -LiteralPath $command -Raw
$marker = '"--profile-dir "'
if ([regex]::Matches($line, [regex]::Escape($marker)).Count -ne 1) { throw 'Review the previous release restart contract.' }
$line.Replace($marker, '"--demo-tray --run-for 3 --report restarted.json --profile-dir "') |
    Set-Content -LiteralPath $command -Encoding utf8NoBOM
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AllowUnsafeBlocks>true</AllowUnsafeBlocks>
    <UseAppHost>true</UseAppHost>
  </PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath "$source/HaloBattery.csproj"
dotnet build "$source/HaloBattery.csproj" -c Release -o "$run/driver" --source "$source" --nologo
if ($LASTEXITCODE) { throw "Could not compile the updater from v$prior." }
# Verify the original NativeAOT application starts from the published ZIP before
# substituting the test host. The second smoke report must come from the runner.
$old = Start-Process -FilePath $exe -WorkingDirectory $app -WindowStyle Hidden -PassThru -ArgumentList @(
    '--demo-tray','--run-for','2','--report','previous.json','--profile-dir','.'
)
if (!$old.WaitForExit(30000) -or $old.ExitCode -ne 0) { throw 'Previous application did not exit cleanly.' }
$before = Get-Content -LiteralPath "$app\previous.json" -Raw | ConvertFrom-Json
if ($before.ElapsedSeconds -lt 1 -or $before.Errors.Count) { throw "Previous application failed: $($before.Errors)" }
if (Test-Path -LiteralPath "$app\restarted.json") { throw 'Unexpected restart report in previous installation.' }
foreach ($name in 'HaloBattery.dll','HaloBattery.deps.json','HaloBattery.runtimeconfig.json','HaloBattery.exe') {
    Copy-Item -LiteralPath "$run/driver/$name" -Destination $app -Force
}
$sentinels = @{ 'config.json'='{"language":"en","update_auto":false}'; 'history.json'='{}'; 'portable.txt'=''; 'unrelated.txt'='keep' }
foreach ($name in $sentinels.Keys) { [IO.File]::WriteAllText("$app\$name", $sentinels[$name]) }
& $exe $prior $version $zip.FullName $hash
if ($LASTEXITCODE) { throw "Previous updater failed before handoff ($LASTEXITCODE)." }

$journal = Join-Path $app '.halobattery-update.json'
$report = Join-Path $app 'restarted.json'
# Don't open the journal during the swap. A reader without delete sharing
# could cause the very File.Replace failure that this test is meant to detect.
$deadline = [DateTime]::UtcNow.AddSeconds(90)
while (![IO.File]::Exists($report) -and [DateTime]::UtcNow -lt $deadline) {
    Start-Sleep -Milliseconds 250
}
$record = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
if ($record.state -ne 'installed') { throw "Update did not commit ($($record.state)). Inspect $journal" }
if (![IO.File]::Exists($report)) { throw 'Installed candidate did not finish its demo restart.' }

# Report creation and closing the file are distinct operations.
$smoke = $null
for ($i=0; $i -lt 10 -and !$smoke; $i++) {
    try { $smoke = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json }
    catch { if ($i -eq 9) { throw } }
    if (!$smoke) { Start-Sleep -Milliseconds 100 }
}
if ($smoke.ElapsedSeconds -lt 2 -or $smoke.Errors.Count) { throw "Candidate startup failed: $($smoke.Errors)" }
if ($record.version -cne $version -or $record.archiveSha256 -ne $hash -or
    $record.newExeSha256 -ne (Get-FileHash -LiteralPath $exe).Hash -or
    [version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion -ne [version]"$version.0") {
    throw 'Installed EXE or update journal does not match the candidate.'
}
foreach ($name in $sentinels.Keys) {
    if ([IO.File]::ReadAllText("$app\$name") -cne $sentinels[$name]) { throw "Changed user file: $name" }
}
# Compare to the original archive, independent of the installer's own file list.
$reader = [IO.Compression.ZipFile]::OpenRead($zip.FullName)
try {
    $count = 0
    foreach ($entry in $reader.Entries) {
        if (!$entry.Name) { continue }
        $relative = $entry.FullName.Replace('\','/')
        if (!$relative.StartsWith('HaloBattery/') -or $relative.Split('/') -contains '..') { throw "Unexpected path $relative" }
        $stream = $entry.Open()
        try { $expected = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ((Get-FileHash -LiteralPath "$run/installed/$relative").Hash -ne $expected) { throw "Update mismatch: $relative" }
        $count++
    }
    if (!$count -or $count -ne $record.files.Count) { throw 'Update journal file count mismatch.' }
} finally { $reader.Dispose() }
if ((Get-FileHash -LiteralPath $zip.FullName).Hash -ne $hash) { throw 'Candidate ZIP changed during the test.' }
Write-Host "PASS v$prior -> $($zip.Name): $count files, SHA-256, journal, restart and user data."
