"""Day-card companion IPC tests without native windows, hardware or network."""
import io
import json
import threading
import unittest
from unittest.mock import Mock, patch

from halo import settings_host as host


class FakeProcess:
    pid = 123

    def __init__(self):
        self.stdin, self.stdout, self.stderr = (io.StringIO() for _ in range(3))
        self.exited = False

    def wait(self, timeout):
        self.exited = True
        return 0

    def poll(self):
        return 0 if self.exited else None


class DayHostTests(unittest.TestCase):
    def setUp(self):
        self.controller = Mock()
        self.controller.context = {"data_dir": "data"}
        self.manager = host.SettingsHost(self.controller)
        self.workers = patch.object(self.manager, "_thread").start()
        self.addCleanup(patch.stopall)

    @staticmethod
    def model(key="mouse", level=42):
        return dict(key=key, name="Mouse", level=level, bins=[dict(level=level)],
                    anchor=[1, 2, 3, 4], work=[0, 0, 1920, 1080], scale=1.25,
                    taskbar=[0, 1040, 1920, 1080], gap=8)

    def open(self, key="mouse", refresh=None):
        self.manager.open_day(self.model(key), refresh=refresh)
        return self.manager._session

    def drain(self, session):
        messages = []
        while not session.outgoing.empty():
            wire = session.outgoing.get_nowait()
            if wire is host._DAY_UPDATE:
                wire, session.day_pending = session.day_pending, None
                session.day_queued = False
            if wire is not None:
                messages.append(json.loads(wire))
        return messages

    def hello(self, session):
        self.manager._handle(session, dict(type="hello", protocol=1, uiVersion="1"))
        return self.drain(session)

    def event(self, session, kind, **overrides):
        message = dict(type=kind, sessionId=session.id, requestId=session.day_request, key=session.day_key)
        message.update(overrides)
        self.manager._handle(session, message)

    def test_popup_handshake_is_day_only_and_launch_uses_same_executable(self):
        session = self.open()
        args = self.manager._launch_args(session)
        self.assertEqual(args[:2], [str(host.executable_path()), "--day-flyout"])
        welcome, state, show = self.hello(session)
        self.assertEqual(welcome["type"], "welcome")
        self.assertEqual(state["type"], "day_state")
        self.assertEqual(state["sessionId"], session.id)
        self.assertEqual(state["protocol"], 1)
        self.assertEqual(state["model"], self.model())
        self.assertEqual(show, dict(type="show_day", requestId=1))
        self.assertEqual(session.catalogs, {})
        self.assertIsNone(session.icon_jobs)
        self.controller.snapshot.assert_not_called()
        self.event(session, "day_visible")
        self.assertTrue(session.first_visible.is_set())
        self.assertTrue(self.manager.busy_for_update())

    def test_popup_without_context_never_requests_settings_snapshot(self):
        self.controller.context = None
        session = self.open()
        self.assertEqual(self.manager._launch_args(session), [str(host.executable_path()), "--day-flyout"])
        self.controller.snapshot.assert_not_called()

    def test_update_coalesces_latest_model_without_new_workers_or_shared_mutation(self):
        session = self.open()
        self.hello(session)
        count = self.workers.call_count
        for level in range(100):
            self.assertTrue(self.manager.update_day(self.model(level=level)))
        self.assertEqual(session.outgoing.qsize(), 1)
        self.assertEqual(self.workers.call_count, count)
        state, = self.drain(session)
        self.assertEqual(state["model"]["level"], 99)
        self.assertEqual(state["requestId"], 1)
        model = self.model(level=12)
        self.manager.update_day(model)
        model["bins"][0]["level"] = 77
        self.assertEqual(session.day_model["bins"][0]["level"], 12)
        self.assertFalse(self.manager.update_day(self.model("other")))
        self.controller.snapshot.assert_not_called()

    def test_toggle_closes_and_clears_refresh_but_keeps_settings_child(self):
        session = host._Session("general", None, ready=threading.Event())
        session.ready.set()
        session.startup_visibility_seen = True
        self.manager._session = session
        refresh = Mock()
        self.open(refresh=refresh)
        self.drain(session)
        self.open()
        self.assertIs(self.manager._session, session)
        self.assertIsNone(self.manager.day_key)
        self.assertIsNone(session.day_refresh)
        self.assertEqual(self.drain(session), [dict(type="close_day", requestId=1)])
        self.assertFalse(self.manager.busy_for_update())
        self.controller.action.assert_not_called()

    def test_switch_ignores_stale_closed_and_refresh_messages(self):
        session = self.open()
        self.hello(session)
        refresh = Mock(return_value=self.model("keyboard", 60))
        self.open("keyboard", refresh)
        self.drain(session)
        self.event(session, "day_closed", key="mouse", requestId=1)
        self.event(session, "day_refresh", key="mouse", requestId=1)
        refresh.assert_not_called()
        self.assertEqual(self.manager.day_key, "keyboard")
        self.event(session, "day_refresh")
        refresh.assert_called_once_with()
        state, = self.drain(session)
        self.assertEqual(state["model"]["level"], 60)
        self.event(session, "day_closed")
        self.assertIsNone(self.manager.day_key)
        self.assertIsNone(session.day_refresh)

    def test_bad_native_messages_are_rejected(self):
        session = self.open()
        with self.assertRaises(ValueError):
            self.event(session, "day_visible")
        self.hello(session)
        for overrides in (dict(sessionId="foreign"), dict(requestId=True), dict(key=None), dict(extra=1)):
            with self.subTest(overrides=overrides), self.assertRaises(ValueError):
                self.event(session, "day_refresh", **overrides)
        self.assertEqual(self.manager.day_key, "mouse")

    def test_settings_open_reuses_popup_child_and_orders_state_before_show(self):
        session = self.open()
        self.hello(session)
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        count = self.workers.call_count
        self.manager.open(page="devices")
        self.assertIs(self.manager._session, session)
        self.assertEqual(self.workers.call_count, count + 1)
        self.manager._show(session)
        messages = self.drain(session)
        self.assertEqual([m["type"] for m in messages], ["state", "show"])
        self.assertIsNone(self.manager.day_key)
        self.assertTrue(session.settings_requested)

    def test_new_card_intent_during_settings_startup_runs_after_settings_show(self):
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        self.manager.open()
        session = self.manager._session
        self.open()
        messages = self.hello(session)
        self.assertEqual([m["type"] for m in messages], ["welcome", "state", "show", "day_state", "show_day"])
        self.assertEqual(self.manager.day_key, "mouse")

    def test_card_after_enqueued_settings_show_does_not_wait_for_visibility_ack(self):
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        self.manager.open()
        session = self.manager._session
        self.hello(session)
        self.open()
        self.assertEqual([m["type"] for m in self.drain(session)], ["day_state", "show_day"])

    def test_popup_poll_does_not_build_full_snapshot(self):
        session = self.open()
        self.hello(session)
        self.event(session, "day_visible")
        session.stop = Mock()
        session.stop.is_set.return_value = False
        session.stop.wait.side_effect = [False, True]
        session.process = FakeProcess()
        self.manager._poll(session)
        self.controller.snapshot.assert_not_called()

    def test_writer_keeps_coalesced_updates_after_switch_state_and_show(self):
        session = self.open()
        self.hello(session)
        self.manager.update_day(self.model(level=50))
        self.open("keyboard")
        self.manager.update_day(self.model("keyboard", 80))
        written = []

        def write(wire):
            written.append(json.loads(wire))
            if len(written) == 3:
                session.stop.set()

        session.process = FakeProcess()
        session.process.stdin = Mock(write=write)
        self.manager._write(session)
        self.assertEqual([m["type"] for m in written], ["day_state", "show_day", "day_state"])
        self.assertEqual([m["requestId"] for m in written], [2, 2, 2])
        self.assertLess(written[0]["revision"], written[2]["revision"])
        self.assertEqual(written[-1]["model"]["level"], 80)

    def test_settings_closed_while_day_open_forces_new_initialization(self):
        session = self.open()
        self.hello(session)
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        self.manager.open()
        self.manager._show(session)
        self.drain(session)
        self.manager._handle(session, dict(type="visibility", visible=True, requestId=session.show_generation))
        self.open("keyboard")
        self.drain(session)
        self.manager._handle(session, dict(type="settings_closed", requestId=session.show_generation))
        self.assertFalse(session.settings_requested)
        self.assertEqual(self.manager.day_key, "keyboard")
        self.manager.open()
        self.manager._show(session)
        self.assertEqual([m["type"] for m in self.drain(session)], ["state", "show"])

    def test_settings_close_ack_cannot_cancel_new_activation(self):
        session = self.open()
        self.hello(session)
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        self.manager.open()
        self.manager._handle(session, dict(type="settings_closed", requestId=0))
        self.assertTrue(session.settings_requested)
        self.manager._show(session)
        self.assertEqual([m["type"] for m in self.drain(session)], ["state", "show"])

    def test_partial_updates_and_minute_refresh_preserve_placement(self):
        latest = dict(key="mouse", level=70)
        session = self.open(refresh=lambda: latest)
        self.hello(session)
        self.assertTrue(self.manager.update_day(dict(key="mouse", level=60)))
        state, = self.drain(session)
        for field in ("anchor", "work", "scale", "taskbar", "gap"):
            self.assertEqual(state["model"][field], self.model()[field])
        self.event(session, "day_refresh")
        state, = self.drain(session)
        self.assertEqual(state["model"]["level"], 70)
        for field in ("anchor", "work", "scale", "taskbar", "gap"):
            self.assertEqual(state["model"][field], self.model()[field])
        self.assertNotIn("anchor", latest)

    def test_settings_close_ack_rejects_bad_ids_and_ignores_already_visible_successor(self):
        session = self.open()
        self.hello(session)
        self.controller.snapshot.return_value = dict(cfg=dict(language="en", interval=60, low=20, icon_theme="auto"), devices=[])
        self.manager.open()
        self.manager._show(session)
        self.drain(session)
        self.manager._handle(session, dict(type="visibility", visible=True, requestId=session.show_generation))
        state = session.last_state
        self.manager._handle(session, dict(type="settings_closed", requestId=0))
        self.assertTrue(session.settings_requested)
        self.assertTrue(session.visible)
        self.assertEqual(session.last_state, state)
        for message in (dict(type="settings_closed"), dict(type="settings_closed", requestId=True),
                        dict(type="settings_closed", requestId=-1), dict(type="settings_closed", requestId=2)):
            with self.subTest(message=message), self.assertRaises(ValueError):
                self.manager._handle(session, message)

    def test_refresh_failure_does_not_end_the_session(self):
        session = self.open(refresh=Mock(side_effect=RuntimeError("transient")))
        self.hello(session)
        with self.assertLogs("halo_battery", level="ERROR"):
            self.event(session, "day_refresh")
        self.assertIs(self.manager._session, session)
        self.assertEqual(self.manager.day_key, "mouse")

    def test_cleanup_releases_day_callback_and_queued_reopen_uses_latest_model(self):
        session = self.open(refresh=Mock())
        self.hello(session)
        self.event(session, "day_visible")
        session.process = FakeProcess()
        self.manager._handle(session, dict(type="closing"))
        self.open("keyboard")
        self.open("headset")
        self.assertEqual(self.manager.day_key, "headset")
        self.manager._cleanup(session)
        self.assertIsNone(session.day_refresh)
        self.assertIsNone(session.day_model)
        successor = self.manager._session
        self.assertIsNot(successor, session)
        self.assertEqual(successor.day_key, "headset")
        self.assertFalse(successor.settings_requested)

    def test_native_retirement_preserves_new_open_before_closing_arrives(self):
        session = self.open()
        self.hello(session)
        self.event(session, "day_visible")
        self.manager.close_day()
        self.open("keyboard")
        self.manager._handle(session, dict(type="closing"))
        self.manager._cleanup(session)
        self.assertEqual(self.manager.day_key, "keyboard")

    def test_close_before_handshake_retires_popup_without_snapshot(self):
        session = self.open(refresh=Mock())
        self.manager.close_day()
        self.assertIsNone(self.manager.day_key)
        self.assertIsNone(session.day_refresh)
        self.assertTrue(session.closing)
        self.assertEqual(self.workers.call_args.args[2], "settings-day-cancel")
        self.controller.snapshot.assert_not_called()

    def test_closed_host_and_invalid_models_cannot_launch(self):
        for model in ({}, dict(key=None), dict(key=""), dict(key="x", level=float("nan"))):
            with self.subTest(model=model), self.assertRaises(ValueError):
                self.manager.open_day(model)
        self.manager.close()
        self.assertFalse(self.manager.open_day(self.model()))
        self.assertFalse(self.manager.update_day(self.model()))
        self.assertIsNone(self.manager.day_key)


if __name__ == "__main__":
    unittest.main()
