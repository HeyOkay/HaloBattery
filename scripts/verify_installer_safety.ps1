#Requires -Version 7.2
# Behavioural check of the production installer's folder guard and legacy cleanup.
#
# Extracts the real Pascal helpers (ExistingInstallDirectoryError, SafeApplicationRoot,
# SafeLegacyTree, the v1.18 PyInstaller runtime guard) and the real [InstallDelete]
# entries from installer/HaloBattery.iss, compiles them with the pinned ISCC into a
# no-uninstall/no-registry fixture setup, and runs that setup silently against
# disposable folders below -Workspace. Nothing outside the fixture root is changed:
# the fixture never reads or writes the real uninstall key, shortcuts or profile.
# Port of HeyOkay/HaloBattery tools/verify_installer_safety.py (449a85f8 #634),
# plus cases for the user-selectable folder's "_internal" guard.
#
# Run: ./scripts/verify_installer_safety.ps1 -CompilerPath <ISCC.exe> -Workspace <dir>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CompilerPath,
    [Parameter(Mandatory)][string]$Workspace,
    [string]$ReportPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (-not $IsWindows) { throw 'The installer fixture requires Windows.' }
$CompilerPath = [IO.Path]::GetFullPath($CompilerPath)
if (-not (Test-Path -LiteralPath $CompilerPath -PathType Leaf)) { throw 'ISCC.exe does not exist.' }

$repository = Split-Path $PSScriptRoot -Parent
$source = [IO.File]::ReadAllText((Join-Path $repository 'installer/HaloBattery.iss')).Replace("`r`n", "`n")
function Get-Section([string]$Start, [string]$End) {
    $first = $source.IndexOf($Start, [StringComparison]::Ordinal)
    if ($first -lt 0) { throw "Installer anchor not found: $Start" }
    $last = $source.IndexOf($End, $first + $Start.Length, [StringComparison]::Ordinal)
    if ($last -lt 0) { throw "Installer anchor not found: $End" }
    return $source.Substring($first, $last - $first)
}
# Production code, unmodified: attribute/link helpers through the legacy runtime guard,
# the relocation guard and the exact [InstallDelete] entries (with their Check: guards).
$helpers = (Get-Section 'function InstallerFileAttributes(' 'function IsInstallProcess(') +
    (Get-Section 'function ExistingInstallDirectoryError(' 'function InstallDirectoryError()')
$installDelete = Get-Section "[InstallDelete]`n" "[UninstallDelete]`n"
$uninstallDelete = Get-Section "[UninstallDelete]`n" "[Code]`n"
if ($uninstallDelete -match '(?m)^Type:\s*filesandordirs') { throw 'Uninstall must not recursively delete any folder: [UninstallDelete] Check functions run at install time.' }
foreach ($required in @('LegacyPythonRuntime(', 'IsPyInstallerRuntime(', 'SafeLegacyCleanup(', 'SafeApplicationRoot(', 'SafeLegacyTree(')) {
    if (-not $helpers.Contains($required)) { throw "Installer helper missing from the extracted code: $required" }
}

# A dedicated, link-free fixture root; evidence is kept on failure.
$Workspace = [IO.Path]::GetFullPath($Workspace).TrimEnd('\', '/')
if ($Workspace -eq [IO.Path]::GetPathRoot($Workspace).TrimEnd('\', '/')) { throw 'Use a dedicated workspace directory, not a volume root.' }
[IO.Directory]::CreateDirectory($Workspace) | Out-Null
for ($cursor = $Workspace; $cursor; $cursor = [IO.Path]::GetDirectoryName($cursor)) {
    $item = Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Linked workspace path: $cursor" }
}
$base = Join-Path $Workspace ('installer-safety-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($base) | Out-Null

$fixture = @"
#define AppExe "HaloBattery.exe"
[Setup]
AppId=HaloBatteryInstallerSafetyFixture
AppName=Halo Battery installer safety fixture
AppVersion=1.0
PrivilegesRequired=lowest
Uninstallable=no
CreateUninstallRegKey=no
UsePreviousAppDir=no
UsePreviousTasks=no
UsePreviousLanguage=no
DirExistsWarning=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableReadyPage=yes
DisableFinishedPage=yes
CloseApplications=no
RestartApplications=no
DefaultDirName=$base\unused
OutputDir=$base
OutputBaseFilename=installer-safety-fixture

$installDelete
[Code]
$helpers
var
  Report: String;

procedure Expect(Condition: Boolean; const Name: String);
begin
  if not Condition then
  begin
    SaveStringToFile(Report, 'fail=' + Name + #13#10, True);
    RaiseException('Installer safety case failed: ' + Name);
  end;
  SaveStringToFile(Report, 'pass=' + Name + #13#10, True);
end;

{ Python verify_installer_safety.py (449a85f8): relocation guard cases. }
procedure DirectoryCases();
var
  Previous, Selected: String;
begin
  Selected := ExpandConstant('{app}');
  Previous := Selected + '-previous';
  Expect(ExistingInstallDirectoryError('', Selected) = '', 'fresh-install');
  Expect(ExistingInstallDirectoryError(Previous, Selected) = '', 'missing-old-folder');
  Expect(ForceDirectories(Previous), 'create-empty-old-folder');
  Expect(ExistingInstallDirectoryError(Previous, Selected) = '', 'empty-old-folder');
  Expect(SaveStringToFile(Previous + '\HaloBattery.exe', '', False), 'create-old-exe');
  Expect(ExistingInstallDirectoryError(Previous, Selected) <> '', 'old-exe-blocks-relocation');
  Expect(ExistingInstallDirectoryError(Previous, Uppercase(Previous) + '\') = '', 'case-and-trailing-backslash-repair');
  Expect(ExistingInstallDirectoryError(Previous + '\', Previous) = '', 'remembered-trailing-backslash-repair');
  Expect(DeleteFile(Previous + '\HaloBattery.exe'), 'remove-old-exe');
  Expect(SaveStringToFile(Previous + '\unins000.exe', '', False), 'create-old-uninstaller');
  Expect(ExistingInstallDirectoryError(Previous, Selected) <> '', 'uninstaller-only-folder-blocks-relocation');
  Expect(DeleteFile(Previous + '\unins000.exe') and RemoveDir(Previous), 'remove-old-folder');
end;

{ Production PrepareToInstall order minus registry lookups and process handling:
  a linked application root or a linked legacy runtime refuses before any deletion. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  Report := ExpandConstant('{param:report}');
  if Report = '' then
  begin
    Result := 'Missing /report.';
    Exit;
  end;
  if ExpandConstant('{param:directorycases|0}') = '1' then
    DirectoryCases();
  if not SafeApplicationRoot() then
    Result := 'Refusing a linked, drive-root or unexpected application directory.'
  else if not SafeLegacyCleanup() then
    Result := 'Refusing to remove linked or unreadable legacy application files.';
  SaveStringToFile(Report, 'prepare=' + Result + #13#10, True);
end;
"@
$fixturePath = Join-Path $base 'installer-safety-fixture.iss'
[IO.File]::WriteAllText($fixturePath, $fixture, [Text.UTF8Encoding]::new($true))
$compile = & $CompilerPath /Q $fixturePath 2>&1
if ($LASTEXITCODE -ne 0) { throw "Installer fixture compile failed (exit $LASTEXITCODE): $($compile -join "`n")" }
$setup = Join-Path $base 'installer-safety-fixture.exe'
if (-not (Test-Path -LiteralPath $setup -PathType Leaf)) { throw 'ISCC did not produce the fixture setup.' }

function Write-Fixture([string]$Path, [string]$Content = 'fixture') {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Content)
}
function New-PyInstallerRuntime([string]$Path) {
    Write-Fixture (Join-Path $Path 'base_library.zip') 'PK'
    Write-Fixture (Join-Path $Path 'python312.dll') 'MZ'
    Write-Fixture (Join-Path $Path 'python3.dll') 'MZ'
    Write-Fixture (Join-Path $Path 'halo/__init__.pyc') 'legacy module'
    Write-Fixture (Join-Path $Path 'settings-ui/HaloBattery.Settings.exe') 'MZ'
}
function New-Junction([string]$Path, [string]$Target) {
    [IO.Directory]::CreateDirectory($Target) | Out-Null
    New-Item -ItemType Junction -Path $Path -Target $Target | Out-Null
    $script:junctions.Add($Path)
}
function Assert-Fixture([bool]$Condition, [string]$Message) { if (-not $Condition) { throw "Installer safety: $Message" } }
function Get-Snapshot([string]$Path) {
    # Content of user files that must survive byte-for-byte (relative path -> text).
    $map = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $Path -Recurse -File -Force -FollowSymlink:$false -ErrorAction SilentlyContinue) {
        $map[[IO.Path]::GetRelativePath($Path, $file.FullName)] = [IO.File]::ReadAllText($file.FullName)
    }
    return $map
}
function Invoke-Fixture([string]$App, [switch]$DirectoryCases) {
    $report = Join-Path $base ([IO.Path]::GetFileName($App) + '.report.txt')
    $log = Join-Path $base ([IO.Path]::GetFileName($App) + '.log')
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/DIR=`"$App`"", "/report=`"$report`"", "/LOG=`"$log`"")
    if ($DirectoryCases) { $arguments += '/directorycases=1' }
    $process = Start-Process -FilePath $setup -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    $lines = if (Test-Path -LiteralPath $report) { @([IO.File]::ReadAllLines($report)) } else { @() }
    $failed = @($lines | Where-Object { $_.StartsWith('fail=') })
    if ($failed.Count) { throw "Installer safety case failed: $($failed -join ', '). Evidence: $base" }
    return [pscustomobject]@{ ExitCode = $process.ExitCode; Lines = $lines; Log = $log }
}

$junctions = [Collections.Generic.List[string]]::new()
$results = [Collections.Generic.List[object]]::new()
$outside = Join-Path $base 'outside'
$userFiles = [ordered]@{ 'config.json' = '{"interval":30}'; 'history.json' = '{"devices":{}}'; 'portable.txt' = ''; 'my notes.txt' = 'user file'; 'iconify/pins.json' = 'pins' }

# 1. v1.18 PyInstaller runtime and update leftovers are removed; user files beside them stay.
#    Also runs the relocation guard cases (fresh install, missing/empty old folder, old exe,
#    case/trailing-backslash repair, uninstaller-only folder).
$app = Join-Path $base 'legacy install'
New-PyInstallerRuntime (Join-Path $app '_internal')
New-PyInstallerRuntime (Join-Path $app '_internal.old')
Write-Fixture (Join-Path $app 'HaloBattery.exe.old') 'MZ'
Write-Fixture (Join-Path $app '.halobattery-update.json') '{}'
foreach ($entry in $userFiles.GetEnumerator()) { Write-Fixture (Join-Path $app $entry.Key) $entry.Value }
$run = Invoke-Fixture $app -DirectoryCases
$expectedCases = @('fresh-install', 'missing-old-folder', 'empty-old-folder', 'old-exe-blocks-relocation', 'case-and-trailing-backslash-repair',
    'remembered-trailing-backslash-repair', 'uninstaller-only-folder-blocks-relocation')
foreach ($case in $expectedCases) { Assert-Fixture ($run.Lines -contains "pass=$case") "relocation case did not pass: $case" }
Assert-Fixture ($run.ExitCode -eq 0) "legacy install setup exited $($run.ExitCode)"
Assert-Fixture (-not (Test-Path -LiteralPath (Join-Path $app '_internal'))) 'the v1.18 _internal runtime was not removed'
Assert-Fixture (-not (Test-Path -LiteralPath (Join-Path $app '_internal.old'))) 'the v1.18 _internal.old backup was not removed'
Assert-Fixture (-not (Test-Path -LiteralPath (Join-Path $app 'HaloBattery.exe.old'))) 'HaloBattery.exe.old was not removed'
Assert-Fixture (-not (Test-Path -LiteralPath (Join-Path $app '.halobattery-update.json'))) 'the update journal was not removed'
foreach ($entry in $userFiles.GetEnumerator()) {
    $path = Join-Path $app $entry.Key
    Assert-Fixture ((Test-Path -LiteralPath $path) -and [IO.File]::ReadAllText($path) -ceq $entry.Value) "user file changed: $($entry.Key)"
}
$results.Add([ordered]@{ Case = 'legacy-runtime-removed'; RelocationCases = $expectedCases })

# 2. A user's own "_internal" (no PyInstaller markers) and a partial look-alike stay intact.
$app = Join-Path $base 'unrelated internal'
Write-Fixture (Join-Path $app '_internal/notes.txt') 'mine'
Write-Fixture (Join-Path $app '_internal/sub/data.txt') 'also mine'
Write-Fixture (Join-Path $app '_internal.old/base_library.zip') 'only one marker'
Write-Fixture (Join-Path $app '_internal.old/readme.txt') 'keep'
$before = Get-Snapshot $app
$run = Invoke-Fixture $app
Assert-Fixture ($run.ExitCode -eq 0) "unrelated _internal setup exited $($run.ExitCode)"
$after = Get-Snapshot $app
Assert-Fixture (($before | ConvertTo-Json) -ceq ($after | ConvertTo-Json)) 'a non-PyInstaller _internal/_internal.old was modified'
$results.Add([ordered]@{ Case = 'unrelated-internal-kept'; Files = $before.Count })

# 3. A user's own "_internal" containing a link neither blocks setup nor is followed.
$app = Join-Path $base 'unrelated linked internal'
Write-Fixture (Join-Path $app '_internal/notes.txt') 'mine'
$target = Join-Path $outside 'user-target'
Write-Fixture (Join-Path $target 'sentinel.txt') 'outside'
New-Junction (Join-Path $app '_internal/link') $target
$run = Invoke-Fixture $app
Assert-Fixture ($run.ExitCode -eq 0) "unrelated linked _internal setup exited $($run.ExitCode)"
Assert-Fixture ([IO.File]::ReadAllText((Join-Path $app '_internal/notes.txt')) -ceq 'mine') 'unrelated _internal changed'
Assert-Fixture ([IO.File]::ReadAllText((Join-Path $target 'sentinel.txt')) -ceq 'outside') 'a link target outside the install changed'
$results.Add([ordered]@{ Case = 'unrelated-linked-internal-kept' })

# 4. A PyInstaller runtime containing a link refuses setup before any deletion.
$app = Join-Path $base 'linked legacy runtime'
New-PyInstallerRuntime (Join-Path $app '_internal')
$target = Join-Path $outside 'runtime-target'
Write-Fixture (Join-Path $target 'sentinel.txt') 'outside'
New-Junction (Join-Path $app '_internal/link') $target
Write-Fixture (Join-Path $app 'HaloBattery.exe.old') 'MZ'
$run = Invoke-Fixture $app
Assert-Fixture ($run.ExitCode -ne 0) 'setup removed files from a legacy runtime that contains a link'
Assert-Fixture ($run.Lines -contains 'prepare=Refusing to remove linked or unreadable legacy application files.') 'linked legacy runtime was not refused by PrepareToInstall'
Assert-Fixture (Test-Path -LiteralPath (Join-Path $app '_internal/base_library.zip')) 'linked legacy runtime was modified'
Assert-Fixture (Test-Path -LiteralPath (Join-Path $app 'HaloBattery.exe.old')) 'refused setup still deleted update leftovers'
Assert-Fixture ([IO.File]::ReadAllText((Join-Path $target 'sentinel.txt')) -ceq 'outside') 'a link target outside the install changed'
$results.Add([ordered]@{ Case = 'linked-legacy-runtime-refused'; ExitCode = $run.ExitCode })

# 5. "_internal" that is itself a link to a PyInstaller-looking folder is never followed or deleted.
$app = Join-Path $base 'internal is a link'
[IO.Directory]::CreateDirectory($app) | Out-Null
$target = Join-Path $outside 'linked-runtime'
New-PyInstallerRuntime $target
New-Junction (Join-Path $app '_internal') $target
$run = Invoke-Fixture $app
Assert-Fixture ($run.ExitCode -eq 0) "linked _internal setup exited $($run.ExitCode)"
Assert-Fixture (Test-Path -LiteralPath (Join-Path $app '_internal')) 'the _internal link was removed'
Assert-Fixture (Test-Path -LiteralPath (Join-Path $target 'base_library.zip')) 'the link target was modified'
Assert-Fixture (Test-Path -LiteralPath (Join-Path $target 'halo/__init__.pyc')) 'the link target was modified'
$results.Add([ordered]@{ Case = 'internal-link-not-followed' })

$summary = [ordered]@{
    Passed = $true
    Execution = 'Production Pascal helpers and [InstallDelete] entries in a no-uninstall/no-registry fixture setup'
    Compiler = $CompilerPath
    Cases = $results
}
if ($ReportPath) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($ReportPath), ($summary | ConvertTo-Json -Depth 6), [Text.UTF8Encoding]::new($false)) }
# Remove links first (never recursing through them), then the disposable fixture root.
foreach ($link in $junctions) { [IO.Directory]::Delete($link, $false) }
Remove-Item -LiteralPath $base -Recurse -Force
$summary | ConvertTo-Json -Depth 6
