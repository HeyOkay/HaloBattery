using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Razer;

// providers/blackshark_v3.py: OpenRazer PR #2794 driver/razerkraken_driver.c
// head 31c04d5 and Synapse capture in HaloBattery #292. #519 confirms 0577.
// A persistent input collection buffers pushes. Querying every poll resets
// the radio; writes are limited to connect/link-up/300 seconds of silence.
public static class BlacksharkV3Protocol
{
    public const double RefreshSeconds = 300;
    // 0579 / 0576: the V3 / V3 Pro on their USB cables, read with the same exchange by BatteryHub
    // (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/razer_headset.cpp at 1f964ae1
    // (untested there and here). Only the receivers' ff14:0001 collection is ever written.
    public const ushort XboxReceiver = 0x0a55, XboxCable = 0x0a4e;
    public static bool IsPid(ushort pid) => pid is 0x057a or 0x0577 or 0x0579 or 0x0576 or XboxReceiver or XboxCable;
    /// <summary>The id in the status key; the Xbox cable shares its receiver's icon and history.</summary>
    public static ushort KeyPid(ushort pid) => pid == XboxCable ? XboxReceiver : pid;
    public static bool IsCandidate(HidDeviceInfo info) => info.UsagePage == 0xff14 && info.Usage == 1;
    public static byte Checksum(ReadOnlySpan<byte> frame) { byte result = 0; foreach (var value in frame[..Math.Min(62, frame.Length)]) result ^= value; return result; }
    public static byte[] MakeFrame(byte command, byte direction = 0x80)
    {
        var frame = new byte[64]; frame[0] = 2; frame[2] = 0x60; frame[6] = 4;
        frame[9] = direction; frame[10] = command; frame[62] = Checksum(frame); return frame;
    }
    public static (int Class, int Value)? ParseFrame(ReadOnlySpan<byte> data) =>
        data.Length > 62 && data[0] == 2 && data[62] == Checksum(data) && data[11] is 1 or 2 && data[12] >= 1 ? (data[10], data[13]) : null;
    public sealed class Session : IDisposable
    {
        private readonly IHidDevice device;
        private readonly IClock clock;
        private int? level;
        private bool charging, woken, linkUp;
        private double nextQuery;
        public Session(IHidDevice device, IClock? clock = null) { this.device = device; this.clock = clock is null or SystemClock ? new RazerMonotonicClock() : clock; }
        private void Handle(byte[] data, List<string> diagnostics)
        {
            if (ParseFrame(data) is not { } parsed) return;
            diagnostics.Add("    " + Convert.ToHexString(data.AsSpan(0, Math.Min(14, data.Length))).ToLowerInvariant());
            var (command, value) = parsed;
            if (command == 0x21 && value <= 100) { level = value; nextQuery = clock.UnixSeconds + RefreshSeconds; }
            else if (command == 0x2a && value <= 1) charging = value != 0;
            else if (command == 0x20 && value == 1) { level = null; charging = false; woken = false; linkUp = true; nextQuery = 0; }
        }
        private void Listen(double seconds, List<string> diagnostics, CancellationToken token)
        {
            var deadline = clock.UnixSeconds + seconds;
            while (clock.UnixSeconds < deadline)
            {
                token.ThrowIfCancellationRequested();
                var data = device.Read(64, 50);
                token.ThrowIfCancellationRequested();
                if (data.Length == 0) continue;
                Handle(data, diagnostics);
                if (level is not null) return;
            }
        }
        private void Write(byte command, byte direction, List<string> diagnostics, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var count = device.Write(MakeFrame(command, direction));
            if (count < 0) throw new IOException($"write -> {count}");
            diagnostics.Add($"    sent class {command:x2} dir {direction:x2}");
        }
        private async Task AskAsync(List<string> diagnostics, CancellationToken token)
        {
            if (linkUp) { linkUp = false; await clock.DelayAsync(TimeSpan.FromSeconds(.6), token).ConfigureAwait(false); }
            level = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt != 0) await clock.DelayAsync(TimeSpan.FromSeconds(.7), token).ConfigureAwait(false);
                if (!woken)
                {
                    Write(2, 0, diagnostics, token); Listen(.05, diagnostics, token);
                    Write(0x2a, 0, diagnostics, token); Listen(.05, diagnostics, token);
                }
                Write(0x2a, 0x80, diagnostics, token); Listen(.05, diagnostics, token);
                Write(0x21, 0x80, diagnostics, token); Listen(.3, diagnostics, token);
                if (level is not null) { woken = true; return; }
            }
            diagnostics.Add("    no battery reply (headset off, or the link is not up yet)");
            woken = false; nextQuery = clock.UnixSeconds + RefreshSeconds;
        }
        public async Task<(int? Level, bool Charging)> PollAsync(List<string> diagnostics, CancellationToken token = default)
        {
            for (int i = 0; i < 128; i++)
            {
                token.ThrowIfCancellationRequested();
                var data = device.Read(64, 1); // Never 0: Python's timed read must not wait forever.
                token.ThrowIfCancellationRequested();
                if (data.Length == 0) break;
                Handle(data, diagnostics);
            }
            if (clock.UnixSeconds >= nextQuery) await AskAsync(diagnostics, token).ConfigureAwait(false);
            return (level, charging);
        }
        public void Dispose() { try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { } }
    }
}

internal sealed class RazerMonotonicClock : IClock
{
    public double UnixSeconds => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
}
