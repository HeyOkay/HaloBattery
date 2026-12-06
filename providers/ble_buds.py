"""Earbud batteries heard in Bluetooth LE advertisements: the part AirPods and Fast Pair share.

A subclass names what to listen for (an advertiser's manufacturer data or a service's data,
see providers/ble_adverts.py) and decodes one advertisement into a reading:

    {"group": "2013", "name": "AirPods 3",
     "left": 80, "right": 90, "case": None,          # 0..100 or None when not known
     "left_charging": False, "right_charging": False, "case_charging": False,
     "detail": "..."}                                 # for the diagnostics

This class listens, keeps the best recent reading of each group and turns it into tray
entries: one with the weaker earbud (the one that runs out first; a headphone with one
battery reports it as "left") and one for the case while its level is known. Readings that
stop are shown greyed, then dropped.

Advertisements are public. Anything weaker than MIN_RSSI is ignored, and of several devices
of one group the strongest is used - but a device of the same kind nearby can still look
like yours, which is why every reader built on this stays experimental and off until the
user turns it on.
"""
from __future__ import annotations

import threading
import time
from typing import Callable, Dict, List, Optional, Tuple, Union

from .base import DeviceStatus, Provider

MIN_RSSI = -70          # dBm: earbuds on the desk measured about -55, two rooms away -75 to -85
FRESH_S = 60.0          # a reading this recent is live; older ones are shown greyed
KEEP_S = 1800.0         # then dropped: the earbuds are away or in the closed case
BEST_WINDOW_S = 20.0    # within this window the strongest device of a group wins
FIRST_LISTEN_S = 4.0    # the first poll after the watcher starts waits this long at most
IDLE_STOP_S = 660.0     # no poll for this long (the type was turned off): stop listening
RETRY_S = 60.0          # a watcher that failed (Bluetooth off) is started again after this

Decoded = Union[dict, Tuple[str, str], None]    # a reading, ("ignored", why), or not ours


def _pct(v: Optional[int]) -> str:
    return "?" if v is None else f"{v}%"


def describe(r: dict) -> str:
    return (f"left {_pct(r['left'])}{' charging' if r['left_charging'] else ''}, "
            f"right {_pct(r['right'])}{' charging' if r['right_charging'] else ''}, "
            f"case {_pct(r['case'])}{' charging' if r['case_charging'] else ''}"
            f"{', ' + r['detail'] if r.get('detail') else ''}")


class AdvertBudsProvider(Provider):
    """See the module. Subclasses set name, TAG, COMPANY_ID or SERVICE_UUID16, HINT and
    decode()."""

    name = "ble_buds"
    TAG = "[BLE]"
    COMPANY_ID: Optional[int] = None
    SERVICE_UUID16: Optional[int] = None
    HINT = ""            # what makes this kind of device advertise, for "nothing heard"
    COARSE = False       # True: levels come in steps (AirPods: 10 %), shown as "about NN %"

    def __init__(self, watcher_factory: Optional[Callable] = None,
                 clock: Callable[[], float] = time.monotonic,
                 listen_first: float = FIRST_LISTEN_S):
        if watcher_factory is None:
            from .ble_adverts import AdvertWatcher
            watcher_factory = AdvertWatcher
        self._factory = watcher_factory
        self._clock = clock
        self._listen_first = listen_first
        self._lock = threading.Lock()
        self._heard = threading.Event()
        self._best: Dict[str, Tuple[float, int, int, dict, bytes]] = {}  # group -> (t, rssi, addr, r, raw)
        self._case: Dict[str, Tuple[float, int, bool]] = {}              # group -> (t, level, charging)
        self._weak: Dict[str, Tuple[int, int]] = {}                      # name -> (best rssi, count)
        self._ignored: Dict[str, int] = {}                               # why -> count
        self._watcher = None
        self._failed_at: Optional[float] = None
        self._last_poll = clock()
        self._diag: List[str] = []

    def decode(self, data: bytes) -> Decoded:
        raise NotImplementedError

    # ---- the watcher's thread
    def _on_advert(self, address: int, rssi: int, data: bytes) -> None:
        r = self.decode(data)
        if r is None:
            return
        if isinstance(r, tuple):
            with self._lock:
                self._ignored[r[1]] = self._ignored.get(r[1], 0) + 1
            return
        now = self._clock()
        group = r["group"]
        with self._lock:
            if rssi < MIN_RSSI:
                best, count = self._weak.get(r["name"], (rssi, 0))
                self._weak[r["name"]] = (max(best, rssi), count + 1)
                return
            old = self._best.get(group)
            if old is None or rssi >= old[1] or now - old[0] > BEST_WINDOW_S or address == old[2]:
                self._best[group] = (now, rssi, address, r, bytes(data))
                if r["case"] is not None:      # the case is only known while it reports itself
                    self._case[group] = (now, r["case"], r["case_charging"])
        self._heard.set()

    def _idle(self) -> bool:
        return self._clock() - self._last_poll > IDLE_STOP_S

    # ---- poll
    def _ensure_watcher(self) -> bool:
        """True when a watcher was started by this call."""
        w = self._watcher
        if w is not None and w.alive:
            return False
        if w is not None:
            self._diag.append(f"{self.TAG} the listener stopped ({w.status}"
                              f"{': ' + w.error if w.error else ''})")
            if w.error and w.status != "stopped":
                self._failed_at = self._failed_at or self._clock()
            self._watcher = None
        if self._failed_at is not None and self._clock() - self._failed_at < RETRY_S:
            return False
        self._failed_at = None
        self._heard.clear()
        if self.SERVICE_UUID16 is not None:
            w = self._factory(None, self._on_advert, service_uuid16=self.SERVICE_UUID16)
        else:
            w = self._factory(self.COMPANY_ID, self._on_advert)
        w.idle = self._idle
        self._watcher = w.start()
        return True

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        self._last_poll = self._clock()
        started = self._ensure_watcher()
        w = self._watcher
        if started and w is not None:
            w.wait_started(self._listen_first)
            if w.status == "started" and self._listen_first:
                self._heard.wait(self._listen_first)
        if w is not None:
            self._diag.append(f"{self.TAG} listening for Bluetooth LE advertisements (passive): "
                              f"{w.status}{', ' + w.error if w.error else ''}; "
                              f"{w.heard} matching advertisement(s) so far")
        now = self._clock()
        out: List[DeviceStatus] = []
        with self._lock:
            for name, (rssi, count) in sorted(self._weak.items()):
                self._diag.append(f"{self.TAG} {name}: {count} advertisement(s) weaker than "
                                  f"{MIN_RSSI} dBm (best {rssi} dBm) ignored as not close enough")
            self._weak.clear()
            for why, count in sorted(self._ignored.items()):
                self._diag.append(f"{self.TAG} {why}: {count} advertisement(s) ignored")
            self._ignored.clear()
            for group, (when, rssi, address, r, raw) in sorted(self._best.items()):
                age = now - when
                if age > KEEP_S:
                    del self._best[group]
                    self._case.pop(group, None)
                    self._diag.append(f"{self.TAG} {r['name']}: nothing for {age:.0f} s; dropped")
                    continue
                case = self._case.get(group)
                if case is not None and now - case[0] > KEEP_S:
                    del self._case[group]
                    case = None
                out += self._statuses(r, age <= FRESH_S, case, now)
                self._diag.append(f"{self.TAG} {r['name']} {address:012X} {rssi} dBm, "
                                  f"{age:.0f} s ago: {describe(r)} [{raw.hex(' ')}]")
        if not out and w is not None and w.status == "started":
            self._diag.append(f"{self.TAG} nothing heard nearby ({self.HINT})")
        return out

    def _statuses(self, r: dict, live: bool, case: Optional[Tuple[float, int, bool]],
                  now: float) -> List[DeviceStatus]:
        out = []
        key = f"{self.name}:{r['group']}"
        buds = [(lvl, chg) for lvl, chg in ((r["left"], r["left_charging"]),
                                            (r["right"], r["right_charging"])) if lvl is not None]
        if buds:
            level = min(lvl for lvl, _ in buds)
            charging = live and any(chg for _, chg in buds)
            out.append(self._status(key, r["name"], level, charging, live))
        if case is not None:
            # live only while the newest message itself carried it; with the earbuds out the
            # case may not be reported, and its last reading then stays greyed
            case_live = live and r["case"] is not None and now - case[0] <= FRESH_S
            level = case[1]
            out.append(self._status(f"{key}:case", f"{r['name']} case", level,
                                    case_live and case[2], case_live))
        return out

    def _status(self, key: str, name: str, level: int, charging: bool, live: bool) -> DeviceStatus:
        if not self.COARSE:
            return DeviceStatus(key, name, level, charging, live, self.name, kind="headset")
        return DeviceStatus(key, name, level, charging, live, self.name, approx=f"about {level}%",
                            kind="headset", ui_message="state.approx", ui_params={"level": level})

    def diagnostics(self) -> List[str]:
        return list(self._diag)
