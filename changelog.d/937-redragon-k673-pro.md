### Added

- Show the battery level of the Redragon Ucal Pro (K673 Pro) keyboard on its 2.4 GHz
  receiver. Halo only asks it while you type, at most every 5 minutes, so the keyboard
  can still go to sleep.

### Fixed

- Stop the CompX mouse reader from sending its battery query to Compx keyboard
  receivers that can't take it, and stop repeating the MCHOSE keyboard query to a
  Compx keyboard receiver that leaves it unanswered. A Redragon Ucal Pro (K673 Pro)
  disconnected every 15 seconds while Halo was running. Redragon M991 and other mouse
  receivers, and the MCHOSE G75 Pro and AULA keyboards, keep their reading.
