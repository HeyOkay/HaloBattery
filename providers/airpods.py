"""AirPods battery from the advertisement they broadcast (experimental, off until turned on).

AirPods give Windows no battery at all - no HID collection, no Bluetooth battery property -
so the Bluetooth provider never sees a level for them. What they do send is Apple's
"proximity pairing" Bluetooth LE advertisement: the packet an iPhone reads to show the
battery card when the case opens. It carries each earbud and the case in 10 % steps and
is broadcast in the clear to every receiver in range, paired or not.

This provider only listens. providers/ble_adverts.py runs Windows' advertisement watcher
in passive mode - no scan request, no connection, nothing written - and hands over Apple's
manufacturer data (company 0x004C, without the two company-id bytes):

    [0]     0x07        message type: proximity pairing
    [1]     0x19        length of what follows (25)
    [2]     0x01        prefix (paired mode)
    [3:5]   model id, little endian (0x2013 = AirPods 3, see MODELS)
    [5]     status: bit 5 = the broadcasting ("primary") earbud is the left one,
                    bit 1 / bit 3 = primary / other earbud in an ear, bit 2 = both in the case,
                    bit 6 = the broadcasting earbud is in the case
    [6]     earbuds: low nibble = primary earbud, high nibble = the other one
    [7]     low nibble = case; bit 4 / bit 5 = primary / other earbud charging, bit 6 = case
    [8]     lid: bit 3 = closed (only meaningful while an earbud is in the case)
    [9]     colour, [10] 0x00, [11:27] encrypted - not read

Each level nibble is 0..10 for 0..100 %; 0xF means "not known" (an earbud out of range, the
case while both earbuds are in ears). 0xB..0xE are treated as unknown too.

Sources, consulted for the layout only:
- furiousMAC/continuity, messages/proximity_pairing.md (field map; its fixed left/right is
  the not-swapped case), after Celosia & Cunche, "Discontinued Privacy: Personal Data Leaks
  in Apple Bluetooth-Low-Energy Continuity Protocols", PoPETs 2020(1);
- bhemsen/PodBridge, docs/research/continuity-parser.md, which compares AirPodsDesktop,
  CAPod and librepods field by field and records the status-bit-5 swap and the 0xF rule
  used here.
No code was taken from those projects.

What is shown (providers/ble_buds.py): one entry for the earbuds with the weaker of the two
and one for the case when its level is known, as "about NN %" since the steps are 10 %. The
earbuds stop advertising once they are back in the closed case; the last reading then stays
greyed. Advertisements are public, so AirPods of the same model nearby look exactly like
yours: weak signals are ignored and the strongest pair of a model wins. That is the reason
the feature is experimental and off until turned on.
"""
from __future__ import annotations

from typing import Optional

from .ble_buds import (BEST_WINDOW_S, FIRST_LISTEN_S, FRESH_S, IDLE_STOP_S,  # noqa: F401
                       KEEP_S, MIN_RSSI, RETRY_S, AdvertBudsProvider, Decoded)

APPLE = 0x004C
PROXIMITY_PAIRING = 0x07
PROXIMITY_LENGTH = 0x19
PAIRED_PREFIX = 0x01

# Earbud models only: a single-battery headphone (AirPods Max, Beats Solo) uses the
# nibbles differently, and an unknown id is not guessed. Little-endian ids, as
# AirPodsDesktop and PodBridge's table list them.
MODELS = {
    0x2002: "AirPods",
    0x200F: "AirPods 2",
    0x2013: "AirPods 3",
    0x2019: "AirPods 4",
    0x201B: "AirPods 4 (ANC)",
    0x200E: "AirPods Pro",
    0x2014: "AirPods Pro 2",
    0x2024: "AirPods Pro 2 (USB-C)",
    0x2027: "AirPods Pro 3",
}


def _level(nibble: int) -> Optional[int]:
    return nibble * 10 if nibble <= 10 else None


def find_proximity(data) -> Optional[bytes]:
    """The 27-byte proximity-pairing message inside Apple's manufacturer data, or None.
    The data is a chain of [type][length][value] messages; the pairing one may not be first."""
    data = bytes(data or b"")
    i = 0
    while i + 2 <= len(data):
        kind, length = data[i], data[i + 1]
        end = i + 2 + length
        if end > len(data):
            return None
        if kind == PROXIMITY_PAIRING:
            return data[i:end] if length == PROXIMITY_LENGTH else None
        i = end
    return None


def parse_proximity(data) -> Optional[dict]:
    """Decode one advertisement's Apple data; None unless it is a paired-mode proximity
    message. ``model`` is None for a model id not in MODELS."""
    msg = find_proximity(data)
    if msg is None or msg[2] != PAIRED_PREFIX:
        return None
    model_id = msg[3] | msg[4] << 8
    status, pods, flags = msg[5], msg[6], msg[7]
    primary_left = bool(status & 0x20)
    primary, other = pods & 0x0F, pods >> 4
    primary_charging, other_charging = bool(flags & 0x10), bool(flags & 0x20)
    left, right = (primary, other) if primary_left else (other, primary)
    left_charging, right_charging = ((primary_charging, other_charging) if primary_left
                                     else (other_charging, primary_charging))
    swapped_ears = primary_left != bool(status & 0x40)
    primary_in_ear, other_in_ear = bool(status & 0x02), bool(status & 0x08)
    left_in_ear, right_in_ear = ((other_in_ear, primary_in_ear) if swapped_ears
                                 else (primary_in_ear, other_in_ear))
    return {
        "model_id": model_id,
        "model": MODELS.get(model_id),
        "left": _level(left),
        "right": _level(right),
        "case": _level(flags & 0x0F),
        "left_charging": left_charging,
        "right_charging": right_charging,
        "case_charging": bool(flags & 0x40),
        "left_in_ear": left_in_ear,
        "right_in_ear": right_in_ear,
        "in_case": bool(status & 0x04) or bool(status & 0x40),
    }


class AirPodsProvider(AdvertBudsProvider):
    """Earbuds and case levels from the proximity-pairing advertisement; see the module."""

    name = "airpods"
    TAG = "[AirPods]"
    COMPANY_ID = APPLE
    HINT = "AirPods advertise while the case is open or an earbud is out of it"
    COARSE = True        # 10 % steps

    def decode(self, data: bytes) -> Decoded:
        p = parse_proximity(data)
        if p is None:
            return None
        if p["model"] is None:
            return ("ignored", f"model 0x{p['model_id']:04X}, not an earbud model known here")
        ears = f"in ear {'L' if p['left_in_ear'] else '-'}{'R' if p['right_in_ear'] else '-'}"
        return dict(p, group=f"{p['model_id']:04x}", name=p["model"], detail=ears)
