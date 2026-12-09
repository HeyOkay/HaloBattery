"""Evision-family 2.4 GHz devices: Redragon, AJAZZ and Akko receivers.

Two exchanges share the `FF1C:0092` vendor collection, 64-byte reports:

* the **ATK/Evision "seq"** frame used by the ATK V75X driver and by Redragon's
  K1NG M999 and AJAZZ's AK992: report 04, a little-endian request id, command
  `1A`, then two zero bytes and the level/state:

      request  04 <seq lo> <seq hi> 1A [flag] 00 ...
      reply    04 <seq lo> <seq hi> 1A 02 00 00 00 <percent> <state>

  byte 4 is `02` on the M999 receiver and `00` on the AK992; state 0 is on
  battery, 1/2 charging.

* the **checksum** frame used by the Akko V9 Dash Pro / Dash V9 Ultra: the
  request id is replaced by a 16-bit sum of bytes 3..end, and the status request
  carries `03 00 00 55`:

      request  04 <sum lo> <sum hi> 1A 03 00 00 55 ...
      reply    04 ... 1A ... <percent> <state>

Only the read-only status request is sent. Sources: BatteryHub 1.1.2
`src/drivers/redragon_evision.cpp` (M999, USB capture of the vendor software),
`ajazz_ak992.cpp` and `akko.cpp` (checksum variant, verified by its author on
both receivers). The two Akko ids are untried here, as are the M999 and AK992.
"""
from __future__ import annotations

import time
from typing import Dict, List, Optional, Tuple

try:
    import hid
except ImportError:              # pragma: no cover
    hid = None

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

PAGE, USAGE = 0xFF1C, 0x0092
REPORT_ID = 0x04
CMD_STATUS = 0x1A
READ_MS = 100
TIMEOUT_S = 1.0
ASLEEP_KEEP = 300

# (vid, pid) -> model. variant "seq" echoes the request id; "sum" carries a checksum.
MODELS: Dict[Tuple[int, int], dict] = {
    (0x320F, 0x226F): {"name": "Redragon wireless mouse", "kind": "mouse",
                       "variant": "seq", "flag": 0x02, "length": 32, "iface": None,
                       "key": "evision:320f:226f"},
    (0x320F, 0x50C3): {"name": "AJAZZ AK992", "kind": "keyboard",
                       "variant": "seq", "flag": 0x00, "length": 64, "iface": 1,
                       "key": "evision:320f:50c3"},
    (0x38EE, 0x000C): {"name": "Akko V9 Dash Pro", "kind": "mouse",
                       "variant": "sum", "flag": 0x00, "length": 64, "iface": None,
                       "key": "akko:38ee:000c"},
    (0x38EE, 0x000F): {"name": "Akko Dash V9 Ultra", "kind": "mouse",
                       "variant": "sum", "flag": 0x00, "length": 64, "iface": None,
                       "key": "akko:38ee:000f"},
}


def seq_request(sequence: int, flag: int = 0x00, length: int = 64) -> List[int]:
    frame = [0x00] * length
    frame[0] = REPORT_ID
    frame[1] = sequence & 0xFF
    frame[2] = (sequence >> 8) & 0xFF
    frame[3] = CMD_STATUS
    frame[4] = flag
    return frame


def sum_request(length: int = 64) -> List[int]:
    """Akko's status ask: type 1A, payload 03 00 00 55, checksum in bytes 1-2."""
    frame = [0x00] * length
    frame[0] = REPORT_ID
    frame[3] = CMD_STATUS
    frame[4] = 0x03
    frame[7] = 0x55
    total = sum(frame[3:]) & 0xFFFF
    frame[1] = total & 0xFF
    frame[2] = (total >> 8) & 0xFF
    return frame


def parse_seq(report, sequence: int) -> Optional[Tuple[int, bool]]:
    r = list(report or [])
    if (len(r) < 10 or r[0] != REPORT_ID
            or r[1] != (sequence & 0xFF) or r[2] != ((sequence >> 8) & 0xFF)
            or r[3] != CMD_STATUS or r[5] or r[6]):
        return None
    if r[8] > 100 or r[9] > 2:
        return None
    return r[8], r[9] in (1, 2)


def parse_sum(report) -> Optional[Tuple[int, bool]]:
    r = list(report or [])
    if len(r) < 10 or r[0] != REPORT_ID or r[3] != CMD_STATUS:
        return None
    if r[8] > 100:
        return None
    return r[8], r[9] != 0


class EvisionProvider(Provider):
    name = "evision"

    def __init__(self):
        self._diag: List[str] = []
        self._sequence = 0
        self._last: Dict[str, Tuple[int, bool, float]] = {}

    def _pick(self, infos: List[dict], vid: int, pid: int, model: dict) -> Optional[dict]:
        for d in infos:
            if d.get("vendor_id") != vid or d.get("product_id") != pid:
                continue
            if (d.get("usage_page"), d.get("usage")) != (PAGE, USAGE):
                continue
            if model["iface"] is not None and d.get("interface_number") != model["iface"]:
                continue
            need = model["length"]
            if (d.get("input_report_byte_length") or need) < need:
                continue
            if (d.get("output_report_byte_length") or need) < need:
                continue
            return d
        return None

    def _read(self, path, model: dict) -> Optional[Tuple[int, bool]]:
        dev = hid.device()  # type: ignore[union-attr]
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return None
        try:
            if model["variant"] == "seq":
                self._sequence = self._sequence % 0xFFFF + 1
                sequence = self._sequence
                request = seq_request(sequence, model["flag"], model["length"])
                parse = lambda report: parse_seq(report, sequence)  # noqa: E731
            else:
                request = sum_request(model["length"])
                parse = parse_sum
            try:
                dev.write(request)
            except (OSError, ValueError) as e:
                self._diag.append(f"  write: {e}")
                return None
            deadline = time.monotonic() + TIMEOUT_S
            while time.monotonic() < deadline:
                try:
                    report = dev.read(model["length"], READ_MS)
                except (OSError, ValueError) as e:
                    self._diag.append(f"  read: {e}")
                    return None
                if not report:
                    continue
                got = parse(report)
                if got:
                    self._diag.append(f"  status: {hexdump(report, 10)} -> "
                                      f"{got[0]}%, charging={got[1]}")
                    return got
                self._diag.append(f"  unrelated report: {hexdump(report, 10)}")
            self._diag.append("  no status reply (asleep, off or busy)")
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
            infos = hidlist.enumerate(0x320F) + hidlist.enumerate(0x38EE)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(evision): %s", e)
            return []

        out: List[DeviceStatus] = []
        seen = set()
        for (vid, pid), model in MODELS.items():
            d = self._pick(infos, vid, pid, model)
            if d is None:
                continue
            seen.add(model["key"])
            self._diag.append(f"[Evision] vid={vid:04x} pid={pid:04x} "
                              f"'{model['name']}' iface={d.get('interface_number')} "
                              f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
            got = self._read(d["path"], model)
            if got is None:
                last = self._last.get(model["key"])
                if last and time.time() - last[2] < ASLEEP_KEEP:
                    out.append(DeviceStatus(model["key"], model["name"], last[0],
                                            last[1], False, "evision",
                                            kind=model["kind"], charging_known=True))
                continue
            level, charging = got
            self._last[model["key"]] = (level, charging, time.time())
            out.append(DeviceStatus(model["key"], model["name"], level, charging,
                                    True, "evision", kind=model["kind"],
                                    charging_known=True))
        for key in list(self._last):
            if key not in seen and time.time() - self._last[key][2] >= ASLEEP_KEEP:
                del self._last[key]
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
