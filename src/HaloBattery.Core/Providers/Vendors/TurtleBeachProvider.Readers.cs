using System.Text.Json;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class TurtleBeachProvider
{
    private void RecordDiagnostic(IEnumerable<byte[]> frames)
    { if (StatusRecord(frames) is { } record) Note("    status record: " + record.Value.GetRawText()); }
    private Task<(int? Level, string? Name, bool? Charging)> ReadSinf(byte[] path, CancellationToken token) => ReadSwarm(path, true, token);
    private Task<(int? Level, string? Name, bool? Charging)> ReadGsiOnly(byte[] path, CancellationToken token) => ReadSwarm(path, false, token);
    private async Task<(int? Level, string? Name, bool? Charging)> ReadSwarm(byte[] path, bool sinfFirst, CancellationToken token)
    {
        ITurtleBeachSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception error) when (IsIo(error)) { Note("    open: " + error.Message); return (null, null, null); }
            var frames = new List<byte[]>(); int? level = null; string? name = null; bool payloadSeen = false; int budget = TotalReads;
            foreach (var item in new[] { (Tag: "SInf", Request: AskSinf(), Reads: SinfReads), (Tag: "GSI", Request: AskGsi(), Reads: MaxReads), (Tag: "GSI fresh token", Request: AskGsiFresh(), Reads: MaxReads) })
            {
                if (!sinfFirst && item.Tag == "SInf") continue;
                if (level is not null) break; int count = item.Reads;
                if (item.Tag == "GSI fresh token" && !payloadSeen)
                { count = Math.Min(count, FreshShortReads); Note("    (opener and record ask were silent; the fallback goes out short)"); }
                int sent;
                try { sent = Send(dev, item.Request, token); }
                catch (Exception error) when (IsIo(error)) { Note($"    {item.Tag} write: {error.Message}"); return (level, name, null); }
                if (sent != item.Request.Length) { Note($"    {item.Tag} write returned {sent} of {item.Request.Length} bytes"); continue; }
                int got = 0;
                for (int i = 0; i < count; i++)
                {
                    if (budget <= 0) { Note($"    {item.Tag}: the read budget is spent"); break; }
                    budget--; await Delay(PacketDelay, token).ConfigureAwait(false); byte[] frame;
                    try { frame = Receive(dev, token); }
                    catch (Exception error) when (IsIo(error)) { Note($"    {item.Tag} read: {error.Message}"); break; }
                    if (frame.Length != 0)
                    {
                        frames.Add(frame.ToArray()); got++;
                        if (frame.Length > 3 && frame[1] > 0) payloadSeen = true;
                    }
                    (level, name) = StatusFromDocuments(JsonDocuments(StripFrames(frames))); if (level is not null) break;
                }
                Note($"    {item.Tag}: {got} replies");
            }
            bool? charging = ChargingFromDocuments(JsonDocuments(StripFrames(frames)));
            if (level is not null) { Note($"    -> '{name ?? "the headset"}': {level}%" + (charging == true ? ", charging" : "")); RecordDiagnostic(frames); }
            else Note($"    no GSI record in {frames.Count} replies" + (frames.Count != 0 ? ", last: " + Hex(frames[^1]) : ""));
            return (level, name, charging);
        }
        finally { Close(dev); }
    }
    private async Task<(int? Level, string? Name, bool? Charging)> ReadCoap(byte[] path, CancellationToken token)
    {
        ITurtleBeachSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception error) when (IsIo(error)) { Note("    open: " + error.Message); return (null, null, null); }
            bool CoapSend(byte[] frame)
            {
                byte[] request = [OutReportId, (byte)(frame.Length & 255), (byte)((frame.Length >> 8) & 255), .. frame];
                if (request.Length < MessageSize) Array.Resize(ref request, MessageSize);
                int sent;
                try { sent = Send(dev, request, token); }
                catch (Exception error) when (IsIo(error)) { Note("    write: " + error.Message); return false; }
                if (sent < 0) { Note($"    write refused ({sent})"); return false; } return true;
            }
            void Drain(int count)
            {
                for (int i = 0; i < count; i++) try { Receive(dev, token); } catch (Exception error) when (IsIo(error)) { }
                token.ThrowIfCancellationRequested(); drainObserver?.Invoke(count); token.ThrowIfCancellationRequested();
            }
            Drain(5); if (!CoapSend(RaceFrame(RaceCoapClientEnable))) return (null, null, null);
            await Delay(CoapEnablePause, token).ConfigureAwait(false); Drain(5);
            if (!CoapSend(RaceFrame(RaceCoapUsb, CoapGet("GSI")))) return (null, null, null);
            var frames = new List<byte[]>(); int? level = null; string? name = null;
            for (int i = 0; i < CoapReads; i++)
            {
                await Delay(CoapPollDelay, token).ConfigureAwait(false); byte[] frame;
                try { frame = Receive(dev, token); }
                catch (Exception error) when (IsIo(error)) { Note("    read: " + error.Message); break; }
                if (frame.Length == 0) continue;
                frames.Add(frame.ToArray()); (level, name) = StatusFromDocuments(JsonDocuments(StripFrames(frames)));
                if (level is not null) break;
            }
            if (level is null) (level, name) = StatusFromDocuments(JsonDocuments(StripFrames(frames)));
            Note($"    CoAP /GSI: {frames.Count} replies" + (level is not null ? $"  -> {level}%" : ", no level in them") + (level is null && frames.Count != 0 ? ", last: " + Hex(frames[^1]) : ""));
            RecordDiagnostic(frames); return (level, name, null);
        }
        finally { Close(dev); }
    }
}
