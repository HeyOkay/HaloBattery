"""Logitech wireless mice, keyboards and headsets over HID++ 2.0. Works alongside G HUB.

HID++ is Logitech's own protocol. Logitech documents it and Solaar implements it.

Where the app finds a device:
  * Receivers (Lightspeed, Unifying, Bolt, Nano): the vendor collections ff00:0001
    ("short" reports, 7 bytes) and ff00:0002 ("long" reports, 20 bytes). The devices
    paired to the receiver are in slots 1..6.
  * A mouse or keyboard on its USB cable: the same two collections, slot 0xFF.
  * Headsets: only a long collection, slot 0xFF. It is ff43:0202 for most models;
    the G535 puts it on its consumer collection 000c:0001 (HeadsetControl).

How the app talks to a device:
  * request:  11 <slot> <feature index> <function << 4 | swid> <params...>
  * the root feature (index 0): function 0 finds the index of a feature,
    function 1 is a "ping" (is a device in this slot?)
  * error reply:  10 <slot> 8f <feature index> <function|swid> <error code> ...
                  11 <slot> ff <feature index> <function|swid> <error code> ...
    error code 0x08: the slot is empty
    error code 0x09 / 0x04: a device is paired, but it is off or out of range
    error code 0x01: the device speaks the older HID++ 1.0 (read through registers, below)
  * a paired device that is asleep does not answer at all

Features the app reads (the first battery feature that the device has):
  * 0x1004 unified battery, fn 1: <percent> <level flags> <status> ...
  * 0x1000 battery status,  fn 0: <percent> <next level> <status>
      status for both: 0 discharging, 1 charging, 2 almost full, 3 full,
      4 slow charging (Solaar's BatteryStatus)
  * 0x1001 battery voltage, fn 0: <mV hi> <mV lo> <flags>, flags bit 7 = charging
  * 0x1F20 ADC measurement (headsets), fn 0: <mV hi> <mV lo> <flags>,
      flags bit 0 = headset connected, bit 1 = charging. An error reply means the
      headset is connected but inactive.
  * 0x0005 device name (fn 0 length, fn 1 characters, fn 2 device type)
  * 0x0003 device information, fn 0: <entities> <unit id: 4 bytes> ...

Devices without a feature table are read through the old HID++ 1.0 registers
instead, with a short report 10 <slot> 81 <register>:
  * 0x0D charge:  <percent> .. <status: 30 discharging, 50 recharging, 90 full>
  * 0x07 status:  <level 7 full / 5 good / 3 low / 1 critical> <charging byte>
    (the byte's 0x21 flag = recharging, the 0x22 flag = full on the charger)
Registers are only ever read, and only when no 2.0 feature answered.
"""
from __future__ import annotations

import time
from contextlib import nullcontext
from dataclasses import replace
from typing import Dict, List, Optional, Set, Tuple

import hid

from . import hidlist
from .base import DeviceStatus, Provider, hexdump

LOGITECH_VID = 0x046D
# our "software id" marks the replies to our own requests. It changes with each
# request (0x0A..0x0F), so a late reply to an earlier request never matches.
SWIDS = (0x0A, 0x0B, 0x0C, 0x0D, 0x0E, 0x0F)
TIMEOUT = 0.6
PING_TIMEOUT = 2.0       # a dozing radio takes up to ~0.5 s to answer the first request
ASLEEP_KEEP = 300        # how long a silent device keeps its (greyed-out) icon, s

F_ROOT, F_INFO, F_NAME = 0x0000, 0x0003, 0x0005
F_UNIFIED, F_STATUS, F_VOLTAGE, F_ADC = 0x1004, 0x1000, 0x1001, 0x1F20
BATTERY_FEATURES = (F_UNIFIED, F_STATUS, F_VOLTAGE, F_ADC)

# HID++ 1.0 battery registers, for devices without a feature table (Solaar's
# hidpp10): read with a short report, tried in this order when nothing else
# answered. Never written.
REG_BATTERY_CHARGE, REG_BATTERY_STATUS = 0x0D, 0x07
# register 0x07's level byte -> (approximate percent, word); Solaar's table
STATUS_LEVELS = {7: (90, "full"), 5: (50, "good"), 3: (20, "low"), 1: (5, "critical")}

# HID++ error codes (Solaar: lib/logitech_receiver/hidpp10_constants.py, class ErrorCode)
ERR_OLD_PROTOCOL = 0x01      # "invalid sub id": a HID++ 1.0 device answered
ERR_CONNECT_FAIL = 0x04
ERR_EMPTY_SLOT = 0x08        # "unknown device"
ERR_UNREACHABLE = 0x09       # "resource error": paired, but switched off

# receiver product ids, from Solaar (base_usb.py): Bolt, Unifying, Nano, Lightspeed.
# A product string with "receiver" in it also counts, for receivers not in this list.
RECEIVERS = {
    0xC548,                                                  # Bolt
    0xC52B, 0xC532,                                          # Unifying
    0xC52F, 0xC518, 0xC51A, 0xC51B, 0xC521, 0xC525, 0xC526,  # Nano
    0xC52E, 0xC531, 0xC534, 0xC535, 0xC537,
    0xC539, 0xC53A, 0xC53D, 0xC53F, 0xC541, 0xC545, 0xC547,  # Lightspeed
    0xC54D,
    0xC54F,  # PRO X3 SUPERSTRIKE LIGHTSPEED receiver
}

# HID++ 1.0 devices whose receiver product id identifies the model. The MX
# Revolution's receiver (0xC525) reports only as "USB Receiver" and the paired
# device has no feature table to read a name from, so without this table the
# icon appears as the generic "Logitech device" (#449).
HIDPP10_MODELS = {
    0xC525: ("Logitech MX Revolution", "mouse"),
}

# Additional HID++ collections from the recovered PRO X3 support patch:
# https://github.com/AprilNEA/OpenLogi/pull/2191 (C54F, FF43:0302)
# Recovered patch and C54D scope review: https://github.com/HeyOkay/HaloBattery/pull/465
# Reuse existing read-only HID++ queries; restrict collection fallback to these IDs.
PRO_X3_HIDPP_IDS = {0xC54F, 0xC0A9}

# headsets with HID++ battery (feature 0x1F20), from HeadsetControl's device list.
# The value is the name to show when the headset does not report one.
HEADSETS = {
    0x0A66: "Logitech G533",
    0x0AC4: "Logitech G535",
    0x0A5C: "Logitech G633",
    0x0A89: "Logitech G635",
    0x0A5B: "Logitech G933",
    0x0A87: "Logitech G935",
    0x0AB5: "Logitech G733",
    0x0AFE: "Logitech G733",
    0x0B1F: "Logitech G733",
    0x0AA7: "Logitech G PRO",
    0x0AAA: "Logitech G PRO X",
    0x0ABA: "Logitech G PRO X",
    0x0AFB: "Logitech G PRO X 2",
    0x0AFC: "Logitech G PRO X 2",
}
# headsets whose long collection is not ff43:0202 (usage page, usage)
HEADSET_COLLECTION = {0x0AC4: (0x000C, 0x0001)}

# A headset whose long collection carries the old HID++ 1.0 registers instead of a
# feature table: the charge register, read with sub-id 0x05 on the long report, and
# answered with a battery voltage and a state byte (HeadsetControl, G533/G535 and
# logitech_g535.hpp). Only the pids in HEADSET_COLLECTION are read this way.
HEADSET_CHARGE_REG = 0x0D
HEADSET_REG_SUBID = 0x05
HEADSET_CHARGING = 0x03

# HeadsetControl's G535 calibration: (mV, percent), their measurements on this model.
HEADSET_CURVE = ((4175, 100), (3817, 50), (3766, 30), (3730, 20), (3664, 5), (3310, 0))

# 0x0005 device type -> DeviceStatus.kind
KINDS = {0: "keyboard", 2: "keyboard", 3: "mouse", 4: "mouse", 5: "mouse"}

# Li-ion discharge curve used by Solaar, mV -> %
VOLTAGE_CURVE = ((4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50),
                 (3778, 40), (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0))

# no single Li-ion cell reads above this; 0xFFFF is filler, not "100 % and charging"
MAX_BATTERY_MV = 5000

# battery status values that mean "on the charger" (0x1004 and 0x1000)
ON_CHARGER = (1, 2, 3, 4)

# 0x1004 without a percentage: the level flags give an approximate level (Solaar)
APPROX_LEVELS = {8: (90, "full"), 4: (50, "good"), 2: (20, "low"), 1: (5, "critical")}


def voltage_to_percent(mv: int) -> int:
    if mv >= VOLTAGE_CURVE[0][0]:
        return 100
    for (hi_mv, hi_p), (lo_mv, lo_p) in zip(VOLTAGE_CURVE, VOLTAGE_CURVE[1:]):
        if mv >= lo_mv:
            return round(lo_p + (mv - lo_mv) * (hi_p - lo_p) / (hi_mv - lo_mv))
    return 0


def headset_voltage_to_percent(mv: int) -> int:
    """Percent from a headset battery voltage, on HEADSET_CURVE (G535)."""
    if mv >= HEADSET_CURVE[0][0]:
        return 100
    for (hi_mv, hi_p), (lo_mv, lo_p) in zip(HEADSET_CURVE, HEADSET_CURVE[1:]):
        if mv >= lo_mv:
            return round(lo_p + (mv - lo_mv) * (hi_p - lo_p) / (hi_mv - lo_mv))
    return 0


def parse_headset_voltage(r) -> Tuple[Optional[int], bool]:
    """(level, charging) from the reply to a headset charge-register read.

    The reply carries the battery voltage big-endian at bytes 4-5 and the state at
    byte 6: 0x01 discharging, 0x03 charging (HeadsetControl). A voltage outside a
    single Li-ion cell is no reading, not a percentage.
    """
    if r is None or len(r) < 7:
        return None, False
    mv = (r[4] << 8) | r[5]
    if not 2500 <= mv <= MAX_BATTERY_MV:
        return None, False
    return headset_voltage_to_percent(mv), r[6] == HEADSET_CHARGING


def charge_complete(feature: int, p) -> bool:
    """True when a voltage-only reply says the charger finished (Solaar's ChargeStatus
    FULL: flags bit 7 charging, low bits 1). Only 0x1001 carries it."""
    return (feature == F_VOLTAGE and p is not None and len(p) >= 3
            and bool(p[2] & 0x80) and (p[2] & 0x03) == 1)


def parse_battery(feature: int, p) -> Tuple[Optional[int], bool, str]:
    """(level, on the charger, approximate text) from the params of a battery reply.
    A full battery that is still on the charger counts as charging.
    Level None: no valid reading (for 0x1F20 also: the headset is off).
    The text is set only when the device gives an approximate level, not a percentage."""
    if p is None or len(p) < 3:
        return None, False, ""
    if feature == F_UNIFIED:
        charging = p[2] in ON_CHARGER
        if 0 < p[0] <= 100:
            return p[0], charging, ""
        if p[0] == 0 and p[1] in APPROX_LEVELS:
            level, word = APPROX_LEVELS[p[1]]
            return level, charging, f"about {level}% ({word})"
        return None, False, ""
    if feature == F_STATUS:
        return (p[0] if 0 < p[0] <= 100 else None), p[2] in ON_CHARGER, ""
    if feature in (F_VOLTAGE, F_ADC):
        mv = (p[0] << 8) | p[1]
        if feature == F_ADC and not p[2] & 0x01:      # headset not connected
            return None, False, ""
        if not 2500 <= mv <= MAX_BATTERY_MV:          # not a real battery voltage (0xFFFF is filler)
            return None, False, ""
        charging = bool(p[2] & 0x80) if feature == F_VOLTAGE else bool(p[2] & 0x02)
        return voltage_to_percent(mv), charging, ""
    return None, False, ""


def parse_register_battery(reg: int, p) -> Tuple[Optional[int], bool, str]:
    """(level, charging, approximate text) from a HID++ 1.0 battery register.

    Mirrored from Solaar (hidpp10.parse_battery_status). Register 0x07 carries
    a discrete level (7 full ... 1 critical) beside a charging byte; register
    0x0D a percentage and a status whose top nibble is 30 discharging, 50
    recharging, 90 full. Nothing is claimed when the bytes do not fit.
    """
    if p is None:
        return None, False, ""
    if reg == REG_BATTERY_CHARGE:
        if len(p) < 3:
            return None, False, ""
        charge = p[0]
        if not 0 < charge <= 100:
            return None, False, ""
        return charge, p[2] & 0xF0 in (0x50, 0x90), ""
    if reg == REG_BATTERY_STATUS:
        if len(p) < 2:
            return None, False, ""
        status_byte, charging_byte = p[0], p[1]
        charging = charging_byte & 0x21 == 0x21 or charging_byte & 0x22 == 0x22
        if status_byte in STATUS_LEVELS:
            level, word = STATUS_LEVELS[status_byte]
            return level, charging, f"about {level}% ({word})"
        return None, charging, ""     # a charging notification without a level
    return None, False, ""


class _Channel:
    """The HID++ collections of one receiver, cabled device or headset dongle."""

    def __init__(self, short_path: Optional[bytes], long_path: bytes,
                 alt_path: Optional[bytes] = None, *, io_errors=None):
        self.devs = []
        self.io_errors = io_errors if io_errors is not None else []
        # a long-only headset can publish two candidate collections (the G535: its
        # consumer one and ff43:0202); the charge register is tried on both (#339)
        self.alt_path = alt_path
        self.alt = None
        self.error = False       # the last request got an error reply (not a timeout)
        self.error_code = 0      # the error code of that reply
        self._swid = 0
        self.long = hid.device()
        try:
            self._call(self.long, "open_path", long_path)
            self.devs.append(self.long)
            self._call(self.long, "set_nonblocking", True)
            if short_path:       # a receiver sends its error replies as short reports
                s = hid.device()
                self._call(s, "open_path", short_path)
                self.devs.append(s)
                self._call(s, "set_nonblocking", True)
        except BaseException:
            self.close()
            raise

    def _call(self, device, operation, *args):
        try:
            result = getattr(device, operation)(*args)
            if operation == "write" and result < len(args[0]):
                raise OSError("incomplete HID write")
            return result
        except Exception as exc:
            collection = "long" if device is self.long else "alternate" if device is self.alt else "short"
            # Never include a HID path, serial, device name or exception text.
            self.io_errors.append(f"{operation} collection={collection} "
                                  f"{type(exc).__name__} errno={getattr(exc, 'errno', None)}")
            raise

    def close(self):
        timeout = None
        for d in self.devs + ([self.alt] if self.alt is not None else []):
            try:
                self._call(d, "close")
            except TimeoutError as exc:
                timeout = exc
            except Exception:
                pass
        if timeout is not None:
            raise timeout

    def request(self, idx: int, feat: int, func: int, params=(),
                timeout: float = TIMEOUT) -> Optional[List[int]]:
        """Received params, or None on an error reply (self.error set) or timeout.

        Require the three parameters of a short reply; consumers validate any
        additional fields they need. Do not infer missing padding from the report id.
        """
        self.error, self.error_code = False, 0
        self._swid = (self._swid + 1) % len(SWIDS)
        fn = (func << 4) | SWIDS[self._swid]
        req = [0x11, idx, feat, fn] + list(params)
        self._call(self.long, "write", req + [0] * (20 - len(req)))
        end = time.time() + timeout
        while time.time() < end:
            for d in self.devs:
                r = self._call(d, "read", 64)
                if not r or len(r) < 4 or r[1] != idx:
                    continue
                # an error reply names the feature and the function it answers;
                # G HUB uses the same receiver, so both must match our request
                if r[2] in (0x8F, 0xFF) and len(r) >= 6 and r[3] == feat and r[4] == fn:
                    self.error, self.error_code = True, r[5]
                    return None
                if r[2] == feat and r[3] == fn and len(r) >= 7:
                    # Three parameters fit in a short report. Missing bytes are not zeros.
                    return list(r[4:])
            time.sleep(0.005)
        return None

    def has_short(self) -> bool:
        """True when the device also offers the short HID++ collection (0xFF00)."""
        return len(self.devs) > 1

    def read_headset_register(self, idx: int, reg: int,
                              timeout: float = TIMEOUT) -> Optional[List[int]]:
        """A HID++ 1.0 register read on a long-only collection, as the old headsets do.

        The request is a long report, 11 <idx> 05 <reg>, and the reply comes back as
        10 <idx> 05 <reg> <hi> <lo> <state> (HeadsetControl's logitech_g535.hpp). The
        registers are only ever read.
        """
        self.error, self.error_code = False, 0
        handles = [self.long]
        if self.alt_path and self.alt is None:
            try:
                alt = hid.device()
                self.alt = alt
                self._call(alt, "open_path", self.alt_path)
                self._call(alt, "set_nonblocking", True)
            except TimeoutError:
                raise
            except (OSError, IOError):
                self.alt_path = None
        if self.alt is not None:
            handles.append(self.alt)
        for h in handles:
            self._call(h, "write", [0x11, idx, HEADSET_REG_SUBID, reg] + [0] * 16)
        end = time.time() + timeout
        while time.time() < end:
            for d in handles:
                r = self._call(d, "read", 64)
                if not r or len(r) < 4 or r[1] != idx:
                    continue
                if r[2] in (0x8F, 0xFF):
                    # one collection may refuse; the other can still answer
                    self.error, self.error_code = True, r[5] if len(r) > 5 else 0
                    continue
                if r[2] == HEADSET_REG_SUBID and r[3] == reg and len(r) >= 7:
                    return list(r)
            time.sleep(0.005)
        return None

    def read_register(self, idx: int, reg: int, timeout: float = TIMEOUT) -> Optional[List[int]]:
        """The data of a HID++ 1.0 register read, or None when none arrives.

        The request is a short report, 10 <idx> 81 <reg>, on the short
        collection - the shape Solaar sends to protocol 1.0 devices; the reply
        may be short or long. An error reply (10 <idx> 8f 81 <reg> <code>, or
        its HID++ 2.0 form with FF in place of 8F) leaves self.error set and is
        recognised at once (review by @ahmedkhursheed23: a 2.0 device without a
        battery feature answers every register read with the 2.0 error, and
        without this it cost the full timeout per register). Registers are only
        ever read. Successful replies need three received parameters; consumers
        validate their own fields without requiring unused long-report padding.
        """
        if len(self.devs) < 2:        # register reads go on the short collection
            return None
        self.error, self.error_code = False, 0
        self._call(self.devs[1], "write", [0x10, idx, 0x81, reg, 0, 0, 0])
        end = time.time() + timeout
        while time.time() < end:
            for d in self.devs:
                r = self._call(d, "read", 64)
                if not r or len(r) < 4 or r[1] != idx:
                    continue
                if r[2] in (0x8F, 0xFF) and len(r) >= 6 and r[3] == 0x81 and r[4] == reg:
                    self.error, self.error_code = True, r[5]
                    return None
                if r[2] == 0x81 and r[3] == reg and len(r) >= 7:
                    return list(r[4:])
            time.sleep(0.005)
        return None

    def feature_index(self, idx: int, feature_id: int) -> int:
        """Index of a feature on the device; 0 if the device does not have it."""
        r = self.request(idx, 0, 0, [feature_id >> 8, feature_id & 0xFF])
        return r[0] if r is not None and len(r) >= 3 else 0

    def identity(self, idx: int) -> Tuple[str, str, str]:
        """(name, kind, unit id) of the device at idx; parts it cannot read are empty."""
        name = kind = unit = ""
        fi = self.feature_index(idx, F_NAME)
        if fi:
            r = self.request(idx, fi, 0)
            length = r[0] if r is not None and len(r) >= 3 else 0
            raw = b""
            while len(raw) < length:
                r = self.request(idx, fi, 1, [len(raw)])
                need = min(16, length - len(raw))
                if r is None or len(r) < 3:
                    break
                raw += bytes(r[:need])
            if len(raw) == length:
                name = raw.decode("utf-8", "replace").strip()
            r = self.request(idx, fi, 2)
            kind = KINDS.get(r[0], "") if r is not None and len(r) >= 3 else ""
        fi = self.feature_index(idx, F_INFO)
        if fi:
            r = self.request(idx, fi, 0)
            if r is not None and len(r) >= 5 and any(r[1:5]):
                unit = bytes(r[1:5]).hex().upper()
        return name, kind, unit


def _instance(d) -> str:
    r"""The receiver's device instance, taken from the HID path.

    Two receivers can share a product id - every Unifying receiver is 0xC52B - so the
    product id alone cannot tell them apart. The instance segment of the path can:
    `\\?\HID#VID_046D&PID_C52B&MI_02#7&1234abcd&0&0000#{...}`. Not the serial number:
    hidapi reports an empty one for the collections Windows re-parents, which would make
    two receivers look identical again.

    The last `&`-separated part of that segment is the *collection* number, and it has to
    go. One interface hands out `...&0&0000` for its first collection and `...&0&0001` for
    the next, which is exactly how a receiver's two HID++ collections differ (`Col01` ends
    in `&0000`, `Col02` in `&0001`). Keeping it split one receiver into two groups: the
    group holding only the long collection was polled without the short one, so the empty
    slots' error replies could not be read, every slot burnt its full timeout, and each was
    then pinged with the short timeout for the rest of the session. What remains after
    dropping the collection number comes from the interface itself, so two receivers still
    get different keys.
    """
    p = d.get("path") or b""
    s = p.decode("ascii", "ignore") if isinstance(p, (bytes, bytearray)) else str(p)
    parts = s.split("#")
    inst = parts[2].lower() if len(parts) > 2 else ""
    return inst.rsplit("&", 1)[0]


class LogitechProvider(Provider):
    name = "logitech"

    def __init__(self):
        self._diag: List[str] = []
        # a slot is (product id, receiver instance, device index)
        self._ids: Dict[Tuple[int, str, int], Tuple[str, str, str]] = {}   # slot -> identity
        self._asleep: Set[Tuple[int, str, int]] = set()   # paired slots that stopped answering
        self._last: Dict[str, Tuple[DeviceStatus, float]] = {}
        self._slot_key: Dict[Tuple[int, str, int], str] = {}   # slot -> last icon key
        # last level seen while discharging, per icon key. A voltage-only battery
        # (0x1001, 0x1F20) reads ~4.2 V on the charger whatever its charge, so the level
        # measured while charging is meaningless (HeyOkay/HaloBattery#271).
        self._discharge: Dict[str, int] = {}

    def _ping(self, ch: _Channel, slot: Tuple[int, str, int]) -> bool:
        """True if a device in this slot answers. Also records why a slot did not answer."""
        idx = slot[2]
        # A paired device that is asleep does not answer at all. That costs the full
        # ping timeout. Thus a slot that went silent gets the short timeout until it
        # answers again.
        timeout = TIMEOUT if slot in self._asleep else PING_TIMEOUT
        reply = ch.request(idx, F_ROOT, 1, timeout=timeout)
        if reply is not None and len(reply) >= 3:
            self._asleep.discard(slot)
            return True
        name = self._ids.get(slot, ("",))[0] or "paired device"
        if not ch.error:
            self._asleep.add(slot)
            self._diag.append(f"  idx={idx} '{name}': no answer (asleep)")
            return False
        self._asleep.discard(slot)
        if ch.error_code == ERR_EMPTY_SLOT:
            # nothing paired here: forget the old name, a new device can take the slot
            self._ids.pop(slot, None)
        elif ch.error_code in (ERR_UNREACHABLE, ERR_CONNECT_FAIL):
            self._diag.append(f"  idx={idx} '{name}': switched off or out of range")
        elif ch.error_code == ERR_OLD_PROTOCOL:
            self._diag.append(f"  idx={idx}: HID++ 1.0 device")
        else:
            self._diag.append(f"  idx={idx}: error {ch.error_code:02x}")
        return False

    def _read(self, ch: _Channel, pid: int, idx: int,
              instance: str = "", multi: bool = False) -> Optional[DeviceStatus]:
        slot = (pid, instance, idx)
        if pid in HEADSET_COLLECTION and not ch.has_short():
            # long-only HID++ 1.0 headset (the G535): no feature table to ping, the
            # registers answer. Read before the ping so a reading does not report
            # the device as asleep first.
            st = self._headset_register(ch, slot, pid, idx, instance, multi)
            if st is not None:
                return st
        if not self._ping(ch, slot):
            if ch.error and ch.error_code == ERR_OLD_PROTOCOL:
                # HID++ 1.0: no feature table, but the old battery registers
                st = self._register_battery(ch, slot, pid, idx, instance, multi)
                if st is None:
                    self._diag.append(f"  idx={idx}: no battery register answered")
                return st
            return None
        if slot in self._ids:
            name, kind, unit = self._ids[slot]
        else:
            name, kind, unit = ch.identity(idx)
            # keep it only when the read worked; a device that just woke up can miss
            # a request, and a half-read identity would stick until the app restarts
            if name or unit:
                self._ids[slot] = (name, kind, unit)
        if pid in HEADSETS:
            name, kind = name or HEADSETS[pid], "headset"
        if pid in HIDPP10_MODELS:
            name, kind = HIDPP10_MODELS[pid]
        name = name or "Logitech device"
        for feature in BATTERY_FEATURES:
            fi = ch.feature_index(idx, feature)
            if not fi:
                continue
            r = ch.request(idx, fi, 1 if feature == F_UNIFIED else 0)
            if r is None:
                if feature == F_ADC and ch.error:
                    self._diag.append(f"  idx={idx} '{name}': headset connected but inactive")
                continue
            level, chg, approx = parse_battery(feature, r)
            self._diag.append(f"  idx={idx} '{name}' unit={unit or '?'} feature {feature:04x}: "
                              f"{hexdump(r, 4)} -> {approx or f'{level}%'}{' (charging)' if chg else ''}")
            if level is not None:
                # The unit id is the device's own serial: the same on every receiver and
                # on the cable, and different for two devices of the same model, so it is
                # the key on its own. It must not carry the receiver's instance: the cable
                # has no receiver, and a mouse whose receiver shares its product id with
                # another one (a G502 X PLUS and a G915 are both 0xC547) got a second icon
                # as soon as it was plugged in to charge. Without a unit id, fall back to
                # the receiver slot; two receivers of the same kind have the same slot
                # numbers, so that key gains the receiver's instance when there is more
                # than one.
                prefix = instance + ":" if multi else ""
                key = f"logitech:{unit}" if unit else f"logitech:{prefix}{pid:04x}:{idx}"
                # the key of a slot can change (the unit id was read later, or another
                # device took the slot): drop the old icon now, not after ASLEEP_KEEP
                old = self._slot_key.get(slot)
                if old and old != key:
                    self._last.pop(old, None)
                self._slot_key[slot] = key
                if feature in (F_VOLTAGE, F_ADC):
                    if not chg:
                        self._discharge[key] = level
                    elif not charge_complete(feature, r):
                        before = self._discharge.get(key)
                        if before is not None:
                            text = f"charging (about {before}% before it was plugged in)"
                            return DeviceStatus(key, name, before, True, True, "logitech", approx=text,
                                                kind=kind, ui_message="state.charging_was",
                                                ui_params={"level": before})
                        return DeviceStatus(key, name, None, True, True, "logitech",
                                            approx="charging (level not reported while charging)",
                                            kind=kind, ui_message="state.charging_level_unknown")
                    else:
                        level = 100
                return DeviceStatus(key, name, level, chg, True, "logitech", approx=approx,
                                    kind=kind, ui_message="state.approx_grade" if approx else "",
                                    ui_params={"level": level, "grade": APPROX_LEVELS[r[1]][1]} if approx else {})
        # nothing from the 2.0 features: an older device may answer its
        # registers instead (it has no feature table at all)
        st = self._register_battery(ch, slot, pid, idx, instance, multi)
        if st is not None:
            return st
        self._diag.append(f"  idx={idx} '{name}': no battery reading")
        return None

    def _headset_register(self, ch: _Channel, slot, pid: int, idx: int,
                          instance: str, multi: bool) -> Optional[DeviceStatus]:
        """Battery of a long-only HID++ 1.0 headset, from its charge register."""
        r = ch.read_headset_register(idx, HEADSET_CHARGE_REG)
        if r is None:
            # say so: a silent register read otherwise looks exactly like the old
            # 2.0 ping failing, and a diagnostics cannot tell the builds apart (#339)
            self._diag.append(f"  idx={idx}: register {HEADSET_CHARGE_REG:02x}: no answer")
            return None
        level, chg = parse_headset_voltage(r)
        if level is None:
            self._diag.append(f"  idx={idx}: register {HEADSET_CHARGE_REG:02x}: "
                              f"{hexdump(r, 7)} (no battery voltage)")
            return None
        name = HEADSETS.get(pid, "Logitech headset")
        prefix = instance + ":" if multi else ""
        key = f"logitech:{prefix}{pid:04x}:{idx}"
        old = self._slot_key.get(slot)
        if old and old != key:
            self._last.pop(old, None)
        self._slot_key[slot] = key
        self._diag.append(f"  idx={idx} '{name}': register {HEADSET_CHARGE_REG:02x}: "
                          f"{(r[4] << 8) | r[5]} mV -> {level}%{' (charging)' if chg else ''}")
        return DeviceStatus(key, name, level, chg, True, "logitech", kind="headset")

    def _register_battery(self, ch: _Channel, slot, pid: int, idx: int,
                          instance: str, multi: bool) -> Optional[DeviceStatus]:
        """Battery of a HID++ 1.0 device, from the old registers (Solaar's way).

        A device without a feature table reports through registers instead; the
        charge register (0x0D) is tried first, then the status one (0x07) - the
        order Solaar uses for a register the device's descriptor does not name.
        Registers are only ever read.
        """
        for reg in (REG_BATTERY_CHARGE, REG_BATTERY_STATUS):
            r = ch.read_register(idx, reg)
            if r is None:
                continue
            level, chg, approx = parse_register_battery(reg, r)
            if level is None:
                continue
            name = self._ids.get(slot, ("",))[0] or "Logitech device"
            kind = ""
            if pid in HIDPP10_MODELS:
                name, kind = HIDPP10_MODELS[pid]
            self._diag.append(f"  idx={idx} '{name}': register {reg:02x}: "
                              f"{approx or f'{level}%'}{' (charging)' if chg else ''}")
            prefix = instance + ":" if multi else ""
            key = f"logitech:{prefix}{pid:04x}:{idx}"
            old = self._slot_key.get(slot)
            if old and old != key:
                self._last.pop(old, None)
            self._slot_key[slot] = key
            return DeviceStatus(key, name, level, chg, True, "logitech",
                                approx=approx, kind=kind,
                                ui_message="state.approx_grade" if approx else "",
                                ui_params={"level": level, "grade": STATUS_LEVELS[r[0]][1]} if approx else {})
        return None

    @staticmethod
    def _collections(infos: List[dict]) -> Dict[Tuple[int, str], Dict[int, bytes]]:
        """The HID++ collections of each device: (pid, instance) -> {1: short, 2: long path}.
        Keyed by the receiver's instance too: the product id alone merges two receivers of
        the same kind (any two Unifying receivers are 0xC52B). A headset has only a long path."""
        groups: Dict[Tuple[int, str], Dict[int, bytes]] = {}
        headset: Dict[Tuple[int, str], bytes] = {}
        alt: Dict[Tuple[int, str], Optional[bytes]] = {}
        pro_x3: Dict[Tuple[int, str], Dict[int, bytes]] = {}
        for d in infos:
            pid, page, usage = d["product_id"], d.get("usage_page"), d.get("usage")
            key = (pid, _instance(d))
            if page == 0xFF00 and usage in (1, 2):
                groups.setdefault(key, {})[usage] = d["path"]
            elif pid in PRO_X3_HIDPP_IDS and page == 0xFF43 and usage in (0x0301, 0x0302):
                pro_x3.setdefault(key, {})[usage - 0x0300] = d["path"]
            elif pid in HEADSETS and (page, usage) == HEADSET_COLLECTION.get(pid, (0xFF43, 0x0202)):
                # only the headsets in the list: other devices never got a request on
                # these collections, and must not get one now
                headset[key] = d["path"]
                if (page, usage) != (0xFF43, 0x0202) and pid in HEADSET_COLLECTION:
                    alt[key] = next((x["path"] for x in infos
                                     if x["product_id"] == pid
                                     and (x.get("usage_page"), x.get("usage")) == (0xFF43, 0x0202)), None)
        # Existing FF00 paths win independently of enumeration order.
        for key, paths in pro_x3.items():
            dest = groups.setdefault(key, {})
            for usage, path in paths.items():
                dest.setdefault(usage, path)
        # the ff00 collections win; the headset collection is used only without them
        for key, path in headset.items():
            if 2 not in groups.get(key, {}):
                groups.setdefault(key, {})[2] = path
                if alt.get(key):
                    groups[key][3] = alt[key]
        return groups

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        try:
            infos = hidlist.enumerate(LOGITECH_VID)
        except Exception:  # Enumeration failure is global, not device absence.
            self._diag.append("[Logitech] enumeration failed")
            raise

        groups = self._collections(infos)
        repeats = {pid for pid, _i in groups
                   if sum(1 for p, _j in groups if p == pid) > 1}   # more than one receiver
        found: Dict[str, DeviceStatus] = {}
        failed_keys = set()
        for group_number, ((pid, inst), paths) in enumerate(groups.items(), 1):
            if 2 not in paths:
                continue
            product = next((d.get("product_string") or "" for d in infos if d["product_id"] == pid), "")
            receiver = pid in RECEIVERS or "receiver" in product.lower()
            tag = f" group={group_number}"
            self._diag.append(f"[Logitech] pid={pid:04x} '{product}'{tag}"
                              f"{' (headset)' if pid in HEADSETS else ''}")
            usages = [f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}"
                      for d in infos if d.get("path") in paths.values()]
            self._diag.append("  collections=" + ",".join(usages))
            readings = []
            io_errors = []
            # _read can replace a slot key or remember a discharge level.
            # Commit those cache changes only if this receiver completes safely.
            previous = (dict(self._last), dict(self._slot_key), dict(self._discharge))
            failed = False
            ch, idx, phase = None, None, "open"
            # Keep the provider owner/lease. Only this physical receiver's
            # completed errors can be contained, including swallowed HID errors.
            with getattr(hid, "device_scope", nullcontext)() as scope:
                try:
                    ch = _Channel(paths.get(1), paths[2], paths.get(3), io_errors=io_errors)
                    phase = "request"
                    for idx in (range(1, 7) if receiver else (0xFF,)):
                        st = self._read(ch, pid, idx, inst, pid in repeats)
                        if st:
                            readings.append(st)
                except TimeoutError:
                    raise
                except (OSError, ValueError) as exc:
                    failed = True
                    self._diag.append(f"  I/O failed phase={phase} idx={idx} "
                                      f"{type(exc).__name__} errno={getattr(exc, 'errno', None)}")
                finally:
                    if ch is not None:
                        ch.close()
                    for error in io_errors:
                        self._diag.append(f"  I/O failed idx={idx} {error}")
                    failed |= bool(io_errors)
                failed |= scope is not None and scope.failed
                if scope is not None and scope.failed:
                    self._diag.append(f"  transport failure errno={scope.error_code}")
            if scope is not None and (scope.unsafe or scope.cancelled):
                self._last, self._slot_key, self._discharge = previous
                raise OSError("Logitech device transport did not retire safely")
            if failed:
                self._last, self._slot_key, self._discharge = previous
                failed_keys.update(key for (p, instance, _idx), key in self._slot_key.items()
                                   if (p, instance) == (pid, inst))
                self._diag.append("  device readings discarded; cached values are stale")
                continue
            for st in readings:
                # The same device on cable and receiver: charging wins.
                if st.key not in found or st.charging:
                    found[st.key] = st

        now = time.time()
        out = list(found.values())
        for st in out:
            self._last[st.key] = (st, now)
        # asleep or switched off: keep the last value greyed out for a while
        for key, (st, t) in list(self._last.items()):
            if key in found:
                continue
            if now - t < ASLEEP_KEEP and groups:
                stale = key in failed_keys
                out.append(replace(st, online=False, polling_stale=stale,
                                   charging=False if stale else st.charging,
                                   charging_known=False if stale else st.charging_known,
                                   wake_on_input=False, ui_params=dict(st.ui_params)))
            else:
                del self._last[key]
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
