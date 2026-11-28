"""Razer Hammerhead V3 X HyperSpeed on its 2.4 GHz receiver (1532:0A64).

In a Synapse 4 `--logProtocol` capture on hardware (2026-11-25), only
`ff82:0001` (Col04) on interface 0 handled feature report 0x02.
The requests follow `getEarbudsConnectionStatus` and `getBatteryLevel` in Razer's middleware.
https://apps.razer.com/synapse/products/2660/mw/main.68a2d0ed664661d98c57.js
"""
from __future__ import annotations

import time

import hid


PID = 0x0A64
NAME = "Razer Hammerhead V3 X HyperSpeed"
REPORT_ID = 0x02
REPORT_SIZE = 64
CHECKSUM_INDEX = 62
LINK = (0x18, 0x9A)
BATTERY = (0x07, 0x80)
MAX_SENDS = 3  # same query, at most three sends, resent only on valid replies to other requests


def _checksum(frame: bytes | bytearray) -> int:
    # XOR of the bytes after report id, status and transaction id, up to the checksum.
    result = 0
    for value in frame[3:CHECKSUM_INDEX]:
        result ^= value
    return result


def _is_foreign_reply(reply: bytes, tid: int, command: tuple[int, int]) -> bool:
    # A valid success reply to another transaction or command; busy or damaged replies are not.
    return (len(reply) in (REPORT_SIZE, REPORT_SIZE + 1)
            and reply[:2] == bytes((REPORT_ID, 0x02))
            and reply[CHECKSUM_INDEX] == _checksum(reply)
            and (reply[2] != tid or reply[7:9] != bytes(command)))


def _query(dev, tid: int, command: tuple[int, int], args: bytes, reply_size: int) -> bytes | None:
    # 64-byte SET, then GET on the same report id; only the reply matching the request counts.
    request = bytearray(REPORT_SIZE)
    request[0] = REPORT_ID
    request[2] = tid
    request[6:9] = (len(args), *command)
    request[9:9 + len(args)] = args
    request[CHECKSUM_INDEX] = _checksum(request)
    header = bytes((REPORT_ID, 0x02, tid))
    command_header = bytes((reply_size, *command))
    for _ in range(MAX_SENDS):
        # Like the existing Razer path, resend only the identical captured read on contention.
        if dev.send_feature_report(bytes(request)) < REPORT_SIZE:
            return None
        foreign = False
        for _ in range(3):
            time.sleep(0.11)  # Synapse waited about 100 ms between SET and GET in the capture.
            reply = bytes(dev.get_feature_report(REPORT_ID, REPORT_SIZE + 1) or ())
            if (len(reply) in (REPORT_SIZE, REPORT_SIZE + 1)
                    and reply[:3] == header and reply[6:9] == command_header
                    and reply[CHECKSUM_INDEX] == _checksum(reply)):
                return reply[9:9 + reply_size]
            foreign = foreign or _is_foreign_reply(reply, tid, command)
        if not foreign:
            return None  # no, busy or malformed replies alone are not resent
    return None


def poll_level(ifaces: list[dict], diag: list[str]) -> int | None:
    # Open only the receiver collection that answered Synapse; query the link before the battery.
    path = next((d["path"] for d in ifaces if d.get("interface_number") == 0
                 and d.get("usage_page") == 0xFF82 and d.get("usage") == 1), None)
    if path is None:
        return None
    dev = hid.device()
    try:
        dev.open_path(path)
        link = _query(dev, 0x02, LINK, b"\x01", 3)
        if link is None or link[0] != 1 or link[1] not in (1, 2, 3):
            diag.append(f"  Hammerhead link: {'no reply' if link is None else link.hex(' ')}")
            return None
        levels = _query(dev, 0x03, BATTERY, b"", 2)
    except (OSError, ValueError) as exc:
        diag.append(f"  Hammerhead HID: {exc}")
        return None
    finally:
        dev.close()
    if levels is None:
        diag.append(f"  Hammerhead battery: no reply (link={link[1]:02x})")
        return None
    # Link bits 0/1 are left/right. 0xFF means that earbud's level is unavailable.
    active = [level for index, level in enumerate(levels)
              if link[1] & (1 << index) and level != 0xFF]
    if not active or max(active) > 100:
        diag.append(f"  Hammerhead battery: no valid level (link={link[1]:02x}, levels={levels.hex(' ')})")
        return None
    level = min(active)
    diag.append(f"  Hammerhead earbuds: link={link[1]:02x}, level={level}%")
    return level
