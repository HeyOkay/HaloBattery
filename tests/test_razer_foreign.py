"""Tests for providers/razer.py: another app talks to the same collection (issue #108).

Razer mice answer a feature report request in a single reply buffer. RGB software
(Synapse, Chroma apps) sends lighting frames (class 0x0f) to the same collection many
times a second, so the buffer mostly holds *its* replies, with status 02 and a new
transaction id each time. The fake device below does that. A fake clock replaces time,
so the provider's 1 s waits take no real time.

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import types
import unittest

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))

from providers import razer as R  # noqa: E402


class Clock:
    def __init__(self):
        self.now = 1000.0

    def time(self):
        return self.now

    def sleep(self, s):
        self.now += s


def foreign_packet(n):
    """A reply to someone else's lighting frame: status 02, class 0f id 03."""
    out = bytearray(90)
    out[0], out[1], out[5], out[6], out[7] = R.STATUS_OK, (n * 7) % 0x20, 0x08, 0x0F, 0x03
    return out


class BusyMouse:
    """answer_on: the n-th request (1-based) that the mouse answers; 0 = none.
    Every other read returns another app's packet."""

    def __init__(self, answer_on=0, raw_level=0xB5, charging=0):
        self.answer_on = answer_on
        self.values = {0x80: raw_level, 0x84: charging}
        self.requests = []          # (transaction id, class, id) of every request
        self.pending = None
        self.reads = 0
        self.opened = 0

    def on_request(self, req):
        self.requests.append((req[1], req[6], req[7]))
        n = sum(1 for r in self.requests if r[1:] == (req[6], req[7]))
        self.pending = req if self.answer_on and n >= self.answer_on else None

    def reply(self):
        self.reads += 1
        if self.pending is not None:
            req, self.pending = self.pending, None
            out = bytearray(90)
            out[0] = R.STATUS_OK
            out[1:8] = req[1:8]
            out[9] = self.values[req[7]]
        else:
            out = foreign_packet(self.reads)
        return [0x00] + list(out)


class WindowMouse(BusyMouse):
    """Answers every request, but another app's packet replaces the answer `window`
    seconds after the request went out - Synapse's lighting traffic on a clock, not
    by send count (PR #716 review). answers: the command ids it answers at all."""

    def __init__(self, clock, window=0.04, answers=(0x80, 0x84), **kw):
        super().__init__(answer_on=1, **kw)
        self.clock, self.window, self.answers = clock, window, answers
        self.sent_at = None

    def on_request(self, req):
        self.requests.append((req[1], req[6], req[7]))
        self.pending = req if req[7] in self.answers else None
        self.sent_at = self.clock.now

    def reply(self):
        if self.pending is not None and self.clock.now - self.sent_at > self.window:
            self.pending = None                       # overwritten by the other app
        return super().reply()


class FakeBus:
    def __init__(self, mice):
        self.mice = mice

    def device_class(self):
        bus = self

        class FakeDevice:
            def open_path(self, path):
                self.m = bus.mice[path]
                self.m.opened += 1

            def send_feature_report(self, data):
                self.m.on_request(bytes(data[1:]))
                return len(data)

            def get_feature_report(self, report_id, size):
                return self.m.reply()

            def close(self):
                pass

        return FakeDevice


def issue_108_entries():
    # the Basilisk V3 X HyperSpeed receiver in the #108 diagnostics
    shape = [(-1, 0x000C, 1), (-1, 0x0001, 0x80), (0, 0x0001, 2), (1, 0x0001, 0), (1, 0x0001, 0),
             (1, 0x0001, 2), (1, 0x0001, 0), (1, 0x000C, 1), (1, 0x0001, 0x80), (1, 0x0001, 0),
             (1, 0x0001, 6), (2, 0x0001, 6)]
    return [{"product_id": 0x00B9, "interface_number": i, "usage_page": p, "usage": u,
             "path": b"c%d" % n, "product_string": "Razer Basilisk V3 X HyperSpeed",
             "serial_number": "000000000000"} for n, (i, p, u) in enumerate(shape)]


class ForeignRepliesTest(unittest.TestCase):
    def setUp(self):
        self._saved = (R.hid, R.hidlist, R.time)
        self.clock = Clock()
        R.time = types.SimpleNamespace(time=self.clock.time, sleep=self.clock.sleep)
        self.provider = R.RazerProvider()

    def tearDown(self):
        R.hid, R.hidlist, R.time = self._saved

    def poll(self, mice):
        entries = issue_108_entries()
        R.hid = types.SimpleNamespace(device=FakeBus(mice).device_class())
        R.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(entries))
        return self.provider.poll()

    def mice(self, answer_on=0, **kw):
        return {e["path"]: BusyMouse(answer_on, **kw) for e in issue_108_entries()}

    def test_issue_108_is_not_an_online_mouse_without_a_level(self):
        # 1.12.0 showed "no link (off or asleep)": an online icon with no level
        res = self.poll(self.mice())
        self.assertEqual(res, [])
        self.assertTrue(any("another app" in line for line in self.provider.diagnostics()))

    def test_one_collection_one_transaction_id_bounded_sends(self):
        mice = self.mice()
        self.poll(mice)
        used = [m for m in mice.values() if m.requests]
        self.assertEqual(len(used), 1)                    # no second (1 s) collection
        self.assertEqual(used[0].requests, [(0x1F, 0x07, 0x80)] * R.SENDS)

    def test_the_collection_is_kept_for_the_next_poll(self):
        mice = self.mice()
        self.poll(mice)
        first = [p for p, m in mice.items() if m.requests]
        for m in mice.values():
            m.answer_on = 1                               # the other app has closed
        res = self.poll(mice)
        self.assertEqual([(r.level, r.online) for r in res], [(71, True)])
        self.assertEqual([p for p, m in mice.items() if m.requests], first)

    def test_a_second_busy_poll_costs_one_request_round_not_two(self):
        mice = self.mice()
        self.poll(mice)
        start = self.clock.now
        self.poll(mice)
        self.assertEqual(sum(len(m.requests) for m in mice.values()), 2 * R.SENDS)
        self.assertLess(self.clock.now - start, 1.5)      # one ~1 s wait, not a re-probe

    def test_an_answer_to_a_repeated_request_is_read(self):
        # the other app overwrote the first request; the second one gets through
        res = self.poll(self.mice(answer_on=2, raw_level=0x80, charging=1))
        self.assertEqual([(r.level, r.charging, r.online) for r in res], [(50, True, True)])

    def test_last_level_stays_greyed_while_another_app_holds_the_mouse(self):
        mice = self.mice(answer_on=1)
        self.assertEqual([r.level for r in self.poll(mice)], [71])
        for m in mice.values():
            m.answer_on = 0
        res = self.poll(mice)
        self.assertEqual([(r.level, r.online) for r in res], [(71, False)])
        self.clock.now += R.ASLEEP_KEEP
        self.assertEqual(self.poll(mice), [])

    def test_a_normal_mouse_is_asked_once(self):
        mice = self.mice(answer_on=1)
        self.poll(mice)
        used = [m for m in mice.values() if m.requests]
        self.assertEqual(used[0].requests, [(0x1F, 0x07, 0x80), (0x1F, 0x07, 0x84)])


    def test_each_foreign_packet_sends_the_request_again_at_once(self):
        # #703: Synapse's lighting frames replace the reply within tens of ms, so the
        # request goes out again after every foreign packet and is read back quickly
        mice = self.mice()
        start = self.clock.now
        self.poll(mice)
        used = [m for m in mice.values() if m.requests][0]
        self.assertEqual(len(used.requests), R.SENDS)
        self.assertLessEqual(used.reads, R.SENDS + 20)     # bounded by the 1 s deadline
        self.assertLess(self.clock.now - start, 1.5)

    def test_the_fast_read_back_beats_a_reply_that_expires_in_40_ms(self):
        # PR #716 review: the answer survives 40 ms after each request. The first read
        # (60 ms) always misses it; only the 15 ms read-back after a resend catches it -
        # an 80 ms gap would miss it every time.
        mice = {e["path"]: WindowMouse(self.clock, raw_level=0xC5, charging=1)
                for e in issue_108_entries()}
        res = self.poll(mice)
        self.assertEqual([(r.level, r.charging, r.charging_known, r.online) for r in res],
                         [(77, True, True, True)])
        self.assertTrue(any("answered after 1 packet(s) for another app" in line
                            for line in self.provider.diagnostics()))

    def test_charging_stays_unknown_when_only_the_level_gets_through(self):
        # PR #716 review: the level reply got through, the charging one was always
        # overwritten - that is "charging unknown", not a known "not charging"
        mice = {e["path"]: WindowMouse(self.clock, answers=(0x80,), raw_level=0xC5)
                for e in issue_108_entries()}
        res = self.poll(mice)
        self.assertEqual([(r.level, r.charging, r.charging_known, r.online) for r in res],
                         [(77, False, False, True)])
        # and the greyed reading kept from it says unknown too
        for m in mice.values():
            m.answers = ()
        res = self.poll(mice)
        self.assertEqual([(r.level, r.charging_known, r.online) for r in res],
                         [(77, False, False)])

    def test_an_answer_on_a_late_resend_is_read_and_logged(self):
        res = self.poll(self.mice(answer_on=7, raw_level=0xFF))
        self.assertEqual([(r.level, r.online) for r in res], [(100, True)])
        self.assertTrue(any("answered after 6 packet(s) for another app" in line
                            for line in self.provider.diagnostics()))


def issue_703_entries():
    # the BlackWidow V4 Low-profile HyperSpeed receiver (02c9) in the #703 diagnostics
    shape = [(-1, 0x000C, 1), (-1, 0x0001, 0x80), (0, 0x0001, 6), (1, 0x0001, 0),
             (1, 0x0001, 6), (1, 0x0001, 2), (1, 0x000C, 1), (1, 0x0001, 0x80),
             (1, 0x0001, 0), (1, 0x0001, 0), (1, 0x0001, 0), (2, 0x0001, 2),
             (3, 0x0059, 1), (4, 0x0059, 1)]
    return [{"product_id": 0x02C9, "interface_number": i, "usage_page": p, "usage": u,
             "path": b"k%d-%d" % (n, i),
             "product_string": "Razer BlackWidow V4 Low-profile HyperSpeed",
             "serial_number": "000000000000"} for n, (i, p, u) in enumerate(shape)]


class Keyboard703(BusyMouse):
    """Answers only its own transaction id; 1f gets 04 (not responding), as in #703."""

    def __init__(self, tid=0x9F, **kw):
        super().__init__(**kw)
        self.tid = tid
        self.busy = False           # True: another app's packets fill the buffer

    def on_request(self, req):
        self.requests.append((req[1], req[6], req[7]))
        self.pending = req

    def reply(self):
        self.reads += 1
        req, self.pending = self.pending, None
        if self.busy or req is None:
            return [0x00] + list(foreign_packet(self.reads))
        out = bytearray(90)
        out[1:8] = req[1:8]
        if req[1] == self.tid:
            out[0] = R.STATUS_OK
            out[9] = self.values[req[7]]
        else:
            out[0] = R.STATUS_TIMEOUT
        return [0x00] + list(out)


class Issue703Test(unittest.TestCase):
    def setUp(self):
        self._saved = (R.hid, R.hidlist, R.time)
        self.clock = Clock()
        R.time = types.SimpleNamespace(time=self.clock.time, sleep=self.clock.sleep)
        self.provider = R.RazerProvider()

    def tearDown(self):
        R.hid, R.hidlist, R.time = self._saved

    def poll(self, devices):
        entries = issue_703_entries()
        R.hid = types.SimpleNamespace(device=FakeBus(devices).device_class())
        R.hidlist = types.SimpleNamespace(enumerate=lambda vid=0: list(entries))
        return self.provider.poll()

    def test_the_receiver_is_asked_with_9f_on_interface_2_first(self):
        kbd = Keyboard703(raw_level=0xFF)
        res = self.poll({b"k11-2": kbd})
        self.assertEqual([(r.name, r.level, r.kind) for r in res],
                         [("Razer BlackWidow V4 Low-profile HyperSpeed", 100, "keyboard")])
        self.assertEqual([t for t, _c, _i in kbd.requests], [0x9F, 0x9F])

    def test_a_wrong_id_cached_while_busy_does_not_pin_the_keyboard_asleep(self):
        # 1.18.0 order: another app was busy on the first poll, so 1f was cached from
        # its packets; when the app went quiet, 1f got 04 and the keyboard showed asleep
        # until a restart. A timeout from an id that never answered is not kept.
        kbd = Keyboard703(raw_level=0xFF)
        gkey = (0x02C9, "000000000000")
        self.provider._cache[gkey] = R._Cand(b"k11-2", 0x1F)
        res = self.poll({b"k11-2": kbd})
        self.assertEqual([(r.level, r.online) for r in res], [(100, True)])
        self.assertEqual(self.provider._cache[gkey].tid, 0x9F)

    def test_the_owners_reply_reads_77_not_charging(self):
        # razer703-test1 on the owner's receiver: `02 9f 00 00 00 02 07 80 00 c5` and
        # `.. 07 84 00 00` - 0xC5 = 197/255 = 77 %, on battery
        kbd = Keyboard703(raw_level=0xC5, charging=0)
        res = self.poll({b"k11-2": kbd})
        self.assertEqual([(r.level, r.charging, r.online) for r in res], [(77, False, True)])

    def test_a_proven_id_that_times_out_is_still_asleep(self):
        kbd = Keyboard703(raw_level=0xFF)
        self.poll({b"k11-2": kbd})
        kbd.tid = 0x00                                    # now it answers nothing: 04
        res = self.poll({b"k11-2": kbd})
        self.assertEqual([(r.level, r.online) for r in res], [(100, False)])


if __name__ == "__main__":
    unittest.main()
