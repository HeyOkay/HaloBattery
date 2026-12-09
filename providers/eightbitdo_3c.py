"""8BitDo Ultimate 3C+ on its 2.4 GHz dongle (2dc8:2069), #553.

The controller appears as an Xbox pad, so providers/xinput.py owns the icon; this
module only supplies the level. The dongle publishes nothing by itself, but it
passes one query on to the controller. 8BitDo Ultimate Software V2 sends it and
stores the answer's byte 21, which it never displays - hence its blank battery
field and why the read-only probe of the first test build found nothing:

    usage page 0xFFA0, usage 0x0001, output report 0x81, input report 0x02 (64 bytes)
    request   81 85 C0 00 00 ...                     zero-padded to 64 bytes
    answer    02 05 ...   [6] payload length, [8..9] CRC-16/MODBUS of the payload
              [18..19] the controller's own PID (the dongle forwards the query)
              [21] battery %, [22..23] firmware x100, [24] beta flag

The frame is from the reporter of #553, who read it out of Ultimate Software V2
1.38 (`HIDManage.readGamePadNewVersion` -> `Dinput.loadVersion2`, the 0x2069
case) and confirmed it on hardware: 98 % on the dongle against 98 % over
Bluetooth, then 89 % against 90 %. Their probe reply also matched the CRC. V2
retries up to five times, so the answer is accepted on report byte 1 = 0x04 or
0x05.

No charging flag: with the controller on a wall charger only the battery byte and
the CRC changed. The level is a plain percentage, so charging stays unknown and
no charging ring is drawn. Only the 0xFFA0 collection is opened; the pad's XInput
collection is never touched. The request is a query: nothing is written to the
controller's settings.

The idle dongle re-enumerates as `2dc8:207d`, so that PID needs no handling here.
"""
from __future__ import annotations

import time
from typing import List, Optional

try:
    import hid
except ImportError:              # pragma: no cover
    hid = None

from . import hidlist
from .base import hexdump, log
from .eightbitdo_ultimate2 import Reading

VID = 0x2DC8
PID = 0x2069
IDLE_PID = 0x207D
NAME = "8BitDo Ultimate 3C+"
PAGE, USAGE = 0xFFA0, 0x0001
REPORT_SIZE = 64

QUERY = bytes([0x81, 0x85, 0xC0])
ANSWER_IDS = (0x04, 0x05)              # V2 accepts both
ANSWER_MARK = 0xC0                     # byte 4 of the answer
LENGTH_BYTE = 6
CRC_LO, CRC_HI = 8, 9
PAD_PID_LO, PAD_PID_HI = 18, 19
LEVEL_BYTE = 21
FIRMWARE_LO, FIRMWARE_HI = 22, 23

# The fields read below run to byte 23 (pid 18-19, level 21, firmware 22-23), so the
# declared payload has to cover them and the read has to contain it: a CRC over fewer
# bytes would leave the level unverified (review on #683).
PAYLOAD_END = 24
MIN_PAYLOAD = PAYLOAD_END - PAD_PID_LO          # 6

ANSWER_TIMEOUT = 0.5
READ_TIMEOUT_MS = 50
DRAIN_READS = 16
DRAIN_TIMEOUT_MS = 2
MAX_FRAMES = 8


def frame(raw: bytes) -> bytes:
    return bytes(raw).ljust(REPORT_SIZE, b"\0")


def crc16_modbus(data: bytes) -> int:
    """CRC-16/MODBUS, as the V2 app computes it over the payload."""
    crc = 0xFFFF
    for byte in data:
        crc ^= byte
        for _ in range(8):
            crc = (crc >> 1) ^ 0xA001 if crc & 1 else crc >> 1
    return crc


def payload(answer) -> Optional[bytes]:
    """The CRC-checked payload, or None when the length cannot be trusted.

    The length must cover every field read downstream and the buffer must actually
    hold it; a short read is not a shorter payload.
    """
    d = list(answer or [])
    if len(d) <= LEVEL_BYTE:
        return None
    length = d[LENGTH_BYTE]
    if not MIN_PAYLOAD <= length <= REPORT_SIZE - PAD_PID_LO:
        return None
    if len(d) < PAD_PID_LO + length:
        return None                              # truncated: the CRC cannot cover it
    return bytes(d[PAD_PID_LO:PAD_PID_LO + length])


def parse_answer(data) -> Optional[Reading]:
    """The controller's plain percentage, CRC-checked; None for anything else."""
    d = list(data or [])
    if len(d) < PAYLOAD_END:              # the firmware fields are decoded too
        return None
    if d[0] != 0x02 or d[1] not in ANSWER_IDS or d[4] != ANSWER_MARK:
        return None
    body = payload(d)
    if body is None:
        return None
    stored = d[CRC_LO] | d[CRC_HI] << 8
    if stored != crc16_modbus(body):
        return None
    level = d[LEVEL_BYTE]
    if type(level) is not int or not 1 <= level <= 100:
        return None
    return Reading(NAME, level, charging=False, charging_known=False)


def pad_pid(data) -> Optional[int]:
    d = list(data or [])
    if len(d) <= PAD_PID_HI:
        return None
    return d[PAD_PID_LO] | d[PAD_PID_HI] << 8


def _drain(dev) -> None:
    for _ in range(DRAIN_READS):
        try:
            if not dev.read(REPORT_SIZE, DRAIN_TIMEOUT_MS):
                return
        except (OSError, ValueError):
            return


def read_connected(diag: List[str]) -> Optional[Reading]:
    """Ask the dongle about the controller once; None when nothing answers."""
    if hid is None:
        return None
    try:
        infos = hidlist.enumerate(VID)
    except Exception as e:  # pragma: no cover
        log.warning("hid.enumerate(8bitdo 3c): %s", e)
        return None
    candidates = [d for d in infos
                  if d.get("product_id") == PID
                  and ((d.get("usage_page") or 0), (d.get("usage") or 0)) == (PAGE, USAGE)]
    if not candidates:
        diag.append("    [8BitDo Ultimate 3C+] no 0xFFA0:0x0001 collection")
        return None
    for d in candidates:
        got = _query(d["path"], diag)
        if got is not None:
            return got
    return None


def _query(path, diag: List[str]) -> Optional[Reading]:
    dev = hid.device()  # type: ignore[union-attr]
    try:
        dev.open_path(path)
    except (OSError, IOError, ValueError) as e:
        diag.append(f"    [8BitDo Ultimate 3C+] open: {e}")
        return None
    try:
        _drain(dev)
        try:
            sent = dev.write(frame(QUERY))
        except (OSError, ValueError) as e:
            diag.append(f"    [8BitDo Ultimate 3C+] write failed: {e}")
            return None
        if sent is None or sent < 0:
            diag.append(f"    [8BitDo Ultimate 3C+] write refused ({sent})")
            return None
        deadline = time.time() + ANSWER_TIMEOUT
        frames = 0
        while frames < MAX_FRAMES:
            left = int((deadline - time.time()) * 1000)
            if left < 1:
                break
            try:
                data = dev.read(REPORT_SIZE, min(left, READ_TIMEOUT_MS))
            except (OSError, ValueError) as e:
                diag.append(f"    [8BitDo Ultimate 3C+] read failed: {e}")
                return None
            if not data:
                continue
            frames += 1
            got = parse_answer(data)
            if got is not None:
                firmware = data[FIRMWARE_LO] | data[FIRMWARE_HI] << 8
                diag.append(f"    [8BitDo Ultimate 3C+] answer: {hexdump(data, 32)}")
                diag.append(f"    [8BitDo Ultimate 3C+] controller pid {pad_pid(data):#06x}, "
                            f"firmware {firmware / 100:.2f} -> {got.level}%"
                            ", charging state not in the answer")
                return got
            diag.append(f"    [8BitDo Ultimate 3C+] other frame skipped: {hexdump(data, 12)}")
        diag.append(f"    [8BitDo Ultimate 3C+] no answer within {ANSWER_TIMEOUT:.2f} s "
                    "(controller off, or in Bluetooth mode)")
        return None
    finally:
        try:
            dev.close()
        except Exception:
            pass
