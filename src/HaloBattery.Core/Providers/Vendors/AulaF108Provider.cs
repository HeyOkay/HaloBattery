using System.ComponentModel;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/aula_f108.py + test_aula_f108.py. meitar/aula-driver985df39f
// WirelessAulaDevice.swift82-95,174-185; measured Windows PR402 33-byte status.
public sealed class AulaF108Provider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps caps;
    private readonly bool nativeWriteErrorsAsNegative, legacyWithoutReportMetadata;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private readonly List<string> diagnostics = [];
    public string Name => "aula_f108";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    public AulaF108Provider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, bool? nativeWriteErrorsAsNegative = null, bool legacyWithoutReportMetadata = false)
    { this.transport = transport; this.caps = caps ?? new GenericWindowsReportCaps(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; this.legacyWithoutReportMetadata = legacyWithoutReportMetadata; }
    public static byte[] MakeRequest() { var r = new byte[33]; r[1] = 0x20; r[2] = 1; r[32] = 0x21; return r; }
    public static int? ParseReply(ReadOnlySpan<byte> report)
    {
        if (report.Length == 33 && report[0] == 0) report = report[1..];
        if (report.Length != 32 || report[0] != 0x20 || report[1] != 1 || report[2] != 0 || report[3] > 100) return null;
        int sum = 0; foreach (byte value in report[..31]) sum += value; return (sum & 255) == report[31] ? report[3] : null;
    }
    public static byte[]? ReceiverPath(byte[]? path)
    { if (path is null) return null; try { return ReceiverPath(KeyboardReceiverIdentity.StrictUtf8.GetString(path)); } catch (System.Text.DecoderFallbackException) { return null; } }
    public static byte[]? ReceiverPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Contains('\0')) return null;
        try { _ = KeyboardReceiverIdentity.StrictUtf8.GetByteCount(path); return KeyboardReceiverIdentity.StrictUtf8.GetBytes(KeyboardReceiverIdentity.CaseFold(path)); }
        catch (System.Text.EncoderFallbackException) { return null; }
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = LegacyKeyAliases;
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { aliases.Clear(); foreach (var p in before) aliases[p.Key] = p.Value; throw; } finally { gate.Release(); }
    }
    public Task<int?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    private int? Query(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); int expected = 33;
            if (!legacyWithoutReportMetadata)
            {
                token.ThrowIfCancellationRequested(); var metadata = caps.Get(path); token.ThrowIfCancellationRequested();
                if (metadata is null || metadata.Input < 33 || metadata.Output < 33) { diagnostics.Add("  incompatible report contract; not querying"); return null; }
                expected = metadata.Output;
            }
            int sent; token.ThrowIfCancellationRequested();
            try { sent = dev.Write(MakeRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { sent = -1; }
            token.ThrowIfCancellationRequested(); if (sent != expected) { diagnostics.Add("  battery request was not written in full"); return null; }
            for (int i = 0; i < 4; i++)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(33, 150); token.ThrowIfCancellationRequested();
                if (ParseReply(reply) is { } level) { diagnostics.Add($"  {Convert.ToHexString(reply)} -> {level}%"); return level; }
            }
            diagnostics.Add("  no valid battery reply"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  HID I/O: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); aliases.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x05ac); } catch (Exception e) when (IsIo(e)) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var eligible = new SortedDictionary<string, (HidDeviceInfo Info, byte[] Normalized)>(StringComparer.Ordinal);
        foreach (var d in infos)
        {
            if (d.VendorId != 0x05ac || d.ProductId != 0x024f || d.InterfaceNumber != 3 || d.UsagePage != 0xff60 || d.Usage != 0x61 || d.Product is null || !HidProductIdentity.CaseFoldEqualsAscii(KeyboardReceiverIdentity.Strip(d.Product), "F108Pro Dongle")) continue;
            var path = ReceiverPath(d.Path); if (path is null) continue; eligible.TryAdd(Convert.ToHexString(path), (d, path));
        }
        var output = new List<DeviceStatus>();
        foreach (var pair in eligible.Values)
        {
            var level = Query(pair.Info.Path, token); token.ThrowIfCancellationRequested(); if (level is null) continue;
            byte[] identity = [.. "path:"u8, .. pair.Normalized]; string key = "aula_f108:024f:" + Convert.ToHexString(SHA256.HashData(identity)).ToLowerInvariant();
            output.Add(new(key, "AULA F108 Pro", level, Source: Name, Kind: "keyboard", ChargingKnown: false));
        }
        if (eligible.Count == 1 && output.Count == 1) aliases["aula_f108:024f"] = output[0].Key;
        token.ThrowIfCancellationRequested(); return output;
    }
}
