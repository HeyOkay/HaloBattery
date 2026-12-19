using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace HaloBattery.Host;

internal sealed record UiChildLaunchReceipt(string Executable, int ParentProcessId, int ChildProcessId,
    uint StartupFlags, uint CreationFlags, bool KillOnJobClose, bool IsProcessInJob);

/// <summary>Suspended self-launch, assigned to a parent-owned kill-on-close job before child code executes.</summary>
internal sealed class UiChildProcess : IUiStartingChild
{
    internal const uint StartupFlags = 0x00000080; // STARTF_FORCEOFFFEEDBACK
    internal const uint CreationFlags = 0x08000004; // CREATE_NO_WINDOW | CREATE_SUSPENDED
    internal const uint KillOnJobClose = 0x00002000;
    internal const int ExtendedLimitInformation = 9;
    private readonly SafeJobHandle job;
    internal Process Process { get; }
    internal UiChildLaunchReceipt Receipt { get; }

    private UiChildProcess(Process process, SafeJobHandle job, UiChildLaunchReceipt receipt)
    { Process = process; this.job = job; Receipt = receipt; }

    internal static UiChildProcess Start(string executable, IReadOnlyList<string> arguments, string directory)
    {
        if (!Path.IsPathFullyQualified(executable)) throw new ArgumentException("The child executable must be an absolute path.", nameof(executable));
        var job = CreateJobObjectW(0, null);
        if (job.IsInvalid) { int error = Marshal.GetLastWin32Error(); job.Dispose(); throw new Win32Exception(error); }
        Process? managed = null;
        ProcessInformation process = default;
        try
        {
            var limits = new JobExtendedLimits { Basic = new() { LimitFlags = KillOnJobClose } };
            if (!SetInformationJobObject(job, ExtendedLimitInformation, in limits, (uint)Marshal.SizeOf<JobExtendedLimits>()))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            var startup = new StartupInformation { Size = (uint)Marshal.SizeOf<StartupInformation>(), Flags = StartupFlags };
            var line = new StringBuilder(CommandLine(executable, arguments));
            if (!CreateProcessW(executable, line, 0, 0, false, CreationFlags, 0, directory, ref startup, out process))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!AssignProcessToJobObject(job, process.ProcessHandle)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!IsProcessInJob(process.ProcessHandle, job, out bool inJob) || !inJob)
                throw new IOException("The settings child job assignment could not be verified.");
            managed = Process.GetProcessById((int)process.ProcessId);
            // Open the managed process handle while it is still suspended. A
            // startup failure can exit immediately after ResumeThread.
            _ = managed.Handle;
            if (ResumeThread(process.ThreadHandle) == uint.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
            return new(managed, job, new(executable, Environment.ProcessId, (int)process.ProcessId,
                StartupFlags, CreationFlags, true, true));
        }
        catch
        {
            // Failure before successful assignment must not leave a suspended
            // orphan. This is only this invocation's never-admitted child.
            if (process.ProcessHandle != 0) _ = TerminateProcess(process.ProcessHandle, 1114);
            managed?.Dispose(); job.Dispose(); throw;
        }
        finally
        {
            if (process.ThreadHandle != 0) _ = CloseHandle(process.ThreadHandle);
            if (process.ProcessHandle != 0) _ = CloseHandle(process.ProcessHandle);
        }
    }

    // CommandLineToArgvW / CRT quoting: quote every argument, double trailing
    // slashes and slashes immediately preceding a literal quote. Tokens never
    // travel through a shell and empty values remain distinct arguments.
    internal static string QuoteArgument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Contains('\0')) throw new ArgumentException("A process argument cannot contain NUL.", nameof(value));
        var result = new StringBuilder("\"");
        int slashes = 0;
        foreach (char character in value)
        {
            if (character == '\\') { slashes++; continue; }
            if (character == '"') result.Append('\\', slashes * 2 + 1).Append('"');
            else result.Append('\\', slashes).Append(character);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    internal static string CommandLine(string executable, IReadOnlyList<string> arguments) =>
        string.Join(" ", new[] { QuoteArgument(executable) }.Concat(arguments.Select(QuoteArgument)));

    /// <summary>Closes the kill-on-close job: the child and anything it started end now. The
    /// Process object stays usable so the caller can still observe the exit code.</summary>
    public void Terminate() => job.Dispose();
    public int? RunningProcessId { get { try { return Process.HasExited ? null : Process.Id; } catch (InvalidOperationException) { return null; } } }
    public int ExitCode => Process.ExitCode;
    public Task WaitForExitAsync(CancellationToken cancel) => Process.WaitForExitAsync(cancel);
    public void Dispose() { Process.Dispose(); job.Dispose(); }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StartupInformation
    {
        internal uint Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        internal ushort ShowWindow, ReservedSize;
        internal nint ReservedPointer, StandardInput, StandardOutput, StandardError;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct JobBasicLimits
    {
        internal long ProcessTime, JobTime;
        internal uint LimitFlags;
        internal nuint MinimumWorkingSet, MaximumWorkingSet;
        internal uint ActiveProcessLimit;
        internal nuint Affinity;
        internal uint PriorityClass, SchedulingClass;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct IoCounters { internal ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }
    [StructLayout(LayoutKind.Sequential)]
    internal struct JobExtendedLimits
    {
        internal JobBasicLimits Basic;
        internal IoCounters Io;
        internal nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation { internal nint ProcessHandle, ThreadHandle; internal uint ProcessId, ThreadId; }

    private sealed class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeJobHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string application, StringBuilder command, nint processAttributes, nint threadAttributes,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandles, uint creationFlags, nint environment, string directory,
        ref StartupInformation startup, out ProcessInformation process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeJobHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeJobHandle job, int informationClass, in JobExtendedLimits limits, uint length);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeJobHandle job, nint process);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsProcessInJob(nint process, SafeJobHandle job, [MarshalAs(UnmanagedType.Bool)] out bool result);
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(nint process, uint code);
}
