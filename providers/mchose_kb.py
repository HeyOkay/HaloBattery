"""MCHOSE K87, G98 Pro and G75 Pro keyboards on their 2.4 GHz receivers.

K87 is 41E4:2001; the G98 Pro reports 41E4:2004 but exposes the same
ff02:0002 command collection and the same getBattery exchange, so it is
read with the identical query. Confirmed on the reporter's hardware in #378:
94 % on battery, 50 % with the charging ring on the cable.

Protocol taken from MCHOSE's own web driver (M HUB):
https://www.mchose.com.cn/assets/main-DQZs6ZzX.js
SHA-256: 61588300659c7802018831d78a98af1dfd7967d70a8d286bfbd3e4d424173227
The getBattery command table specifies 19 bytes: ``13 4a 01`` + 16 zero bytes.
The wireless readCommand appends crcHandler16(command), which is the sum of
those bytes (0x5e), and genCommandHandler removes the report ID before
sendReport(reportId, payload). HIDAPI includes that ID: the complete output
report is 20 bytes, ending in 0x5e. No device/configuration write is added.

On the captured K87 receiver (41E4:2001, interface 1, FF02:0002, 20-byte
input/output), the full battery reply is:

    13 4A 01 00 02 64 01 00 00 ... 00 C5
                     ^^  ^^           ^^ sum(bytes 0..18) & 0xFF

The level is byte 5 (0x64 = 100%); byte 6 keeps the existing high-nibble charging
semantics. K87 low flag 0x01 while full does not mean charging.
The 8-byte feature report on the same interface (usage page 0xFF04, report id 6) is a second
status channel; it reports the same 100 in its own layout, but the output channel above is
the one the vendor driver reads the level from.

Only the 0xFF02 collection is written to, and only for the vendor/product pairs below.

MCHOSE G75 Pro on the Compx receiver (``3554:FA09``)
---------------------------------------------------
The G75 Pro ships with a Compx receiver that lists the same interface-1 FF02:0002 collection
with 20-byte reports. It answers the same getBattery frame. Measured on hardware (G75 Pro on
the receiver, keyboard on battery):

    -> 13 4A 01 00 .. 00 5E
    <- 13 4A 01 00 02 2F 01 00 .. 00 90       0x2F = 47 %, checksum matches

The 0x4A command and its level byte on this receiver were first published by
baigegege/halobattery-mchose-zh (``providers/compx.py``, measured on a G75 3.0).

The receiver id is shared with AULA / LEOBOG keyboards that providers/pulsar.py reads with the
Compx report-8 frame, so a silent FA09 receiver gets no placeholder icon here: an AULA owner
never sees a ghost icon. The same id answered 47 % on a G75 Pro and, in #636, on an AULA F99 Pro,
and the frame carries no model byte, so the icon is named after the receiver ("Compx 2.4 GHz
keyboard") rather than after one of the keyboards that ship with it. A keyboard that was read
before keeps its greyed level.
The frame is only sent when Windows reports a 20-byte output report on that collection (the
G75 Pro's); the AULA / LEOBOG collection takes the 17-byte Compx frame, and an unknown length
is not written to, so those keyboards are never sent this MCHOSE command.
"""
from __future__ import annotations

import time
from typing import List, Optional, Tuple

import hid

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log
from .compx import output_length

VENDOR = 0x41E4
# (vendor id, product id) -> tray name
PRODUCTS = {(VENDOR, 0x2001): "MCHOSE K87",
            (VENDOR, 0x2004): "MCHOSE G98 Pro",
            (0x3554, 0xFA09): "Compx 2.4 GHz keyboard"}
# receivers that get a "no reading yet" icon while the keyboard is silent; the shared Compx
# receiver does not (see the module docstring)
PLACEHOLDER = {(VENDOR, 0x2001), (VENDOR, 0x2004)}
# shared receivers written to only when Windows reports the 20-byte output report: the
# AULA / LEOBOG FA09 collection takes the 17-byte Compx frame (providers/pulsar.py)
SHARED = {(0x3554, 0xFA09)}
VENDORS = sorted({vid for vid, _ in PRODUCTS})
USAGE_PAGE = 0xFF02
USAGE = 0x0002
INTERFACE = 1
REPORT_SIZE = 20

REPORT_ID = 0x13
CMD = 0x4A
# Exact manufacturer getBattery frame, including its additive checksum.
_REQUEST_BODY = bytes([REPORT_ID, CMD, 0x01] + [0] * 16)
REQUEST = _REQUEST_BODY + bytes([sum(_REQUEST_BODY) & 0xFF])

ATTEMPTS = 3
ATTEMPT_GAP = 0.15
READ_TIMEOUT_MS = 100

ASLEEP_KEEP = 300


def parse_reply(resp) -> Optional[Tuple[int, int]]:
    """(level, flags) from the getBattery answer, or None.

    ``flags`` is the byte after the level: the vendor schema splits it into
    ``fullStatus`` (low nibble) and ``chargeStatus`` (high nibble). Measured on
    the K87, a full keyboard that is **not** on the cable answers ``0x01``; the
    G98 Pro on its cable answers ``0x10``. The high nibble is therefore the
    charging state, not a "charging right now" reading of the low nibble.
    """
    if not isinstance(resp, (bytes, bytearray, list, tuple)):
        return None
    try:
        r = bytes(resp)
    except (TypeError, ValueError):
        return None
    if (len(r) != REPORT_SIZE or r[:4] != bytes([REPORT_ID, CMD, 1, 0])
            or r[-1] != (sum(r[:-1]) & 0xFF)):
        return None
    level = r[5]
    if level > 100:
        return None
    return level, r[6]


def parse_charging(flags: int) -> Optional[bool]:
    """True when the high nibble says charging, False on battery, None if unknown."""
    state = (flags >> 4) & 0x0F
    if state in (0, 1):
        return bool(state)
    return None


class MchoseKbProvider(Provider):
    name = "mchose_kb"

    def __init__(self):
        self._diag: List[str] = []
        self._last = {}
        self._name = "MCHOSE K87"

    def _read(self, path: bytes) -> Optional[Tuple[int, int]]:
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"    open: {e}")
            return None
        try:
            try:
                dev.set_nonblocking(True)
            except Exception:
                pass
            for attempt in range(ATTEMPTS):
                try:
                    sent = dev.write(REQUEST)
                    if type(sent) is not int or sent != REPORT_SIZE:
                        self._diag.append(f"    write refused/short ({sent})")
                        return None
                except (OSError, ValueError) as e:
                    self._diag.append(f"    write: {e}")
                    return None
                deadline = time.time() + ATTEMPT_GAP
                while time.time() < deadline:
                    try:
                        resp = dev.read(20, timeout_ms=READ_TIMEOUT_MS)
                    except (OSError, ValueError):
                        break
                    if not resp:
                        continue
                    got = parse_reply(resp)
                    if got:
                        self._diag.append(f"    answer (attempt {attempt + 1}): {hexdump(resp, 8)}")
                        return got
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    @staticmethod
    def _key(vid: int, pid: int) -> str:
        # MCHOSE's own ids keep their original keys, so saved settings and history stay attached
        return f"mchose_kb:{pid:04x}" if vid == VENDOR else f"mchose_kb:{vid:04x}{pid:04x}"

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        infos = []
        for vendor in VENDORS:
            try:
                infos.extend(hidlist.enumerate(vendor))
            except Exception as e:  # pragma: no cover
                log.warning("hid.enumerate(mchose_kb %04x): %s", vendor, e)

        out: List[DeviceStatus] = []
        seen = set()
        for d in infos:
            ident = (d.get("vendor_id"), d.get("product_id"))
            if ident not in PRODUCTS:
                continue
            if ((d.get("usage_page"), d.get("usage")) != (USAGE_PAGE, USAGE)
                    or d.get("interface_number") != INTERFACE):
                continue
            pid = ident[1]
            key = self._key(*ident)
            if key in seen:
                continue
            if ident in SHARED and output_length(d["path"]) != REPORT_SIZE:
                self._diag.append(f"[MCHOSE-KB] {ident[0]:04x}:{pid:04x} output="
                                  f"{output_length(d['path'])} is not the {REPORT_SIZE}-byte "
                                  "report; not an MCHOSE receiver, nothing sent")
                continue
            product = (d.get("product_string") or "").strip()
            name = PRODUCTS[ident] if PRODUCTS[ident] else product
            self._diag.append(f"[MCHOSE-KB] pid={pid:04x} product='{product}' "
                              f"iface={d.get('interface_number')} usage={USAGE_PAGE:04x}")
            got = self._read(d["path"])
            if not got:
                self._diag.append("    no answer (keyboard asleep?)")
                continue
            level, flags = got
            charging = parse_charging(flags)
            seen.add(key)
            self._last[key] = (level, name, time.time())
            state = (" charging" if charging else " on battery"
                     if charging is not None else " charging unknown")
            self._diag.append(f"  -> {key}: {level}% (flags 0x{flags:02x}){state}")
            out.append(DeviceStatus(key, name, level, bool(charging), True,
                                    "mchose_kb", kind="keyboard", wake_on_input=True,
                                    charging_known=charging is not None))

        if not seen:
            # only the models actually present; do not invent a K87 when a
            # different MCHOSE keyboard is the one that went quiet
            present = sorted({(d.get("vendor_id"), d.get("product_id")) for d in infos
                              if (d.get("vendor_id"), d.get("product_id")) in PRODUCTS})
            for ident in present:
                key = self._key(*ident)
                last = self._last.get(key)
                if last:
                    out.append(DeviceStatus(key, last[1], last[0], False, False,
                                            "mchose_kb", kind="keyboard", wake_on_input=True))
                elif ident in PLACEHOLDER:
                    out.append(DeviceStatus(key, PRODUCTS[ident], None, False, False,
                                            "mchose_kb", kind="keyboard", wake_on_input=True))
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
