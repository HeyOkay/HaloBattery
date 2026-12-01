"""Pure battery card presentation, no UI, device or network access."""
from datetime import datetime
import unittest
from dataclasses import replace

from halo import i18n
from halo.day_model import build_model
from providers.base import DeviceStatus


class DayModelTests(unittest.TestCase):
    def setUp(self):
        self.now = datetime(2026, 12, 1, 12, 10).timestamp()
        self.start = datetime(2026, 12, 1).timestamp()
        self.snapshot = dict(now=self.now, start=self.start, end=self.start + 86400,
                             bins=[dict(level=None, observed=False) for _ in range(48)])
        self.snapshot['bins'][24] = dict(level=65, observed=True, charging=False, coverage=600)
        self.status = DeviceStatus('mouse', 'Actual mouse', 65, kind='mouse')

    def model(self, st=None, seconds=22*3600, snapshot=None, language='en'):
        return build_model(st or self.status, 'Renamed mouse', snapshot or self.snapshot,
                           seconds, language, False)

    def test_real_state_and_usage_time_with_future_only_conditional_forecast(self):
        model = self.model()
        self.assertEqual(model['name'], 'Renamed mouse')
        self.assertEqual(model['level'], 65)
        self.assertEqual(model['remaining'], 'About 22 h of use left')
        self.assertEqual(model['status'], 'On battery power')
        self.assertAlmostEqual(model['progress'], (12*60+10)/(24*60))
        self.assertEqual(model['time'], '12:10')
        self.assertFalse(any(c.get('forecast') for c in model['bins'][:25]))
        self.assertTrue(model['bins'][25]['forecast'])
        self.assertLess(model['bins'][25]['level'], 65)
        self.assertIn(i18n.translate('day.continuous_use'), model['info_body'])
        self.assertFalse(any(c.get('forecast') for c in self.snapshot['bins']))

    def test_zero_hundred_unknown_and_bad_level(self):
        for level in (0, 100, None, -1, 101, True, '65'):
            with self.subTest(level=level):
                model = self.model(replace(self.status, level=level))
                if level == 0 and type(level) is int:
                    self.assertEqual(model['remaining'], i18n.format_left(0))
                    self.assertFalse(any(c.get('forecast') for c in model['bins']))
                elif level == 100:
                    self.assertEqual(model['level'], 100)
                else:
                    self.assertIsNone(model['level'])
                    self.assertFalse(any(c.get('forecast') for c in model['bins']))

    def test_unreliable_power_states_suppress_estimate_and_forecast(self):
        variants = [dict(online=False), dict(asleep=True), dict(polling_stale=True),
                    dict(polling_paused=True), dict(charging=True), dict(full=True),
                    dict(charging_known=False), dict(approx='about 65% (medium)'),
                    dict(approx='65% (last reported by Phone Link)')]
        for changes in variants:
            with self.subTest(changes=changes):
                model = self.model(replace(self.status, **changes))
                self.assertFalse(any(c.get('forecast') for c in model['bins']))
                self.assertIn(model['remaining'], ('', i18n.translate('day.not_enough_data')))
                if 'approx' in changes and not changes['approx'].startswith('about '):
                    self.assertIsNone(model['level'])
        self.assertTrue(self.model(replace(self.status, approx='about 65%'))['approximate'])

    def test_power_statuses_are_distinct_and_charge_summary_is_blank(self):
        expected = [(dict(charging=True), 'Charging'), (dict(full=True), 'Fully charged'),
                    (dict(charging_known=False), 'Power status unknown'),
                    (dict(online=False), 'Offline or asleep'), ({}, 'On battery power')]
        for values, text in expected:
            model = self.model(replace(self.status, **values))
            self.assertEqual(model['status'], text)
            if values.get('charging') or values.get('full'):
                self.assertEqual(model['remaining'], '')

    def test_invalid_seconds_never_produce_a_forecast_or_number(self):
        for value in (None, True, '2000', -1, float('nan'), float('inf'), 10**400):
            with self.subTest(value=value):
                model = self.model(seconds=value)
                self.assertEqual(model['remaining'], i18n.translate('day.not_enough_data'))
                self.assertFalse(any(c.get('forecast') for c in model['bins']))

    def test_no_history_no_forecast_and_dst_calendar_day_no_forecast(self):
        snapshot = dict(self.snapshot, bins=[dict(level=None) for _ in range(48)])
        self.assertFalse(any(c.get('forecast') for c in self.model(snapshot=snapshot)['bins']))
        for hours in (23, 25):
            snapshot = dict(self.snapshot, end=self.start + hours * 3600)
            self.assertFalse(any(c.get('forecast') for c in self.model(snapshot=snapshot)['bins']))

    def test_forecast_does_not_replace_future_observed_data_or_continue_past_empty(self):
        self.snapshot['bins'][26] = dict(level=66, observed=True)
        model = self.model(seconds=1800)
        self.assertEqual(model['bins'][26]['level'], 66)
        self.assertFalse(model['bins'][26].get('forecast'))
        self.assertFalse(any(c.get('forecast') for c in model['bins'][27:]))

    def test_all_supported_catalogs_have_identical_day_keys_and_rendered_values(self):
        reference = {key for key in i18n.LANGUAGES['en'].catalog if key.startswith('day.')}
        self.assertIn('day.remaining_hours', reference)
        self.assertIn('day.remaining_less_hour', reference)
        for language, data in i18n.LANGUAGES.items():
            with self.subTest(language=language):
                self.assertEqual({key for key in data.catalog if key.startswith('day.')}, reference)
                model = self.model(language=language)
                for key in ('today', 'status', 'remaining', 'info_title', 'info_body', 'no_history'):
                    self.assertTrue(model[key])
                    self.assertNotIn('day.', model[key])
                self.assertTrue(all(model['legend']))
        self.assertEqual(self.model(language='ru')['info_title'], 'Расчётное время работы')
        self.assertEqual(i18n.translate('day.info_body', language='ru'),
                         'Фактическое время работы от аккумулятора может отличаться в зависимости от характера использования.')


if __name__ == '__main__':
    unittest.main()
