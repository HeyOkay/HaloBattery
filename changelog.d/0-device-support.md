### Added

- **Earbuds and charging cases.** Enable AirPods, Google Fast Pair or HUAWEI FreeBuds in
  Settings > Advanced > Compatibility. These experimental readers are off by default.
  AirPods and Fast Pair use passive Bluetooth LE broadcasts. A nearby pair can appear
  instead of yours. FreeBuds must be connected.
- **Mice.** Added COUGAR Revenger Pro 8K, LAMZU Orbital 8K and LM20 mice, plus
  more models from WLmouse, G-Wolves, VGN, ASUS ROG, HyperX, Glorious, Rapoo and others.
  LAMZU can keep the receiver's icon when the mouse switches to its cable.
- **Keyboards.** Added AJAZZ AK980 PRO, CHERRY MX-LP 2.1, 8BitDo Retro 87, PMO,
  NuPhy Kick75, AULA HERO 68 Air and more keyboards using SONiX or I-CHIP receivers.
- **Headsets.** Added Corsair HS80 MAX v2 Wireless with charging status, ASTRO A50 X,
  Logitech G522 LIGHTSPEED and more models from SteelSeries, HyperX, Jabra,
  Razer, Sony, ATK and MCHOSE. ATK N9 Pro and Ultra can show separate icons
  when both the cable and receiver are connected.
- **Controllers.** Added LeadJoy Saber Plus, more GameSir Nova and Cyclone models,
  Tarantula Pro, BEITONG KP20/KP70, FlyDigi Apex 5 and additional 8BitDo controllers.
- **Hardware coverage.** Many readers ported from BatteryHub still need hardware
  confirmation. Check the [device list](https://github.com/HeyOkay/HaloBattery/blob/pre-release/docs/devices.md)
  for tested models, supported connections and limitations.

### Changed

- Confirmed battery readings for the G-Wolves WARG on its 8K receiver and charging
  for the AULA F87 Pro on its wireless receiver.

### Fixed

- A phone with both hands-free and Bluetooth LE readings now shows one icon when
  Windows identifies both connections as the same device. Two phones with the
  same name stay separate.
- MCHOSE V9 Pro keeps one icon across receiver and cable connections and distinguishes
  charging, full and asleep states. A sleeping headset can show its last reading
  greyed out for up to five minutes.
- IPI PIAO mice with short replies now show their battery level on the receiver
  and cable, including the Float 88 8K.
- Supported GameSir controllers no longer show a false 100% when their own report
  is missing. Switching controllers or receivers no longer transfers a cached
  reading to a different device.
- Device cards and tray menus stay clear of a visible auto-hide taskbar.
- Halo Battery can start with more than 128 registered readers without increasing
  the number of simultaneous device queries.
