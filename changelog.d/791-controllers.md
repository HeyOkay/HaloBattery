### Added

- GameSir Nova, Nova 2 and Nova 2 Lite on the receiver or cable, Nova Vision, T3XS,
  Cyclone 3 and N3S, read from the pad's own battery report in XInput mode.
  Unverified on hardware; ported from BatteryHub.
- GameSir NovaPro (Super Nova) and Tarantula Pro on the receiver or cable.
  Unverified on hardware; ported from BatteryHub.
- While a GameSir NovaPro or Tarantula Pro charges without reporting a percentage,
  it keeps the level it had on battery only if it is the same controller (same
  address); a Nova that charges without a percentage shows no level.
- BEITONG KP20 and KP70 on their 2.4 GHz receivers. Unverified on hardware;
  ported from BatteryHub.
- FlyDigi Apex 5 on its receiver or cable. Unverified on hardware; ported from
  BatteryHub.
- 8BitDo Ultimate 2C Wireless, Ultimate 3-mode, Ultimate 2.4G, Ultimate
  Bluetooth and Ultimate Wireless in D-input mode. Unverified on hardware;
  ported from BatteryHub.
- 8BitDo Ultimate 2C Wireless on its 2.4 GHz receiver in XInput mode: the level is
  asked from the receiver the way the Ultimate 2's is. Unverified on hardware;
  ported from BatteryHub.

### Fixed

- The GameSir pads above no longer show Windows' constant 100 % placeholder
  while their own battery report is not answering.
- A FlyDigi Apex 5 receiver is now asked for its battery. The recorded Python
  test expected that receiver to be left unopened; its fixture now expects one
  open with an unchanged, empty result.
