using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class SteelSeriesProvider
{
    private byte[]? Read(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return null; }
            Write(dev, Request(), token); byte[]? first = null;
            double end = clock.UnixSeconds + timeoutSeconds;
            while (clock.UnixSeconds < end)
            {
                var response = Receive(dev, token); if (response.Length == 0) continue;
                if (response[0] == 0xb0) { Note("  reply: " + Hex(response, 8)); return response; }
                first ??= response.ToArray();
            }
            Note(first is not null ? "  reply (not b0): " + Hex(first, 8) : "  no reply"); return first;
        }
        catch (Exception e) when (IsIo(e)) { Note("  error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private byte[]? ReadMouse(byte[] path, SteelSeriesParser? parser, SteelSeriesMouseExchange? exchange, CancellationToken token)
    {
        exchange ??= new(MouseRequest(), 0xaa); IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return null; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    var request = new byte[Math.Max(64, exchange.Request.Length)]; exchange.Request.CopyTo(request, 0); Write(dev, request, token);
                }
                catch (Exception e) when (IsIo(e)) { Note("  write: " + e.Message); continue; }
                for (int read = 0; read < 6; read++)
                {
                    var response = Receive(dev, token); if (response.Length == 0) continue;
                    if (response[0] == exchange.Echo || response[0] == 0 && response.Length > 1 && response[1] == exchange.Echo)
                    { Note($"  reply ({exchange.Echo:x2} echo): " + Hex(response, 8)); return response; }
                    if (parser is SteelSeriesParser modelParser && Parse(modelParser, response).Online)
                    { Note($"  reply (no {exchange.Echo:x2} echo, read the way rivalcfg does): " + Hex(response, 8)); return response; }
                    Note($"  reply (no {exchange.Echo:x2} echo): " + Hex(response, 8)); break;
                }
            }
            Note($"  no reply with the {exchange.Echo:x2} echo"); return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private ((int? Level, bool Charging, bool Online) Reading, bool Answered) RunExchange(byte[] path,
        SteelSeriesClassicExchange exchange, bool reportIdZero, CancellationToken token)
    {
        IHidDevice? dev = null; bool answered = false;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { Note("  open: " + e.Message); return (NoReading, false); }
            byte[]? Ask(byte[] request, Func<byte[], bool> accept)
            {
                if (reportIdZero) request = [0, .. request];
                Write(dev, request, token); double end = clock.UnixSeconds + timeoutSeconds;
                while (clock.UnixSeconds < end)
                {
                    var response = Receive(dev, token);
                    if (response.Length != 0 && accept(response))
                    {
                        Note("  " + Hex(request, 2) + " -> " + Hex(response, 8)); answered = true; return response;
                    }
                }
                Note("  " + Hex(request, 2) + " -> no reply"); return null;
            }
            return (Exchange(exchange, Ask), answered);
        }
        catch (Exception e) when (IsIo(e)) { Note("  error: " + e.Message); return (NoReading, answered); }
        finally { Close(dev); }
    }
}
