using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Razer;

// providers/blackshark.py; OpenRazer PR #2862, razerblackshark_driver,
// FalconHeavy57/openrazer 1125585244f3c89a895523a53793b8045eef125d
// driver/razerblackshark_driver.h L31-83. Only the exact PA identities in
// RazerProvider authorize these bytes. Helpers are not independent providers.
public class BlacksharkProtocol(IHidTransport transport, IClock clock)
{
    public const int ReportLength = 64;
    public const byte BatteryCommand = 0x21, ChargingCommand = 0x2a;
    protected virtual int WakeAttempts => 4;
    public static bool IsCandidate(HidDeviceInfo info) => info.UsagePage is 0xff00 or 0xff14;
    // 0A49: BlackShark V2 Pro for Xbox receiver, the same PA exchange in BatteryHub
    // (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/razer_headset.cpp at 1f964ae1,
    // after WilsonMerlo/BatteryTray RazerHeadsetProtocol.cs; untested there and here.
    public static bool IsPrimaryPid(ushort pid) => pid is 0x0555 or 0x0556 or 0x0583 or 0x0a49;
    public static byte[] FrameQuery(byte command, byte type = 3)
    {
        var frame = new byte[64];
        frame[0] = 2; frame[1] = 0x80; frame[2] = 8; frame[5] = 0x50;
        frame[6] = 0x41; frame[7] = 8; frame[9] = type; frame[10] = command;
        return frame;
    }
    public static byte[] FrameRemote(bool on)
    {
        var frame = FrameQuery(0xe1, 2);
        frame[2] = 7; frame[7] = 0x0e; frame[11] = (byte)(on ? 1 : 0);
        return frame;
    }
    public static byte[]? ParseReply(ReadOnlySpan<byte> data, byte command)
    {
        foreach (var offset in new[] { 0, -1 })
        {
            int index = 12 + offset;
            if (data.Length > index + 3 && (offset == -1 || data[0] == 2) && data[index] == command && data[index + 1] == 1)
                return data.Slice(index + 3, Math.Min(data.Length - index - 3, Math.Max((int)data[index + 2], 1))).ToArray();
        }
        return null;
    }
    protected virtual Session Open(byte[] path, List<string> diagnostics) => new(transport.OpenPath(path), clock, diagnostics);
    public virtual async Task<(string State, int? Level, bool? Charging)> ReadBatteryAsync(byte[] path, List<string> diagnostics, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Session session;
        try { session = Open(path, diagnostics); }
        catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    open: " + error.Message); return ("fail", null, false); }
        try
        {
            bool woke = false;
            for (int reopen = 0; reopen < 2; reopen++)
            {
                for (int attempt = 0; attempt < WakeAttempts; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    if (session.Write(FrameRemote(true))) { woke = true; break; }
                    await clock.DelayAsync(TimeSpan.FromSeconds(.15 * (attempt + 1)), token).ConfigureAwait(false);
                }
                if (woke || reopen != 0) break;
                diagnostics.Add("    reopening the receiver");
                session.Dispose();
                await clock.DelayAsync(TimeSpan.FromSeconds(.3), token).ConfigureAwait(false);
                try { session = Open(path, diagnostics); }
                catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    reopen: " + error.Message); return ("nowake", null, false); }
            }
            if (!woke) { diagnostics.Add("    receiver does not accept commands (headset off or USB asleep)"); return ("nowake", null, false); }
            await clock.DelayAsync(TimeSpan.FromSeconds(.035), token).ConfigureAwait(false);
            var battery = await session.QueryAsync(BatteryCommand, token).ConfigureAwait(false);
            if (battery is null || battery.Length == 0) return ("offline", null, false);
            if (battery[0] > 100) { diagnostics.Add($"    unexpected battery value: {battery[0]}"); return ("offline", null, false); }
            var charging = await session.QueryAsync(ChargingCommand, token).ConfigureAwait(false);
            // A missing charge reply must not manufacture a falling edge.
            return ("ok", battery[0], charging is { Length: > 0 } ? charging[0] != 0 : null);
        }
        catch (OperationCanceledException)
        {
            // A cancellation can occur in the initial wake delay, before the
            // first query's own finally. Leave accepted remote mode before close.
            await session.LeaveRemoteAsync().ConfigureAwait(false); throw;
        }
        finally { session.Dispose(); }
    }
    public class Session(IHidDevice device, IClock clock, List<string> diagnostics) : IDisposable
    {
        private bool remoteActive;
        public virtual bool Write(byte[] frame)
        {
            bool remoteOn = frame.Length > 11 && frame[10] == 0xe1 && frame[11] != 0;
            bool previouslyActive = remoteActive;
            if (remoteOn) remoteActive = true; // Throw may follow an accepted native write.
            try
            {
                int count = device.Write(frame);
                if (count >= 0)
                {
                    if (frame.Length > 11 && frame[10] == 0xe1) remoteActive = frame[11] != 0;
                    return true; // Python accepts zero/short nonnegative writes.
                }
                if (remoteOn) remoteActive = previouslyActive; // Explicit refusal is not acceptance.
                diagnostics.Add($"    write -> {count}");
            }
            catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    write: " + error.Message); }
            return false;
        }
        private void Drain(CancellationToken token)
        {
            try { for (int i = 0; i < 32; i++) { token.ThrowIfCancellationRequested(); if (device.Read(64, 5).Length == 0) break; } }
            catch (Exception error) when (error is IOException or ArgumentException) { }
        }
        private async ValueTask RemoteAsync(bool on, CancellationToken token)
        {
            // Record an OFF attempt even when HID rejects it: an outer cancel
            // cleanup must not invent a second retry absent from the source.
            if (!on) remoteActive = false;
            Write(FrameRemote(on));
            await clock.DelayAsync(TimeSpan.FromSeconds(.035), token).ConfigureAwait(false);
        }
        public async ValueTask LeaveRemoteAsync()
        {
            if (remoteActive) await RemoteAsync(false, CancellationToken.None).ConfigureAwait(false);
        }
        public virtual async Task<byte[]?> QueryAsync(byte command, CancellationToken token = default)
        {
            Drain(token);
            byte[]? result = null;
            // Python always leaves remote mode at query completion. Extend the
            // same cleanup to cancellation; no new query/retry is introduced.
            try
            {
                await RemoteAsync(true, token).ConfigureAwait(false);
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    await RemoteAsync(true, token).ConfigureAwait(false);
                    if (!Write(FrameQuery(command))) break;
                    double deadline = clock.UnixSeconds + .15;
                    while (clock.UnixSeconds < deadline)
                    {
                        token.ThrowIfCancellationRequested();
                        byte[]? data;
                        try { data = device.Read(64, 50); }
                        catch (Exception error) when (error is IOException or ArgumentException) { diagnostics.Add("    read: " + error.Message); data = null; }
                        if (data is null || data.Length == 0) continue;
                        result = ParseReply(data, command);
                        if (result is not null) { diagnostics.Add($"    cmd {command:x2} attempt {attempt + 1}: {Convert.ToHexString(data.AsSpan(0, Math.Min(20, data.Length))).ToLowerInvariant()}"); break; }
                    }
                    if (result is not null) break;
                    diagnostics.Add($"    cmd {command:x2} attempt {attempt + 1}: no reply");
                }
                return result;
            }
            finally { await RemoteAsync(false, CancellationToken.None).ConfigureAwait(false); }
        }
        public virtual void Dispose()
        {
            // Narrow cancellation/error extension: one sourced remote-OFF attempt
            // before closing an accepted/ambiguous wake, never an added query or
            // retry. Ordinary completed query traces remain identical to Python.
            if (remoteActive) { remoteActive = false; Write(FrameRemote(false)); }
            try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { }
        }
    }
}
