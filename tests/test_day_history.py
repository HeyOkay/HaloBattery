import json
import io
from datetime import datetime, timezone
from pathlib import Path
import tempfile
import threading
import struct
import unittest
from unittest import mock
from zoneinfo import ZoneInfo

from halo.day_history import DayHistory, MAX_DEVICES, MAX_SEGMENTS, RETENTION


class DayHistoryTests(unittest.TestCase):
    def setUp(self):
        self.now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc).timestamp()
        self.history = DayHistory()

    def snapshot(self):
        return self.history.snapshot('mouse', self.now + 600, tz=timezone.utc)['bins']

    def test_equal_polls_extend_one_packed_segment(self):
        for offset in range(0, 601, 10):
            self.history.record('mouse', 50, False, True, self.now + offset)
        self.assertEqual(len(self.history._devices['mouse']), 4)
        cell = self.snapshot()[24]
        self.assertEqual((cell['level'], cell['coverage'], cell['charging_fraction']), (50, 600, 0))

    def test_changes_and_mixed_charging_are_weighted_by_actual_coverage(self):
        for offset, level, charging in ((0, 40, False), (300, 50, True), (600, 60, True)):
            self.history.record('mouse', level, charging, True, self.now + offset)
        cell = self.snapshot()[24]
        self.assertEqual(cell['level'], 45)
        self.assertEqual(cell['charging_fraction'], .5)

    def test_long_gap_and_offline_sleep_unknown_are_not_filled(self):
        self.history.record('mouse', 50, False, True, self.now)
        self.history.record('mouse', 50, False, True, self.now + 1200)
        self.assertEqual(self.snapshot()[24]['coverage'], 0)
        for kwargs in ({'online': False}, {'online': True, 'asleep': True}, {'online': True, 'level': None}):
            history = DayHistory()
            args = dict(level=50, charging=False, online=True)
            args.update(kwargs)
            history.record('mouse', now=self.now, **args)
            history.record('mouse', now=self.now + 300, **args)
            self.assertTrue(all(c['level'] is None for c in history.snapshot('mouse', self.now + 600)['bins']))

    def test_zero_hundred_coarse_unknown_charging(self):
        for level in (0, 100):
            self.history = DayHistory()
            for offset in (0, 300):
                self.history.record('mouse', level, False, True, self.now + offset,
                                    coarse=True, charging_known=False)
            cell = self.snapshot()[24]
            self.assertEqual(cell['level'], level)
            self.assertTrue(cell['approximate'])
            self.assertFalse(cell['charging_known'])
            self.assertIsNone(cell['charging_fraction'])

    def test_rollback_and_invalid_readings_never_create_invalid_spans(self):
        self.history.record('mouse', 50, False, True, self.now)
        self.history.record('mouse', 20, False, True, self.now - 1)
        self.assertEqual(len(self.history._devices['mouse']), 4)
        for bad in (-1, 101, True, '50', float('nan')):
            h = DayHistory()
            h.record('mouse', bad, False, True, self.now)
            self.assertTrue(all(c['level'] is None for c in h.snapshot('mouse', self.now)['bins']))
        for bad in (True, -1, float('nan'), float('inf'), 10**400):
            self.history.record('bad', 50, False, True, bad)
            self.assertNotIn('bad', self.history._devices)

    def test_restart_retains_records_without_joining_across_downtime(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'day.json'
            h = DayHistory(path)
            for offset in (0, 100):
                h.record('mouse', 50, False, True, self.now + offset)
            h.save(force=True, now=self.now + 100)
            loaded = DayHistory(path)
            loaded.load(now=self.now + 200)
            loaded.record('mouse', 50, False, True, self.now + 300)
            cell = loaded.snapshot('mouse', self.now + 300, tz=timezone.utc)['bins'][24]
            self.assertEqual(cell['coverage'], 100)

    def test_hard_caps_and_retention(self):
        for i in range(MAX_DEVICES + 5):
            self.history.record(str(i), 50, False, True, self.now)
        self.assertEqual(len(self.history._devices), MAX_DEVICES)
        for i in range(MAX_SEGMENTS + 10):
            self.history.record('mouse', i % 100, False, True, self.now + i)
        self.assertEqual(len(self.history._devices['mouse']), MAX_SEGMENTS * 4)
        self.history.record('fresh', 50, False, True, self.now + RETENTION + 1000)
        self.assertEqual(list(self.history._devices), ['fresh'])

    def test_corrupt_storage_is_refused_and_save_retries_atomically(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'day.json'
            for bad in ('{', '[]', '{"version":1,"devices":{"x":[NaN,1,50,5]}}',
                        '{"version":1,"devices":{"x":[1,2,true,5]}}'):
                path.write_text(bad, encoding='utf-8')
                h = DayHistory(path)
                h.load(now=self.now)
                self.assertEqual(h._devices, {})
            h.record('mouse', 50, False, True, self.now)
            with mock.patch('halo.day_history.os.replace', side_effect=OSError):
                h.save(force=True, now=self.now)
            self.assertTrue(h.dirty)
            self.assertFalse(Path(str(path) + '.tmp').exists())
            h.save(force=True, now=self.now)
            self.assertEqual(json.loads(path.read_text())['version'], 1)
            self.assertFalse(h.dirty)

    def test_concurrent_record_snapshot_and_save(self):
        with tempfile.TemporaryDirectory() as directory:
            h = DayHistory(Path(directory) / 'day.json')
            errors = []
            def run():
                try:
                    for i in range(100):
                        h.record('mouse', i % 100, False, True, self.now + i)
                        h.snapshot('mouse', self.now + 200)
                        h.save(force=True, now=self.now + 200)
                except Exception as exc:
                    errors.append(exc)
            threads = [threading.Thread(target=run) for _ in range(3)]
            for thread in threads:
                thread.start()
            for thread in threads:
                thread.join()
            self.assertEqual(errors, [])

    def test_equal_heartbeat_persistence_is_throttled_and_snapshot_detached(self):
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / 'day.json'
            h = DayHistory(path)
            h.record('mouse', 50, False, True, self.now)
            h.save(now=self.now)
            first = path.read_bytes()
            h.record('mouse', 50, False, True, self.now + 10)
            h.save(now=self.now + 10)
            self.assertEqual(path.read_bytes(), first)
            self.assertTrue(h.dirty)
            snapshot = h.snapshot('mouse', self.now + 10, tz=timezone.utc)
            snapshot['bins'][24]['level'] = 999
            self.assertEqual(h.snapshot('mouse', self.now + 10, tz=timezone.utc)['bins'][24]['level'], 50)
            h.save(now=self.now + 300)
            self.assertNotEqual(path.read_bytes(), first)
            self.assertFalse(h.dirty)

    def test_calendar_midnight_does_not_wrap_last_day_into_today(self):
        midnight = datetime(2026, 12, 1, tzinfo=timezone.utc).timestamp()
        self.history.record('mouse', 50, False, True, midnight - 60)
        self.history.record('mouse', 50, False, True, midnight + 60)
        snap = self.history.snapshot('mouse', midnight + 60, tz=timezone.utc)
        self.assertEqual(snap['end'] - snap['start'], 86400)
        self.assertEqual(snap['bins'][0]['coverage'], 60)
        self.assertEqual(sum(c['coverage'] for c in snap['bins']), 60)

    def test_device_key_migration_preserves_current_history_and_breaks_continuity(self):
        h = DayHistory()
        h.record('old', 20, False, True, self.now)
        h.record('current', 50, False, True, self.now)
        self.assertTrue(h.migrate_device_keys({'old': 'current'}))
        h.record('current', 50, False, True, self.now + 100)
        self.assertNotIn('old', h._devices)
        cell = h.snapshot('current', self.now + 100, tz=timezone.utc)['bins'][24]
        self.assertEqual(cell['level'], 50)
        self.assertEqual(cell['coverage'], 0)
        h.record('legacy', 10, False, True, self.now)
        self.assertTrue(h.migrate_device_keys({'legacy': 'new'}))
        self.assertEqual(h._devices['new'][-2], 10)
        self.assertNotIn('new', h._live)

    def test_instant_charging_observation_retains_charge_flag_without_invented_duration(self):
        h = DayHistory()
        h.record('mouse', 60, True, True, self.now)
        cell = h.snapshot('mouse', self.now, tz=timezone.utc)['bins'][24]
        self.assertTrue(cell['charging'])
        self.assertEqual(cell['coverage'], 0)
        self.assertIsNone(cell['charging_fraction'])

    def test_dst_civil_bins_skip_nonexistent_hour_and_merge_repeated_hour(self):
        # Minimal local TZif fixture: US Eastern transitions in 2026. No tzdata,
        # network, installed system timezone or global TZ mutation is required.
        spring = int(datetime(2026, 3, 8, 7, tzinfo=timezone.utc).timestamp())
        fall = int(datetime(2026, 11, 1, 6, tzinfo=timezone.utc).timestamp())
        data = (b'TZif' + bytes(16) + struct.pack('>6l', 0, 0, 0, 2, 2, 8)
                + struct.pack('>2l', spring, fall) + bytes((1, 0))
                + struct.pack('>lbb', -18000, 0, 0) + struct.pack('>lbb', -14400, 1, 4)
                + b'EST\0EDT\0')
        tz = ZoneInfo.from_file(io.BytesIO(data))
        for month, day, hours in ((3, 8, 23), (11, 1, 25)):
            midnight = datetime(2026, month, day, tzinfo=tz)
            start = midnight.timestamp()
            end = (midnight.replace(day=day + 1)).timestamp()
            h = DayHistory()
            for tick in range(int(start), int(end) + 1, 300):
                h.record('mouse', 50, False, True, tick)
            snapshot = h.snapshot('mouse', end - .001, tz=tz)
            self.assertEqual(snapshot['end'] - snapshot['start'], hours * 3600)
            self.assertAlmostEqual(sum(c['coverage'] for c in snapshot['bins']), hours * 3600 - .001, places=3)
            if hours == 23:
                self.assertIsNone(snapshot['bins'][4]['level'])
                self.assertIsNone(snapshot['bins'][5]['level'])
            else:
                self.assertEqual(snapshot['bins'][2]['coverage'], 3600)
                self.assertEqual(snapshot['bins'][3]['coverage'], 3600)


if __name__ == '__main__':
    unittest.main()
