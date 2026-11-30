"""Update orchestration with fake releases/processes, never a real installation."""
import threading
from types import SimpleNamespace
import unittest
from unittest import mock

from test_hide_rename import hb, make_app
from halo import updates
from halo.settings_model import SettingsController


class AppAutoUpdateTests(unittest.TestCase):
    def setUp(self):
        self.app = make_app()
        self.app.update = updates.Release('99.0.0', 'https://example.invalid/release',
                                         zip_url='https://example.invalid/app.zip')
        self.app.update_lock = threading.Lock()
        self.app.update_wake = threading.Event()
        self.app.stop_evt = threading.Event()
        self.app.update_progress = None
        self.app.install_ok, self.app.install_why = True, ''
        self.app._settings_host = SimpleNamespace(busy_for_update=mock.Mock(return_value=False))
        for name in ('notify_update', 'notify_any', 'refresh_menus', 'open_update', 'quit'):
            setattr(self.app, name, mock.Mock())
        self.saved = self.patch(hb, 'save_config', return_value=True)
        self.patch(hb.sys, 'frozen', True, create=True)
        self.installable = self.patch(updates, 'can_install', return_value=(True, ''))
        self.fullscreen = self.patch(hb, 'fullscreen_app_running', return_value=False)
        self.patch(updates, 'staging_dir', return_value='fake-stage')
        self.download = self.patch(updates, 'download', return_value='fake-new')
        self.runner = self.patch(updates, 'prepare_runner', return_value='fake-runner')
        self.patch(updates, 'current_process_creation_time', return_value=123)
        self.launch = self.patch(updates, 'start_detached')

    def patch(self, owner, name, *args, **kwargs):
        patcher = mock.patch.object(owner, name, *args, **kwargs)
        self.addCleanup(patcher.stop)
        return patcher.start()

    def automatic(self):
        self.app.cfg['update_auto'] = True

    def test_automatic_updates_default_off_and_require_boolean_setting(self):
        self.assertIs(hb.DEFAULTS['update_auto'], False)
        self.assertFalse(self.app.maybe_auto_update())
        self.download.assert_not_called()
        for value in ('true', 1, None, [], {}):
            with self.subTest(value=value):
                self.assertFalse(hb._valid_setting('update_auto', value))
        controller = SettingsController(self.app)
        controller._redraw = mock.Mock()
        controller.set_global('update_auto', True)
        self.assertIs(self.app.cfg['update_auto'], True)
        self.assertTrue(self.app.update_wake.is_set())

    def test_one_manual_click_reserves_only_one_download(self):
        thread = self.patch(hb.threading, 'Thread')
        self.assertTrue(self.app.start_update())
        self.assertFalse(self.app.start_update())
        thread.assert_called_once()
        self.app.open_update.assert_not_called()

    def test_auto_waits_for_settings_or_fullscreen_before_starting(self):
        self.automatic()
        thread = self.patch(hb.threading, 'Thread')
        self.fullscreen.return_value = True
        self.assertFalse(self.app.maybe_auto_update())
        self.fullscreen.return_value = False
        self.app._settings_host.busy_for_update.return_value = True
        self.assertFalse(self.app.maybe_auto_update())
        thread.assert_not_called()
        self.app._settings_host.busy_for_update.return_value = False
        self.assertTrue(self.app.maybe_auto_update())
        thread.assert_called_once()

    def test_auto_never_attempts_to_update_source_or_recovery_owned_install(self):
        self.automatic()
        thread = self.patch(hb.threading, 'Thread')
        with mock.patch.object(hb.sys, 'frozen', False):
            self.assertFalse(self.app.maybe_auto_update())
        self.installable.return_value = False, 'recovery pending'
        self.assertFalse(self.app.maybe_auto_update())
        thread.assert_not_called()
        self.app.open_update.assert_not_called()

    def test_manual_update_keeps_custom_directory_and_user_settings(self):
        self.app.cfg['names'] = {'mouse': 'Work mouse'}
        with mock.patch.object(hb, 'BASE_DIR', r'D:\Apps\Halo Battery'):
            self.app.install_update()
        command = self.launch.call_args.args[0]
        self.assertEqual(command[command.index('--app-dir') + 1], r'D:\Apps\Halo Battery')
        self.assertEqual(self.app.cfg['names'], {'mouse': 'Work mouse'})
        self.assertEqual(self.app.update_status, 'installing')
        self.assertEqual(self.app.update_progress, 100)
        self.assertEqual(updates.parse_finish_creation_time(command), 123)
        self.app.open_update.assert_not_called()
        self.app.quit.assert_called_once()

    def test_manual_download_opens_release_when_compiled_install_is_unavailable(self):
        thread = self.patch(hb.threading, 'Thread')
        for reason in ('folder cannot be written', 'recovery pending', 'run setup to repair'):
            with self.subTest(reason=reason):
                self.app.open_update.reset_mock()
                self.installable.return_value = False, reason
                self.assertFalse(self.app.start_update())
                self.app.open_update.assert_called_once()
                self.assertEqual(self.app.update_status, 'unavailable')
                self.assertEqual(self.app.update_error, reason)
        thread.assert_not_called()
        self.app.notify_update.assert_not_called()
        self.app.quit.assert_not_called()

    def test_automatic_preflight_refusal_blocks_target_without_browser_or_repeated_probes(self):
        self.automatic()
        self.installable.return_value = False, 'recovery pending'
        self.assertFalse(self.app.maybe_auto_update())
        calls = self.installable.call_count
        with mock.patch.object(hb.time, 'time', return_value=10**12):
            self.assertFalse(self.app.maybe_auto_update())
        self.assertEqual(self.installable.call_count, calls)
        self.assertTrue(self.app.cfg['update_auto_failure']['blocked'])
        self.saved.assert_called_once_with(self.app.cfg)
        self.download.assert_not_called()
        self.app.open_update.assert_not_called()
        self.app.notify_update.assert_not_called()

    def test_install_refusal_before_or_after_download_blocks_automatic_redownload(self):
        self.automatic()
        for after_download in (False, True):
            with self.subTest(after_download=after_download):
                self.app.cfg.pop('update_auto_failure', None)
                self.download.reset_mock()
                self.installable.side_effect = ([(True, ''), (False, 'folder cannot be written')]
                                                if after_download else [(False, 'recovery pending')])
                self.app.install_update(automatic=True)
                self.assertTrue(self.app.cfg['update_auto_failure']['blocked'])
                with mock.patch.object(hb.time, 'time', return_value=10**12):
                    self.assertFalse(self.app.maybe_auto_update())
                self.assertEqual(self.download.call_count, int(after_download))
                self.assertNotIn('update_target', self.app.cfg)
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.app.open_update.assert_not_called()

    def test_auto_rechecks_conditions_after_download_and_waits_without_redownload(self):
        self.automatic()
        def downloaded(*args, **kwargs):
            self.fullscreen.return_value = True
            return 'fake-new'
        self.download.side_effect = downloaded
        observations = []
        def waiting(seconds):
            observations.append((seconds, self.app.update_status, self.app.update_progress))
            self.fullscreen.return_value = False
            return False
        self.app.stop_evt = SimpleNamespace(is_set=lambda: False, wait=waiting)
        self.app.install_update(automatic=True)
        self.assertEqual(observations, [(30, 'waiting', 100)])
        self.download.assert_called_once()
        self.launch.assert_called_once()
        self.app.quit.assert_called_once()

    def test_disabling_auto_during_download_cancels_automatic_handoff(self):
        self.automatic()
        def downloaded(*args, **kwargs):
            self.app.cfg['update_auto'] = False
            return 'fake-new'
        self.download.side_effect = downloaded
        self.app.install_update(automatic=True)
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.assertIsNone(self.app.update_progress)
        self.assertNotIn('update_target', self.app.cfg)

    def test_opt_out_between_last_readiness_check_and_handoff_prevents_restart(self):
        self.automatic()
        check = self.app._wait_automatic_update
        checks = []
        def change_after_check(version):
            result = check(version)
            checks.append(result)
            if len(checks) == 3:
                with self.app.lock:
                    self.app.cfg['update_auto'] = False
            return result
        self.app._wait_automatic_update = change_after_check
        self.app.install_update(automatic=True)
        self.assertEqual(checks, [True, True, True])
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.assertNotIn('update_target', self.app.cfg)

    def test_new_settings_admission_is_serialized_and_blocked_after_handoff(self):
        host = self.app._settings_host
        observed = []
        host.open = lambda *args, **kwargs: observed.append(self.app.lock._is_owned())
        self.app.open_settings(page='general')
        self.assertEqual(observed, [True])
        self.app._update_handoff = True
        self.app.open_settings(page='general')
        self.assertEqual(observed, [True])

    def test_shutdown_during_download_never_launches_helper(self):
        def downloaded(*args, **kwargs):
            self.app.stop_evt.set()
            return 'fake-new'
        self.download.side_effect = downloaded
        self.app.install_update()
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.assertIsNone(self.app.update_progress)

    def test_failure_to_save_attempt_prevents_restart(self):
        self.saved.return_value = False
        self.app.install_update()
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.app.open_update.assert_not_called()
        self.assertEqual(self.app.update_status, 'failed')
        self.assertIn('save', self.app.update_error)
        self.assertNotIn('update_target', self.app.cfg)
        self.assertTrue(self.app.cfg['update_auto_failure']['blocked'])
        self.assertFalse(updates.auto_update_due(self.app.cfg, '99.0.0', 10**12))

    def test_background_download_failure_is_visible_and_backed_off_without_browser(self):
        self.automatic()
        self.download.side_effect = OSError('offline')
        self.app.install_update(automatic=True)
        self.assertEqual(self.app.update_status, 'failed')
        self.assertIn('offline', self.app.update_message_text())
        self.assertFalse(self.app.maybe_auto_update())
        self.download.assert_called_once()
        self.app.open_update.assert_not_called()
        self.app.quit.assert_not_called()

    def test_raised_save_failure_still_reports_and_blocks_restart_for_this_session(self):
        self.automatic()
        self.saved.side_effect = OSError('settings storage unavailable')
        self.app.install_update(automatic=True)
        self.assertEqual(self.saved.call_count, 2)
        self.assertEqual(self.app.update_status, 'failed')
        self.assertEqual(self.app.update_error, 'settings storage unavailable')
        self.assertIsNone(self.app.update_progress)
        self.assertFalse(self.app._update_handoff)
        self.assertNotIn('update_target', self.app.cfg)
        self.assertTrue(self.app.cfg['update_auto_failure']['blocked'])
        self.assertFalse(self.app.maybe_auto_update())
        self.app.notify_update.assert_any_call('notification.update_failed', error='settings storage unavailable')
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()

    def test_error_state_save_exception_does_not_hide_original_download_failure(self):
        self.automatic()
        self.download.side_effect = OSError('download offline')
        self.saved.side_effect = RuntimeError('unexpected storage failure')
        self.app.install_update(automatic=True)
        self.saved.assert_called_once_with(self.app.cfg)
        self.assertEqual(self.app.update_status, 'failed')
        self.assertEqual(self.app.update_error, 'download offline')
        self.assertIsNone(self.app.update_progress)
        self.assertFalse(self.app.cfg['update_auto_failure']['blocked'])
        self.app.notify_update.assert_any_call('notification.update_failed', error='download offline')
        self.app.refresh_menus.assert_called_once()
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()

    def test_network_and_checksum_failures_remain_retryable_after_backoff(self):
        self.automatic()
        for failure in (OSError('offline'), ValueError('checksum mismatch')):
            with self.subTest(failure=failure):
                self.app.cfg.pop('update_auto_failure', None)
                self.download.side_effect = failure
                with mock.patch.object(hb.time, 'time', return_value=100):
                    self.app.install_update(automatic=True)
                self.assertFalse(self.app.cfg['update_auto_failure']['blocked'])
                self.assertFalse(updates.auto_update_due(self.app.cfg, '99.0.0', 10899))
                self.assertTrue(updates.auto_update_due(self.app.cfg, '99.0.0', 10900))
        self.launch.assert_not_called()
        self.app.quit.assert_not_called()
        self.app.open_update.assert_not_called()

    def test_explicit_retry_clears_automatic_block(self):
        updates.defer_auto_update(self.app.cfg, '99.0.0', 1, permanent=True)
        self.patch(hb.threading, 'Thread')
        self.assertTrue(self.app.start_update())
        self.assertNotIn('update_auto_failure', self.app.cfg)

    def test_rollback_blocks_same_version_across_restart(self):
        self.automatic()
        self.app.cfg.update(last_version=hb.VERSION, update_from=hb.VERSION, update_target='99.0.0')
        self.app.deliver_update_failure = mock.Mock()
        self.app.after_update()
        self.assertTrue(self.app.cfg['update_auto_failure']['blocked'])
        self.assertFalse(updates.auto_update_due(dict(self.app.cfg), '99.0.0', 10**12))
        self.assertTrue(updates.auto_update_due(dict(self.app.cfg), '100.0.0', 10**12))

    def test_settings_snapshot_presents_waiting_and_failure_in_selected_language(self):
        self.app.cfg['language'] = 'ru'
        self.app.update_status = 'waiting'
        controller = SettingsController(self.app)
        controller.context['autostart_enabled'] = lambda: False
        state = controller.snapshot()
        self.assertEqual(state['update_status'], 'waiting')
        self.assertEqual(state['update_message'], self.app.tr('settings.update_waiting_hint'))
        self.app.update_status, self.app.update_error = 'failed', 'offline'
        self.assertIn('offline', controller.snapshot()['update_message'])
        for status in ('waiting', 'installing'):
            self.assertEqual(hb.update_item_text('99.0.0', True, 100, status=status),
                             hb.i18n.translate('settings.update_' + status))


if __name__ == '__main__':
    unittest.main()
