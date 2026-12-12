using System.Runtime.InteropServices;
using HaloBattery.Host;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class UiChildLaunchTests
{
    [Theory]
    [InlineData("", "\"\"")]
    [InlineData("plain", "\"plain\"")]
    [InlineData("two words", "\"two words\"")]
    [InlineData("Русский профиль", "\"Русский профиль\"")]
    [InlineData("D:\\profile\\", "\"D:\\profile\\\\\"")]
    [InlineData("a\"b", "\"a\\\"b\"")]
    [InlineData("a\\\"b", "\"a\\\\\\\"b\"")]
    [InlineData("--token & echo bad", "\"--token & echo bad\"")]
    public void ArgumentsQuoteWhitespaceUnicodeQuotesAndTrailingSlashes(string argument, string expected) =>
        Assert.Equal(expected, UiChildProcess.QuoteArgument(argument));

    [Fact]
    public void CommandLinePreservesExecutableAndDistinctArguments() =>
        Assert.Equal("\"D:\\App Folder\\HaloBattery.exe\" \"--settings\" \"\" \"a b\"",
            UiChildProcess.CommandLine("D:\\App Folder\\HaloBattery.exe", ["--settings", "", "a b"]));

    [Theory]
    [InlineData("")]
    [InlineData("D:\\profile space\\")]
    [InlineData("name\"with\\\"quotes")]
    [InlineData("Русский профиль")]
    [InlineData("--token & echo bad")]
    public void WindowsCommandLineParserReceivesTheOriginalArgument(string argument)
    {
        string executable="D:\\App Folder\\HaloBattery.exe";
        nint parsed=CommandLineToArgvW(UiChildProcess.CommandLine(executable,["--settings",argument,"next"]),out int count);
        Assert.NotEqual(0,parsed);
        try
        {
            Assert.Equal(4,count);
            Assert.Equal(executable,Marshal.PtrToStringUni(Marshal.ReadIntPtr(parsed,0)));
            Assert.Equal(argument,Marshal.PtrToStringUni(Marshal.ReadIntPtr(parsed,2*IntPtr.Size)));
            Assert.Equal("next",Marshal.PtrToStringUni(Marshal.ReadIntPtr(parsed,3*IntPtr.Size)));
        }
        finally { _=LocalFree(parsed); }
    }

    [Fact]
    public void EmbeddedNulIsRefusedBeforeCreateProcess() =>
        Assert.Throws<ArgumentException>(() => UiChildProcess.QuoteArgument("bad\0argument"));

    [Fact]
    public void SelfLaunchCarriesAuthenticatedIdentityAndPresentationOptions()
    {
        var args = UiChildManager.Arguments("D:\\profile space\\", new TrayOptions(true, Verbose: true), "pipe", "token", 123);
        Assert.Equal(new[] { "--settings", "--profile-dir", "D:\\profile space\\", "--demo-tray", "--verbose",
            "--ipc-pipe", "pipe", "--ipc-token", "token", "--parent-pid", "123" }, args);
    }

    [Fact]
    public void NativeLaunchUsesFeedbackOffSuspendedCreationAndKillOnCloseJob()
    {
        Assert.Equal(0x00000080u, UiChildProcess.StartupFlags);
        Assert.Equal(0x08000004u, UiChildProcess.CreationFlags);
        Assert.Equal(0x00002000u, UiChildProcess.KillOnJobClose);
        Assert.Equal(9, UiChildProcess.ExtendedLimitInformation);
        Assert.Equal(104, Marshal.SizeOf<UiChildProcess.StartupInformation>());
        Assert.Equal(60, Marshal.OffsetOf<UiChildProcess.StartupInformation>("Flags").ToInt32());
        Assert.Equal(144, Marshal.SizeOf<UiChildProcess.JobExtendedLimits>());
        Assert.Equal(64, Marshal.OffsetOf<UiChildProcess.JobExtendedLimits>("Io").ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<UiChildProcess.JobBasicLimits>("LimitFlags").ToInt32());
    }

    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern nint CommandLineToArgvW(string commandLine,out int count);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    private static extern nint LocalFree(nint allocation);
}
