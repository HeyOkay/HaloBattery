"""Rapoo gaming devices that push their battery by themselves.

The older VT9 Pro receiver 24AE:185A uses a separate passive seven-byte BB
format, restored from #109's reporter USBPcap and the test-build source:
https://github.com/user-attachments/files/32778389/wireshark.capture.pcapng.gz
https://github.com/casparas123/HaloBattery/blob/d5a5a5dfc6e93b2b26719f590e7dc65f1e3e4bdb/providers/rapoo.py
The capture's ten interrupt-IN packets on endpoint 82 are all
"bb b0 42 20 03 01 64": state at index 5, percentage at index 6. State 1
means discharging, 2 charging; transition/unknown states are refused. The
test-build source records the state meanings; the capture confirms only
100% discharging. Windows collection-sized reads may add zero padding after
the seven-byte payload. This family never uses the Gen-2 07/BD parsers below.

Rapoo's own web driver at hub.rapoo.com ("RAPOO HUB - VT Generation 2 Series
Web Driver") reads the battery of every device it supports without ever asking
for it: the device pushes a status report on input report 7 and the driver's
parsers decode it. All four of its protocol parsers (Realtek 2-in-1, Telink,
Telink base and VT nRF54L) share the same layout for that report:

    byte 0: connection type (low nibble: 0 = 2.4 GHz receiver, 1 = Bluetooth,
            2 = USB) and the sensor type (high nibble)
    byte 1: DPI gear
    byte 2-3: DPI X, byte 4-5: DPI Y
    byte 6: battery state - 0 invalid, 1 on battery, 2 charging
    byte 7: battery percent 0..100
    byte 8: Bluetooth mode, byte 9-10: report rates, byte 11: config

Nothing is ever written to the devices; the vendor collections are listened on
in turn and the one that answers is remembered, exactly like the 0xBB listener
for the 2023 receivers in issue #109 (nothing about which collection carries
the report is visible before hardware runs it).

Two devices are claimed, from issue #193's diagnostics - each over the two
ids it appears under, so one icon covers both of its states:

  * the VT7 (Gen-2) mouse: 24AE:1413 (its 2.4 GHz receiver; Rapoo's own device
    map points this receiver id at the "VT7" model) and 24AE:4613, the id the
    same mouse shows up under while it sits on its charging cable (seen in the
    reporter's 2026-10-03 run: 1413 gone from the tree, 4613 present, the
    byte-identical collection shape).
  * the V700DIY-98 keyboard: 24AE:4824 ("Rapoo Gaming Keyboard", the id from
    the first dump - the keyboard was plugged in for charging then) and
    24AE:1924 ("Rapoo 2.4G Wireless Device"), the id it presents over its own
    2.4 GHz receiver in the 2026-10-03 run.

The mouse is the same generation the web driver is named for, so the push is
expected there - charging included: both ids feed the same icon, and a reading
that reports charging wins over one that does not.

The keyboard does not use the report-7 shape: its receiver pushes a 0xBD
status frame - marker 0xBD, status variant 0x01, the state byte (1 on battery,
2 charging) at index 7 and the level at index 8. That layout is read from
Rapoo's own A HUB device layer (RapooDevice.dll, the KBForV700DIY status path,
which clamps index 8 to at most 100 and publishes it as the device's
Electricity property), and the reporter's two captures carry it verbatim:
`bd 01 00 07 00 46 00 01 54 ..` - state 1, level 84 - twenty minutes apart.
Both Gen-2 shapes are accepted on the Gen-2 ids, as the vendor layer's own
receiver dispatch does. The older VT9 Pro 185A is isolated to its BB parser.

Verified on the reporter's hardware: the mouse - level and charging. The
keyboard has not answered this provider yet; the next test build is the check.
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

RAPOO_VID = 0x24AE
VT7_RECEIVER = 0x1413      # the mouse's 2.4 GHz receiver
VT9_PRO_RECEIVER = 0x185A  # older VT9 Pro, passive BB family from issue #109
VT9_PRO_CABLE = 0x418A     # ... the same mouse on its charging cable (#109)
VT9_PRO_PIDS = (VT9_PRO_RECEIVER, VT9_PRO_CABLE)
VT7_CABLE = 0x4613         # ... and the same mouse on its charging cable
V700DIY_KEYBOARD = 0x4824  # the keyboard on its cable / plugged in
V700DIY_RECEIVER = 0x1924  # ... and its own 2.4 GHz receiver
# pid -> (name, kind, the id its icon is keyed on): both states of one device
# share an icon, and a reading that reports charging wins in the merge below.
PIDS = {
    VT7_RECEIVER: ("Rapoo VT7 (Gen-2)", "mouse", VT7_RECEIVER),
    VT7_CABLE: ("Rapoo VT7 (Gen-2)", "mouse", VT7_RECEIVER),
    V700DIY_RECEIVER: ("Rapoo V700DIY-98", "keyboard", V700DIY_KEYBOARD),
    V700DIY_KEYBOARD: ("Rapoo V700DIY-98", "keyboard", V700DIY_KEYBOARD),
    0x14A9: ("Rapoo VT9 Pro V2", "mouse", 0x14A9),
    VT9_PRO_RECEIVER: ("Rapoo VT9 Pro", "mouse", VT9_PRO_RECEIVER),
    VT9_PRO_CABLE: ("Rapoo VT9 Pro", "mouse", VT9_PRO_RECEIVER),
}

VENDOR_PAGE = 0xFF00
PREFERRED_USAGES = (0x0002, 0x000E)   # the vendor collections every dump shows first
MOUSE_USAGE = (0x0001, 0x0002)        # never opened: the OS owns the pointer stream
KEYBOARD_USAGE = (0x0001, 0x0006)     # never opened: the OS owns the key stream

REPORT_ID = 0x07
STATUS_INDEX = 7                      # buffer indexes: byte 0 is the report id
LEVEL_INDEX = 8
INVALID = 0x00
ON_BATTERY = 0x01
CHARGING = 0x02

# the V700DIY-98 keyboard's receiver pushes its status on marker 0xBD variant 1:
# the state byte rides index 7 and the level index 8 (#193, measured).
BD_MARKER = 0xBD
BD_VARIANT = 0x01
BD_STATE_INDEX = 7
BD_LEVEL_INDEX = 8

READ_ATTEMPTS = 12                    # ~3 s per collection: the push comes every ~1-3 s
SWEEP_ATTEMPTS = 4                    # ~1 s for the extra candidates of a full scan: a
                                      # silent device then costs 3 s + 1 s + 1 s, not 9 s
                                      # (#215 review, @ahmedkhursheed23)
READ_TIMEOUT_MS = 250
MAX_CANDIDATES = 3                    # the dumps show this many vendor collections and up
QUIET_RESCAN_EVERY = 5                # a silent device is fully re-scanned occasionally
ASLEEP_KEEP = 300                     # s, as in the other receiver providers
VT9_PRO_ATTEMPTS = 16                # 4 s covers the observed ~3 s BB push cadence
VT9_PRO_BUFFER_LIMIT = 64            # existing read(64) caller bound, NOT a descriptor/report size
VT9_PRO_MAX_PATHS = 3                # 0002 twice + 000e; 3 x 4 s stays inside the 20 s deadline

Reading = Tuple[int, bool]


def parse_vt9pro(r) -> Optional[Reading]:
    """The old receiver's seven-byte BB/B0 push, allowing zero-only HID padding.

    The pinned test build accepts >=7 bytes. Windows HIDAPI/native reads use
    HIDP_CAPS.InputReportByteLength (the collection maximum), not the length
    of this report ID. Keep the existing read(64) caller bound and reject any
    meaningful trailing bytes; neither 32 nor 64 is a known descriptor size.
    """
    if (not isinstance(r, (bytes, bytearray, list, tuple)) or not 7 <= len(r) <= VT9_PRO_BUFFER_LIMIT
            or any(type(byte) is not int or not 0 <= byte <= 255 for byte in r)):
        return None
    if any(r[7:]):
        return None
    if r[0] != 0xBB or r[1] != 0xB0 or r[4] != 0x03:
        return None
    state, level = r[5], r[6]
    if state not in (1, 2) or not 0 <= level <= 100:
        return None
    return level, state == 2


def parse_bd(r) -> Optional[Reading]:
    """(level, charging) from the keyboard's 0xBD status push, or None.

    Marker 0xBD with status variant 1, the state byte (1 on battery, 2 charging)
    at index 7 and the level at index 8 - the layout the vendor's own device
    layer decodes (it clamps index 8 to at most 100 before publishing it as the
    Electricity property). The reporter's captures carry it verbatim:
    `bd 01 00 07 00 46 00 01 54 ..`.
    """
    if not r or len(r) <= BD_LEVEL_INDEX:
        return None
    if r[0] != BD_MARKER or r[1] != BD_VARIANT:
        return None
    state = r[BD_STATE_INDEX]
    if state not in (ON_BATTERY, CHARGING):
        return None
    level = r[BD_LEVEL_INDEX]
    if not 0 <= level <= 100:
        return None
    return level, state == CHARGING


def parse_report(r) -> Optional[Reading]:
    """(level, charging) from a battery push, or None when it is not one.

    Two shapes answer: the report-7 status the mouse pushes and the keyboard's
    0xBD status - see parse_bd.
    """
    if r and r[0] == BD_MARKER:
        return parse_bd(r)
    if not r or len(r) <= LEVEL_INDEX:
        return None
    if r[0] != REPORT_ID:
        return None
    status = r[STATUS_INDEX]
    if status not in (ON_BATTERY, CHARGING):
        return None                   # 0 = the device calls the reading invalid; not shown
    level = r[LEVEL_INDEX]
    if not 0 <= level <= 100:
        return None
    return level, status == CHARGING


def candidates(ifaces: List[dict]) -> List[dict]:
    """The collections to listen on, best first: vendor page, then the rest.

    Report 7 rides one of the device's vendor collections, but which of them
    Windows hands it out on is not known before a run, so every collection is
    a candidate except the plain mouse and keyboard ones (the OS owns those).
    The same usage listed twice is one collection; the vendor usages are kept
    in a fixed order.
    """
    def rank(d: dict) -> tuple:
        page = d.get("usage_page", 0)
        usage = d.get("usage", 0)
        if page == VENDOR_PAGE and usage in PREFERRED_USAGES:
            return (0, PREFERRED_USAGES.index(usage))
        if page == VENDOR_PAGE:
            return (1, 0)
        return (2, 0)

    seen = set()
    out = []
    for d in ifaces:
        if (d.get("usage_page"), d.get("usage")) in (MOUSE_USAGE, KEYBOARD_USAGE):
            continue
        key = (d.get("usage_page"), d.get("usage"))
        if key in seen:
            continue
        seen.add(key)
        out.append(d)
    return sorted(out, key=rank)


def vt9pro_candidates(ifaces: List[dict], pid: int) -> List[dict]:
    """The VT9 Pro's vendor collections by path, never folded by usage.

    Windows lists ff00:0002 twice on the #109 receiver, as two top-level
    collections with their own paths. The push rides one of them, and which one
    is not visible before a run: test build 2 opened every path and read the
    level, while folding the duplicate usage lost it again. Keep one entry per
    exact path and order the two known usages as before.
    """
    mine: List[dict] = []
    seen = set()
    for d in ifaces:
        if (d.get("product_id") != pid
                or d.get("vendor_id", RAPOO_VID) != RAPOO_VID
                or d.get("interface_number") != 1
                or d.get("usage_page") != VENDOR_PAGE
                or d.get("usage") not in PREFERRED_USAGES):
            continue
        path = d.get("path")
        if path in seen:
            continue
        seen.add(path)
        mine.append(d)
    return sorted(mine, key=lambda d: PREFERRED_USAGES.index(d["usage"]))


class RapooProvider(Provider):
    name = "rapoo"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Dict[str, Tuple[int, bool, float]] = {}
        self._chosen: Dict[int, bytes] = {}
        self._quiet: Dict[int, int] = {}
        self._meta: Dict[str, Tuple[str, str]] = {}            # key -> (name, kind)

    def _listen(self, path: bytes, attempts: int = READ_ATTEMPTS, *, parser=parse_report) -> Optional[Reading]:
        """Read what the device pushes; nothing is ever sent."""
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"    open: {e}")
            return None
        try:
            for _ in range(attempts):
                r = dev.read(64, READ_TIMEOUT_MS)
                if not r:
                    continue              # quiet until the next push
                reading = parser(r)
                self._diag.append(f"    report: {hexdump(r, 12)}"
                                  + ("" if reading else "  (not a battery shape)"))
                if reading is not None:
                    return reading
                time.sleep(0.02)
            self._diag.append(f"    nothing in ~{attempts * READ_TIMEOUT_MS / 1000:.1f} s "
                              "(device off, or another collection)")
            return None
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"    read error: {e}")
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
            infos = hidlist.enumerate(RAPOO_VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(rapoo): %s", e)
            return []
        found: Dict[str, List[Tuple[int, bool, str, str]]] = {}   # key -> readings
        cable_seen = False
        receiver_seen = False
        vt9_heard: Dict[int, Tuple[int, bool]] = {}   # VT9 Pro pid -> its own reading
        for pid, (name, kind, logical) in PIDS.items():
            if pid in VT9_PRO_PIDS:
                mine = vt9pro_candidates(infos, pid)
            else:
                mine = [d for d in infos if d["product_id"] == pid]
            if pid == VT9_PRO_CABLE:
                cable_seen = bool(mine)
            if pid == VT9_PRO_RECEIVER:
                receiver_seen = bool(mine)
            if not mine:
                if pid == VT9_PRO_RECEIVER:
                    self._last.pop(f"rapoo:{logical:04x}", None)
                    self._chosen.pop(pid, None)
                    self._quiet.pop(pid, None)
                continue
            key = f"rapoo:{logical:04x}"
            self._meta[key] = (name, kind)
            self._diag.append(f"[Rapoo] pid={pid:04x} '{name}' "
                              f"'{(mine[0].get('product_string') or '').strip()}'")
            order = mine if pid in VT9_PRO_PIDS else candidates(mine)
            if self._chosen.get(pid):
                order = sorted(order, key=lambda d: d["path"] != self._chosen[pid])
            # a device that has stayed silent is listened on its first candidate
            # only, and fully re-scanned every few polls in case it moved
            quiet = self._quiet.get(pid, 0)
            deep = self._chosen.get(pid) is None and (
                quiet == 0 or quiet % QUIET_RESCAN_EVERY == 0)
            max_candidates = VT9_PRO_MAX_PATHS if pid in VT9_PRO_PIDS else MAX_CANDIDATES
            budget = order[:max_candidates] if deep else order[:1]
            got = None
            for n, d in enumerate(budget):
                self._diag.append(f"  listening on iface={d.get('interface_number')} "
                                  f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
                # The first candidate is the one that carries the pushes, and it gets the
                # full window (one push period); the extra candidates of a full scan only
                # a short one - they are a fallback for a device that moved.
                if pid in VT9_PRO_PIDS:
                    got = self._listen(d["path"], VT9_PRO_ATTEMPTS, parser=parse_vt9pro)
                else:
                    got = self._listen(d["path"],
                                       READ_ATTEMPTS if n == 0 else SWEEP_ATTEMPTS)
                if got is not None:
                    self._chosen[pid] = d["path"]
                    break
            if got is not None:
                self._quiet[pid] = 0
                if pid in VT9_PRO_PIDS:
                    vt9_heard[pid] = (got[0], got[1])
                found.setdefault(key, []).append((got[0], got[1], name, kind))
                continue
            self._quiet[pid] = quiet + 1
            self._diag.append("  nothing heard; keeping the last level, greyed out"
                              if self._last.get(key) else
                              "  nothing heard yet and no earlier level")

        # The charging cable enumerates as 418a and may push nothing at all: its
        # presence is the charging signal, as the wired id is on the other models.
        vt9_key = f"rapoo:{VT9_PRO_RECEIVER:04x}"
        # Presence is only the fallback: when the cable itself sends a valid frame, its
        # own level and state win over the receiver's (review on #685).
        if cable_seen:
            meta = self._meta.get(vt9_key, ("Rapoo VT9 Pro", "mouse"))
            if VT9_PRO_CABLE in vt9_heard:
                level, charging = vt9_heard[VT9_PRO_CABLE]
                found[vt9_key] = [(level, charging, meta[0], meta[1])]
                self._diag.append(f"[Rapoo] 418a on the cable answered: {level}%"
                                  f"{' charging' if charging else ', not charging'}")
            elif VT9_PRO_RECEIVER in vt9_heard:
                level = vt9_heard[VT9_PRO_RECEIVER][0]
                found[vt9_key] = [(level, True, meta[0], meta[1])]
                self._diag.append("[Rapoo] 418a on the cable, silent: charging")
            else:
                meta = self._meta.get(vt9_key, ("Rapoo VT9 Pro", "mouse"))
                last = self._last.get(vt9_key)
                found[vt9_key] = [(last[0] if last else None, True, meta[0], meta[1])]
                self._diag.append("[Rapoo] 418a on the cable: charging"
                                  + (" with the last level" if last else ", no level yet"))

        out: List[DeviceStatus] = []
        for key, readings in found.items():
            # one device over two ids: a reading that reports charging wins
            # over one that does not (a charging cable beats a stale receiver)
            readings.sort(key=lambda r: (not r[1],))
            level, charging, name, kind = readings[0]
            if level is not None:
                self._last[key] = (level, charging, time.time())
            out.append(DeviceStatus(key, name, level, charging, True, "rapoo",
                                    kind=kind))
        # silent: a receiver cannot tell a switched-off mouse from one that went
        # to sleep a few seconds ago, so keep the last value greyed out for a while.
        # A silent device also cannot confirm a charger: the last reading may have
        # come from the charging cable, and keeping its charging flag showed
        # "charging (last known value, device asleep)" after the cable was removed
        # (#109, test build 4). The cable id's presence is the charging signal.
        # The VT9 Pro's receiver only forwards a frame while the mouse is awake, so
        # its last level is kept for as long as the receiver itself is plugged in
        # (unplugging it clears the cache above) - expiring it after five minutes
        # made the icon vanish while the mouse was simply idle (#109, test build 5).
        now = time.time()
        for key, last in self._last.items():
            if key in found:
                continue
            if key == vt9_key:
                if not receiver_seen:
                    continue
            elif now - last[2] >= ASLEEP_KEEP:
                continue
            name, kind = self._meta.get(key, ("Rapoo device", "mouse"))
            # A mouse that stopped answering is asleep or off, not on a charger:
            # its last reading keeps the level, never the charging flag (#109).
            out.append(DeviceStatus(key, name, last[0], False, False, "rapoo",
                                    kind=kind, asleep=True, wake_on_input=True))
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
