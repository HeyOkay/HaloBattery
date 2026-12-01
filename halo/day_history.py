"""Bounded wall-clock observations, independent of the discharge-rate history.

Each packed segment is (start, end, level, flags), four native doubles (32 bytes).
Equal readings extend a segment; different readings close the previous segment.
Continuity is accepted only between polls <= MAX_GAP apart, never across load.
Snapshots aggregate covered seconds, not unobserved gaps. Mixed charging bins
report its time fraction, not an invented binary state. DST repeats share their
civil half-hour bin; nonexistent civil bins stay empty. No forecast is generated.
"""
from __future__ import annotations

from array import array
from datetime import datetime, time as day_time, timedelta
import json
import math
import os
import threading
import time

MAX_GAP = 600.0
RETENTION = 48 * 3600.0
MAX_DEVICES = 128
MAX_SEGMENTS = 512
MAX_FILE_BYTES = 4 * 1024 * 1024
SAVE_EVERY = 300.0
ONLINE, CHARGING, KNOWN, COARSE, ASLEEP = 1, 2, 4, 8, 16


def _timestamp(value):
    return type(value) in (int, float) and 0 <= value <= 253402214400 and math.isfinite(value)


class DayHistory:
    def __init__(self, path=None):
        self.path = path
        self._lock = threading.RLock()
        self._devices = {}
        self._live = set()
        self._saved = 0.0
        self.dirty = False

    def _prune(self, now):
        cutoff = now - RETENTION
        for key in list(self._devices):
            rows = self._devices[key]
            while rows and rows[1] < cutoff:
                del rows[:4]
            if not rows:
                del self._devices[key]
                self._live.discard(key)
        while len(self._devices) > MAX_DEVICES:
            oldest = min(self._devices, key=lambda key: self._devices[key][-3])
            del self._devices[oldest]
            self._live.discard(oldest)

    def record(self, key, level, charging, online, now, *, charging_known=True,
               asleep=False, coarse=False):
        if not isinstance(key, str) or not key or len(key) > 512 or not _timestamp(now):
            return
        if level is not None and (type(level) is not int or not 0 <= level <= 100):
            level = None
        flags = ((ONLINE if online is True else 0) | (CHARGING if charging is True else 0)
                 | (KNOWN if charging_known is True else 0) | (COARSE if coarse is True else 0)
                 | (ASLEEP if asleep is True else 0))
        value = -1 if level is None else level
        with self._lock:
            self._prune(now)

            rows = self._devices.setdefault(key, array('d'))
            if rows and now < rows[-3]:
                return  # clock rollback cannot create negative/overlapping spans
            continuous = bool(rows and key in self._live and now - rows[-3] <= MAX_GAP)
            same = bool(rows and rows[-2] == value and rows[-1] == flags)
            if continuous:
                rows[-3] = now
            if not continuous or not same:
                rows.extend((now, now, value, flags))
                if len(rows) > MAX_SEGMENTS * 4:
                    del rows[:-MAX_SEGMENTS * 4]
            self._live.add(key)
            self.dirty = True
            self._prune(now)

    def migrate_device_keys(self, aliases):
        """Keep the current identity's journal on collisions, without joining spans."""
        if not isinstance(aliases, dict):
            return False
        changed = False
        with self._lock:
            for old, new in aliases.items():
                if (old == new or old not in self._devices or not isinstance(new, str)
                        or not new or len(new) > 512):
                    continue
                rows = self._devices.pop(old)
                self._devices.setdefault(new, rows)
                self._live.discard(old)
                self._live.discard(new)
                changed = True
            self.dirty = self.dirty or changed
        return changed

    def snapshot(self, key, now=None, *, tz=None):
        now = time.time() if now is None else now
        if not _timestamp(now):
            raise ValueError('invalid snapshot timestamp')
        current = datetime.fromtimestamp(now, tz)
        midnight = datetime.combine(current.date(), day_time(), tzinfo=tz)
        start = midnight.timestamp()
        end = (midnight + timedelta(days=1)).timestamp()
        bins = [dict(level=None, coverage=0.0, charging_fraction=None,
                     charging=False, approximate=False, charging_known=True,
                     observed=False) for _ in range(48)]
        totals = [[0.0, 0.0, 0.0] for _ in range(48)]
        with self._lock:
            rows = array('d', self._devices.get(key, ()))
        for offset in range(0, len(rows), 4):
            a, b, level, packed = rows[offset:offset + 4]
            flags = int(packed)
            if level < 0 or not flags & ONLINE or flags & ASLEEP:
                continue
            a, b = max(a, start), min(b, now, end)
            if b < a or a >= end:
                continue
            # Observations are visible even before another poll proves duration.
            local = datetime.fromtimestamp(a, tz)
            slot = local.hour * 2 + local.minute // 30
            bins[slot]['observed'] = True
            bins[slot]['charging'] |= bool(flags & CHARGING and flags & KNOWN)
            bins[slot]['approximate'] |= bool(flags & COARSE)
            bins[slot]['charging_known'] &= bool(flags & KNOWN)
            if bins[slot]['level'] is None:
                bins[slot]['level'] = int(level)
            while a < b:
                # Determine the next *real* civil boundary; this also handles
                # quarter-hour UTC offsets and repeated/skipped DST hours.
                local = datetime.fromtimestamp(a, tz)
                seconds = (30 - local.minute % 30) * 60 - local.second - local.microsecond / 1e6
                stop = min(b, a + max(seconds, 0.000001))
                slot = local.hour * 2 + local.minute // 30
                duration = stop - a
                totals[slot][0] += duration * level
                totals[slot][1] += duration
                totals[slot][2] += duration if flags & CHARGING and flags & KNOWN else 0
                cell = bins[slot]
                cell['observed'] = True
                cell['charging'] |= bool(flags & CHARGING and flags & KNOWN)
                cell['approximate'] |= bool(flags & COARSE)
                cell['charging_known'] &= bool(flags & KNOWN)
                a = stop
        for cell, (weighted, duration, charging) in zip(bins, totals):
            if duration:
                cell.update(level=weighted / duration, coverage=duration,
                            charging_fraction=charging / duration if cell['charging_known'] else None)
        return dict(start=start, end=end, now=now, bins=bins)

    def load(self, now=None):
        now = time.time() if now is None else now
        if not self.path or not _timestamp(now):
            return
        try:
            with open(self.path, 'rb') as stream:
                content = stream.read(MAX_FILE_BYTES + 1)
            if len(content) > MAX_FILE_BYTES:
                return
            data = json.loads(content)
            entries = (data.get('devices') if isinstance(data, dict)
                       and type(data.get('version')) is int and data['version'] == 1 else None)
            if not isinstance(entries, dict):
                return
        except (OSError, ValueError, RecursionError):
            return
        accepted = {}
        for key, values in list(entries.items())[:MAX_DEVICES]:
            if not isinstance(key, str) or not key or len(key) > 512 or not isinstance(values, list):
                continue
            rows = array('d')
            if len(values) % 4:
                continue
            previous = -1
            for i in range(max(0, len(values) - MAX_SEGMENTS * 4), len(values), 4):
                a, b, level, flags = values[i:i + 4]
                if (not _timestamp(a) or not _timestamp(b) or a < previous or b < a or b > now
                        or type(level) not in (int, float) or not -1 <= level <= 100
                        or not math.isfinite(level) or level != int(level)
                        or type(flags) not in (int, float) or not 0 <= flags <= 31
                        or not math.isfinite(flags) or flags != int(flags)):
                    rows = array('d')
                    break
                previous = b
                if b >= now - RETENTION:
                    rows.extend((a, b, level, flags))
            if rows:
                accepted[key] = rows
        with self._lock:
            self._devices = accepted
            self._live.clear()  # a restart never proves continuity
            self.dirty = False

    def save(self, force=False, now=None):
        now = time.time() if now is None else now
        if not self.path or not _timestamp(now):
            return
        with self._lock:
            if not self.dirty or (not force and now - self._saved < SAVE_EVERY):
                return
            self._prune(now)
            temporary = os.fspath(self.path) + '.tmp'
            try:
                with open(temporary, 'w', encoding='utf-8') as stream:
                    json.dump(dict(version=1, devices={k: list(v) for k, v in self._devices.items()}),
                              stream, separators=(',', ':'), allow_nan=False)
                    stream.flush()
                    os.fsync(stream.fileno())
                os.replace(temporary, self.path)
            except OSError:
                try:
                    os.remove(temporary)
                except OSError:
                    pass
                return
            self.dirty = False
            self._saved = now
