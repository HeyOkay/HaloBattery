using System.Runtime.InteropServices;
using System.Security.Principal;

namespace HaloBattery.Core.Updates;

/// <summary>Process-level gates, independent of persisted preferences and installer writability.</summary>
internal sealed partial class UpdateProcessSecurity(bool isElevated, Func<string, bool> trustedSignature)
{
    internal static UpdateProcessSecurity Current { get; } = new(ReadElevation(), HasTrustedSignature);
    internal bool IsElevated { get; } = isElevated;
    internal bool CanAutomaticallyInstall(string executable) => !IsElevated && trustedSignature(executable);

    private static bool ReadElevation()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            // UAC-filtered administrator tokens do not have this enabled role.
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception error) when (error is System.Security.SecurityException or UnauthorizedAccessException)
        { return true; } // Fail closed if token inspection fails.
    }

    // https://learn.microsoft.com/windows/win32/seccrypto/example-c-program--verifying-the-signature-of-a-pe-file
    // No UI, downloads or online revocation lookups. A missing/untrusted signature fails closed.
    internal static unsafe bool HasTrustedSignature(string executable)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(executable)) return false;
        fixed (char* path = executable)
        {
            var file = new TrustFile { Size = (uint)sizeof(TrustFile), Path = path };
            var data = new TrustData
            {
                Size = (uint)sizeof(TrustData), UiChoice = 2, UnionChoice = 1,
                File = &file, StateAction = 1, ProviderFlags = 0x1000 | 0x10,
            };
            var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
            try { return WinVerifyTrust(-1, in action, ref data) == 0; }
            finally { data.StateAction = 2; _ = WinVerifyTrust(-1, in action, ref data); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustFile
    {
        internal uint Size;
        internal char* Path;
        internal nint File;
        internal nint KnownSubject;
    }
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct TrustData
    {
        internal uint Size;
        internal nint PolicyCallback, SipClient;
        internal uint UiChoice, RevocationChecks, UnionChoice;
        internal TrustFile* File;
        internal uint StateAction;
        internal nint StateData, UrlReference;
        internal uint ProviderFlags, UiContext;
        internal nint SignatureSettings;
    }
    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(nint window, in Guid action, ref TrustData data);
}
