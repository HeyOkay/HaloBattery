"""ENDORFY Viro Wireless headset on its 2.4 GHz dongle `3738:0072`.

The dongle exposes the stock Airoha layout: a single vendor collection
`ff13:0001` with 62-byte input and output reports (report 06 out, report 07
in). A read-only RACE request asks for the battery:

    write  06 07 80 05 5A 03 00 D6 0C 00 ...
    read   07 <valid> 80 ... 05 5D 05 00 D6 0C 00 00 <percent> ...

Byte 1 of the report is how many bytes from byte 3 are valid, so only that
window is searched. Several notifications can sit in one report; the newest
matching battery frame wins. There is no charging flag in the reply.

Protocol source: BatteryHub 1.1.2 src/drivers/endorfy.cpp, which reads the
Viro with the same Airoha RACE query as the AKG N9, Audeze Maxwell and
Skullcandy dongles. No ENDORFY capture of this shape exists here, so the
reading is marked unverified until a reporter confirms it.
"""
from __future__ import annotations

import time
from typing import List, Optional

try:
    import hid
except ImportError:              # pragma: no cover
    hid = None

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

VID = 0x3738
PID = 0x0072
USAGE = (0xFF13, 0x0001)
REPORT_LEN = 62
REPORT_ID = 0x07
BATTERY_MARK = bytes([0x05, 0x5D, 0x05, 0x00, 0xD6, 0x0C, 0x00])
TIMEOUT_S = 0.6
KEY = "endorfy:viro"
NAME = "ENDORFY Viro Wireless"


def make_request() -> List[int]:
    request = [0x00] * REPORT_LEN
    request[:10] = [0x06, 0x07, 0x80, 0x05, 0x5A, 0x03, 0x00, 0xD6, 0x0C, 0x00]
    return request


def find_level(report) -> Optional[int]:
    """The newest valid battery level in a report 07 buffer, or None."""
    b = bytes(report or b"")
    if len(b) < 4 or b[0] != REPORT_ID:
        return None
    end = min(len(b), 3 + b[1])
    level = None
    for i in range(3, max(3, end - 8)):
        if b[i:i + 7] != BATTERY_MARK:
            continue
        if b[i + 8] <= 100:
            level = b[i + 8]
    return level


class EndorfyProvider(Provider):
    name = "endorfy"

    def __init__(self):
        self._diag: List[str] = []

    def _pick(self, infos: List[dict]) -> Optional[dict]:
        # The interface number is not pinned: BatteryHub matches the collection
        # by page, usage and 62-byte reports, which is what the stock Airoha
        # dongle exposes. The lengths are only checked when Windows reports them.
        for d in infos:
            if (d.get("product_id") == PID
                    and (d.get("usage_page"), d.get("usage")) == USAGE
                    and (d.get("input_report_byte_length") or REPORT_LEN) == REPORT_LEN
                    and (d.get("output_report_byte_length") or REPORT_LEN) == REPORT_LEN):
                return d
        return None

    def _query(self, path) -> Optional[int]:
        dev = hid.device()  # type: ignore[union-attr]
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return None
        try:
            try:
                dev.write(make_request())
            except (OSError, ValueError) as e:
                self._diag.append(f"  write: {e}")
                return None
            deadline = time.monotonic() + TIMEOUT_S
            read_error = False
            logged = None
            while time.monotonic() < deadline:
                time.sleep(0.015)
                try:
                    report = dev.get_input_report(REPORT_ID, REPORT_LEN)
                except (OSError, ValueError) as e:
                    # the reply may not be ready yet; keep asking until the deadline
                    if not read_error:
                        self._diag.append(f"  read: {e}")
                    read_error = True
                    continue
                if not report:
                    continue
                if bytes(report) != logged:  # one line per distinct report, not per read
                    logged = bytes(report)
                    self._diag.append(f"  report: {hexdump(report, 12)}")
                level = find_level(report)
                if level is not None:
                    return level
            self._diag.append("  no battery frame")
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        if hid is None:  # pragma: no cover - only when the package is missing
            return []
        try:
            infos = hidlist.enumerate(VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(endorfy): %s", e)
            return []
        d = self._pick(infos)
        if d is None:
            return []
        self._diag.append(f"[ENDORFY] pid={PID:04x} iface={d.get('interface_number')}")
        level = self._query(d["path"])
        if level is None:
            return []
        return [DeviceStatus(KEY, NAME, level, False, True, "endorfy",
                             kind="headset", charging_known=False)]

    def diagnostics(self) -> List[str]:
        return list(self._diag)
