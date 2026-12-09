"""Logitech physical receiver isolation through real transport and polling.

Only fake native requests and existing independent HID++ wire fixtures; no
Windows API, hardware or network. Native errno 87 is injected at completion.
"""
import time
import types
import unittest
from unittest.mock import patch

from halo.hid_transport import HidDevice, ReportCaps, TransportRuntime
from halo.native_io import Completion
from halo.polling import PollingRuntime
from providers import logitech as L
from test_experimental_hid import Api, Metadata, Owner, Request
from test_logitech import FakeBus, FakeHidpp, entry


class BusApi(Api):
    def __init__(self, bus):
        super().__init__()
        self.bus, self.failures = bus, {}
        self.enumeration_error = None

    def open_path(self, path, **kwargs):
        if self.failures.get(path) == "open":
            raise OSError(87, "private-path-and-serial")
        owner = Owner()
        owner.path = path.encode()
        self.bus.queues.setdefault(owner.path, [])
        self.owners.append(owner)
        return owner

    def create_write(self, owner, data):
        request = Request(b"", transferred=len(data))
        if self.failures.get(owner.path.decode()) == "write":
            request.completion = Completion(False, 87, 0, b"", False)
        else:
            self.bus.write(owner.path, list(data))
        self.requests.append(request)
        return request

    def create_read(self, owner, size):
        api = self

        class BusRead(Request):
            def poll(self):
                queue = api.bus.queues.get(owner.path, [])
                if self.completion is None and api.failures.get(owner.path.decode()) == "read":
                    self.completion = Completion(False, 87, 0, b"", False)
                if self.completion is None and queue:
                    self.complete(bytes(queue.pop(0)))
                return super().poll()

        request = BusRead()
        self.requests.append(request)
        return request


class LogitechIsolationTests(unittest.TestCase):
    def setUp(self):
        self.entries = [
            entry(0x0AB5, 0xFF00, 1, b"g-short"),
            entry(0x0AB5, 0xFF43, 0x0202, b"g-long"),
            entry(0xC54F, 0xFF43, 0x0301, b"x-short", "USB Receiver"),
            entry(0xC54F, 0xFF43, 0x0302, b"x-long", "USB Receiver"),
        ]
        self.headset = FakeHidpp({0x1F20: (8, {0: [0x0F, 0x7B, 1]})})
        self.mouse = FakeHidpp({0x1000: (6, {0: [41, 0, 0]})})
        self.bus = FakeBus({b"g-long": ({255: self.headset}, b"g-short"),
                            b"x-long": ({1: self.mouse}, b"x-short")})
        self.api = BusApi(self.bus)
        self.transport = TransportRuntime(api=self.api, timeout=.5)
        self.metadata = Metadata(ReportCaps(64, 20, 20))
        self.module = types.SimpleNamespace(device=None, enumerate=self.enumerate)
        self.transport.install(self.module)
        self.module.device = lambda: HidDevice(self.transport, metadata=self.metadata)
        self.patches = [patch.object(L, "hid", self.module),
                        patch.object(L, "hidlist", types.SimpleNamespace(enumerate=self.module.enumerate)),
                        patch.object(L, "TIMEOUT", .03), patch.object(L, "PING_TIMEOUT", .05)]
        for item in self.patches:
            item.start()
        self.provider = L.LogitechProvider()
        self.runtime = PollingRuntime([self.provider], lambda _full: None,
                                      provider_scope=self.transport.provider_scope,
                                      transport_idle=self.transport.transport_idle,
                                      cancel_owner=self.transport.cancel_owner)
        self.runtime.configure(set())

    def enumerate(self, *args):
        if self.api.enumeration_error:
            raise self.api.enumeration_error
        return list(self.entries)

    def tearDown(self):
        self.assertTrue(self.runtime.close(.5))
        self.assertTrue(self.transport.close(.5), self.transport.diagnostics())
        for item in reversed(self.patches):
            item.stop()

    def poll(self):
        slot = self.runtime._slots["logitech:0"]
        self.runtime.request_poll(force=True)
        deadline = time.monotonic() + 8
        while time.monotonic() < deadline:
            self.runtime.pump()
            if not slot.running and slot.statuses and not self.runtime.stats()["queued"]:
                return self.runtime.consume()
            # Failed jobs retain a queued retry; don't advance the real clock.
            if slot.failures and not slot.running:
                return self.runtime.consume()
            time.sleep(.002)
        self.fail("poll did not finish")

    @staticmethod
    def by_key(batch):
        return {s.key: s for s in batch.hid}

    def assert_isolated(self, batch, failed, live, level=41):
        values = self.by_key(batch)
        self.assertEqual(batch.fresh_keys, {live})
        self.assertTrue(values[failed].polling_stale)
        self.assertFalse(values[failed].online)
        self.assertFalse(values[failed].charging_known)
        self.assertEqual(values[live].level, level)
        self.assertTrue(values[live].online)
        self.assertFalse(values[live].polling_stale)
        self.assertEqual(self.runtime._slots["logitech:0"].failures, 0)

    def test_g733_errno87_does_not_discard_pro_x3_and_recovers(self):
        self.poll()
        self.api.failures["g-long"] = "write"
        self.mouse.features[0x1000][1][0][0] = 42
        batch = self.poll()
        self.assert_isolated(batch, "logitech:0ab5:255", "logitech:c54f:1", 42)
        diagnostics = "\n".join(self.provider.diagnostics())
        self.assertIn("pid=0ab5", diagnostics)
        self.assertIn("write collection=long", diagnostics)
        self.assertIn("errno=87", diagnostics)
        self.assertNotIn("private-path-and-serial", diagnostics)
        self.assertTrue(all(request.disposed for request in self.api.requests))
        self.api.failures.clear()
        batch = self.poll()
        self.assertEqual(len(batch.fresh_keys), 2)
        self.assertTrue(all(s.online and not s.polling_stale for s in batch.hid))

    def test_reverse_isolation_preserves_headset(self):
        self.poll()
        self.api.failures["x-long"] = "write"
        self.assert_isolated(self.poll(), "logitech:c54f:1", "logitech:0ab5:255", 76)

    def test_open_short_read_and_close_failures_are_contained(self):
        self.poll()
        for path, operation in (("g-long", "open"), ("g-short", "open"),
                                ("g-long", "read")):
            with self.subTest(path=path, operation=operation):
                self.api.failures = {path: operation}
                self.assert_isolated(self.poll(), "logitech:0ab5:255", "logitech:c54f:1")
        self.api.failures = {"x-short": "read"}
        self.assert_isolated(self.poll(), "logitech:c54f:1", "logitech:0ab5:255", 76)
        self.api.failures.clear()
        original = L._Channel.close

        def failed_close(channel):
            original(channel)
            if channel.long._key == self.headset_key:
                self.transport._failure(OSError(87, "private-path-and-serial"))

        # Capture a path key without performing any native call.
        import hashlib
        self.headset_key = "hid:" + hashlib.sha256(b"g-long").hexdigest()
        with patch.object(L._Channel, "close", failed_close):
            self.assert_isolated(self.poll(), "logitech:0ab5:255", "logitech:c54f:1")

    def test_offline_reply_is_not_a_transport_failure(self):
        self.poll()
        self.headset.error = 0x09
        batch = self.poll()
        headset = self.by_key(batch)["logitech:0ab5:255"]
        self.assertFalse(headset.online)
        self.assertFalse(headset.polling_stale)
        self.assertIn("logitech:c54f:1", batch.fresh_keys)

    def test_native_padding_keeps_short_register_queries_valid(self):
        self.bus.slots[b"x-long"][1] = FakeHidpp(error=1, registers={0x0D: [50, 0, 0x30]})
        batch = self.poll()
        mouse = self.by_key(batch)["logitech:c54f:1"]
        self.assertEqual(mouse.level, 50)
        self.assertIn(mouse.key, batch.fresh_keys)
        self.assertFalse(mouse.polling_stale)

    def test_failure_before_first_read_does_not_invent_headset(self):
        self.api.failures["g-long"] = "write"
        batch = self.poll()
        self.assertEqual(set(self.by_key(batch)), {"logitech:c54f:1"})
        self.assertEqual(batch.fresh_keys, {"logitech:c54f:1"})

    def test_enumeration_failure_is_global(self):
        self.poll()
        self.api.enumeration_error = OSError(87, "enumeration failed")
        batch = self.poll()
        self.assertFalse(batch.fresh_keys)
        self.assertTrue(all(s.polling_stale for s in batch.hid))
        self.assertEqual(self.runtime._slots["logitech:0"].failures, 1)

    def test_timeout_is_global_even_when_caught_by_channel(self):
        self.poll()
        original = L._Channel._call

        def timeout(channel, device, operation, *args):
            if operation == "write":
                self.transport._failure(TimeoutError("deadline"))
                raise TimeoutError("deadline")
            return original(channel, device, operation, *args)

        with patch.object(L._Channel, "_call", timeout):
            batch = self.poll()
        self.assertFalse(batch.fresh_keys)
        self.assertTrue(all(s.polling_stale for s in batch.hid))

    def test_failed_cache_expires_without_refreshing_timestamp(self):
        self.poll()
        self.api.failures["g-long"] = "write"
        key = "logitech:0ab5:255"
        status, timestamp = self.provider._last[key]
        self.poll()
        self.assertEqual(self.provider._last[key][1], timestamp)
        self.provider._last[key] = status, timestamp - L.ASLEEP_KEEP - 1
        self.assertNotIn(key, self.by_key(self.poll()))

    def test_two_receivers_with_same_pid_are_independent(self):
        other_long = b"hid#model#other&0001"
        other_short = b"hid#model#other&0000"
        self.entries.extend([entry(0x0AB5, 0xFF00, 1, other_short),
                             entry(0x0AB5, 0xFF43, 0x0202, other_long)])
        self.bus.slots[other_long] = {255: FakeHidpp({0x1000: (6, {0: [55, 0, 0]})})}
        self.bus.short_of[other_long] = other_short
        initial = self.poll()
        self.assertEqual(len(initial.hid), 3)
        self.api.failures["g-long"] = "write"
        batch = self.poll()
        other = next(s for s in batch.hid if s.level == 55)
        self.assertIn(other.key, batch.fresh_keys)
        self.assertFalse(other.polling_stale)
        self.assertEqual(len(batch.fresh_keys), 2)

    def test_close_failure_rolls_back_identity_and_discharge_cache(self):
        self.poll()
        before = (dict(self.provider._last), dict(self.provider._slot_key),
                  dict(self.provider._discharge))
        self.headset.features[0x0003] = (2, {0: [1, 1, 2, 3, 4]})
        self.headset.features[0x1F20][1][0] = [0x10, 0, 1]
        original = L._Channel.close

        def fail(channel):
            original(channel)
            self.transport._failure(OSError(87, "close"))

        with patch.object(L._Channel, "close", fail):
            batch = self.poll()
        self.assertFalse(batch.fresh_keys)
        self.assertEqual((self.provider._last, self.provider._slot_key,
                          self.provider._discharge), before)



class DeviceScopeSafetyTests(unittest.TestCase):
    def setUp(self):
        self.api = Api()
        self.transport = TransportRuntime(api=self.api, timeout=.08)

    def tearDown(self):
        self.assertTrue(self.transport.close(.5), self.transport.diagnostics())

    def test_opt_in_does_not_change_other_provider_scope_semantics(self):
        for isolated in (False, True):
            with self.subTest(isolated=isolated):
                with self.transport.provider_scope("test") as parent:
                    def fail():
                        raise OSError(87, "native error")
                    if isolated:
                        with self.transport.device_scope() as child:
                            with self.assertRaises(OSError):
                                self.transport.invoke(fail, "one")
                        self.assertTrue(child.failed)
                        self.assertFalse(child.unsafe)
                        self.assertFalse(parent.failed)
                    else:
                        with self.assertRaises(OSError):
                            self.transport.invoke(fail, "one")
                        self.assertTrue(parent.failed)

    def test_parent_failure_is_not_cleared_by_successful_device(self):
        with self.transport.provider_scope("test") as parent:
            self.transport._failure(OSError(87, "global"))
            with self.transport.device_scope():
                self.assertEqual(self.transport.invoke(lambda: 4, "one"), 4)
        self.assertTrue(parent.failed)

    def test_escaped_error_and_unretired_work_propagate(self):
        with self.transport.provider_scope("test") as parent:
            with self.assertRaises(OSError):
                with self.transport.device_scope():
                    self.transport._failure(OSError(87, "native"))
                    raise OSError("unhandled")
        self.assertTrue(parent.failed)
        with self.transport.provider_scope("test") as parent:
            with patch.object(self.transport, "transport_idle", return_value=False):
                with self.transport.device_scope() as child:
                    self.transport._failure(OSError(87, "native"))
            self.assertTrue(child.unsafe)
        self.assertTrue(parent.unsafe)

    def test_cancellation_reaches_child_and_parent(self):
        with self.transport.provider_scope("test") as parent:
            with self.transport.device_scope() as child:
                self.transport.cancel_owner("test")
                with self.assertRaises(TimeoutError):
                    self.transport.invoke(lambda: 1, "one")
        self.assertTrue(parent.cancelled and parent.unsafe)
        self.assertTrue(child.cancelled and child.unsafe)

    def test_native_timeout_keeps_quarantine_and_propagates(self):
        request = Request(ignore_cancel=True)
        self.api.next_read = request
        device = HidDevice(self.transport, metadata=Metadata())
        try:
            with self.transport.provider_scope("test") as parent:
                with self.transport.device_scope() as child:
                    device.open_path("fake")
                    with self.assertRaises(TimeoutError):
                        device.read(64)
            self.assertTrue(child.unsafe)
            self.assertTrue(parent.unsafe)
            self.assertFalse(self.transport.transport_idle("test"))
            self.assertFalse(request.disposed)
        finally:
            request.complete(b"x")
            deadline = time.monotonic() + 1
            while not self.transport.transport_idle("test") and time.monotonic() < deadline:
                time.sleep(.002)
            device.close()

    def test_invalid_buffer_does_not_bypass_native_limit(self):
        with self.transport.provider_scope("test"):
            with self.transport.device_scope():
                device = HidDevice(self.transport, metadata=Metadata())
                device.open_path("fake")
                try:
                    with self.assertRaises(ValueError):
                        device.write(bytes(32769))
                finally:
                    device.close()
        self.assertFalse(self.api.writes)

    def test_capacity_refusal_remains_global(self):
        with self.transport.provider_scope("test") as parent:
            with self.transport.device_scope() as child:
                with patch.object(self.transport.scheduler, "submit", return_value=None):
                    with self.assertRaises(OSError):
                        self.transport.invoke(lambda: 1, "one")
        self.assertTrue(child.unsafe)
        self.assertTrue(parent.failed and parent.unsafe)


if __name__ == "__main__":
    unittest.main()
