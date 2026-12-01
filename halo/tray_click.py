"""Single/double click arbitration; scheduling belongs to the tray's message loop."""
from __future__ import annotations


class ClickSequence:
    def __init__(self, single, double, schedule, cancel, interval):
        self.single, self.double = single, double
        self.schedule, self.cancel = schedule, cancel
        self.interval = interval
        self.last = None
        self.suppress_release = False
        self.pending = False

    def clear(self):
        if self.pending:
            self.cancel()
        self.pending = False
        self.last = None

    def release(self, now):
        if self.suppress_release:
            self.suppress_release = False
            return
        if self.last is not None and 0 <= now - self.last <= self.interval:
            self.clear()
            self.double()
        else:
            self.clear()
            self.last, self.pending = now, True
            self.schedule()

    def double_click(self):
        self.clear()
        self.suppress_release = True
        self.double()

    def expire(self):
        if self.pending:
            self.clear()
            self.single()
