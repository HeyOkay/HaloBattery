"""Provider polls handle empty/odd descriptors and device-local failures safely.
One provider that raises costs the user every device of that provider for the
cycle (the poll loop logs it and moves on), so device-local errors degrade safely.
Logitech enumeration errors must propagate: they are global failures, not confirmed
absence, and PollingRuntime must retain its previous readings as stale (#653).

hid.enumerate and hid.device are replaced: no real HID device is touched. The list of
serial ports is replaced by an empty one too: the Sony INZONE provider reads its dongle
over a COM port, and with the real list a poll here wrote to the developer's own headset.

Run from the repository root:

    python -m unittest discover -s tests
"""
import os
import sys
import unittest
from unittest import mock

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))  # tests/ helpers

import _sandbox  # noqa: E402

# Standalone execution must have the same guards as full discovery.
_sandbox.install_guards()

from test_hide_rename import hb  # noqa: E402

# reads the Windows XInput DLL / Windows.Gaming.Input, not HID
NOT_HID = {"xinput"}


def odd_descriptors(vid=0, *args):
    base = {"vendor_id": vid, "product_id": 0, "path": b"", "usage_page": 0, "usage": 0,
            "product_string": None, "manufacturer_string": None, "serial_number": None,
            "interface_number": -1, "release_number": 0}
    return [dict(base), dict(base, product_id=0xFFFF, path=b"\\\\?\\hid#vid_ffff&pid_ffff#x",
                             product_string="", usage_page=0xFFFF, usage=0xFFFF, interface_number=255),
            dict(base, product_id=0x0001, product_string="\u96fb\U0001F3A7", serial_number="\ud800")]


def raising(*args, **kwargs):
    raise OSError("hidapi: enumerate failed")


class PollWithoutDevicesTests(unittest.TestCase):
    def check(self, enumerate_function, device_class):
        with mock.patch("hid.enumerate", enumerate_function), \
                mock.patch("providers.hidlist.enumerate", enumerate_function), \
                mock.patch("hid.device", device_class), \
                mock.patch("serial.tools.list_ports.comports", lambda *a, **k: []), \
                mock.patch("providers.dji.receiver_present", return_value=False), \
                mock.patch("providers.phone_link._read_snapshot", return_value=None), \
                mock.patch("providers.dji._Receiver.start",
                           side_effect=AssertionError("edge polling must not start a USB reader")) as start:
            # Construction is guarded too; a background retry must never escape this scope.
            providers = [p for p in hb.make_providers() if p.name not in NOT_HID]
            self.assertGreater(len(providers), 40)
            for provider in providers:
                with self.subTest(provider=provider.name):
                    if provider.name == "logitech" and enumerate_function is raising:
                        with self.assertRaisesRegex(OSError, "enumerate failed"):
                            provider.poll()
                        self.assertIn("enumeration failed", " ".join(provider.diagnostics()))
                        continue
                    result = provider.poll()
                    self.assertIsInstance(result, list)
                    self.assertEqual([], [r for r in result if r.level is not None and not 0 <= r.level <= 100])
                    self.assertIsInstance(provider.diagnostics(), list)
            start.assert_not_called()

    class Unopenable:
        """What hidapi does when another app holds the device: the object exists, opening fails."""

        def open_path(self, path):
            raise OSError("cannot open")

        open = open_path

        def close(self):
            pass

    def test_no_devices(self):
        self.check(lambda *a, **k: [], self.Unopenable)

    def test_enumerate_raises(self):
        self.check(raising, self.Unopenable)

    def test_odd_descriptors_that_cannot_be_opened(self):
        self.check(odd_descriptors, self.Unopenable)


if __name__ == "__main__":
    unittest.main()
