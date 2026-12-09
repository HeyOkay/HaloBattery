"""PlayStation PULSE Explore and PULSE Elite on the PlayStation Link adapter `054c:0ecc`.

The adapter's vendor collection is usage `ff01:0020` on interface 3, with
64-byte feature reports. Read-only:

    82  link state; byte 1 is 1 while earbuds are connected
    A0  ASCII name of the connected device, from byte 1
    B0  device status; byte 55 holds the two levels as nibbles:
        low nibble = left, high nibble = right, each on a 0-15 scale

The reader publishes the lower earbud as the device level; both earbud levels
are in the diagnostics. PULSE Elite uses byte 3 of report 82 instead,
with a 0-15 level. Charging is unknown for both devices. Different device
names are not interpreted.

Elite protocol source: Jprnp/pslink-libusb app/PulseTray/WinUsbDevice.cs
(MIT; protocol reference only), confirmed with the Windows HID driver.

Protocol source: BatteryHub 1.1.1 src/drivers/playstation_link.cpp
(GPL-3.0-or-later; protocol reference only), from PlayStation Link app captures
and one PULSE Explore pair.
"""
from __future__ import annotations

from typing import List, Optional, Tuple

import hid

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

VID = 0x054C
PID = 0x0ECC
USAGE = (0xFF01, 0x0020)
REPORT_LEN = 64
LINK_ID = 0x82
NAME_ID = 0xA0
STATUS_ID = 0xB0
LEVELS_AT = 55
DEVICE_NAME = "PULSE Explore"
ELITE_NAME = "PULSE Elite"
ELITE_KEY = "pslink:0ecc:elite"
KEY = "pslink:0ecc"
NAME = "PULSE Explore"


def nibble_to_percent(n: int) -> int:
    return (n * 100 + 7) // 15


def parse_elite_level(report: bytes) -> Optional[int]:
    """Approximate percent from a connected Elite's 82 report."""
    if len(report) < 4 or report[0] != LINK_ID or report[1] != 1:
        return None
    raw_level = report[3]
    return nibble_to_percent(raw_level) if raw_level <= 15 else None


def _feature(report, report_id: int) -> bytes:
    b = bytes(report or b"")
    if b and b[0] == report_id:
        return b
    return bytes([report_id]) + b


def ascii_name(report) -> str:
    """The ASCII name from byte 1 up to the first non-printable byte."""
    b = _feature(report, NAME_ID)
    name = []
    for value in b[1:]:
        if not 0x20 <= value < 0x7F:
            break
        name.append(chr(value))
    return "".join(name)


def parse_levels(report) -> Optional[Tuple[int, int]]:
    """(left, right) percentages from a B0 status report, or None."""
    b = _feature(report, STATUS_ID)
    if len(b) <= LEVELS_AT or b[0] != STATUS_ID:
        return None
    levels = b[LEVELS_AT]
    return nibble_to_percent(levels & 0x0F), nibble_to_percent(levels >> 4)


class PsLinkProvider(Provider):
    name = "pslink"

    def __init__(self):
        self._diag: List[str] = []
        self._last_model = (KEY, NAME)

    def _pick(self, infos: List[dict]) -> Optional[dict]:
        for d in infos:
            if (d.get("product_id") == PID
                    and d.get("interface_number") == 3
                    and (d.get("usage_page"), d.get("usage")) == USAGE
                    and (d.get("feature_report_byte_length") or REPORT_LEN) >= REPORT_LEN):
                return d
        return None

    def _get(self, dev, report_id: int, *, normalize=True) -> Optional[bytes]:
        try:
            report = dev.get_feature_report(report_id, REPORT_LEN)
        except (OSError, ValueError) as e:
            self._diag.append(f"  feature {report_id:02x}: {e}")
            return None
        if not report:
            return None
        return _feature(report, report_id) if normalize else bytes(report)

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        try:
            infos = hidlist.enumerate(VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(pslink): %s", e)
            return []
        d = self._pick(infos)
        if d is None:
            return []
        self._diag.append(f"[PlayStation Link] pid={PID:04x} iface={d.get('interface_number')}")
        dev = hid.device()
        try:
            dev.open_path(d["path"])
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return []
        try:
            raw_link = self._get(dev, LINK_ID, normalize=False)
            link = _feature(raw_link, LINK_ID) if raw_link else None
            if link is None or len(link) < 2:
                self._diag.append("  no link-state report")
                return []
            if link[1] == 0:
                self._diag.append("  adapter present, headset disconnected")
                key, model = self._last_model
                return [DeviceStatus(key, model, None, False, False, "pslink",
                                     kind="headset", charging_known=False)]
            name = self._get(dev, NAME_ID)
            if name is None:
                return []
            model = ascii_name(name)
            self._diag.append(f"  name: {model!r}")
            if model == ELITE_NAME:
                self._last_model = (ELITE_KEY, ELITE_NAME)
                level = parse_elite_level(raw_link)
                if level is None:
                    self._diag.append("  no valid Elite battery level")
                    return []
                self._diag.append(f"  estimated {level}% ({raw_link[3]}/15)")
                return [DeviceStatus(ELITE_KEY, ELITE_NAME, level, source="pslink",
                                     kind="headset", charging_known=False)]
            if model != DEVICE_NAME:
                self._diag.append("  another PlayStation Link device; layout unknown")
                return []
            self._last_model = (KEY, NAME)
            status = self._get(dev, STATUS_ID)
            if status is None:
                return []
            levels = parse_levels(status)
            if levels is None:
                self._diag.append(f"  status: {hexdump(status, 8)}")
                return []
            left, right = levels
            self._diag.append(f"  left {left}%, right {right}% -> {min(left, right)}%")
            return [DeviceStatus(KEY, NAME, min(left, right), False, True, "pslink",
                                 kind="headset", charging_known=False)]
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def diagnostics(self) -> List[str]:
        return list(self._diag)
