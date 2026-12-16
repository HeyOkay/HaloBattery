using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class MchoseProvider
{
    private async Task<(int Level, int Charging, int Model, int Flags)?> ReadCollection(byte[] path, CancellationToken token, bool realtekDongle = false)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            foreach (var channel in new[] { (Report: 0x11, Length: 20), (Report: 0x12, Length: 64) })
            {
                var request = MakeRequest(6, channel.Report, channel.Length);
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    try { Send(dev, request, true, token); }
                    catch (Exception e) when (IsIo(e)) { Note("    send: " + e.Message); break; }
                    await Delay(120, token).ConfigureAwait(false); byte[] response;
                    try { response = Feature(dev, channel.Report, channel.Length + 1, token); }
                    catch (Exception e) when (IsIo(e)) { continue; }
                    if (ParseStatus(response, realtekDongle) is { } got) return got;
                }
            }
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private async Task<(int Level, bool Charging)?> ReadG7(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { dev.SetNonBlocking(true); } catch (Exception e) when (e is not OperationCanceledException) { }
            token.ThrowIfCancellationRequested();
            try { Send(dev, G7Request(), false, token); }
            catch (Exception e) when (IsIo(e)) { Note("    write: " + e.Message); return null; }
            for (int read = 0; read < 25; read++)
            {
                await Delay(20, token).ConfigureAwait(false); byte[] response;
                try { response = Receive(dev, 64, 0, token); }
                catch (Exception e) when (IsIo(e)) { continue; }
                if (ParseG7(response) is { } got) return got;
            }
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
        finally { Close(dev); }
    }
    /// <summary>AJAZZ T520 Max (BatteryTray ajazz_mouse.rs @0d0cb99): the model report first; the
    /// battery frame only when its firmware id is the one BatteryTray tested.</summary>
    private async Task<(int Level, bool Charging)?> ReadT520(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { dev.SetNonBlocking(true); } catch (Exception e) when (e is not OperationCanceledException) { }
            token.ThrowIfCancellationRequested();
            var model = await AskFf01(dev, T520ModelRequest(), r => r.Length >= 2 && r[0] == 0xaa && r[1] == 0x52, token).ConfigureAwait(false);
            string? firmware = model is null ? null : ParseT520Firmware(model);
            Note($"    T520 model: {(model is null ? "no answer" : Hex(model, 40))} firmware={firmware ?? "none"}");
            if (firmware != T520Firmware) return null;
            var reply = await AskFf01(dev, G7Request(), r => ParseT520(r) is not null, token).ConfigureAwait(false);
            if (reply is null) { Note("    T520 battery: no answer"); return null; }
            Note("    T520 battery: " + Hex(reply, 12)); return ParseT520(reply);
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
        finally { Close(dev); }
    }
    /// <summary>One output request on FF01:0010 and up to 25 non-blocking reads 20 ms apart (the
    /// G7 reader's timing); the mouse's own reports in between are skipped.</summary>
    private async Task<byte[]?> AskFf01(IHidDevice dev, byte[] request, Func<byte[], bool> accept, CancellationToken token)
    {
        try { Send(dev, request, false, token); }
        catch (Exception e) when (IsIo(e)) { Note("    write: " + e.Message); return null; }
        for (int read = 0; read < 25; read++)
        {
            await Delay(20, token).ConfigureAwait(false); byte[] response;
            try { response = Receive(dev, 64, 0, token); }
            catch (Exception e) when (IsIo(e)) { continue; }
            if (accept(response)) return response;
        }
        return null;
    }
    private async Task<(int Level, bool Charging)?> ReadA5(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { Send(dev, MakeA5Request(), true, token); }
            catch (Exception e) when (IsIo(e)) { Note("    send: " + e.Message); return null; }
            await Delay(34, token).ConfigureAwait(false);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                if (attempt == 3)
                {
                    try { Send(dev, MakeA5Request(), true, token); }
                    catch (Exception e) when (IsIo(e)) { Note("    send: " + e.Message); return null; }
                    await Delay(34, token).ConfigureAwait(false);
                }
                byte[] response;
                try { response = Feature(dev, 0, 65, token); }
                catch (Exception e) when (IsIo(e)) { response = []; }
                if (ParseA5(response) is { } got) return got;
                await Delay(30, token).ConfigureAwait(false);
            }
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private Task<(int Level, bool Charging)?> ReadMc(byte[] path, CancellationToken token, int pid = 0)
    {
        bool k87 = IsMcKeyboard(pid);          // only the K87 V3 receiver sends the trailer
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (Send(dev, MakeMcRequest(), false, token) != 64) return Task.FromResult<(int, bool)?>(null);
                bool retry = false;
                for (int read = 0; read < 5; read++)
                {
                    var response = Receive(dev, 64, 200, token);
                    if (ParseMcInfo(response, k87) is { } got) return Task.FromResult<(int, bool)?>(got);
                    var payload = McPayload(response, k87);
                    if (payload is not null)
                    {
                        retry = payload[0] == 255 || payload.Length >= 13 && payload[0] == 0x37 && payload[1] == 0x38 && payload[11] is 0 or 1 && payload[12] == 0;
                        break;
                    }
                }
                if (!retry) break;
            }
        }
        catch (Exception e) when (IsIo(e)) { Note("    0x0900: " + e.Message); }
        finally { Close(dev, narrow: true); }
        return Task.FromResult<(int, bool)?>(null);
    }
    private Task<(int? Level, bool Charging)?> ReadHeadset(byte[] path, int pid, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            // BLK (X9) has no AA frame; the R9 answers the AA frame only (mchose.py, #618)
            int[] protocols = pid == 0x6045 || IsV9TurboBare(pid) ? [1] : pid == R9Pid ? [0] : [0, 1];
            foreach (int protocol in protocols)
            {
                var request = protocol == 0 ? AudioRequest() : Status55Request();
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    int sent;
                    try { sent = Send(dev, request, false, token); }
                    catch (Exception e) when (IsIo(e)) { Note("    write: " + e.Message); break; }
                    if (sent < 0) break;
                    byte[] response;
                    try { response = Receive(dev, 64, 400, token); }
                    catch (Exception e) when (IsIo(e)) { Note("    read: " + e.Message); return Task.FromResult<(int?, bool)?>(null); }
                    var got = protocol == 0 ? ParseAudio(response) : ParseStatus55(response);
                    if (got is not null) return Task.FromResult(got);
                }
            }
        }
        catch (Exception e) when (IsIo(e)) { Note("    open: " + e.Message); }
        finally { Close(dev); }
        return Task.FromResult<(int?, bool)?>(null);
    }
}
