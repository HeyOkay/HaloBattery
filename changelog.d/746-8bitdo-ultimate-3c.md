### Fixed

- 8BitDo Ultimate 3C+ next to another controller (#553): it keeps its own name and
  the level from its `2dc8:2069` dongle instead of both pads showing as "Gamepad 1" /
  "Gamepad 2". The 3C+ is the only controller its dongle presents as "wired"; with two
  "wired" controllers, or when another controller's battery type isn't known, neither
  is named. When exactly one other controller and one
  Windows report are left, that controller takes its name from Windows (cleaned up like
  a single pad's, so "Xbox Wireless Controller" shows as "Xbox controller"). Names are
  numbered only where two would read the same.
