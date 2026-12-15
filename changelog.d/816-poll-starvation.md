### Fixed

- The 2.1.0 pre-release builds never polled the device readers registered last, about 25
  of them (among others ATK N9, Endgame Gear, ROCCAT, PMO, I-CHIP, the SONiX keyboard
  dongles and the standard HID battery reader): the tray let at most 8 readers start per
  second, too few for every reader to get a turn within the 15 s interval. A reader that
  waits for a free slot now starts as soon as one frees, and the longest-waiting reader
  goes first (#816).
