using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Core.Interprocess;

/// <summary>Local-only pipe, protected DACL granting access solely to the current SID.</summary>
public static partial class UserPipeEndpoint
{
    public static string CurrentUserSid
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return identity.User?.Value ?? throw new InvalidOperationException("A Windows user SID is required.");
        }
    }
    public static string ProfileKey(string profile, string sid)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profile);
        _ = SecurityDescriptor(sid);
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profile)).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sid + "\n" + full)))[..32];
    }
    public static string Name(string profile, string nonce)
    {
        ValidateName(nonce);
        string name = "HaloBattery." + ProfileKey(profile, CurrentUserSid) + "." + nonce;
        ValidateName(name);
        return name;
    }
    public static string SecurityDescriptor(string sid)
    {
        ArgumentNullException.ThrowIfNull(sid);
        if (!sid.StartsWith("S-1-", StringComparison.Ordinal) || sid.Any(c => c != 'S' && c != '-' && !char.IsAsciiDigit(c))
            || !string.Equals(new SecurityIdentifier(sid).Value, sid, StringComparison.Ordinal))
            throw new ArgumentException("Invalid SID.", nameof(sid));
        return "D:P(A;;GA;;;" + sid + ")";
    }
    public static unsafe NamedPipeServerStream CreateServer(string name)
    {
        ValidateName(name);
        nint descriptor = 0;
        if (!ConvertSecurity(SecurityDescriptor(CurrentUserSid), 1, out descriptor, out _)) throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            var attributes = new SecurityAttributes { Length = (uint)sizeof(SecurityAttributes), Descriptor = descriptor };
            // PIPE_ACCESS_DUPLEX | OVERLAPPED | FIRST_PIPE_INSTANCE;
            // byte mode with PIPE_REJECT_REMOTE_CLIENTS, one authenticated child.
            nint raw = CreatePipe(@"\\.\pipe\" + name, 0x40080003, 0x8, 1, 65536, 65536, 0, in attributes);
            if (raw == -1) throw new Win32Exception(Marshal.GetLastPInvokeError());
            var handle = new SafePipeHandle(raw, true);
            try { return new(PipeDirection.InOut, true, false, handle); }
            catch { handle.Dispose(); throw; }
        }
        finally { _ = LocalFree(descriptor); }
    }
    public static NamedPipeClientStream CreateClient(string name)
    {
        ValidateName(name);
        return new(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }
    private static void ValidateName(string name)
    {
        if (name is not { Length: >= 1 and <= 200 } || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
            throw new ArgumentException("Invalid private pipe name.", nameof(name));
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes { public uint Length; public nint Descriptor; public int Inherit; }
    [LibraryImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ConvertSecurity(string text, uint revision, out nint descriptor, out uint size);
    [LibraryImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreatePipe(string name, uint access, uint mode, uint instances, uint outputSize, uint inputSize, uint timeout, in SecurityAttributes attributes);
    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
