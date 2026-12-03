"""#614: poll the existing vendor channel with the XInput interface disabled.

All HID calls and XInput slot checks are fake; requests and replies are literal
fixtures so the new path cannot pass just by agreeing with its own constants.
"""
import hashlib
import unittest
from unittest import mock

from providers import flydigi, xinput
from test_device_pr216_flydigi import FakePad


PATH = b"\\\\?\\hid#vid_37d7&pid_2401&mi_01#receiver-a#guid"
# Numbered 32-byte info response: device 130, wireless, 60%, firmware 65.113.
INFO = bytes.fromhex(
    "03 5a a5 01 00 00 82 01 00 00 00 00 03 00 00 00 "
    "41 71 00 00 00 00 00 00 00 00 00 00 00 00 00 00")


def collection(path=PATH, pid=0x2401, page=0xFFA0):
    return {"vendor_id": 0x37D7, "product_id": pid, "usage_page": page,
            "usage": 1, "path": path}


class StandaloneTests(unittest.TestCase):
    def setUp(self):
        self.now = 100.0
        self.pad = FakePad(frames=[INFO])
        self.infos = [collection()]
        self.dll = mock.Mock()
        self.dll.XInputGetState.return_value = 1167
        self.loader = mock.Mock(return_value=self.dll)
        for patch in (
            mock.patch.object(flydigi.time, "monotonic", side_effect=lambda: self.now),
            mock.patch.object(flydigi.hid, "device", side_effect=lambda: self.pad),
            mock.patch.object(flydigi.hidlist, "enumerate", side_effect=lambda vid: self.infos),
            mock.patch.object(xinput, "load_xinput", self.loader),
            mock.patch.object(xinput.wgi, "query", side_effect=AssertionError("no WGI needed")),
        ):
            patch.start()
            self.addCleanup(patch.stop)
        self.provider = flydigi.FlydigiProvider()

    def test_disabled_xinput_reads_battery_with_the_existing_requests(self):
        results = self.provider.poll()
        self.assertEqual(len(results), 1)
        status = results[0]
        self.assertEqual((status.name, status.level, status.charging, status.source, status.kind),
                         ("FlyDigi Vader 5 Pro", 60, False, "flydigi", "gamepad"))
        self.assertTrue(status.online)
        self.assertTrue(status.charging_known)
        self.assertEqual(self.pad.written, [b"\x00\x5a\xa5\x07\x00\x00",
                                            b"\x00\x5a\xa5\x01\x02\x00"])
        self.assertTrue(self.pad.closed)
        self.assertEqual([call.args[0] for call in self.dll.XInputGetState.call_args_list],
                         [0, 1, 2, 3])

    def test_absent_xinput_dll_does_not_prevent_hid_reading(self):
        self.loader.return_value = None
        self.assertEqual(self.provider.poll()[0].level, 60)

    def test_any_connected_slot_defers_without_opening_hid(self):
        for connected in range(4):
            with self.subTest(slot=connected):
                self.dll.XInputGetState.side_effect = lambda slot, state: 0 if slot == connected else 1167
                with mock.patch.object(flydigi.hid, "device") as device:
                    self.assertEqual(self.provider.poll(), [])
                    device.assert_not_called()
                self.assertIn("using the XInput provider", "\n".join(self.provider.diagnostics()))

    def test_unexpected_slot_errors_do_not_guess_ownership(self):
        for failure in (5, OSError("DLL call failed")):
            with self.subTest(failure=failure):
                self.dll.XInputGetState.side_effect = failure if isinstance(failure, Exception) else None
                self.dll.XInputGetState.return_value = failure
                with mock.patch.object(flydigi.hid, "device") as device:
                    self.assertEqual(self.provider.poll(), [])
                    device.assert_not_called()
                self.assertIn("slot check failed", "\n".join(self.provider.diagnostics()))

    def test_slot_changes_are_checked_on_every_poll(self):
        self.assertEqual(self.provider.poll()[0].level, 60)
        self.dll.XInputGetState.return_value = 0
        self.assertEqual(self.provider.poll(), [])
        self.dll.XInputGetState.return_value = 1167
        self.pad = FakePad(frames=[INFO])
        self.assertEqual(self.provider.poll()[0].level, 60)
        self.loader.assert_called_once()

    def test_known_pid_and_vendor_collection_only(self):
        self.infos = [collection(pid=0x2501), collection(pid=0x6001), collection(page=1)]
        with mock.patch.object(flydigi.hid, "device") as device:
            self.assertEqual(self.provider.poll(), [])
            device.assert_not_called()
        self.loader.assert_not_called()

    def test_empty_or_malformed_endpoint_is_not_opened(self):
        for path in (None, b"", "", 123):
            with self.subTest(path=path), mock.patch.object(flydigi.hid, "device") as device:
                self.infos = [collection(path=path)]
                self.assertEqual(self.provider.poll(), [])
                device.assert_not_called()

    def test_endpoint_keys_are_stable_distinct_and_duplicates_are_read_once(self):
        self.infos = [collection(), collection(PATH.upper()), collection(PATH.replace(b"-a", b"-b"))]
        with mock.patch.object(flydigi.hid, "device", side_effect=lambda: FakePad(frames=[INFO])) as device:
            first = self.provider.poll()
            self.assertEqual(device.call_count, 2)
            self.infos.reverse()
            second = self.provider.poll()
        self.assertEqual(len({s.key for s in first}), 2)
        self.assertEqual({s.key for s in first}, {s.key for s in second})
        self.assertTrue(all(s.key.startswith("flydigi:") for s in first))

    def test_no_reply_does_not_publish_a_placeholder_or_cached_level(self):
        self.assertEqual(self.provider.poll()[0].level, 60)
        self.pad = FakePad()
        self.assertEqual(self.provider.poll(), [])
        self.assertIn("no info reply", "\n".join(self.provider.diagnostics()))

    def test_invalid_frames_and_unknown_battery_states_are_refused(self):
        invalid = [b"", b"\x03\x5a\xa5\x01", bytes(32), INFO[:10]]
        for byte in (0x06, 0x30, 0xFF):
            frame = bytearray(INFO)
            frame[12] = byte
            invalid.append(bytes(frame))
        for frame in invalid:
            with self.subTest(frame=frame):
                self.now += 30
                self.pad = FakePad(frames=[frame])
                self.assertEqual(self.provider.poll(), [])
                self.assertTrue(self.pad.closed)

    def test_zero_full_and_charging_levels(self):
        for byte, level, charging in ((0x00, 0, False), (0x05, 100, False),
                                      (0x12, 40, True), (0x20, 100, True)):
            with self.subTest(byte=byte):
                frame = bytearray(INFO)
                frame[12] = byte
                self.pad = FakePad(frames=[frame])
                status = self.provider.poll()[0]
                self.assertEqual((status.level, status.charging), (level, charging))

    def test_device_disappears_during_read_and_next_poll_recovers(self):
        self.pad.read = mock.Mock(side_effect=[[], OSError("unplugged")])
        self.assertEqual(self.provider.poll(), [])
        self.assertTrue(self.pad.closed)
        self.pad = FakePad(frames=[INFO])
        self.now += 15
        self.assertEqual(self.provider.poll()[0].level, 60)

    def test_device_cannot_be_opened(self):
        self.pad.open_path = mock.Mock(side_effect=OSError("device removed"))
        self.assertEqual(self.provider.poll(), [])
        self.assertIn("device removed", "\n".join(self.provider.diagnostics()))

    def test_silent_endpoint_waits_15_seconds_after_read_timeouts(self):
        self.pad = FakePad()
        timeouts = []

        def timed_read(size, timeout_ms):
            timeouts.append(timeout_ms)
            self.now += timeout_ms / 1000
            return []

        self.pad.read = mock.Mock(side_effect=timed_read)
        self.assertEqual(self.provider.poll(), [])
        self.assertEqual(timeouts.count(25), 80)
        self.assertAlmostEqual(self.now, 102.002)
        finished = self.now
        writes = list(self.pad.written)
        for elapsed in (0, 5, 14.999):
            self.now = finished + elapsed
            self.assertEqual(self.provider.poll(), [])
            self.assertEqual(self.pad.written, writes)
            self.assertIn("retry deferred", "\n".join(self.provider.diagnostics()))
        self.now = finished + 15
        self.pad = FakePad(frames=[INFO])
        self.assertEqual(self.provider.poll()[0].level, 60)
        # A successful read clears the pause; an ordinary next poll reads again.
        self.pad = FakePad(frames=[INFO])
        self.assertEqual(self.provider.poll()[0].level, 60)

    def test_silent_endpoint_does_not_pause_another_receiver(self):
        other = PATH.replace(b"-a", b"-b")
        self.infos = [collection(), collection(other)]
        silent, awake = FakePad(), FakePad(frames=[INFO])
        with mock.patch.object(flydigi.hid, "device", side_effect=[silent, awake]) as device:
            result = self.provider.poll()
            self.assertEqual(len(result), 1)
            self.assertEqual(device.call_count, 2)
        with mock.patch.object(flydigi.hid, "device", return_value=FakePad(frames=[INFO])) as device:
            self.assertEqual(self.provider.poll()[0].key, result[0].key)
            device.assert_called_once()

    def test_removed_endpoint_forgets_pause_and_reconnect_reads_immediately(self):
        self.pad = FakePad()
        self.assertEqual(self.provider.poll(), [])
        # Removing one endpoint must clear only its pause, even with another present.
        self.infos = [collection(PATH.replace(b"-a", b"-b"))]
        self.pad = FakePad(frames=[INFO])
        self.assertEqual(len(self.provider.poll()), 1)
        self.infos = [collection()]
        self.pad = FakePad(frames=[INFO])
        self.assertEqual(len(self.provider.poll()), 1)

    def test_short_keys_migrate_legacy_settings_and_history_without_io(self):
        from test_hide_rename import hb, make_app

        digest = hashlib.sha256(PATH.lower()).hexdigest()
        old, new = f"flydigi:{digest}", f"flydigi:{digest[:16]}"
        self.assertEqual(self.provider.poll()[0].key, new)
        with mock.patch.object(flydigi.hid, "device") as device, \
                mock.patch.object(flydigi.hidlist, "enumerate") as enumerate_hid:
            aliases = self.provider.legacy_key_aliases()
            self.assertEqual(aliases, {old: new})
            aliases.clear()
            self.assertEqual(self.provider.legacy_key_aliases(), {old: new})
            device.assert_not_called()
            enumerate_hid.assert_not_called()
        app = make_app({"names": {old: "My Vader"}, "hidden": {old: True}})
        app.history.record(old, 60, False, True, 1)
        with mock.patch.object(hb, "save_config"):
            app.migrate_device_keys(self.provider.legacy_key_aliases())
        self.assertEqual(app.cfg["names"], {new: "My Vader"})
        self.assertEqual(app.cfg["hidden"], {new: True})
        self.assertEqual(set(app.history.devices), {new})
        self.infos = []
        self.provider.poll()
        self.assertEqual(self.provider.legacy_key_aliases(), {})

    def test_diagnostics_are_copied_and_reset_between_polls(self):
        self.provider.poll()
        diag = self.provider.diagnostics()
        diag.append("foreign line")
        self.assertNotIn("foreign line", self.provider.diagnostics())
        self.infos = []
        self.assertEqual(self.provider.poll(), [])
        self.assertEqual(self.provider.diagnostics(), [])


class RegistrationTests(unittest.TestCase):
    def test_factory_and_all_locales_register_the_provider(self):
        from test_hide_rename import hb
        from halo.i18n import LANGUAGES

        providers = hb.make_providers()
        self.assertEqual(sum(p.name == "flydigi" for p in providers), 1)
        self.assertIn("flydigi", hb.PROVIDER_LABELS)
        for code, language in LANGUAGES.items():
            with self.subTest(language=code):
                self.assertTrue(language.catalog["provider.flydigi"])
