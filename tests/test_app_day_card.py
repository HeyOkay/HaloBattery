"""Battery-day integration uses only published readings and a fake WinUI host."""
import builtins
import ctypes
from dataclasses import replace
import threading
from types import SimpleNamespace
import unittest
from unittest import mock

from halo.day_history import DayHistory
from providers.base import DeviceStatus
from test_hide_rename import hb, make_app, FakeIcon, FakeTrayIcon


class AppDayCardTests(unittest.TestCase):
    def setUp(self):
        self.app = make_app()
        self.app.day_history = DayHistory()
        self.app._settings_host = None
        self.app.show_placeholder = mock.Mock()
        self.app.check_alert = mock.Mock()
        self.app.check_full = mock.Mock()
        self.app.deliver_update_failure = mock.Mock()
        self.now = 1796083200
        self.patch(hb, 'DeviceIcon', FakeIcon)
        self.patch(hb.pystray, 'Icon', FakeTrayIcon)
        self.patch(hb.time, 'time', return_value=self.now)
        self.patch(hb.flyout, 'apps_use_light_theme', return_value=False)
        self.status = DeviceStatus('mouse', 'Actual mouse', 65, source='logitech', kind='mouse')

    def patch(self, owner, name, *args, **kwargs):
        patcher = mock.patch.object(owner, name, *args, **kwargs)
        self.addCleanup(patcher.stop)
        return patcher.start()

    def test_apply_records_only_fresh_readings_without_lazy_native_import(self):
        journal = self.app.day_history = mock.Mock(wraps=self.app.day_history)
        original = builtins.__import__
        imports = []
        def watched(name, *args, **kwargs):
            imports.append(name)
            if name == 'halo.settings_host':
                raise AssertionError('native UI loaded while closed')
            return original(name, *args, **kwargs)
        with mock.patch.object(builtins, '__import__', side_effect=watched):
            self.app.apply([self.status], fresh_keys={'mouse'})
            self.app.apply([self.status], fresh_keys=set())
        journal.record.assert_called_once_with('mouse', 65, False, True, self.now,
                                               charging_known=True, asleep=False, coarse=False)
        self.assertNotIn('halo.settings_host', imports)
        self.assertEqual(journal.save.call_count, 2)
        self.assertIsNone(self.app._settings_host)

    def test_coarse_and_derived_readings_are_distinguished(self):
        journal = self.app.day_history = mock.Mock(wraps=self.app.day_history)
        self.app.apply([replace(self.status, approx='about 65% (medium)')])
        self.assertEqual(journal.record.call_args.args[1], 65)
        self.assertTrue(journal.record.call_args.kwargs['coarse'])
        self.app.apply([replace(self.status, approx='65% (last reported by Phone Link)')])
        self.assertIsNone(journal.record.call_args.args[1])

    def test_stale_paused_asleep_or_disconnected_readings_do_not_extend_live_coverage(self):
        for fields in (dict(polling_stale=True), dict(polling_paused=True),
                       dict(online=False), dict(asleep=True, online=False)):
            with self.subTest(fields=fields):
                journal = self.app.day_history = mock.Mock(wraps=DayHistory())
                self.app.apply([replace(self.status, **fields)])
                self.assertFalse(journal.record.call_args.args[3])
                self.assertEqual(journal.record.call_args.kwargs['asleep'], fields.get('asleep', False))

    def test_live_card_uses_real_renamed_device_and_updates_on_next_result(self):
        self.app.cfg['names'] = {'mouse': 'Desk mouse'}
        self.app.apply([self.status])
        card = self.app._settings_host = SimpleNamespace(day_key='mouse', update_day=mock.Mock(), close_day=mock.Mock())
        self.app.history.seconds_left = mock.Mock(return_value=3600)
        self.app.apply([replace(self.status, level=60)])
        model = card.update_day.call_args.args[0]
        self.assertEqual((model['key'], model['name'], model['level']), ('mouse', 'Desk mouse', 60))
        self.assertEqual(model['kind'], 'mouse')
        self.assertEqual(model['font_family'], 'Google Sans')
        self.assertEqual(len(model['bins']), 48)
        self.assertEqual(self.app.icons['mouse'].status.level, 60)
        card.close_day.assert_not_called()

    def test_disconnected_kept_icon_shows_offline_and_removed_icon_closes_card(self):
        self.app.apply([self.status])
        card = self.app._settings_host = SimpleNamespace(day_key='mouse', update_day=mock.Mock(), close_day=mock.Mock())
        self.app.cfg['keep_disconnected'] = True
        self.app.apply([])
        self.app.apply([])
        self.assertFalse(self.app.icons['mouse'].status.online)
        self.assertEqual(card.update_day.call_args.args[0]['status'], 'Offline or asleep')
        self.app.cfg['keep_disconnected'] = False
        self.app.apply([])
        self.app.apply([])
        self.assertNotIn('mouse', self.app.icons)
        card.close_day.assert_called()
        self.assertIsNone(self.app.day_card_model('mouse'))

    def test_day_model_respects_time_preference_and_shutdown_admission(self):
        self.app.apply([self.status])
        self.app.history.seconds_left = mock.Mock(return_value=3600)
        self.app.cfg['time_left'] = False
        model = self.app.day_card_model('mouse')
        self.app.history.seconds_left.assert_not_called()
        self.assertEqual(model['remaining'], 'Not enough data yet')
        self.app.stop_evt = threading.Event()
        self.app.stop_evt.set()
        self.assertIsNone(self.app.day_card_model('mouse'))

    def test_shutdown_closes_card_and_flushes_journal_once_without_reopening_native(self):
        self.app.stop_evt = threading.Event()
        self.app.history = mock.Mock()
        self.app.day_history = mock.Mock()
        card = self.app._settings_host = SimpleNamespace(day_key='mouse', close_day=mock.Mock())
        self.app.begin_shutdown()
        self.app.begin_shutdown()
        card.close_day.assert_called_once()
        self.app.day_history.save.assert_called_once_with(force=True)
        self.app.history.save.assert_called_once_with(force=True)
        self.assertTrue(self.app.stopping())

    def test_close_only_matching_device_and_settings_transition_is_atomic(self):
        card = self.app._settings_host = SimpleNamespace(day_key='mouse', close_day=mock.Mock(), open=mock.Mock())
        self.app.close_day_card('keyboard')
        card.close_day.assert_not_called()
        self.app.close_day_card('mouse')
        card.close_day.assert_called_once()
        self.app.open_settings('mouse', page='devices')
        self.assertEqual(card.close_day.call_count, 1)
        self.app._settings_host.open.assert_called_once_with('mouse', page='devices')

    def test_card_is_centered_on_captured_icon_bounds_not_the_later_cursor(self):
        self.app.apply([self.status])
        icon = self.app.icons['mouse'].icon
        icon._hb_day_anchor = (400, 900, 420, 920)
        host = self.app._settings_host = SimpleNamespace(day_key=None, open_day=mock.Mock(), close_day=mock.Mock())
        native = SimpleNamespace(cursor=lambda: (1200, 100),
                                 monitor=mock.Mock(return_value=((0, 0, 1920, 1080), 1.25)),
                                 taskbar=mock.Mock(return_value=(0, 880, 1920, 940)))
        def admitted(model, **kwargs):
            self.assertTrue(self.app.lock._is_owned())
            self.assertEqual(model['anchor'], [400, 900, 420, 920])
            self.assertEqual(model['scale'], 1.25)
            self.assertEqual(model['work'], [0, 0, 1920, 880])
            self.assertEqual(model['taskbar'], [0, 880, 1920, 940])
            self.assertEqual(model['gap'], hb.flyout.MENU_GAP)
        host.open_day.side_effect = admitted
        with mock.patch.object(hb.flyout, '_Win32', return_value=native), \
                mock.patch.object(hb, 'tray_icon_rect') as rect:
            self.app.open_day_card('mouse')
        native.monitor.assert_called_once_with(410, 910)
        native.taskbar.assert_called_once_with(410, 910)
        host.open_day.assert_called_once()
        rect.assert_not_called()

    def test_handoff_shutdown_or_owner_removal_during_placement_rejects_card(self):
        for reason in ('handoff', 'shutdown', 'removed'):
            with self.subTest(reason=reason):
                self.app._update_handoff = False
                self.app.stop_evt = threading.Event()
                self.app.apply([self.status])
                icon = self.app.icons['mouse'].icon
                icon._hb_day_anchor = (400, 900, 420, 920)
                host = self.app._settings_host = SimpleNamespace(day_key=None, open_day=mock.Mock(), close_day=mock.Mock())
                def monitor(*args):
                    with self.app.lock:
                        if reason == 'handoff':
                            self.app._update_handoff = True
                        elif reason == 'shutdown':
                            self.app.stop_evt.set()
                        else:
                            self.app.icons.pop('mouse')
                    return (0, 0, 1920, 1080), 1.25
                native = SimpleNamespace(cursor=lambda: (0, 0), monitor=monitor, taskbar=lambda *_: None)
                with mock.patch.object(hb.flyout, '_Win32', return_value=native):
                    self.app.open_day_card('mouse')
                host.open_day.assert_not_called()

    def test_taskbar_edges_and_auto_hide_are_carried_without_cursor_lookup(self):
        self.app.apply([self.status])
        card = self.app._settings_host = SimpleNamespace(day_key=None, open_day=mock.Mock(), close_day=mock.Mock())
        for taskbar, expected in (
                ((0, 1040, 1920, 1080), [0, 0, 1920, 1040]),
                ((0, 0, 1920, 40), [0, 40, 1920, 1080]),
                ((0, 0, 40, 1080), [40, 0, 1920, 1080]),
                ((1880, 0, 1920, 1080), [0, 0, 1880, 1080]),
                (None, [0, 0, 1920, 1080])):
            with self.subTest(taskbar=taskbar):
                self.app.icons['mouse'].icon._hb_day_anchor = (400, 900, 420, 920)
                native = SimpleNamespace(cursor=mock.Mock(side_effect=AssertionError('cursor lookup')),
                    monitor=lambda *_: ((0, 0, 1920, 1080), 1.5), taskbar=lambda *_: taskbar)
                with mock.patch.object(hb.flyout, '_Win32', return_value=native):
                    self.app.open_day_card('mouse')
                model = card.open_day.call_args.args[0]
                self.assertEqual(model['work'], expected)
                self.assertEqual(model['taskbar'], list(taskbar) if taskbar else [])
                self.assertEqual(model['gap'], hb.flyout.MENU_GAP)
                native.cursor.assert_not_called()

    def test_unavailable_icon_bounds_never_falls_back_to_cursor(self):
        self.app.apply([self.status])
        host = self.app._settings_host = SimpleNamespace(day_key=None, open_day=mock.Mock(), close_day=mock.Mock())
        with mock.patch.object(hb.flyout, '_Win32') as native, \
                mock.patch.object(hb, 'tray_icon_rect', return_value=None):
            native.return_value.cursor.return_value = (800, 600)
            self.app.open_day_card('mouse')
        host.open_day.assert_not_called()


class ClickAdapterTests(unittest.TestCase):
    def test_native_timer_arbitration_preserves_right_click_and_cancels_pending_on_stop(self):
        from pystray._util import win32
        from ctypes import wintypes
        timer = SimpleNamespace(SetTimer=mock.Mock(return_value=123), KillTimer=mock.Mock(return_value=1),
                                GetDoubleClickTime=mock.Mock(return_value=500))
        original, previous_timer, previous_stop = mock.Mock(), mock.Mock(return_value=7), mock.Mock(return_value=9)
        icon = SimpleNamespace(_hwnd=123, _hb_close_day=mock.Mock(),
                               _message_handlers={win32.WM_NOTIFY: original, 0x0113: previous_timer,
                                                  win32.WM_STOP: previous_stop})
        single, double = mock.Mock(), mock.Mock()
        with mock.patch.object(hb.sys, 'platform', 'win32'), \
                mock.patch.object(ctypes, 'WinDLL', return_value=timer), \
                mock.patch.object(hb.time, 'monotonic', side_effect=[1.0, 2.0, 2.1, 3.0, 4.0, 5.0]):
            hb.connect_settings_click(icon, double, single=single)
            notify = icon._message_handlers[win32.WM_NOTIFY]
            expire = icon._message_handlers[0x0113]
            stop = icon._message_handlers[win32.WM_STOP]
            notify(0, hb.WM_LBUTTONUP)
            single.assert_not_called()
            self.assertEqual(timer.SetTimer.call_args.args[:3], (123, 0x484244, 500))
            expire(0x484244, 0)
            single.assert_called_once()
            notify(0, hb.WM_LBUTTONUP)
            notify(0, hb.WM_LBUTTONUP)
            double.assert_called_once()
            expire(0x484244, 0)
            single.assert_called_once()
            notify(0, hb.WM_LBUTTONUP)
            notify(0, hb.WM_RBUTTONUP)
            expire(0x484244, 0)
            single.assert_called_once()
            icon._hb_close_day.assert_called_once()
            original.assert_called_once_with(0, hb.WM_RBUTTONUP)
            self.assertEqual(expire(99, 0), 7)
            notify(0, hb.WM_LBUTTONUP)
            self.assertEqual(stop(0, 0), 9)
            expire(0x484244, 0)
            single.assert_called_once()
            notify(0, hb.WM_LBUTTONDBLCLK)
            notify(0, hb.WM_LBUTTONUP)
            expire(0x484244, 0)
            self.assertEqual(double.call_count, 2)
            single.assert_called_once()
        self.assertEqual(timer.SetTimer.argtypes[2], wintypes.UINT)


if __name__ == '__main__':
    unittest.main()
