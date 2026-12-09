"""Darmoshark mice on the Telink `248a` family, read over the 2.4 GHz receiver (#616).

The receiver (`248a:ff30` 1K RF Dongle, `248a:ff31` RF-2K-Link) and the wired
bodies (`248a:ff10` N3, `248a:ff12` M3, `248a:ff18` M3S) expose the vendor
collection `0x008C:0x0001` with a single numbered feature report `0x51`. The
protocol is the one Darmoshark's own configuration tools speak ("dms"):

    send feature 0x51 with a command byte, then read feature 0x51 back until
    the reply echoes that command (until then it still holds the previous one)

- command `0x03` (bond) on a receiver lists its paired slots from byte 3, five
  bytes each: vendor id (LE), product id (LE), 1 = connected.
- command `0x06` (status) answers

      51 06 01 00 VV VV PP PP .. .. [10] [11] [12]
                                              |    |
                            [10] bits 0-2 link, |    +- 1 charging, 2 full
                            bit 3 mouse linked  +------ percentage

Sources: ayasaki-exs/darmoshark-battery `docs/PROTOCOL.md` (Telink section) and
qu1ncky/BatteryTray `src/providers/devices/mice_platforms.rs` (`dms_status`,
`darmoshark`), which in turn cite Barba2k2/darmoshark-m3-configurator and
swarlex/SwarlexBattery.

Read-only: the two commands are queries. Nothing is written to the mouse and no
setting is changed.
"""
from __future__ import annotations

import time
from typing import Dict, List, Optional

try:
    import hid  # type: ignore
except Exception:  # pragma: no cover
    hid = None

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

VID = 0x248A
RECEIVER_PIDS = {0xFF30, 0xFF31}
WIRED_PIDS = {0xFF10: "N3", 0xFF12: "M3", 0xFF18: "M3S"}
USAGE_PAGE = 0x008C
USAGE = 0x0001
REPORT = 0x51
CMD_BOND = 0x03
CMD_STATUS = 0x06
# Report 51 with its ID. The collection declares a much longer feature report
# (1001 bytes on Windows), which is not the length to ask for.
LENGTH = 21
READ_TIMEOUT_MS = 300
READ_ATTEMPTS = 15
READ_GAP_S = 0.03


def collections_of(infos: List[dict]) -> List[dict]:
    """Every `008C:0001` collection that can carry report 51, wired bodies first.

    A dongle can stay plugged in while the mouse is used on its cable, and the
    dongle's slot is then unlinked: every collection has to be tried, or the
    mouse on the cable is never read.
    """
    found = []
    for d in infos:
        if d.get("product_id") not in RECEIVER_PIDS and d.get("product_id") not in WIRED_PIDS:
            continue
        if (d.get("usage_page"), d.get("usage")) != (USAGE_PAGE, USAGE):
            continue
        declared = d.get("feature_report_byte_length")
        if isinstance(declared, int) and 0 < declared < LENGTH:
            continue                     # the collection cannot hold the report
        found.append(d)
    return sorted(found, key=lambda d: (0 if d.get("product_id") in WIRED_PIDS else 1,
                                        d.get("interface_number") or 99))


def is_receiver(d: dict) -> bool:
    return d.get("product_id") in RECEIVER_PIDS


def parse_slots(reply) -> List[tuple]:
    """(vendor, product, connected) from a bond reply, five bytes a slot from 3."""
    r = list(reply or [])
    out = []
    for i in range(3, len(r) - 4, 5):
        vendor = r[i] | (r[i + 1] << 8)
        product = r[i + 2] | (r[i + 3] << 8)
        if vendor or product:
            out.append((vendor, product, r[i + 4]))
    return out


def parse_status(reply) -> Optional[dict]:
    """The status fields, or None for any other report."""
    r = list(reply or [])
    if len(r) < 13 or r[0] != REPORT or r[1] != CMD_STATUS or r[2] != 0x01:
        return None
    return {
        "vendor": r[4] | (r[5] << 8),
        "product": r[6] | (r[7] << 8),
        "mode": r[10] & 0x07,
        "linked": bool(r[10] & 0x08),
        "level": r[11],
        "power": r[12],
    }


class DarmosharkTelinkProvider(Provider):
    name = "darmoshark_telink"

    def __init__(self):
        self._diag: List[str] = []

    def _ask(self, dev, size: int, command: int) -> Optional[list]:
        """Send one command and read until the reply echoes it."""
        if dev.send_feature_report(bytes([REPORT, command] + [0] * (LENGTH - 2))) < 0:
            self._diag.append(f"  command {command:02x}: feature write refused")
            return None
        for _ in range(READ_ATTEMPTS):
            time.sleep(READ_GAP_S)
            reply = dev.get_feature_report(REPORT, size)      # raises on a bad size
            r = list(reply or [])
            if r and r[0] == REPORT and len(r) > 1 and r[1] == command:
                self._diag.append(f"  command {command:02x}: {hexdump(r, 14)}")
                return r
        self._diag.append(f"  command {command:02x}: no echo")
        return None

    def _read(self, d: dict) -> Optional[DeviceStatus]:
        declared = d.get("feature_report_byte_length")
        sizes = [LENGTH]
        if isinstance(declared, int) and declared > LENGTH:
            sizes.append(declared)       # Windows sometimes insists on the declared size
        try:
            dev = hid.device()  # type: ignore[union-attr]
            dev.open_path(d["path"])
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return None
        try:
            for size in sizes:
                try:
                    reply = self._ask(dev, size, CMD_STATUS)
                except (OSError, ValueError) as e:
                    self._diag.append(f"  report {REPORT:02x} in {size} bytes: {e}")
                    continue
                parsed = parse_status(reply)
                if parsed is not None:
                    return self._status_of(parsed, is_receiver(d))
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _bonded(self, d: dict) -> bool:
        try:
            dev = hid.device()  # type: ignore[union-attr]
            dev.open_path(d["path"])
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return False
        try:
            reply = self._ask(dev, LENGTH, CMD_BOND)
        except (OSError, ValueError) as e:
            self._diag.append(f"  bond read: {e}")
            return False
        finally:
            try:
                dev.close()
            except Exception:
                pass
        if reply is None:
            return False
        slots = parse_slots(reply)
        self._diag.append("  slots: " + ", ".join(f"{v:04x}:{p:04x}={c}" for v, p, c in slots))
        return any(v == VID and p in WIRED_PIDS and c == 1 for v, p, c in slots)

    def _status_of(self, s: dict, receiver: bool) -> Optional[DeviceStatus]:
        model = WIRED_PIDS.get(s["product"])
        if model is None or s["vendor"] != VID:
            self._diag.append(f"  reply for {s['vendor']:04x}:{s['product']:04x}: not a known model")
            return None
        if s["level"] > 100 or s["power"] > 2:
            self._diag.append(f"  implausible level {s['level']} power {s['power']}")
            return None
        if receiver and not s["linked"]:
            self._diag.append(f"  {model}: linked bit clear, no current reading")
            return None
        charging = s["power"] == 1
        full = s["power"] == 2
        return DeviceStatus(
            key=f"darmoshark_telink:{s['product']:04x}",
            name=f"Darmoshark {model}",
            level=s["level"],
            charging=charging or full,
            full=full,
            online=True,
            source="darmoshark_telink",
            kind="mouse",
        )

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        if hid is None:
            return []
        try:
            infos = hidlist.enumerate(VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(darmoshark_telink): %s", e)
            return []
        found = collections_of(infos)
        if not found:
            return []
        readings: Dict[str, DeviceStatus] = {}
        for d in found:
            self._diag.append(f"[darmoshark] pid={d['product_id']:04x} "
                              f"iface={d.get('interface_number')} "
                              f"feat={d.get('feature_report_byte_length')}")
            if is_receiver(d) and not self._bonded(d):
                self._diag.append("  no mouse paired to this receiver")
                continue
            status = self._read(d)
            if status is None:
                continue
            if status.key in readings:
                self._diag.append(f"  {status.name}: already read on the other transport")
                continue
            readings[status.key] = status
        return list(readings.values())

    def diagnostics(self) -> List[str]:
        return list(self._diag)
