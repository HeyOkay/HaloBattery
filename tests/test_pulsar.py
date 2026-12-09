"""Tests for providers/pulsar.py. No hardware is needed.

The fake dongle is the VXE R1 Pro Max 1 kHz receiver from issue #87: 3554:f58a,
whose report lists two collections on interface 0 and 2 and six on interface 1,
with the ATK/VXE panel of the OpenMouse project (@openmouse/protocol, drivers/atk)
opening the one with usage page 0xFF02 and usage 0x0002. That panel reads the battery with command
0x04 and takes the level, the flag and the millivolts from the same three places
providers/pulsar.py does, so the fake answers only on that collection - the first
interface-1 collection stays silent, which is what the real dongle does.

The same mouse on its cable (3554:f58c) is the reporter's second report in that issue: it
lists the same eight collections, so the same rule picks ff02:0002 and the same frame
applies. The keep-window tests at the end cover the reporter's later report: after 10-15
idle minutes his mouse deep-sleeps, the receiver goes quiet, and the reading used to
vanish from the tray until long after the mouse was used again.

The Hitscan Hyperlight (3770:0200 on its receiver, 3770:0100 on the cable, #105) is
faked with its own collection list and the frames sopparus/hitscan-battery captured
from the vendor application; the same rule picks its ff02:0002 collection.

hidlist.enumerate() and hid.device() are replaced: the real ones ask Windows for
collections of real devices.

Run from the repository root:

    python -m unittest discover -s tests
"""

# Independent wire fixtures: OpenMouse src/pulsar/index.ts lines 1-34 (5a4f643); jonkristian/pulsar-x3-python battery feature exchange (HaloBattery PR #213).
# Keep reply bytes/offsets independent of the provider constants under test.
import os
import sys
import types
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import pulsar as P  # noqa: E402

# (interface, usage page, usage) exactly as the reporter's diagnostics.txt lists them
SHAPE = [
    (0, 0x0001, 0x0006),
    (1, 0xFF05, 0x0000),
    (1, 0xFF03, 0x0000),
    (1, 0x000C, 0x0001),
    (1, 0x0001, 0x0080),
    (1, 0xFF02, 0x0002),
    (1, 0xFF04, 0x0002),
    (2, 0x0001, 0x0002),
]

# the Corsair Sabre v2 Pro Ultralight's receiver (1b1c:2b2a) from #290: no ff42
# bragi collection at all, but the family's ff02:0002 on interface 1
SABRE_SHAPE = [
    (0, 0x0001, 0x0002),
    (1, 0xFF05, 0x0000),
    (1, 0xFF03, 0x0000),
    (1, 0x000C, 0x0001),
    (1, 0x0001, 0x0080),
    (1, 0xFF02, 0x0002),
    (1, 0xFF04, 0x0002),
    (1, 0xFF06, 0x0002),
    (1, 0x0001, 0x0002),
    (2, 0x0001, 0x0006),
]

# the Teevolution Terra Pro's 'RapidSync' receiver (3554:f523) from #300: a
# keyboard collection on interface 2 and the same ff02:0002 control collection
RAPIDSYNC_SHAPE = [
    (0, 0x0001, 0x0002),
    (1, 0xFF05, 0x0000),
    (1, 0xFF03, 0x0000),
    (1, 0x000C, 0x0001),
    (1, 0x0001, 0x0080),
    (1, 0xFF02, 0x0002),
    (1, 0xFF04, 0x0002),
    (1, 0xFF06, 0x0002),
    (1, 0xFF08, 0x0002),
    (1, 0x0001, 0x0002),
    (2, 0x0001, 0x0006),
]

# the AULA F75's receiver (3554:fa09) as #247's diagnostics list its collections: a
# keyboard collection, the consumer one and the same ff02:0002 control collection
F75_SHAPE = [
    (0, 0x0001, 0x0006),
    (1, 0x000C, 0x0001),
    (1, 0x0001, 0x0080),
    (1, 0x0001, 0x0002),
    (1, 0xFF04, 0x0002),
    (1, 0x0001, 0x0006),
    (1, 0xFF02, 0x0002),
]

# the Hitscan Hyperlight receiver (3770:0200) as #105's diagnostics list its collections
HITSCAN_SHAPE = [
    (1, 0xFF04, 0x0002),
    (1, 0xFF05, 0x0000),
    (1, 0xFF03, 0x0000),
    (1, 0x000C, 0x0001),
    (1, 0x0001, 0x0080),
    (1, 0xFF02, 0x0002),
    (2, 0x0001, 0x0002),
]

# the two frames the Pulsar X2 CrazyLight Mini answered on its reporter's hardware
# (#164, both checksums valid): 3710:5406 the dongle, 3710:3414 the cable
CRAZYLIGHT_DONGLE = bytes.fromhex("08 04 00 00 00 02 14 00 0d ea 00 00 00 00 00 00 3c")
CRAZYLIGHT_CABLE = bytes.fromhex("08 04 00 00 00 02 19 01 0e 52 00 00 00 00 00 00 cd")
# the frame a VXE R1 Pro Max answered on its 373b:1273 cable (valid checksum):
# 40 %, on the cable, 3783 mV
R1_PRO_MAX_ATK_CABLE = bytes.fromhex("08 04 00 00 00 02 28 01 0e c7 00 00 00 00 00 00 49")


def reply(level, power=0, mv=0, command=0x04, header=0x08,
          break_checksum=False):
    """A 17-byte frame of the shape the dongle sends."""
    frame = [header, command] + [0x00] * 4 + [level, power] + list(mv.to_bytes(2, "big"))
    frame += [0x00] * 6
    assert len(frame) == 17 - 1
    ck = ((0x55 - sum(frame)) & 0xFF)
    if break_checksum:
        ck ^= 0xFF
    return bytes(frame + [ck])


class FakeCollection:
    def __init__(self, path, iface, page, usage, replies):
        self.info = {"path": path, "interface_number": iface, "usage_page": page,
                     "usage": usage}
        self.replies = list(replies)
        self.sent = []
        self.opened = 0

    def read(self, length):
        if not self.sent:
            return b""            # nothing asked yet: no stale data either
        return self.replies.pop(0) if self.replies else b""


class FakeBus:
    """The dongle, the way Windows presents it."""

    def __init__(self, vid, pid, replies=(), answering=(0xFF02, 0x0002), shape=SHAPE):
        self.vid = vid
        self.pid = pid
        self.cols = []
        for i, (iface, page, usage) in enumerate(shape):
            path = b"\\\\?\\hid#vid_%04x&pid_%04x#col%02d" % (vid, pid, i)
            mine = replies if (page, usage) == answering else ()
            self.cols.append(FakeCollection(path, iface, page, usage, mine))

    def enumerate(self, vid):
        if vid != self.vid:
            return []
        return [dict(c.info, product_id=self.pid, vendor_id=self.vid) for c in self.cols]

    def written(self):
        """(usage page, usage) of every collection a frame was written to."""
        return [(c.info["usage_page"], c.info["usage"]) for c in self.cols if c.sent]

    def device_class(self):
        bus = self

        class FakeDevice:
            def open_path(self, path):
                self.c = next(c for c in bus.cols if c.info["path"] == path)
                self.c.opened += 1

            def write(self, frame):
                self.c.sent.append(list(frame))

            def read(self, length, timeout_ms=0):
                return self.c.read(length)

            def close(self):
                pass

        return FakeDevice


class PulsarTest(unittest.TestCase):
    def setUp(self):
        self._hid, self._hidlist, self._outlen = P.hid, P.hidlist, P.output_length
        self.bus = self.one_receiver()
        P.hidlist = types.SimpleNamespace(enumerate=self.bus.enumerate)
        P.hid = types.SimpleNamespace(device=self.bus.device_class())

    def tearDown(self):
        P.hid, P.hidlist, P.output_length = self._hid, self._hidlist, self._outlen

    def one_receiver(self, vid=0x3554, pid=0xF58A, replies=(), lengths=None, **kw):
        """lengths: {(usage_page, usage): OutputReportByteLength}. Unknown stays None,
        which is what Windows gives for a collection it will not classify."""
        lengths = dict(lengths or {})
        self.bus = FakeBus(vid, pid, replies, **kw)
        bus = self.bus

        def output_length(path):
            for c in bus.cols:
                if c.info["path"] == path:
                    return lengths.get((c.info["usage_page"], c.info["usage"]))
            return None

        P.output_length = output_length
        self.lengths = lengths
        P.hidlist = types.SimpleNamespace(enumerate=self.bus.enumerate)
        P.hid = types.SimpleNamespace(device=self.bus.device_class())
        return self.bus

    def test_the_lamzu_atlantis_v2_receiver_is_read(self):
        # #408: 3554:f50d 'LAMZU Pro 1K Receiver' publishes ff02:0002 and the
        # same 17-byte Compx frame as the rest of the family
        bus = self.one_receiver(vid=0x3554, pid=0xF50D, replies=[reply(73, 0, 3980)])
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554f50d", d.key)
        self.assertEqual("Lamzu Atlantis V2 (2.4 GHz)", d.name)
        self.assertEqual(73, d.level)
        self.assertEqual("mouse", d.kind)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_r1_pro_max_receiver_is_read(self):
        bus = self.one_receiver(replies=[reply(78, 0, 3900)])
        provider = P.PulsarProvider()
        found = provider.poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554f58a", d.key)
        self.assertEqual("VXE R1 Pro / R1 Pro Max (2.4 GHz)", d.name)
        self.assertEqual(78, d.level)
        self.assertFalse(d.charging)
        self.assertTrue(d.online)
        self.assertEqual("mouse", d.kind)
        diag = "\n".join(provider.diagnostics())
        self.assertIn("[Pulsar] pid=3554:f58a 'VXE R1 Pro / R1 Pro Max (2.4 GHz)'", diag)
        self.assertIn("3900 mV", diag)

    def test_dark_project_me5_pro_8k_receiver(self):
        # Independent hardware capture: ferloom/Wireless-Device-Battery-Monitor PR #703.
        captured = bytes.fromhex("08 04 00 00 00 02 1e 00 0e 88 00 00 00 00 00 00 93")
        echo = bytes.fromhex("08 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 49")
        bus = self.one_receiver(vid=0x3554, pid=0xF5BC, lengths={(0xFF02, 2): 17},
                                replies=[echo, reply(70, 2, 3900), captured])
        provider = P.PulsarProvider()
        [device] = provider.poll()
        self.assertEqual(("pulsar:3554f5bc", "Dark Project ME5 Pro (8K receiver)",
                          "mouse", 30, False),
                         (device.key, device.name, device.kind, device.level, device.charging))
        self.assertIn("3720 mV", "\n".join(provider.diagnostics()))
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_dark_project_me5_accepts_a_real_empty_battery(self):
        self.one_receiver(pid=0xF5BC, lengths={(0xFF02, 2): 17}, replies=[reply(0, 0, 3500)])
        [device] = P.PulsarProvider().poll()
        self.assertEqual((0, False, True), (device.level, device.charging, device.online))

    def test_me5_uses_voltage_while_charging(self):
        wired = bytes.fromhex("08 04 00 00 00 02 5f 01 10 69 00 00 00 00 00 00 6e")
        self.one_receiver(pid=0xFB2D, replies=[wired])
        provider = P.PulsarProvider()
        [device] = provider.poll()
        self.assertEqual((99, True), (device.level, device.charging))
        self.assertIn("HID 95%, 4201 mV, displayed 99%", "\n".join(provider.diagnostics()))

    def test_me5_voltage_boundaries(self):
        for raw, charging, mv, expected in (
            (10, False, None, 10), (45, False, 0, 45), (70, True, 65535, 70),
            (40, False, 2499, 40), (40, False, 4501, 40),
            # on battery the firmware percentage is shown as it is
            (5, False, 3000, 5), (30, False, 3720, 30), (94, False, 4020, 94),
            (95, False, 4110, 95), (100, False, 4200, 100),
            # charging below 95: the voltage rises with the charger, so it is not used
            (40, True, 4000, 40), (94, True, 4110, 94),
            # charging at the firmware's 95 ceiling: the voltage refines it
            (95, True, 3900, 95), (95, True, 4088, 96), (95, True, 4201, 99),
            (100, True, 0, 99), (100, True, 4109, 99), (100, True, 4110, 100),
        ):
            with self.subTest(raw=raw, charging=charging, mv=mv):
                self.assertEqual(expected, P.me5_display_level(raw, charging, mv))

    def test_dark_project_me5_uses_only_its_control_collection(self):
        for iface, page, size in ((1, 0xFF06, 17), (2, 0xFF02, 17), (1, 0xFF02, 49)):
            with self.subTest(iface=iface, page=page, size=size):
                bus = self.one_receiver(pid=0xF5BC, shape=[(iface, page, 2)],
                                        lengths={(page, 2): size})
                self.assertEqual([], P.PulsarProvider().poll())
                self.assertEqual([], bus.written())

    def test_the_atk_fire_x_8k_receiver_is_read(self):
        # #247: 373b:101b 'ATK Mouse 8K Dongle' lists the same eight collections as
        # the R1 Pro Max receiver, ff02:0002 among them
        bus = self.one_receiver(vid=0x373B, pid=0x101B, replies=[reply(88, 0, 4000)])
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:373b101b", d.key)
        self.assertEqual("ATK Fire X 8K (2.4 GHz dongle)", d.name)
        self.assertEqual(88, d.level)
        self.assertFalse(d.charging)
        self.assertEqual("mouse", d.kind)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_atk_f1_v3_8k_receiver_is_read_with_set_report(self):
        # #571: 373b:1278 'Compx Wireless mouse 8k dongle-L'. The firmware refuses
        # WriteFile on the vendor collection, so the query goes out with HID
        # SET_REPORT and the reply is read from the same handle.
        bus = self.one_receiver(vid=0x373B, pid=0x1278)
        sent = []

        def fake_set_output(path):
            sent.append(path)
            return reply(73, 1, 4120)

        with mock.patch.object(P, "set_output_query", fake_set_output):
            provider = P.PulsarProvider()
            found = provider.poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:373b1278", d.key)
        self.assertEqual("ATK F1 V3 Ultimate+ (2.4 GHz)", d.name)
        self.assertEqual(73, d.level)
        self.assertTrue(d.charging)
        self.assertEqual("mouse", d.kind)
        self.assertEqual([], bus.written())          # no interrupt-OUT write
        self.assertEqual(1, len(sent))
        self.assertIn("HID SET_REPORT", "\n".join(provider.diagnostics()))

    def test_the_atk_f1_v3_on_its_cable_falls_back_to_set_report(self):
        # #571 second report: 373b:12a7 is the same mouse on its USB cable.
        # Nothing answers the interrupt-OUT write here, so SET_REPORT is tried.
        bus = self.one_receiver(vid=0x373B, pid=0x12A7)
        with mock.patch.object(P, "set_output_query", lambda path: reply(77, 1, 4050)):
            provider = P.PulsarProvider()
            found = provider.poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:373b12a7", d.key)
        self.assertEqual("ATK F1 V3 Ultimate+ (wired)", d.name)
        self.assertEqual((77, True), (d.level, d.charging))
        self.assertIn("trying HID SET_REPORT", "\n".join(provider.diagnostics()))

    def test_the_teevolution_terra_pro_is_read_as_a_keyboard(self):
        # #300: 3554:f523 'Compx' 'RapidSync' - the dongle's product string does not
        # name the model, but it publishes the family's ff02:0002 collection
        bus = self.one_receiver(vid=0x3554, pid=0xF523, replies=[reply(88, 0)],
                                shape=RAPIDSYNC_SHAPE)
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554f523", d.key)
        self.assertEqual("Teevolution Terra Pro (2.4 GHz)", d.name)
        self.assertEqual(88, d.level)
        self.assertEqual("mouse", d.kind)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_teevolution_terra_1k_receiver_is_read_as_a_mouse(self):
        # #448: the 1K receiver is 3554:f520, a sibling of the 8K F523
        bus = self.one_receiver(vid=0x3554, pid=0xF520, replies=[reply(88, 0)])
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554f520", d.key)
        self.assertEqual("Teevolution Terra Pro (1K receiver)", d.name)
        self.assertEqual(88, d.level)
        self.assertEqual("mouse", d.kind)

    def test_the_corsair_sabre_v2_pro_is_read(self):
        # #290: 1b1c:2b2a 'Sabre v2 Pro Ultralight Wireless Receiver' publishes
        # ff02:0002 but no ff42, so the Corsair bragi reader never touches it
        bus = self.one_receiver(vid=0x1B1C, pid=0x2B2A, replies=[reply(64, 0)],
                                shape=SABRE_SHAPE)
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:1b1c2b2a", d.key)
        self.assertEqual("Corsair Sabre v2 Pro Ultralight", d.name)
        self.assertEqual(64, d.level)
        self.assertEqual("mouse", d.kind)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_atk_x1_pro_1k_receiver_is_read(self):
        # #230: 373b:101a 'ATK Mouse 1K Dongle' publishes the same ff02:0002
        # collection as its 8K sibling
        bus = self.one_receiver(vid=0x373B, pid=0x101A, replies=[reply(71, 0, 3970)])
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:373b101a", d.key)
        self.assertEqual("ATK X1 Pro (2.4 GHz)", d.name)
        self.assertEqual(71, d.level)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_aula_f75_keyboard_is_read_and_keeps_its_keyboard_icon(self):
        # #247: the F75's receiver publishes a keyboard collection and the same
        # ff02:0002 control collection, so the same frame is asked - only the
        # pictogram differs from the mice of this file
        bus = self.one_receiver(vid=0x3554, pid=0xFA09, replies=[reply(64)], shape=F75_SHAPE)
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554fa09", d.key)
        self.assertEqual("Compx 2.4 GHz keyboard", d.name)
        self.assertEqual(64, d.level)
        self.assertEqual("keyboard", d.kind)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_a_keyboard_that_stops_answering_keeps_its_keyboard_kind(self):
        self.one_receiver(vid=0x3554, pid=0xFA09, replies=[reply(64)], shape=F75_SHAPE)
        provider = P.PulsarProvider()
        self.assertEqual("keyboard", provider.poll()[0].kind)
        kept = provider.poll()
        self.assertEqual(1, len(kept))
        self.assertEqual("keyboard", kept[0].kind)
        self.assertTrue(any("keeping 64%" in line for line in provider.diagnostics()))

    def test_the_r1_pro_max_on_its_cable_is_read(self):
        # the reporter's second report: the wired mouse is 3554:f58c, product string
        # 'VXE R1 PRO MAX', with the same eight collections as the receiver
        bus = self.one_receiver(vid=0x3554, pid=0xF58C, replies=[reply(54, 1, 4020)])
        provider = P.PulsarProvider()
        found = provider.poll()
        self.assertEqual(1, len(found))
        d = found[0]
        self.assertEqual("pulsar:3554f58a", d.key)   # its receiver's key: one icon
        self.assertEqual({"pulsar:3554f58c": "pulsar:3554f58a"},
                         provider.legacy_key_aliases())
        self.assertEqual("VXE R1 Pro Max (wired)", d.name)
        self.assertEqual(54, d.level)
        self.assertTrue(d.charging)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_r1_pro_max_on_its_atk_cable_id_is_read(self):
        # some units enumerate on the cable as 373b:1273 with the same collections
        bus = self.one_receiver(vid=0x373B, pid=0x1273, replies=[R1_PRO_MAX_ATK_CABLE])
        provider = P.PulsarProvider()
        [d] = provider.poll()
        self.assertEqual(("pulsar:3554f58a", "VXE R1 Pro Max (wired)", 40, True, "mouse"),
                         (d.key, d.name, d.level, d.charging, d.kind))
        self.assertEqual({"pulsar:373b1273": "pulsar:3554f58a"},
                         provider.legacy_key_aliases())
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def use_buses(self, buses):
        class Both:
            def enumerate(self, vid):
                return [d for b in buses for d in b.enumerate(vid)]

        def device():
            class Device:
                def open_path(self, path):
                    bus = next(b for b in buses if any(c.info["path"] == path for c in b.cols))
                    self.d = bus.device_class()()
                    self.d.open_path(path)

                def write(self, frame):
                    self.d.write(frame)

                def read(self, length, timeout_ms=0):
                    return self.d.read(length, timeout_ms)

                def close(self):
                    pass
            return Device()

        P.output_length = lambda path: None
        P.hidlist = Both()
        P.hid = types.SimpleNamespace(device=device)

    def me5_session(self):
        buses = []
        self.use_buses(buses)
        provider = P.PulsarProvider()

        def poll(seconds, *, receiver=None, cable=None, awake_seconds=None):
            if awake_seconds is None:
                awake_seconds = seconds
            buses.clear()
            if receiver is not None:
                buses.append(FakeBus(0x3554, 0xF5BC, [receiver]))
            if cable is not None:
                buses.append(FakeBus(0x3554, 0xFB2D, [cable]))
            with mock.patch.object(P.time, "time", return_value=1700000000 + seconds), \
                 mock.patch.object(P.time, "monotonic", return_value=1000 + seconds), \
                 mock.patch.object(P, "me5_awake_seconds", return_value=700 + awake_seconds):
                devices = provider.poll()
            if not buses:
                self.assertEqual([], devices)
                return None
            [device] = devices
            self.assertTrue(device.online)
            self.assertEqual("pulsar:3554f5bc", device.key)
            return device.level, device.charging

        return poll

    def test_me5_charge_advances_only_after_a_tick_and_with_a_sufficient_gap(self):
        poll = self.me5_session()
        self.assertEqual((5, False), poll(0, receiver=reply(5, 0, 3390)))
        # 3540 mV maps to a target of 16. It is eleven points ahead of 5,
        # but only ten points ahead of 6, so the second tick must hold.
        charging = reply(15, 1, 3540)
        self.assertEqual((5, True), poll(1, cable=charging))
        self.assertEqual((5, True), poll(10.9, cable=charging))
        self.assertEqual((6, True), poll(11, cable=charging))
        self.assertEqual((6, True), poll(21, cable=charging))

    def test_me5_high_charge_uses_five_minute_ticks_until_full_is_confirmed(self):
        poll = self.me5_session()
        self.assertEqual((84, False), poll(0, receiver=reply(84, 0, 4030)))
        charging = reply(95, 1, 4201)
        self.assertEqual((84, True), poll(1, cable=charging))
        self.assertEqual((85, True), poll(11, cable=charging))
        self.assertEqual((86, True), poll(21, cable=charging))
        for seconds in range(51, 321, 30):
            self.assertEqual((86, True), poll(seconds, cable=charging))
        self.assertEqual((86, True), poll(320.9, cable=charging))
        self.assertEqual((87, True), poll(321, cable=charging))
        self.assertEqual((100, True), poll(322, cable=reply(100, 1, 4110)))

    def test_me5_replug_starts_from_last_wireless_poll(self):
        poll = self.me5_session()
        self.assertEqual((5, False), poll(0, receiver=reply(5, 0, 3400)))
        charging = reply(15, 1, 3850)
        self.assertEqual((5, True), poll(1, cable=charging))
        self.assertEqual((6, True), poll(11, receiver=reply(30, 0, 3720), cable=charging))
        self.assertEqual((23, False), poll(12, receiver=reply(23, 0, 3660)))
        self.assertEqual((23, True), poll(13, receiver=reply(30, 0, 3720), cable=charging))

    def test_me5_already_charging_at_startup_uses_single_report_estimate(self):
        poll = self.me5_session()
        self.assertEqual((15, True), poll(0, cable=reply(15, 1, 3850)))

    def test_me5_stale_wireless_level_is_not_used_to_seed_a_charge(self):
        poll = self.me5_session()
        self.assertEqual((5, False), poll(0, receiver=reply(5, 0, 3400)))
        self.assertEqual((80, True), poll(601, cable=reply(80, 1, 4030)))

    def test_me5_remembers_recent_level_when_receiver_is_removed_before_usb(self):
        poll = self.me5_session()
        self.assertEqual((15, False), poll(0, receiver=reply(15, 0, 3540)))
        self.assertIsNone(poll(5))
        self.assertEqual((15, True), poll(20, cable=reply(95, 1, 4164)))

    def test_me5_sleep_does_not_advance_charge_until_ten_seconds_awake(self):
        poll = self.me5_session()
        charging = reply(95, 1, 4200)
        poll(0, receiver=reply(5, 0, 3400))
        self.assertEqual((5, True), poll(1, cable=charging))
        self.assertEqual((5, True), poll(3601, cable=charging, awake_seconds=1))
        self.assertEqual((5, True), poll(3610, cable=charging, awake_seconds=10))
        self.assertEqual((6, True), poll(3611, cable=charging, awake_seconds=11))

    def test_me5_reports_full_on_first_poll_after_sleep(self):
        poll = self.me5_session()
        self.assertEqual((60, False), poll(0, receiver=reply(60, 0, 3960)))
        self.assertEqual((60, True), poll(1, cable=reply(95, 1, 4200)))
        full = reply(100, 1, 4197)
        self.assertEqual((100, True), poll(7201, cable=full, awake_seconds=1))

    def test_me5_awake_five_minute_polls_account_for_elapsed_ticks(self):
        poll = self.me5_session()
        charging = reply(75, 1, 4000)  # target 75, so the fast rise holds at 65
        self.assertEqual((5, False), poll(0, receiver=reply(5, 0, 3400)))
        self.assertEqual((5, True), poll(1, cable=charging))
        self.assertEqual((35, True), poll(302, cable=charging))  # 30 ten-second ticks
        self.assertEqual((65, True), poll(603, cable=charging))  # another 30 ticks
        self.assertEqual((65, True), poll(904, cable=charging))

    def test_me5_cable_and_receiver_share_one_icon(self):
        # USB capture on the owner's ME5 Pro: 95%, charging, 4088 mV.
        wired = bytes.fromhex("08 04 00 00 00 02 5f 01 0f f8 00 00 00 00 00 00 e0")
        key = "pulsar:3554f5bc"
        receiver = FakeBus(0x3554, 0xF5BC, [reply(25, 0, 3658)])
        cable = FakeBus(0x3554, 0xFB2D, [wired])
        buses = [receiver, cable]
        self.use_buses(buses)
        provider = P.PulsarProvider()
        [d] = provider.poll()
        self.assertEqual((key, "Dark Project ME5 Pro (wired)", 96, True, True),
                         (d.key, d.name, d.level, d.charging, d.online))
        self.assertIn("HID 95%, 4088 mV, displayed 96%", "\n".join(provider.diagnostics()))
        self.assertEqual([(0xFF02, 2)], cable.written())

        buses[:] = [cable]  # a silent cable poll keeps the last sample offline
        [d] = provider.poll()
        self.assertEqual((key, 96, False, False), (d.key, d.level, d.charging, d.online))
        buses[:] = [receiver]  # cable unplugged, receiver still asleep
        [d] = provider.poll()
        self.assertEqual((key, "Dark Project ME5 Pro (8K receiver)", 96, False, False),
                         (d.key, d.name, d.level, d.charging, d.online))
        buses[:] = [receiver, cable]  # replugged, but charging has not been reported again
        [d] = provider.poll()
        self.assertEqual((key, "Dark Project ME5 Pro (8K receiver)", 96, False, False),
                         (d.key, d.name, d.level, d.charging, d.online))
        buses[:] = [FakeBus(0x3554, 0xF5BC, [reply(94, 0, 4020)])]
        [d] = provider.poll()   # on battery the firmware percentage is shown as it is
        self.assertEqual((key, 94, False, True), (d.key, d.level, d.charging, d.online))
        buses.clear()
        self.assertEqual([], provider.poll())

    def test_the_cable_and_the_receiver_are_one_icon(self):
        # one R1 Pro Max: read on its receiver, then put on its cable (the receiver
        # goes quiet but stays plugged in), then unplugged from the cable again
        dongle = FakeBus(0x3554, 0xF58A, [reply(25, 0, 3658)])
        buses = [dongle]
        self.use_buses(buses)
        provider = P.PulsarProvider()
        [d] = provider.poll()
        self.assertEqual(("pulsar:3554f58a", 25, True), (d.key, d.level, d.online))

        for cable in ((0x373B, 0x1273), (0x3554, 0xF58C)):
            with self.subTest(cable=cable):
                buses[:] = [dongle, FakeBus(*cable, [R1_PRO_MAX_ATK_CABLE])]
                [d] = provider.poll()          # the same icon, now charging
                self.assertEqual(("pulsar:3554f58a", 40, True, True),
                                 (d.key, d.level, d.charging, d.online))
                buses[:] = [dongle]            # cable out, receiver not answering yet:
                [d] = provider.poll()          # the cable's level, greyed, not charging
                self.assertEqual(("pulsar:3554f58a", 40, False, False),
                                 (d.key, d.level, d.charging, d.online))
                self.assertEqual(P.PIDS[0x3554][0xF58A], d.name)   # not "(wired)"

                self.assertEqual({}, provider.legacy_key_aliases())

        # back on the receiver: its live reading
        buses[:] = [FakeBus(0x3554, 0xF58A, [reply(39, 0, 3770)])]
        [d] = provider.poll()
        self.assertEqual(("pulsar:3554f58a", 39, False, True),
                         (d.key, d.level, d.charging, d.online))

        # the receiver answering in the same poll as the cable: one icon, the cable's
        buses[:] = [FakeBus(0x3554, 0xF58A, [reply(25, 0, 3658)]),
                    FakeBus(0x373B, 0x1273, [R1_PRO_MAX_ATK_CABLE])]
        [d] = provider.poll()
        self.assertEqual(("pulsar:3554f58a", 40, True), (d.key, d.level, d.charging))

    def test_zaopin_z2_4k_is_read_over_both_transports(self):
        cases = (
            (0xF526, "Zaopin Z2 4K (wired)", 45, True, 3817),
            (0xF527, "Zaopin Z2 4K (2.4 GHz)", 30, False, 3704),
        )
        for pid, name, level, charging, mv in cases:
            with self.subTest(pid=pid):
                bus = self.one_receiver(pid=pid, replies=[reply(level, int(charging), mv)])
                [device] = P.PulsarProvider().poll()
                self.assertEqual((f"pulsar:3554{pid:04x}", name, level, charging, "mouse"),
                                 (device.key, device.name, device.level, device.charging,
                                  device.kind))
                self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_vgn_dragonfly_4k_receiver_is_read(self):
        # #323: the receiver is 3554:f505 with six vendor pages on interface 1, the
        # battery one (ff02:0002) among them; the same mouse on its cable is f506
        bus = self.one_receiver(vid=0x3554, pid=0xF505, replies=[reply(53, 0, 3980)])
        [d] = P.PulsarProvider().poll()
        self.assertEqual(("pulsar:3554f505", "VGN Dragonfly 4K (receiver)", 53),
                         (d.key, d.name, d.level))
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_vgn_dragonfly_4k_on_its_cable_is_read(self):
        self.one_receiver(vid=0x3554, pid=0xF506, replies=[reply(53, 1, 4010)])
        [d] = P.PulsarProvider().poll()
        self.assertEqual(("pulsar:3554f506", "VGN Dragonfly 4K (wired)", 53),
                         (d.key, d.name, d.level))
        self.assertTrue(d.charging)

    def test_the_vendor_control_collection_is_the_one_that_gets_the_request(self):
        bus = self.one_receiver(replies=[reply(64)])
        P.PulsarProvider().poll()
        self.assertEqual([(0xFF02, 0x0002)], bus.written(),
                         "the request must go to the collection the OpenMouse ATK/VXE panel opens")

    def test_the_request_is_the_17_byte_power_query(self):
        bus = self.one_receiver(replies=[reply(64)])
        P.PulsarProvider().poll()
        c = next(c for c in bus.cols if c.sent)
        sent, = c.sent
        self.assertEqual(P.make_request(), sent)
        self.assertEqual(17, len(sent))
        self.assertEqual(0x08, sent[0])
        self.assertEqual(0x04, sent[1])
        self.assertEqual(0x55, sum(sent) % 256)

    def test_the_power_flag_means_charging(self):
        self.one_receiver(replies=[reply(55, 1)])
        found = P.PulsarProvider().poll()
        self.assertTrue(found[0].charging)

    def test_a_wrong_checksum_is_refused(self):
        self.one_receiver(replies=[reply(78, 0, 3900, break_checksum=True)])
        provider = P.PulsarProvider()
        self.assertEqual([], provider.poll())
        self.assertIn("no power reply", "\n".join(provider.diagnostics()))

    def test_a_level_above_100_is_refused(self):
        self.one_receiver(replies=[reply(200)])
        self.assertEqual([], P.PulsarProvider().poll())

    def test_an_event_frame_is_skipped_and_the_reply_after_it_is_used(self):
        # the same endpoint pushes events (command 0x0a); they are not a battery reply
        self.one_receiver(replies=[reply(78, command=0x0A),
                                   reply(41),
                                   reply(78, 0, 3900)])
        found = P.PulsarProvider().poll()
        self.assertEqual(41, found[0].level)

    def test_a_short_reply_is_ignored(self):
        bus = self.one_receiver()
        bus.cols[5].replies = [b"\x08\x04\x00"]
        self.assertEqual([], P.PulsarProvider().poll())

    def test_a_sleeping_dongle_gives_no_device(self):
        self.one_receiver(replies=[])
        self.assertEqual([], P.PulsarProvider().poll())

    def test_the_captured_crazylight_frames_parse(self):
        self.assertEqual((20, False), P.parse_power(CRAZYLIGHT_DONGLE))
        self.assertEqual(3562, P.voltage_mv(CRAZYLIGHT_DONGLE))
        self.assertEqual((25, True), P.parse_power(CRAZYLIGHT_CABLE))
        self.assertEqual(3666, P.voltage_mv(CRAZYLIGHT_CABLE))

    def test_the_crazylight_mini_is_read_on_both_transports(self):
        self.one_receiver(vid=0x3710, pid=0x5406, replies=[CRAZYLIGHT_DONGLE])
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        self.assertEqual(("pulsar:37105406", "Pulsar X2 CrazyLight Mini (2.4 GHz)", 20, False),
                         (found[0].key, found[0].name, found[0].level, found[0].charging))
        self.one_receiver(vid=0x3710, pid=0x3414, replies=[CRAZYLIGHT_CABLE])
        found = P.PulsarProvider().poll()
        self.assertEqual(("pulsar:37103414", "Pulsar X2 CrazyLight Mini (wired)", 25, True),
                         (found[0].key, found[0].name, found[0].level, found[0].charging))

    def test_every_claimed_id_answers_the_same_request(self):
        for vid, pids in P.PIDS.items():
            for pid in pids:
                with self.subTest(vid=vid, pid=pid):
                    bus = FakeBus(vid, pid, [reply(33)])
                    P.output_length = lambda path: None
                    P.hidlist = types.SimpleNamespace(enumerate=bus.enumerate)
                    P.hid = types.SimpleNamespace(device=bus.device_class())
                    if (vid, pid) in P.SET_REPORT_PIDS:
                        # This dongle refuses WriteFile; the separate test above
                        # checks the SET_REPORT path, here only the level matters.
                        with mock.patch.object(P, "set_output_query", lambda path: reply(33)):
                            found = P.PulsarProvider().poll()
                        self.assertEqual(1, len(found), "no reading for %04x:%04x" % (vid, pid))
                        self.assertEqual(33, found[0].level)
                        continue
                    found = P.PulsarProvider().poll()
                    self.assertEqual(1, len(found), "no reading for %04x:%04x" % (vid, pid))
                    self.assertEqual(33, found[0].level)
                    c = next(c for c in bus.cols if c.sent)
                    self.assertEqual(P.make_request(), c.sent[0])

    def test_the_control_collection_is_used_when_its_output_report_fits(self):
        bus = self.one_receiver(replies=[reply(64)], lengths={(0xFF02, 0x0002): 17})
        P.PulsarProvider().poll()
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_a_collection_that_cannot_take_the_frame_is_skipped(self):
        # Windows refuses a 17-byte write to a collection that has no such report:
        # the keepalive report on FF02 is 64 bytes, so the frame goes to FF04 instead
        bus = self.one_receiver(replies=[reply(72)], shape=[(1, 0xFF05, 0x0000),
                                                            (1, 0xFF02, 0x0002),
                                                            (1, 0xFF04, 0x0002)],
                                answering=(0xFF04, 0x0002),
                                lengths={(0xFF05, 0x0000): 0, (0xFF02, 0x0002): 64,
                                         (0xFF04, 0x0002): 17})
        provider = P.PulsarProvider()
        found = provider.poll()
        self.assertEqual(72, found[0].level)
        self.assertEqual([(0xFF04, 0x0002)], bus.written())
        diag = "\n".join(provider.diagnostics())
        self.assertIn("ff02:0002 output=64 cannot take a 17-byte frame; skipped", diag)
        self.assertIn("output=17", diag)

    def test_the_request_goes_to_the_first_collection_that_fits_when_there_is_no_control_one(self):
        bus = self.one_receiver(replies=[reply(48)], shape=[(1, 0xFF05, 0x0000),
                                                            (1, 0xFF03, 0x0000)],
                                answering=(0xFF03, 0x0000),
                                lengths={(0xFF05, 0x0000): 8, (0xFF03, 0x0000): 17})
        found = P.PulsarProvider().poll()
        self.assertEqual(48, found[0].level)
        self.assertEqual([(0xFF03, 0x0000)], bus.written())

    def test_an_unknown_output_length_never_disqualifies_a_collection(self):
        # on a system where the caps query says nothing, the usage rule still decides
        self.one_receiver(replies=[reply(64)])
        P.PulsarProvider().poll()
        self.assertEqual([(0xFF02, 0x0002)], self.bus.written())

    def test_an_unknown_length_still_qualifies_when_the_control_collection_is_wrong(self):
        # the control collection says 8 (no 17-byte report); the next one says nothing.
        # Unknown must not disqualify it, or the frame is written to a collection that
        # refuses it and the device looks switched off
        bus = self.one_receiver(replies=[reply(66)],
                                shape=[(1, 0xFF02, 0x0002), (1, 0xFF05, 0x0000)],
                                answering=(0xFF05, 0x0000),
                                lengths={(0xFF02, 0x0002): 8})
        found = P.PulsarProvider().poll()
        self.assertEqual(66, found[0].level)
        self.assertEqual([(0xFF05, 0x0000)], bus.written())

    def test_the_diagnostic_names_the_output_length(self):
        self.one_receiver(replies=[reply(64)], lengths={(0xFF02, 0x0002): 17})
        provider = P.PulsarProvider()
        provider.poll()
        self.assertIn("ff02:0002 output=17", "\n".join(provider.diagnostics()))

    def test_an_interface_1_collection_is_used_when_the_control_one_is_absent(self):
        shape = [(1, 0xFF05, 0x0000), (1, 0x0001, 0x0080)]
        bus = self.one_receiver(replies=[reply(51)], shape=shape,
                                answering=(0xFF05, 0x0000))
        found = P.PulsarProvider().poll()
        self.assertEqual(51, found[0].level)
        self.assertEqual([(0xFF05, 0x0000)], bus.written())

    def test_a_device_that_is_not_in_the_table_is_not_queried(self):
        bus = self.one_receiver(vid=0x3554, pid=0x1234, replies=[reply(78)])
        self.assertEqual([], P.PulsarProvider().poll())
        self.assertEqual([], bus.written())

    def test_the_hitscan_receiver_is_read(self):
        bus = self.one_receiver(vid=0x3770, pid=0x0200, replies=[reply(100, 0, 4393)],
                                shape=HITSCAN_SHAPE)
        found = P.PulsarProvider().poll()
        self.assertEqual(1, len(found))
        self.assertEqual("Hitscan Hyperlight (2.4 GHz)", found[0].name)
        self.assertEqual(100, found[0].level)
        self.assertEqual("pulsar:37700200", found[0].key)
        self.assertEqual([(0xFF02, 0x0002)], bus.written())

    def test_the_hitscan_on_its_cable_is_read(self):
        self.one_receiver(vid=0x3770, pid=0x0100, replies=[reply(74, 1, 4000)],
                          shape=HITSCAN_SHAPE)
        found = P.PulsarProvider().poll()
        self.assertEqual("Hitscan Hyperlight (wired)", found[0].name)
        self.assertEqual(74, found[0].level)

    def test_the_captured_hitscan_frames_parse(self):
        """The literal frames in sopparus/hitscan-battery's NOTES.md, byte 5 being
        0x02 there - which this provider does not check, and must not. The second is
        the one that disproved the vendor app's indicator: the device answered 75
        while Hitscan Utility displayed 100."""
        for raw, level, mv in (("08040000000264001129000000000000a9", 100, 4393),
                               ("0804000000024b00107300000000000079", 75, 4211),
                               ("0804000000026400112d000000000000a5", 100, 4397)):
            frame = bytes.fromhex(raw)
            self.assertEqual((level, False), P.parse_power(frame))
            self.assertEqual(mv, P.voltage_mv(frame))


    # ------------------------------------------------- the idle mouse (#87, later report)

    def test_a_mouse_that_stops_answering_keeps_its_reading_greyed(self):
        self.one_receiver(replies=[reply(64, 1, 4020)])
        provider = P.PulsarProvider()
        with mock.patch.object(P.time, "time", return_value=1000.0):
            first = provider.poll()
        self.assertEqual(1, len(first))
        self.assertTrue(first[0].online)
        self.assertFalse(first[0].wake_on_input, "a fresh reading is not a wake candidate")
        with mock.patch.object(P.time, "time", return_value=1060.0):
            kept = provider.poll()          # idle now: the receiver goes quiet
        self.assertEqual(1, len(kept), "the reading stays while the mouse is enumerated")
        self.assertFalse(kept[0].online, "a held reading is greyed out")
        # the last reading came from the cable (charging); a mouse the receiver can
        # no longer hear is asleep, so the flag must not stay on (#109 lesson)
        self.assertEqual((64, False), (kept[0].level, kept[0].charging))
        self.assertTrue(kept[0].asleep, "a held reading is a sleeping device, not a charger")
        self.assertEqual("pulsar:3554f58a", kept[0].key)
        self.assertTrue(kept[0].wake_on_input, "the kept reading can be woken by input")

    def test_the_kept_reading_does_not_expire_while_the_receiver_is_present(self):
        # the 2026-10-03 report: a screen-off let the greyed reading expire and the
        # re-created icon came back at a new tray position - it must never expire
        self.one_receiver(replies=[reply(64)])
        provider = P.PulsarProvider()
        with mock.patch.object(P.time, "time", return_value=1000.0):
            self.assertEqual(1, len(provider.poll()))
        with mock.patch.object(P.time, "time", return_value=1000.0 + 3600.0):
            kept = provider.poll()
        self.assertEqual(1, len(kept), "the receiver is still plugged in")
        self.assertFalse(kept[0].online)
        self.assertEqual(64, kept[0].level)

    def test_an_unplugged_receiver_is_not_kept(self):
        self.one_receiver(replies=[reply(64)])
        provider = P.PulsarProvider()
        with mock.patch.object(P.time, "time", return_value=1000.0):
            self.assertEqual(1, len(provider.poll()))
        self.bus.cols.clear()               # the receiver is pulled out of the machine
        with mock.patch.object(P.time, "time", return_value=1005.0):
            self.assertEqual([], provider.poll())

    def test_the_diagnostic_says_the_reading_is_kept(self):
        self.one_receiver(replies=[reply(64)])
        provider = P.PulsarProvider()
        with mock.patch.object(P.time, "time", return_value=1000.0):
            provider.poll()
        with mock.patch.object(P.time, "time", return_value=1060.0):
            provider.poll()
        diag = "\n".join(provider.diagnostics())
        self.assertIn("did not answer", diag)
        self.assertIn("greyed", diag)


class SetOutputQueryCancelTests(unittest.TestCase):
    """compx.set_output_query against a fake kernel32/hid.dll (#571)."""

    def run_query(self, answers):
        from providers import compx
        calls = []

        class Fn:
            def __init__(self, name, result):
                self.name, self.result = name, result

            def __call__(self, *args):
                calls.append((self.name, args))
                return self.result(*args) if callable(self.result) else self.result

        reads = iter(answers)
        last = {"error": 0}

        def read_file(handle, out, size, read, ov):
            answer = next(reads, None)
            if answer is None:
                last["error"] = compx._ERROR_IO_PENDING
                return False
            for i, b in enumerate(answer):
                out[i] = b
            read._obj.value = len(answer)
            return True

        k32 = types.SimpleNamespace(
            CreateFileW=Fn("CreateFileW", 0x100), ReadFile=Fn("ReadFile", read_file),
            CreateEventW=Fn("CreateEventW", 0x200),
            WaitForSingleObject=Fn("WaitForSingleObject", 0x102),   # WAIT_TIMEOUT
            GetOverlappedResult=Fn("GetOverlappedResult", False),
            CancelIoEx=Fn("CancelIoEx", True), CloseHandle=Fn("CloseHandle", True))
        hidd = types.SimpleNamespace(HidD_SetOutputReport=Fn("HidD_SetOutputReport", True))

        def win_dll(name, **kw):
            return k32 if "kernel32" in name else hidd

        with mock.patch.object(compx.sys, "platform", "win32"), \
                mock.patch.object(compx.ctypes, "WinDLL", win_dll), \
                mock.patch.object(compx.ctypes, "get_last_error", lambda: last["error"]):
            got = compx.set_output_query(b"\\\\?\\hid#fake", timeout_ms=1)
        return got, [(name, args) for name, args in calls]

    def test_a_timed_out_read_is_waited_for_before_its_buffers_are_released(self):
        got, calls = self.run_query([])
        self.assertIsNone(got)
        names = [n for n, _ in calls]
        self.assertEqual(12, names.count("CancelIoEx"))
        for i, name in enumerate(names):
            if name != "CancelIoEx":
                continue
            nxt = calls[i + 1]
            self.assertEqual("GetOverlappedResult", nxt[0],
                             "the cancelled read must be completed before CloseHandle(event)")
            self.assertIs(True, nxt[1][3], "and waited for (bWait=True)")

    def test_the_power_reply_is_returned_after_other_reports(self):
        from providers import compx
        mouse = bytes([0x01, 0x00, 0x05, 0x00]) + bytes(13)
        power = compx.make_request()
        power[6], power[7] = 64, 1
        power[16] = compx.checksum(power[:16])
        got, calls = self.run_query([mouse, bytes(power)])
        self.assertEqual(bytes(power), got)
        self.assertEqual((64, True), compx.parse_power(got))
        self.assertEqual(1, sum(1 for n, _ in calls if n == "HidD_SetOutputReport"))


if __name__ == "__main__":
    unittest.main()
