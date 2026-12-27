### Fixed

- Lofree Hyzen keyboards can go to sleep again while Halo Battery runs. Halo now asks for the
  battery only after you type on the keyboard, at most every 5 minutes, and keeps showing the last
  level in between. A level shown again in between is not counted as a new reading in the battery
  history. Halo listens for typing only while the Hyzen receiver is plugged in and the Lofree type
  is on.
- The taskbar widget shows the percentage under a keyboard that Halo asks only after typing
  (Lofree Hyzen, ATK and VGN receivers, MCHOSE K99) while it waits for typing, as the tray icon
  already did (#943).
