"""Logitech G321 LIGHTSPEED headset over its 2.4 GHz receiver (046D:0B39).

This receiver does not expose the HID++ collections the main Logitech provider
talks to (FF00:0001/0002, FF43:0202). Interface 3 carries 000C:0001, FF00:0212 and
FF0B:0101; the battery lives on the vendor collection FF00:0212 (MI_03 & COL02,
numbered reports: a 67-byte feature report in, a 61-byte input report out).

    request   feature report  24 2B 00 ..   (zero-padded to the report length)
    reply     input report    27 2B 00 0B A1..A6 V1..V4 PP ..

A1..A6 is the peer (headset) address, V1..V4 the version and PP the battery
percent at index 14, 0-100. No reply within the timeout means the headset is
switched off or out of range: the receiver stays enumerated. The reply carries
no charging flag, so only the level is shown and the charging state is unknown.

Nothing is sent to the other vendor collection (FF0B:0101), and no setting is
changed: this is one feature report and one read.

Protocol from G321 Studio (`LightspeedConnection.cs`, MIT), which reads the same
collection; the request and the reply layout are also in the BatteryHub-family
Rust reader (`logitech_g321.rs`), tested on hardware there (on battery, charging
and headset off).
"""
from __future__ import annotations

import time
from typing import List, Optional

try:
    import hid
except ImportError:              # pragma: no cover
    hid = None

from . import hidlist
from .hidlist import report_length
from .base import DeviceStatus, Provider, log

VID = 0x046D
PID = 0x0B39
INTERFACE = 3
PAGE, USAGE = 0xFF00, 0x0212

REQUEST = bytes((0x24, 0x2B, 0x00))
FEATURE_LEN = 67                 # what this collection declares, report id included
REPLY_HEADER = bytes((0x27, 0x2B, 0x00, 0x0B))
PERCENT_AT = 14
READ_TIMEOUT_MS = 800
ASLEEP_KEEP = 300                # s, as in the other receiver providers

NAME = "Logitech G321 LIGHTSPEED"
KEY = f"logitech_g321:{PID:04x}"


def parse_reply(r) -> Optional[int]:
    """Battery percent from an input report, or None when it is not one."""
    if not r or len(r) <= PERCENT_AT:
        return None
    if bytes(r[:len(REPLY_HEADER)]) != REPLY_HEADER:
        return None
    level = r[PERCENT_AT]
    return level if 0 <= level <= 100 else None


ADDRESS = slice(4, 10)       # the headset's peer address in the reply (A1..A6)


def masked(report) -> str:
    """The reply's first 16 bytes for diagnostics, with the peer address masked:
    the level and framing need it no more than the parser does (PR #717 review)."""
    shown = [f"{b:02x}" for b in list(report)[:16]]
    for i in range(ADDRESS.start, min(ADDRESS.stop, len(shown))):
        shown[i] = "xx"
    return " ".join(shown)


def _too_short(d: dict) -> bool:
    """True only when Windows *reported* an input length too small for a reply.

    hidapi 0.15 on Windows often leaves the report lengths out of the enumeration
    (0 or absent), which is unknown, not zero - the same note the main Logitech
    reader carries. #654's first test build refused the G321's only collection
    because of this and produced no reading at all.
    """
    length = d.get("input_report_byte_length")
    return bool(length) and length <= PERCENT_AT


def candidates(infos: List[dict]) -> List[dict]:
    """The FF00:0212 collection on interface 3, with room for the reply."""
    return [d for d in infos
            if d.get("product_id") == PID
            and d.get("interface_number") == INTERFACE
            and (d.get("usage_page"), d.get("usage")) == (PAGE, USAGE)
            and not _too_short(d)]


class LogitechG321Provider(Provider):
    name = "logitech_g321"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Optional[tuple] = None      # (level, time)

    def _feature_len(self, d: dict) -> int:
        declared = report_length(d, "feature_report_byte_length")
        return declared if declared and declared >= len(REQUEST) else FEATURE_LEN

    def _read(self, d: dict) -> Optional[int]:
        if hid is None:          # pragma: no cover - guarded by poll()
            return None
        dev = hid.device()
        dev.open_path(d["path"])
        try:
            dev.set_nonblocking(True)
            length = self._feature_len(d)
            request = REQUEST + bytes(length - len(REQUEST))
            if dev.send_feature_report(request) < len(request):
                self._diag.append("  the receiver refused the feature report")
                return None
            end = time.time() + READ_TIMEOUT_MS / 1000
            while time.time() < end:
                # a read buffer, not a gate: unknown means the 64-byte default
                report = dev.read(max(64, report_length(d, "input_report_byte_length") or 64), 50)
                if not report:
                    continue
                level = parse_reply(report)
                if level is not None:
                    self._diag.append("  " + masked(report))
                    return level
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        if hid is None:
            return []
        try:
            infos = hidlist.enumerate(VID)
        except Exception as e:      # pragma: no cover
            log.warning("hid.enumerate(logitech_g321): %s", e)
            return []
        found = candidates(infos)
        if not found:
            seen = [d for d in infos if d.get("product_id") == PID]
            if seen:          # say why, instead of a silent empty poll
                self._diag.append(
                    f"[G321] pid={PID:04x} present but no ff00:0212 collection on "
                    f"interface {INTERFACE}: " + ", ".join(
                        f"if={d.get('interface_number')} "
                        f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x} "
                        f"in={d.get('input_report_byte_length')}"
                        for d in seen))
            return []
        self._diag.append(f"[G321] pid={PID:04x} ff00:0212 iface={INTERFACE}")
        for d in found:
            try:
                level = self._read(d)
            except (OSError, IOError, ValueError) as e:
                self._diag.append(f"  read error: {e}")
                continue
            if level is None:
                self._diag.append("  no reply (headset off or out of range)")
                continue
            self._last = (level, time.time())
            self._diag.append(f"  -> {level}%")
            return [DeviceStatus(KEY, NAME, level, False, True, self.name,
                                 kind="headset", charging_known=False)]
        kept, online = None, False
        if self._last is not None and time.time() - self._last[1] < ASLEEP_KEEP:
            kept = self._last[0]
        return [DeviceStatus(KEY, NAME, kept, False, online, self.name,
                             kind="headset", charging_known=False)]

    def diagnostics(self) -> List[str]:
        return list(self._diag)
