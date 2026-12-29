### Fixed

- Audeze Maxwell: the level no longer sticks at an old value when the headset stops
  answering or is switched off. Halo now reads only the headset's new reply, asks again
  when Audeze's own app or Overlay (which shares the dongle) took the answer, and keeps
  showing the last level when no answer comes: steady for 90 seconds, then greyed, for
  up to 5 minutes. A level kept this way is not recorded as a new reading in the battery
  history or used for alerts. The first level after start also shows sooner.
- A low or critical battery alert held back until after a full-screen game is no longer
  lost when the device was offline as the game ended: it now shows at the next reading at
  or below the alert level, not only after the level had first risen more than 5 points
  above it.
