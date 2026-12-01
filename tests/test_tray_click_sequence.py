import unittest
from unittest.mock import Mock

from halo.tray_click import ClickSequence


class ClickSequenceTests(unittest.TestCase):
    def setUp(self):
        self.single, self.double, self.schedule, self.cancel = (Mock() for _ in range(4))
        self.click = ClickSequence(self.single, self.double, self.schedule, self.cancel, .5)

    def test_single_waits_for_system_double_click_interval_then_fires_once(self):
        self.click.release(1)
        self.single.assert_not_called()
        self.schedule.assert_called_once()
        self.click.expire()
        self.click.expire()
        self.single.assert_called_once()
        self.cancel.assert_called_once()

    def test_release_pair_cancels_pending_card_without_flash(self):
        self.click.release(1)
        self.click.release(1.5)
        self.click.expire()
        self.double.assert_called_once()
        self.single.assert_not_called()
        self.cancel.assert_called_once()

    def test_explicit_double_notification_suppresses_trailing_release(self):
        self.click.release(1)
        self.click.double_click()
        self.click.release(1.2)
        self.click.expire()
        self.double.assert_called_once()
        self.single.assert_not_called()
        self.click.release(2)
        self.click.expire()
        self.single.assert_called_once()

    def test_close_or_context_menu_cancels_pending_single(self):
        self.click.release(1)
        self.click.clear()
        self.click.clear()
        self.click.expire()
        self.single.assert_not_called()
        self.double.assert_not_called()
        self.cancel.assert_called_once()
