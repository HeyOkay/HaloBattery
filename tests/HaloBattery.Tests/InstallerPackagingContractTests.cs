using System.Text.RegularExpressions;

namespace HaloBattery.Tests;

public sealed class InstallerPackagingContractTests
{
    private static string Script => File.ReadAllText(Path.Combine(ProviderContractTests.FindRepository(),
        "installer", "HaloBattery.iss")).Replace("\r\n", "\n");

    [Fact]
    public void IdentityArchitectureAndUserChosenInstallFolderArePreserved()
    {
        string text = Script;
        Assert.Contains("AppId={{1E3A3904-9F39-4150-82EA-25D23968E2D6}", text);
        Assert.Contains("PrivilegesRequired=lowest", text);
        Assert.Contains("ArchitecturesAllowed=x64compatible", text);
        Assert.Contains("ArchitecturesInstallIn64BitMode=x64compatible", text);
        Assert.Contains("#else\nDefaultDirName={localappdata}\\Programs\\HaloBattery\nDisableDirPage=no\nUsePreviousAppDir=yes\n#endif", text);
        Assert.Contains("OutputBaseFilename=HaloBattery-{#AppVersion}-setup", text);
        Assert.Contains("Pass SourceDir pointing to the validated single-EXE NativeAOT publication.", text);
        Assert.DoesNotContain("#define SourceDir", text);
    }

    [Fact]
    public void UpgradeCleanupIsAnExactApplicationOwnedAllowlist()
    {
        string text = Script;
        string section = text.Split("[InstallDelete]\n")[1].Split("[UninstallDelete]\n")[0];
        string[] deleted = Regex.Matches(section, "(?m)^Type: [^;]+; Name: \"([^\"]+)\"")
            .Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(new[] { @"{app}\_internal", @"{app}\HaloBattery.exe.old",
            @"{app}\_internal.old", @"{app}\.halobattery-update.json" }, deleted);
        Assert.DoesNotContain(deleted, name => name.Contains('*') || name.Contains("config", StringComparison.OrdinalIgnoreCase)
            || name.Contains("history", StringComparison.OrdinalIgnoreCase) || name.Contains("portable", StringComparison.OrdinalIgnoreCase));
        string uninstall = text.Split("[UninstallDelete]\n")[1].Split("[Code]\n")[0];
        Assert.Contains("Type: dirifempty; Name: \"{app}\"", uninstall);
        Assert.DoesNotContain("Type: filesandordirs; Name: \"{app}\"", uninstall);
    }

    [Fact]
    public void GracefulCloseCannotForceTerminateOrCloseAnUnrelatedCopy()
    {
        string text = Script;
        Assert.DoesNotContain("TerminateProcess", text);
        Assert.DoesNotContain("PostMessage", text);
        Assert.DoesNotContain("WM_CLOSE", text);
        Assert.DoesNotContain("RmShutdown", text);
        Assert.DoesNotMatch("(?m)^AppMutex=", text);
        Assert.Contains("InstallerOpenProcess($00101000, False, Ids[I])", text);
        Assert.Contains("IsInstallProcess(Process) and (InstallerWait(Process, 0) = 258)", text);
        Assert.Contains("InstallerCloseHandle(Process)", text);
        Assert.Contains("{app}\\{#AppExe}", text);
        Assert.Contains(@"{app}\_internal\settings-ui\HaloBattery.Settings.exe", text);
    }

    [Fact]
    public void SessionCloseUsesPinnedOwnersAndOneBoundedDeadlineWithoutBroadcasts()
    {
        string text = Script;
        Assert.Contains("SendMessageTimeoutW@user32.dll", text);
        Assert.Contains("PinnedProcessAlive(ProcessIndex) and SupportedSessionWindow", text);
        Assert.Contains("Id = ClosingProcesses[ProcessIndex].Id", text);
        Assert.Contains("'HaloBattery.Tray.'", text);
        Assert.Contains("'SystemTrayIcon'", text);
        Assert.Contains("Deadline := InstallerTicks() + 15000", text);
        Assert.Contains("SendSession(I, $0011, 0, Deadline, Answer)", text);
        Assert.Contains("SendSession(I, $0016, 1, Deadline, Answer)", text);
        Assert.Contains("Confirmed, 1, 3, Cardinal(Remaining), Answer", text);
        Assert.DoesNotContain("HWND_BROADCAST", text);
        Assert.DoesNotContain("RmRegisterResources", text);
    }

    [Fact]
    public void IsolatedVariantHasNoRegistryShortcutsAutostartOrProfileCleanup()
    {
        string text = Script;
        Assert.Contains("#ifdef IsolatedVerification\n; Local/CI verification", text);
        Assert.Contains("CreateUninstallRegKey=no", text);
        Assert.Contains("VersionInfoDescription=HaloBattery isolated verification (no registry)", text);
        Assert.DoesNotContain("VersionInfoComments=", text);
        Assert.Contains("UsePreviousAppDir=no", text);
        Assert.Contains("#ifndef IsolatedVerification\n[Tasks]", text);
        Assert.Contains("#ifndef IsolatedVerification\n[Icons]", text);
        string normalActions = text.Split("#ifndef IsolatedVerification\n[Icons]\n")[1].Split("#endif")[0];
        Assert.Contains("[Registry]", normalActions);
        Assert.Contains("[Run]", normalActions);
        string normalCleanup = text.Split("#ifndef IsolatedVerification\nfunction RunValueBelongsToInstall")[1];
        Assert.Contains("procedure CurUninstallStepChanged", normalCleanup);
        Assert.Contains("RegDeleteValue", normalCleanup);
        Assert.Contains("DelTree(Data", normalCleanup);
        Assert.EndsWith("#endif\n", text.TrimEnd() + "\n");
    }

    [Fact]
    public void DestructiveCleanupRequiresFixedSandboxAndNoLinkedLegacyTree()
    {
        string text = Script;
        Assert.Contains("CompareText(Copy(Expected, 1, 3), 'D:\\')", text);
        Assert.Contains("CompareText(AppDir, Expected)", text);
        Assert.Contains("if Length(AppDir) <= 3", text);
        Assert.Contains("Attributes and $400", text);
        Assert.Contains("FindRec.Attributes and $400", text);
        string prepare = text.Split("function PrepareToInstall(var NeedsRestart: Boolean): String;")[1]
            .Split("function InitializeUninstall(): Boolean;")[0];
        Assert.True(prepare.IndexOf("SafeApplicationRoot()", StringComparison.Ordinal) < prepare.IndexOf("CloseApp()", StringComparison.Ordinal));
        Assert.Contains("not SafeLegacyCleanup()", prepare);
    }
}
