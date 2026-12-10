"""#660: a poll the transport turned away before any device I/O doesn't trip the breaker.

The owner's log (test build 5): while Windows set up the Pulsar on its cable, a full
HID enumeration held the transport's discovery slot. Pulsar's own enumeration was
refused three times ("native transport busy or at capacity") within 15 s, which opened
its circuit breaker, and the wired mouse showed charging only after the 60 s cooldown,
about 1:20 after the cable went in. No device was touched by any of those three polls.
Fake time, the real TransportRuntime and PollingRuntime; no native I/O.
"""
import time
import unittest

from halo import polling
from halo.hid_transport import TransportRuntime
from halo.polling import PollingRuntime
from providers.base import DeviceStatus
from test_experimental_polling import Clock, FakeProvider

WIRED = "pulsar:37103524"


class Mouse(FakeProvider):
    """A Pulsar-like reader: every poll enumerates through the transport first."""

    def __init__(self, transport):
        super().__init__("pulsar", WIRED)
        self.transport = transport
        self.values = [DeviceStatus(WIRED, "Pulsar X2 CrazyLight Medium (wired)", 31,
                                    charging=True, source="pulsar")]

    def poll(self):
        self.calls.append("poll")
        self.transport.invoke(lambda: None, "hid-discovery")
        return list(self.values)


class RefusalTests(unittest.TestCase):
    def setUp(self):
        self.clock = Clock()
        self.transport = TransportRuntime(timeout=1)
        self.busy = False
        submit = self.transport.scheduler.submit
        self.transport.scheduler.submit = (
            lambda *a, **k: None if self.busy else submit(*a, **k))
        self.provider = Mouse(self.transport)
        self.runtime = PollingRuntime([self.provider], lambda _full: None, clock=self.clock,
                                      provider_scope=self.transport.provider_scope,
                                      transport_idle=self.transport.transport_idle,
                                      cancel_owner=self.transport.cancel_owner)
        self.slot = self.runtime._slots["pulsar:0"]
        self.runtime.configure(set())
        self.runtime.request_poll()
        self.wait_polls(1)
        self.assertIn(WIRED, self.runtime.consume().fresh_keys)

    def tearDown(self):
        self.busy = False
        self.assertTrue(self.runtime.close(0.5))
        self.transport.close()

    def wait_polls(self, count):
        end = time.monotonic() + 2
        while time.monotonic() < end:
            self.runtime.pump()
            if len(self.provider.calls) == count and not self.slot.running:
                return
            time.sleep(0.001)
        self.fail(f"poll {count} did not run (made {len(self.provider.calls)})")

    def test_three_refusals_then_the_next_poll_reads_the_cable_without_a_cooldown(self):
        self.busy = True
        self.runtime.request_poll()
        with self.assertLogs("halo_battery", "WARNING") as logged:
            for refused in (1, 2, 3):
                self.wait_polls(1 + refused)
                self.assertEqual((refused, 0, False),
                                 (self.slot.refusals, self.slot.failures, self.slot.circuit))
                self.assertEqual(self.clock() + polling._REFUSAL_RETRY, self.slot.retry_at)
                self.clock.advance(polling._REFUSAL_RETRY)
        self.assertIn("before any device I/O", logged.output[0])
        self.busy = False
        self.wait_polls(5)                               # 15 s after the first refusal
        batch = self.runtime.consume()
        self.assertIn(WIRED, batch.fresh_keys)
        status = next(s for s in batch.hid if s.key == WIRED)
        self.assertEqual((31, True, False), (status.level, status.charging, status.polling_stale))
        self.assertEqual((0, 0, False), (self.slot.refusals, self.slot.failures, self.slot.circuit))

    def test_after_a_minute_of_refusals_the_normal_backoff_applies(self):
        self.busy = True
        self.runtime.request_poll()
        with self.assertLogs("halo_battery", "WARNING"):
            for refused in range(1, polling._REFUSAL_LIMIT + 1):
                self.wait_polls(1 + refused)
                self.clock.advance(polling._REFUSAL_RETRY)
            self.assertEqual((polling._REFUSAL_LIMIT, 0), (self.slot.refusals, self.slot.failures))
            self.wait_polls(2 + polling._REFUSAL_LIMIT)
        self.assertEqual((polling._REFUSAL_LIMIT, 1), (self.slot.refusals, self.slot.failures))
        self.busy = False
        self.clock.advance(5)
        self.wait_polls(3 + polling._REFUSAL_LIMIT)
        self.assertEqual((0, 0), (self.slot.refusals, self.slot.failures))

    def test_a_real_failure_in_the_same_poll_still_counts(self):
        def poll():
            self.provider.calls.append("poll")
            self.busy = True
            try:
                self.transport.invoke(lambda: None, "hid-discovery")   # refused
            except OSError:
                pass
            self.busy = False
            self.transport.invoke(self.broken, "pulsar-dongle")         # device I/O fails
        self.provider.poll = poll
        self.runtime.request_poll()
        with self.assertLogs("halo_battery", "WARNING"):
            self.wait_polls(2)
        self.assertEqual((0, 1), (self.slot.refusals, self.slot.failures))

    @staticmethod
    def broken():
        raise OSError(31, "A device attached to the system is not functioning")


class ScopeRefusalTests(unittest.TestCase):
    """ScopeStatus.refused: set only while every failure was an admission refusal."""

    def setUp(self):
        self.transport = TransportRuntime(timeout=1)
        self.busy = False
        submit = self.transport.scheduler.submit
        self.transport.scheduler.submit = (
            lambda *a, **k: None if self.busy else submit(*a, **k))

    def tearDown(self):
        self.transport.close()

    def refuse(self):
        self.busy = True
        try:
            with self.assertRaises(OSError):
                self.transport.invoke(lambda: None, "hid-discovery")
        finally:
            self.busy = False

    def fail_io(self):
        with self.assertRaises(OSError):
            self.transport.invoke(RefusalTests.broken, "pulsar-dongle")

    def test_refusals_only(self):
        with self.transport.provider_scope("pulsar:0") as scope:
            self.refuse()
            self.refuse()
        self.assertEqual((True, True), (scope.failed, scope.refused))

    def test_a_failure_before_or_after_a_refusal_clears_it(self):
        for steps in ((self.fail_io, self.refuse), (self.refuse, self.fail_io)):
            with self.transport.provider_scope("pulsar:0") as scope:
                for step in steps:
                    step()
            self.assertEqual((True, False), (scope.failed, scope.refused), steps)

    def test_a_refusal_escaping_a_device_scope_reaches_the_provider(self):
        with self.transport.provider_scope("pulsar:0") as scope:
            with self.assertRaises(OSError):
                with self.transport.device_scope():
                    self.busy = True
                    try:
                        self.transport.invoke(lambda: None, "hid-discovery")
                    finally:
                        self.busy = False
        self.assertEqual((True, True), (scope.failed, scope.refused))
        with self.transport.provider_scope("pulsar:0") as scope:
            self.fail_io()
            with self.assertRaises(OSError):
                with self.transport.device_scope():
                    self.refuse()
                    raise OSError("escaped")
        self.assertEqual((True, False), (scope.failed, scope.refused))

    def test_cancelling_the_owner_is_not_a_refusal(self):
        with self.transport.provider_scope("pulsar:0") as scope:
            self.refuse()
            self.transport.cancel_owner("pulsar:0")
        self.assertEqual((True, True, False), (scope.failed, scope.cancelled, scope.refused))


if __name__ == "__main__":
    unittest.main()
