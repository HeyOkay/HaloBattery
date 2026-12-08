"""Tests for providers/inphic.py. No hardware is needed.

The frames are the ones INPHIC HUB's own hidapi driver consumes - the vendor
app the reporter linked in #160. It enumerates 1d57:fa65, opens the
collection with usage page 0x000A and usage 0x0000, and checks byte 0 for
the report id 0x03, byte 1 for the model code (0x95 / 0x90 / 0x93 / 0x99),
byte 2 for the command (0x40 is the battery one) and byte 3 for the
sub-command: 0x01 carries the level in byte 4, 0x02 makes it show 100 %,
and 0x03 starts its charging animation and keeps the last level. The
collection shape is the reporter's diagnostics dump (1d57:fa65: a keyboard
and a mouse collection, then the four status collections on interface 2,
with the vendor app reading 000a:0000 and keeping ff00:0001 for its writes).

Two Attack Shark shapes live on one receiver id (1d57:fa60), each caught by a
reporter's own probe: the X11's `03 55 40 01 1f` = 31 % (#163) and the X6/R1
generation's `03 10 40 01 09` = 90 % (#69; the level is byte 4 x 10, per
blak0p's live-validated X6 protocol documents).

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import time
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import inphic as I  # noqa: E402

# frames as the vendor app's read buffer sees them (report id first; the rest
# of the 100-byte read is zeros)
LEVEL75 = [0x03, 0x95, 0x40, 0x01, 0x4B] + [0x00] * 95
LEVEL80 = [0x03, 0x90, 0x40, 0x01, 0x50] + [0x00] * 95
CHARGING = [0x03, 0x93, 0x40, 0x03, 0x00] + [0x00] * 95
FULL = [0x03, 0x99, 0x40, 0x02, 0x00] + [0x00] * 95

# the X3 Max's own announcement, byte for byte from #228's diagnostics: model 0x4E,
# command 0x40, sub 0x01, level 0x1E = 30 % (the report is five bytes)
AS_X3MAX_30 = [0x03, 0x4E, 0x40, 0x01, 0x1E]
AS_X3MAX_CHARGING = [0x03, 0x4E, 0x40, 0x03, 0x1E]
# #228: on the cable this model sends 0x02, not 0x03 - at 67 %, not at full
AS_X3MAX_CABLE = [0x03, 0x4E, 0x40, 0x02, 0x43] + [0x00] * 95

# the Attack Shark X11/R1 frame a reporter's probe caught on 1d57:fa60 (#163)
AS_31 = [0x03, 0x55, 0x40, 0x01, 0x1F] + [0x00] * 95
# the R1's own push from its receiver's probe run (#69) - the X6/R1
# generation's heartbeat, level in steps of ten (0x09 -> 90 %)
AS_R1_90 = [0x03, 0x10, 0x40, 0x01, 0x09] + [0x00] * 95
INPHIC = I.PIDS[0xFA65][1]
ATTACK = I.PIDS[0xFA60][1]


class FakeCollection:
    """replies: frames the collection answers with, in order."""

    def __init__(self, replies=()):
        self.replies = list(replies)
        self.opened = 0
        self.reads = 0

    def read(self):
        self.reads += 1
        if self.replies:
            f = self.replies.pop(0)
            return f if f is not None else []
        return []


def fake_device_class(cols, order_log):
    class FakeDevice:
        def open_path(self, path):
            self.c = cols[path]
            self.c.opened += 1
            order_log.append(path)

        def read(self, n, timeout):
            return self.c.read()

        def close(self):
            pass
    return FakeDevice


def receiver_entries(pid=0xFA65, prefix=b"kp"):
    # the collections of the reporter's dongle in the #160 dump order
    shape = [(0, 0x0001, 0x0006),      # keyboard collection: never opened
             (1, 0x0001, 0x0002),      # the mouse: never opened
             (2, 0x0001, 0x0080),      # system control
             (2, 0x000C, 0x0001),      # consumer control
             (2, 0x000A, 0x0000),      # where the vendor app reads the frames
             (2, 0xFF00, 0x0001),      # the vendor page (the app's write handle)
             (3, 0x0001, 0x0006)]      # the second keyboard collection
    return [{"product_id": pid, "interface_number": i, "usage_page": p, "usage": u,
             "path": prefix + b"-%d-%04x-%02x" % (i, p, u),
             "product_string": "Inphic KP 8K" if pid == 0xFA65 else "2.4G Wireless Device"}
            for i, p, u in shape]


STATUS_PATH = receiver_entries()[4]["path"]
VENDOR_PATH = receiver_entries()[5]["path"]
SYSTEM_PATH = receiver_entries()[2]["path"]
CONSUMER_PATH = receiver_entries()[3]["path"]
KEYBOARD_PATH = receiver_entries()[0]["path"]
MOUSE_PATH = receiver_entries()[1]["path"]
AS_STATUS_PATH = receiver_entries(pid=0xFA60, prefix=b"as")[4]["path"]


class ParseTest(unittest.TestCase):
    def test_the_level_frame_reads_75(self):
        self.assertEqual(I.parse_frame(LEVEL75, INPHIC), (75, False))

    def test_every_model_code_the_vendor_app_accepts_reads(self):
        for code in (0x95, 0x90, 0x93, 0x99):
            frame = [0x03, code, 0x40, 0x01, 0x32] + [0x00] * 95
            self.assertEqual(I.parse_frame(frame, INPHIC), (50, False), hex(code))

    def test_a_frame_without_the_report_id_reads_too(self):
        self.assertEqual(I.parse_frame(LEVEL75[1:], INPHIC), (75, False))

    def test_the_charging_frame_keeps_the_level_and_shows_charging(self):
        # byte 4 is not a level on a 0x03 frame; the vendor app keeps its last
        self.assertEqual(I.parse_frame(CHARGING, INPHIC), (None, True))

    def test_the_x3_max_cable_frame_is_charging_not_full(self):
        # his run: one minute after plugging in at 67 % the icon read 100 %
        self.assertEqual(I.parse_frame(AS_X3MAX_CABLE, ATTACK), (None, True))
        # the X11 keeps the vendor app's mapping: 0x02 really is full there
        self.assertEqual(I.parse_frame([0x03, 0x55, 0x40, 0x02, 0x00] + [0x00] * 95, ATTACK),
                         (100, True))

    def test_the_full_frame_shows_100_and_charging(self):
        self.assertEqual(I.parse_frame(FULL, INPHIC), (100, True))

    def test_the_x3_max_frame_reads_with_its_model_code(self):
        # #228: the X3 Max announces the X11 shape under its own model code (0x4E) -
        # nothing else in the five-byte report differs.
        self.assertEqual(I.parse_frame(AS_X3MAX_30, ATTACK), (30, False))
        self.assertEqual(I.parse_frame(AS_X3MAX_CHARGING, ATTACK), (None, True))
        self.assertIsNone(I.parse_frame(AS_X3MAX_30, INPHIC))   # not an Inphic code

    def test_the_attack_shark_frame_reads_with_its_own_models(self):
        # 0x55 is the Attack Shark X11/R1 code the reporter's probe caught
        # announcing 31 % on 1d57:fa60 (#163) - the same shape throughout
        self.assertEqual(I.parse_frame(AS_31, ATTACK), (31, False))
        charged = [0x03, 0x55, 0x40, 0x03, 0x00] + [0x00] * 95
        full = [0x03, 0x55, 0x40, 0x02, 0x00] + [0x00] * 95
        self.assertEqual(I.parse_frame(charged, ATTACK), (None, True))
        self.assertEqual(I.parse_frame(full, ATTACK), (100, True))

    def test_the_r1_generation_reads_in_steps_of_ten(self):
        # 0x09 -> 90 %: the R1's own push caught in #69; blak0p's X6 doc's
        # live idle frame reads 0x0a -> 100 %
        self.assertEqual(I.parse_frame(AS_R1_90, ATTACK), (90, False))
        idle = [0x03, 0x10, 0x40, 0x01, 0x0A] + [0x00] * 95
        self.assertEqual(I.parse_frame(idle, ATTACK), (100, False))

    def test_the_r1_generations_other_reports_are_not_levels(self):
        # the config ACK and the DPI-button report share the shape
        ack = [0x03, 0x10, 0x50, 0x00, 0x04] + [0x00] * 95
        dpi = [0x03, 0x10, 0x10, 0x02, 0x00] + [0x00] * 95
        self.assertIsNone(I.parse_frame(ack, ATTACK))
        self.assertIsNone(I.parse_frame(dpi, ATTACK))
        # a zero level (0 x 10) is refused like any other out-of-range one
        zero = [0x03, 0x10, 0x40, 0x01, 0x00] + [0x00] * 95
        self.assertIsNone(I.parse_frame(zero, ATTACK))

    def test_each_receivers_model_codes_are_gated(self):
        # a model byte is only trusted on the receiver it was proven on
        self.assertIsNone(I.parse_frame(AS_31, INPHIC))
        self.assertIsNone(I.parse_frame(AS_R1_90, INPHIC))
        self.assertIsNone(I.parse_frame(LEVEL75, ATTACK))

    def test_another_command_is_refused(self):
        self.assertIsNone(I.parse_frame([0x03, 0x95, 0x41, 0x01, 0x4B] + [0x00] * 95, INPHIC))
        self.assertIsNone(I.parse_frame([0x03, 0x95, 0x10, 0x00, 0x00] + [0x00] * 95, INPHIC))

    def test_levels_outside_1_to_100_are_refused(self):
        self.assertIsNone(I.parse_frame([0x03, 0x95, 0x40, 0x01, 0x00] + [0x00] * 95, INPHIC))
        self.assertIsNone(I.parse_frame([0x03, 0x95, 0x40, 0x01, 0x65] + [0x00] * 95, INPHIC))
        self.assertEqual(I.parse_frame([0x03, 0x95, 0x40, 0x01, 0x01] + [0x00] * 95, INPHIC),
                         (1, False))
        self.assertEqual(I.parse_frame([0x03, 0x95, 0x40, 0x01, 0x64] + [0x00] * 95, INPHIC),
                         (100, False))

    def test_a_short_frame_is_refused(self):
        self.assertIsNone(I.parse_frame([0x03, 0x95, 0x40], INPHIC))
        self.assertIsNone(I.parse_frame([0x95, 0x40], INPHIC))
        self.assertIsNone(I.parse_frame([], INPHIC))
        self.assertIsNone(I.parse_frame(None, INPHIC))


class PollTest(unittest.TestCase):
    def setUp(self):
        self._saved = (I.hid, I.hidlist, I.time)
        self.now = [1000.0]
        I.time = types.SimpleNamespace(time=lambda: self.now[0], sleep=lambda s: None)
        self.provider = I.InphicProvider()
        self.order = []

    def tearDown(self):
        I.hid, I.hidlist, I.time = self._saved

    def poll(self, entries, cols):
        I.hid = types.SimpleNamespace(device=fake_device_class(cols, self.order))
        I.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(entries))
        return self.provider.poll()

    def cols(self, entries, replies=(LEVEL75,), answer=STATUS_PATH):
        return {e["path"]: FakeCollection(replies if e["path"] == answer else ())
                for e in entries}

    def test_the_announced_level_is_read_without_writing_anything(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online, s.source, s.kind)
                          for s in out],
                         [("inphic:fa65", "Inphic In9 Pro", 75, False, True,
                           "inphic", "mouse")])
        self.assertEqual(self.provider._chosen.get(0xFA65), STATUS_PATH)
        self.assertEqual(cols[STATUS_PATH].opened, 1)

    def test_the_attack_shark_receiver_reads_its_own_frame(self):
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_31,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.source, s.kind)
                          for s in out],
                         [("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", 31, False,
                           "inphic", "mouse")])
        self.assertEqual(self.provider._chosen.get(0xFA60), AS_STATUS_PATH)

    def test_the_r1_receivers_frame_reads_its_own_level(self):
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_R1_90,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.source, s.kind)
                          for s in out],
                         [("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", 90, False,
                           "inphic", "mouse")])

    def test_the_x3_max_receiver_reads_its_own_frame(self):
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_X3MAX_30,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out],
                         [("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", 30, False)])

    def test_the_x11_revision_with_model_0x07_reads(self):
        # `03 07 40 01 5f` = 95 %, caught on an X11 receiver announcing model 0x07
        frame = [0x03, 0x07, 0x40, 0x01, 0x5F]
        self.assertEqual(I.parse_frame(frame, ATTACK), (95, False))
        self.assertEqual(I.parse_frame([0x03, 0x07, 0x40, 0x03, 0x5F], ATTACK), (None, True))
        self.assertIsNone(I.parse_frame(frame, INPHIC))
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(frame,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out],
                         [("inphic:fa60", "Attack Shark X11", 95, False)])

    def test_the_inphic_in6_with_model_0x41_reads(self):
        # `03 41 40 01 30` = 48 %, caught on the IN6's fa60 receiver ("Beken") in #691
        frame = [0x03, 0x41, 0x40, 0x01, 0x30]
        self.assertEqual(I.parse_frame(frame, ATTACK), (48, False))
        self.assertEqual(I.parse_frame([0x03, 0x41, 0x40, 0x03, 0x30], ATTACK), (None, True))
        self.assertIsNone(I.parse_frame(frame, INPHIC))   # fa65's list does not take it
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(frame,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out],
                         [("inphic:fa60", "Inphic IN6", 48, False)])

    # #691: with the charging cable in, the IN6's fa60 receiver leaves the system and
    # the mouse enumerates as 1d57:fa41, announcing on the same 000a:0000 collection
    IN6_LEVEL67 = [0x03, 0x41, 0x40, 0x01, 0x43]
    IN6_CABLE = [0x03, 0x41, 0x40, 0x03, 0x3B]      # its owner's capture on fa41

    def in6_cable_entries(self):
        return [dict(e, product_string="USB Gaming Mouse")
                for e in receiver_entries(pid=0xFA41, prefix=b"wd")]

    def test_the_in6_on_its_cable_shows_charging_on_the_receivers_icon(self):
        cable = self.in6_cable_entries()
        cols = self.cols(cable, replies=(self.IN6_CABLE,), answer=cable[4]["path"])
        out = self.poll(cable, cols)
        # the charging frame's last byte is not a level, as everywhere in the family
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online) for s in out],
                         [("inphic:fa60", "Inphic IN6", None, True, True)])
        self.assertEqual(self.provider._chosen.get(0xFA41), cable[4]["path"])

    def test_the_receivers_level_stays_while_the_in6_charges_then_clears(self):
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cable = self.in6_cable_entries()
        cols = self.cols(rx + cable, replies=(self.IN6_LEVEL67,), answer=AS_STATUS_PATH)
        out = self.poll(rx, cols)
        self.assertEqual([(s.key, s.level, s.charging) for s in out],
                         [("inphic:fa60", 67, False)])
        # cable in: the receiver is gone, the wired id announces charging
        cols[cable[4]["path"]].replies = [self.IN6_CABLE]
        self.now[0] += 30
        out = self.poll(cable, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging, s.online) for s in out],
                         [("inphic:fa60", "Inphic IN6", 67, True, True)])
        # cable out: the receiver is back but has not announced yet in this window -
        # the kept level is shown on battery, not still charging
        self.now[0] += 30
        out = self.poll(rx, cols)
        self.assertEqual([(s.key, s.level, s.charging) for s in out],
                         [("inphic:fa60", 67, False)])

    def test_the_name_stays_while_the_cable_is_in_and_the_receiver_is_silent(self):
        # #691 test build 2: on the owner's PC the receiver stays listed with the cable in
        # but goes quiet. From the second poll on, the receiver's kept reading (same
        # icon) carried the generic receiver name, because the model learned on the
        # cable was stored under the cable id.
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cable = self.in6_cable_entries()
        cols = self.cols(rx + cable, replies=(), answer=AS_STATUS_PATH)
        names = []
        for _ in range(3):
            cols[cable[4]["path"]].replies = [self.IN6_CABLE]
            self.now[0] += 5
            out = self.poll(rx + cable, cols)
            names.append([(s.key, s.name, s.charging) for s in out])
        self.assertEqual(names, [[("inphic:fa60", "Inphic IN6", True)]] * 3)
        self.assertIn("[Inphic] pid=fa60 'Inphic IN6'", "\n".join(self.provider.diagnostics()))

    def test_the_cable_id_only_takes_the_in6s_model_code(self):
        self.assertIsNone(I.parse_frame(AS_31, I.PIDS[0xFA41][1]))
        cable = self.in6_cable_entries()
        cols = self.cols(cable, replies=(AS_31,), answer=cable[4]["path"])
        self.assertEqual(self.poll(cable, cols), [])

    def test_receiver_and_cable_together_make_one_icon_and_charging_wins(self):
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cable = self.in6_cable_entries()
        cols = self.cols(rx + cable, replies=(self.IN6_LEVEL67,), answer=AS_STATUS_PATH)
        cols[cable[4]["path"]].replies = [self.IN6_CABLE]
        out = self.poll(rx + cable, cols)
        self.assertEqual([(s.key, s.level, s.charging) for s in out],
                         [("inphic:fa60", 67, True)])

    X11_95 = [0x03, 0x55, 0x40, 0x01, 0x5F]

    def test_a_different_fa60_mouse_and_a_wired_in6_stay_two_icons(self):
        # PR #715 review: an X11 on an fa60 receiver at 95 % and an IN6 charging on its
        # fa41 cable. The cable must not share the X11's icon, or its charge-only
        # frame would reuse 95 % and hide the X11.
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cable = self.in6_cable_entries()
        cols = self.cols(rx + cable, replies=(self.X11_95,), answer=AS_STATUS_PATH)
        cols[cable[4]["path"]].replies = [self.IN6_CABLE]
        want = [("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", 95, False),
                ("inphic:fa41", "Inphic IN6", None, True)]
        out = self.poll(rx + cable, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out], want)
        # next poll, both announce again: still two icons, no level crosses over
        cols[AS_STATUS_PATH].replies = [self.X11_95]
        cols[cable[4]["path"]].replies = [self.IN6_CABLE]
        self.now[0] += 5
        out = self.poll(rx + cable, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out], want)

    def test_an_unplugged_x11_does_not_decide_the_in6s_icon(self):
        # PR #715 review: an X11 read on an fa60 receiver, then that receiver unplugged
        # and only the IN6's cable connected. The X11's model must not send the IN6 to
        # its own fa41 icon, and the X11's kept 95 % must not show for the cable.
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cable = self.in6_cable_entries()
        cols = self.cols(rx + cable, replies=(self.X11_95,), answer=AS_STATUS_PATH)
        out = self.poll(rx, cols)
        self.assertEqual([(s.key, s.level) for s in out], [("inphic:fa60", 95)])
        seen = []
        for replies in ([], [self.IN6_CABLE]):                   # silent first, then charging
            cols[cable[4]["path"]].replies = list(replies)
            self.now[0] += 5
            seen.append([(s.key, s.name, s.level, s.charging)
                         for s in self.poll(cable, cols)])
        self.assertEqual(seen, [[], [("inphic:fa60", "Inphic IN6", None, True)]])
        # the IN6 back on its own receiver keeps the same icon
        cols[AS_STATUS_PATH].replies = [self.IN6_LEVEL67]
        self.now[0] += 5
        out = self.poll(rx, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out],
                         [("inphic:fa60", "Inphic IN6", 67, False)])

    def test_a_kept_level_is_not_reused_by_another_models_charging_frame(self):
        # the level on an icon belongs to the model that sent it: an IN6's 67 % kept
        # on fa60 is not shown for an X11 that then announces only "charging" there
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(rx, replies=(self.IN6_LEVEL67,), answer=AS_STATUS_PATH)
        self.poll(rx, cols)
        cols[AS_STATUS_PATH].replies = [[0x03, 0x55, 0x40, 0x03, 0x5F]]
        self.now[0] += 5
        out = self.poll(rx, cols)
        self.assertEqual([(s.key, s.name, s.level, s.charging) for s in out],
                         [("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", None, True)])

    def test_the_diagnostics_header_names_the_model_once_seen(self):
        # the reporter noticed the header still said the receiver's generic name (#691)
        rx = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(rx, replies=(self.IN6_LEVEL67, self.IN6_LEVEL67),
                         answer=AS_STATUS_PATH)
        self.poll(rx, cols)
        self.poll(rx, cols)
        self.assertIn("[Inphic] pid=fa60 'Inphic IN6'", "\n".join(self.provider.diagnostics()))

    def test_both_receivers_present_read_side_by_side(self):
        entries = receiver_entries() + receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(LEVEL75,), answer=STATUS_PATH)
        cols[AS_STATUS_PATH].replies = [AS_31]
        out = self.poll(entries, cols)
        self.assertEqual([(s.key, s.level) for s in out],
                         [("inphic:fa65", 75), ("inphic:fa60", 31)])

    def test_the_charging_frame_then_a_level_frame_reads_75_charging_false(self):
        entries = receiver_entries()
        cols = self.cols(entries, replies=(CHARGING,))
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out], [(None, True, True)])
        cols[STATUS_PATH].replies = [LEVEL75]
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out], [(75, False, True)])

    def test_the_x3_max_keeps_its_level_on_the_cable(self):
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_X3MAX_30,), answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging) for s in out], [(30, False)])
        cols[AS_STATUS_PATH].replies = [AS_X3MAX_CABLE]
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging) for s in out], [(30, True)])

    def test_the_diagnostics_keep_the_recent_frames(self):
        # a dump taken after the plug-in moment must still show that frame (#228)
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_X3MAX_CABLE,), answer=AS_STATUS_PATH)
        self.poll(entries, cols)
        text = "\n".join(self.provider.diagnostics())
        self.assertIn("recent frames", text)
        self.assertIn("03 4e 40 02 43", text)
        self.assertIn("charging", text)

    def test_a_charging_frame_does_not_hide_a_level_frame_behind_it(self):
        # #228 follow-up: on the cable the mouse mixes charging frames with level
        # frames. The read used to return on the first parsable frame, so a charging
        # frame that arrived first froze the level at the pre-cable value until the
        # cable came out.
        entries = receiver_entries(pid=0xFA60, prefix=b"as")
        cols = self.cols(entries, replies=(AS_X3MAX_CHARGING, AS_X3MAX_30),
                         answer=AS_STATUS_PATH)
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out],
                         [(30, True, True)])
        self.assertEqual(self.provider._chosen.get(0xFA60), AS_STATUS_PATH)

    def test_the_charging_frame_keeps_the_last_level(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        cols[STATUS_PATH].replies = [CHARGING]
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out], [(75, True, True)])

    def test_the_full_frame_shows_100_while_charging(self):
        entries = receiver_entries()
        cols = self.cols(entries, replies=(FULL,))
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out], [(100, True, True)])

    def test_the_collection_that_delivers_is_remembered_and_alone_is_enough(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.order.clear()
        out = self.poll(entries, cols)
        self.assertEqual([s.level for s in out], [75])
        self.assertEqual(self.order, [STATUS_PATH])          # only the known one is opened
        self.assertEqual(cols[VENDOR_PATH].opened, 0)

    def test_the_mouse_and_keyboard_collections_are_never_opened(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.assertEqual(cols[MOUSE_PATH].opened, 0)
        self.assertEqual(cols[KEYBOARD_PATH].opened, 0)                  # interface 0
        self.assertEqual(cols[receiver_entries()[6]["path"]].opened, 0)  # interface 3

    def test_the_first_delivering_collection_wins_and_stops_the_sweep(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.assertEqual(cols[SYSTEM_PATH].opened, 0)        # never reached
        self.assertEqual(cols[CONSUMER_PATH].opened, 0)

    def test_a_missed_poll_keeps_the_level_lit_for_a_while(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.now[0] += 60                                    # < ONLINE_FRESH
        for c in cols.values():
            c.replies = []
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.online) for s in out], [(75, True)])

    def test_a_longer_silence_greys_the_icon(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.now[0] += 150                                   # ONLINE_FRESH .. ASLEEP_KEEP
        for c in cols.values():
            c.replies = []
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.online) for s in out], [(75, False)])

    def test_silence_after_the_keep_window_drops_the_device(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.now[0] += I.ASLEEP_KEEP + 1
        for c in cols.values():
            c.replies = []
        self.assertEqual(self.poll(entries, cols), [])

    def test_a_gone_device_is_swept_for_again_on_all_collections(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.now[0] += I.RESWEEP_AFTER + 1        # the back-off has passed
        cols[STATUS_PATH].replies = []
        cols[VENDOR_PATH].replies = [LEVEL80]      # it comes back on the vendor page
        out = self.poll(entries, cols)
        self.assertEqual([s.level for s in out], [80])
        self.assertEqual(self.provider._chosen.get(0xFA65), VENDOR_PATH)

    def test_an_overnight_silence_does_not_sweep_every_poll(self):
        # a mouse that is off overnight used to sweep every candidate collection
        # on every poll (#181 review, @ahmedkhursheed23): the known collection is
        # listened to alone, and the sweep happens at most once per RESWEEP_AFTER
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)                             # discovery: the sweep
        for c in cols.values():
            c.replies = []
        self.now[0] += 150                                   # past ONLINE_FRESH
        self.order.clear()
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.online) for s in out], [(75, False)])
        self.assertEqual(self.order, [STATUS_PATH])          # the known one only
        self.assertEqual(cols[VENDOR_PATH].opened, 0)
        self.now[0] += 500                                   # the back-off has passed
        self.order.clear()
        self.poll(entries, cols)                             # the one sweep
        self.assertIn(VENDOR_PATH, self.order)
        self.order.clear()
        self.poll(entries, cols)                             # and not again
        self.assertEqual(self.order, [STATUS_PATH])

    def test_a_never_seen_mouse_listens_on_the_status_collection_every_poll(self):
        # A mouse that is off from app start never teaches a collection, so there is
        # nothing to listen to alone - but the full sweep on every poll is ~5.5 s with
        # two receivers (#181 review, @ahmedkhursheed23). The status collection is
        # listened to on every poll (one collection, cheap) and the rest of the sweep
        # waits for the DETECT_RETRY back-off. A backed-off poll used to listen
        # nowhere at all, which left the diagnostics empty when a reporter sent one
        # (#228).
        entries = receiver_entries()
        cols = self.cols(entries, replies=(), answer=STATUS_PATH)   # nothing answers
        self.assertEqual([], self.poll(entries, cols))              # the first sweep
        self.assertIn(STATUS_PATH, self.order)
        self.order.clear()
        self.now[0] += I.DETECT_RETRY - 1
        self.assertEqual([], self.poll(entries, cols))              # status only
        self.assertEqual(self.order, [STATUS_PATH])
        self.order.clear()
        self.now[0] += 2
        self.assertEqual([], self.poll(entries, cols))              # full sweep again
        self.assertIn(VENDOR_PATH, self.order)
        self.order.clear()
        self.assertEqual([], self.poll(entries, cols))              # status only again
        self.assertEqual(self.order, [STATUS_PATH])

    def test_a_heartbeat_without_a_level_refreshes_the_clock(self):
        entries = receiver_entries()
        cols = self.cols(entries)
        self.poll(entries, cols)
        self.now[0] += 80
        cols[STATUS_PATH].replies = [CHARGING]       # seen: heartbeat, no level
        self.poll(entries, cols)
        self.now[0] += 40                            # 120 s since the level, 40 since the frame
        cols[STATUS_PATH].replies = []
        out = self.poll(entries, cols)
        self.assertEqual([(s.level, s.charging, s.online) for s in out], [(75, True, True)])

    def test_silence_on_the_first_poll_gives_nothing(self):
        entries = receiver_entries()
        cols = self.cols(entries, replies=())
        out = self.poll(entries, cols)
        self.assertEqual(out, [])
        self.assertTrue(any("no frame" in line for line in self.provider.diagnostics()))

    def test_no_dongle_gives_nothing(self):
        self.assertEqual(self.poll([], {}), [])

    def test_other_pids_are_ignored(self):
        entries = [dict(e, product_id=0xFA66) for e in receiver_entries()]
        cols = self.cols(entries)
        self.assertEqual(self.poll(entries, cols), [])
        self.assertTrue(all(not c.opened for c in cols.values()))

    # ---------------------------------------------------------------- order

    def test_candidates_prefer_the_vendor_apps_collection(self):
        cand = I.candidates(receiver_entries())
        self.assertEqual(cand[0]["path"], STATUS_PATH)
        self.assertEqual(cand[1]["path"], VENDOR_PATH)

    def test_candidates_never_include_the_mouse_or_keyboards(self):
        usages = [(d["usage_page"], d["usage"]) for d in I.candidates(receiver_entries())]
        self.assertNotIn((0x0001, 0x0002), usages)
        self.assertNotIn((0x0001, 0x0006), usages)
        self.assertEqual(len(usages), 4)


if __name__ == "__main__":
    unittest.main()
