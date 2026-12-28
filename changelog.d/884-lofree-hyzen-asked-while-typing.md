### Fixed

- Lofree Hyzen keyboards can go to sleep again while Halo Battery runs. Halo now asks for the
  battery only after you type on the keyboard, at most every 5 minutes, and keeps showing the last
  level in between. A level shown again in between is not counted as a new reading in the battery
  history. Halo listens for typing only while the Hyzen receiver is plugged in and the Lofree type
  is on. About 4 minutes after the last key press Halo asks the receiver only whether the keyboard
  is online, and greys the icon with the last level while the keyboard is asleep, until the next
  key press (#943).
- The taskbar widget keeps showing a keyboard that Halo asks only after typing (Lofree Hyzen,
  ATK and VGN receivers, MCHOSE K99) while it waits for typing, as the tray icon already did: the
  percentage stays under its icon, and in One Ring mode it is still picked when it has the lowest
  charge instead of disappearing (#943).
