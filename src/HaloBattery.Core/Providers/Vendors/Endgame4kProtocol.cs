using System.Diagnostics;
using HaloBattery.Core.Abstractions;

namespace HaloBattery.Core.Providers.Vendors;

// providers/endgame4k_protocol.py. johanneszab/vole4ba29dea re/PROTOCOL.md1-3
// and stuffz/mouse-battery-monitor25871cce docs/ENDGAME.md. Only A1/0E identity
// and A1/B4 battery, target0. No checksum, successful-command echo, recovery or
// freshness guarantee is sourced. This is a helper, NEVER a registry provider.
public sealed record Endgame4kReaderSnapshot(double Deadline, int? Command, int ReplyCount, int LastLength, int? LastStatus);
public static class Endgame4kProtocol
{
    public const ushort VendorId = 0x3367, Receiver = 0x1970;
    public const byte Report = 0xa1, IdentityCommand = 0x0e, BatteryCommand = 0xb4;
    public const int ReportLength = 64, BusyReads = 4;
    public const double CommandWaitSeconds = .350, TransactionBudgetSeconds = 6;
    public static IReadOnlyDictionary<ushort, string> Models { get; } = new Dictionary<ushort, string> { [0x1968] = "XM2w 4k", [0x1982] = "XM2w 4k v2" };
    public class ProtocolError(string message) : ArgumentException(message);
    public sealed class StatusError(int status) : ProtocolError($"device status 0x{status:x2}; payload not used") { public int Status { get; } = status; }
    public static byte[] Request(int command, int target = 0)
    {
        if (command is not (IdentityCommand or BatteryCommand) || target != 0) throw new ArgumentException("only identity/battery requests with target zero are allowed");
        var r = new byte[64]; r[0] = Report; r[1] = (byte)command; return r;
    }
    public static byte[] Response(ReadOnlySpan<byte> data)
    {
        if (data.Length is not (63 or 64) || data[0] != Report) throw new ProtocolError("expected explicit A1 report of 63 or 64 bytes");
        if (data[1] != 1) throw new StatusError(data[1]); return data.ToArray();
    }
    public static (int Pid, string Firmware) Identity(ReadOnlySpan<byte> data)
    {
        var r = Response(data); int vid = r[16] | (r[17] << 8), pid = r[18] | (r[19] << 8);
        if (vid != VendorId || !Models.ContainsKey((ushort)pid)) throw new ProtocolError("unsupported mouse identity; battery not requested");
        return (pid, $"{r[22]:x2} {r[23]:x2}");
    }
    public static int Battery(ReadOnlySpan<byte> data)
    { int level = Response(data)[16]; if (level > 100) throw new ProtocolError("battery byte outside 0..100"); return level; }
    public sealed class Reader
    {
        private readonly IHyperXSession device;
        private readonly IClock clock;
        private readonly Func<double> monotonic;
        private readonly SemaphoreSlim gate = new(1, 1);
        public double Deadline { get; private set; }
        public int? Command { get; private set; }
        public int ReplyCount { get; private set; }
        public int LastLength { get; private set; }
        public int? LastStatus { get; private set; }
        public Reader(IHyperXSession device, IClock? clock = null, Func<double>? monotonicSeconds = null)
        { this.device = device; this.clock = clock ?? new SystemClock(); monotonic = monotonicSeconds ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency); Deadline = monotonic() + TransactionBudgetSeconds; }
        public Endgame4kReaderSnapshot SnapshotState() => new(Deadline, Command, ReplyCount, LastLength, LastStatus);
        public void RestoreState(Endgame4kReaderSnapshot state) { Deadline = state.Deadline; Command = state.Command; ReplyCount = state.ReplyCount; LastLength = state.LastLength; LastStatus = state.LastStatus; }
        private void Check(CancellationToken token)
        { token.ThrowIfCancellationRequested(); double now = monotonic(); token.ThrowIfCancellationRequested(); if (now >= Deadline) throw new ProtocolError("status transaction budget exhausted"); }
        private async Task Wait(double seconds, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); double now = monotonic(); token.ThrowIfCancellationRequested(); if (now + seconds >= Deadline) throw new ProtocolError("status transaction budget exhausted");
            await clock.DelayAsync(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false); Check(token);
        }
        public async Task<byte[]> ExchangeAsync(int command, CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false); var before = SnapshotState();
            try
            {
                byte[] frame = Request(command); Check(cancellationToken); Command = command; ReplyCount = 0; LastLength = 0; LastStatus = null;
                cancellationToken.ThrowIfCancellationRequested(); int written = device.SendFeatureReport(frame); cancellationToken.ThrowIfCancellationRequested();
                if (written != ReportLength) throw new ProtocolError("feature request was not written in full");
                await Wait(CommandWaitSeconds, cancellationToken).ConfigureAwait(false);
                for (int attempt = 0; attempt < BusyReads; attempt++)
                {
                    Check(cancellationToken); var data = device.GetFeatureReport(Report, ReportLength);
                    ReplyCount++; LastLength = data.Length; LastStatus = data.Length > 1 ? data[1] : null; Check(cancellationToken);
                    try { var result = Response(data); cancellationToken.ThrowIfCancellationRequested(); return result; }
                    catch (StatusError error)
                    { if (error.Status != 3 || attempt + 1 == BusyReads) throw; await Wait(.2 * (attempt + 1), cancellationToken).ConfigureAwait(false); }
                }
                throw new ProtocolError("no usable response");
            }
            catch (OperationCanceledException) { RestoreState(before); throw; }
            // Protocol/status failures intentionally retain source diagnostic
            // fields. They are NOT a battery cache or a successful publication.
            finally { gate.Release(); }
        }
    }
}
