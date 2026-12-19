using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Razer Barracuda X (2022) on its YS-Tech 2.4 GHz receivers 1532:054E and 1532:0550 (#760).
/// BarracudaXProvider reads the later Macronix receiver 0552; this reader shares its family name
/// ("barracuda_x") but never touches 0552. Clean-room port of BatteryHub
/// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/razer_headset.cpp (Barracuda X
/// (2022), YS-Tech receiver) and razer_barracuda_gate.h at 1f964ae1, protocol reference only.
/// BatteryHub's sources for the protocol are mehdibouchami/razer-barracuda-x-battery and
/// nightdevx/barracuda-x-battery; it says 054E takes the same collection and protocol, verified on
/// real hardware. Halo has not tested it.
///
/// Only the vendor collection FF00:0001 is opened (never the 000C consumer collection), with
/// 64-byte input and output reports when Windows reports their lengths.
///     output report  02 80 &lt;len&gt; &lt;crc lo&gt; &lt;crc hi&gt; &lt;command...&gt;   (64 bytes)
///                    crc = CRC-16/XMODEM over the whole report with the crc bytes zero
///     status         GetInputReport(02) -> 02 'O' taken / 02 'F' busy (up to 5 tries, 50 ms apart)
///     input reports  02 &lt;len&gt; &lt;stream...&gt;; the stream carries frames 50 49 .. with a 10-byte header
///                    and the payload length (little endian) in header bytes 8-9
///     command        50 41 &lt;group&gt; &lt;seq&gt; &lt;body...&gt;, seq 1..127 within a round
///     remote on/off  group 0E, body 02 E1 01 / 00; ack frame [10] = 0E, [11] = 80|seq, [12] = 0
///     data GET       group 08, body 03 &lt;cmd&gt; 00 00; reply frame [2] = 08, [10] = cmd, [11] = 01,
///                    value [13] when [12] >= 1. cmd 21 = level 0..100, cmd 2A = cable 00 / 01
/// Remote mode is switched off again whenever the request to switch it on was taken, even without
/// an acknowledgement and on every failure path: BatteryHub links a receiver left forwarding to
/// reports of the headset going mute until it was replugged. For the same reason a receiver is
/// asked at most once a minute (GatedReceivers). A headset that is off, out of range or in
/// Bluetooth mode does not answer: its last reading is shown asleep for a bounded time, then
/// nothing.</summary>
public sealed class BarracudaXYsTechProvider : IDeviceProvider
{
    public const ushort VendorId = 0x1532, VendorPage = 0xff00, VendorUsage = 0x0001;
    public static IReadOnlyList<ushort> ProductIds { get; } = [0x054e, 0x0550];
    public const byte ReportId = 0x02;
    public const int ReportLength = 64, StatusAttempts = 5, MaxReadsPerReply = 64;
    public const double StatusRetrySeconds = .05, RemoteAckSeconds = .8, ReplySeconds = 1;
    public const byte LevelCommand = 0x21, CableCommand = 0x2a;
    public const string DeviceName = "Razer Barracuda X (2022)";

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly IGenericHidReportCaps? caps;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly GatedReceivers receivers = new();

    /// <param name="sessions">Same-handle session with hid_get_input_report for the 'O' / 'F'
    /// status (IHidDevice has no control-input call); the registry passes its native factory.</param>
    /// <param name="caps">Report lengths from Windows; an unknown length is accepted.</param>
    public BarracudaXYsTechProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null,
        IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
        this.clock = clock ?? new SystemClock();
        this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport);
        this.caps = caps ?? BatteryHubHid.DefaultCaps(transport);
        monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
    }

    public string Name => "barracuda_x";
    public IReadOnlyList<string> Diagnostics { get { lock (diagnostics) return diagnostics.ToArray(); } }

    public static ushort Crc16Xmodem(ReadOnlySpan<byte> data)
    {
        int crc = 0;
        foreach (byte value in data)
        {
            crc ^= value << 8;
            for (int bit = 0; bit < 8; bit++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xffff : crc << 1 & 0xffff;
        }
        return (ushort)crc;
    }
    public static byte[] Command(byte group, byte sequence, ReadOnlySpan<byte> body) => [0x50, 0x41, group, sequence, .. body];
    /// <summary>The 64-byte output report carrying one command, with its CRC.</summary>
    public static byte[] Frame(ReadOnlySpan<byte> command)
    {
        if (command.Length > ReportLength - 5) throw new ArgumentOutOfRangeException(nameof(command));
        var frame = new byte[ReportLength];
        frame[0] = ReportId; frame[1] = 0x80; frame[2] = (byte)command.Length;
        command.CopyTo(frame.AsSpan(5));
        ushort crc = Crc16Xmodem(frame);
        frame[3] = (byte)crc; frame[4] = (byte)(crc >> 8);
        return frame;
    }
    private static string Key(ushort pid) => $"barracuda-x:{pid:x4}";
    private static string Hex(ReadOnlySpan<byte> bytes) => Convert.ToHexString(bytes[..Math.Min(bytes.Length, 24)]);

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (diagnostics) diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { Log("enumerate: " + error.Message); return []; }
            var targets = new List<(ushort Pid, HidDeviceInfo Info)>();
            foreach (ushort pid in ProductIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var vendor = infos.Where(info => info.ProductId == pid && info.UsagePage == VendorPage && info.Usage == VendorUsage).ToArray();
                if (vendor.Length == 0) continue;
                var chosen = vendor.FirstOrDefault(info => BatteryHubHid.Fits(caps, info, HidReportField.Input, ReportLength, cancellationToken)
                    && BatteryHubHid.Fits(caps, info, HidReportField.Output, ReportLength, cancellationToken));
                if (chosen is null) { Log($"[Razer] Barracuda X (2022) pid={pid:x4}: vendor collection reports are shorter than {ReportLength} bytes; not writing"); continue; }
                targets.Add((pid, chosen));
            }
            bool appRunning = receivers.StartPoll(targets.Select(target => Convert.ToHexString(target.Info.Path)));
            var output = new List<DeviceStatus>();
            foreach (var (pid, info) in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string key = Convert.ToHexString(info.Path); double now = monotonic();
                Log($"[Razer] {DeviceName} pid={pid:x4} (YS-Tech receiver) iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4}");
                List<string> gateLines = [];
                bool ask = receivers.TryBegin(key, now, appRunning, gateLines, out var shown);
                foreach (var line in gateLines) Log(line);
                if (!ask) { if (shown is not null) output.Add(shown); continue; }
                var reading = await QueryAsync(pid, info, cancellationToken).ConfigureAwait(false);
                gateLines.Clear();
                if (receivers.Complete(key, now, reading is not null, reading, gateLines) is { } status) output.Add(status);
                foreach (var line in gateLines) Log(line);
            }
            return output;
        }
        finally { pollGate.Release(); }
    }

    private void Log(string line) { lock (diagnostics) diagnostics.Add(line); }

    /// <summary>One query round; null when the headset gave no usable level.</summary>
    private async Task<DeviceStatus?> QueryAsync(ushort pid, HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? session = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); session = sessions.Open(info.Path); }
            catch (Exception error) when (BatteryHubHid.IsIo(error)) { Log("  open: " + error.Message); return null; }
            if (!session.CanGetInputReport) { Log("  this HID backend cannot read the receiver's status report; not writing"); return null; }
            var link = new Link(this, session);
            int level = -1, cable = -1;
            try
            {
                if (await link.SendAsync(0x0e, [2, 0xe1, 1], token).ConfigureAwait(false))
                {
                    byte seq = link.Sequence;
                    var ack = link.Await(frame => frame.Length >= 13 && frame[10] == 0x0e && frame[11] == (0x80 | seq), RemoteAckSeconds, token);
                    if (ack is null) Log("  remote mode not acknowledged (headset off, out of range or in Bluetooth mode)");
                    else if (ack[12] != 0) Log($"  remote mode refused (status {ack[12]:x2})");
                    else
                    {
                        level = await GetAsync(link, LevelCommand, token).ConfigureAwait(false);
                        if (level is >= 0 and <= 100) cable = await GetAsync(link, CableCommand, token).ConfigureAwait(false);
                        else if (level > 100) Log($"  level byte {level} is out of range");
                    }
                }
            }
            finally { if (link.RemoteMayBeOn) await RemoteOffAsync(link).ConfigureAwait(false); }
            if (level is < 0 or > 100) return null;
            Log($"  level {level}%, cable {(cable < 0 ? "unknown" : cable.ToString(System.Globalization.CultureInfo.InvariantCulture))}");
            return new(Key(pid), DeviceName, level, cable == 1, true, Name, Kind: "headset", ChargingKnown: cable is 0 or 1);
        }
        catch (Exception error) when (BatteryHubHid.IsIo(error)) { Log("  error: " + error.Message); return null; }
        finally { if (session is not null) try { session.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { Log("  close: " + error.Message); } }
    }

    private async Task<int> GetAsync(Link link, byte command, CancellationToken token)
    {
        if (!await link.SendAsync(0x08, [3, command, 0, 0], token).ConfigureAwait(false)) return -1;
        var reply = link.Await(frame => frame.Length >= 13 && frame[2] == 0x08 && frame[10] == command && frame[11] == 0x01, ReplySeconds, token);
        if (reply is null) { Log($"  no reply to GET {command:x2}"); return -1; }
        if (reply[12] < 1 || reply.Length < 14) { Log($"  empty reply to GET {command:x2}: {Hex(reply)}"); return -1; }
        return reply[13];
    }

    // Always runs to the end (no cancellation): a receiver must not be left forwarding to the headset.
    private async Task RemoteOffAsync(Link link)
    {
        try
        {
            if (!await link.SendAsync(0x0e, [2, 0xe1, 0], CancellationToken.None).ConfigureAwait(false)) { Log("  remote mode off was not taken"); return; }
            byte seq = link.Sequence;
            var ack = link.Await(frame => frame.Length >= 13 && frame[10] == 0x0e && frame[11] == (0x80 | seq), RemoteAckSeconds, CancellationToken.None);
            if (ack is null || ack[12] != 0) Log("  remote mode off unconfirmed");
        }
        catch (Exception error) { Log("  remote mode off failed: " + error.Message); }
    }

    /// <summary>One open receiver handle for one round: the command sequence and the reassembled
    /// input stream.</summary>
    private sealed class Link(BarracudaXYsTechProvider owner, IHyperXSession session)
    {
        private readonly List<byte> stream = [];
        public byte Sequence { get; private set; }
        public bool RemoteMayBeOn { get; private set; }

        /// <summary>Writes one command; true when the receiver said 'O' (taken).</summary>
        public async Task<bool> SendAsync(byte group, byte[] body, CancellationToken token)
        {
            Sequence = (byte)(Sequence % 127 + 1);
            var frame = Frame(Command(group, Sequence, body));
            for (int attempt = 0; attempt < StatusAttempts; attempt++)
            {
                if (attempt != 0) await owner.clock.DelayAsync(TimeSpan.FromSeconds(StatusRetrySeconds), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (session.Write(frame) < 0) { owner.Log($"  group {group:x2}: write refused"); return false; }
                // A missing status after a successful write leaves remote mode uncertain.
                bool enabling = group == 0x0e && body is [2, 0xe1, 1];
                if (enabling) RemoteMayBeOn = true;
                var status = session.GetInputReport(ReportId, ReportLength);
                if (status.Length < 2) { owner.Log($"  group {group:x2}: no status report"); return false; }
                if (status[0] != ReportId) return false;
                if (status[1] == (byte)'O') return true;
                if (enabling) RemoteMayBeOn = false;
                if (status[1] != (byte)'F') { owner.Log($"  group {group:x2}: refused, status {Hex(status)}"); return false; }
            }
            owner.Log($"  group {group:x2}: receiver still busy after {StatusAttempts} attempts");
            return false;
        }

        /// <summary>The first frame <paramref name="match"/> accepts within the time limit; other
        /// frames are skipped.</summary>
        public byte[]? Await(Func<byte[], bool> match, double seconds, CancellationToken token)
        {
            double end = owner.monotonic() + seconds;
            for (int reads = 0; ; reads++)
            {
                while (Take() is { } frame) if (match(frame)) return frame;
                token.ThrowIfCancellationRequested();
                int left = (int)Math.Ceiling((end - owner.monotonic()) * 1000);
                if (left <= 0 || reads >= MaxReadsPerReply) return null;
                var report = session.Read(ReportLength, left);
                if (report.Length > ReportLength) throw new IOException("HID input exceeds the 64-byte report");
                if (report.Length >= 2 && report[0] == ReportId && report[1] + 2 <= report.Length) stream.AddRange(report.AsSpan(2, report[1]));
            }
        }

        private byte[]? Take()
        {
            int start = -1;
            for (int i = 0; i + 1 < stream.Count; i++) if (stream[i] == 0x50 && stream[i + 1] == 0x49) { start = i; break; }
            if (start < 0)
            {
                // Keep a trailing 50: its 49 may come in the next report.
                bool keep = stream.Count > 0 && stream[^1] == 0x50;
                stream.RemoveRange(0, keep ? stream.Count - 1 : stream.Count);
                return null;
            }
            stream.RemoveRange(0, start);
            if (stream.Count < 10) return null;
            int length = 10 + (stream[8] | stream[9] << 8);
            if (stream.Count < length) return null;
            var frame = stream.GetRange(0, length).ToArray();
            stream.RemoveRange(0, length);
            return frame;
        }
    }
}
