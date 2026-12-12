using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Host;

namespace HaloBattery.Tests;

public sealed class NativeUpdateQaBoundaryTests
{
    [Fact]
    public async Task UnsignedUpdaterCommandCannotReachAnyHandlerWithoutTheMatchingNonce()
    {
        string nonce = "unsigned_" + Guid.NewGuid().ToString("N");
        int dispatched = 0;
        using var server = new ShellQaServer(nonce, (request, _) =>
        {
            Interlocked.Increment(ref dispatched);
            Assert.Equal("native-unsigned-update-check", request["command"]!.GetValue<string>());
            return Task.FromResult<JsonObject?>(new() { ["Accepted"] = true });
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var client = new NamedPipeClientStream(".", server.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeout.Token);
        using var writer = new StreamWriter(client, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);
        await writer.WriteLineAsync(new JsonObject { ["nonce"] = "wrong", ["command"] = "native-unsigned-update-check" }.ToJsonString());
        var denied = JsonNode.Parse((await reader.ReadLineAsync(timeout.Token))!)!;
        Assert.False(denied["ok"]!.GetValue<bool>());
        Assert.Equal(0, Volatile.Read(ref dispatched));
        await writer.WriteLineAsync(new JsonObject { ["nonce"] = nonce, ["command"] = "native-unsigned-update-check" }.ToJsonString());
        var accepted = JsonNode.Parse((await reader.ReadLineAsync(timeout.Token))!)!;
        Assert.True(accepted["ok"]!.GetValue<bool>());
        Assert.Equal(1, Volatile.Read(ref dispatched));
    }
}
