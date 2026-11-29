"""Pure automatic-update admission/backoff tests; no clocks, files or network."""
import copy
import unittest

from halo import updates


class AutoUpdatePolicyTests(unittest.TestCase):
    def cfg(self):
        return dict(update_check=True, update_auto=True)

    def test_both_flags_require_explicit_boolean_opt_in(self):
        self.assertTrue(updates.auto_update_due(self.cfg(), "1.19.0", 100))
        for key in ("update_check", "update_auto"):
            for value in (None, False, 0, 1, "true", [], {}):
                cfg = self.cfg()
                cfg[key] = value
                with self.subTest(key=key, value=value):
                    self.assertFalse(updates.auto_update_due(cfg, "1.19.0", 100))
            cfg = self.cfg()
            del cfg[key]
            self.assertFalse(updates.auto_update_due(cfg, "1.19.0", 100))
        for cfg in (None, [], True, {}):
            self.assertFalse(updates.auto_update_due(cfg, "1.19.0", 100))

    def test_transient_failure_is_persistable_and_due_at_three_hour_boundary(self):
        cfg = self.cfg()
        updates.defer_auto_update(cfg, "1.19.0", 100)
        self.assertEqual(cfg["update_auto_failure"],
                         dict(version="1.19.0", retry_at=10900, blocked=False))
        self.assertFalse(updates.auto_update_due(copy.deepcopy(cfg), "1.19.0", 10899))
        self.assertTrue(updates.auto_update_due(copy.deepcopy(cfg), "1.19.0", 10900))
        self.assertFalse(updates.auto_update_due(cfg, "1.19.0", 0))

    def test_rollback_blocks_equivalent_version_until_manual_clear_or_new_target(self):
        cfg = self.cfg()
        updates.defer_auto_update(cfg, "1.19.0", 100, permanent=True)
        self.assertTrue(cfg["update_auto_failure"]["blocked"])
        for version in ("1.19.0", "v1.19", "1.18.0"):
            self.assertFalse(updates.auto_update_due(cfg, version, 10**9))
        self.assertTrue(updates.auto_update_due(cfg, "1.20.0", 101))
        del cfg["update_auto_failure"]
        self.assertTrue(updates.auto_update_due(cfg, "1.19.0", 101))

    def test_bad_failure_record_fails_closed_without_mutation(self):
        records = [None, False, [], "bad", {}, dict(version=42),
                   dict(version="bad"), dict(version="1.19.0"),
                   dict(version="1.19.0", blocked=0, retry_at=0),
                   dict(version="1.19.0", blocked=False, retry_at="0")]
        for value in (True, None, -1, float("nan"), float("inf"), 10**400):
            records.append(dict(version="1.19.0", blocked=False, retry_at=value))
        for record in records:
            cfg = self.cfg()
            cfg["update_auto_failure"] = record
            with self.subTest(record=record):
                self.assertFalse(updates.auto_update_due(cfg, "1.19.0", 100))
                self.assertIs(cfg["update_auto_failure"], record)
        cfg = self.cfg()
        cfg["update_auto_failure"] = dict(version="1.19.0", blocked="bad", retry_at="bad")
        self.assertTrue(updates.auto_update_due(cfg, "1.20.0", 100))

    def test_invalid_target_or_clock_never_admits_or_records_an_attempt(self):
        for version in (None, True, 42, "", "pre-1.19.0", "9" * 5000):
            cfg = self.cfg()
            self.assertFalse(updates.auto_update_due(cfg, version, 100))
            with self.assertRaises(ValueError):
                updates.defer_auto_update(cfg, version, 100)
            self.assertNotIn("update_auto_failure", cfg)
        for now in (True, None, "100", -1, float("nan"), float("inf"), 10**400):
            cfg = self.cfg()
            self.assertFalse(updates.auto_update_due(cfg, "1.19.0", now))
            with self.assertRaises(ValueError):
                updates.defer_auto_update(cfg, "1.19.0", now)
            self.assertNotIn("update_auto_failure", cfg)
        with self.assertRaises(ValueError):
            updates.defer_auto_update(self.cfg(), "1.19.0", 100, permanent=1)


if __name__ == "__main__":
    unittest.main()
