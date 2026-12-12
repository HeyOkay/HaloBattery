using System.Buffers.Binary;
using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using HaloBattery.Core.Interprocess;

namespace HaloBattery.Tests;

public sealed class SplitPipeTests
{
    private const string Sid = "S-1-5-21-1-2-3-1000";
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);

    private static MemoryStream Frame(string json)
    {
        byte[] data = Encoding.UTF8.GetBytes(json);
        var stream = new MemoryStream();
        byte[] prefix = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(prefix, data.Length);
        stream.Write(prefix); stream.Write(data); stream.Position = 0;
        return stream;
    }

    [Fact]
    public async Task FramingRoundTripsUnicodeJsonAndSurvivesFragmentedReads()
    {
        var (left, right) = DuplexStream.Pair();
        using (left) using (right)
        {
            var message = new SplitPipeMessage { Id = 42, Operation = "settings", Authentication = SplitPipeProtocol.NewToken(),
                Payload = new JsonObject { ["name"] = "Мышь 日本語", ["nullable"] = null,
                    ["nested"] = new JsonObject { ["value"] = 123 } } };
            await SplitPipeProtocol.WriteAsync(left, message);
            var actual = await SplitPipeProtocol.ReadAsync(right).AsTask().WaitAsync(Deadline);
            Assert.Equal(42, actual.Id); Assert.Equal(message.Operation, actual.Operation);
            Assert.Equal(message.Authentication, actual.Authentication);
            Assert.True(JsonNode.DeepEquals(message.Payload, actual.Payload));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MaxValue)]
    [InlineData(SplitPipeProtocol.MaximumMessageBytes + 1)]
    public async Task InvalidLengthIsRejectedBeforeReadingItsBody(int length)
    {
        byte[] prefix = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(prefix, length);
        using var stream = new MemoryStream(prefix);
        await Assert.ThrowsAsync<InvalidDataException>(async () => { _ = await SplitPipeProtocol.ReadAsync(stream); });
        Assert.Equal(4, stream.Position);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(6)]
    public async Task TruncatedHeaderAndBodyCannotBecomeAValidMessage(int retained)
    {
        using var complete = Frame("{\"operation\":\"x\"}");
        using var stream = new MemoryStream(complete.ToArray()[..retained]);
        await Assert.ThrowsAsync<EndOfStreamException>(async () => { _ = await SplitPipeProtocol.ReadAsync(stream); });
    }

    [Fact]
    public async Task OutboundSizeLimitDoesNotWriteAPartialFrame()
    {
        using var stream = new MemoryStream();
        var message = new SplitPipeMessage { Operation = "oversized", Payload = new JsonObject
            { ["data"] = new string('x', SplitPipeProtocol.MaximumMessageBytes) } };
        await Assert.ThrowsAsync<InvalidDataException>(async () => await SplitPipeProtocol.WriteAsync(stream, message));
        Assert.Equal(0, stream.Length);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{\"version\":2,\"operation\":\"x\"}")]
    [InlineData("{\"id\":-1,\"operation\":\"x\"}")]
    [InlineData("{\"replyTo\":-1,\"operation\":\"x\"}")]
    [InlineData("{\"id\":1,\"replyTo\":2,\"operation\":\"x\"}")]
    [InlineData("{\"operation\":null}")]
    [InlineData("{\"operation\":\" \"}")]
    [InlineData("{\"operation\":\"x\",\"authentication\":null}")]
    public async Task InvalidEnvelopeIsRejected(string json)
    {
        using var frame = Frame(json);
        await Assert.ThrowsAsync<InvalidDataException>(async () => { _ = await SplitPipeProtocol.ReadAsync(frame); });
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{\"id\":\"wrong type\",\"operation\":\"x\"}")]
    [InlineData("{\"id\":9223372036854775808,\"operation\":\"x\"}")]
    public async Task MalformedJsonIsNotDispatched(string json)
    {
        using var frame = Frame(json);
        await Assert.ThrowsAsync<JsonException>(async () => { _ = await SplitPipeProtocol.ReadAsync(frame); });
    }

    [Fact]
    public async Task ExcessiveJsonDepthIsRejected()
    {
        using var frame = Frame("{\"operation\":\"x\",\"payload\":{\"nested\":" + new string('[', 40) + "0" + new string(']', 40) + "}}");
        await Assert.ThrowsAsync<JsonException>(async () => { _ = await SplitPipeProtocol.ReadAsync(frame); });
    }

    [Fact]
    public void AuthenticationRejectsNullWrongLengthAndWrongToken()
    {
        string token = SplitPipeProtocol.NewToken();
        Assert.Equal(64, token.Length); Assert.All(token, c => Assert.True(Uri.IsHexDigit(c)));
        Assert.True(SplitPipeProtocol.TokenMatches(token, token));
        Assert.False(SplitPipeProtocol.TokenMatches(token, null));
        Assert.False(SplitPipeProtocol.TokenMatches(null, token));
        Assert.False(SplitPipeProtocol.TokenMatches(token, token[..63]));
        string changed = (token[0] == '0' ? "1" : "0") + token[1..];
        Assert.False(SplitPipeProtocol.TokenMatches(token, changed));
        Assert.False(SplitPipeProtocol.TokenMatches(token, new string('é', 64)));
        Assert.False(SplitPipeProtocol.TokenMatches(new string('?', 64), new string('é', 64)));
    }

    [Fact]
    public async Task WrongAuthenticationClosesTheStreamBeforeInvokingAnyHandler()
    {
        var (left, right) = DuplexStream.Pair(); using (right)
        {
            await using var peer = new SplitPipePeer(left, SplitPipeProtocol.NewToken());
            int calls = 0; Exception? failure = null;
            peer.Request = (_, _, _) => { calls++; return Task.FromResult<JsonObject?>(null); };
            peer.Disconnected += error => failure = error;
            peer.Start();
            await SplitPipeProtocol.WriteAsync(right, new() { Id = 1, Operation = "quit", Authentication = SplitPipeProtocol.NewToken() });
            await peer.Completion.WaitAsync(Deadline);
            Assert.Equal(0, calls); Assert.IsType<UnauthorizedAccessException>(failure); Assert.True(left.Disposed);
        }
    }

    [Fact]
    public async Task NestedDuplexRequestDoesNotBlockTheReplyReader()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        client.Request = (operation, payload, _) => Task.FromResult<JsonObject?>(new JsonObject { ["nested"] = operation, ["value"] = payload!["value"]!.GetValue<int>() + 1 });
        server.Request = async (_, _, cancel) => await server.CallAsync("diagnostics", new JsonObject { ["value"] = 41 }, cancel);
        client.Start(); server.Start();
        var reply = await client.CallAsync("settings").WaitAsync(Deadline);
        Assert.Equal("diagnostics", reply!["nested"]!.GetValue<string>()); Assert.Equal(42, reply["value"]!.GetValue<int>());
        Assert.Equal(0, client.PendingRequests); Assert.Equal(0, server.PendingRequests);
    }

    [Fact]
    public async Task ConcurrentCallsKeepTheirCorrelationAndSerializedFrames()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        server.Request = async (_, payload, _) => { await Task.Yield(); return payload; };
        client.Start(); server.Start();
        Task<JsonObject?>[] calls = Enumerable.Range(0, 32).Select(value => client.CallAsync("echo", new JsonObject { ["value"] = value })).ToArray();
        var replies = await Task.WhenAll(calls).WaitAsync(Deadline);
        Assert.Equal(Enumerable.Range(0, 32), replies.Select(reply => reply!["value"]!.GetValue<int>()));
        Assert.Equal(0, client.PendingRequests);
    }

    [Fact]
    public async Task ResponseWrittenIsAFlushedReplyBarrierAndExcludesNotifications()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        var notified = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var flushed = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        int barriers = 0;
        server.Request = (operation, _, _) =>
        {
            if (operation == "notification") notified.TrySetResult();
            return Task.FromResult<JsonObject?>(new JsonObject { ["ok"] = true });
        };
        server.ResponseWritten += operation =>
        {
            Interlocked.Increment(ref barriers);
            flushed.TrySetResult(right.Flushes > 0 ? operation : "not-flushed");
        };
        client.Start(); server.Start();
        await client.NotifyAsync("notification"); await notified.Task.WaitAsync(Deadline);
        Assert.Equal(0, barriers); Assert.Equal(0, right.Flushes);
        var reply = await client.CallAsync("quit").WaitAsync(Deadline);
        Assert.True(reply!["ok"]!.GetValue<bool>());
        Assert.Equal("quit", await flushed.Task.WaitAsync(Deadline)); Assert.Equal(1, barriers);
    }

    [Fact]
    public async Task CallerCancellationAfterSendingDoesNotPoisonTheNextRequest()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Request = async (operation, _, cancel) =>
        {
            if (operation == "hold") { entered.TrySetResult(); await release.Task.WaitAsync(cancel); }
            return new JsonObject { ["operation"] = operation };
        };
        client.Start(); server.Start();
        using var stop = new CancellationTokenSource();
        Task<JsonObject?> held = client.CallAsync("hold", cancel: stop.Token);
        await entered.Task.WaitAsync(Deadline); stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await held);
        Assert.Equal(0, client.PendingRequests);
        var next = await client.CallAsync("echo").WaitAsync(Deadline);
        Assert.Equal("echo", next!["operation"]!.GetValue<string>());
        release.TrySetResult();
    }

    [Fact]
    public async Task DisconnectDrainsPendingRequestsAndClosesBothEndpoints()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Request = async (_, _, cancel) => { entered.TrySetResult(); await Task.Delay(Timeout.Infinite, cancel); return null; };
        client.Start(); server.Start();
        Task<JsonObject?> pending = client.CallAsync("waiting");
        await entered.Task.WaitAsync(Deadline); await server.DisposeAsync();
        await client.Completion.WaitAsync(Deadline);
        await Assert.ThrowsAnyAsync<IOException>(async () => await pending);
        Assert.Equal(0, client.PendingRequests); Assert.True(left.Disposed); Assert.True(right.Disposed);
        await Assert.ThrowsAsync<IOException>(() => client.CallAsync("after-close"));
    }

    [Fact]
    public async Task RequestHandlerCanDisposeItsPeerWithoutWaitingForItself()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.Request = async (_, _, _) => { await server.DisposeAsync(); finished.TrySetResult(); return null; };
        client.Start(); server.Start();
        Task<JsonObject?> call = client.CallAsync("close");
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<IOException>(async () => await call);
        Assert.Equal(0, client.PendingRequests);
    }

    [Fact]
    public async Task HandlerBoundRejectsTheSixtyFifthConcurrentOperation()
    {
        var (left, right) = DuplexStream.Pair(); string token = SplitPipeProtocol.NewToken();
        await using var client = new SplitPipePeer(left, token);
        await using var server = new SplitPipePeer(right, token);
        var full = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int entered = 0; Exception? disconnected = null;
        server.Request = async (_, _, cancel) =>
        {
            if (Interlocked.Increment(ref entered) == 64) full.TrySetResult();
            await Task.Delay(Timeout.Infinite, cancel); return null;
        };
        server.Disconnected += failure => disconnected = failure;
        client.Start(); server.Start();
        for (int index = 0; index < 64; index++) await client.NotifyAsync("hold");
        await full.Task.WaitAsync(Deadline); await client.NotifyAsync("over-limit");
        await server.Completion.WaitAsync(Deadline);
        Assert.Equal(64, entered); Assert.IsType<InvalidDataException>(disconnected);
    }

    [Fact]
    public async Task CancellationMidFrameClosesTheCorruptedStream()
    {
        using var stop = new CancellationTokenSource();
        var stream = new CancelPayloadStream(stop);
        await using var peer = new SplitPipePeer(stream, SplitPipeProtocol.NewToken());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => peer.CallAsync("partial", cancel: stop.Token));
        Assert.True(stream.Disposed); Assert.Equal(0, peer.PendingRequests);
        await Assert.ThrowsAsync<IOException>(() => peer.CallAsync("cannot-reuse"));
    }

    [Fact]
    public void ProfileIdentityNormalizesCaseSeparatorsAndDotSegments()
    {
        string root = Path.Combine(Path.GetTempPath(), "HaloBattery.Pipe.Tests");
        string first = UserPipeEndpoint.ProfileKey(Path.Combine(root, "profile"), Sid);
        string equivalent = UserPipeEndpoint.ProfileKey((root + "/PROFILE/./").ToUpperInvariant(), Sid);
        Assert.Equal(first, equivalent); Assert.Equal(32, first.Length);
        Assert.NotEqual(first, UserPipeEndpoint.ProfileKey(Path.Combine(root, "other"), Sid));
        Assert.NotEqual(first, UserPipeEndpoint.ProfileKey(Path.Combine(root, "profile"), "S-1-5-21-1-2-3-1001"));
    }

    [Fact]
    public void ProtectedDaclGrantsOnlyTheSuppliedSid()
    {
        var descriptor = new RawSecurityDescriptor(UserPipeEndpoint.SecurityDescriptor(Sid));
        Assert.True(descriptor.ControlFlags.HasFlag(ControlFlags.DiscretionaryAclProtected));
        var ace = Assert.IsType<CommonAce>(Assert.Single(descriptor.DiscretionaryAcl!.Cast<GenericAce>()));
        Assert.Equal(AceQualifier.AccessAllowed, ace.AceQualifier);
        Assert.Equal(new SecurityIdentifier(Sid), ace.SecurityIdentifier);
        Assert.Equal(0x10000000, ace.AccessMask); Assert.Equal(AceFlags.None, ace.AceFlags);
    }

    [Fact]
    public async Task CurrentUserLocalPipeConnectsDuplexAndCannotBeReclaimedByAnotherServer()
    {
        // Local kernel IPC only; no TCP/network, hardware or application process.
        string profile = Path.Combine(Path.GetTempPath(), "HaloBattery.Pipe.Tests", Guid.NewGuid().ToString("N"));
        string name = UserPipeEndpoint.Name(profile, SplitPipeProtocol.NewToken());
        using var server = UserPipeEndpoint.CreateServer(name);
        Assert.Throws<Win32Exception>(() => UserPipeEndpoint.CreateServer(name));
        using var client = UserPipeEndpoint.CreateClient(name);
        using var timeout = new CancellationTokenSource(Deadline);
        Task accepting = server.WaitForConnectionAsync(timeout.Token);
        await client.ConnectAsync(timeout.Token); await accepting;
        await client.WriteAsync(new byte[] { 42 }, timeout.Token);
        byte[] value = new byte[1]; await server.ReadExactlyAsync(value, timeout.Token);
        Assert.Equal(42, value[0]);
        await server.WriteAsync(new byte[] { 43 }, timeout.Token);
        await client.ReadExactlyAsync(value, timeout.Token); Assert.Equal(43, value[0]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("S-1-")]
    [InlineData("S-1---")]
    [InlineData("S-1-5-21-1-2-3-1000)(A;;GA;;;WD")]
    [InlineData("S-1-5-21-1-2-3-1000\n")]
    public void MalformedSidCannotInjectAnotherAclEntry(string sid) =>
        Assert.ThrowsAny<ArgumentException>(() => UserPipeEndpoint.SecurityDescriptor(sid));

    [Theory]
    [InlineData("")]
    [InlineData("../other")]
    [InlineData("\\\\server\\pipe\\other")]
    [InlineData("other:pipe")]
    [InlineData("with space")]
    public void ServerAndClientRejectUntrustedPipePaths(string name)
    {
        Assert.Throws<ArgumentException>(() => UserPipeEndpoint.CreateClient(name));
        Assert.Throws<ArgumentException>(() => UserPipeEndpoint.CreateServer(name));
    }

    private sealed class DuplexStream(Channel<byte[]> input, Channel<byte[]> output) : Stream
    {
        private byte[]? current;
        private int offset;
        public int Flushes;
        public bool Disposed { get; private set; }
        public static (DuplexStream Left, DuplexStream Right) Pair()
        {
            var left = Channel.CreateUnbounded<byte[]>(); var right = Channel.CreateUnbounded<byte[]>();
            return (new(left, right), new(right, left));
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (buffer.IsEmpty) return 0;
            if (current is null || offset == current.Length)
            {
                try { current = await input.Reader.ReadAsync(cancellationToken); offset = 0; }
                catch (ChannelClosedException) { return 0; }
            }
            int count = Math.Min(7, Math.Min(buffer.Length, current.Length - offset));
            current.AsMemory(offset, count).CopyTo(buffer); offset += count; return count;
        }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            return output.Writer.WriteAsync(buffer.ToArray(), cancellationToken);
        }
        protected override void Dispose(bool disposing)
        {
            Disposed = true; input.Writer.TryComplete(); output.Writer.TryComplete(); base.Dispose(disposing);
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => Interlocked.Increment(ref Flushes);
        public override Task FlushAsync(CancellationToken cancellationToken) { Flush(); return Task.CompletedTask; }
        public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) => WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    private sealed class CancelPayloadStream(CancellationTokenSource stop) : MemoryStream
    {
        private int writes;
        public bool Disposed { get; private set; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (++writes == 2)
            {
                Write(buffer.Span[..(buffer.Length / 2)]); stop.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return base.WriteAsync(buffer, cancellationToken);
        }
        protected override void Dispose(bool disposing) { Disposed = true; base.Dispose(disposing); }
    }
}
