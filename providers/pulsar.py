"""Pulsar, ATK, VXE, Hitscan and Redragon wireless mice over USB/HID, without software.

Protocol from andrewrabert/python-pulsar-mouse-tool, which also backs the
"HID: pulsar" driver in review for the Linux kernel and lists these ids:

  * 3554:f508  Pulsar X2 V2 Mini (1 kHz dongle)      3554:f507  the same mouse on the cable
  * 3554:f58f  ATK VXE R1 SE+ (wired)                373b:1085  ATK VXE R1 SE+ (2.4 GHz)
  * 373b:11b6  ATK A9 Ultimate (wired)               373b:11d9  ATK A9 Ultimate (2.4 GHz dongle)
  * 3554:f58a  VXE R1 Pro Max (1 kHz dongle, #87)    3554:f58c  the same mouse on its cable
                                                     373b:1273  the same, on some units
  * 3710:5406  Pulsar X2 CrazyLight Mini (2.4 GHz)   3710:3414  the same mouse on the cable
  * 3710:3510  Pulsar X2N CrazyLight on its cable (see the ReadCIDMID note below)
  * the Kysona M600 and the VXE Dragonfly R1 Pro use the same protocol (their ids are
    not in the tool, so they are not claimed here).

G-Wolves' shared 8K receiver (33e4:3854) is claimed from its owner's own probe (#82,
#297): the power query below, sent to its ff02:0002 collection, got the reply
08 04 00 00 00 02 50 00 0f ad .. 3b (80 %, not charging, 4013 mV, valid checksum).
G-Wolves' web driver lists this receiver for its feature-report exchange
(providers/gwolves.py), but this unit has no collection with that feature report.

The cable id (3554:f58c) is claimed too, from the reporter's second report in #87: the
wired mouse lists the same eight collections as the receiver, and the panel below reads it
with the same command 0x04 frame. Both transports are confirmed on that reporter's
hardware - the receiver read the mouse's level, and on the cable the level agreed with
ATK's own panel (hub.atk.pro) and the charging flag followed the cable.

Some R1 Pro Max units enumerate on their cable under ATK's vendor id instead, as
373b:1273 ('compx' / 'VXE R1 PRO MAX'), while their receiver is still 3554:f58a. It
lists the same eight collections (ff02:0002 on interface 1) and, read on hardware,
answered the same command 0x04 frame with a valid checksum: 08 04 00 00 00 02 28 01
0e c7 .. 49 (40 %, on the cable, 3783 mV), with the receiver quiet meanwhile.
Either cable id is reported under its receiver's key (RECEIVER_OF): it is one
mouse, so it is one icon, which turns to charging on the cable and back when the
cable is out. Two keys made the app show both for a whole poll interval on each plug
and unplug, as it keeps a device that vanished until a full poll confirms it gone.
The old cable keys are offered as aliases (legacy_key_aliases), so a name, a hidden
choice or the history saved under them moves to the receiver's key.

The ATK and Compx builds are also handled by the OpenMouse project's ATK/VXE panel
(@openmouse/protocol, drivers/atk): it lists 3554:f58a for the R1 Pro Max receiver
and 3554:f58c for the same mouse on its cable, and reads the battery with command
0x04, taking the level, the flag and the millivolts from the same three places this
file does. It also opens the collection with usage page 0xFF02 and usage 0x0002,
which is why that one is preferred below.

The same 17-byte framing is in G-Wolves' own web driver (mouse.xyz), which also handles
these Compx-based receivers: its get_Crc() is 0x55 minus the sum of the first fifteen
payload bytes, the result goes in byte 15, and the frame is sent with sendReport(8, ...) -
so the frame on the wire sums to 0x55, the rule this file uses. (Its battery read is for
the G-Wolves protocol; the level offsets here rest on the two sources above.)

The Hitscan Hyperlight speaks the same frame, on the same kind of vendor collection
(ff02:0002): sopparus/hitscan-battery mapped it from USBPcap captures of Hitscan Utility
1.0.2 in both cable (3770:0100) and receiver (3770:0200) mode, and Hitscan Utility's
own configuration (Wireless8_PID = MDMwMA== in Sys64/usersetting/Config.ini from
hitscan.com/download) confirms the 8K receiver (3770:0300), verified on hardware in
#158. It reads it with a plain
write()/read(), command 0x04, the level in byte 6, the flag in byte 7, checksum 0x55 minus
the sum. Its notes left byte 8 and byte 9 unresolved; across its captures those read
0x1129 (4393 mV) while charging and 0x1073 (4211 mV) on battery - the big-endian millivolt
field this file already reads. Its own warning also applies: the vendor application's
battery indicator is broken (it showed 100 % while the device answered 75), so the raw
byte is the truth, which is what this file reports.

A mouse that is idle stops answering - the receiver goes quiet a few seconds after the
last movement, and the wired collection does the same while the mouse sits on its
cable - so a silent poll is a normal state and not a device that went away. The last
reading is kept greyed out for as long as the mouse's receiver stays in the USB tree,
however long the mouse sleeps, and it refreshes at the first poll the mouse answers
again; only a receiver that leaves the tree drops the device, icon included. #87
first showed the icon vanishing around the mouse's cable, then that after the mouse's
own deep stop-mode (10-15 idle minutes) the reading took a long time to come back; a
later screen-off report showed that dropping the icon also cost it its tray position
(Windows puts a re-created icon at a new spot), so the greyed value no longer
expires on a timer.

The Redragon M991 (#183) speaks the same stack: vendor id 0x3554 is Compx's ODM
id, shared across ATK/VXE, GravaStar, Lamzu's Atlantis generation, Teevolution/VGN
and the Pulsar receivers - the OpenMouse package documents them as one report-8
framing - and the reporter's dump lists the same collection shape as the R1 Pro Max
receiver, ff02:0002 included. Both of his transports are confirmed on hardware: the
receiver showed the level (95 %, matching his own software) and, after the cable fix,
the icon switches to the wired mouse with the charging ring at the same level while
the cable is in, and returns to the receiver's reading when it is unplugged. On its
cable the mouse appears as 3554:f55e ('3-mode mouse') and is claimed the way the
R1 Pro Max cable id is: it lists the same vendor collections (the charging dump adds
ff05:0000) and answers the same command 0x04 frame, which is where the charging flag
comes from - on the cable the mouse leaves the 2.4 GHz link and the receiver goes
quiet, so without the wired id the icon simply disappeared (#183).

The same receiver also carries the Redragon K1NG Max (M918) (#197), and it answers
the same frames: both the level and the charging flag come through the receiver
itself while its cable is in (45 % wireless and 100 % charging, both on the
reporter's hardware), so this row's name now covers both mice.

Frames are 17 bytes, big-endian, report id 0x08:

    [0] 0x08      header, which is also the report id
    [1] command   0x04 = power details
    [2..15]        arguments, zero for a power query
    [16] checksum 0x55 - the sum of bytes 0..15, mod 256

A power reply carries the level in byte 6, the power flag in byte 7 (the mouse is on
its cable) and millivolts big-endian in bytes 8-9. The same endpoint also pushes
events (command 0x0a), so a reply is only accepted when the header and the checksum
both check out, the command is the one we asked for, and the level is 0..100.

Additional measured CompX IDs: Scyrox 3554:F5F7/F5F6 (#182), ATK A9 SE
373B:10C9 (#347), Lamzu Atlantis V2 3554:F50D (#408), Cougar Revenger Pro
3554:F5DF/F5DE/F5DC (#354), Zaopin Z2 4K 3554:F526/F527.
Dark Project ME5 Pro's 8K receiver (3554:F5BC) and USB cable (3554:FB2D)
use the same power query on ff02:0002, as measured in
https://github.com/Nuitfanee/ClickSync/issues/13 and a-simeshin/compx-pair's docs/protocol.md.
ferloom/Wireless-Device-Battery-Monitor PR #703 has the captured replies and
checks for an echoed request before decoding the battery and its charging flag.
Pulsar X2 V3 Mini uses the Sonix feature protocol from jonkristian/pulsar-x3-python
(#213). NK NANO 373B:1216 is dispatched separately to atk_bitmouse (#350).

Pulsar's 8K Dongle Gen.2 (3710:5406) is shared by its XS-1 generation, so the mouse is
asked for its model: command 0x10 in the same frame, which DenzoNL/lamzuctl lists as
"16 | ReadCIDMID | Read CID/MID" (PROTOCOL.md line 933, commit 3921b2c). The reply
layout is from the hardware capture below: status 0 in byte 2, the customer id in byte 6
and the model id in byte 7. The name table, and the rule that a name is entry
(model id - 1) under the customer id, are from Pulsar's web driver (bbb.pulsar.gg/cMouse);
providers/pulsar_models.py holds the table. It is a read, asked once per receiver after a valid power reply.
Confirmed on an X2N CrazyLight Mini through the dongle and on its cable (3710:3510,
which lists the same ff02:0002 collection): both answered
08 10 00 00 00 03 57 1a e4 00 .. e5 (customer 87, model 26), and the cable's power
reply carried the charging flag. The same exchange is in
krisgfx9/Wireless-Device-Battery-Monitor, src/drivers/kysona.cpp (its PR #4096).

Pulsar's LED 8K Dongle Gen.2 (3710:5502, "Pulsar LED 8K Dongle"; it ships with the X2
CrazyLight Medium in #660) is read and named the same way. Pulsar's own web driver
(bbb.pulsar.gg/cMouse, cfg.json v1.3.14) lists 0x5502 next to 0x5406 in its one
wireless-mouse id list, served by the same code (BatteryLevel = command 4, checksum
0x55 minus the sum), and the dongle exposes the same 17-byte ff02:0002 collection on
interface 1 (#660's diagnostics; BatteryHub's device request ferloom#436 lists the
same layout). On hardware in #660 the dongle answered while the mouse ran on
battery, and went quiet once the mouse was on its USB cable: the mouse then enumerates
by itself as 3710:3524 ('X2 CrazyLight Medium', the same ff02:0002 collection on
interface 1), an id in the same web driver's wired-mouse list, so it is read there and
reported under the dongle's key (RECEIVER_OF), like the other cables.

While these two charge, the level byte follows the raised charging voltage (#660:
90 % on a power bank while Pulsar's driver showed 64-65 %). Pulsar's driver
(app.js, the batteryOptimize path behind BatteryLevel) shows a smoothed level then:
it starts from the last level it showed, kept for up to 30 minutes and allowed to
drift by no more than 0.028 %/s up or 0.014 %/s down from it, then climbs one point
per 10-second tick only while the voltage level (the same 21-step table as
ME5_VOLTAGES) is more than 10 points above it, and one point a minute (its T()
timer) once it is at 85 % with the voltage level at 95 % or more. Me5Charge below is
that same routine, read from Dark Project's HIDUsb.dll, where that last step takes
5 minutes; these two ids use it with Pulsar's minute, on either transport, starting from the last reading taken on
battery (pulsar_charge_start).

Without such a reading - Halo started while the mouse was already charging, or the last
battery reading is over 30 minutes old - Pulsar's driver starts from the voltage level,
which reads about 99 % on the charger (#660: 99 % in Halo, 89 % in Pulsar's software
once unplugged). Halo shows these two ids as charging with no percentage then, until a
level has been read off the charger.

Off the charger Pulsar's driver does not show the mouse's level byte either, which
moves in 5 % steps (#660: 95 % in Halo's test build 3 while Pulsar showed 88 %). It
shows its voltage level (app.js P(), pulsar_voltage_level) and lets the shown number
only fall, one point per 10-second tick (its $() timer) while the voltage level is
below it; on battery it never climbs. It starts from the number it showed last (the
same 30-minute R() rule as a charge), carries on from the charge's level after
unplugging, drops to 0 when the level byte says 0 and, once per discharge, to 15
when the byte reaches 15 or less (M()). The shown number is also what a later charge
starts from. These two ids are shown that way (PulsarBattery).
"""
from __future__ import annotations

import ctypes
import sys
import time
from bisect import bisect_right
from typing import Dict, List, Optional, Tuple

import hid

from . import atk_bitmouse, hidlist
from .base import DeviceStatus, Provider, hexdump, log
from .pulsar_models import model_name
from .compx import (CHECKSUM_BASE, CMD_POWER, CONTROL_USAGE, PAYLOAD_HEADER, PAYLOAD_LEN,
                    POWER_INDEX, LEVEL_INDEX, VOLTAGE_SLICE, READ_ATTEMPTS, READ_TIMEOUT_MS,
                    checksum, make_request, output_length, parse_power, set_output_query,
                    voltage_mv)

# dongkid/g49-web-control at da76cef7822741421a7612f1db4bbdb18d199dfd:
# js/protocol.js lines 48-79, 581-603 and js/mouse-api.js lines 164-185.
# Same report-8 command 04 and checksum. WebHID filters FF04, but on Windows
# only FF02:0002 carries report 8 (17-byte input/output); FF04 is feature-only.
REDRAGON_4K_PIDS = frozenset((0xF54C, 0xF54F, 0xF55F, 0xF54E))
REDRAGON_REFRESH = 15.0   # seconds; see docs/protocols.md, receiver power-cycle refresh

CONTROL_INTERFACE = 1           # the tool reads its 17-byte replies on interface 1
FLUSH_TIMEOUT_MS = 30

CMD_MODEL = 0x10
MODEL_STATUS_INDEX = 2
MODEL_LENGTH_INDEX = 5
MODEL_CID_INDEX = 6
MODEL_MID_INDEX = 7
# Pulsar ids (vendor 0x3710) whose mouse is asked for its model, and how it is connected
MODEL_PIDS = {0x5406: "2.4 GHz", 0x5502: "2.4 GHz", 0x3510: "wired", 0x3524: "wired"}
# ids whose level is smoothed while charging the way Pulsar's driver does (docstring)
PULSAR_SMOOTHED = frozenset({(0x3710, 0x5502), (0x3710, 0x3524)})
PULSAR_ANCHOR_S = 1800          # app.js R(): an older reading is not a starting point
CABLE_TEXT = "on cable, charging"

# This 8K dongle rejects WriteFile on its vendor collection and only answers
# HID SET_REPORT, so it takes the path in compx.set_output_query().
SET_REPORT_PIDS = {(0x373B, 0x1278)}

# The same mouse on its cable is a different id with the same collection. It is
# tried on the normal write first; if that is refused, SET_REPORT is tried too.
SET_REPORT_FALLBACK_PIDS = {(0x373B, 0x12A7)}

SONIX_VID = 0x3710
SONIX_PIDS = {
    # the receiver names itself "1K Dongle" and ships with more than one mouse: the
    # X2 V3 (BatteryHub) and the Xlite V4 (#668, level and charging confirmed)
    0x5402: ("Pulsar mouse (1K Dongle)", False),
    0x5403: ("Pulsar X2 V3 Mini (8K wireless)", False),
    0x3402: ("Pulsar X2 V3 Mini (wired)", True),
    0x3406: ("Pulsar X2 V3 eS (wired)", True),
    0x5404: ("Pulsar Feinmann FO1 (8K receiver)", False),
}
SONIX_INTERFACE = 3
SONIX_WIRE_LEN = 64
SONIX_REPORT_LEN = 65          # hidapi report id + the 64-byte USB control payload
SONIX_BATTERY_COMMAND = (0x08, 0x81, 0x01)
SONIX_CHARGING_COMMAND = (0x08, 0x83, 0x01)
SONIX_LEVEL_INDEX = 7          # wire byte 6, shifted by hidapi's report-id byte

# The PRO Dongle and the wired ZYWOO mouse use the B4 status mailbox, not the
# Sonix feature report. Their 65-byte Generic Desktop collection answers
# `b4` with [b4][percent][..][..][84/85][40][charging].
B4_PIDS = {
    0x5405: ("Pulsar PRO Dongle (ZYWOO)", False),
    0x7401: ("Pulsar ZYWOO The Chosen X", True),
}
B4_MARKER = 0xB4
B4_TAIL = 0x40


# vendor id -> product ids
PIDS: Dict[int, Dict[int, str]] = {
    0x3554: {
        0xF5F7: "Scyrox 8K Dongle",
        0xF5F6: "Scyrox (wired)",
        0xF5DF: "Cougar Revenger Pro 4K",
        0xF5DE: "Cougar Revenger Pro 4K (wired)",
        0xF5DC: "Cougar Revenger Pro (2.4 GHz)",
        0xF508: "Pulsar X2 V2 Mini (wireless)",
        0xF50D: "Lamzu Atlantis V2 (2.4 GHz)",
        0xF507: "Pulsar X2 V2 Mini (wired)",
        0xF58F: "ATK VXE R1 SE+ (wired)",
        0xF58A: "VXE R1 Pro / R1 Pro Max (2.4 GHz)",
        0xF58C: "VXE R1 Pro Max (wired)",
        0xF5BC: "Dark Project ME5 Pro (8K receiver)",
        0xFB2D: "Dark Project ME5 Pro (wired)",
        0xF505: "VGN Dragonfly 4K (receiver)",
        0xF506: "VGN Dragonfly 4K (wired)",
        0xF5D5: "Redragon M991 / K1NG Max (2.4 GHz)",
        0xF55D: "Redragon M916 Pro / M913 (2.4 GHz)",
        0xF54C: "Redragon M916 Pro 4K (1K receiver)",
        0xF54F: "Redragon M916 Pro 4K (4K receiver)",
        0xF55F: "Redragon M916 Pro 4K (alternate 4K receiver)",
        0xF54E: "Redragon M916 Pro 4K (wired)",
        0xF55E: "Redragon M991 (wired)",
        0xFA09: "Compx 2.4 GHz keyboard",
        0xF520: "Teevolution Terra Pro (1K receiver)",
        0xF523: "Teevolution Terra Pro (2.4 GHz)",
        0xF526: "Zaopin Z2 4K (wired)",
        0xF527: "Zaopin Z2 4K (2.4 GHz)",
    },
    0x35BB: {
        0xD3FA: "HECATE mouse (wired)",
        0xD3FC: "HECATE mouse (wired)",
        0xD3FD: "HECATE mouse (wired)",
    },
    0x1B1C: {
        0x2B2A: "Corsair Sabre v2 Pro Ultralight",
    },
    0x373B: {
        0x11B6: "ATK A9 Ultimate (wired)",
        0x11D9: "ATK A9 Ultimate (2.4 GHz dongle)",
        0x10C9: "ATK A9 SE (2.4 GHz)",
        0x1085: "ATK VXE R1 SE+ (2.4 GHz)",
        0x101A: "ATK X1 Pro (2.4 GHz)",
        0x101B: "ATK Fire X 8K (2.4 GHz dongle)",
        # the R1 Pro Max on its cable as some units enumerate it ('VXE R1 PRO MAX'):
        # the same collections as 3554:f58c, read on hardware (docstring)
        0x1273: "VXE R1 Pro Max (wired)",
        # 8K Compx dongle, shared by the F1 V3 Ultimate+ and the A9 Air+. Its
        # firmware refuses the interrupt-OUT write, so it goes through SET_REPORT.
        0x1278: "ATK F1 V3 Ultimate+ (2.4 GHz)",
        0x12A7: "ATK F1 V3 Ultimate+ (wired)",
    },
    0x3770: {
        0x0300: "Hitscan Hyperlight (8K receiver)",
        0x0200: "Hitscan Hyperlight (2.4 GHz)",
        0x0100: "Hitscan Hyperlight (wired)",
    },
    0x3710: {
        0x5406: "Pulsar X2 CrazyLight Mini (2.4 GHz)",
        0x5502: "Pulsar mouse (LED 8K Dongle)",   # #660; named by the model reply
        0x3414: "Pulsar X2 CrazyLight Mini (wired)",
        0x3510: "Pulsar X2N CrazyLight (wired)",
        0x3524: "Pulsar X2 CrazyLight Medium (wired)",   # #660, the LED 8K Dongle's mouse
    },
    # G-Wolves' shared 8K receiver: the WARG's owner ran the read-only probe from #82
    # on his unit (#297). This frame on ff02:0002 got a valid power reply (80 %, 4013
    # mV); the receiver has no 64-byte feature report, so gwolves.py sends nothing to it.
    0x33E4: {
        0x3854: "G-Wolves mouse (8K receiver)",
    },
}

# cable key -> its receiver's key: one mouse on either transport, reported under the
# receiver's key so the tray keeps one icon across a plug or unplug (docstring)
RECEIVER_OF: Dict[str, str] = {"pulsar:3554f58c": "pulsar:3554f58a",
                               "pulsar:373b1273": "pulsar:3554f58a",
                               "pulsar:3554fb2d": "pulsar:3554f5bc",
                               "pulsar:37103524": "pulsar:37105502"}

# ids whose pictogram is not a mouse: the Compx exchange is shared with keyboards,
# and the AULA F75's receiver publishes the same ff02:0002 collection (#247)
KINDS: Dict[Tuple[int, int], str] = {(0x3554, 0xFA09): "keyboard",
                                     (0x3554, 0xF520): "mouse",
                                     (0x3554, 0xF523): "mouse",
                                     (0x1B1C, 0x2B2A): "mouse"}


# Default 5%-step table and interpolation from the installed Dark Project ME5 Pro
# HIDUsb.dll 1.0.0.32, RVAs 0x5e78 and 0x61c0.
ME5_VOLTAGES = (3050, 3420, 3480, 3540, 3600, 3660, 3720, 3760, 3800, 3840, 3880,
                3920, 3940, 3960, 3980, 4000, 4020, 4040, 4060, 4080, 4110)


def me5_voltage_level(mv: int) -> int:
    band = bisect_right(ME5_VOLTAGES, mv) - 1
    if band == len(ME5_VOLTAGES) - 1:
        return 100
    if band < 0:
        return 1
    lower, upper = ME5_VOLTAGES[band:band + 2]
    level = band * 5 + (mv - lower) // ((upper - lower) // 5)
    # HIDUsb.dll 1.0.0.32 (0x624a-0x6254) increments interpolated results of 0 and 15.
    return level + 1 if level in (0, 15) else level


def me5_display_level(raw: int, charging: bool, mv: Optional[int]) -> int:
    """Single-report estimate when the start of the charge was not observed."""
    if not charging:
        return raw
    if raw < 95 or mv is None or not 2500 <= mv <= 4500:
        return min(raw, 99)
    voltage_level = me5_voltage_level(mv)
    if raw == 100 and voltage_level == 100:
        return 100
    return min(99, max(raw, voltage_level))


def me5_awake_seconds() -> Optional[float]:
    """Use time spent awake for the driver's charging timer, including long poll intervals."""
    if sys.platform == "win32":
        ticks = ctypes.c_ulonglong()
        if not ctypes.windll.kernel32.QueryUnbiasedInterruptTime(ctypes.byref(ticks)):
            return None
        return ticks.value / 10_000_000
    return time.monotonic()


class Me5Charge:
    """Track one wired charge. A rise in voltage on plug-in is almost immediate."""

    def __init__(self, level: int, now: float, slow_s: float = 300):
        self.level = level
        self.next_tick: Optional[float] = now + 10
        self.slow_s = slow_s        # the step from 85 %: HIDUsb.dll 300 s, Pulsar app.js 60 s

    def update(self, raw: int, mv: Optional[int], now: float) -> int:
        # HIDUsb.dll 1.0.0.32, 0x6425-0x648e. Account for elapsed ticks, so the
        # percentage advances at the same rate for slow and fast tray polling.
        # After a missed report or a gap longer than any supported poll interval,
        # resume from the last estimate without replaying unobserved ticks.
        if self.next_tick is None or now - self.next_tick > 7200:
            self.next_tick = now + 10
        valid_mv = mv is not None and 2500 <= mv <= 4500
        if raw == 100 and valid_mv and mv >= ME5_VOLTAGES[-1]:
            self.level = 100
            self.next_tick = now + 10
            return 100
        self.level = min(99, self.level)
        target = me5_voltage_level(mv) if valid_mv else raw
        while self.next_tick <= now:
            slow = target >= 95 and self.level >= 85
            if slow or target - self.level > 10:
                self.level = min(99, self.level + 1)
            self.next_tick += self.slow_s if slow else 10
        return self.level


def pulsar_voltage_level(mv: int, charging: bool = False) -> int:
    """app.js P(voltage, charging): the 21-step table, 5 points per step, interpolated.

    app.js leaves a voltage exactly equal to the top entry (4110 mV) at 0 (no entry
    above it is found); it is treated as the top here."""
    if mv >= ME5_VOLTAGES[-1]:
        return 99 if charging else 100
    upper = bisect_right(ME5_VOLTAGES, mv)
    if upper == 0:
        level = 0.0
    else:
        step = (ME5_VOLTAGES[upper] - ME5_VOLTAGES[upper - 1]) / 5
        level = (mv - ME5_VOLTAGES[upper - 1]) / step + 5 * (upper - 1)
    if level in (0, 15):
        level += 1
    return int(level + 0.5)                     # Math.round for non-negative values


class PulsarBattery:
    """The number Pulsar's driver shows off the charger (docstring): it only falls,
    one point per 10-second tick, towards the voltage level."""

    def __init__(self, level: int, now: float):
        self.level = level
        self.next_tick: Optional[float] = now + 10
        self.snapped_15 = False
        self.seen = now                         # the last live sample it was fed

    def update(self, raw: int, mv: Optional[int], now: float) -> int:
        self.seen = now
        valid_mv = mv is not None and 2500 <= mv <= 4500
        target = pulsar_voltage_level(mv) if valid_mv else raw
        if self.next_tick is None or now - self.next_tick > 7200:
            self.next_tick = now + 10           # resume without replaying a long gap
        while self.next_tick <= now:
            if target < self.level and self.level > 0:
                self.level -= 1
            self.next_tick += 10
        if raw == 0:
            self.level = 0
        elif raw <= 15 and self.level >= 15 and not self.snapped_15:
            self.snapped_15 = True
            self.level = 15
        return self.level


def pulsar_charge_start(anchor: Optional[Tuple[float, int]], target: int,
                        now: float) -> Optional[int]:
    """The level a charge starts from: app.js R(stored, current, seconds since stored).

    None when there is no usable reading on battery: app.js would start from the
    voltage level, which the charger lifts to about 99 % (docstring)."""
    if anchor is None:
        return None
    elapsed = now - anchor[0]
    if elapsed < 0 or elapsed > PULSAR_ANCHOR_S:
        return None
    stored = anchor[1]
    if elapsed < 60:
        return stored
    upper = min(100.0, stored + 0.028 * elapsed)
    lower = max(0.0, stored - 0.014 * elapsed)
    return round(upper if target > upper else lower if target < lower else stored)


def parse_me5_power(r) -> Optional[Tuple[int, bool]]:
    power = parse_power(r)
    if power is None or r[POWER_INDEX] not in (0, 1) or list(r[:PAYLOAD_LEN]) == make_request():
        return None
    return power


def make_model_request() -> List[int]:
    frame = [PAYLOAD_HEADER, CMD_MODEL] + [0x00] * (PAYLOAD_LEN - 3)
    frame.append(checksum(frame))
    return frame


def parse_model(r) -> Optional[Tuple[int, int]]:
    """Customer id and model id from a valid ReadCIDMID reply."""
    if not r or len(r) < PAYLOAD_LEN:
        return None
    frame = list(r[:PAYLOAD_LEN])
    if frame[0] != PAYLOAD_HEADER or frame[1] != CMD_MODEL:
        return None
    if frame[PAYLOAD_LEN - 1] != checksum(frame[:PAYLOAD_LEN - 1]):
        return None
    if frame[MODEL_STATUS_INDEX] != 0 or frame[MODEL_LENGTH_INDEX] < 2:
        return None
    return frame[MODEL_CID_INDEX], frame[MODEL_MID_INDEX]


def make_sonix_request(command=SONIX_BATTERY_COMMAND) -> List[int]:
    """hidapi form of the X2 V3's 64-byte report-0 feature request.

    The first zero is hidapi's report id; the second starts the 64-byte packet that
    the libusb reference sends. Its checksum stays at wire bytes 62-63.
    """
    wire = ([0x00] + list(command) +
            [0x00] * (SONIX_WIRE_LEN - len(command) - 3))
    check = sum(wire) & 0xFFFF
    wire += [check & 0xFF, check >> 8]
    return [0x00] + wire


def parse_sonix_power(response) -> Optional[int]:
    """Battery percentage from a Sonix response; reject missing/bogus values."""
    if not response or len(response) <= SONIX_LEVEL_INDEX:
        return None
    if tuple(response[2:5]) != SONIX_BATTERY_COMMAND:
        return None
    level = response[SONIX_LEVEL_INDEX]
    return level if 0 <= level <= 100 else None


def parse_sonix_charging(response) -> Optional[bool]:
    """The 08 83 01 charging reply; None when it is not a reply to that command."""
    if not response or len(response) <= SONIX_LEVEL_INDEX:
        return None
    if tuple(response[2:5]) != SONIX_CHARGING_COMMAND:
        return None
    value = response[SONIX_LEVEL_INDEX]
    return bool(value) if value in (0, 1) else None


def parse_b4(response, direct: bool) -> Optional[Tuple[int, bool]]:
    """(percent, charging) from a B4 status reply, or None."""
    if not response:
        return None
    b = bytes(response)
    if b and b[0] == 0x00 and len(b) >= 65:
        b = b[1:]
    if len(b) < 7 or b[0] != B4_MARKER or b[1] > 100:
        return None
    if b[4] not in ((0x84, 0x85, 0x86) if direct else (0x84, 0x85)):
        return None
    if b[5] != B4_TAIL or b[6] not in (0, 1):
        return None
    return b[1], bool(b[6])


class PulsarProvider(Provider):
    name = "pulsar"

    def __init__(self):
        self._diag: List[str] = []
        self.refresh_interval = None
        # key -> (name, level, charging, when it was last read, pictogram)
        self._last: Dict[str, Tuple[str, int, bool, float, str]] = {}
        # key -> the name the mouse reported ("" when it did not give a known one)
        self._models: Dict[str, str] = {}
        self._aliases: Dict[str, str] = {}     # cable keys that answered last poll
        self._via_cable: set = set()           # receiver keys last read on the cable
        self._me5_anchor: Optional[Tuple[float, int]] = None
        self._me5_charge: Optional[Me5Charge] = None
        # Pulsar's smoothed ids, by the receiver's key: the last level on battery
        # (when, level) and the charge being followed (PULSAR_SMOOTHED)
        self._pulsar_anchor: Dict[str, Tuple[float, int]] = {}
        self._pulsar_charge: Dict[str, Me5Charge] = {}
        self._pulsar_battery: Dict[str, PulsarBattery] = {}

    def _me5_wired_level(self, raw: int, charging: bool, mv: Optional[int]) -> int:
        if not charging:
            self._me5_charge = None
            self._me5_anchor = (time.monotonic(), raw)
            return raw
        now = me5_awake_seconds()
        if now is None:
            self._me5_charge = None
            return me5_display_level(raw, True, mv)
        if self._me5_charge is None:
            # A previous reading on battery is a better starting point than
            # the sharp voltage rise on plug-in. Ignore a stale sleeping mouse.
            anchor = self._me5_anchor
            initial = (anchor[1] if anchor is not None and time.monotonic() - anchor[0] <= 300
                       else me5_display_level(raw, True, mv))
            self._me5_charge = Me5Charge(initial, now)
            self._me5_anchor = None
        return self._me5_charge.update(raw, mv, now)

    def _pulsar_level(self, key: str, raw: int, charging: bool,
                      mv: Optional[int]) -> Optional[int]:
        """Pulsar's displayed level for a smoothed id (key = the receiver's key);
        None while charging with no reading on battery to start from."""
        now = me5_awake_seconds()
        if now is None:
            self._pulsar_charge.pop(key, None)
            self._pulsar_battery.pop(key, None)
            return me5_display_level(raw, charging, mv)
        if not charging:
            charge = self._pulsar_charge.pop(key, None)
            battery = self._pulsar_battery.get(key)
            if battery is not None and now - battery.seen > PULSAR_ANCHOR_S:
                # Over 30 minutes without a live sample: the mouse may have been charged
                # elsewhere meanwhile, and this tracker can only fall, so it would pin the
                # old level for good. Start over as app.js R() does with an old reading
                # (review on #694) - whether or not the greyed tray entry was kept.
                del self._pulsar_battery[key]
                battery = None
            if battery is None:
                valid_mv = mv is not None and 2500 <= mv <= 4500
                target = pulsar_voltage_level(mv) if valid_mv else raw
                if charge is not None:
                    start = charge.level            # unplugged: carry on from the charge
                else:
                    start = pulsar_charge_start(self._pulsar_anchor.get(key), target, now)
                battery = self._pulsar_battery[key] = PulsarBattery(
                    target if start is None else start, now)
            level = battery.update(raw, mv, now)
            self._pulsar_anchor[key] = (now, level)
            return level
        self._pulsar_battery.pop(key, None)
        charge = self._pulsar_charge.get(key)
        if charge is None:
            valid_mv = mv is not None and 2500 <= mv <= 4500
            target = me5_voltage_level(mv) if valid_mv else raw
            start = pulsar_charge_start(self._pulsar_anchor.get(key), target, now)
            if start is None:
                return None
            charge = self._pulsar_charge[key] = Me5Charge(min(99, start), now, slow_s=60)
        return charge.update(raw, mv, now)

    def legacy_key_aliases(self) -> Dict[str, str]:
        """The cable keys this provider used before RECEIVER_OF -> the receiver key it
        now reports them under; only those that answered in the last poll."""
        return dict(self._aliases)

    def _pick(self, infos: List[dict], strict_control: bool = False) -> Optional[dict]:
        """The collection to open.

        The ATK/VXE panel of the OpenMouse project opens the collection with usage
        page 0xFF02 and usage 0x0002 and sends its report-0x08 frames there, so that
        one is tried first - the R1 Pro Max dongle has it next to four other
        interface-1 collections, and the first of those is not the one it answers on.
        Without it, the first interface-1 collection is used, which is where the
        reference tool reads its replies.

        A collection whose output report cannot carry the 17-byte frame is skipped
        even when it has the right usage: Windows refuses that write and no reply
        comes, which is indistinguishable from a device that is off. The length is
        only known when Windows says so, and an unknown length never disqualifies a
        collection. The probe is the same read-only HidP_GetCaps query that
        providers/gwolves.py uses for its feature length, cached per collection path.
        (Spotted by ahmedkhursheed23 in #87, from mouse.xyz's writeFile().)
        """
        control = [d for d in infos
                   if (d.get("usage_page"), d.get("usage")) == CONTROL_USAGE]
        if strict_control:
            return next((d for d in control if d.get("interface_number") == CONTROL_INTERFACE
                         and output_length(d["path"]) in (None, PAYLOAD_LEN)), None)
        for d in control + infos:
            if output_length(d["path"]) in (None, PAYLOAD_LEN):
                if not control:
                    self._diag.append("  no control collection; using "
                                      f"iface={d.get('interface_number')} "
                                      f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x} "
                                      f"(output={output_length(d['path'])})")
                return d
            self._diag.append(f"  {d.get('usage_page', 0):04x}:{d.get('usage', 0):04x} "
                              f"output={output_length(d['path'])} cannot take a "
                              f"{PAYLOAD_LEN}-byte frame; skipped")
        if control:
            return control[0]
        self._diag.append(f"  no interface {CONTROL_INTERFACE} collection; "
                          f"falling back to the first of {len(infos)}")
        return infos[0] if infos else None

    def _query(self, path: bytes, request: Optional[List[int]] = None,
               accept=parse_power) -> Optional[List[int]]:
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return None
        try:
            self._drain(dev)
            dev.write(request or make_request())
            for attempt in range(READ_ATTEMPTS):
                r = dev.read(PAYLOAD_LEN, READ_TIMEOUT_MS)
                if not r:
                    break
                self._diag.append(f"  reply {attempt + 1}: {hexdump(r)}")
                if accept(r) is not None:
                    return list(r)
                time.sleep(0.02)
            what = "model" if accept is parse_model else "power"
            self._diag.append(f"  no {what} reply (events and short frames are ignored)")
            return None
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"  query error: {e}")
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _model(self, key: str, path: bytes, link: str) -> str:
        """The name the mouse reports for itself, asked once per receiver."""
        if key not in self._models:
            ids = parse_model(self._query(path, make_model_request(), parse_model))
            model = model_name(*ids) if ids else None
            self._diag.append(f"  model: {ids} -> {model}")
            self._models[key] = f"{model} ({link})" if model else ""
        return self._models[key]

    def _drain(self, dev) -> None:
        for _ in range(4):
            if not dev.read(PAYLOAD_LEN, FLUSH_TIMEOUT_MS):
                return

    def _query_sonix(self, path: bytes) -> Optional[int]:
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  open: {e}")
            return None
        try:
            try:
                n = dev.send_feature_report(make_sonix_request())
            except (OSError, IOError, ValueError) as e:
                self._diag.append(f"  feature send: {e}")
                return None
            if n is not None and n < 0:
                self._diag.append("  feature send: refused")
                return None
            time.sleep(0.05)
            try:
                response = dev.get_feature_report(0, SONIX_REPORT_LEN)
            except (OSError, IOError, ValueError) as e:
                self._diag.append(f"  feature read: {e}")
                return None
            self._diag.append(f"  feature reply: {hexdump(response, 16)}")
            return parse_sonix_power(response)
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _query_sonix_charging(self, path: bytes) -> Optional[bool]:
        """The 08 83 01 cable/charging query on the same Sonix mailbox."""
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  charging open: {e}")
            return None
        try:
            try:
                n = dev.send_feature_report(make_sonix_request(SONIX_CHARGING_COMMAND))
            except (OSError, IOError, ValueError) as e:
                self._diag.append(f"  charging send: {e}")
                return None
            if n is not None and n < 0:
                self._diag.append("  charging send: refused")
                return None
            time.sleep(0.05)
            try:
                response = dev.get_feature_report(0, SONIX_REPORT_LEN)
            except (OSError, IOError, ValueError) as e:
                self._diag.append(f"  charging read: {e}")
                return None
            self._diag.append(f"  charging reply: {hexdump(response, 16)}")
            return parse_sonix_charging(response)
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _query_b4(self, path: bytes, direct: bool) -> Optional[Tuple[int, bool]]:
        dev = hid.device()
        try:
            dev.open_path(path)
        except (OSError, IOError) as e:
            self._diag.append(f"  B4 open: {e}")
            return None
        try:
            for _ in range(4):
                if not dev.read(65, FLUSH_TIMEOUT_MS):
                    break
            request = [0x00] * 65
            request[1] = B4_MARKER
            dev.write(request)
            deadline = time.monotonic() + 1.0
            while time.monotonic() < deadline:
                try:
                    response = dev.read(65, 100)
                except (OSError, ValueError) as e:
                    self._diag.append(f"  B4 read: {e}")
                    return None
                if not response:
                    continue
                self._diag.append(f"  B4 reply: {hexdump(response, 10)}")
                parsed = parse_b4(response, direct)
                if parsed is not None:
                    return parsed
            self._diag.append("  no B4 battery reply")
            return None
        except (OSError, ValueError) as e:
            self._diag.append(f"  B4 query: {e}")
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _poll_sonix(self) -> List[DeviceStatus]:
        out = []
        try:
            infos = hidlist.enumerate(SONIX_VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(%04x): %s", SONIX_VID, e)
            return out
        for pid, (name, wired) in SONIX_PIDS.items():
            mine = [d for d in infos if d.get("product_id") == pid]
            if not mine:
                continue
            controls = [d for d in mine if d.get("interface_number") == SONIX_INTERFACE]
            if not controls:
                self._diag.append(f"[Pulsar Sonix] pid={SONIX_VID:04x}:{pid:04x} "
                                  f"'{name}': no interface {SONIX_INTERFACE}")
                continue
            d = next((x for x in controls if x.get("usage_page", 0) >= 0xFF00), controls[0])
            self._diag.append(f"[Pulsar Sonix] pid={SONIX_VID:04x}:{pid:04x} '{name}' "
                              f"iface={d.get('interface_number')} "
                              f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
            level = self._query_sonix(d["path"])
            if level is None:
                continue
            charging = True
            charging_known = True
            if not wired:
                answer = self._query_sonix_charging(d["path"])
                if answer is None:
                    charging = False
                    charging_known = False
                else:
                    charging = answer
            out.append(DeviceStatus(f"pulsar:{SONIX_VID:04x}{pid:04x}", name, level,
                                    charging, True, "pulsar", kind="mouse",
                                    charging_known=charging_known))
        return out

    def _poll_b4(self) -> List[DeviceStatus]:
        out = []
        try:
            infos = hidlist.enumerate(SONIX_VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(%04x): %s", SONIX_VID, e)
            return out
        for pid, (name, direct) in B4_PIDS.items():
            mine = [d for d in infos if d.get("product_id") == pid]
            if not mine:
                continue
            candidates = [d for d in mine
                          if (d.get("usage_page"), d.get("usage")) == (0x0001, 0x0000)
                          and output_length(d["path"]) in (None, 65)]
            if not candidates:
                self._diag.append(f"[Pulsar B4] pid={SONIX_VID:04x}:{pid:04x} '{name}': "
                                  f"no 65-byte 0001:0000 collection")
                continue
            for d in candidates:
                self._diag.append(f"[Pulsar B4] pid={SONIX_VID:04x}:{pid:04x} '{name}' "
                                  f"iface={d.get('interface_number')} "
                                  f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
                parsed = self._query_b4(d["path"], direct)
                if parsed is None:
                    continue
                level, charging = parsed
                out.append(DeviceStatus(f"pulsar:{SONIX_VID:04x}{pid:04x}", name, level,
                                        charging, True, "pulsar", kind="mouse"))
                break
        return out

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        self.refresh_interval = None
        out = self._poll_sonix()
        out += self._poll_b4()
        now = time.time()
        found: set = set()      # answered this poll
        aliases: Dict[str, str] = {}
        present: set = set()    # enumerated this poll, answering or not
        protocols = {vid: dict(pids) for vid, pids in PIDS.items()}
        for (vid, pid), name in atk_bitmouse.PIDS.items():
            protocols.setdefault(vid, {})[pid] = name
        zero_cable = False
        me5_wireless = None
        me5_wired_reply = False
        for vid, pids in protocols.items():
            try:
                infos = hidlist.enumerate(vid)
            except Exception as e:  # pragma: no cover
                log.warning("hid.enumerate(%04x): %s", vid, e)
                continue
            # a cable id before its receiver's: both may answer in one poll, and the
            # cable's reply decides before any shared level tracker is updated
            for pid in sorted(pids, key=lambda p: f"pulsar:{vid:04x}{p:04x}" not in RECEIVER_OF):
                mine = [d for d in infos if d["product_id"] == pid]
                if not mine:
                    continue
                if vid == 0x3554 and pid in REDRAGON_4K_PIDS:
                    # The refresh re-reads every receiver this provider covers,
                    # so it is slower than the ATK N9 Pro's single serial port.
                    self.refresh_interval = REDRAGON_REFRESH
                key = f"pulsar:{vid:04x}{pid:04x}"
                zero = (vid, pid) == (0x373B, 0x1154) or pid in atk_bitmouse.ZERO_PIDS
                if zero and pid != atk_bitmouse.ZERO_CABLE and zero_cable:
                    self._diag.append(f"[Pulsar] pid={vid:04x}:{pid:04x}: "
                                      "ATK Zero is on the cable; receiver skipped")
                    continue
                present.add(key)
                bitmouse = (vid, pid) in atk_bitmouse.PIDS
                me5 = vid == 0x3554 and pid in (0xF5BC, 0xFB2D)
                if vid == 0x3554 and pid in REDRAGON_4K_PIDS:
                    # Use only the CompX report-8 collection, never feature-only FF04.
                    d = next((x for x in mine if (x.get("usage_page"), x.get("usage"))
                              == CONTROL_USAGE and
                              (output_length(x["path"]) is None or
                               output_length(x["path"]) >= PAYLOAD_LEN)), None)
                else:
                    d = atk_bitmouse.pick(mine) if bitmouse else self._pick(mine, strict_control=me5)
                if d is None:
                    self._diag.append(f"[Pulsar] pid={vid:04x}:{pid:04x}: no collection "
                                      f"to read among {len(mine)}")
                    continue
                name = pids[pid]
                if (vid, pid) == (0x3554, 0xF5D5) and "TSG" in (d.get("product_string") or "").upper():
                    name = "Taidu TSG808"
                self._diag.append(f"[Pulsar] pid={vid:04x}:{pid:04x} '{name}' "
                                  f"iface={d.get('interface_number')} "
                                  f"{d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}"
                                  f" output={output_length(d['path'])}")
                if bitmouse:
                    reply = None
                    if pid in atk_bitmouse.ZERO_PIDS:
                        parsed = atk_bitmouse.read_zero_power(
                            d["path"], self._diag, wired=(pid == atk_bitmouse.ZERO_CABLE))
                    else:
                        parsed = atk_bitmouse.read_power(d["path"], self._diag)
                elif (vid, pid) in SET_REPORT_PIDS:
                    self._diag.append("    sent with HID SET_REPORT (WriteFile is refused)")
                    reply = set_output_query(d["path"])
                    if reply is None:
                        self._diag.append("    SET_REPORT was refused or the dongle did not answer")
                    parsed = parse_power(reply)
                elif (vid, pid) in SET_REPORT_FALLBACK_PIDS:
                    reply = self._query(d["path"])
                    if reply is None:
                        self._diag.append("    no interrupt-OUT reply; trying HID SET_REPORT")
                        reply = set_output_query(d["path"])
                    parsed = parse_power(reply)
                else:
                    reply = self._query(d["path"], accept=parse_me5_power if me5 else parse_power)
                    parsed = parse_power(reply)
                    if vid == 0x3554 and pid in REDRAGON_4K_PIDS and parsed is not None:
                        # Same-target source accepts only a boolean charging flag and
                        # refuses level 0 (mouse-api.js readBattery: level < 1).
                        if reply[POWER_INDEX] not in (0, 1) or parsed[0] < 1:
                            parsed = None
                if parsed is None:
                    if not reply:
                        self._diag.append("    no reply (asleep, or the mouse is idle)")
                    continue
                level, on_cable = parsed
                if zero and pid == atk_bitmouse.ZERO_CABLE:
                    zero_cable = True
                if key not in RECEIVER_OF and key in aliases.values():
                    # the cable answered first this poll: its reply wins, and this one
                    # must not touch the shared charge/discharge tracker (review on #694)
                    self._diag.append("    already read on its cable this poll; not used")
                    continue
                mv = voltage_mv(reply)
                if me5:
                    raw = level
                    if pid == 0xFB2D:
                        me5_wired_reply = True
                        level = self._me5_wired_level(raw, on_cable, mv)
                    else:
                        level = me5_display_level(raw, on_cable, mv)
                        if not on_cable:
                            me5_wireless = (time.monotonic(), raw)
                    self._diag.append(f"  HID {raw}%, {mv} mV, displayed {level}%")
                elif (vid, pid) in PULSAR_SMOOTHED:
                    raw = level
                    level = self._pulsar_level(RECEIVER_OF.get(key, key), raw, on_cable, mv)
                    self._diag.append(f"  HID {raw}%, {mv} mV, displayed "
                                      + (f"{level}%" if level is not None else
                                         "no level (charging; no reading on battery to start from)"))
                elif mv:
                    self._diag.append(f"  {mv} mV")
                if vid == 0x3710 and pid in MODEL_PIDS:
                    name = self._model(key, d["path"], MODEL_PIDS[pid]) or name
                kind = KINDS.get((vid, pid), "mouse")
                if key in RECEIVER_OF:           # the cable: one key with its receiver
                    aliases[key] = RECEIVER_OF[key]
                    key = RECEIVER_OF[key]
                    out = [s for s in out if s.key != key]   # the cable's reading wins
                    self._via_cable.add(key)
                elif key in aliases.values():
                    continue                     # read on the cable already this poll
                else:
                    self._via_cable.discard(key)
                self._last[key] = (name, level, on_cable, now, kind)
                found.add(key)
                if level is None:
                    # a smoothed id charging with nothing to start from (docstring)
                    out.append(DeviceStatus(key, name, None, True, True, "pulsar", CABLE_TEXT,
                                            kind=kind, ui_message="state.cable"))
                    continue
                out.append(DeviceStatus(key, name, level, on_cable, True, "pulsar",
                                        kind=kind,
                                        charging_known=not (zero and pid != atk_bitmouse.ZERO_CABLE)))
        # A mouse that stopped answering is not necessarily a mouse that went away
        # (idle it stops answering - see the docstring), so its last reading stays
        # greyed out for as long as its receiver is still in the USB tree, however
        # long it sleeps. Only a receiver pulled out drops the device: Windows
        # re-creates a removed icon at a new tray position, which is what the
        # 2026-10-03 screen-off report was about.
        self._aliases = aliases
        if "pulsar:3554fb2d" not in present:
            self._me5_charge = None
            # The receiver may be unplugged before the cable enumerates.
            # The wired reader checks the age of this last live battery sample.
            if me5_wireless is not None:
                self._me5_anchor = me5_wireless
        elif not me5_wired_reply and self._me5_charge is not None:
            # A silent cable may be asleep. Do not advance over the gap.
            self._me5_charge.next_tick = None
        plugged_cables = {RECEIVER_OF[k] for k in present if k in RECEIVER_OF}
        for key in list(self._pulsar_charge):
            if key not in found:
                # silent (asleep) or gone: do not count the gap as charging time
                self._pulsar_charge[key].next_tick = None
            if key not in present and key not in plugged_cables:
                del self._pulsar_charge[key]
        for key in list(self._pulsar_battery):
            if key not in present and key not in plugged_cables:
                del self._pulsar_battery[key]
        for key in list(self._last):
            name, level, charging, seen, kind = self._last[key]
            if key in found:
                continue
            if key in self._via_cable and key not in plugged_cables:
                vid, pid = int(key[7:11], 16), int(key[11:15], 16)
                name, charging = self._models.get(key) or PIDS.get(vid, {}).get(pid, name), False
                self._last[key] = (name, level, charging, seen, kind)
                self._via_cable.discard(key)
            if key in present or key in plugged_cables:
                self._diag.append(f"[Pulsar] {name} did not answer; keeping "
                                  f"{'no level' if level is None else f'{level}%'}"
                                  f"{' (was charging)' if charging else ''} greyed "
                                  f"(its receiver is still plugged in; asleep, not charging)")
                out.append(DeviceStatus(key, name, level, False, False, "pulsar",
                                        kind=kind, asleep=True, wake_on_input=True))
            else:
                del self._last[key]
                self._via_cable.discard(key)
                self._models.pop(key, None)
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
