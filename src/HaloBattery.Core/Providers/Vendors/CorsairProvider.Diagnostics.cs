using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class CorsairProvider
{
    private void Listen(IHidDevice dev, CancellationToken token)
    {
        Note("  listening 6 s without writing anything"); double t0 = Now();
        while ((Now() - t0) * 1000 < 6000)
        {
            var r = Read(dev, 64, 250, token);
            if (r.Length != 0) { double ms = (Now() - t0) * 1000; Note($"  [{ms / 1000,6:0.00}s] {Hex(r)}"); }
        }
    }
    private byte[]? ProbeFallback(IHidDevice dev, CancellationToken token)
    {
        Note("  probe: trying the vendor app's fuller sequence (software mode; the headset may pop)");
        try
        {
            WriteLegacy(dev, 8, 2, 0x13, true, token);
            WriteFrame(dev, MakeSoftwareMode(8), true, token);
            WriteLegacy(dev, 8, 2, 0x12, true, token);
            WriteFrame(dev, MakeSoftwareMode(9), true, token);
            Drain(dev, true, token); WriteLegacy(dev, 9, 2, 0x12, true, token);
            double t0 = Now(); var hb = Read(dev, 64, 3000, token);
            if (hb.Length != 0) Note($"  probe: heartbeat answered ({(Now() - t0) * 1000:0} ms): {Hex(hb)}");
            else Note("  probe: no heartbeat after software mode either");
            int[] timeouts = [2000, 4000];
            for (int attempt = 0; attempt < timeouts.Length; attempt++)
            {
                WriteLegacy(dev, 9, 2, 15, true, token); t0 = Now(); var r = Read(dev, 64, timeouts[attempt], token);
                if (r.Length == 0) { Note($"  probe: attempt {attempt + 1}: no reply after {timeouts[attempt]} ms"); continue; }
                Note($"  probe: attempt {attempt + 1} reply ({(Now() - t0) * 1000:0} ms): {Hex(r)}");
                if (ParseLevel(r) is not null) return r;
            }
        }
        catch (Exception e) when (IsIo(e)) { Note("  probe: error in the fuller sequence: " + e.Message); }
        return null;
    }
    private void ProbeCaps(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        foreach (var info in infos)
        {
            token.ThrowIfCancellationRequested(); HidReportLengths? caps;
            try { caps = reportCaps?.Get(info.Path); } catch (Exception) { caps = null; }
            token.ThrowIfCancellationRequested();
            string shown = caps is null ? "?" : $"in/out/feat={caps.Input}/{caps.Output}/{caps.Feature}";
            Note($"  caps: iface={info.InterfaceNumber} {info.UsagePage:x4}:{info.Usage:x4} {shown}");
        }
    }
    private void ProbeMatrix(IReadOnlyList<HidDeviceInfo> infos, int iface, CancellationToken token)
    {
        Note("  probe: write shapes on documented control collections"); byte[] frame = MakeRequest(9, 2, 15);
        foreach (var d in ControlCollections(infos, iface))
        {
            IHidDevice? dev = null;
            try
            {
                try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { Note("  probe: open: " + e.Message); continue; }
                byte[]? accepted = null;
                foreach (var form in new[] { (Label: "write65-rid0", Frame: frame), (Label: "write64-norid", Frame: frame[1..]) })
                {
                    int n; try { n = Write(dev, form.Frame, token); }
                    catch (Exception e) when (IsIo(e)) { n = -1; }
                    Note($"  probe: {form.Label} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4} -> {n}");
                    if (n >= 0) { accepted = form.Frame; break; }
                }
                if (accepted is null) continue;
                double t0 = Now(); var r = Read(dev, 64, 3000, token);
                Note($"  probe: first answer ({(Now() - t0) * 1000:0} ms): {(r.Length == 0 ? "none" : Hex(r))}");
                int next = Write(dev, accepted, token); Note($"  probe: re-ask -> {next}");
                t0 = Now(); r = Read(dev, 64, 3000, token);
                Note($"  probe: ask again ({(Now() - t0) * 1000:0} ms): {(r.Length == 0 ? "none" : Hex(r))}");
                Note("  probe: this collection takes the write - build on it"); break;
            }
            finally { Close(dev); }
        }
    }
}
