"""Inphic In9 Pro (shown as 'Inphic KP 8K') over its 2.4 GHz dongle, without INPHIC HUB.

The mouse announces its level and charging state by itself - nothing is ever
written to it. The frames were decoded from the vendor's own Windows app
(INPHIC HUB, the driver the reporter linked in #160): the app enumerates
1d57:fa65 with hidapi, opens the collection whose usage page is 0x000A and
usage 0x0000 (next to the vendor page ff00:0001, which it keeps for its
writes) and reads its reports there. On Windows hidapi hands the report id
back first, which is why the app's parse starts one byte in:

    03 95 40 01 4b 00 ...
    |  |  |  |  +-- level 0..100 (0x4b = 75) - on the 0x01 frames only
    |  |  |  +----- 0x01 level, 0x02 full (the app shows 100 %), 0x03 charging
    |  |  +-------- the battery command (0x40)
    |  +----------- model code among 0x95 / 0x90 / 0x93 / 0x99
    +-------------- report id

On an 0x03 frame the app starts a 30 ms breathing animation over its battery
display and keeps the last level; 0x02 stops the animation and shows 100 %;
every other sub-command stores the level byte (1..100) and stops the
animation. This file mirrors that mapping. A level outside 1..100 is
refused, never shown - a wrong 0 % is worse than no icon.

The dongle also carries the mouse and keyboard collections; those are left
to Windows. The status collections are tried in turn - the vendor app's
000a:0000 first - and the one that delivers frames is remembered. The frames
come by themselves every couple of seconds, so a poll that misses one keeps
the last level: the icon stays lit for a while, then greys out, then goes
away - a level is never invented.

The same `40` command byte and level position appear in the earlier
recordings of this chip family's receivers (the `03 55 40 01 4b` frame in
the notes behind #69), so the family shapes agree with the vendor app's
parse. Only 1d57:fa65 is claimed here - the dongle the diagnostics came from.

The support is **confirmed on hardware**: the reporter's run of the test build
(#160) shows the level, and the charging state too: the reporter watched the
ring turn green while charging and return to normal after unplugging.

Two generations of this ODM family share the fa60 receiver, with different
status shapes, so both live here behind the model bytes proven on the units:

- the `0x55` shape - `03 55 40 <sub> <level>`, the sub-commands of the Inphic
  row - is the Attack Shark X11: caught by its reporter's probe in #163
  announcing `03 55 40 01 1f` (31 %) on the same `000a:0000` collection,
  read-only, and fully confirmed in his runs - level and charging state both
  (his diagnostics caught the `40 03` frame on the cable). The X3 Max announces
  the same shape under its own model code (0x4E): its reporter's diagnostics
  in #228 caught `03 4e 40 01 1e` = 30 %.
- the `0x10` shape - `03 10 40 <state> <level/10>` - is the X6/R1 generation:
  decoded in blak0p's attack-shark-linux protocol documents (validated live
  on the dongle: idle `03 10 40 01 0a` = 100 %) and caught on the R1's own
  receiver by its reporter's probe in #69 (`03 10 40 01 09` = 90 %), and his
  run of the test build shows the same reading in the tray. The
  level arrives in steps of ten and the R1 reports 0x03 while charging, as
  captured and tested by RichBrokie in PR #567; the
  dongle's config ACK (`03 10 50 ...`) and DPI-button (`03 10 10 ...`)
  reports are excluded by the `0x40` command check.

The Inphic IN6 (model 0x41 on fa60) is the one member seen leaving its receiver on
the charging cable: with the cable in, fa60 drops out of the system and the mouse
enumerates as 1d57:fa41 ("USB Gaming Mouse", also "Beken"), announcing the same
frame on the same 000a:0000 collection - `03 41 40 03 3b` while charging, caught by
its owner in #691. Both ids feed one icon, so the level read on the receiver stays
on screen while the cable is in, marked charging; as everywhere in this family a
charging frame's last byte is not taken as a level, following the vendor app.
fa60 also carries other models, so the cable joins the receiver's icon only while the
receiver's frames are the IN6's own model (or it has sent none); next to another
mouse on fa60 it keeps an icon of its own (PR #715 review). A kept level belongs to
the model that sent it and is never reused for another model's charging frame.
"""
from __future__ import annotations

import time
from datetime import datetime
from typing import Dict, List, Optional, Tuple

try:
    import hid
except ImportError:                  # pragma: no cover
    hid = None

from . import hidlist
from .base import DeviceStatus, Provider, hexdump, log

VID = 0x1D57
# The ODM family's receivers, each with the model codes proven on it: the Inphic
# codes are INPHIC HUB's own accept list (#160); 0x55 is the Attack Shark X11
# code its reporter's probe caught announcing 31 % (#163); 0x10 is the X6/R1
# generation's status event - its reporter's probe caught `03 10 40 01 09`
# (90 %) on the R1's own receiver (#69), the shape blak0p's X6 protocol
# documents validated live on the dongle. 0x4E is the X3 Max's code - its
# reporter's diagnostics caught `03 4e 40 01 1e` (30 %) on the same receiver
# (#228), the X11 shape under a model code of its own.
PIDS = {
    0xFA65: ("Inphic In9 Pro", (0x95, 0x90, 0x93, 0x99, 0x3F)),
    0xFA60: ("Attack Shark X11 / R1 / X3 Max", (0x55, 0x10, 0x4E, 0x07, 0x41)),
    0xFA41: ("Inphic IN6", (0x41,)),
}
# A mouse that leaves its receiver for a wired id while it charges: the wired id
# feeds the receiver's icon, so one mouse keeps one icon (#691, as in rapoo.py) -
# cable id -> (receiver id, the model code both must carry). Cables are polled after
# the receivers (PIDS order), so the receiver's model is known first.
CABLE_ICON = {0xFA41: (0xFA60, 0x41)}
# Receivers whose model code names the mouse (one code per model, in every frame):
# there a kept level is reused only for the model that sent it. The fa65 family
# changes its code with the frame type (0x95 level, 0x93 charging), so not there.
ONE_CODE_PER_MOUSE = {receiver for receiver, _ in CABLE_ICON.values()}
# PR #407, pinned 675198a6b37bb221, Delux M900 Pro receiver capture:
# 1D57:FA65, input 03 3F 40 01 4A = 74%. This adds a passive observed
# model, not a request or a claim about its FA60 sibling.
# An Attack Shark X11 revision announces the X11 shape under model code 0x07
# on the fa60 receiver (manufacturer string "LXDDZ"): a read-only probe of
# 000a:0000 caught `03 07 40 01 5f` = 95 %, repeating while the mouse is awake.
# The Inphic IN6 announces the X11 shape under model code 0x41 on its fa60 receiver
# (manufacturer string "Beken"): its owner's read-only probe of 000a:0000 caught
# `03 41 40 01 30` = 48 %, every ~4 s, while INPHIC HUB showed 48 % (#691).
# Keyed by the icon's id and the model whose reading the icon shows.
MODEL_NAMES = {(0xFA65, 0x3F): "Delux M900 Pro", (0xFA60, 0x07): "Attack Shark X11",
               (0xFA60, 0x41): "Inphic IN6", (0xFA41, 0x41): "Inphic IN6"}

REPORT_ID = 0x03                    # hidapi hands it back first on Windows
CMD_BATTERY = 0x40
SUB_FULL = 0x02                     # charge complete: the app shows 100 %
SUB_CHARGING = 0x03                 # on the cable: the app runs its animation
# Not every model means "full" by 0x02: the X3 Max sends it one minute after plugging
# in at 67 %, so there it is the charging state and the last level stays (#228).
FULL_IS_CHARGING_MODELS = (0x4E,)
X6_EVENT = 0x10                     # the X6/R1 generation's status event; its
                                    # heartbeat level arrives in X6_STEP steps
X6_STEP = 10
LEVEL_MIN, LEVEL_MAX = 1, 100

READ_SIZE = 100                     # the vendor app's read buffer
READ_TIMEOUT_MS = 250
READ_ATTEMPTS = 5                   # ~1.2 s on the remembered collection
# The Delux/FA65 reports can be farther apart; keep FA60's existing budget.
PID_READ_ATTEMPTS = {0xFA65: 12, 0xFA60: READ_ATTEMPTS}
SWEEP_ATTEMPTS = 2                  # ... and per collection while looking
MAX_CANDIDATES = 4
FRAME_HISTORY = 12                  # frames kept per receiver for the diagnostics
ONLINE_FRESH = 90                   # s: how long one observed frame keeps the
                                    # icon lit even if a poll misses the next one
ASLEEP_KEEP = 300                   # s: then greyed, then gone
DETECT_RETRY = 60                   # s: while no collection has ever answered, sweep at
                                    # most this often - a mouse switched on just after
                                    # the app starts must not wait RESWEEP_AFTER for it
RESWEEP_AFTER = 600                 # s: a known collection quiet this long gets the
                                    # other candidates swept again - at most once
                                    # per window, so an off mouse does not sweep
                                    # every poll (#181 review, @ahmedkhursheed23)

STATUS_USAGE = (0x000A, 0x0000)     # where INPHIC HUB reads the frames
VENDOR_USAGE = (0xFF00, 0x0001)     # its second handle (writes); tried second
MOUSE_USAGE = (0x0001, 0x0002)      # never opened: the OS owns the pointer stream
KEYBOARD_USAGE = (0x0001, 0x0006)   # the keyboard collections are left to it too


def parse_frame(frame, models) -> Optional[Tuple[Optional[int], bool]]:
    """(level, charging) from a device report, or None when it is not one.

    models: the model codes proven for the receiver at hand - each receiver of
    the family only reads the codes seen on it.
    level is None when the frame only carries the charging state - the level
    from the last full report stays on screen, as in the vendor app.
    """
    if not frame:
        return None
    f = list(frame)
    if f[0] == REPORT_ID:            # hidapi hands the report id back
        f = f[1:]
    if len(f) < 4:
        return None
    if f[0] not in models or f[1] != CMD_BATTERY:
        return None
    if f[0] == X6_EVENT:
        # Captured on an R1 via its receiver: 03 10 40 03 07 while charging,
        # then 03 10 40 01 08 on battery. The level stays valid in both states.
        level = f[3] * X6_STEP
        if LEVEL_MIN <= level <= LEVEL_MAX:
            return level, f[2] == SUB_CHARGING
        return None
    if f[2] == SUB_CHARGING:
        return None, True
    if f[2] == SUB_FULL:
        if f[0] in FULL_IS_CHARGING_MODELS:
            # the X3 Max's cable state, not "full": a 67 % mouse showed 100 % with our
            # previous mapping (#228, @ThePowerHoster's run)
            return None, True
        return 100, True
    level = f[3]
    if LEVEL_MIN <= level <= LEVEL_MAX:
        return level, False
    return None


def candidates(ifaces: List[dict]) -> List[dict]:
    """The collections to try, best first: the vendor app's status collection,
    its vendor page, then the rest. The mouse and keyboard collections are
    never opened - the OS owns those streams."""
    def rank(d: dict) -> tuple:
        usage = (d.get("usage_page", 0), d.get("usage", 0))
        if usage == STATUS_USAGE:
            return (0,)
        if usage == VENDOR_USAGE:
            return (1,)
        return (2,)

    seen = set()
    out = []
    for d in ifaces:
        if (d.get("usage_page"), d.get("usage")) in (MOUSE_USAGE, KEYBOARD_USAGE):
            continue
        key = d.get("path")
        if key in seen:
            continue
        seen.add(key)
        out.append(d)
    return sorted(out, key=rank)


class InphicProvider(Provider):
    name = "inphic"

    def __init__(self):
        self._diag: List[str] = []
        self._last: Dict[int, Tuple[Optional[int], float]] = {}    # pid -> (level, when)
        self._charging: Dict[int, bool] = {}
        self._chosen: Dict[int, bytes] = {}                        # pid -> collection path
        self._hist: Dict[int, List[str]] = {}                      # pid -> recent frames
        self._swept: Dict[int, float] = {}                         # pid -> last sweep
        self._model: Dict[int, int] = {}                           # pid -> model code seen
        self._owner: Dict[int, Optional[int]] = {}                 # icon -> model shown
        self._cable_icon: Dict[int, int] = {}                      # cable id -> icon used
        self._on_cable: set = set()                                # cable ids present

    def _remember(self, pid: int, r, got) -> None:
        """Keep the last few frames per receiver for the diagnostics file (#228).

        A dump is taken after the fact, so the frame that arrived at plug-in time is
        gone from the live window by then - the history keeps it.
        """
        stamp = datetime.fromtimestamp(time.time()).strftime("%H:%M:%S")
        line = (f"{stamp} {hexdump(r, 20)}"
                + (f"  -> level {got[0]}, "
                   f"{'charging' if got[1] else 'on battery'}" if got
                   else "  (not a battery frame)"))
        rows = self._hist.setdefault(pid, [])
        rows.append(line)
        del rows[:-FRAME_HISTORY]

    def _listen(self, d: dict, attempts: int,
                models: Tuple[int, ...], pid: int) -> Optional[Tuple[Optional[int], bool]]:
        dev = hid.device()
        try:
            dev.open_path(d["path"])
        except (OSError, IOError) as e:
            self._diag.append(f"    open: {e}")
            return None
        try:
            pending = None
            for _ in range(attempts):
                r = dev.read(READ_SIZE, READ_TIMEOUT_MS)
                if not r:
                    continue             # the frames come by themselves
                got = parse_frame(r, models)
                self._remember(pid, r, got)
                self._diag.append(f"    report: {hexdump(r, 20)}"
                                  + (f"  -> level {got[0]}, "
                                     f"{'charging' if got[1] else 'on battery'}" if got
                                     else "  (not a battery frame)"))
                if got is None:
                    continue
                self._model[pid] = r[1] if r[0] == REPORT_ID else r[0]
                if got[0] is not None:
                    # a level frame after a charging one: the level is fresh and the
                    # cable is still in (#228 follow-up - the first frame used to end
                    # the read, freezing the level until the cable came out)
                    return (got[0], True) if pending is not None else got
                # charging (or full) with no level: the last level stays on screen,
                # but the rest of the window may still carry one
                pending = got
            if pending is not None:
                return pending
            self._diag.append("    no frame in the window "
                              "(the mouse announces every couple of seconds)")
            return None
        except (OSError, IOError, ValueError) as e:
            self._diag.append(f"    read error: {e}")
            return None
        finally:
            try:
                dev.close()
            except Exception:
                pass

    def _icon(self, pid: int) -> int:
        """The icon a transport feeds. A cable id joins its receiver's icon only
        while the receiver's frames are its own model, or it has sent none - fa60
        also carries other mice (PR #715 review)."""
        if pid not in CABLE_ICON:
            return pid
        receiver, code = CABLE_ICON[pid]
        return receiver if self._model.get(receiver) in (None, code) else pid

    def _poll_pid(self, pid: int, name: str, models: Tuple[int, ...],
                  mine: List[dict]) -> Optional[DeviceStatus]:
        icon = self._icon(pid)               # state is per icon, so the level survives
        if pid in CABLE_ICON:                # the switch between receiver and cable
            self._cable_icon[pid] = icon
        key = f"inphic:{icon:04x}"
        # the model of the icon's reading names the header too, as on the icon (#691)
        shown = self._owner.get(icon, self._model.get(pid))
        self._diag.append(f"[Inphic] pid={pid:04x} "
                          f"'{MODEL_NAMES.get((icon, shown), name)}' "
                          f"product='{(mine[0].get('product_string') or '').strip()}'")

        order = candidates(mine)
        chosen = self._chosen.get(pid)
        known = chosen is not None and any(d["path"] == chosen for d in order)
        last = self._last.get(icon)
        now = time.time()
        since_heard = now - last[1] if last else None
        since_sweep = now - self._swept.get(pid, 0.0)
        # A known collection is listened to alone; the others are swept again only
        # while there is none, when the known one has left the enumeration, or once
        # the known one has been quiet for RESWEEP_AFTER - not on every poll, or a
        # mouse that is off overnight would sweep every collection each time
        # (review by @ahmedkhursheed23).
        if chosen is None:
            sweep = since_sweep >= DETECT_RETRY   # never seen: sweep, but not every poll
        elif not known:
            sweep = since_sweep >= RESWEEP_AFTER
        else:
            sweep = (since_heard is not None and since_heard >= RESWEEP_AFTER
                     and since_sweep >= RESWEEP_AFTER)
        if sweep:
            self._swept[pid] = now
        if chosen is not None:
            order = sorted(order, key=lambda d: d["path"] != chosen)
        if sweep:
            budget = order[:MAX_CANDIDATES]
        elif chosen is not None:
            budget = order[:1]        # the known collection alone is enough
        else:
            # Nothing learned yet and the sweep is on its back-off: listen on the
            # family's status collection anyway. It is a single collection, and it is
            # the one that answered on every device seen so far - while a poll that
            # listened nowhere left the diagnostics empty, so a report could not even
            # show whether anything was tried (#228).
            budget = [d for d in order
                      if (d.get("usage_page"), d.get("usage")) == STATUS_USAGE][:1]
            if not budget:
                self._diag.append("  detection back-off; the next sweep comes later")
        got = None
        for d in budget:
            is_chosen = d["path"] == chosen
            # The vendor app's own collection gets the full window while looking
            # for it; the rest only get a short listen before moving on.
            patience = (d.get("usage_page"), d.get("usage")) == STATUS_USAGE
            attempts = (PID_READ_ATTEMPTS.get(pid, READ_ATTEMPTS)
                        if is_chosen or patience else SWEEP_ATTEMPTS)
            self._diag.append(f"  listening on iface={d.get('interface_number')} "
                              f"usage={d.get('usage_page', 0):04x}:{d.get('usage', 0):04x}")
            got = self._listen(d, attempts, models, pid)
            if got is not None:
                if chosen != d["path"]:
                    self._chosen[pid] = d["path"]
                break

        if got is not None:
            level, charging = got
            ts = time.time()
            model = self._model.get(pid)
            if level is not None:
                self._last[icon] = (level, ts)
            elif last is not None and (self._owner.get(icon) == model
                                       or icon not in ONE_CODE_PER_MOUSE):
                self._last[icon] = (last[0], ts)      # a frame with no level: heartbeat
            else:
                # charging before any level was seen, or the kept level is another
                # model's (PR #715 review): no level rather than a borrowed one
                self._last[icon] = (None, ts)
            self._owner[icon] = model
            self._charging[icon] = charging
            name = MODEL_NAMES.get((icon, model), name)
            return DeviceStatus(key, name, self._last[icon][0], charging, True,
                                "inphic", kind="mouse")

        # No frame in the window. The pushes come every couple of seconds, so a
        # single miss says nothing yet: the last level stays lit for a while,
        # then greys out, then the icon is hidden until the next frame.
        name = MODEL_NAMES.get((icon, self._owner.get(icon)), name)
        if pid in CABLE_ICON and icon != pid and \
                self._owner.get(icon) not in (None, CABLE_ICON[pid][1]):
            return None     # the receiver's icon holds another model's reading: not ours
        if last is not None:
            age = time.time() - last[1]
            if age < ASLEEP_KEEP:
                return DeviceStatus(key, name, last[0], self._charging.get(icon, False),
                                    age < ONLINE_FRESH, "inphic", kind="mouse")
        return None

    def poll(self) -> List[DeviceStatus]:
        self._diag = []
        if hid is None:
            return []
        try:
            infos = hidlist.enumerate(VID)
        except Exception as e:  # pragma: no cover
            log.warning("hid.enumerate(inphic): %s", e)
            return []
        present = {d.get("product_id") for d in infos}
        for pid, (receiver, _) in CABLE_ICON.items():
            if pid in self._on_cable and pid not in present:
                # the cable came out: the mouse is back on battery, whatever the last
                # frame said, until its receiver announces again
                self._charging[self._cable_icon.get(pid, receiver)] = False
        self._on_cable = {pid for pid in CABLE_ICON if pid in present}
        for receiver, _ in CABLE_ICON.values():
            if receiver not in present:
                # the model belongs to the receiver's current connection: an unplugged
                # X11's code must not decide which icon a wired IN6 uses (PR #715 review)
                self._model.pop(receiver, None)
        by_key: Dict[str, DeviceStatus] = {}
        for pid, (name, models) in PIDS.items():
            mine = [d for d in infos if d.get("product_id") == pid]
            if not mine:
                continue
            st = self._poll_pid(pid, name, models, mine)
            if st is None:
                continue
            seen = by_key.get(st.key)
            # receiver and cable on one icon: a live reading beats a kept one, and
            # of two live ones the charging one wins - the cable is in
            if seen is None or (st.online, st.charging) > (seen.online, seen.charging):
                by_key[st.key] = st
        out = list(by_key.values())
        if self._hist:
            self._diag.append("  recent frames (newest last):")
            for pid in sorted(self._hist):
                self._diag.append(f"    pid={pid:04x}")
                for line in self._hist[pid]:
                    self._diag.append("      " + line)
        return out

    def diagnostics(self) -> List[str]:
        return list(self._diag)
