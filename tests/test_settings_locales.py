"""Settings labels stay complete and format safely in every shipped language."""
from string import Formatter
import unittest

from halo import i18n
from halo.locales import de, en, es, fr, ja, kk, pl, pt, ru, uk, zh_CN, zh_TW


def _placeholders(template: str) -> set[str]:
    return {field for _, field, _, _ in Formatter().parse(template) if field is not None}


class SettingsCatalogTests(unittest.TestCase):
    def test_settings_catalogs_have_identical_nonempty_labels(self):
        expected = {key for key in en.MESSAGES if key.startswith("settings.")}
        self.assertIn("settings.title", expected)
        self.assertIn("settings.no_devices", expected)
        self.assertIn("settings.quiet_hint", expected)
        self.assertIn("settings.close", expected)
        for code, module in (("en", en), ("de", de), ("es", es), ("fr", fr), ("ja", ja), ("kk", kk),
                             ("pl", pl), ("pt", pt), ("ru", ru), ("uk", uk),
                             ("zh-CN", zh_CN), ("zh-TW", zh_TW)):
            with self.subTest(language=code):
                actual = {key for key in module.MESSAGES if key.startswith("settings.")}
                self.assertEqual(expected, actual)
                self.assertIs(i18n.LANGUAGES[code].catalog, module.MESSAGES)
                for key in expected:
                    with self.subTest(key=key):
                        value = module.MESSAGES[key]
                        self.assertIsInstance(value, str)
                        self.assertTrue(value.strip())
                        self.assertEqual(value, value.strip())

    def test_language_heading_uses_the_selected_language(self):
        for module, expected in ((en, "Language"), (fr, "Langue"), (es, "Idioma"),
                                 (pl, "Język"), (pt, "Idioma"), (de, "Sprache")):
            with self.subTest(language=expected):
                self.assertEqual(module.MESSAGES["preferences.language"], expected)

    def test_settings_placeholders_render_in_every_language(self):
        values = {"level": "25%", "error": "Example failure", "version": "1.2.3", "page": "24",
                  "preferences": "Basic preferences"}
        expected_fields = {
            "settings.default_low": {"level"},
            "settings.error": {"error"},
            "settings.open_failed": {"preferences"},
            "settings.version": {"version"},
            "settings.iconify_page": {"page"},
        }
        for code, module in (("en", en), ("de", de), ("es", es), ("fr", fr), ("ja", ja), ("kk", kk),
                             ("pl", pl), ("pt", pt), ("ru", ru), ("uk", uk),
                             ("zh-CN", zh_CN), ("zh-TW", zh_TW)):
            for key, value in module.MESSAGES.items():
                if not key.startswith("settings."):
                    continue
                with self.subTest(language=code, key=key):
                    fields = _placeholders(value)
                    self.assertEqual(fields, expected_fields.get(key, set()))
                    rendered = i18n.translate(key, language=code, **values)
                    self.assertEqual(rendered, value.format(**values))
                    for field in fields:
                        self.assertIn(values[field], rendered)

    def test_pt_catalog_matches_english_keys_and_placeholders(self):
        self.assertEqual(set(pt.MESSAGES), set(en.MESSAGES))
        for key, en_val in en.MESSAGES.items():
            with self.subTest(key=key):
                pt_val = pt.MESSAGES[key]
                if isinstance(en_val, dict):
                    self.assertIsInstance(pt_val, dict)
                    self.assertEqual(set(pt_val), set(en_val))
                    for form in en_val:
                        self.assertTrue(pt_val[form].strip())
                        self.assertEqual(_placeholders(pt_val[form]), _placeholders(en_val[form]))
                else:
                    self.assertIsInstance(pt_val, str)
                    self.assertTrue(pt_val.strip())
                    self.assertEqual(_placeholders(pt_val), _placeholders(en_val))


if __name__ == "__main__":
    unittest.main()
