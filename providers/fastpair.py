"""Google Fast Pair earbuds: their battery from the advertisement they broadcast (experimental,
off until turned on).

Earbuds that support Google Fast Pair (Pixel Buds and many Android earbuds) advertise the
Fast Pair service, 16-bit UUID 0xFE2C, in their Bluetooth LE advertisement. Outside pairing
mode the service data is "Fast Pair Account Data", and the earbuds can add their batteries to
it - typically while the case is open, which is what makes a phone show the battery card.
providers/ble_adverts.py hands over that service data (without the two UUID bytes); nothing
is sent and nothing is connected to.

Layout, from Google's specification (developers.google.com/nearby/fast-pair/specifications:
service/provider "Advertising: When not discoverable" and extensions/batterynotification,
CC BY 4.0):

    [0]       version and flags, 0x00
    then fields, each one byte 0bLLLLTTTT (L = length of what follows, T = type):
      T 0 / 2   account key filter (show / hide UI)
      T 1       salt
      T 3 / 4   battery values (show / hide UI): L bytes, left earbud, right earbud, case
                0bSVVVVVVV - S = charging, V = 0..100 %, 0b1111111 = unknown
      T 7, 8    model id and capability map (the pairing-mode form; no battery there)

A bare three-byte service data is the pairing-mode model id and carries no battery.

What the advertisement does not carry is who owns the earbuds or which model they are: the
account key filter can only be checked with the account key, which the phone has and this PC
does not, and the model id is only sent in pairing mode. So the entry has a generic name, and
other Fast Pair earbuds near you can look exactly like yours; weak signals are ignored and the
strongest wins (providers/ble_buds.py). That is why the reader is experimental.
"""
from __future__ import annotations

from typing import List, Optional, Tuple

from .ble_buds import AdvertBudsProvider, Decoded

FAST_PAIR_UUID = 0xFE2C
T_BATTERY_SHOW, T_BATTERY_HIDE = 0x3, 0x4
UNKNOWN = 0x7F


def _value(b: int) -> Tuple[Optional[int], bool]:
    level = b & 0x7F
    if level > 100:                     # 0x7F: not known
        return None, False
    return level, bool(b & 0x80)


def parse_fast_pair(data) -> Optional[dict]:
    """Batteries in one Fast Pair service data (UUID removed), or None when it has none.
    {"values": [(level or None, charging), ...], "shown": bool} in left, right, case order."""
    d = bytes(data or b"")
    if len(d) < 2 or d[0] >> 4 != 0:          # pairing-mode model id, or another version
        return None
    i = 1
    battery: Optional[bytes] = None
    shown = False
    while i < len(d):
        length, kind = d[i] >> 4, d[i] & 0x0F
        end = i + 1 + length
        if end > len(d):
            return None                         # cut short: trust nothing in it
        if kind in (T_BATTERY_SHOW, T_BATTERY_HIDE):
            battery, shown = d[i + 1:end], kind == T_BATTERY_SHOW
        i = end
    if not battery:
        return None
    values: List[Tuple[Optional[int], bool]] = [_value(b) for b in battery[:3]]
    return {"values": values, "shown": shown}


class FastPairProvider(AdvertBudsProvider):
    """Earbuds and case from Fast Pair's battery notification; see the module."""

    name = "fastpair"
    TAG = "[Fast Pair]"
    SERVICE_UUID16 = FAST_PAIR_UUID
    HINT = "Fast Pair earbuds send their battery while the case is open"

    def decode(self, data: bytes) -> Decoded:
        p = parse_fast_pair(data)
        if p is None:
            d = bytes(data or b"")
            if len(d) == 3:
                return ("ignored", "pairing-mode advertisement (model id only, no battery)")
            return ("ignored", "advertisement without battery values")
        values = p["values"]
        none = (None, False)
        left, right, case = (values + [none, none, none])[:3]
        single = len(values) == 1
        if left[0] is None and right[0] is None and case[0] is None:
            return ("ignored", "battery values all unknown")
        return {"group": "headphones" if single else "earbuds",
                "name": "Fast Pair headphones" if single else "Fast Pair earbuds",
                "left": left[0], "right": right[0], "case": case[0],
                "left_charging": left[1], "right_charging": right[1], "case_charging": case[1],
                "detail": "shown" if p["shown"] else "hide-UI flag"}
