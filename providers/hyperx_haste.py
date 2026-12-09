"""HyperX Pulsefire Haste Wireless (original), 2.4 GHz receiver and USB cable.

This is **not** the Haste 2 protocol (see providers/hyperx_ngenuity.py). The
original mouse answers NGENUITY2's unnumbered 64-byte vendor reports on
`ff00:0001`, interface 2:

    write  00 51 <zeroes>                 report id 0, GET_BATTERY
    read   51 00 00 03 <percent> <state>  state 0 discharging, 1 charging,
                                          2 charged on the cable

Level 0 or 0xFF means "unavailable" (typical in wired mode when the gauge is
not ready) and is shown as an unknown level, not as 0 %. Only the read-only
GET_BATTERY opcode is sent.

Ids: `03F0:028E` is the 2.4 GHz receiver, `03F0:048E` the mouse on its cable;
both were hardware-tested by BatteryHub on 2026-11-19 (100 %, full on the
cable; 100 %, not charging over the receiver).

Source: BatteryHub 1.1.2 src/drivers/hyperx.cpp (`HasteOriginal`), from
OpenMouse-Project/mouse-protocol and open-pulsefire-haste; protocol notes in
docs/hyperx_pulsefire_haste.md. Unverified in Halo Battery.
"""
from __future__ import annotations

import time
from typing import List, Optional, Tuple

try:
    import hid
except ImportError:              # pragma: no cover
    hid = None

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

VID = 0x03F0
RECEIVER_PID = 0x028E
CABLE_PID = 0x048E
PIDS = (RECEIVER_PID, CABLE_PID)
IFACE = 2
PAGE, USAGE = 0xFF00, 0x0001
REPORT_LEN = 65                  # report id byte + 64-byte payload
QUERY = [0x00, 0x51]
TIMEOUT_S = 0.8
ASLEEP_KEEP = 300

KEY = "hyperx:haste"
NAMES = {RECEIVER_PID: "HyperX Pulsefire Haste Wireless",
         CABLE_PID: "HyperX Pulsefire Haste Wireless"}


def make_request() -> List[int]:
    return QUERY + [0x00] * (REPORT_LEN - len(QUERY))


def parse_reply(report) -> Optional[Tuple[Optional[int], bool]]:
    """Level (or None when unavailable) and charging state from a 0x51 reply."""
    r = list(report or [])
    if len(r) < 6 or r[0] != 0x51:
        return None
    level = r[4]
    charging = r[5] in (1, 2)
    if 1 <= level <= 100:
        return level, charging
    return None, charging


class HyperxHasteProvider(Provider):
    name = "hyperx_haste"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Optional[Tuple[int, bool]] = None

    def _picks(self, infos: List[dict]) -> List[dict]:
        """Every matching collection, the cable first: a receiver left plugged in may
        stop answering once the mouse is on its cable (review on #686)."""
        found = []
        for d in infos:
            if (d.get("product_id") in PIDS
                    and d.get("interface_number") == IFACE
                    and (d.get("usage_page"), d.get("usage")) == (PAGE, USAGE)):
                length = d.get("output_report_byte_length")
                if length and length < REPORT_LEN:     # 0 or missing: unknown, not short
                    continue
                found.append(d)
        found.sort(key=lambda d: d["product_id"] != CABLE_PID)
        return found

    def _query(self, path) -> Optional[Tuple[Optional[int], bool]]:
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
            while time.monotonic() < deadline:
                try:
                    report = dev.read(REPORT_LEN, 100)
                except (OSError, ValueError) as e:
                    self._diag.append(f"  read: {e}")
                    return None
                if not report:
                    continue
                got = parse_reply(report)
                if got is not None:
                    self._diag.append(f"  0x51 reply: {hexdump(report, 8)}")
                    return got
            self._diag.append("  no 0x51 reply")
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
            log.warning("hid.enumerate(hyperx_haste): %s", e)
            return []
        picks = self._picks(infos)
        if not picks:
            return []
        got = None
        pid = picks[0]["product_id"]
        for d in picks:                 # one key for both: the first transport that answers
            pid = d["product_id"]
            self._diag.append(f"[HyperX Haste] pid={pid:04x} "
                              f"iface={d.get('interface_number')} "
                              f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
            got = self._query(d["path"])
            if got is not None:
                break
        if got is None:
            if self._last is not None:
                return [DeviceStatus(KEY, NAMES[pid], self._last[0], self._last[1],
                                     False, self.name, kind="mouse")]
            return []
        level, charging = got
        if level is None:
            self._diag.append("  the gauge reports no percentage (wired mode?)")
            return [DeviceStatus(KEY, NAMES[pid], None, charging, True, self.name,
                                 kind="mouse", charging_known=True)]
        self._last = (level, charging)
        return [DeviceStatus(KEY, NAMES[pid], level, charging, True, self.name,
                             kind="mouse", charging_known=True)]

    def diagnostics(self) -> List[str]:
        return list(self._diag)
