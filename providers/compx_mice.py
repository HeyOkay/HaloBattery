"""Sharkoon Skiller SGM50W and Zenith Pro on their Compx 2.4 GHz receivers.

Both use the shared 17-byte Compx power frame (`08 04`, checksum `0x55 - sum
of bytes 0..15`), but the two products answer on different transports:

* **Sharkoon `260D:1125`** (firmware updater is a Compx tool on this VID):
  the request goes as a *feature* report on `FF02:0002`; the mouse answers on
  the `FF01:0000` input collection, starting `09 04 00` with the percentage in
  byte 6 and the charging flag in byte 7, no reply checksum.
* **Zenith Pro `260D:1114` receiver / `260D:1143` cable**: the request is an
  output report on `FF02:0002` and the reply comes back on the same collection
  as `08 04 ...`, percentage byte 6, charging byte 7, millivolts bytes 8-9, and
  the whole 17-byte frame summing to `0x55`.

Both are read-only: only the power query is sent. Sources: BatteryHub 1.1.2
`src/drivers/dareu.cpp` (the EM901X loop also covers `1125`, named there as the
Sharkoon) and `src/drivers/zenith.cpp` (observed on hardware, sent by Zenith's
"Segment" software). The Sharkoon is untested in BatteryHub; the Zenith level
was tested, its charging flag not.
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
from .compx import make_request, parse_power

VID = 0x260D
SHARKOON_PID = 0x1125
ZENITH_RECEIVER_PID = 0x1114
ZENITH_CABLE_PID = 0x1143

IFACE = 1
CMD_PAGE, CMD_USAGE = 0xFF02, 0x0002
REP_PAGE, REP_USAGE = 0xFF01, 0x0000
REPORT_LEN = 17
TIMEOUT_S = 1.0
ASLEEP_KEEP = 300

MODELS = {
    SHARKOON_PID: ("Sharkoon Skiller SGM50W", "compx:1125", "feature"),
    ZENITH_CABLE_PID: ("Zenith Pro", "compx:zenith", "output"),
    ZENITH_RECEIVER_PID: ("Zenith Pro", "compx:zenith", "output"),
}
# cable first: while both are present the cable is the one that charges
ORDER = (ZENITH_CABLE_PID, SHARKOON_PID, ZENITH_RECEIVER_PID)


def parse_reply_09(report) -> Optional[Tuple[int, bool]]:
    """The Sharkoon reply: 09 04 00, percentage in byte 6, charging in byte 7."""
    r = list(report or [])
    if len(r) < REPORT_LEN or r[0] != 0x09 or r[1] != 0x04 or r[2] != 0x00:
        return None
    if r[6] > 100:
        return None
    return r[6], r[7] != 0


class CompxMiceProvider(Provider):
    name = "compx"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Dict[str, Tuple[int, bool, float]] = {}

    def _collections(self, infos: List[dict], pid: int, variant: str):
        """The one feature/input pair (Sharkoon) or one in-out collection (Zenith)."""
        mine = [d for d in infos if d.get("product_id") == pid
                and d.get("interface_number") == IFACE]
        if variant == "feature":
            cmd = [d for d in mine
                   if (d.get("usage_page"), d.get("usage")) == (CMD_PAGE, CMD_USAGE)
                   and (d.get("feature_report_byte_length") or REPORT_LEN) >= REPORT_LEN]
            rep = [d for d in mine
                   if (d.get("usage_page"), d.get("usage")) == (REP_PAGE, REP_USAGE)
                   and (d.get("input_report_byte_length") or REPORT_LEN) >= REPORT_LEN]
            if len(cmd) != 1 or len(rep) != 1:
                return None
            return cmd[0], rep[0]
        cmd = [d for d in mine
               if (d.get("usage_page"), d.get("usage")) == (CMD_PAGE, CMD_USAGE)
               and (d.get("input_report_byte_length") or REPORT_LEN) >= REPORT_LEN
               and (d.get("output_report_byte_length") or REPORT_LEN) >= REPORT_LEN]
        if len(cmd) != 1:
            return None
        return cmd[0], cmd[0]

    def _read_feature(self, cmd_path, rep_path) -> Optional[Tuple[int, bool]]:
        cmd = hid.device()  # type: ignore[union-attr]
        rep = hid.device()  # type: ignore[union-attr]
        try:
            cmd.open_path(cmd_path)
            rep.open_path(rep_path)
            cmd.send_feature_report(make_request())
            end = time.monotonic() + TIMEOUT_S
            while time.monotonic() < end:
                r = rep.read(REPORT_LEN, 100)
                if not r:
                    continue
                got = parse_reply_09(r)
                if got is not None:
                    self._diag.append(f"  09 reply: {hexdump(r, 10)}")
                    return got
            self._diag.append("  no 09 04 reply")
            return None
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"  feature read: {e}")
            return None
        finally:
            for dev in (cmd, rep):
                try:
                    dev.close()
                except Exception:
                    pass

    def _read_output(self, path) -> Optional[Tuple[int, bool]]:
        dev = hid.device()  # type: ignore[union-attr]
        try:
            dev.open_path(path)
            dev.write(make_request())
            end = time.monotonic() + TIMEOUT_S
            while time.monotonic() < end:
                r = dev.read(REPORT_LEN, 100)
                if not r:
                    continue
                got = parse_power(r)
                if got is not None:
                    self._diag.append(f"  08 reply: {hexdump(r, 10)}")
                    return got
            self._diag.append("  no 08 04 reply with a 0x55 sum")
            return None
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"  output read: {e}")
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
            log.warning("hid.enumerate(compx_mice): %s", e)
            return []

        out: List[DeviceStatus] = []
        done = set()
        for pid in ORDER:
            name, key, variant = MODELS[pid]
            if key in done:
                continue
            pair = self._collections(infos, pid, variant)
            if pair is None:
                continue
            cmd, rep = pair
            self._diag.append(f"[Compx] pid={pid:04x} '{name}' "
                              f"iface={cmd.get('interface_number')} "
                              f"{cmd.get('usage_page', 0):04x}:{cmd.get('usage', 0):04x}")
            if variant == "feature":
                got = self._read_feature(cmd["path"], rep["path"])
            else:
                got = self._read_output(cmd["path"])
            if got is None:
                last = self._last.get(key)
                if last and time.time() - last[2] < ASLEEP_KEEP:
                    out.append(DeviceStatus(key, name, last[0], last[1], False,
                                            "compx", kind="mouse"))
                continue
            level, charging = got
            self._last[key] = (level, charging, time.time())
            done.add(key)
            out.append(DeviceStatus(key, name, level, charging, True, "compx",
                                    kind="mouse"))
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
