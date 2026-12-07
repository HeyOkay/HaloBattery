"""The device tray menu must follow the configured interface language.

The fluent flyout host picks its fonts from `host.language`. 1.18.0 builds the
per-device menus in `build_tray_menu()`, which never set that attribute, so the
host kept its English default: Chinese, Japanese and Russian menus were drawn
with the Latin fallback face and their text came from GDI font linking (a serif
face for Chinese) instead of Microsoft YaHei UI, Yu Gothic UI or Segoe UI.

No tray, no hardware. Run from the repository root:

    python -m unittest discover -s tests
"""
import types
import unittest

from test_hide_rename import dev, hb, make_app


def owner_for(app):
    """A tray icon for one fake device, registered the way the app registers it."""
    status = dev()
    owner = types.SimpleNamespace(status=status)
    app.icons[status.key] = owner
    return owner


class TrayMenuLanguageTests(unittest.TestCase):
    def test_every_locale_reaches_the_flyout_host(self):
        for language in hb.i18n.LANGUAGES:
            with self.subTest(language=language):
                app = make_app({"language": language})
                host = types.SimpleNamespace(language="en")
                app.flyout = host
                app.build_tray_menu(owner_for(app))
                self.assertEqual(host.language, language)

    def test_the_preferences_menu_keeps_reporting_the_language(self):
        # The legacy menu already did this; the test fails if a change drops it.
        app = make_app({"language": "zh_CN"})
        host = types.SimpleNamespace(language="en")
        app.flyout = host
        app.build_menu(None)
        self.assertEqual(host.language, "zh_CN")

    def test_a_build_without_a_fluent_host_still_builds_the_menu(self):
        # fluent_menu = false uses pystray's classic menu: no host to update.
        app = make_app({"language": "zh_CN", "fluent_menu": False})
        self.assertFalse(hasattr(app, "flyout"))
        menu = app.build_tray_menu(owner_for(app))
        self.assertIsInstance(menu, hb.Menu)
        self.assertTrue(menu.items)


if __name__ == "__main__":
    unittest.main()
