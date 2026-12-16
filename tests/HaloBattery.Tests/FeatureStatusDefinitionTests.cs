using System.Security.Cryptography;
using System.Text.Json;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

public sealed class FeatureStatusDefinitionTests
{
    [Fact]
    public void AllGWolvesDedicatedAndSharedIdentitiesMatchFrozenPythonTables()
    {
        using var fixture = ModelTables();
        var definition = GenericHidDefinitions.Get("gwolves");
        var models = fixture.RootElement.GetProperty("gwolves_models");
        Assert.Equal(48, models.GetArrayLength());
        // + the HT-S ACE group (OpenMouse mouse-protocol @fbb6b751 products.ts: 001A cable, 00AA receiver).
        Assert.Equal(24, definition.Groups.Length);
        // 60 from the Python tables + 3 x19 cables from BatteryHub 1.1.4 glorious.cpp (2619, 1619, 2119)
        // + the 2 HT-S ACE ids.
        Assert.Equal(65, definition.Groups.Sum(group => group.Bindings.Length));
        foreach (var row in models.EnumerateArray())
        {
            var pid = row.GetProperty("pid").GetInt32();
            var model = row.GetProperty("model").GetInt32();
            var group = Assert.Single(definition.Groups, group => group.Key == $"gwolves:{model:x4}");
            var binding = Assert.Single(group.Bindings, binding => binding.Pid == pid);
            Assert.Equal(row.GetProperty("name").GetString(), group.Name);
            Assert.Equal(row.GetProperty("exchange").GetString(), binding.Exchange);
            Assert.Equal(row.GetProperty("cable").GetBoolean(), binding.Cable);
        }
        var shared = Assert.Single(definition.Groups, group => group.Key == "gwolves");
        var wired = fixture.RootElement.GetProperty("gwolves_wired");
        Assert.Equal(11, wired.GetArrayLength());
        foreach (var row in wired.EnumerateArray())
        {
            var binding = Assert.Single(shared.Bindings, binding => binding.Pid == row.GetProperty("pid").GetInt32());
            Assert.True(binding.Cable);
            Assert.Equal(row.GetProperty("name").GetString(), binding.Name);
            Assert.Equal("new", binding.Exchange);
        }
        Assert.False(Assert.Single(shared.Bindings, binding => binding.Pid == 0x3854).Cable);
        Assert.All(definition.Groups, group =>
        {
            Assert.Equal(HidMissingPolicy.Retain, group.OnNoEligible);
            Assert.Equal(HidMissingPolicy.Omit, group.OnNoIdentity);
            Assert.Equal(300, group.RetentionSeconds);
            Assert.True(group.CacheSelectedPath);
            Assert.All(group.Bindings, binding => Assert.Equal(65, binding.Filter.FeatureLength?.Exact));
        });
    }

    [Fact]
    public void ArbiterPairsKeepSourceOrderWithoutAnInventedUsageGate()
    {
        var definition = GenericHidDefinitions.Get("arbiter");
        using var fixture = ModelTables();
        var rows = fixture.RootElement.GetProperty("arbiter_models");
        Assert.Equal(6, rows.GetArrayLength());
        var actual = definition.Groups.SelectMany(group => group.Bindings.Select(binding => (group, binding))).ToArray();
        Assert.Equal(6, actual.Length);
        for (var index = 0; index < rows.GetArrayLength(); index++)
        {
            var row = rows[index];
            var (group, binding) = actual[index];
            Assert.Equal(row.GetProperty("pid").GetInt32(), binding.Pid);
            Assert.Equal(row.GetProperty("key").GetString(), group.Key);
            Assert.Equal(row.GetProperty("name").GetString(), group.Name);
            Assert.Equal(!row.GetProperty("receiver").GetBoolean(), binding.Cable);
            Assert.Equal(0xffff, binding.Filter.Page);
            Assert.Null(binding.Filter.Usage);
            Assert.Equal(65, binding.Filter.FeatureLength?.Exact);
        }
    }

    [Fact]
    public void SecureAndSharedVendorCollectionsRemainPreciselyRestricted()
    {
        var sora = Assert.Single(GenericHidDefinitions.Get("ninjutso_sora_v3").Groups);
        Assert.Equal(new[] { 0xe010, 0xeb02 }, sora.Bindings.Select(binding => binding.Pid));
        Assert.All(sora.Bindings, binding =>
        {
            Assert.Equal(0xff01, binding.Filter.Page);
            Assert.Equal(1, binding.Filter.Usage);
            Assert.Null(binding.Filter.Interface);
        });
        var red = Assert.Single(Assert.Single(GenericHidDefinitions.Get("redsquare").Groups).Bindings);
        Assert.Equal("RSQ_20055_2.4G", red.Filter.ProductEquals);
        Assert.True(red.Filter.TrimProduct);
        Assert.Equal(0xff60, red.Filter.Page);
        Assert.Equal(0x61, red.Filter.Usage);
        Assert.All(GenericHidDefinitions.Get("machenike").Groups.SelectMany(group => group.Bindings), binding =>
        {
            Assert.Equal("L7", binding.Filter.ProductContains);
            Assert.Equal(binding.Cable ? 2 : 1, binding.Filter.Interface);
            Assert.Equal(33, binding.Filter.InputLength?.Exact);
            Assert.Equal(33, binding.Filter.OutputLength?.Exact);
        });
        Assert.All(GenericHidDefinitions.Get("ninjutso_sprime").Groups.SelectMany(group => group.Bindings), binding =>
            Assert.Equal(32, binding.Filter.FeatureLength?.Min));
        Assert.All(GenericHidDefinitions.Get("royal_kludge").Groups.SelectMany(group => group.Bindings), binding =>
        {
            Assert.Equal(binding.Cable ? 0xfff2 : 0xff00, binding.Filter.Page);
            Assert.Equal(65, binding.Filter.InputLength?.Exact);
            Assert.Equal(65, binding.Filter.OutputLength?.Exact);
        });
    }

    [Fact]
    public void ParserBranchesKeepPythonEarlyReturnsAndShapeCommitment()
    {
        Assert.Null(Parse("arbiter", "reply", [0xa1, 0xa3, 0, 2, 2, 0x83, 0x83, 50, 60]));
        var asleep = Parse("arbiter", "reply", [0, 0xa0, 0, 0, 2, 0, 0x83, 255, 255]);
        Assert.NotNull(asleep);
        Assert.Equal(HidReplyOutcome.Asleep, asleep.Outcome);
        Assert.False(asleep.Online);
        Assert.Null(asleep.Level);
        Assert.Equal(55, Parse("am_infinity", "charge", [99, 0, 55, 0])?.Level);
        Assert.Null(Parse("am_infinity", "charge", [5, 0, 55, 0]));
        Assert.Equal(100, Parse("am_infinity", "charge", [5, 0, 0, 100])?.Level);

        byte[] disconnected = [0x51, 6, 0, 0, 0x8a, 0x24, 0x4e, 0xff, 0, 0, 1, 255, 255, 0, 0, 0, 0, 0, 0, 0, 0];
        var offline = Parse("machenike", "status", disconnected);
        Assert.NotNull(offline);
        Assert.False(offline.Online);
        Assert.Null(offline.Level);
        disconnected[10] = 0;
        Assert.Null(Parse("machenike", "status", disconnected, cable: true));
    }

    [Fact]
    public void FullFlagAndOfflineChargingRemainSeparateFromRawSprimeLevel()
    {
        byte[] reply = [5, 0x15, 0, 0, 0, 0, 0, 0, 0, 88, 1, 1, 0];
        var sora = Parse("ninjutso_sprime", "status", reply);
        Assert.NotNull(sora);
        Assert.Equal(88, sora.Level);
        Assert.False(sora.Online);
        Assert.False(sora.Charging);
        var sprime = Parse("ninjutso_sprime", "status", reply, allowFull: true);
        Assert.Equal(100, sprime?.Level);
        Assert.False(sprime?.Online);
        Assert.False(sprime?.Charging);
        var cable = Parse("ninjutso_sprime", "status", reply, cable: true);
        Assert.True(cable?.Online);
        Assert.True(cable?.Charging);
        reply[9] = 0;
        Assert.Equal(100, Parse("ninjutso_sprime", "status", reply)?.Level);
    }

    [Fact]
    public void SoraValuesAndRKVoltageAreNotMistakenForBatteryRangeOrBoolEquality()
    {
        var definition = GenericHidDefinitions.Get("ninjutso_sora_v3");
        var parsed = Parse("ninjutso_sora_v3", "battery", [6, 0x12, 0, 0, 0, 0, 0, 0, 255], command: 0x12);
        Assert.Equal(255, parsed?.Level);
        var batteryExchange = Assert.Single(definition.Exchanges, exchange => exchange.Id == "battery");
        Assert.Equal(0, batteryExchange.AcceptMin);
        Assert.Equal(100, batteryExchange.AcceptMax);
        Assert.Null(Parse("ninjutso_sora_v3", "battery", [6, 0x11, 0, 0, 0, 0, 0, 0, 55], command: 0x12));
        byte[] rk = [0xe1, 0xf1, 2, 0x10, 0x3c, 0x0f, 0, 0, 0, 0, 2];
        var reading = Parse("royal_kludge", "reply", rk);
        Assert.Equal(0, reading?.Level);
        Assert.Equal(3900, reading?.Voltage);
        Assert.True(reading?.Charging);
        rk[10] = 0;
        Assert.False(Parse("royal_kludge", "reply", rk)?.Charging);
        Assert.True(Parse("royal_kludge", "reply", rk, cable: true)?.Charging);
        rk[7] = 1;
        Assert.Null(Parse("royal_kludge", "reply", rk));
    }

    [Fact]
    public void RedSquareReportIdNormalizationRequiresItsSecondHeaderByte()
    {
        var parser = Assert.Single(GenericHidDefinitions.Get("redsquare").Parsers);
        Assert.Equal(new byte[] { 5 }, HidReplyDecoder.Normalize(parser, [7, 5]));
        Assert.Equal(new byte[] { 7, 4 }, HidReplyDecoder.Normalize(parser, [7, 4]));
        Assert.Null(HidReplyDecoder.Parse(parser, [7, 5, 0xa1, 1, 0x0a, 7, 0x8b, 0, 0, 0]));
        var reading = HidReplyDecoder.Parse(parser, [7, 5, 0xa1, 1, 0x0a, 7, 0x8b, 0, 0, 100]);
        Assert.Equal(100, reading?.Level);
        Assert.False(reading?.ChargingKnown);
    }

    [Fact]
    public async Task MatchingOutOfRangeSoraBatteryRejectsCandidateWithoutRetryOrChargingQuery()
    {
        var transport = new SoraTransport();
        transport.Replies.Enqueue(SoraValue(0x12, 255));
        transport.Replies.Enqueue(SoraValue(0x12, 83));
        transport.Replies.Enqueue(SoraValue(0x11, 1));
        var provider = new GenericHidProtocolProvider("ninjutso_sora_v3", transport, new InstantClock());
        var result = Assert.Single(await provider.PollAsync());
        Assert.Null(result.Level);
        Assert.False(result.Online);
        Assert.False(result.ChargingKnown);
        Assert.Single(transport.Sent);
        Assert.Equal(0x12, transport.Sent[0][1]);
        Assert.Equal(1, transport.Reads);
        Assert.Equal(1, transport.Closes);
    }

    [Fact]
    public async Task CancellationAtFinalChargingReadCannotPublishOrRetainSoraReading()
    {
        var transport = new SoraTransport();
        transport.Replies.Enqueue(SoraValue(0x12, 50));
        transport.Replies.Enqueue(SoraValue(0x11, 1));
        using var stop = new CancellationTokenSource();
        transport.OnRead = () => { if (transport.Reads == 2) stop.Cancel(); };
        var provider = new GenericHidProtocolProvider("ninjutso_sora_v3", transport, new InstantClock());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(stop.Token));
        Assert.Equal(1, transport.Closes);
        transport.OnRead = null;
        var offline = Assert.Single(await provider.PollAsync());
        Assert.False(offline.Online);
        Assert.Null(offline.Level);
        Assert.Equal(2, transport.Closes);
    }

    private static byte[] SoraValue(byte command, byte value)
    {
        var bytes = new byte[16]; bytes[0] = 6; bytes[1] = command; bytes[8] = value; return bytes;
    }
    private sealed class InstantClock : IClock
    {
        public double UnixSeconds { get; private set; } = 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UnixSeconds += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }
    private sealed class SoraTransport : IHidTransport
    {
        public Queue<byte[]> Replies { get; } = new();
        public List<byte[]> Sent { get; } = [];
        public int Reads, Closes;
        public Action? OnRead;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x093a, vendorId);
            return [new([1], 0x093a, 0xeb02, null, 0, null, "Ninjutso Sora V3", 0xff01, 1, 2)];
        }
        public IHidDevice OpenPath(byte[] path) { Assert.Equal(new byte[] { 1 }, path); return new SoraDevice(this); }
        private sealed class SoraDevice(SoraTransport owner) : IHidDevice
        {
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.Sent.Add(report.ToArray()); return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                Assert.Equal(6, reportId); Assert.Equal(16, length);
                owner.Reads++; owner.OnRead?.Invoke();
                return owner.Replies.TryDequeue(out var reply) ? reply : [];
            }
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Sora source uses feature reports.");
            public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException("Sora source uses feature reads.");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Sora source never sets nonblocking mode.");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
            public HidReportLengths? GetReportLengths() => null;
            public void Dispose() => owner.Closes++;
        }
    }

    private static ParsedHidStatus? Parse(string name, string parserId, byte[] reply,
        bool cable = false, bool allowFull = false, byte? command = null) =>
        HidReplyDecoder.Parse(Assert.Single(GenericHidDefinitions.Get(name).Parsers, parser => parser.Id == parserId),
            reply, cable, allowFull, command);

    private static JsonDocument ModelTables()
    {
        byte[] bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "provider-model-tables.json"));
        Assert.Equal("919f4254a40a98f6c452a1d436c619b382a6c8fbdebc64bafaaca0fad593a11d", Convert.ToHexStringLower(SHA256.HashData(bytes)));
        return JsonDocument.Parse(bytes);
    }
}
