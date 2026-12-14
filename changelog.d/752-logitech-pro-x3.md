### Added

- Read the Logitech PRO X 3 LIGHTSPEED headset (`046D:0B45`) in normal polling.
  The release hold is lifted: the three 50/23 exchanges the diagnostic reader was
  written from were replayed against a real receiver (bridge index 3, battery
  feature 5) and the level was read, so the PID is no longer excluded before HID
  is opened. Charging comes from the battery reply's state byte and stays unknown
  for values other than 0, 1 and 2; plugging the headset into its charger reported
  state 2 and the running app showed the charging state and reset that device's
  history. The provider's separate diagnostic entry point is unchanged.
