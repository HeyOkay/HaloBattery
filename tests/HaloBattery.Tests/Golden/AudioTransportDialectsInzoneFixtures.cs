using System.Text;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AudioTransportDialectsAdapters
{
    private static async Task<IReadOnlyList<Snapshot>> RunInzoneSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("sony_inzone"); var serial = new SerialFixture(f); var results = new List<Snapshot>();
        var provider = new SonyInzoneProvider(f, f.Clock, serial, monotonicSeconds: () => f.Clock.Now);
        if (sourceTest.StartsWith("test_device_sony_inzone_h5.", StringComparison.Ordinal))
        {
            serial.Available = false;
            var control = Entry(0x0ebf, EncodedBytes("h5-control"u8.ToArray()), 0xff04, 1, 5);
            var other = new[] { Entry(0x0ebf, EncodedBytes("h5-col1"u8.ToArray()), 0xff13, 1, 5), Entry(0x0ebf, EncodedBytes("h5-col2"u8.ToArray()), 12, 1, 5) };
            f.Entries = new[] { control }.Concat(other).ToArray();
            void Replies(params byte[][] data) => f.Answers[Convert.ToHexString("h5-control"u8.ToArray())] = data;
            switch (test)
            {
                case "test_reads_the_control_collection": Replies(H5Reply()); break;
                case "test_skips_other_frames_before_the_reply": Replies([], H5Reply(10, tid: 5), H5Reply(77, 1)); break;
                case "test_headset_off_is_shown_offline": Replies(H5Reply(255)); break;
                case "test_unknown_charging_state": Replies(H5Reply(60, 9)); break;
                case "test_no_reply_gives_no_status": Replies(); break;
                case "test_out_of_range_reply_is_not_shown": Replies(H5Reply(150)); break;
                case "test_other_collections_and_pids_are_not_opened": f.Entries = other.Concat(new[] { Change(control, "product_id", Json("3667")) }).ToArray(); break;
                case "test_device_disappears_mid_poll":
                    f.OpenError = true; results.Add(await Poll(f, provider)); f.OpenError = false; f.WriteError = true; provider = new(f, f.Clock, serial, monotonicSeconds: () => f.Clock.Now); results.Add(await Poll(f, provider));
                    f.WriteError = false; f.ReadError = true; provider = new(f, f.Clock, serial, monotonicSeconds: () => f.Clock.Now); results.Add(await Poll(f, provider)); return results;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else
        {
            f.Clock.AdvanceSleeps = true; f.Clock.DelayObserved = seconds => serial.SideEvents.Add("delay:" + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            serial.PortEntries = [new("COM7", 0x054c, 0x0e53), new("COM8", 0x1234, 0x0e53)];
            serial.Answer = Encoding.ASCII.GetBytes("prefix").Concat(SerialFrame(88, 0)).Concat(Encoding.ASCII.GetBytes("extra")).ToArray();
            switch (test)
            {
                case "test_polls_matching_port_and_stops_after_frame": break;
                case "test_the_h9_ii_port_is_read_with_its_own_key":
                    // Original test explicitly patches ENABLED_PIDS. Production
                    // normalPoll/nativeOpen remain held. Diagnostic entry only
                    // admits this independently supplied fake serial backend.
                    serial.PortEntries = [new("COM9", 0x054c, 0x0fa8)]; results.Add(await Poll(f, provider, () => provider.PollDiagnosticAsync())); serial.AssertComplete(); return results;
                case "test_poll_reports_charging_state": serial.Answer = SerialFrame(88, 1); break;
                case "test_missing_pyserial_is_reported_in_the_diagnostics": serial.Available = false; break;
                case "test_no_response_returns_no_status_after_single_query": serial.Answer = null; break;
                case "test_h9_ii_does_not_open_its_serial_port": serial.PortEntries = [new("COM9", 0x054c, 0x0fa8)]; break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        results.Add(await Poll(f, provider)); serial.AssertComplete(); if (test == "test_h9_ii_does_not_open_its_serial_port") Assert.Empty(serial.SideEvents); return results;
    }
    private static byte[] SerialFrame(int level = 73, int charge = 1) => Convert.FromHexString("04FF0B0096C31404").Concat(new byte[] { 0, 0, 0, (byte)charge, (byte)level, 0 }).ToArray();
    private sealed class SerialFixture(Fixture owner) : ISonyInzoneSerialTransport
    {
        public bool Available { get; set; } = true;
        public SonyInzonePort[] PortEntries = [];
        public byte[]? Answer;
        public readonly List<string> SideEvents = [];
        private int opens, closes;
        public IReadOnlyList<SonyInzonePort> Ports() { Assert.True(Available); return PortEntries; }
        public ISonyInzoneSerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds)
        {
            Assert.Contains(PortEntries, port => port.Device == device && port.Vid == 0x054c); Assert.Equal(115200, baudRate); Assert.Equal(200, readTimeoutMilliseconds); Assert.Equal(1000, writeTimeoutMilliseconds);
            opens++; SideEvents.Add("open:" + device); return new Connection(this, owner);
        }
        public void AssertComplete()
        {
            Assert.Equal(opens, closes);
            if (opens != 0)
            {
                Assert.Equal(1, opens);
                Assert.Equal(new[] { "dtr:True", "rts:True", "delay:0.5", "reset-input", "reset-output", "write:0", "delay:0.25", "write:1", "delay:0.25", "write:2", "delay:0.25" }, SideEvents.Skip(1).Take(11).ToArray());
                Assert.Equal("close", SideEvents[^1]);
            }
        }
        private sealed class Connection(SerialFixture source, Fixture owner) : ISonyInzoneSerialConnection
        {
            private byte[] response = [];
            private int writes;
            private bool disposed;
            public bool Dtr { set { Assert.True(value); Assert.Equal(0, writes); source.SideEvents.Add("dtr:" + value); } }
            public bool Rts { set { Assert.True(value); Assert.Equal(0, writes); source.SideEvents.Add("rts:" + value); } }
            public int InWaiting { get { source.SideEvents.Add("waiting:" + response.Length); return response.Length; } }
            public void ResetInputBuffer() { Assert.Equal(0, writes); source.SideEvents.Add("reset-input"); }
            public void ResetOutputBuffer() { Assert.Equal(0, writes); source.SideEvents.Add("reset-output"); }
            public int Write(ReadOnlySpan<byte> command)
            {
                ObjectDisposedException.ThrowIf(disposed, this); byte[] literal = Convert.FromHexString(writes switch { 0 => "0100FC0896C321010101007D", 1 => "0100FC0896C341020101009E", 2 => "0100FC0896C34104010100A0", _ => throw new InvalidDataException("Extra unsourced serial query") });
                Assert.Equal(literal, command.ToArray()); source.SideEvents.Add("write:" + writes); writes++;
                if (writes == 3 && source.Answer is not null) response = response.Concat(source.Answer).ToArray();
                // Serial constructor/enter/exit, DTR/RTS/resets/timing are NOT
                // exporter transport methods. Validate them separately above;
                // assertion wire preserves the actual source writes and reads.
                owner.Steps.Add(new("write", command.ToArray(), null, null, command.Length, null)); return command.Length;
            }
            public byte[] Read(int count)
            {
                ObjectDisposedException.ThrowIf(disposed, this); Assert.Equal(3, writes); Assert.Equal(response.Length == 0 ? 1 : response.Length, count); source.SideEvents.Add("read:" + count);
                byte[] result;
                if (response.Length == 0) { owner.Clock.Now += .2; result = []; }
                else { result = response[..count]; response = response[count..]; }
                owner.Steps.Add(new("read", result.ToArray(), count, null, null, null)); return result;
            }
            public void Dispose() { Assert.False(disposed); disposed = true; source.closes++; source.SideEvents.Add("close"); Assert.Equal(3, writes); }
        }
    }
}
