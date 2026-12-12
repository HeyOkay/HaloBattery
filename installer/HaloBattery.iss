; Inno Setup script for HaloBattery-<version>-setup.exe.
;
; Build only from the validated, self-contained NativeAOT publication:
;   iscc /DAppVersion=2.0.0 /DSourceDir=D:\publish installer\HaloBattery.iss
; No Python or external .NET runtime is installed or required.
;
; Per-user install, no admin prompt: the user chooses a writable app folder
; (default %LOCALAPPDATA%\Programs\HaloBattery). Repairs and upgrades reuse it;
; relocation requires uninstalling first. The folder must stay writable, so the
; in-app updater can keep replacing the files.
; Registry: the uninstall entry (Settings > Apps) under HKCU, and the optional
; "Start with Windows" value under HKCU\...\Run - the same value the app's own
; menu toggle writes. Uninstall removes both (the Run value only if it points at this
; install, not at a portable copy elsewhere), the app's notification registration,
; and asks before deleting the settings in %APPDATA%\HaloBattery.

#ifndef AppVersion
  #error Pass the version: iscc /DAppVersion=1.2.3 installer\HaloBattery.iss
#endif
#if (Ver & 0xFFFFFF00) != (EncodeVer(6, 7, 4) & 0xFFFFFF00)
  #error Use the pinned Inno Setup 6.7.4 compiler from scripts/get_inno.ps1.
#endif
#ifndef SourceDir
  #error Pass SourceDir pointing to the validated single-EXE NativeAOT publication.
#endif
#ifdef IsolatedVerification
  #ifndef SandboxDir
    #error IsolatedVerification requires an exact absolute D: SandboxDir.
  #endif
#endif

#define AppName "Halo Battery"
#define AppExe "HaloBattery.exe"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
; Never change AppId: it is how setup finds an existing install to upgrade.
AppId={{1E3A3904-9F39-4150-82EA-25D23968E2D6}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=HaloBattery contributors
AppPublisherURL=https://github.com/HeyOkay/HaloBattery
AppSupportURL=https://github.com/HeyOkay/HaloBattery/issues
AppUpdatesURL=https://github.com/HeyOkay/HaloBattery/releases
VersionInfoVersion={#AppVersion}
VersionInfoProductName=HaloBattery
VersionInfoProductVersion={#AppVersion}
PrivilegesRequired=lowest
#ifdef IsolatedVerification
; Local/CI verification uses the real payload and uninstall engine, but never
; creates a real uninstall key, shortcuts, autostart or profile registrations.
DefaultDirName={#SandboxDir}
DisableDirPage=yes
CreateUninstallRegKey=no
VersionInfoDescription=HaloBattery isolated verification (no registry)
UsePreviousAppDir=no
UsePreviousGroup=no
UsePreviousTasks=no
UsePreviousLanguage=no
UsePreviousSetupType=no
UsePreviousUserInfo=no
#else
DefaultDirName={localappdata}\Programs\HaloBattery
DisableDirPage=no
UsePreviousAppDir=yes
#endif
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#AppExe}
SetupIconFile=..\assets\halo.ico
LicenseFile=..\LICENSE
#ifdef OutputDirectory
OutputDir={#OutputDirectory}
#else
OutputDir=..\dist
#endif
#ifdef IsolatedVerification
OutputBaseFilename=HaloBattery-{#AppVersion}-isolated-setup
#else
OutputBaseFilename=HaloBattery-{#AppVersion}-setup
#endif
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; PrepareToInstall requests a path-scoped graceful session close and verifies
; process exit. Never use forced termination or affect another portable copy.
CloseApplications=no
#ifdef SignedUninstallerCache
; The token-free CI compiler reuses a separately verified, externally signed
; cache. Inno embeds this signature in uninstallers and temporary setup copies.
; No signing command or credential is passed to the compiler.
#ifdef SignedInnoHelper
; Only the independently pinned, append-only patched private Setup.e32 template
; differs from the vendor compiler data. Keep all other ISSig checks enabled.
DisablePrecompiledFileVerifications=setup
#else
  #error Signed cache builds require the verified signed Inno helper.
#endif
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerCache}
#endif

#ifndef IsolatedVerification
[Tasks]
Name: "autostart"; Description: "Start Halo Battery when I sign in to Windows"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
#endif

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

#ifndef IsolatedVerification
[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "HaloBattery"; ValueData: """{app}\{#AppExe}"""; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent
#endif

[InstallDelete]
; v1.18.0 ships its Python runtime and modules only inside this app-owned folder.
; Do not delete *.py or generic source/tools directories at the install root:
; portable users can keep their own unrelated files beside HaloBattery.exe.
; The user chooses the install folder, so "_internal" may be someone else's
; folder: it is removed only when it is unmistakably the v1.18 PyInstaller
; runtime (base_library.zip and python3*.dll, no links), see LegacyPythonRuntime.
Type: filesandordirs; Name: "{app}\_internal"; Check: LegacyPythonRuntime('_internal')
; Setup lays down a known-good copy, so an in-app update's leftovers are no longer
; needed: the backups the updater moved aside and its recovery record. Left in place
; they block every later in-app update. Exact names only; user files stay.
Type: files; Name: "{app}\HaloBattery.exe.old"
Type: filesandordirs; Name: "{app}\_internal.old"; Check: LegacyPythonRuntime('_internal.old')
Type: files; Name: "{app}\.halobattery-update.json"

[UninstallDelete]
; Files installed by [Files] are uninstalled from the log. User data
; (portable.txt, config/history, iconify and settings-window.json) stays at {app}.
; Never recursively delete the install root: it can contain the user's own files.
; v2 never creates "_internal" (setup already removed a v1.18 runtime above), and
; [UninstallDelete] Check functions run at install time, so no recursive entry here.
Type: dirifempty; Name: "{app}"

[Code]
const
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{1E3A3904-9F39-4150-82EA-25D23968E2D6}_is1';

{ Every version shares the AppId, so there is only ever one install, one folder and one
  uninstall entry: a newer or the same version upgrades or repairs it in place. An older
  setup asks first; silent (/VERYSILENT) it refuses with exit code 1 unless /ALLOWDOWNGRADE
  is given. The installed version is read from the uninstall entry, which the app keeps
  current after an in-app update. }
function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
      Result := True;
end;

function InitializeSetup(): Boolean;
var
  Installed: String;
  Have, Want: Int64;
begin
  Result := True;
#ifdef IsolatedVerification
  { The verification build must not inspect a real installed version. }
  Exit;
#endif
  if not RegQueryStringValue(HKCU, UninstallKey, 'DisplayVersion', Installed) then
    Exit;
  if not (StrToVersion(Installed, Have) and StrToVersion('{#AppVersion}', Want)) then
    Exit;
  if ComparePackedVersion(Have, Want) <= 0 then
    Exit;
  if WizardSilent then
  begin
    Result := HasParam('/ALLOWDOWNGRADE');
    if not Result then
      Log('Halo Battery ' + Installed + ' is installed; not downgrading to {#AppVersion} without /ALLOWDOWNGRADE');
  end
  else
    Result := MsgBox('Halo Battery ' + Installed + ' is installed, which is newer than {#AppVersion}.' + #13#10 +
                     'Replace it with the older version? Your settings are kept.',
                     mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
end;

{ Do not move a registered install: its old uninstall log, shortcuts and running
  copy would otherwise be left behind. Also enforce this for silent /DIR runs.
  Ported from HeyOkay/HaloBattery 7e2fd0b2 (#631) and 449a85f8 (#634). }
function ExistingInstallDirectoryError(Previous, Selected: String): String;
begin
  Result := '';
  { A stale registry entry must not strand users on a deleted/disconnected path.
    Keep the guard for a repairable install with only its uninstaller left. }
  if Previous = '' then
    Exit;
  if not FileExists(AddBackslash(Previous) + '{#AppExe}') and
     not FileExists(AddBackslash(Previous) + 'unins000.exe') then
    Exit;
  if CompareText(RemoveBackslashUnlessRoot(ExpandFileName(Selected)),
                 RemoveBackslashUnlessRoot(ExpandFileName(Previous))) <> 0 then
    Result := 'Halo Battery is already installed in ' + Previous + '.' + #13#10 +
      'Use that folder to update or repair. To change folders, uninstall first and keep your settings.';
end;

function InstallDirectoryError(): String;
var
  Previous: String;
begin
  Result := '';
#ifdef IsolatedVerification
  { The verification build must not inspect a real installed location. }
  Exit;
#endif
  Previous := '';
  RegQueryStringValue(HKCU, UninstallKey, 'InstallLocation', Previous);
  if Previous = '' then
    RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: App Path', Previous);
  Result := ExistingInstallDirectoryError(Previous, ExpandConstant('{app}'));
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorText: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  ErrorText := InstallDirectoryError();
  Result := ErrorText = '';
  if not Result then
    MsgBox(ErrorText, mbError, MB_OK);
end;

{ Unique zero-length probe: never overwrite an existing user file.
  https://learn.microsoft.com/windows/win32/api/fileapi/nf-fileapi-gettempfilenamew }
function InstallerTempFile(Path, Prefix: String; Unique: Cardinal; FileName: String): Cardinal;
  external 'GetTempFileNameW@kernel32.dll stdcall';

function WritableInstallDirectoryError(): String;
var
  Probe, Directory: String;
begin
  Directory := ExpandConstant('{app}');
  Result := 'Choose a folder you can write to without administrator permission. ' +
    'Halo Battery needs this access for in-app updates.';
  if not ForceDirectories(Directory) then
    Exit;
  Probe := StringOfChar(#0, 260);
  if InstallerTempFile(Directory, 'hbu', 0, Probe) = 0 then
    Exit;
  SetLength(Probe, Pos(#0, Probe) - 1);
  if not DeleteFile(Probe) then
    Exit;
  Result := '';
end;

{ Native handle types follow the installer bitness, including 32-bit setup on
  64-bit Windows. DWORD process IDs and buffer lengths remain 32-bit.
  Sources:
  https://jrsoftware.org/ishelp/topic_scriptdll.htm
  https://learn.microsoft.com/windows/win32/api/psapi/nf-psapi-enumprocesses
  https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-queryfullprocessimagenamew }
type
  TProcessIds = array of Cardinal;
  TClosingProcess = record
    Handle: THandle;
    Id: Cardinal;
  end;
  TClosingProcesses = array of TClosingProcess;
  TClosingWindow = record
    Handle: THandle;
    ProcessIndex: Integer;
  end;
  TClosingWindows = array of TClosingWindow;

var
  ClosingProcesses: TClosingProcesses;
  ClosingWindows: TClosingWindows;

function InstallerEnumProcesses(var FirstId: Cardinal; BufferBytes: Cardinal;
  var BytesUsed: Cardinal): BOOL;
  external 'K32EnumProcesses@kernel32.dll stdcall';
function InstallerOpenProcess(Access: Cardinal; Inherit: BOOL; Id: Cardinal): THandle;
  external 'OpenProcess@kernel32.dll stdcall';
function InstallerQueryImage(Process: THandle; Flags: Cardinal; Image: String;
  var Characters: Cardinal): BOOL;
  external 'QueryFullProcessImageNameW@kernel32.dll stdcall';
function InstallerWait(Process: THandle; Milliseconds: Cardinal): Cardinal;
  external 'WaitForSingleObject@kernel32.dll stdcall';
function InstallerCloseHandle(Process: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';
function InstallerTicks(): Int64;
  external 'GetTickCount64@kernel32.dll stdcall';
function InstallerEnumWindows(Callback: THandle; Extra: LongInt): BOOL;
  external 'EnumWindows@user32.dll stdcall';
function InstallerWindowProcess(Window: THandle; var ProcessId: Cardinal): Cardinal;
  external 'GetWindowThreadProcessId@user32.dll stdcall';
function InstallerWindowClass(Window: THandle; Name: String; Characters: Integer): Integer;
  external 'GetClassNameW@user32.dll stdcall';
function InstallerSendSessionMessage(Window: THandle; MessageId: Cardinal;
  WParam: THandle; LParam: LongInt; Flags, Milliseconds: Cardinal;
  var MessageResult: THandle): LongInt;
  external 'SendMessageTimeoutW@user32.dll stdcall';
function InstallerFileAttributes(const Name: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';
function InstallerLastError(): Cardinal;
  external 'GetLastError@kernel32.dll stdcall';

function SafeApplicationRoot(): Boolean;
var
  AppDir, Cursor, Parent: String;
#ifdef IsolatedVerification
  Expected: String;
#endif
  Attributes, ErrorCode: Cardinal;
begin
  Result := False;
  AppDir := RemoveBackslashUnlessRoot(ExpandFileName(ExpandConstant('{app}')));
  if Length(AppDir) <= 3 then
    Exit;
#ifdef IsolatedVerification
  Expected := RemoveBackslashUnlessRoot(ExpandFileName('{#SandboxDir}'));
  if (CompareText(Copy(Expected, 1, 3), 'D:\') <> 0) or
     (Length(Expected) <= 3) or (CompareText(AppDir, Expected) <> 0) then
    Exit;
#endif
  Cursor := AppDir;
  repeat
    Attributes := InstallerFileAttributes(Cursor);
    if Attributes = $FFFFFFFF then
    begin
      ErrorCode := InstallerLastError();
      if (ErrorCode <> 2) and (ErrorCode <> 3) then
        Exit;
    end
    else if ((Attributes and $400) <> 0) or ((Attributes and $10) = 0) then
      Exit;
    Parent := ExtractFileDir(Cursor);
    if CompareText(Parent, Cursor) = 0 then
      Break;
    Cursor := Parent;
  until Cursor = '';
  Result := True;
end;

function SafeLegacyTree(const Name: String): Boolean;
var
  FindRec: TFindRec;
  Path: String;
  Attributes, ErrorCode: Cardinal;
begin
  Result := False;
  Attributes := InstallerFileAttributes(Name);
  if Attributes = $FFFFFFFF then
  begin
    ErrorCode := InstallerLastError();
    Result := (ErrorCode = 2) or (ErrorCode = 3);
    Exit;
  end;
  if (Attributes and $400) <> 0 then
    Exit;
  if (Attributes and $10) = 0 then
  begin
    Result := True;
    Exit;
  end;
  Result := True;
  if FindFirst(AddBackslash(Name) + '*', FindRec) then
  try
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
      begin
        Path := AddBackslash(Name) + FindRec.Name;
        if ((FindRec.Attributes and $400) <> 0) or
           (((FindRec.Attributes and $10) <> 0) and not SafeLegacyTree(Path)) then
        begin
          Result := False;
          Exit;
        end;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end
  else
  begin
    ErrorCode := InstallerLastError();
    Result := (ErrorCode = 2) or (ErrorCode = 18);
  end;
end;

{ A plain (non-reparse) file directly inside Directory whose name matches Pattern. }
function HasPlainFile(const Directory, Pattern: String): Boolean;
var
  FindRec: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Directory) + Pattern, FindRec) then
  try
    repeat
      if ((FindRec.Attributes and $10) = 0) and ((FindRec.Attributes and $400) = 0) then
      begin
        Result := True;
        Exit;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

{ The install folder is user-selectable, so a folder named "_internal" there is
  not necessarily ours. Only the v1.18 PyInstaller one-folder runtime qualifies:
  a real (non-reparse) directory holding both PyInstaller's base_library.zip and
  a python3*.dll. Anything else is left untouched. }
function IsPyInstallerRuntime(const Path: String): Boolean;
var
  Attributes: Cardinal;
begin
  Result := False;
  Attributes := InstallerFileAttributes(Path);
  if (Attributes = $FFFFFFFF) or ((Attributes and $10) = 0) or ((Attributes and $400) <> 0) then
    Exit;
  Result := HasPlainFile(Path, 'base_library.zip') and HasPlainFile(Path, 'python3*.dll');
end;

{ [InstallDelete] Check: re-evaluated immediately before the recursive delete.
  Never follows links: the application root and the whole tree must be link-free. }
function LegacyPythonRuntime(const Name: String): Boolean;
var
  Path: String;
begin
  Path := ExpandConstant('{app}\' + Name);
  Result := SafeApplicationRoot() and IsPyInstallerRuntime(Path) and SafeLegacyTree(Path);
  if Result then
    Log('Removing the legacy v1.18 Python runtime: ' + Path)
  else if DirExists(Path) then
    Log('Keeping ' + Path + ': not a link-free v1.18 Python runtime.');
end;

{ A legacy runtime that will be deleted must be link-free; an unrelated folder of
  the same name is never deleted, so its contents cannot block setup. }
function SafeLegacyCleanup(): Boolean;
var
  Internal, Backup: String;
begin
  Internal := ExpandConstant('{app}\_internal');
  Backup := ExpandConstant('{app}\_internal.old');
  Result := SafeApplicationRoot() and
    (not IsPyInstallerRuntime(Internal) or SafeLegacyTree(Internal)) and
    (not IsPyInstallerRuntime(Backup) or SafeLegacyTree(Backup));
end;

function IsInstallProcess(Process: THandle): Boolean;
var
  Image: String;
  Characters: Cardinal;
begin
  Result := False;
  Characters := 32768;
  Image := StringOfChar(#0, Characters);
  if not InstallerQueryImage(Process, 0, Image, Characters) then
    Exit;                         { Unknown identity never authorizes an action. }
  SetLength(Image, Characters);
  Image := ExpandFileName(Image);
  Result := (CompareText(Image, ExpandFileName(ExpandConstant('{app}\{#AppExe}'))) = 0) or
            (CompareText(Image, ExpandFileName(ExpandConstant(
              '{app}\_internal\settings-ui\HaloBattery.Settings.exe'))) = 0);
end;

{ Both app versions already handle this documented Windows installer-session
  protocol. v1.18.0 connect_session_end calls begin_shutdown, and its main loop
  then calls quit. v2 TrayApplication.OnMessage requests coordinated Exit.
  Sources: v1.18.0 halo_battery.pyw connect_session_end, App.begin_shutdown/run;
  src/HaloBattery.Tray/Shell/TrayApplication.cs OnMessage;
  https://learn.microsoft.com/windows/win32/rstmgr/guidelines-for-applications
  No broadcasts, undocumented tray commands, input or foreground activation. }
function SupportedSessionWindow(Window: THandle): Boolean;
var
  Name: String;
  Count: Integer;
begin
  Name := StringOfChar(#0, 256);
  Count := InstallerWindowClass(Window, Name, 256);
  if Count <= 0 then
  begin
    Result := False;
    Exit;
  end;
  SetLength(Name, Count);
  Result := (CompareText(Copy(Name, 1, Length('HaloBattery.Tray.')), 'HaloBattery.Tray.') = 0) or
    ((Length(Name) >= Length('SystemTrayIcon')) and
     (CompareText(Copy(Name, Length(Name) - Length('SystemTrayIcon') + 1,
       Length('SystemTrayIcon')), 'SystemTrayIcon') = 0));
end;

function PinnedProcessAlive(Index: Integer): Boolean;
begin
  Result := (InstallerWait(ClosingProcesses[Index].Handle, 0) = 258) and
    IsInstallProcess(ClosingProcesses[Index].Handle);
end;

function IsClosingWindow(Index: Integer): Boolean;
var
  Id: Cardinal;
  ProcessIndex: Integer;
begin
  ProcessIndex := ClosingWindows[Index].ProcessIndex;
  Id := 0;
  InstallerWindowProcess(ClosingWindows[Index].Handle, Id);
  { A recycled HWND/PID must never redirect a close request. The original
    process handle must still be live and retain its verified executable path. }
  Result := (Id = ClosingProcesses[ProcessIndex].Id) and
    PinnedProcessAlive(ProcessIndex) and SupportedSessionWindow(ClosingWindows[Index].Handle);
end;

function CollectClosingWindow(Window: THandle; Extra: LongInt): BOOL;
var
  Id: Cardinal;
  I, Count: Integer;
begin
  Result := Extra = 0;
  if not Result then
    Exit;
  Id := 0;
  InstallerWindowProcess(Window, Id);
  for I := 0 to GetArrayLength(ClosingProcesses) - 1 do
    if (Id = ClosingProcesses[I].Id) and PinnedProcessAlive(I) and SupportedSessionWindow(Window) then
    begin
      Count := GetArrayLength(ClosingWindows);
      SetArrayLength(ClosingWindows, Count + 1);
      ClosingWindows[Count].Handle := Window;
      ClosingWindows[Count].ProcessIndex := I;
      Exit;
    end;
end;

function SendSession(Index: Integer; MessageId: Cardinal; Confirmed: THandle;
  Deadline: Int64; var Answer: THandle): Boolean;
var
  Remaining: Int64;
begin
  Result := True;
  Answer := 1;
  if not IsClosingWindow(Index) then
    Exit;
  Remaining := Deadline - InstallerTicks();
  if Remaining <= 0 then
  begin
    Result := False;
    Exit;
  end;
  if Remaining > 1500 then
    Remaining := 1500;
  { ENDSESSION_CLOSEAPP=1; SMTO_BLOCK|SMTO_ABORTIFHUNG=3. Only the exact
    verified owner HWND receives this synchronous, time-bounded request. }
  Result := InstallerSendSessionMessage(ClosingWindows[Index].Handle, MessageId,
    Confirmed, 1, 3, Cardinal(Remaining), Answer) <> 0;
end;

function CloseApp(): String;
var
  Ids: TProcessIds;
  BytesUsed, BufferBytes: Cardinal;
  I, IdCount, Count: Integer;
  Process: THandle;
  Deadline, Remaining: Int64;
  Answer: THandle;
  ErrorText: String;
  Agreed: Boolean;
begin
  Result := '';
  ErrorText := 'Halo Battery in ' + ExpandConstant('{app}') + ' could not finish closing safely.' + #13#10 +
    'No files have been replaced. Wait for this copy and its Settings window to exit, then try again.';
  SetArrayLength(ClosingProcesses, 0);
  SetArrayLength(ClosingWindows, 0);
  try
    try
      SetArrayLength(Ids, 1024);
      repeat
        BufferBytes := GetArrayLength(Ids) * 4;
        if not InstallerEnumProcesses(Ids[0], BufferBytes, BytesUsed) then
        begin
          Result := ErrorText;
          Exit;
        end;
        if BytesUsed < BufferBytes then
          Break;
        if GetArrayLength(Ids) >= 65536 then
        begin
          Result := ErrorText;
          Exit;
        end;
        SetArrayLength(Ids, GetArrayLength(Ids) * 2);
      until False;
      IdCount := BytesUsed div 4;
      for I := 0 to IdCount - 1 do
      begin
        { Query and waiting use a pinned read-only process handle. Other
          installed/portable copies and PID reuse never authorize a close. }
        Process := InstallerOpenProcess($00101000, False, Ids[I]);
        if Process <> 0 then
        try
          if IsInstallProcess(Process) and (InstallerWait(Process, 0) = 258) then
          begin
            Count := GetArrayLength(ClosingProcesses);
            SetArrayLength(ClosingProcesses, Count + 1);
            ClosingProcesses[Count].Handle := Process;
            ClosingProcesses[Count].Id := Ids[I];
            Process := 0;
          end;
        finally
          if Process <> 0 then
            InstallerCloseHandle(Process);
        end;
      end;
      if GetArrayLength(ClosingProcesses) = 0 then
        Exit;
      Deadline := InstallerTicks() + 15000;
      if not InstallerEnumWindows(CreateCallback(@CollectClosingWindow), 0) then
      begin
        Result := ErrorText;
        Exit;
      end;
      Agreed := True;
      { Query all supported owners before confirming shutdown. A veto or hung
        window is respected: no force flag and no fallback to process killing. }
      for I := 0 to GetArrayLength(ClosingWindows) - 1 do
        if not SendSession(I, $0011, 0, Deadline, Answer) or (Answer = 0) then
          Agreed := False;
      for I := 0 to GetArrayLength(ClosingWindows) - 1 do
        if Agreed then
        begin
          Log('Requesting WM_ENDSESSION graceful close for verified process ' +
            IntToStr(ClosingProcesses[ClosingWindows[I].ProcessIndex].Id) + '.');
          if not SendSession(I, $0016, 1, Deadline, Answer) then
            Log('A session-close message timed out; verifying pinned process exit.');
        end
        else
          SendSession(I, $0016, 0, Deadline, Answer);
      if not Agreed then
        Result := ErrorText;
      { Parent coordinated shutdown closes its legacy/new Settings companion.
        One deadline covers all pinned processes, including an orphan companion.
        If it remains alive, abort rather than overwrite or force terminate it. }
      for I := 0 to GetArrayLength(ClosingProcesses) - 1 do
      begin
        Remaining := Deadline - InstallerTicks();
        if Remaining < 0 then
          Remaining := 0;
        if InstallerWait(ClosingProcesses[I].Handle, Cardinal(Remaining)) <> 0 then
          Result := ErrorText
        else
          Log('Verified application process exited before file replacement: ' +
            IntToStr(ClosingProcesses[I].Id) + '.');
      end;
    except
      Log('Graceful closing of this install failed: ' + GetExceptionMessage);
      Result := ErrorText;
    end;
  finally
    for I := 0 to GetArrayLength(ClosingProcesses) - 1 do
      InstallerCloseHandle(ClosingProcesses[I].Handle);
    SetArrayLength(ClosingWindows, 0);
    SetArrayLength(ClosingProcesses, 0);
  end;
  { Unqueryable processes are left alone; ordinary file-in-use errors protect
    targets whose identity could not be established. No global AppMutex gate. }
end;
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  if not SafeApplicationRoot() then
  begin
    Result := 'Refusing a linked, drive-root or unexpected application directory.';
    Exit;
  end;
  { Silent installs skip page events: validate the folder before stopping the old app (#631). }
  Result := InstallDirectoryError();
  if Result <> '' then
    Exit;
  Result := WritableInstallDirectoryError();
  if Result <> '' then
    Exit;
  Result := CloseApp();
  if (Result = '') and not SafeLegacyCleanup() then
    Result := 'Refusing to remove linked or unreadable legacy application files.';
end;

function InitializeUninstall(): Boolean;
var
  ErrorText: String;
begin
  { Uninstall no longer deletes any tree recursively; only the root must be safe. }
  if not SafeApplicationRoot() then
  begin
    Result := False;
    SuppressibleMsgBox('Refusing a linked or unexpected application directory.', mbError, MB_OK, IDOK);
    Exit;
  end;
  ErrorText := CloseApp();
  Result := ErrorText = '';
  if not Result then
    SuppressibleMsgBox(ErrorText, mbError, MB_OK, IDOK);
end;

#ifndef IsolatedVerification
function RunValueBelongsToInstall(const Cmd: String): Boolean;
begin
  { Both setup and the frozen app write one quoted executable, without args.
    Preserve portable commands and unfamiliar/manual command lines. }
  Result := CompareText(Trim(Cmd), '"' + ExpandConstant('{app}\{#AppExe}') + '"') = 0;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Data, Cmd: String;
begin
  if CurUninstallStep <> usPostUninstall then
    Exit;
  { Also when "Start with Windows" was turned on from the app's menu, not by setup -
    but not when it points at a portable copy somewhere else. }
  if RegQueryStringValue(HKCU, '{#RunKey}', 'HaloBattery', Cmd) and
     RunValueBelongsToInstall(Cmd) then
    RegDeleteValue(HKCU, '{#RunKey}', 'HaloBattery');
  RegDeleteKeyIncludingSubkeys(HKCU, 'Software\Classes\AppUserModelId\HaloBattery');
  Data := ExpandConstant('{userappdata}\HaloBattery');
  if DirExists(Data) and not UninstallSilent then
    if MsgBox('Also delete your Halo Battery settings and battery history?' + #13#10 + Data,
              mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(Data, True, True, True);
end;
#endif
