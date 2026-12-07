"""Xbox-compatible controllers (GameSir G7 Pro, Xbox Wireless Controller and
other controllers that speak the Xbox protocol).

Two sources, best first:
  1. Windows.Gaming.Input battery report (see wgi.py): a real percentage and
     the charging state. Works for controllers that never report through XInput.
  2. XInputGetBatteryInformation: only four levels (empty / low / medium / full),
     so the ring shows an approximate level and the tooltip says so.

    XINPUT_BATTERY_INFORMATION { BYTE BatteryType; BYTE BatteryLevel; }
    BatteryType:  0x00 disconnected, 0x01 wired, 0x02 alkaline, 0x03 NiMH, 0xFF unknown
    BatteryLevel: 0 empty, 1 low, 2 medium, 3 full

XInput also tells which controllers are connected at all, cheaply enough to
check every couple of seconds.
"""
from __future__ import annotations

import ctypes
import re
import sys
import time
from typing import Dict, List, Optional

from . import beitong, eightbitdo_3c, eightbitdo_ultimate2, flydigi, gamesir, hidlist, raikiri, wgi
from .base import DeviceStatus, Provider, log

ERROR_SUCCESS = 0
BATTERY_DEVTYPE_GAMEPAD = 0

TYPE_DISCONNECTED, TYPE_WIRED, TYPE_ALKALINE, TYPE_NIMH, TYPE_UNKNOWN = 0x00, 0x01, 0x02, 0x03, 0xFF
TYPE_NAMES = {0x00: "disconnected", 0x01: "wired", 0x02: "alkaline", 0x03: "NiMH", 0xFF: "unknown"}

# how long to keep re-checking every few seconds for a controller that is
# connected but has not reported its battery yet
PENDING_WINDOW = 120

# how often Windows.Gaming.Input is queried (PowerShell, ~1-2 s per call)
WGI_REFRESH = 8

# coarse level -> (ring percentage, tooltip text). "low" maps to 20% so it
# turns red and triggers the alert at the default threshold.
LEVELS = {
    0: (5, "empty"),
    1: (20, "low"),
    2: (55, "medium"),
    3: (100, "full"),
}

# (vendor id, required word in the product string or "") -> display name.
# GameSir first: its own receiver is the most specific hint. For Microsoft the
# product string must mention a controller, so a Microsoft mouse or keyboard
# does not rename the gamepad.
NAMED = [
    (0x3537, "", "GameSir controller"),
    (0x045E, "controller", "Xbox controller"),
]
# Named from the identity in the pad's Windows.Gaming.Input report, and only while one
# controller is involved (one XInput slot, one report): that order is not the XInput slot
# order, so with several controllers the generic name stays (#523 review). It is
# deliberately not in NAMED: NAMED_VIDS also decides whose Windows.Gaming.Input reports
# are trusted, and trusting this pad's placeholder (remain=full=1000) would publish a
# false 100% (#110, #191, #461). Presence of the receiver alone never names a slot -
# an idle Ultimate 2 next to another pad must not rename that pad (#523 review).
NAMED_PAD_IDS = {(0x2DC8, 0x310B): "8BitDo Ultimate 2"}


# the vendors whose controllers this provider reads; Windows.Gaming.Input also reports
# controllers of other vendors (a DualSense, a wheel) and they are not XInput pads.
# A single unknown vendor report can still be exact when there is one XInput slot;
# that case is accepted below (a third-party Xbox-protocol pad can have no
# battery type through XInput at all).
NAMED_VIDS = frozenset(vid for vid, _word, _name in NAMED)
# The FlyDigi dongle's vendor id - one place, evaluated at import: the tests
# replace the flydigi module with a stub that only has read_connected().
FLYDIGI_VID = flydigi.VENDOR_VID
BEITONG_IDS = (beitong.VENDOR_VID, beitong.PRODUCT_PID)
# The Vader 4 Pro enumerates under Microsoft's Xbox 360 id with FlyDigi's product
# string, so its Windows.Gaming.Input report can only be recognised by that string.
VADER4_IDS = (0x045E, 0x028E)


def flydigi_hid_present(hid_devices: List[dict]) -> bool:
    """True when the device list carries the Vader 4 Pro's Microsoft-id entry."""
    for d in hid_devices or ():
        if (d.get("vendor_id"), d.get("product_id")) == VADER4_IDS:
            name = (d.get("product_string") or "").lower()
            if "flydigi" in name or "vader" in name:
                return True
    return False


class XINPUT_GAMEPAD(ctypes.Structure):
    _fields_ = [("wButtons", ctypes.c_ushort), ("bLeftTrigger", ctypes.c_ubyte),
                ("bRightTrigger", ctypes.c_ubyte), ("sThumbLX", ctypes.c_short),
                ("sThumbLY", ctypes.c_short), ("sThumbRX", ctypes.c_short),
                ("sThumbRY", ctypes.c_short)]


class XINPUT_STATE(ctypes.Structure):
    _fields_ = [("dwPacketNumber", ctypes.c_ulong), ("Gamepad", XINPUT_GAMEPAD)]


class XINPUT_BATTERY_INFORMATION(ctypes.Structure):
    _fields_ = [("BatteryType", ctypes.c_ubyte), ("BatteryLevel", ctypes.c_ubyte)]


def load_xinput():
    """xinput1_4 (Windows 8+) has XInputGetBatteryInformation; 9_1_0 does not."""
    if sys.platform != "win32":
        return None
    for name in ("xinput1_4", "xinput1_3"):
        try:
            dll = ctypes.WinDLL(name)
            dll.XInputGetBatteryInformation  # noqa: B018  (raises if missing)
            return dll
        except (OSError, AttributeError):
            continue
    return None


# HID interfaces of Bluetooth devices: classic HID {00001124-...} or HID over
# GATT {00001812-...}, with the vendor and product id in the path
_BT_HID = re.compile(r"\{0000(?:1124|1812)-0000-1000-8000-00805f9b34fb\}[^#]*?vid&([0-9a-f]+)_pid&([0-9a-f]{4})")


_HID_VID = re.compile(r"vid[_&]([0-9a-f]{4})")

# Product ids that Microsoft's controllers use only over Bluetooth (classic or LE).
# Source: SDL, src/joystick/usb_ids.h (USB_PRODUCT_XBOX_*_BLUETOOTH / *_BLE). Over USB
# and the Xbox Wireless Adapter the same controllers use other ids (02EA, 0B12, 0B00 ...),
# so one of these ids alone says "Bluetooth", with or without the service guid in a path.
XBOX_BLUETOOTH_PIDS = frozenset((
    0x02E0,     # Xbox One S, first firmware, Bluetooth
    0x02FD,     # Xbox One S, Bluetooth
    0x0B05,     # Elite Series 2, Bluetooth
    0x0B0C,     # Adaptive Controller, Bluetooth
    0x0B13,     # Xbox Series X|S, Bluetooth LE
    0x0B20,     # Xbox One S, Bluetooth LE
    0x0B21,     # Adaptive Controller, Bluetooth LE
    0x0B22,     # Elite Series 2, Bluetooth LE
))
MICROSOFT_VID = 0x045E


def is_xbox_bluetooth(vid: int, pid: int) -> bool:
    return vid == MICROSOFT_VID and pid in XBOX_BLUETOOTH_PIDS


def bluetooth_only_vids(paths) -> set:
    """Vendor ids whose HID interfaces are *all* on Bluetooth paths.

    Windows.Gaming.Input is the only API that says how a controller is connected, and
    it can fail, time out or return no report at all; the device paths are always
    there. A vendor that also has an interface on a non-Bluetooth path (a dongle, a
    cable) is not Bluetooth-only, so a 2.4 GHz receiver cannot be mistaken for one.
    """
    bt, other = set(), set()
    for p in paths or ():
        s = p.decode("ascii", "ignore") if isinstance(p, (bytes, bytearray)) else str(p)
        s = s.lower()
        m = _BT_HID.search(s)
        if m:
            bt.add(int(m.group(1)[-4:], 16))
            continue
        m = _HID_VID.search(s)
        if m:
            other.add(int(m.group(1)[-4:], 16))
    return bt - other


def bluetooth_ids(paths) -> set:
    """(vid, pid) of HID devices connected over Bluetooth, from the device paths."""
    out = set()
    for p in paths or ():
        m = _BT_HID.search(p.lower())
        if m:
            out.add((int(m.group(1)[-4:], 16), int(m.group(2), 16)))
    return out


def controller_name(hid_devices: List[dict]):
    """-> (display name, vendor id). The vendor id lets the poll tell whether the
    controller is on Bluetooth when Windows.Gaming.Input reports nothing."""
    for vid, word, name in NAMED:
        for d in hid_devices:
            if d.get("vendor_id") == vid and word in (d.get("product_string") or "").lower():
                return name, vid
    return "Gamepad", None


def interpret(btype: int, blevel: int, last: Optional[int]):
    """-> (level, charging, approx text) or None if the controller has no battery info."""
    if btype == TYPE_DISCONNECTED:
        return None
    if btype == TYPE_WIRED:
        # On the cable: charging; keep the last wireless reading if there is one.
        # BatteryLevel is documented as valid only for wireless devices with a known
        # battery type, and a wired pad carries whatever the driver left in that field
        # - reading it turned a pad on the cable into "5% (empty)" whenever the byte
        # happened to be 0. A wired controller has no battery to report, so say full
        # rather than invent a level, and never read that byte here.
        lvl = last if last is not None else 100
        return lvl, True, "on cable, charging"
    if btype == TYPE_UNKNOWN or blevel not in LEVELS:
        return None
    pct, text = LEVELS[blevel]
    return pct, False, f"about {pct}% ({text})"


class XInputProvider(Provider):
    name = "xinput"

    def __init__(self):
        self._dll = None
        self._loaded = False
        self._diag: List[str] = []
        self._last: Dict[int, int] = {}        # slot -> last wireless level
        self.pending = False                   # a controller is connected but has no battery info yet
        self._waiting: Dict[int, float] = {}   # slot -> when it connected without battery info
        self._wgi_res = None                   # last Windows.Gaming.Input result
        self._wgi_at = 0.0
        self._wgi_slots: Optional[frozenset] = None
        self._wgi_diag: List[str] = []
        self._wgi_logged = ""
        self._connected: frozenset = frozenset()  # observed slot connection lifetime

    def _ensure_dll(self):
        if not self._loaded:
            self._dll, self._loaded = load_xinput(), True
        return self._dll

    def _record_connections(self, slots: frozenset) -> None:
        """A slot is a current assignment, not a persistent controller identity.

        XInput exposes no physical device identifier here. Any observed removal
        invalidates that slot's remembered level and the WGI association cache,
        including removals seen between full battery polls by connected_slots().
        """
        disconnected = (self._connected | self._last.keys() | self._waiting.keys()) - slots
        for slot in disconnected:
            self._last.pop(slot, None)
            self._waiting.pop(slot, None)
        if disconnected or slots != self._connected:
            self._wgi_res = None
            self._wgi_at = 0.0
            self._wgi_slots = None
            self._wgi_diag = []
        self._connected = slots

    def connected_slots(self) -> Optional[frozenset]:
        """Which XInput slots have a controller right now. Microseconds per call,
        so the app checks it every couple of seconds to react to a controller
        being switched on or off without waiting for the next full poll."""
        dll = self._ensure_dll()
        if dll is None:
            return None
        state = XINPUT_STATE()
        slots = frozenset(i for i in range(4) if dll.XInputGetState(i, ctypes.byref(state)) == ERROR_SUCCESS)
        self._record_connections(slots)
        return slots

    def _wgi(self, now: float, slots: frozenset):
        """Windows.Gaming.Input battery reports, cached for a few seconds."""
        if slots != self._wgi_slots or now - self._wgi_at >= WGI_REFRESH:
            diag: List[str] = []
            self._wgi_res = wgi.query(diag)
            self._wgi_at, self._wgi_slots = now, slots
            self._wgi_diag = diag
            summary = "\n".join(diag)
            if summary != self._wgi_logged:             # log only when something changes
                for line in diag:
                    log.info("%s", line)
                self._wgi_logged = summary
        self._diag += self._wgi_diag
        return self._wgi_res or []

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        self.pending = False
        if self._ensure_dll() is None:
            if sys.platform == "win32":
                self._diag.append("[XInput] xinput1_4.dll not available")
            return []

        # only the vendors that can name the controller, from the cached list:
        # no full hid.enumerate() (which opens every HID device) on each poll
        hid_devices: List[dict] = []
        for vid, _word, _name in NAMED:
            try:
                hid_devices += hidlist.enumerate(vid)
            except Exception:
                pass
        base_name, base_vid = controller_name(hid_devices)

        now = time.time()
        slots = []                                   # (slot, XInput reading or None)
        slot_types: Dict[int, int] = {}              # slot -> XInput battery type
        for slot in range(4):
            state = XINPUT_STATE()
            if self._dll.XInputGetState(slot, ctypes.byref(state)) != ERROR_SUCCESS:
                self._waiting.pop(slot, None)
                self._last.pop(slot, None)
                continue
            info = XINPUT_BATTERY_INFORMATION()
            rc = self._dll.XInputGetBatteryInformation(slot, BATTERY_DEVTYPE_GAMEPAD, ctypes.byref(info))
            btype, blevel = info.BatteryType, info.BatteryLevel
            if rc == ERROR_SUCCESS:
                slot_types[slot] = btype
            self._diag.append(f"[XInput] slot {slot}: rc={rc} type={TYPE_NAMES.get(btype, hex(btype))} "
                              f"level={blevel}")
            res = interpret(btype, blevel, self._last.get(slot)) if rc == ERROR_SUCCESS else None
            slots.append((slot, res))
        self._record_connections(frozenset(slot for slot, _ in slots))
        if not slots:
            self._diag.append("[XInput] no controllers connected")
            return []

        # WGI has controller objects, not XInput user indices. Matching list
        # lengths does not establish identity or ordering. Only a single eligible
        # WGI report can be associated with a single XInput slot; multiple pads
        # keep their own per-slot XInput readings rather than swapping WGI levels.
        all_reports = self._wgi(now, frozenset(s for s, _ in slots))
        # XInput's "wired" type does not always mean a cable: the 2.4 GHz dongle of an
        # 8BitDo Ultimate dock (2dc8:3106) says "wired" for a pad that is off the dock
        # and off the cable, while Windows.Gaming.Input says Discharging for it (#110).
        # Its report is not in the vendor list below, so only its status is kept here,
        # only for a single slot/report; its level (a constant remain=full=1000) is not.
        statuses = [all_reports[0].status] if len(all_reports) == len(slots) == 1 else []
        # WGI order is not XInput slot order; require a single pair for Beitong.
        single_beitong = (
            len(slots) == 1 and len(all_reports) == 1
            and (all_reports[0].vid, all_reports[0].pid) == BEITONG_IDS
        )
        # The GameSir G7 Pro 8K, likewise: its Windows level is the 1000/1000 placeholder
        # and its XInput type "wired" on the dongle; the pad's own report has the level.
        single_gamesir = (
            len(slots) == 1 and len(all_reports) == 1
            and all_reports[0].vid == gamesir.VENDOR_VID
            and (gamesir.is_supported(all_reports[0].pid)
                 or (all_reports[0].pid == gamesir.XINPUT_WIRED_PID
                     and gamesir.has_supported_collection()))
        )
        # Vendor reports also identify pads whose own HID status is read below;
        # their Windows level is a placeholder, not a battery measurement.
        # The Raikiri II's own query is paired to its one XInput slot; its WGI
        # report is not in NAMED_VIDS, so the generic Xbox entry is not shown.
        single_raikiri = (
            len(slots) == 1 and len(all_reports) == 1
            and (all_reports[0].vid, all_reports[0].pid) == (raikiri.VID, raikiri.PID)
        )
        # The 8BitDo Ultimate 2's dongle is asked for the pad's level the same way:
        # only when the one slot's one Windows.Gaming.Input report is the Ultimate 2's
        # (#520). An idle dongle next to another pad never qualifies (#523 review).
        single_ultimate2 = (
            len(slots) == 1 and len(all_reports) == 1
            and (all_reports[0].vid, all_reports[0].pid)
            == (eightbitdo_ultimate2.VID, eightbitdo_ultimate2.PID)
        )
        # Same arrangement for the 3C+ dongle (#553): one slot, one WGI report.
        single_3c = (
            len(slots) == 1 and len(all_reports) == 1
            and (all_reports[0].vid, all_reports[0].pid) == (eightbitdo_3c.VID, eightbitdo_3c.PID)
        )
        # A 3C+ next to other pads (#553, test builds 1-2). Its dongle presents the pad as
        # XInput "wired"; a pad on a wireless adapter or on Bluetooth reports its battery
        # type instead. So the 3C+ is the one slot that says "wired" - a property of that
        # slot's own XInput answer, not a pairing of Windows.Gaming.Input's list with the
        # slots. Only when exactly one slot says "wired", Windows lists the 3C+ dongle with
        # a pad on it (2dc8:2069; with the pad off it is 2dc8:207d) and no other 8BitDo
        # dongle: a pad on a USB cable says "wired" too, and two "wired" slots name neither.
        # XInputGetCapabilitiesEx gave no ids on the reporter's PC, so ids cannot do this.
        multi_3c_slot, multi_3c_reading, rest_slot, rest_name = None, None, None, None
        if len(slots) > 1:
            wired = [s for s, _ in slots if slot_types.get(s) == TYPE_WIRED]
            dongles = [r for r in all_reports
                       if (r.vid, r.pid) == (eightbitdo_3c.VID, eightbitdo_3c.PID)]
            other_8bitdo = [r for r in all_reports
                            if r.vid == eightbitdo_3c.VID and (r.vid, r.pid) != (eightbitdo_3c.VID,
                                                                                eightbitdo_3c.PID)]
            if len(wired) == 1 and len(dongles) == 1 and not other_8bitdo:
                multi_3c_slot = wired[0]
                self._diag.append(f"[XInput] slot {multi_3c_slot}: the 8BitDo Ultimate 3C+ (the only "
                                  "\"wired\" slot, with its dongle connected)")
                try:
                    multi_3c_reading = eightbitdo_3c.read_connected(self._diag)
                except Exception as e:     # a broken pad path must not blind XInput
                    self._diag.append(f"[8BitDo Ultimate 3C+] {e}")
                # The other pad, when it is the only one left with the only report left, is
                # an unambiguous pair: its name only - its level stays its own slot's.
                rest = [r for r in all_reports if r not in dongles]
                others = [s for s, _ in slots if s != multi_3c_slot]
                if len(others) == 1 and len(rest) == 1 and rest[0].vid in NAMED_VIDS:
                    rest_slot, rest_name = others[0], rest[0].name or None
        reports = [r for r in all_reports if r.vid in NAMED_VIDS or r.vid == FLYDIGI_VID
                   or (single_beitong and (r.vid, r.pid) == BEITONG_IDS)]
        # A third-party Xbox-protocol pad can report a real Windows.Gaming.Input
        # percentage under its own vendor id, while XInput leaves BatteryType
        # "disconnected" (or only "medium"). With one XInput slot and one WGI
        # report the pairing is exact, so accept that report; this is the #596
        # "Xbox One Game Controller" (2c16:a2b3) reporting 70 %. A placeholder
        # (remain=full=1000) is still not a measurement.
        if not reports and len(slots) == 1 and len(all_reports) == 1:
            only = all_reports[0]
            if only.level is not None and not only.placeholder:
                reports = [only]
                self._diag.append(
                    f"[XInput] slot {slots[0][0]}: Windows.Gaming.Input report "
                    f"{only.vid:04x}:{only.pid:04x} accepted for the single controller"
                )
        # Naming only: the Ultimate 2's Windows report is a placeholder, so it never
        # reaches `reports` (its level must not be trusted); its identity still names the
        # pad. Equal counts do not pair reports with slots - with the Ultimate 2 listed
        # first and an Xbox pad in slot 0 the Xbox pad was renamed (#523 review) - so,
        # like Beitong above, only one slot with one report is an unambiguous pair.
        single_pad_name = (NAMED_PAD_IDS.get((all_reports[0].vid, all_reports[0].pid))
                           if len(slots) == 1 and len(all_reports) == 1 else None)
        if len(slots) != 1 or len(reports) != 1:
            if reports:
                self._diag.append(f"[XInput] {len(reports)} Windows.Gaming.Input report(s) for "
                                  f"{len(slots)} slot(s): identity not established; the XInput levels are used")
            reports = []
        if len(slots) > 1:
            # The HID vendor name is also global, not an identity for every slot.
            base_name, base_vid = "Gamepad", None

        # FlyDigi pads answer neither API well: over its 2.4 GHz dongle the Vader 5 Pro's
        # XInput battery type is "wired" (the dongle looks like a cable) and its
        # Windows.Gaming.Input report is the constant remain=full=1000 placeholder, so
        # both paths had nothing real (#191). The pad itself answers on its 0xFFA0
        # vendor collection - the channel SDL's driver keeps - read that. Only when one
        # pad and one slot are involved, where the pairing is exact.
        # Its vendor collection answering is not enough: the one XInput slot must be
        # that pad too. A Vader in DInput/Switch mode - or switched off - leaves its
        # dongle enumerating while the slot belongs to another pad (an Xbox pad), which
        # would then get the Vader's name and level (#216 review, @ahmedkhursheed23).
        # The slot's vendor comes from its Windows.Gaming.Input report, which a FlyDigi
        # pad sends under its own vendor id (the placeholder), so the paired report
        # identifies it. base_vid is 0x3537/0x045E/0x2DC8, so it never allows the call.
        vendor_reading = None
        if len(slots) == 1:
            only_vid = reports[0].vid if len(reports) == 1 else base_vid
            if single_raikiri:
                try:
                    vendor_reading = raikiri.read_connected(self._diag)
                except Exception as e:     # a broken vendor path must not blind XInput
                    self._diag.append(f"[Raikiri] {e}")
            elif only_vid == FLYDIGI_VID:
                try:
                    vendor_reading = flydigi.read_connected(self._diag)
                except Exception as e:     # a broken pad path must not blind XInput
                    self._diag.append(f"[Flydigi] {e}")
            elif single_beitong:
                try:
                    vendor_reading = beitong.read_connected(self._diag)
                except Exception as e:
                    self._diag.append(f"[Beitong] {e}")
            elif single_gamesir:
                try:
                    vendor_reading = gamesir.read_connected(self._diag)
                except Exception as e:
                    self._diag.append(f"[GameSir] {e}")
            elif single_ultimate2:
                try:
                    vendor_reading = eightbitdo_ultimate2.read_connected(self._diag)
                except Exception as e:     # a broken pad path must not blind XInput
                    self._diag.append(f"[8BitDo Ultimate 2] {e}")
            elif single_3c:
                try:
                    vendor_reading = eightbitdo_3c.read_connected(self._diag)
                except Exception as e:     # a broken pad path must not blind XInput
                    self._diag.append(f"[8BitDo Ultimate 3C+] {e}")

        # separately: one of them failing must not blind the other
        try:
            paths = hidlist.interface_paths()
        except Exception:
            paths = []
        try:
            bt_ids = bluetooth_ids(paths)
        except Exception:
            bt_ids = set()
        try:
            bt_only = bluetooth_only_vids(paths)
        except Exception:
            bt_only = set()
        # A game controller of one of these vendors on a Bluetooth path counts as Bluetooth
        # on its own. bluetooth_only_vids() above needs *every* interface of the vendor to be
        # on Bluetooth, so any Microsoft mouse or keyboard on USB switched it off for Xbox
        # pads - and then a pad on Bluetooth kept a second icon.
        for d in hid_devices:
            path = d.get("path") or b""
            s = path.decode("ascii", "ignore") if isinstance(path, (bytes, bytearray)) else str(path)
            if not _BT_HID.search(s.lower()):
                continue
            page, usage = d.get("usage_page") or 0, d.get("usage") or 0
            if (page == 0x0001 and usage in (0x04, 0x05)) or page >= 0xFF00:
                bt_only = bt_only | {d.get("vendor_id") or 0}

        connected = []
        vias = {}
        presentation = {}  # slot -> translation key and parameters
        charging_unknown = set()
        vader4 = flydigi_hid_present(hid_devices)
        for n, (slot, res) in enumerate(slots):
            rep = reports[n] if n < len(reports) and reports[n].level is not None else None
            if single_beitong or single_gamesir:
                if rep is not None and rep.placeholder:
                    rep = None
                if res is not None and res[1]:
                    res = None  # The dongle's wired fallback would invent 100% as well.
            if (rep is not None and rep.placeholder and not rep.charging
                    and (rep.vid == FLYDIGI_VID
                         or (vader4 and (rep.vid, rep.pid) == VADER4_IDS))):
                # remain=full=1000 is Windows' placeholder on a FlyDigi pad, not a
                # measurement: it said 100% for a Vader 4 Pro whose battery light was
                # flashing low (#191). Other vendors' 1000/1000 can be a genuinely full
                # pack, so their report stays (#216 review, @ahmedkhursheed23).
                rep = None
            if rep is None and base_vid is not None and base_vid in bt_only:
                # Windows.Gaming.Input said nothing, but every HID interface this vendor
                # has sits on a Bluetooth path: the controller is on Bluetooth, which
                # dedupe_controllers() needs to know to drop this entry in favour of the
                # Bluetooth device Windows itself reports. The XInput level is kept -
                # it is coarse but real, and better than an icon with no arc.
                vias[slot] = "bluetooth"
                self._diag.append(f"[XInput] slot {slot}: connected over Bluetooth "
                                  "(from the device paths)")
            name = single_pad_name or (rep.name if rep and rep.name else None) or base_name
            if slot == rest_slot and rest_name:
                name = rest_name
            if slot == multi_3c_slot:
                if multi_3c_reading is None:
                    self._diag.append(f"[XInput] slot {slot}: the 8BitDo pad did not answer its "
                                      "dongle (on its cable, or switched off): no level")
                    connected.append((slot, "8BitDo Ultimate 3C+", None, False,
                                      "connected, battery level not reported"))
                    presentation[slot] = ("state.unreported", {})
                    charging_unknown.add(slot)
                    continue
                self._waiting.pop(slot, None)
                if not getattr(multi_3c_reading, "charging_known", True):
                    charging_unknown.add(slot)
                if not multi_3c_reading.charging:
                    self._last[slot] = multi_3c_reading.level
                connected.append((slot, multi_3c_reading.name, multi_3c_reading.level,
                                  multi_3c_reading.charging, multi_3c_reading.approx))
                continue
            if len(slots) > 1 and res is not None and res[1]:
                # A receiver may report XInput's wired/no-battery type for a
                # wireless pad. Without a proven WGI-to-slot identity, neither
                # 100% nor a charging state can be assigned to that slot.
                connected.append((slot, name, None, False, "connected, battery level not reported"))
                presentation[slot] = ("state.unreported", {})
                charging_unknown.add(slot)
                continue
            if (single_ultimate2 or single_3c) and vendor_reading is None:
                # #520: in XInput mode the Ultimate 2 publishes its level only through
                # its dongle's vendor query. With no answer - on its cable, or switched
                # off - Windows has nothing but its 1000/1000 placeholder and XInput's
                # "wired" type, which this family's dongles also report for a pad that
                # is off and not on any cable (#110). Neither a level nor a charging
                # state can be shown, so the placeholder is never published.
                self._diag.append(f"[XInput] slot {slot}: the 8BitDo pad did not answer its "
                                  "dongle (on its cable, or switched off): no level")
                connected.append((slot, name, None, False,
                                  "connected, battery level not reported"))
                presentation[slot] = ("state.unreported", {})
                charging_unknown.add(slot)
                continue
            if vendor_reading is not None:
                # the pad's own report: level, charging state and its name
                name = vendor_reading.name
                self._waiting.pop(slot, None)
                if not getattr(vendor_reading, "charging_known", True):
                    # a level without a charging flag: "not charging" would be a guess
                    charging_unknown.add(slot)
                if not vendor_reading.charging:
                    self._last[slot] = vendor_reading.level
                connected.append((slot, name, vendor_reading.level, vendor_reading.charging,
                                  vendor_reading.approx))
                continue
            # the path test alone missed an Xbox One S (045e:02fd) whose path had no
            # Bluetooth service guid: its report (remain=100 of full=1000) then showed as
            # "10%" whenever "Windows Bluetooth devices" was off (#97, #108)
            if rep is not None and ((rep.vid, rep.pid) in bt_ids or is_xbox_bluetooth(rep.vid, rep.pid)):
                vias[slot] = "bluetooth"
                self._diag.append(f"[XInput] slot {slot}: connected over Bluetooth")
                # Over Bluetooth, Windows.Gaming.Input's report is not usable: an
                # Xbox Wireless Controller reported remain=100 full=1000 (10%) at
                # 82%. The real level comes from the Bluetooth device instead.
                # Windows does not report a Bluetooth battery for every pad, though: the
                # first Xbox One S revision (045e:02e0) on AA cells gave "no Bluetooth
                # devices found" while XInput still had its coarse level (#236). Show that
                # level rather than nothing; when Windows does have a Bluetooth reading,
                # dedupe_controllers() drops this entry in favour of it.
                if res is not None and not res[1]:
                    level, _, approx = res
                    self._last[slot] = level
                    connected.append((slot, name, level, False, f"{approx}, over Bluetooth"))
                    grade = next(word for pct, word in LEVELS.values() if pct == level)
                    presentation[slot] = ("state.approx_grade", {"level": level, "grade": grade,
                                                               "bluetooth": True})
                    continue
                connected.append((slot, name, None, False,
                                  "connected over Bluetooth; turn on \"Windows Bluetooth devices\" "
                                  "to see its battery"))
                presentation[slot] = ("state.bluetooth_hint", {})
                continue
            if rep is not None:
                if rep.status not in ("charging", "discharging", "idle"):
                    charging_unknown.add(slot)
                self._waiting.pop(slot, None)
                if not rep.charging:
                    self._last[slot] = rep.level
                connected.append((slot, name, rep.level, rep.charging, ""))
                continue
            if res is not None:
                if slot in self._waiting:
                    log.info("[XInput] slot %d battery reported after %.0f s", slot, now - self._waiting.pop(slot))
                level, charging, approx = res
                if charging and n < len(statuses) and statuses[n] == "discharging":
                    # "wired" from XInput, but Windows says the battery discharges: not
                    # on a cable, and neither API has a real level for it
                    self._diag.append(f"[XInput] slot {slot}: type wired, but Windows.Gaming.Input "
                                      "says discharging: not shown as on cable")
                    connected.append((slot, name, None, False, "connected, battery level not reported"))
                    presentation[slot] = ("state.unreported", {})
                    continue
                if not charging:
                    self._last[slot] = level
                connected.append((slot, name, level, charging, approx))
                if charging:
                    presentation[slot] = ("state.cable", {})
                else:
                    grade = next(word for pct, word in LEVELS.values() if pct == level)
                    presentation[slot] = ("state.approx_grade", {"level": level, "grade": grade})
                continue
            # connected, but neither API reports the battery (yet): show the icon
            # without an arc and re-check often for a while
            since = self._waiting.setdefault(slot, now)
            if since == now:
                log.info("[XInput] slot %d connected, battery not reported yet", slot)
            if now - since < PENDING_WINDOW:
                self.pending = True
            connected.append((slot, name, None, False, "connected, battery level not reported yet"))
            presentation[slot] = ("state.pending", {})

        out: List[DeviceStatus] = []
        # Number names only where two entries would read the same ("Gamepad 1", "Gamepad 2");
        # a pad with a name of its own keeps it as it is (#553).
        counts: Dict[str, int] = {}
        for entry in connected:
            counts[entry[1]] = counts.get(entry[1], 0) + 1
        seen: Dict[str, int] = {}
        for slot, name, level, charging, approx in connected:
            if counts[name] > 1:
                seen[name] = seen.get(name, 0) + 1
                name = f"{name} {seen[name]}"
            ui_message, ui_params = presentation.get(slot, ("", {}))
            out.append(DeviceStatus(f"xinput:{slot}", name, level, charging, True, "xinput", approx,
                                    kind="gamepad", via=vias.get(slot, ""),
                                    charging_known=slot not in charging_unknown,
                                    ui_message=ui_message, ui_params=ui_params))
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
