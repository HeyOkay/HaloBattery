# Changelog

All notable changes to Halo Battery are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and the project follows [Semantic Versioning](https://semver.org/).

See [pending changes](changelog.d/) for entries awaiting the next release review.

## [2.1.2] - Unreleased

### Added

- Read the mouse behind the ATK 8K NANO dongle on its USB cable too, with its level and charging
  state (confirmed on hardware with an ATK V1 X2). The cable shares the dongle's icon only when it
  appears as the dongle goes quiet; otherwise it keeps its own icon, and its saved settings and
  history are never moved to the dongle. While the cable shows on the dongle's icon, its readings
  are not recorded in the battery history and raise no battery alerts.
- Show the Husky Nomadic keyboard by name, with its level and charging, on
  DAREU's 2.4 GHz receiver (the one the DAREU EK75 Pro uses), including
  receivers that only answer DAREU's report-0 requests.
- Show the battery level of the EPOS | Sennheiser GSP 670 headset on its GSA 70
  USB dongle (level only, in the headset's own 20% steps).
- ROCCAT Kone XP Air on its 2.4 GHz dongle: the battery level, and charging while it
  sits on its dock. Confirmed on hardware (#856). On its USB cable the mouse gets its
  own icon, shown as charging. Halo only reads; it doesn't switch on Swarm's software mode.
- Turtle Beach Stealth 700P Gen 3: its PlayStation transmitter is read the same way as
  the PC one. The level is confirmed on hardware; like the other Stealth 700 Gen 3
  transmitters, it doesn't report charging (#856).
- **KLIM Blaze** on its 2.4 GHz receiver, through the DAREU reader. Its receiver reports
  the level in steps of 10 %. Level and charging confirmed by its owner.
- Read the Remotto MadMouse on its 2.4 GHz receiver (the EWEADN X23 Pro's
  receiver with a larger feature report). Its level and charging are confirmed
  on hardware.
- Show the battery level and charging state of the Turtle Beach Stealth 600X
  Gen 3 on its 2.4 GHz transmitter (one of its two transmitter revisions).
  Swarm II has to be closed while Halo reads it.
- Show the battery level of the Redragon Ucal Pro (K673 Pro) keyboard on its 2.4 GHz
  receiver. Halo only asks it while you type, at most every 5 minutes, so the keyboard
  can still go to sleep.
- Read keyboards on SinoWealth's "Gaming KB" 2.4 GHz receiver, such as the
  iRocks K107R, EWEADN X98 Touch and RK X98, shown as "2.4 GHz keyboard
  (SinoWealth receiver)". Level and charging, confirmed on an iRocks K107R.
- In widget display mode, Diagnostics have a "Taskbar widget" section: whether the widget is
  shown or what hid it, which kind of taskbar it found, its position, and any window over it,
  with how many seconds ago the widget captured and last checked it.
- **ATK A98 Pro** keyboard on its 2.4 GHz receiver (`373B:1152`): battery level and charging.
  While the keyboard sleeps, its last level stays visible, greyed.
- **Hide disconnected devices**, a new switch on the Devices page (off by default): the tray icon and
  widget row of a device that is off or asleep disappear, also when its receiver or dock stays plugged in,
  and return with the device.
- Show an estimated battery level for the Razer Barracuda X (2021) over its 2.4 GHz receiver.
- Optional separate tray icons (Settings > Appearance, tray display mode): Windows then remembers the position and visibility of each device icon on its own, so the icons no longer move together. Off by default, because each device icon Windows has not seen before then starts where Windows places a new icon.
- Devices in Settings has a new per-device option, Show only when battery is low. The device stays monitored and keeps its alerts, but its tray icon or widget entry appears only at or below its low battery alert level (#898).
- **Turtle Beach Stealth Pro II PC** on its charging dock (`10F5:2287`): battery level and charging.
  Close Swarm II or other headset apps first; only one program can read the dock at a time.

### Changed

- The ATK 8K NANO dongle is now called "ATK mouse (8K NANO dongle)", since it ships with more
  than one ATK mouse. Its level is confirmed on hardware.
- DAREU EK75 Pro and A980 Pro: a battery status of 2 now also shows charging,
  as DAREU's own driver reads it.
- Lofree Hyzen: the icon now turns grey with the last level once the keyboard is asleep, also when
  its receiver doesn't answer Halo's first question at all, which is what a sleeping HYZEN67's
  receiver does. The key press that wakes the keyboard isn't passed on to the PC, so Halo reacts to
  the next key you type. If the keyboard is still reconnecting when Halo then asks, Halo asks again a
  few seconds later by itself instead of waiting for more typing, so the level can come back within
  seconds once the keyboard answers; until it answers, the icon stays grey. When Halo starts, it now
  asks the keyboard once without waiting for typing, so the level shows right away, or the icon turns
  grey if the keyboard is asleep (#943).

### Removed

- NuPhy Kick75 IO receiver: Halo no longer asks it for a battery level. The
  receiver answers the question itself and never had the keyboard's level, so
  no icon could appear.

### Fixed

- The Corsair VANGUARD 96 icon no longer disappears when its Slipstream v2
  receiver answers the battery question with 0 after a long idle; the last
  level stays greyed until it answers again.
- With taskbar auto-hide on, keep the taskbar widget visible while a
  maximized window is in front, instead of hiding it until the taskbar is
  clicked. Full-screen apps, videos and games still hide it.
- With taskbar auto-hide on, the taskbar widget now slides in with the
  taskbar instead of appearing after the taskbar is fully shown.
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
- Halo starts again without admin rights when it runs through a junction, such as a Scoop install's `current` folder, or when its temporary folder sits behind one. Automatic updates stay off for such a copy, and when Halo notices the junction before downloading, that version isn't blocked: once the junction is gone, the next update check tries again.
- Stop the CompX mouse reader from sending its battery query to Compx keyboard
  receivers that can't take it, and stop repeating the MCHOSE keyboard query to a
  Compx keyboard receiver that leaves it unanswered. A Redragon Ucal Pro (K673 Pro)
  disconnected every 15 seconds while Halo was running. Redragon M991 and other mouse
  receivers, and the MCHOSE G75 Pro and AULA keyboards, keep their reading.
- With a classic (Windows 10 style) taskbar from StartAllBack, ExplorerPatcher or a similar
  tool, the taskbar widget now keeps itself above the taskbar's task button area, which could
  cover the rings so that they never appeared next to the tray (confirmed with StartAllBack).
  The Windows 11 taskbar works as before.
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
- Read the MOONDROP GM01 Pro battery level when its 2.4 GHz receiver exposes the consumer collection on interface 4.
- A device plugged in or reconnected while its family was already being read now appears right after that read finishes, instead of one full polling interval later.
- Exit now completes when the Settings window process has stopped responding, instead of doing nothing for about 45 seconds and leaving Settings unusable until the app was ended from Task Manager.
- A Settings window process that started but never connected is ended at once. It no longer makes later attempts to open Settings fail or holds back automatic updates.
- An in-app update now waits long enough for the app to finish closing an unresponsive Settings window.
- "Start with Windows" now follows a portable folder that was moved: an enabled startup entry whose program no longer exists is corrected on the next launch. An entry that names an existing copy is left as it is.
- Settings and the startup entry from the app's earlier "Battery Tray" name are picked up again on first run.
- An in-app update that was interrupted before it changed any file no longer blocks every later update with "Previous update cleanup or recovery is pending". The leftover record is cleared once the update helper is known to have stopped and it is verified that nothing was replaced.

<a name="211---unreleased"></a>

## [2.1.1] - 2026-12-23

HaloBattery 2.1.1 brings battery alerts to your desktop and games. Choose where they appear, preview them in Settings and decide which devices can interrupt you.

### Notifications

- Open **Settings → Notifications** to choose HaloBattery capsules or Windows notifications. Pick a monitor and one of six positions. A sample capsule appears as soon as you change its position.
- In fullscreen games, let clicks pass through the capsule, use Windows notifications or wait until you leave the game. You can also switch to a solid background in games.
- Charging alerts and the critical **5%** warning are on by default. Connection alerts are optional and can be muted for individual devices.
- Low and critical warnings share one silent entry per device in Notification Center. It clears when charging starts, without opening Settings.

### Device support

- Xbox-compatible controllers now use the product name from Windows when a slot can be matched to its physical device. HaloBattery hides confirmed wired gamepad interfaces built into USB keyboards.
- **ATK F1 V3 Ultimate+** now shows battery level and charging status on the newer 8K dongle-M receiver.
- **GANSS GS3104T-PRO** now shows the battery level over its 2.4 GHz receiver. Charging status is still unverified.
- **Glorious Model I 2 Wireless** reports its battery level every 20–40 seconds while in use. On the cable, HaloBattery marks the last reading as charging. After you unplug it, the widget waits for a fresh reading.
- **WLmouse Beast Miao** now appears under its own name. Battery level on the 8K receiver and charging over USB have both been confirmed.

### Fixes and improvements

- In games, battery checks speed up near warning levels. On supported devices, plugging or unplugging a USB cable triggers a check immediately. The **Razer BlackShark V2 Pro (2023)** can signal changes through its receiver.
- Unplugging a cable no longer triggers a false full-charge alert when the device keeps reporting 100%.
- Widget tooltips have rounded corners, a subtle border and more space around the text in both Windows 11 themes. The animated highlight in capsules uses less CPU.
- Closing Settings now frees its memory even if Windows cannot save the window position. This also prevents a hidden window from holding up automatic updates.
- The updater now accepts the bundled `LICENSE-EXCEPTION.txt` file and handles verification and recovery failures on Windows PowerShell.

### Updating from 2.1.0

If the built-in updater rejects the archive, download the [Windows installer](https://github.com/HeyOkay/HaloBattery/releases/download/v2.1.1/HaloBattery-2.1.1-setup.exe) or the [portable ZIP](https://github.com/HeyOkay/HaloBattery/releases/download/v2.1.1/HaloBattery-2.1.1.zip) and update manually.

## [2.1.0] - 2026-12-20
<a name="210---unreleased"></a>

**Halo Battery 2.1.0 brings battery levels to the taskbar.** New profiles start with the widget next to the system tray. If you already use tray icons, the update keeps them. Try the widget in **What's New** or switch at any time in **Settings > Appearance**.

### Choose how much to show

- **One Ring** shows the device with the lowest charge. Hover to reveal the rest. When another device connects, its icon briefly appears beside the ring. Ring Trace is the default animation for new profiles. Your saved animation stays in place.
- **All Devices** keeps every device visible. Drag the icons into the order you want and turn on percentage labels if you prefer numbers.
- **Preview both layouts** in What's New before switching. The previews use sample devices, so you can see the animation even with just one device connected.

### Colours and everyday use

- Keep the original ring colours, colour by battery level, match the active window indicator on the Windows taskbar, or pick a custom colour. Choose **OK** to save or **Cancel** to keep your old colour.
- Click another device to switch cards, click the same one to close it, or double-click to open Settings. Switching from Wi-Fi or Bluetooth to a battery card no longer immediately closes the card.
- The colour picker, Settings tabs and device family list respond faster. The widget also stays steady while Windows Quick Settings is open.

### Devices and battery readings

- New additions include Logitech PRO X 3 LIGHTSPEED, ASUS ROG Delta II, Sony INZONE Mouse-A, WEIKAV NUT75 and more mice, keyboards, headsets and controllers.
- Improved charging and full-battery readings, cable and receiver handoffs, and support for multiple devices on Corsair Slipstream receivers.
- Experimental AirPods, Google Fast Pair and HUAWEI FreeBuds readers are off by default. You can enable them in **Settings > Advanced > Compatibility**. See the [device list](https://github.com/HeyOkay/HaloBattery/blob/v2.1.0/docs/devices.md) for tested models, connection requirements and known limitations.

### Downloads

Choose **HaloBattery-2.1.0-setup.exe** for installation or extract **HaloBattery-2.1.0.zip** for portable use. This release is **unsigned**. See the verification instructions below and check your download against **SHA256SUMS.txt**.

<details>
<summary>Full change list and device-specific notes</summary>

### Added

- **Earbuds and charging cases.** Enable AirPods, Google Fast Pair or HUAWEI FreeBuds in
  Settings > Advanced > Compatibility. These experimental readers are off by default.
  AirPods and Fast Pair use passive Bluetooth LE broadcasts. Fast Pair can show nearby devices.
  AirPods require a matching model connected to this PC and the Bluetooth device type enabled.
  FreeBuds must be connected.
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
  confirmation. Check the [device list](https://github.com/HeyOkay/HaloBattery/blob/v2.1.0/docs/devices.md)
  for tested models, supported connections and limitations.
- A new Ring colour setting next to Icon colour (#590): keep the default
  colours, colour the ring by battery level (green above 50 %, amber down to
  the low battery alert, red at or below it), use the Windows accent colour, or
  pick your own colour in Settings. Low battery warnings and charging keep their
  amber, red and green, and the device pictogram stays white or black. The
  percentage in the icon, the taskbar widget and the Settings preview follow the
  same choice, and Diagnostics show which one is in use.
- JBL Quantum 810 Wireless: shown as charging while it charges from the PC's USB port, where
  the headset shows up as its own USB device (`0ECB:206A`) next to its receiver (#701). That
  device is never opened. With a wall charger, or with two 810 receivers attached (the USB
  device can't be tied to one of them), the charging state stays unknown. Confirmed on hardware
  with one receiver.
- WEIKAV NUT75 on its 2.4 GHz receiver (`0C45:FEF9`, #726), read with the same SONiX
  query as the GANSS GS3075T, as WEIKAV's own driver does. Only a receiver named
  NUT75 is asked. It shows charging only for the charge state WEIKAV's driver reads
  as charging. The level is confirmed on hardware; charging is unconfirmed.
- Corsair devices on the Slipstream v2 receiver `1B1C:2B1B`, such as the VANGUARD 96
  Wireless (#729): read with the same battery and charge queries as the SABRE v3 PRO's
  receiver, and named from the paired device's own product id. On its own USB cable the
  keyboard is asked directly, since the receiver stops answering then; it keeps the
  receiver's icon only when it appears just as that receiver goes silent. Level, charging and the cable handoff
  confirmed on hardware.
- Sony INZONE Mouse-A on its 2.4 GHz dongle (`054C:0FAF`) or USB-C cable (`054C:0FAE`, #730):
  the mouse's four battery steps are shown as an approximate level, with its charging state.
  Confirmed on the dongle and on the cable.
- Read the Logitech PRO X 3 LIGHTSPEED headset (`046D:0B45`) in normal polling.
  The release hold is lifted: the three 50/23 exchanges the diagnostic reader was
  written from were replayed against a real receiver (bridge index 3, battery
  feature 5) and the level was read, so the PID is no longer excluded before HID
  is opened. Charging comes from the battery reply's state byte and stays unknown
  for values other than 0, 1 and 2; plugging the headset into its charger reported
  state 2 and the running app showed the charging state and reset that device's
  history. The provider's separate diagnostic entry point is unchanged.
- Battery readings for the ATK F1 V3 LEVIATAN+ via its 8K wireless receiver and USB cable.
- The ARDOR GAMING Impact PRO on its 2.4 GHz receiver (`3554:F53C`, #761) and its USB
  cable (`3554:F59A`), read with the same CompX power query as the other `3554` receivers.
  On the cable it shows charging and keeps the receiver's icon when the receiver goes
  silent as the cable is plugged in; next to a receiver that still answers, each keeps its
  own icon. Confirmed on hardware on both.
- GravaStar Mercury X Pro on its 4K receiver (`3554:F54B`) and cable (`3554:F549`),
  read with the shared CompX power query (#526). The owner confirmed the level and
  charging against GravaStar's software on a 1.18 test build. The cable reading
  keeps the receiver's icon.
- **Corsair Void Elite Wireless** receiver `1b1c:0a51`, read with the same
  `c9 64` exchange as `0a55`. Battery level and charging checked on hardware.
- Corsair Void Elite Wireless is now marked Verified: the `0a55` receiver was
  already confirmed in #330.
- Show the battery level of the SteelSeries Apex Pro TKL Wireless on its 2.4 GHz
  receiver, and charging while its USB cable is plugged in.
- Battery readings for the ATK MAD R+ via the shared ATK MAD 8K dongle and its USB cable.
- Razer BlackShark V3 Pro Xbox edition on its receiver (`1532:0A55`) or USB (`1532:0A4E`).
- Battery level and charging for mice on the 2.4 GHz receiver used by the
  Delux M800 Pro, the original Ninjutso Sora and the Machenike M7 Pro (`248A:5B2F`,
  #792), and on the Delux M800 Pro's USB cable (`248A:5B2E`), which shares the
  receiver's icon unless it answers as a different mouse than the receiver names
  (then each gets its own icon); two receivers plugged in at once get an icon each.
  Confirmed on a Machenike M7 Pro, which shows "charging" without a number while
  charging, since it reports 100 % then; the other mice are ported from BatteryHub
  and not yet confirmed on hardware.
- Battery level and charging for the PowerColor ALPHYN AM10 mouse on its 2.4 GHz receiver
  (`2DBF:5036`, #792), read the way PowerColor Keystone reads it; confirmed on hardware.
- Show the battery level and charging of the Pulsar eS Xlite and eS X2 on the eS LINK dongle
  (`3710:5602`) and over USB (#794). They use the VAXEE protocol and share the VAXEE toggle,
  now named "VAXEE / Pulsar eS mice". The dongle and the eS Xlite cable share one icon; the
  eS X2 cable has its own, so a USB eS Xlite and a USB eS X2 connected together show as two
  icons. An eS X2 moved from the dongle to its cable gets its own cable icon; if the dongle
  stays plugged in, its old icon stays greyed for up to five minutes. Confirmed on hardware
  with an eS Xlite; the eS X2 is unverified.
- iRocks M49R on its receiver (`14A5:C018`, #748), read with the CompX power query on
  `ff02:0002`. The M31R keeps its own reader. Confirmed on hardware: the level is
  within 4 % of the iRocks app and charging shows.
- Delux M900 Pro units that announce model `30` on the 8K receiver (`1D57:FA65`, #741):
  the passive listener only accepted the `3F` unit, so this mouse showed no icon.
  Confirmed on hardware by the reporter, level and charging.
- INCOTT 2K receiver (`3554:F53E`, #744), read with the same CompX power query as the
  other `3554` receivers. Confirmed on hardware with an HPC02M PRO 2K, level and charging.
- Support for the Lenovo Legion M410 Wireless RGB Gaming Mouse (`17EF:6198` 2.4 GHz receiver and `17EF:6197` USB cable) using the official LADM `FF1C:0092` battery protocol.
- In Appearance, optionally show the battery level as digits below each
  taskbar widget icon. Labels are off by default.
- Show the battery level and charging state of the ASUS ROG Delta II headset on its 2.4 GHz
  receiver (also the Phantom Blade Zero edition receiver, which gets its own icon). Confirmed on
  the standard receiver.
- The Corsair Scimitar Elite Wireless SE on its Slipstream receiver (`1b1c:2b00`, #764), read
  with the same route-09 Bragi battery and charge properties as the M65 and M75 receivers.
  Level and charging confirmed on hardware (iCUE shows no percentage to compare).
- EWEADN X87 keyboards on the "2.4G Dongle" receiver (`0C45:FEFE`, #816): the level and
  charging state are asked the way EWEADN's own web driver asks this receiver family.
  The level is confirmed on the reporter's X87; charging is not confirmed yet.
- GravaStar Mercury M1 Pro on its 2.4 GHz receiver (`3554:F548`, #819): the level and
  charging state are read with the CompX power query, shown as "Compx 2.4 GHz mouse".
  Confirmed on hardware by the reporter.
- Redragon M916 Pro 4K (K1NG Pro 4K): a second USB cable id ("3-Mode Mouse") is now read like the
  first one, so the mouse keeps a battery icon on its cable. Level and charging confirmed on
  hardware.
- Show charging status for the Attack Shark G3 Pro over its USB cable on the same icon as its 2.4 GHz receiver.
- More devices read from the protocols in BatteryTray (all unverified on hardware): the ASUS
  MD200, ProArt Mouse MD301, ROG Gladius II Wireless and ROG Strix Carry mice; the ROG Azoth,
  Azoth Extreme / Extreme SE, Azoth X, Falchion RX Low Profile and Strix Scope II 96 / RX
  keyboards on their USB cable, and the first ROG Falchion on its receiver and cable.
- SteelSeries Prime Wireless, Prime Mini Wireless, Rival 650 Wireless and Aerox 3 Wireless
  Gen 2, and the Aerox 3 / 5 / 9 and Prime mice on their USB cable (shown as their own entry).
- CHERRY PIXIU 75, MX 2.0S Wireless and MX 2.0S WL Pro keyboards.
- VGN S99, V98 PRO / V98 PRO V2, VXE75 / VXE75 V2 and VXE V87 keyboards on the receiver the
  ATK V75X and VGN N75 PRO use (like those two, only one such receiver is read at a time), and
  the VGN V98 Pro V3, V87 V2, N75 V2 and V108 keyboard receivers and the iLovBee B75 receiver.
- More CompX mice: Kysona M600, Red Square Kiro, two more GravaStar receivers, the VXE MAD R's
  1K dongle and cable, the ATK A9 Ultra Max 2.0's NANO dongle, the ATK X1 Pro Max, A9 Plus,
  F1 Ultimate 2.0 and A9 Mini+ cables, the Corsair Sabre v2 Pro MG and CF (and the Ultralight's
  cable), CHERRY XTRFY, ARDOR GAMING Phantom PRO V2 and a second Pulsar X2 V2 receiver. The new
  receivers are first asked whether the mouse is connected, so a mouse that is off shows as
  asleep instead of a repeated level. Not yet confirmed on hardware.
- More LAMZU mice: the other receivers and cables of the Maya, Maya X, Maya M, Inca, Paro, Thorn,
  Thorn V2, Atlantis OG Champion, Atlantis Mini, Orcus, Mini and Tachi Lite, and LAMZU's shared
  receivers, which take the name of the mouse they hold when they report it. Not yet confirmed
  on hardware.
- WLmouse Huan / Huan M, Strider, Ying and the Beast X V2 on its cable, each on its own icon. Not
  yet confirmed on hardware.
- **Corsair mice and keyboards.** Dark Core RGB Pro, Harpoon RGB Wireless,
  Ironclaw RGB Wireless, K57 RGB Wireless and Katar Pro Wireless on their own
  receivers, and 23 Corsair mice and keyboards on their USB cable (Ironclaw,
  Harpoon, Sabre, Nightsabre, Darkstar, M75, Scimitar, K70, K65 PLUS, K100 Air,
  MAKR 75 and others). Not yet tested on hardware.
- **Razer mice and keyboards.** Cobra HyperSpeed, Naga V3 Pro, Basilisk V4
  HyperSpeed, newer DeathAdder V4 Pro and Orochi V2 versions, Pro Type Ergo,
  Joro and BlackWidow V4 Low-profile TKL HyperSpeed. Not yet tested on hardware.
- Battery level for more headsets, none of them tested on hardware yet:
  Corsair HS80 MAX, Virtuoso MAX and Void MAX Wireless v2 receivers (including
  the Xbox versions), Corsair Virtuoso RGB Wireless on its receiver or cable,
  another Corsair HS80 RGB Wireless receiver, a later SteelSeries Arctis 9,
  the other Jabra Link 390 versions, Jabra Evolve2 65 Flex and the other
  Evolve3 75 versions on their cable, more HyperX Cloud Flight and Cloud Alpha
  Wireless receivers, FIFINE HT6, ASTRO A20 X on its USB cable, Razer Kraken
  V4 Pro and Razer Kraken Kitty V3 Pro.
- More mice and cables, with ids and protocol facts from BatteryTray (all unverified in Halo
  Battery): ARDOR GAMING Renegade; Attack Shark R6 and R8, CRDRAKO KO-ONE and LunaFury LUNA33 /
  TYPE33 on their receiver or cable, and the Attack Shark R5 Ultra on its cable; Glorious Model O
  PRO Wireless, Series One PRO Wireless, Series 2 PRO and Model O 2 PRO 4K/8KHz, plus the cables
  of the Model O 2 and Model D 2 PRO; the Endgame Gear XM2we on its cable; Keychron's 8K mice on
  their cable; two more AJAZZ AJ179 cables; the AJAZZ T520 Max on its receiver or cable; the cable
  of the AJAZZ / K-Snake mice on the MCHOSE G7's receiver; MCHOSE A7 V2 and newer mice on their
  cable; and the DAREU A980 Pro on its receiver or cable. A mouse on its cable gets its own icon
  next to its receiver's.
- **Rapoo mice.** 53 more VT models (the VT0 to VT9S V2, Max V2, Air Max V2, Max Master V2 and
  Pro V2 lines, VT2K Max, VT6 / VT6 Max and others), the VT9 Pro V2's USB cable and a VT9 Pro on a
  second receiver. Not yet confirmed on hardware.
- **Mice on Xenta receivers.** Attack Shark V3 Pro, G3 Pro, V3, X1, X3, X3 Pro, X6, X8 Plus, X8 SE
  and X11 Pro, Delux M600 Pro and M900 Mini, FURYCUBE F1, F1 Pro, F3, G3, G9, G9 Pro, G11 and G13S,
  Inphic IN6 SE and IN9, MAMBASNAKE M3, and another Delux M900 Pro model code. The USB cables of the
  Attack Shark X11 and X8 Pro, Delux M600 Pro and IO Nova SE now show as their own entry while
  charging. Not yet confirmed on hardware.
- Show the battery of keyboards and mice on 81 more Rongyuan 2.4 GHz receivers
  (Attack Shark, Akko, MonsGeek and other brands). A keyboard and a mouse on one
  receiver get separate icons, and a mouse that moves to its USB cable shows as
  charging on its receiver's icon. Unverified.
- Show a mouse paired to a ROYUAN, Epomaker or MonsGeek keyboard receiver, and a
  keyboard paired to an AJAZZ AJ159 PRO, Kysona or HP 2.4 GHz mouse receiver, as
  its own icon. Unverified.
- Show the battery level and charging state of 126 more ATK and VXE mice from ATK HUB's list
  (F1, X1, Z1, U2, Y9, A9, MAD R, Ghost, Duckbill, Phantom, Dragonfly, VXE R1 and X3 families),
  80 more ATK and VXE NearLink mice on their USB cable (A9 NK, A9 3.0 NK, X1 NK, F1 V3, ZERO +,
  VXE V3 NK, R1 NK, R2 SE NK and others) and 16 more ATK NearLink 8K and NANO receivers. Each
  shows as its own entry. Untested on hardware.
- More CompX-family mice from the OpenMouse project's device tables: two more Teevolution ids,
  a GravaStar mouse cable, the G-Wolves HTX Ultra, HTS Plus (Pro), Lycan, Fenrir Pro, Fenrir
  Asym, HTX Mini (Asym) and WARG on their USB cables, the G-Wolves HT-S ACE, and DAREU's A950
  Wing (cable), A950 PRO Mg (cable) and 8K receiver. Not yet confirmed on hardware.
- INCOTT mice (Ghero, G23, G23V2, G24, Zero 29, Zero 39) on their PixArt receiver and cable,
  read like the Wraith W1 under their own name. The level appears while the mouse is in use.
  With two of these receivers plugged in (for example a Wraith and an INCOTT), each mouse is
  read on its own receiver and gets its own icon. Not yet confirmed on hardware.
- Keychron: the TurboLink 8K, "Keychron Receiver" and CANDYSIGN Link receivers,
  read like the Ultra-Link 8K but only on that receiver's battery collection,
  and the 8K Nordic mice (G3 Air, LM7 Air) on their
  Ultra-Link 8K receivers and USB cable. All unverified.
- AULA: the HERO 68 XS on its USB cable and the MINI60HE MAX on its USB cable,
  each with its own icon next to the receiver. Unverified.
- Read more mice, all unverified: the MCHOSE L7 Ultra+ on its USB cable, the
  Pulsar X2A V3 and two other wired Pulsar XS-1 mice, two more Ninjutso Sora V2
  receivers and five Sora V2 cable ids, and another Ninjutso Ten / Ten Air id.
- Read the VortexSeries IGNIX F3 Pro on its USB cable (charging shown, without a
  level) and the Redragon Invader Pro on its USB cable. Unverified.
- Show the battery level and charging state of the HyperX Pulsefire Haste 2 S on its
  2.4 GHz receiver and on its USB cable (untested on hardware).
- Show the battery level of the Reccazr R66 keyboard over its 2.4 GHz receiver. Its receiver
  reports the generic name "Wireless Gaming Keyboard", so the icon uses that name.
- Animate newly connected devices using the selected widget effect. One Ring
  briefly shows the connected device beside the current ring. Hover to see
  all devices.
- Preview One Ring and All Devices and choose the taskbar widget layout in What's New.

### Changed

- Show a battery widget next to the system tray by default for new profiles.
  Existing profiles keep their current display mode. Tray users can switch
  directly from What's new.
- In 1 Ring mode, the widget shows the device with the lowest charge. Hover
  to reveal the rest. In All devices mode, drag icons to rearrange them.
  The widget remembers the order across restarts.
- Open Settings > Appearance to switch between tray icons and the widget,
  preview shared icon settings, or choose the widget size and reveal animation.
- Confirmed battery readings for the G-Wolves WARG on its 8K receiver and charging
  for the AULA F87 Pro on its wireless receiver.
- Confirmed the battery level for the Kysona Uranus on its 2.4 GHz receiver.
- Docs: the Razer BlackShark V2 Pro for Xbox on its receiver in USB mode (`1532:0A49`, #739)
  is now Verified: the level matched Razer Synapse and charging showed. In Xbox mode the
  receiver is not read.
- Confirmed the battery level and charging for the HyperX Cloud Stinger 2 Wireless on
  its 2.4 GHz receiver.
- Docs: the Razer Barracuda X Chroma on its 2.4 GHz receiver (`1532:0574`) is confirmed
  on hardware: the level matches Razer Synapse and charging shows with the cable in (#757).
- Tests: the Pulsar/CompX reader enumerates eight vendor ids instead of seven (iRocks `14A5`
  added last), so the enumeration-count and cancellation tests expect 10 skipped lookups
  and cancel after `14A5`.
- The experimental AirPods reader now shows AirPods only while AirPods of the same
  model are connected to this PC, so someone else's AirPods nearby no longer appear.
  It needs the Bluetooth device type turned on.
- Corsair Slipstream receivers (M65 RGB Ultra, M75 and Scimitar Elite SE
  receivers) now read every paired device, each with its own icon, and name
  the device by its own model instead of the receiver's, checked again at every
  poll so a device swapped into a slot is renamed at once. The first device
  keeps its icon and history.
- Logitech: every Logitech receiver id is now polled as a receiver, Logitech
  webcams are never opened, and a directly connected older device that isn't
  found at the usual address is asked at its other one.
- Razer Barracuda X (2022): when the headset reports its own battery level
  and charging state, Halo shows those instead of its voltage-based estimate.
  After the headset loses and regains its link, the estimate shows again until
  the headset reports a new level.
- Rapoo VT mice: a status report that says "charging" in its second form now shows charging instead
  of being ignored, and a mouse that has not measured its battery yet shows no level instead of 0 %.
- Rapoo VT mice: when the receiver reports that no mouse is linked, the last level greys out instead
  of being shown as current, and a receiver that names its paired mouse shows that model's name.
  When the receiver is paired with another mouse, the previous mouse's last level is no longer
  shown under the new mouse's name.
- AJAZZ AJ159 PRO, Kysona and HP 2.4 GHz receivers: the mouse level is now read
  when a keyboard shares the receiver. Before, the keyboard's level in the same
  reply hid the mouse.
- DAREU's A950 PRO Mg receiver (shown as Zenith Pro) now shows charging only for the status
  values DAREU defines as charging; any other value shows the level without a charging state.
- AULA receivers on the SONiX `AA 10` read (F87 Pro V2C, MINI60HE MAX) now show
  charging from the keyboard's own charging flag.
- AULA HERO 68 Air: any charging bit in the status byte now shows charging, and
  a full battery is shown as full.
- Keychron 4K Link receiver: a full battery is shown as full, and only the states
  the protocol defines count as charging.
- MCHOSE L7 Ultra and L7 Ultra+ on their receiver: while the receiver says the
  mouse is not linked, no new level is shown and the last one stays greyed.
- Name the Valkyrie VK M3 and VK M3 Lite on the receiver they share with the
  AJAZZ AJ179 V2 MAX, with charging shown as unknown for them. The name, the
  last level and charging stay with the receiver or cable that reported them,
  so another mouse on those ids never shows them; a cable that takes over
  from the receiver starts fresh until it sends its own reading.
- Show an AJAZZ AJ159 Apex on the receiver it shares with the AM Infinity under
  its own name and icon; a receiver on that id that names neither is no longer
  asked.
- Corsair mice read through their SLIPSTREAM receiver, such as the Scimitar
  Elite Wireless SE, now show as charging (full at 100 %) when the mouse
  reports a finished charge, instead of not charging. A charge answer that
  could also be a late battery answer at a near-empty level now leaves charging
  unknown instead of showing the mouse or headset as charging.
- ASUS ROG and TUF mice that refuse the first battery request while waking up
  are asked once more, so the level shows on that poll instead of the next.
- ROCCAT Kone Pro Air: show the exact battery percentage instead of the value rounded
  down to 10 %, and take the charging state from the mouse's own charging flag instead
  of assuming the USB cable always charges it (untested on hardware).
- One Ring now expands with Ring Trace by default. Existing animation choices are preserved.

### Removed

- 8BitDo Ultimate 2C Wireless on its 2.4 GHz receiver (`2DC8:310A`): the receiver is no
  longer asked the Ultimate 2's battery questions. On hardware it answered neither, and
  8BitDo's own software shows no battery for it either (#758). The pad is still named and
  shown as connected, with no battery level.

### Fixed

- Clicking the same icon again closes its card. Clicking another icon switches
  cards immediately. Two clicks outside the Windows double-click interval
  no longer open Settings.
- Device cards and menus stay in front of other windows and slide behind the
  taskbar when dismissed. The widget keeps the active device highlighted
  while its card is open.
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
- With MyDockFinder, the icon colour now follows the colour MyDockFinder uses
  for its menu bar text, read from the logo and app name at the bar's left end,
  and from its clock when those can't be read. Before, the colour was guessed
  from the wallpaper and windows, so the icons could be black on a bar with
  white text, and could flash black for a moment on Start or Alt+Tab (#650).
  Only the bar itself is read: an end of the bar that a window covers, even
  partly, is ignored, and while its text can't be read the icons keep the last
  colour read from it, also after switching Icon colour to White or Black and
  back. Diagnostics now show which
  rule set the colour.
- A reader that has to wait its turn (another reader on the same receiver, or the
  concurrent-reader limit) is never counted as a failure and is read as soon as it
  gets its turn (#660). The C# app already behaved this way; a test now pins it.
- 8BitDo Ultimate 3C+ next to another controller (#553): it keeps its own name and
  the level from its `2dc8:2069` dongle instead of both pads showing as "Gamepad 1" /
  "Gamepad 2". The 3C+ is the only controller its dongle presents as "wired"; with two
  "wired" controllers, or when another controller's battery type isn't known, neither
  is named. When exactly one other controller and one
  Windows report are left, that controller takes its name from Windows (cleaned up like
  a single pad's, so "Xbox Wireless Controller" shows as "Xbox controller"). Names are
  numbered only where two would read the same.
- WLmouse Beast X Pro on its 8K receiver (`36A7:A870`) and cable (`A871`) is shown
  again. Like the Sword X 8K, it was left off the list of WLmouse receivers asked for
  the battery level, so the mouse didn't appear (#720). Ids from WL MOUSE HUB's model
  table; the receiver and charging with the cable in were confirmed by the owner
  with a 1.18 test build.
- Wait up to 1.5 s for the first reply from the G-Wolves 8K receiver before marking the
  WARG asleep (#785).
- Recover the taskbar widget when Explorer's content layer covers it and
  the first attempt to restore its position has no effect.
- Use white for active widget icons on a dark taskbar at every size and
  restore contrast for Standard on a light taskbar. Antialiasing and stroke
  widths are unchanged.
- The 2.1.0 pre-release builds never polled the device readers registered last, about 25
  of them (among others ATK N9, Endgame Gear, ROCCAT, PMO, I-CHIP, the SONiX keyboard
  dongles and the standard HID battery reader): the tray let at most 8 readers start per
  second, too few for every reader to get a turn within the 15 s interval. A reader that
  waits for a free slot now starts as soon as one frees, and the longest-waiting reader
  goes first (#816).
- Logitech devices that report battery status with no level: show a fully charged device as
  100 % and charging, and a charging one with its last level or as charging, instead of nothing
  (MX Ergo, #878; level and the full state confirmed on hardware).
- Show the Attack Shark G3 Pro's battery level on its 2.4 GHz receiver on the first status frame and avoid grey-outs between its 4-second broadcasts.
- SteelSeries Aerox 5 Wireless and Aerox 9 Wireless: a fully charged mouse now shows
  100 % instead of disappearing.
- SteelSeries Rival 3 Wireless Gen 2: the charging state is shown as unknown, since this
  model's battery reply carries no charging flag.
- Make the colour wheel more responsive and save a custom ring colour only
  after OK. Cancel, Escape and clicking outside keep the previous choice.
- Reduce work during Settings tab transitions, especially when opening Advanced
  or Devices with the icon browser collapsed.
- Reduce opening delays for supported device families and long license notices.
- Show a single experimental banner in Advanced with details beside each switch.
- Match the ring and percentage to the active window indicator on the Windows
  taskbar when Windows accent colour is selected.
- Keep the taskbar widget from repeatedly moving above other widgets when
  Windows Quick Settings is open, including the Wi-Fi and Bluetooth lists.
- Keep the One Ring battery card open when switching from Quick Settings and avoid overlapping tray tooltips.

</details>

## [2.0.0] - 2026-12-12

### Changed

- Rebuild Halo Battery in C# / .NET 10 with one self-contained x64 NativeAOT
  executable. Python and an external .NET runtime are no longer required.
- Run monitoring and CPU-rendered tray cards and menus in the native background
  process. Open WinUI 3 Settings on demand in a child process from the same
  executable; unload it after 45 idle seconds without pending saves.
- Preserve existing preferences, battery history, portable profiles, device
  protocol behavior and the established tray-card and menu appearance.
- Keep per-device controls, localized Settings, Iconify browsing and custom icons,
  live diagnostics, battery history and discharge estimates.
- Package the complete native dependency/resource tree in the installer and ZIP.
  Preserve upgrade paths, installer directory selection and user profiles.
- Retain in-app download, checksum verification and update installation, with
  automatic installation available as an optional setting.
- License project code under GPL-3.0-only with the
  [Section 7 additional permission](LICENSE-EXCEPTION.txt). Contributions use the
  same terms without a CLA or copyright assignment. Releases through 1.18.0
  retain MIT; third-party components keep their own terms and notices.

### Fixed

- Show release-specific What's new summaries in all 12 interface languages,
  with the on-demand Settings process, new device support and German localization.
  Link Full release notes to the current release tag. Reject stale or incomplete
  summaries when the release version or changelog changes.
- Preserve native Bluetooth error details and cancel timed-out reads without
  starting overlapping workers; release cancellation resources on retirement.
- Drain cancelled HID operations before releasing native or caller buffers.
- Retry atomic status-file replacement when a concurrent reader briefly holds it.
- Preserve tray recovery after Explorer restarts, DPI/theme changes and sleep.
- Accept the native UI resource layout and legacy 1.18 update receipts, and
  distinguish stable releases from previews to prevent same-version reinstalls.

### Fixed in the C# app (review of the pre-release port)

Several of these intentionally differ from the Python app.

- Darmoshark Telink mice show "fully charged" when the receiver reports power state 2.
- ATK N9 Pro: the serial port opens with DTR and RTS on, so receivers that wait for the
  host's "port open" signal answer.
- Standard HID battery: the list of all HID devices is no longer re-read in full every
  30 s when one interface cannot be listed; it is re-read only when devices change.
- Automatic updates:
  - The last readiness check and the update handoff are one step, so Settings can no
    longer open just before the app closes to install.
  - "Check now" no longer waits behind an automatic attempt.
  - Source, QA and demo runs no longer record a permanent "don't auto-update" block.
  - A manual retry clears the old failure record in the saved settings at once.
- Installer: `_internal` (the v1.18 runtime folder) is deleted only when it really is the
  v1.18 PyInstaller runtime, so a user-chosen install folder's own `_internal` is kept.
  The install-folder guard now has behavioural checks that CI compiles and runs.
- Kept readings no longer show "charging" after a device goes quiet. HyperX Haste keeps
  its last reading for at most 300 s. Semico, Niceboy, CROCIRIS, EVGA, Piao and Scyrox
  readings that are kept show as asleep.
- BatteryHub readers (Niceboy, Piao, Scyrox, Semico, Press Play) accept unknown report
  lengths. They refuse a collection only when Windows reports a length too short for
  the exchange.
- Fractal: a report length of 0 reported by Windows counts as too short, not unknown.
- Rapoo VT9 Pro: the receiver and cable share one listening budget, so one poll can no
  longer block for about 24 s.
- Device lists and device opens running at the same time on different threads can no
  longer corrupt memory and crash the app: the bundled hidapi.dll now keeps its "last
  error" text separately for each thread. Because of that, one brand's slow device list
  (for example while Windows is still setting up a device) no longer makes other brands
  wait for theirs.
- Reliability:
  - An invalid device path, or a failed report-length lookup, skips that collection
    instead of failing the whole reader.
  - Report-length lookups that fail are retried after 30 s.
  - Reply timeouts use a monotonic clock.
  - Logitech rolls back its per-receiver caches when a read times out or is cancelled.
  - Phone Link treats any icon decode failure as "unconfirmed".
  - The ATK F1 V3 SET_REPORT read keeps a reply that arrives while it is being
    cancelled.
- Diagnostics:
  - The "standard-HID copy hidden" and Phone Link fallback lines are logged again,
    once per device.
  - The NuPhy Halo96 reader keeps only its last 20 diagnostic lines.
- Tests:
  - The golden "pending" list is pinned to an explicit allowlist.
  - Discovery mode can no longer produce a passing run.
  - Device-list normalisation drops only list-comprehension filters, not real
    re-enumerations.

### Ported from the Python `pre-release` branch

Every change merged into the Python app's `pre-release` branch after v1.18.0, up to
`761a1f2a`, is now in the C# app. The golden corpus was re-exported from that commit
(33,064 observations). All observations replay in both corpus orders, with no pending
records. The 8 Dark Project ME5 Pro wake-timer observations use their recorded uptime
inputs through the provider's clock dependency; they do not assert that a new Windows
session has the exporting PC's uptime.
Not ported (not applicable to the C# app): the 1.18.1 version bump (`b843cc0`), the Python
repository layout change (`0a0fb7a`) and the PyInstaller (`sys.frozen`) branch of the update
runner from `449a85f`.
From here on the C# app may intentionally differ from the Python app where that fixes a
bug; the review-fix entries list each such difference.

#### Added

- Razer BlackWidow V4 Low-profile HyperSpeed on its receiver (`1532:02C9`, transaction id
  `0x9F`, interface 2) and cable (`02CC`, `0x1F`, interface 3), from OpenRazer PR #2700 (#703).
  The level on the receiver is confirmed by its owner (77 %); charging and the cable are not
  yet.
- ASUS ROG Strix Scope RX TKL Wireless (and Deluxe) on its own 2.4 GHz dongle
  (`0B05:1A07`): level and charging from the keyboard's `12 01` power query on the
  dongle's vendor collection, as G-Helper reads it (`AsusKeyboard.cs`,
  `Models/StrixScopeRX.cs`). Level and charging confirmed on a Deluxe (71 %; 68 %
  charging on its cable while on the dongle) (#693).
- German (Deutsch) interface language, selectable in Settings > General > Language and
  chosen automatically on a German Windows UI language.
- ASUS ROG Pelta headset (`0B05:1B84`): level and charging on its 2.4 GHz receiver,
  with the exchange G-Helper uses (#199, #678). Confirmed by its owner on the dongle:
  53 % and the charging state with the cable in.
- FlyDigi Vader 5 Pro: standalone HID battery polling when no XInput slot is
  connected, including when the XInput interface is disabled for Steam Input
  (#614). Silent endpoints pause for 15 seconds between attempts; shorter device
  keys preserve settings and history from the initial test build. Reading at 100%
  and charging indication over USB cable and the charging dock confirmed on Windows, and
  the level falling on battery (80%); the pad reports its level in 20% steps.

- Pulsar mice on the LED 8K Dongle Gen.2 (`3710:5502`, shipped with the X2 CrazyLight
  Medium): read and named like the ones on the 8K Dongle Gen.2. Pulsar's own web driver
  lists this dongle next to `5406` with the same commands (#660). On its USB cable the
  mouse (`3710:3524`, in the same driver's wired list) is read too and keeps the
  dongle's icon, and while it charges the level climbs the way Pulsar's driver shows
  it instead of jumping with the charging voltage; with no level read on battery
  to start from, it shows charging without a percentage. On battery the level is
  worked out from the battery voltage and only falls, as in Pulsar's driver, instead
  of the mouse's own 5 % steps.
- Darmoshark N3, M3 and M3S on the 2.4 GHz receiver (`248a:ff30`, `248a:ff31`)
  and on their cable, read over the receiver's `008c:0001` collection with the
  vendor's own status report (#616).
- 8BitDo Ultimate 3C+ on its 2.4 GHz dongle (`2dc8:2069`): the level is asked
  from the dongle with the query 8BitDo's own V2 software sends, so the pad
  that showed "battery level not reported" now has a percentage (#553).

- ATK's NK 8K NANO dongle (`373b:11dc`, shipped with the A9 Pro Max 3.0 NK): read
  like the NK NANO dongle `373b:1216`, which ATK's own web driver lists next to it
  with the same commands. Confirmed by its owner: the level within 1-2 points of
  ATK HUB, and charging on the cable (#671).
- Sony PULSE Elite battery display via the PlayStation Link USB adapter
  (`054C:0ECC`), without replacing the Windows HID driver.
- Choose a writable installation folder in setup. Repairs and upgrades remember
  the existing location; changing it requires uninstalling first with settings kept.
- Optional automatic updates in General settings, off by default. The app downloads
  and verifies the stable release, waits for Settings and full-screen apps to close,
  then updates in place and restarts. The default remains one-click installation.
  Failed downloads stay in-app and retry after three hours; an incomplete installation
  requires a manual retry for that version. Settings and portable data are preserved.
- Razer BlackShark V3 X Xbox edition (`1532:0A5B`): battery level and charging, read with
  the BlackShark V3 X protocol that was captured on this id. Battery and charging tested
  on one unit on the 2.4 GHz link. Plugged into a PC the headset switches to its USB mode
  (`1532:0A54`), which has no query collection, so nothing is read or sent there.
- Epomaker 2.4 GHz receiver `3151:5038`: keyboard level, read with the `F7` status request
  already used for the ROYUAN `3151:4011` receiver (the request EPOMAKER Driver v4 sends).
  The keyboard on its wired id `3151:5030` (Epomaker G84 HE) is shown as charging, without
  a level: the receiver's level is stale or inflated while charging. Tested on one unit.

- WLmouse Beast X V2 (`36A7:A856`) and Beast G (`36A7:A860` receiver, `A861`
  cable), and the MCHOSE A5 Pro identities (`2023:F017` cable, `F018` 1K
  receiver): existing readers, ids from BatteryHub's driver tables. Untried on
  hardware.

- Xtrfy M4 RGB Wireless (`25A7:FA99`): the Areson/CompX 17-byte GetPower request
  already used for the Redragon M915/M913, with the Fantech-style reply layout
  this model sends. The third layout BatteryHub accepts is ignored here, because
  a genuine 1 % frame is indistinguishable from it. Untried on hardware.
- Turtle Beach Stealth 700 Gen 3 PC transmitter (`10F5:2262`, "Stealth 700PC Gen 3"):
  the same CoAP tunnel already used for `10F5:2250/2251/2253`, from BatteryHub's
  turtlebeach.cpp. Untried on hardware.
- ENDORFY Viro Wireless on its 2.4 GHz dongle (`3738:0072`): the Airoha RACE
  battery request already used for the AKG N9 and Audeze Maxwell, with the level
  in the `05 5D` indication and no charging flag. Untried on hardware.
- JBL Quantum 360 / 610 / 810 Wireless receivers (`0ECB:2115` / `205C` / `2069`):
  the same read-only GET 68 / GET 49 exchange as the Quantum 350, with each
  model's own interface-5 collection. Untried on hardware.
- Redragon K1NG M999 (`320F:226F`), AJAZZ AK992 (`320F:50C3`) and the Akko V9
  Dash Pro / Dash V9 Ultra receivers (`38EE:000C` / `000F`): the read-only
  Evision status request, with the checksum frame the Akko ids use. Untried on
  hardware.
- HyperX Pulsefire Haste Wireless (original) on its receiver (`03F0:028E`) and
  USB cable (`048E`): the read-only GET_BATTERY `0x51` query, with 0/0xFF shown
  as an unknown level instead of 0 %. Untried on hardware.
- Sharkoon Skiller SGM50W (`260D:1125`) and Zenith Pro (`260D:1114` receiver,
  `1143` cable): the Compx power query, on the feature/input pair for the
  Sharkoon and the output collection for the Zenith. Untried on hardware.
- Redragon M916 Pro 4K receivers (`3554:F54C/F54F/F55F`) and USB cable
  (`3554:F54E`): read CompX battery and charging on the FF02 report-8 collection.
- Kysona Uranus and HP Professor 1 on the shared 2.4 GHz receiver (`3151:5031`):
  read the level with the AJ-series exchange, no charging flag and no writes.
- Logitech G321 LIGHTSPEED headset on its 2.4 GHz receiver (`046D:0B39`): read the
  level with the vendor's `24 2B` feature report (G321 Studio). No charging flag.
  Confirmed by its owner on the dongle, also with the cable in (#654).
- ATK N9 Pro receiver (`373B:11CB`): serial link, battery percentage and charging
  queries, with bounded reads and no configuration writes.
- Dark Project ME5 Pro battery level on its 2.4 GHz 8K receiver (`3554:F5BC`)
  and USB cable (`3554:FB2D`), with one icon across both connections and a
  charging indicator driven by the mouse's power report. During USB charging,
  the estimate follows the manufacturer's charging rates to avoid showing 99%
  within minutes of plugging in a nearly empty mouse.
- Waizowl OGM Pro V2 on the OGM 8K receiver (`1915:0728`), read with the requests of
  Waizowl's own web driver (Waizowl Hub). On its USB cable (`1915:07A2`) the mouse is
  shown as charging on the same icon, with the last level read before it was plugged
  in: the cable reply always says 100 %.
- MCHOSE K87 V3 on its 2.4 GHz receiver (`3837:1015`): the M HUB `0900` device-info
  read already used for the K7 V2 Ultra+, on the receiver's own `ff80:0001` collection.
  The keyboard keeps an icon of its own instead of the shared `3837` mouse one. Level
  and charging (on its cable) confirmed on the reporter's hardware.
- MCHOSE R9 headset on its 2.4 GHz dongle (`3837:6013`): M HUB's AA `readBattery`
  frame on `ff07:0222`. Level and charging confirmed on the reporter's hardware.
- MCHOSE G75 Pro on its Compx receiver (`3554:FA09`): read with the MCHOSE M HUB
  getBattery frame already used for the K87 and G98 Pro, on the same `ff02:0002`
  collection. A silent receiver gets no placeholder icon, because AULA and LEOBOG
  keyboards share its id. Only a receiver whose command collection takes the 20-byte
  frame is written to, so the AULA / LEOBOG receivers read by the Compx reader are
  never sent it.
- Add four single-model readers from BatteryHub: AKG N9 Hybrid (`0ecb:20d9`,
  charging unknown), Alienware AW920H (`413c:a515`, charging byte), AULA A7Pro
  (`38a6:0001`; a full battery on the cable is shown as fully charged, not
  charging) and PULSE Explore on the PlayStation Link adapter (`054c:0ecc`, the
  lower earbud, charging unknown). None has been hardware-tested in Halo yet. See
  `docs/protocols.md`, "Ported BatteryHub single-model readers".
- React to a receiver or cable arriving or leaving, and to a resume from sleep, as
  soon as Windows reports it instead of at the next poll: a hidden window receives
  the same device and power broadcasts the vendor tools use and coalesces a dock's
  burst of interfaces into one refresh. The existing check every few seconds stays
  as the fallback.
- A charging device at 100 % is now shown as fully charged: its ring stops breathing
  and stays green, and the tooltip says so, translated in every language. A provider
  with a real "charged" flag can set the same state below 100 %. Only a live reading
  counts, never a greyed last known value.
- The last level kept for a sleeping mouse is never shown as charging or fully
  charged, so a mouse that fell asleep on its cable no longer looks like it is still
  charging (#109). Pulsar, Rapoo, ATK, Attack Shark R11, Dareu, Finalmouse, HyperX
  and Lamzu mice mark that reading as asleep, and moving a sleeping Rapoo mouse now
  re-reads it.
- `status.json` gains `full` and `asleep` and follows the tooltip: it no longer
  reports a sleeping mouse as charging.
- Read the standard HID battery fields of devices that publish them instead of a
  vendor protocol: page 0x06 usage 0x20 (Battery Strength) or page 0x85 usage 0x65
  (Relative State of Charge), with the page-0x85 charging, discharging, full and AC
  usages as the charge state. Only collections whose own top-level usage is a
  battery level are opened, only feature and input reports are read, and a vendor
  driver's reading always wins over the fallback. Windows' own HID parser supplies
  the report layout, so nothing is guessed.
- Show Razer Hammerhead V3 X HyperSpeed earbud battery through its 2.4 GHz
  charging-case receiver (`1532:0A64`). When both earbuds are connected, show
  the lower of their reported levels. Use Synapse's on-battery status for
  connected earbuds so low-battery alerts apply. Battery and link queries are
  resent a limited number of times when the receiver returns replies to other
  requests.
- Add two more BatteryHub headset readers: MCHOSE V9 Pro 2 (`3837:6011`,
  charging bit and percent in the MC battery body) and VGN OMNISOUND
  (`372e:10bb`, level only, charging unknown). Both are unverified in Halo;
  see `docs/protocols.md`, "Ported BatteryHub headset readers".
- Add two more BatteryHub readers: ROCCAT Syn Max Air (`1e7d:3a3f`, voltage
  curve while discharging; charging message without a percent, fully charged
  at 4180 mV on the charger) and MAONO PD200W (`352f:040e`, register `0x0042`;
  charging unknown). The standard-HID fallback no longer reads the MAONO
  receiver, whose battery field shows 0 % while the microphone is off. Both are
  unverified in Halo; see `docs/protocols.md`, "Ported BatteryHub batch 6".

#### Fixed

- Pulsar's 1K Dongle (`3710:5402`) is no longer shown as "Pulsar X2 V3": it also ships
  with the Xlite V4, whose owner confirmed the level and charging on it, so it is
  "Pulsar mouse (1K Dongle)" now; a rename carries over (#668).
- Razer: a transaction id cached only because another app's packets came back on it no
  longer pins an awake device as asleep once that app goes quiet; a "not responding" answer
  is kept only from the id that answered before (#703). With Synapse or other RGB software
  running, each packet for the other app now resends the request at once and reads it back
  after 15 ms (up to ten times), to catch the answer between lighting frames (#703).
- Plugging a device in no longer freezes the other devices' icons for a few seconds (#660).
  On Windows, building a HID device list opens every device, and one Windows is still setting
  up can hold that for 8-30 s; every reader re-read its list on any device change, so all of
  them waited. A reader's list is now read again only when its own vendor's devices change (or a
  Bluetooth LE device whose path names no vendor), and the cached lists are served while another
  list is still being read. The newly plugged device itself still appears once Windows is done.
- Rapoo VT9 Pro uses the cable's battery and charging report when available.
  With a silent cable, the receiver supplies the level and cable presence indicates
  charging. Both receiver collections are checked (#109).
- The readers for the Sharkoon Skiller SGM50W / Zenith Pro, ENDORFY Viro Wireless,
  the Evision-family receivers (Redragon M999, AJAZZ AK992, Akko Dash) and the original
  HyperX Pulsefire Haste Wireless were shipped but never switched on, so the app never
  polled them. They now run, the Haste has a Device types entry of its own instead of
  sharing HyperX Cloud II's, and a test fails if an exported reader is left out again.

- Fractal Design Scape: the reader skipped the headset's only vendor collection on
  Windows, because hidapi there reports no report lengths and a missing length was
  treated as zero. It now treats a missing length as unknown, and says in Diagnostics
  when a Scape is present without a usable collection (#656).

- The same mistake kept eleven more readers from ever running on Windows: Areson,
  Fantech / Redragon Invader Pro, JBL HIDV3, MOONDROP, the older MSI wireless mice,
  Ninjutso Sprime, Wraith, CHERRY, Machenike L7, Royal Kludge and the Arbiter mice
  checked report lengths that Windows hidapi never fills in. A missing length is now
  read from Windows' own HID parser (a zero-access open, nothing sent to the device),
  and treated as unknown, not zero, when Windows cannot say either.
- The VGN F1 on its 1K receiver (`25A7:FA7C`) is read by the Fantech reader, which
  that fix let run: its owner confirmed the level against VGN Hub and charging on the
  cable. The receiver is now shown as "VGN F1", from its own product string, instead
  of "Fantech Helios Go XD5"; its key is unchanged, so a rename carries over (#672).
- GameSir G7 Pro on its dongle as `3537:6701`: Windows' constant "100 of 1000"
  battery report is no longer shown as 10 % (it said 10 % at 89 %, #665).
- Name the shared Compx receiver (`3554:FA09`) "Compx 2.4 GHz keyboard" instead of
  "MCHOSE G75 Pro": AULA keyboards ship with it too, and an AULA F99 Pro was
  confirmed reading its level on it (#636).
- Isolate completed Logitech HID I/O failures per physical device/receiver so
  an offline G733 receiver does not make another receiver's battery stale
  (#653). Retain failed devices as stale without refreshing their cached
  readings; report the collection and operation without device identifiers.
  Native deadlines, cancellation and unresolved cleanup still fail the poll.

- Keep manual release downloads available when this installation cannot update
  itself. Stop automatic retries for local installation or settings-save failures
  until a manual retry or a newer release; network and checksum failures retain
  the three-hour retry. An unsaved retry block lasts only for the current session;
  errors are still shown if saving the failure state raises an exception.
  Setup allows a new folder when the registered old
  installation no longer exists.

- Read a third-party Xbox-protocol controller's real Windows.Gaming.Input
  percentage when XInput reports no battery type (or only the coarse "medium"
  fallback) and it is the only XInput controller and report. The reporter's
  "Xbox One Game Controller" (`2c16:a2b3`) reported 70 % while Halo showed
  "not reported yet"; confirmed on that controller in the test build (#596).

- WLmouse Sword X 8K receiver (`36A7:A878`): ask it for the battery again.
  1.18.0 limited the feature query to the Beast X identities, and this
  receiver sends no heartbeat of its own, so the mouse disappeared from the
  tray (#603).
- Read the Attack Shark X11 revision that announces model code `0x07` on its
  `1d57:fa60` receiver (#646).
- Read the Inphic IN6, which announces model code `0x41` on the same `1d57:fa60`
  receiver family; shown as "Inphic IN6" (#691). On its charging cable the mouse
  leaves the receiver and appears as `1d57:fa41`; that id feeds the same icon, which
  keeps the last level and shows charging. The diagnostics header names the model
  once its frames have been seen, also when it was learned on the cable. Level and
  charging confirmed by its owner.
- A HID collection without an input report (such as `000b:0000` on the Attack Shark
  `1d57:fa60` receiver) no longer fails the whole provider poll with "report size must
  be within the transport 32 KiB limit"; only that read fails, as with hidapi (#647).
- Refresh connected ATK N9 Pro receivers every 5 seconds and Redragon M916 Pro 4K
  receivers every 15 seconds on their existing provider workers, so power cycles update the icons
  without waiting for the general battery interval. Quiet mode still suppresses
  these extra polls, and unplugged/disabled receivers stop refreshing.
- Show the charging indicator when Windows supplies a charging state for a connected Bluetooth device.

## [1.18.0] - 2026-11-27

### Added

- Pulsar mice on the shared 8K Dongle Gen.2 (`3710:5406`) are named by the model the
  mouse reports (X2N, X2H, X3, Xlite CrazyLight and the other XS-1 generation shapes)
  instead of always "X2 CrazyLight Mini". Adds the X2N CrazyLight cable id `3710:3510`.
- ASUS TUF Gaming H3 Wireless headset (`0B05:1963`): battery level from the voltage the
  headset reports, in Armoury Crate's 25 % steps, using the read request captured from
  Armoury Crate, and charging on the USB-C cable.
- Akko Verge S9 Ultra (`36EB:1087` dongle, `36EB:0087` USB cable): read the level from the
  dongle's HID report 2 (`02 10` link, `02 12` battery), decoded from a USBPcap capture of
  the vendor app, with the frame's two-byte trailer computed and the reply's trailer
  checked. The dongle exchange has no charging flag. Charging comes from the wired id
  (`36EB:0087`), which the vendor app shows as a *Charging* card: its presence is the
  charging signal and the level stays the dongle's last reading. Confirmed by the reporter
  of [#505](https://github.com/HeyOkay/HaloBattery/issues/505): the level and the cable
  charging state both work.

- VXE R1 Pro Max on its cable as `373B:1273` (some units use ATK's vendor id on the
  cable): the level and charging are read as on `3554:F58C`. On either cable id the
  mouse keeps its receiver's icon, which turns to charging and back, instead of a
  second icon that stayed for a poll interval after each plug or unplug; a name,
  hidden choice or history saved under the old cable key moves to it.

### Changed

- Refresh the project README with theme-aware previews and a Russian translation.
- Prepare a separate production signing chain for application executables,
  Inno's embedded 64-bit helper, uninstallers and temporary setup copies, and the outer installer.
  Production signing activation follows certificate issuance and verification
  of trusted timestamped signatures and installer checks.
- Recognize the pinned self-signed TEST certificate's untrusted-root result on
  Windows without trusting the certificate or accepting other signature errors.
- Make tray device names bold with smaller status details and fit menu widths to
  their content. Double-click the highlighted name to rename it in place; Enter
  saves and Escape cancels. Add a This device submenu for hiding, low-battery
  alerts and device settings. Use a system tooltip above the name, balanced
  name-highlight padding and a rounded rename field. Fit device-action and
  alert-threshold submenus to their contents. Keep nested selections behind
  overlapping submenus, close abandoned submenus after a short hover delay,
  and smooth highlight edges and the rename hint's appearance. Returning to a
  parent opener dismisses deeper menu levels; all alert menus share the same
  threshold choices. Keep highlight moves in their existing layer and apply
  structural window ordering together to avoid flicker in overlapping submenus.
- Label the MSI provider as wireless devices in Portuguese, including keyboards.
- Reduce the memory peak when Settings prepares Iconify search: build the name
  index in one buffer without filling the browsing fingerprint cache.
- Read the verified registry and icon manifests in small bounded chunks,
  avoiding large temporary buffers while retaining size and integrity checks.
- Use UTF-8 on both sides of the Iconify worker pipes so non-ASCII author names,
  searches and profile paths load correctly on Windows with legacy code pages.
- Send selected-icon changes as bounded deltas instead of repeating the full
  list on every browse request; report corrupt registry streams consistently.
- Reuse verified selected icon masters when reopening the catalog, and release
  closed Settings sessions without waiting for cyclic garbage collection.
- Browse and render Iconify candidates in a disposable process, releasing its
  search indexes and rendering memory when Settings closes. Keep only selected
  tray artwork in the app, and discard closed Settings preview frames.

- Restrict battery requests to sourced HID control collections, keep confirmed
  cable routes, hold unsourced receiver paths, and restore Barracuda receiver
  mode after failed reads. Correct
  URX and MCHOSE K87 request framing; identify Azoth 96 HE on its shared receiver.
  Barracuda `1532:0550` automatic writes are held pending a sourced capture;
  the owner-confirmed whole-build level does not identify its battery exchange.

- Identify supported Sony USB controllers by their own pairing address so one
  controller keeps its identity across USB ports and Bluetooth. Keep ambiguous
  or anonymous controllers separate instead of transferring another pad's settings.
- Refuse invalid controller battery states and capacities; report Sony battery
  faults without repeatedly treating the controller as newly connected. Avoid
  assigning Windows battery reports to multiple XInput pads by list order.
- Identify the next pre-release as 1.18.0 and allow its updater to install the
  stable 1.18.0 when available. Preview What's new uses the bundled changelog.
- Refuse malformed Attack Shark R5 battery replies instead of turning an invalid
  percentage into 0%. Keep the X820 keyboard's unsupported charging state unknown.
- Keep custom icon artwork compressed in memory: about 20-60 KB per icon instead of
  1 MB (single colour) or 4-8 MB (colour) of raw pixels.
- Custom Iconify tray icons no longer load the whole icon-library registry at start-up
  (about 4 MB, with a 12 MB peak while reading it); it is read when Settings browses
  icons or an older selection has to be checked.
- Start the tray menu's window system when the menu (or another window) first opens,
  not at start-up: about 4 MB less for sessions that never open the menu, at the
  cost of about 70 ms on the first open.
- Use less memory while running: the app no longer keeps its full-size (1024 px)
  icon artwork in memory after drawing the small icons it needs (about 4 MB), and
  saving a tray icon no longer loads every Pillow image plugin (about 1.3 MB).

- Wait briefly for GitHub release-attestation availability before completing
  pre-release verification.

- Publish selected pre-release builds manually, with matching source tags and
  immutable assets, instead of replacing one rolling release. Automatic merge
  builds remain available as Actions artifacts.

- Read Bluetooth devices inside the app instead of in a background PowerShell
  process, which used about 80 MB of memory on its own (#509). Same devices,
  levels and connect/disconnect timing; PowerShell stays the fallback if the
  in-app read fails.
- Keep a Bluetooth phone's icon and last level live through Windows connection
  flaps of up to 30 seconds instead of greying and removing it for a doze.
  Expiry greys only that phone once; later missing snapshots remove it without
  restarting the grace or changing other devices' disconnect counters.
- Rename the Settings > About "Project page" link to "GitHub page", and move the
  interface font and Lucide credits from their own card into Authors and
  licenses.
- Smoothly animate the Settings charge-ring preview when switching devices.
- Align Settings and What’s new branding with the approved logo spacing and alignment.

- URX Core75 now checks the product string as well as `36B0:3002`, so an
  EVO75 on the same receiver id is no longer labelled as a URX board (#448).
- Keep the TEST signing credential in the protected signing jobs only; build
  and packaging jobs do not receive or forward it.

- Add isolated, opt-in test signing for application and installer builds.
- MCHOSE V9 no longer retries a refused output report as a feature report;
  Atlas Air no longer falls back to an unverified CoAP tunnel. Affected devices
  can show no reading until that connection's protocol is verified. Malformed
  battery values are refused rather than clamped to a plausible percentage.
- Match What's new branding to Settings, with Outfit lettering, closer icon
  spacing and a brighter accent. Soften inactive navigation labels and glyphs,
  and fade the header wordmark on hover. Share Close
  and Exit HaloBattery hover colors, with themed pressed feedback.

- Refresh documented device-test evidence and distinguish pending support fixes
  from released behavior.

- Use independent protocol fixtures and cover the six originally surviving
  battery/history mutations without changing device requests or controller identities.

### Added
- ROYUAN 2.4 GHz keyboards (`3151:4011` receiver, reported on an Epomaker TH80 ISO):
  read the receiver's `0xF7` status feature report - keyboard level, link byte and
  device type - from the exchange documented and hardware-measured in
  `dniminenn/sharkfin` (GPL-3.0, protocol reference only). Charging is shown from the
  keyboard's own `3151:4015` enumeration when switched to wired mode (Fn+5) with a USB-C
  data cable in; the 2.4 GHz status has no usable charging field, so a wall charger stays
  unknown. Test build 2 confirmed wired charging on hardware; the wireless replies with
  and without a wall charger differ only in the level byte
  ([#560](https://github.com/HeyOkay/HaloBattery/issues/560)).
- Read the Attack Shark R11 Ultra on its 2.4 GHz CompX 8K receiver
  (`3554:FB44`) with the shared 17-byte power query, so the tray shows its
  level and charging state (#525).
  While charging it keeps the higher of the pre-cable level and the reply (the
  mouse can report a few points lower, and a plug-in poll can catch the drop).
  Reset that hold after receiver loss or a long gap; allow 30 seconds of query
  and scheduling delay beyond the five-minute quiet interval for fresh replies.
- Razer Basilisk V4 Pro (`1532:00E3` on its 2.4 GHz receiver, `1532:00E2` on
  its USB cable): added to the Razer mice table, so the receiver is no longer
  skipped as an unknown device and the cable identity reports charging through
  the same read ([#514](https://github.com/HeyOkay/HaloBattery/issues/514)).
- MCHOSE A7 V2 Pro (`3837:100A` on its receiver, `3837:4018` on its cable):
  the same 0x06 status read as the A7 V2 Ultra on interface 2 `FF01:0001`.
  Level and charging confirmed on one unit - 85 %, and charging on the cable.
- A Ko-fi shortcut in the settings rail, above the Discord shortcut, opens
  [ko-fi.com/halobattery](https://ko-fi.com/halobattery). The repository also
  shows a Sponsor button with Ko-fi and PayPal.
- Corsair SABRE v3 PRO Ultralight (`1B1C:2B42` receiver, `1B1C:2B43` on its
  cable): read the level and charge state through the Slipstream V2 exchange of
  OpenLinkHub's SABRE v3 packages - 512-byte reports to the paired mouse through
  the receiver, 64-byte reports on the cable. Only plain property reads are
  used; silence or refusals never trigger login or mode-changing writes. A cable
  connecting the mouse to the PC counts as charging when the mouse gives no charge state.
  Confirmed in [#543](https://github.com/HeyOkay/HaloBattery/issues/543) with
  test build 3: 94 % on the receiver and 97 % with the charging animation on
  the PC cable, on the reporter's unit.
- Read the 8BitDo Ultimate 2 in DInput mode (hold B while pressing Home) from
  its 34-byte status report: level in byte 14, and the charging bit in bit 7.
  On the reporter's unit that bit stayed clear with a charger connected, so
  charging is not shown for this controller rather than guessed
  ([#520](https://github.com/HeyOkay/HaloBattery/issues/520)). XInput mode keeps
  the level-only dongle query, where the controller reports no charging bit.
- Razer BlackShark V3 Pro (`1532:0577`) on its 2.4 GHz receiver: it exposes
  the same `ff14:0001` collections as the BlackShark V3, so it is read by that path
  ([#519](https://github.com/HeyOkay/HaloBattery/issues/519)). The reporter
  confirmed that the tray icon and charging animation appear on their headset.
- IO Aurora (`3554:FB08` receiver): read the level with the CompX report-8
  query, and the charging state from the mouse's own cable identity
  (`3554:FB09`), which appears when it leaves the receiver on the cable.
  Prefer the cable and accept fresh replies only after a complete query on the
  captured control collection; keep old readings greyed when a query fails.
  Confirmed on a user's unit: 100 % matching IO Hub, the charging ring on the
  PC cable and clearing when unplugged ([#493](https://github.com/HeyOkay/HaloBattery/issues/493)).
- Sony INZONE H5 (`054C:0EBF`): read its dongle's vendor HID collection
  (`FF04:0001`) with the same Sony battery frame as the INZONE H9, which that
  dongle carries over a COM port instead. Shows the level and charging state,
  and the headset as offline while it is switched off. Confirmed on an H5:
  50 % on battery, the charging state on the cable, and the icon going away
  while the headset was off.
- Add an outline Discord shortcut at the bottom of the navigation rail, with
  a tooltip and a native fade to Discord's brand color on hover.
- The 8BitDo Ultimate 2 Wireless is named as such in the controller list when it
  is the only controller connected (next to another pad it keeps the generic name)
  (#461).
- 8BitDo Ultimate 2 Wireless on its 2.4 GHz dongle (`2dc8:310b`): ask the dongle for
  the controller's battery with the query 8BitDo's own software sends
  (`81 04 21 01 00 00 06`, level at byte 18), as documented by
  [8bitdo-ultimate2-linux](https://github.com/MiguelSanzBr/8bitdo-ultimate2-linux).
  Only the vendor collection is used; the answer has no charging field, so the
  charging state stays unknown. The level is confirmed on the reporters' units;
  ([#520](https://github.com/HeyOkay/HaloBattery/issues/520)).
- Add battery monitoring for MSI VERSA PRO WIRELESS (`0DB0:1FC6`) and
  STRIKE PRO WIRELESS (`0DB0:1620`) ([#539](https://github.com/HeyOkay/HaloBattery/issues/539)).
- MCHOSE G98 Pro (`41E4:2004`) keyboard over the same Sinowealth `13 4A 01`
  command as the K87, with the charging flag read from the reply's high
  nibble. Level and charging confirmed on the reporter's hardware in
  [#378](https://github.com/HeyOkay/HaloBattery/issues/378): 94 % on
  battery, 50 % with the ring on the cable.
- Logitech G325 LIGHTSPEED (`046D:0B21`): read its vendor `0x50`/`0x23`
  battery report on `ffa0:0001`, including the charging state. Confirmed on
  the reporter's hardware in [#232](https://github.com/HeyOkay/HaloBattery/issues/232):
  the level matched G HUB and the ring followed the cable.
- Add links to the HaloBattery website and the Discord community to Settings >
  About.
- Add Kazakh and Ukrainian throughout Settings, tray menus and notifications,
  with Windows language detection and native Cyrillic headings.
- Percentage in the icon: devices that only report coarse battery steps now
  show the same `NN` number as exact devices, without a `~` marker. The tooltip
  and status file still say "about NN%".
- Add pointer-following outline highlights to rounded Settings controls without
  permanent borders.
- Show the selected Phone Link mobile device's cached battery with a phone
  pictogram, independently of Bluetooth. Previously admitted values remain
  explicitly last-reported; ancient cold-start caches cannot seed a level.
  This requires a supported Windows 11 Phone Link companion cache, not a
  real-time or all-linked-phones API. Phones classified by existing Bluetooth
  metadata also use the phone glyph.
- Logitech MX Revolution (`046D:C525`): name the HID++ 1.0 device and use
  the mouse pictogram; the existing charge-register reader already returned
  75% on the reporter's receiver. Confirmed on hardware by @breezywine in
  [#449](https://github.com/HeyOkay/HaloBattery/issues/449).
- Logitech G435 LIGHTSPEED over its Realtek receiver (`046D:0ACB`): battery as an
  approximate level, read at most once every 15 minutes and cached between reads
  because each read mutes USB audio for about 0.8 s.

- Add Zaopin Z2 4K battery reporting over USB-C and the 2.4 GHz receiver.

- **Logitech G PRO X3 SUPERSTRIKE mouse**: recognize the LIGHTSPEED receiver
  (`046d:c54f`) and the device's alternate HID++ collections (`ff43:0301`
  short, `ff43:0302` long) while keeping existing `ff00` paths preferred.
  Also recognize the `046d:c0a9` wired interface. The author reported tests on a physical mouse under Windows: battery level
  matches Logitech G HUB, charging is reported, and the tray icon greys out
  when powered off and recovers on reconnect. The author also reported wired battery
  and charging with the receiver unplugged. See [PR #465](https://github.com/HeyOkay/HaloBattery/pull/465).
  Low-battery notifications remain untested; this recovered branch has no new hardware run.
- Red Square Alumix TKL (RSQ-20055) battery level over its 2.4 GHz receiver,
  using the settings read from Red Square's web configurator ([#460](https://github.com/HeyOkay/HaloBattery/issues/460)).
  Confirmed on reporter hardware by @fogius: the level appeared in the tray.
  Charging is not exposed by that driver, so it stays unknown pending the
  reporter's cable check.
- A fading app splash with a soft icon shadow and theme-matched startup background
  while the settings window loads and restores its saved view.
- Recognize the HyperX Cloud III Wireless 03F0:0FCC receiver using the battery protocol documented by HyperBatteryMonitor; level and charging were confirmed on the reporter's hardware.
- Razer Kraken V4 (2.4 GHz receiver `1532:056C` or USB-C cable
  `1532:056B`): read the battery level and charging state over its MediaTek
  channel. Confirmed on hardware by @Zireael3Z: 87% matched the receiver and
  the charging ring followed the cable.
- **Razer BlackShark V2 HyperSpeed** (`1532:0565` receiver, `1532:056E` cable): the
  headset's MediaTek channel - report id 2 on `0xFF14`, a sequence, domain and XOR
  checksum, with `0x21` for the level and `0x2A` for the charging state. The cable is
  read first because the dongle goes quiet while it is plugged in. Protocol from
  justik13/razer-blackshark-v2-hyperspeed-webhid, with read-only implementations in
  blackshark-battery and openrazer PR #2974. **Confirmed on hardware** in #86: level
  and charging (the receiver and cable paths were not reported separately).
- **Razer BlackShark V3 X HyperSpeed** (`1532:057D` receiver / `1532:057C`
  cable, #280): the receiver's newer 64-byte feature-report protocol (report
  id `0x07`, class `0x07`, battery command `0x80`, level byte 10), from
  everyoneexe/blackshark-linux's Synapse captures. A different protocol from
  the BlackShark V3's `0x02` frames; **confirmed on hardware** in #280 for the
  level and charging, with the cable identity `057C` added in test build 4 and
  the charging flag at byte 10 fixed in test build 5.
- **ASUS ROG Azoth X** (`1c25` in the OMNI receiver's pair list): the same
  keyboard `02 12 01` read and byte-6 level as the other OMNI keyboards;
  confirmed on the reporter's keyboard in #269.
- **ASUS ROG Raikiri II** (`0b05:1c92`): the vendor query `B0 12 04` on
  `ff03:0001`, level byte 5 and charging byte 10, paired to the controller's
  one XInput slot so the generic Xbox icon is replaced rather than duplicated
  (#269). Confirmed on the reporter's hardware: 70% wireless, 69% with the
  charging ring on the cable; test build 2 uses output/input reports.
- Darmoshark N5 (`1915:0723` receiver / `1915:073c` cable): the 64-byte `ff0a:0001`
  power query, level byte 6 (legacy) or byte 11 (v2); confirmed on hardware in
  [#430](https://github.com/HeyOkay/HaloBattery/issues/430) at 63%, matching the mouse.
- Corsair M65 RGB Ultra Wireless (`1B1C:1BA6` SLIPSTREAM receiver or
  `1B1C:1BB5` USB cable): battery level and charging state, confirmed on
  hardware in [#411](https://github.com/HeyOkay/HaloBattery/issues/411).
- Teevolution Terra Pro on its 1K receiver (`3554:F520`), confirmed on
  hardware in #448; the existing `3554:F523` reader now uses the mouse pictogram.
- Battery and charging support for the Ninjutso Sora V3 on its 2.4 GHz receiver
  (`093a:eb02`) and USB cable (`093a:e010`), using the current NinjaForce
  feature-report protocol (battery command `0x12`, charging `0x11`). Tested by
  @Cynersi on both connections; the level matched NinjaForce and the cable
  reported charging.
- Open the existing What's new window from About, directly below the version.
- Lamzu Atlantis V2 (`3554:F50D`) on the Compx 17-byte power query; confirmed on hardware in [#408](https://github.com/HeyOkay/HaloBattery/issues/408) at 70 % on the receiver and 95 % while charging on the cable. The shared wired id (`3554:F50F`) is identified by its "LAMZU Atlantis Pro" product string, so it no longer appears as a Thorn.
- GANSS GS3075T (`0C45:FEFE`) keyboard support through the receiver's Sonix
  `AA 10 18` query (#379); level and charging measured by the reporter. Byte
  26 `0x01` (cable in, battery full) is shown as charging along with `0x02`.
- ATTACKSHARK X66 (`0C45:FEFE` receiver, `X66 2.4G`): read the Sonix
  33-byte battery reply; confirmed on hardware in #446. Charging is not exposed.
- **Attack Shark R5 Ultra** (`373E:0047`) reads its battery over the receiver's root `ffff:0000` collection using the R6/R8/M5 Ultra feature-report protocol. Confirmed on hardware in [#372](https://github.com/HeyOkay/HaloBattery/issues/372): 91 % on the 2.4 GHz receiver.
- **Attack Shark X820 Ultra** on its own 2.4 GHz receiver (`3151:5006`, "2.4G Wireless Keyboard") reads through the ROYUAN/MonsGeek `0xF7` status query. Confirmed at 100 % in [#372](https://github.com/HeyOkay/HaloBattery/issues/372); the wired `3151:5002` collection is not used.
- Sony INZONE H9 II (`054C:0FA8`) support over its receiver's `FF04:0001` HID
  control channel, using the read-only status query from
  marcinjakubowski/zoneout. The reporter confirmed the level in an earlier test
  build (#387); this bounded, exact-target implementation has offline tests,
  with fresh hardware and charging-transition confirmation still pending.
- AJAZZ AJ159 PRO (`3151:402d`, "AJAZZ 2.4G 8K") reads its level through the AJ-series feature exchange (`0xF7` poll, `GET_FEATURE 0x05`), with no charging flag. Confirmed on hardware in [#289](https://github.com/HeyOkay/HaloBattery/issues/289); the Kysona Uranus on the same transport remains held until its own confirmation.
- Russian localization, including native settings, tray menus, notifications,
  Windows language detection and Russian plural forms.
- Polish interface translation, including Windows language detection and Polish
  plural forms for estimates and device counts.
- Portuguese interface translation, including Windows language detection and Portuguese plural forms for estimates and device counts.
- License-only Iconify eligibility without independent brand/logo/Bluetooth
  name filters. Search all reviewed names with 50-candidate pages, round arrow
  and number buttons, predecoded neighboring previews and bounded parallel
  source downloads. Temporary gallery caches are cleared when Settings closes;
  applied icons and attribution remain available offline.
- A choice of thin or classic charge-ring thickness, shared by tray icons and
  previews. Toggle thumbs have a subtle shadow, and neutral buttons use the
  same opaque hover/pressed colors as dropdowns.
- Per-device Iconify centre pictograms in the native settings window, with
  paged search, actual-DPI ring previews, offline selections and accessible
  author/license notices. Preserve fixed SVG colors and mixed `currentColor`
  artwork; old selected mask caches upgrade in the background without dropping
  offline selections. A mandatory reviewed commercial-use registry excludes
  unverified sources; the existing battery ring and charging states are retained.

- Use the matte glass application icon for executables and the settings header,
  with less transparent padding in taskbar icons and theme-specific SVG artwork
  placed close to, and vertically centered beside, HaloBattery in the header.
- Native C# WinUI 3 settings companion, with the Mica backdrop, ThemeShadow,
  cards and page transitions extracted from the Chrome Mica Patcher reference.
  Python continues to own device polling, configuration and tray icons.
  Release packaging now publishes the companion with both .NET and Windows App
  SDK runtimes alongside the Python application; the resulting package is larger.
  Clean-machine deployment and final package size still need verification.
- A settings window with **General**, **Devices**, **Tray icons**,
  **Notifications**, **Advanced** and **About** pages. Changes apply immediately;
  the 80 × 80 pixel tray preview uses the actual icon renderer at 500%.
  Double-clicking a device's tray icon opens settings for that exact device.
  The compact right-click menu keeps device settings, refresh, app settings,
  diagnostics, updates when available and exit within reach. All eleven
  interface languages remain available.
- Bundled Outfit and Onest fonts (SIL Open Font License 1.1) and Lucide
  navigation and control glyphs for the settings window.
- Overscroll navigation between settings pages, with a neutral progress ring
  that grows with its fill, native Composition animations and quick elastic
  content return on cancellation. Pages switch after the ring finishes filling,
  and ignore wheel input until the page entry animation ends.
  Update controls and a fixed Exit button are
  on the General page.

- **Settings → Tray icons → Icon style → Outline / Filled**: switch all device pictograms
  immediately and keep the choice after restarting. Filled artwork uses lighter
  body silhouettes and compensated small details while preserving the battery ring.
- Glorious Model O- / Model D / Model D- Wireless (`258a:2024`, `2023`, `2025`;
  wired `2013`, `2012`, `2014`): the same Sinowealth battery query the Model O
  already uses, from korkje/mxw's `SUPPORTED_MICE` table
  ([#221](https://github.com/HeyOkay/HaloBattery/issues/221)). The Model O- was
  confirmed by its owner in #221 (level and charging); the Model D and D- are
  **unverified** on hardware.
- **GameSir G7 Pro 8K** (Aimlabs edition confirmed, `3537:10c6` on the dongle and
  `3537:10c5` on the cable): reads the controller's own battery level and charging
  state through its GameSir Connect HID collection, instead of the Windows
  placeholder that showed a permanent 100 %. Requires one controller in both XInput
  and Windows.Gaming.Input. The other editions use GameSir Connect's id table and
  are unverified.
- **GameSir Cyclone 2** (`3537:100b`): the same `fff0:0040` gamepad-state report
  (GameSir Connect's `proxyC2.parseGamepadState()`), so the same reader is used.
  The receiver was confirmed by the reporter on 2026-11-14 (85 %, matching
  GameSir Connect). While charging the pad enumerates as `3537:0575` with the
  same collection and Windows exposes it as a generic Xbox pad (`3537:1053`);
  the XInput provider now pairs that report to the GameSir collection instead of
  its `1000/1000` placeholder. The charging identity answers with an all-zero
  `0x12` report before its real one, so the reader now waits for a non-zero
  state instead of freezing at 0 %. When the charging identity answers only
  zeros, the same pad's generic `1053` collection is read as a fallback; the
  1053 reading keeps the Cyclone 2 name. **Confirmed on hardware** by the
  reporter on 2026-11-14 (86 %, charging, matching GameSir Connect).

- **MCHOSE X9** headset on its 2.4 GHz dongle (`3837:6045`), read with M HUB's own
  BLK battery query (`65 01` on report `0x55`). Confirmed on hardware, on Linux and on
  Windows (@Kolomhon, [#458](https://github.com/HeyOkay/HaloBattery/issues/458)): the
  level and the discharging state on the dongle. On its cable the headset leaves the
  dongle and appears as `3837:6044`, which M HUB does not read: nothing is sent to it,
  and no charging state is shown.

- **MCHOSE K99 V3** keyboard on its 2.4 GHz receiver (`3837:3033`), read with the
  GLW func-config query M HUB uses (`00 | 55 05 00 38 38 ...` → `AA 05 00 ...`,
  battery at payload byte 32; bit 7 charging). The earlier `55 03 00 38 38`
  query returned a different info frame and a wrong level (52 % while M HUB
  showed 90 %), so it was replaced. Confirmed on hardware by @Kolomhon in #458:
  the level agreed with M HUB within its 10 % display step, and the charging bit
  followed the cable. Polling is now paused until real keyboard input, so an
  idle keyboard is not woken by the battery query.

- **JBL Quantum 520 / 650 / 850 / 950 Wireless (and X variants)** on their 2.4 GHz
  receiver or USB cable: HIDV3 device-info feature report `0x88`, battery feature
  `0x000D`, level and charging in the reply. Unverified in the app; the reference
  implementation tested a Quantum 650.

- **Cooler Master MM712 / MM731** on the shared 2.4 GHz receiver or their USB
  cables: read-only vendor status request, level and charging. Unverified in the
  app; the MM712 was tested by the reference project, the MM731 path was not.

- **Royal Kludge MG6 Pro** on its 2.4 GHz receiver or USB cable: QiWang
  `GET_BATTER_VOL` read, percentage and charging. Unverified in the app.

- **ZOWIE EC-CW, DW series and U2** wireless mice: read-only EC-CW and
  DW/U2 battery queries, percentage and voltage-trend charging. Unverified in
  the app.

- **Fractal Design Scape** on its 2.4 GHz dongle or USB-C cable: read-only
  `GET_DEVICE_STATE` query, percentage and cable charging. Unverified in the app.

- **CHERRY MX 3.0S Wireless** on its 2.4 GHz receiver or USB cable: read-only
  status query, percentage and USB-powered charging. Unverified in the app.

- **Arbiter Akitsu, Areson/Redragon M915/M913, Machenike L7, MOONDROP GM01 Pro,
  Ninjutso Sora V2 and Sprime PM1**: read-only battery protocols from the vendor
  tools and community references. Unverified in the app; no hardware was available.

- **Fantech Helios Go XD5 and Redragon Invader Pro** on their 2.4 GHz dongle
  or cable: 17-byte feature request, level and charging. Unverified in the app.

- **MSI VERSA 300 ELITE and Clutch GM31 / GM41** on their receivers or cables:
  read-only status query, plus the GM41's passive raw report. Unverified in the app.

- **Wraith W1 / W1 Freestyle** on the shared PixArt ids: model check and pushed
  status report, level and charging. Unverified in the app.

- **JBL Quantum 350 Wireless** on its 2.4 GHz receiver (`0ecb:206b`): read with the
  receiver's HIDV1 feature reports (`0x68` link, `0x49` level in 5 % steps), the
  same exchange krisgfx9/Wireless-Device-Battery-Monitor uses. Charging is not
  exposed by this protocol, so the level is shown with the charger unknown.
  Test build pending on the reporter's unit.

- Add explicitly acknowledged local device diagnostics with exclusive device access,
  bounded native cleanup and sanitized JSON reports. Unverified device protocols
  stay disabled during normal use.

### Fixed

- Refuse normal startup when the shared instance guard cannot be created,
  and retain its handle so app startup respects diagnostic exclusivity.
- Show the Attack Shark R1 charging animation over its 2.4 GHz receiver,
  including when powered by a wall charger.
- Extend the Settings Close button hit target to the top-right corner while
  preserving its visible size, position and hover/pressed feedback.

- 8BitDo Ultimate 2 on its USB cable: show no battery level rather than Windows'
  `1000/1000` placeholder as 100 %. The pad answers its dongle only, and in XInput
  mode - dongle or cable - it publishes no charging state either (#520).

- Accept the documented Corsair Virtuoso XT USB cable (`1B1C:0A62`) battery
  and charging reply without relaxing receiver or other model validation.

- Explicitly support Beast X Max USB cable (`36A7:A881`) battery and charging,
  preserving one icon across cable/receiver transitions and limiting feature
  requests to documented device identities and battery collections.

- Glorious Model O: when another app (SignalRGB) is writing to the same vendor
  feature report, the diagnostics now say the channel is busy instead of
  reporting the mouse as asleep, and a refused write marks that reading stale
  without stopping any other mouse (#281).
- Slightly inset pictograms inside the Classic thick ring while preserving the thin-ring layout.
- Keep the last reported Phone Link charge visible when its cache does not
  change; stop stale charging animation and do not treat it as a live reading.
- Signal flyout shutdown on its Tk owner thread so a stopped event loop cannot
  block Windows session-end cleanup after tray icons disappear.
- Word native HID write errors like hidapi ("(0x00000001) Incorrect function."), so the
  HyperX Cloud III feature-report fallback works again; let a read with its
  own longer timeout (HyperX Cloud Flight, 2 s) end empty instead of failing; close the
  Alienware receiver after each poll; remove Bluetooth icons when Bluetooth is turned off.
- Keep cached HID transport error diagnostics available without new native calls;
  preserve bounded feature-call timeout and handle-cleanup behavior.
- Keep Settings highlights responsive during pointer movement and reuse device-family row geometry during expansion.
- Prevent native dropdown containers from clipping Settings highlights without enlarging menus.
- Match light-theme hover backgrounds on the hamburger and neutral title-bar
  buttons to the active navigation background.
- Query MCHOSE V9 Pro only through its sourced output-report transport instead
  of retrying a refused request as an unconfirmed feature report.
- Keep Atlas Air on its confirmed SInf/GSI exchange when the headset is silent,
  without sending the Stealth 700 CoAP initialization command.
- Reject malformed SteelSeries percentages and discrete battery codes before
  conversion, retaining documented raw-scale and overreporting corrections.
- Require fresh Skullcandy input instead of presenting an unchanged old snapshot
  as a new battery reading, while accepting a steady level in a fresh packet.
- Add the confirmed Turtle Beach Stealth Pro II receiver `10f5:2285`.
- Read Arctis Pro Wireless through the sourced report-ID-zero fallback when the
  original exchange receives no answer; mark its coarse levels and unknown charging.
- Refuse Glorious query echoes and provisional replies without suppressing real 0%.
- Honor MonsGeek's keyboard-online flag (zero while the keyboard is linked, as
  MonsGeek's own driver reads it) instead of displaying a mouse-only or
  disconnected-keyboard status as a current keyboard reading.
- Refuse malformed percentages in AM Infinity and
  SteelSeries Aerox instead of clamping them to a misleading 100% reading.
- Keep VGN N75 PRO preferences/history separate from ATK V75X while preserving
  ATK's cable/receiver key. Poll one active keyboard at a time, with cable priority.
- Lofree Flow Lite84: read the dongle on Compx's own USB id `3554:FA0A` as well as
  `05AC:024F`, keeping the product-string and FF02:0002 collection guard (#557).
  Confirmed by the reporter of #557 on test build 1: level, charging on the cable,
  and the reading cleared when unplugged.
- Keep Lofree Flow queries on the verified receiver control collection, preventing
  fallback writes to AULA F108 and other devices sharing its USB ID (#413).
- Integrate guarded AULA F108 Pro, MCHOSE K7 V2 Ultra+, EWEADN X23 Pro,
  Delux M900 Pro and VGN N75 PRO support from pending device pull requests,
  retaining their exact target and transport checks.
- Limit generic MCHOSE `3837` mouse queries to the documented A7 receiver collection.
  Unknown `3837` products and unsourced keyboard/collection fallbacks remain
  excluded until exact protocol evidence is available.
- Bound Steam's retained readings to the same 16 endpoints selected for polling.
- Restore the original Rapoo VT9 Pro receiver's passive battery reports, keeping
  them separate from newer Rapoo formats and accepting Windows zero padding.
- Recover wired Steam Controller support and keep identical puck devices separate,
  using one bounded passive listen window. Restore a current Simplified Chinese README.
- Keep battery polling and shutdown responsive when a provider stalls; retain basic settings and saved custom icons after companion or cache failures, and keep automatic icon migration offline.
- Limit installer cleanup to its exact executable paths and preserve portable data; verify update archives, pin process identity and report incomplete installation.
- Keep update backups and staged files after an interrupted update or failed
  rollback; verify a durable completed transaction before startup cleanup.
- After an update made by 1.17.0 or earlier, remove exactly the two backups that
  updater left (`HaloBattery.exe.old`, `_internal.old`) so the next in-app update
  can install; setup also clears them and a stuck update record.
- Load DJI's native USB backend only after its receiver is detected; keep unit tests isolated from real serial and USB devices.

- Build with read-only credentials, publish validated immutable stable assets with attestations, and keep the rolling pre-release tag fixed.

- Lock local and CI build inputs, publish native Settings with generated JSON and dynamic WinUI metadata, and exclude verification code from shipping releases.

- A MCHOSE headset unplugged in the middle of a poll no longer hides the other MCHOSE
  devices for that poll.

- Bring the existing Settings window to the foreground when a tray icon is
  double-clicked, restoring it if minimized.

- Use the current application logo in Windows tray preferences, notifications
  and What's new. Repeated What's new requests reuse the existing window,
  and consume cached release notes under the configuration lock.

- Restore the Settings window position, size, monitor, navigation panel,
  selected device, page and scroll position behind the startup splash.
  Closing Settings releases its process memory while the tray app keeps running.

- Keep the overscroll indicator centered between the page edge and nearby
  content throughout elastic motion, with a slightly stronger ring stroke. On
  General, use the full page edge and last card rather than the fixed Exit footer.

- Share one Windows tray visibility preference across device icons and safely
  migrate old records for the current executable, with a recoverable backup.

- Simplify the tray menu to one Settings action, opening the selected device when
  available. Remove trailing action-label ellipses while preserving progress text.

- Avoid redundant page layout while moving the Settings window or animating
  its navigation panel, preserving DPI updates and card-edge highlights.

- Keep card-edge reveal responsive by combining pointer updates once per frame,
  updating only nearby visible cards, and suspending it during scrollbar dragging.
  Keep XAML's frame clock active only while dragging a native scrollbar thumb
  to prevent intermittent stalls, and release it immediately when dragging ends.
  Keep native Windows mouse-wheel scrolling, including its system step and inertia,
  while consuming only boundary gestures for overscroll navigation. Install the
  native wheel filter only during page entry and its fixed cooldown, leaving
  ordinary input outside the hook.

- Use consistent scrollbars throughout settings, including lists, dropdowns and
  dialogs: immediate hover animations, inset ends and centered arrows matching
  the expanded thumb width, including fractional-DPI alignment. Fall back to
  native scrollbars if the optional shared style is unavailable.

- Animate backward overscroll at the end of the previous settings page and keep
  wheel input blocked until landing finishes. Slightly increase scroll resistance.
  Intercept native page wheel input during entry and a fixed 450 ms cooldown,
  without extending it when wheel input continues or blocking button clicks.
  Recover page entry if the native scrolling completion event is missing.

- Optically center asymmetric Iconify pictograms without changing their size
  or source colors.

- Keychron Ultra-Link 8K: fall back to an output report when the receiver
  rejects SET_FEATURE, read the charging flag in bit 7 of byte 20, and query
  every matching receiver collection so two 8K dongles get separate icons,
  each keyed on its own receiver so unplugging one never renames the other
  (#373). Only documented battery collections are opened, and the output
  retry is made only on `ffc1:0001`. The level was confirmed on a G4 with the
  test build; the charging indication has not been reported yet.
- Keychron Nape Pro (`3434:d026`): prefer the `ffc1:0001` battery collection
  over the `ff60` VIA page, retry the identical `b3 06` frame with `write()`
  on that collection when SET_FEATURE is refused or unanswered, and report the
  charging bit. A Keychron receiver without a battery collection is skipped:
  its keyboard, VIA and other collections are never opened or written.
  Confirmed on hardware by @cocowalla in #270: the Keychron M6 icon and
  100 % level match Keychron Launcher.
- Show the closed-eye Lucide glyph when a device is hidden from the tray.

- Use single-language Language card headings in English, French and Spanish.

- Use the requested Lucide settings glyphs. The device summary shows the actual
  device type as a basic outline glyph, independently of custom tray artwork.

- Publish native settings into a clean staging directory and replace the previous
  output only after success, preventing obsolete DLLs from entering local rebuilds.
  Release symbols are archived separately instead of shipping in the app folder.

- Reduce packaged settings dependencies with modular WinUI references, partial
  .NET trimming that preserves application and WinUI reflection metadata, and
  inclusion of the native publish tree without duplicate Python-side DLLs.
  Both runtimes remain bundled; wallpaper formats, fonts and languages are retained.

- Keep settings pages aligned after interrupted elastic scrolling and tab
  transitions, and position backward navigation before the page settles.
- Keep the colored Xbox logo centered inside the battery ring on both taskbar
  themes, and refresh the icon and charging previews with the current renderer.

- **Razer Barracuda X (2022) on its USB cable** (`1532:0536`) is no longer sent any
  command. 1.17.0 routed it to the BlackShark headset protocol on the strength of a
  matching `ff00:0001` collection, but it is the cable identity, not a receiver, and
  Windows refused every write ([#256](https://github.com/HeyOkay/HaloBattery/issues/256)).
  The 2.4 GHz dongle (`1532:0552`) is read as before.

## [1.17.0] - 2026-11-12

First combined upstream release after the community fork. Includes six interface
languages and expanded device support from community 1.16.0, plus the additions
and fixes in this section.
Development and future updates use `HeyOkay/HaloBattery`. Existing community-fork
installations need a manual install of the upstream build to change their update
source; their settings and battery history remain compatible.

### Included from community 1.16.0

- Six interface languages and expanded device support from community 1.16.0 are
  included for users upgrading directly from upstream 1.15.0.
- Community fixes improve shutdown, idle charging animations, history saves and
  remaining-time estimates.
- Portable startup in unwritable folders and device discovery after Windows Fast
  Startup include the community corrections.
- Battery reporting includes Xbox One S Bluetooth coarse levels, Logitech charging
  and shared cable/receiver icons, MCHOSE G7 smoothing and corrected VXE R1 naming.
- PlayStation and Steam Controller polling, Corsair Void v2 writes, Barracuda X
  protocol fallback and probe-file output include the community fixes.
- The [retained 1.16.0 changelog](https://github.com/HeyOkay/HaloBattery/blob/db0516e6ab5f50706385d50ffc20b4b9e10071a8/CHANGELOG.md#1160---2026-11-04)
  contains the detailed device list and contributor credits.

### Added

- **ATK V75X USB cable** (`320f:5055`): shares the receiver's icon and is preferred
  when both transports are connected. The PR author confirmed battery and charging
  on the cable; receiver support was already integrated.

- **BEITONG KP40D** (`20bc:515c`, 2.4 GHz receiver): reads the controller's own battery estimate and charging status through its vendor HID collection, instead of the unusable XInput / Windows battery placeholder. Requires one controller in both XInput and Windows.Gaming.Input and one matching receiver; ambiguous configurations keep the existing XInput fallback.

- **VAXEE wireless mice**: the battery level (in 5 % steps) and charging state
  over the vendor feature-report protocol, on a VAXEE 4K dongle or on the cable.
  Invalid battery values are refused instead of displayed as a full charge.
  Ported from [ryanlewis/mousebatt](https://github.com/ryanlewis/mousebatt), with
  the battery command from [stuffz/mouse-battery-monitor](https://github.com/stuffz/mouse-battery-monitor);
  confirmed on hardware on an E1 Wireless over its receiver (other models and
  the cabled path are untested).

- Per-device Lucide Speaker, Webcam, Heart Pulse (health device), House (smart home),
  Watch (smartwatch), TV Minimal (display/TV) and Radar (tag/tracker) pictograms,
  available through the Icon menu in all six interface languages. Speaker, House
  and TV Minimal are fitted to match the existing glyph-to-ring spacing.

- Per-device **Controller logo** selection: Default, Xbox, PlayStation or Nintendo
  Switch, with optional brand colors and the classic multicolor PlayStation logo.
  Choices are saved per device; automatic device types and status-file kinds are preserved.

- **ASUS ROG Harpe II Ace / Extreme** on its SPEEDNOVA receiver (`0b05:1ad0`) or cable (`0b05:1c69`): integrate the sourced battery exchange from upstream #364 without replacing existing OMNI/headset support. The PR author confirmed the Ace receiver; cable and Extreme remain unverified.
- Corsair HS80 RGB Wireless (original): battery level over direct USB
  (`1b1c:0a69`) or its wireless receiver (`1b1c:0a6b`), sharing one tray icon.
  Charging is inferred from USB presence; the powered-off charging identity
  (`1b1c:0a6a`) keeps an unknown-level icon when no battery reading is available.
  Protocol from [ST1CKEL/HS80_Control PR #2](https://github.com/ST1CKEL/HS80_Control/pull/2).
- **ASUS ROG Strix Morph 96 Wireless** on the ROG OMNI receiver (`0b05:1ace`, pair id
  `1cea`) - the same keyboard read as the Azoth and Strix Scope II (battery byte 6), added
  from the reporter's pair list. Confirmed accurate by @Pikldoornob in
  [#340](https://github.com/HeyOkay/HaloBattery/issues/340); the separate Maono request remains open.
- **URX Core75** (`36b0:3002`, 2.4 GHz dongle) - read through its VIA raw HID channel
  (`ff60:0061`, report id 0, 32-byte packets): custom-channel value 7 answers the battery,
  `08 00 07 <level>`. The framing comes from URX HUB's own device table and the reply was
  **confirmed on hardware by @TheLastGamer18** ([#245](https://github.com/HeyOkay/HaloBattery/issues/245)):
  the app detected the keyboard and the percentage matched URX HUB. A probe run with the
  charging cable in returned the same bytes, so this board does not expose a charger state -
  the app shows the level only.
- Windows installer `HaloBattery-<version>-setup.exe` (Inno Setup, `installer/HaloBattery.iss`), built with every release and pre-release. It installs per user to `%LOCALAPPDATA%\Programs\HaloBattery` without an admin prompt, adds a Start menu entry, an optional desktop icon and an optional "Start with Windows" entry, and registers an uninstaller in Settings → Apps. Uninstalling closes the app, removes its autostart and notification registry entries, and asks before deleting the settings. Installing any version over another upgrades or repairs the one install in place (one folder, one uninstall entry, no leftover library files); an older setup asks before downgrading, and refuses when run silently unless `/ALLOWDOWNGRADE` is given. The in-app updater keeps working for installed copies and updates the version shown in Settings → Apps.
- **Razer Viper V4 Pro** (`1532:00E5` on the cable, `1532:00E6` through the receiver) added to the Razer mouse table with transaction id `0x1F`, the id OpenRazer uses for it (openrazer/openrazer#2751). Confirmed on hardware by @amlidos in [#333](https://github.com/HeyOkay/HaloBattery/issues/333): the icon appears through the receiver, the level matches Synapse, and the charging state follows the cable.
- **Rapoo VT9 Pro V2** (`24ae:14a9`) - the receiver publishes the same `ff00:000e`
  vendor collection the VT7 is read on, so it joins that table entry. Unverified on
  hardware; a test build is out for [#235](https://github.com/HeyOkay/HaloBattery/issues/235).
- **Corsair M75 Wireless** (`1b1c:1bdc`, the Slipstream receiver) - it publishes the
  bragi vendor collections (`ff42:0001`/`0002`), so it is read with the Dark Core's
  framed get-property exchange. Confirmed on hardware by @SpaceJesusCosmic in
  [#301](https://github.com/HeyOkay/HaloBattery/issues/301).
- **VGN Dragonfly 4K** (`3554:f505` receiver, `3554:f506` on the cable) - the Compx exchange already used for the VXE/Pulsar receivers, battery command `0x04`. Confirmed on the receiver by @TweaknFreak (#323): the percentage agreed with the vendor tool. The cable id is claimed from the report; charging over the cable is not yet reported back.
- **Logitech G535**: its dongle is long-only and has no HID++ 2.0 feature table, so the
  provider's 2.0 ping never got an answer and the headset was shown as asleep. It is now
  read through its 1.0 charge register (`11 FF 05 0D`) before the ping, with
  HeadsetControl's G535 voltage curve ([#339](https://github.com/HeyOkay/HaloBattery/issues/339)).
  The register is answered on the `ff43:0202` collection, not the consumer one, so both are
  tried. Confirmed on hardware by @ti-henrq: `4069 mV -> 85 %` and the icon appears.
- **Compx 2.4 GHz keyboards** (`3554:fa09`: AULA F75, LEOBOG Hi75C Pro; `3554:f523`:
  Teevolution Terra Pro), **Corsair Sabre v2 Pro Ultralight** (`1b1c:2b2a`),
  **ATK X1 Pro**
  (`373b:101a`) and **ATK Fire X 8K** (`373b:101b`) - all three publish the
  Compx `ff02:0002` control collection the Pulsar/VXE family is read on, so they use
  the same 17-byte power query; the keyboard keeps a keyboard pictogram. The ATK X1 Pro is
  confirmed on hardware in [#230](https://github.com/HeyOkay/HaloBattery/issues/230) (level
  within ~5 % of ATK HUB, charging follows the cable); the keyboard receiver and the Fire X
  8K are unverified, with a test build out for
  [#247](https://github.com/HeyOkay/HaloBattery/issues/247).
- **Keychron Nape Pro** (`3434:d026`, the Link-KM receiver) - the same `b3 06` exchange as the
  Ultra-Link 8K / M5, with its vendor collection on interface 1 (`ffc1:0001`) instead of 4, so
  the provider now picks the vendor page wherever it is. Unverified on hardware; a test build
  is out for [#270](https://github.com/HeyOkay/HaloBattery/issues/270).
- Endgame Gear XM2we battery and charging through its original 2.4 GHz receiver
  (3367:1961), using documented status queries only. Battery and charging transitions verified on an XM2we receiver on Windows.
- **Plantronics Voyager 8200 UC** behind the BT600 adapter (`047f:02ee`, `047f:02f7`) - Poly's tunnelled get/set protocol on `ffa2:0003`, battery `GET 0A 1A`, level as `level / (count - 1) * 100`. **Confirmed on hardware by @DindonOz** (#328): the level matched Poly's app and the charging state was correct.
- **HyperX Pulsefire Haste 2 Wireless** (`03f0:0d97`, `03f0:0f98`) - NGENUITY's
  universal HID protocol: `50 02` asks for the battery, `51 02` answers with the level
  and charge status (plus voltage and temperature in the diagnostics). Unverified on
  hardware; a test build is out for [#304](https://github.com/HeyOkay/HaloBattery/issues/304).
- **HyperX Cloud Core Wireless** (`0951:173f` dongle, `0951:1740` USB-C) - the
  Cloud Core feature-report protocol from LennardKittner/HyperHeadset's `cloud-core`
  branch: report `0xFF` on `ff00:0001`, voltage at bytes 11-12 and charging at byte
  9. The level is approximate; the Cloud Flight voltage curve is used because the
  Cloud Core reference curve came from a failing battery and reads a healthy 3.85 V
  as full. Unverified on hardware; a test build is going to the reporter.
- **i-Rocks M31R** (`14a5:c009` receiver, `14a5:c010` cable) - the Compx frame over a
  different transport: the request is a feature report on `ff02:0002`, the reply an
  input report on `ff01:0000`, and the receiver is asked `0x03` (online) first because
  it answers a power query from cache while the mouse sleeps. Confirmed on hardware by
  @jimchen5209 in [#309](https://github.com/HeyOkay/HaloBattery/issues/309): level matches
  the vendor app, charging follows the cable, the sleeping receiver greys out and returns,
  and with receiver + cable the wired mouse shows while the wireless one is greyed.
- **Alienware Pro Wireless Gaming Keyboard** (`413c:211d`, 2.4 GHz receiver) - the level Command Center
  reads from the receiver's `ff00:0001` collection (feature report `0e a1`, answer
  `0e a1 <level> <state>`), taken from the #287 USBPcap captures. The report must be sent with
  report id 0 in front (`00 | 0e a1 ...`); the first test build omitted it, so the receiver
  ignored the writes and the keyboard sat at "no link". The charging capture also settles the
  charger state: byte 3 is `0x00` on battery and `0x04` with the cable in. **Confirmed on
  hardware by @notisv** (#287): the level matched Bluetooth, Windows and Command Center
  (`0e a1 5c 00` = 92 %) and the charging state followed the cable.
- **DJI Mic Mini 2** (`2CA3:4011`): both transmitters over the receiver's vendor interface 6,
  read passively - a seven-step gauge shown as an estimate, the charging state, and one icon
  per transmitter. It needs WinUSB bound to that interface with
  [Zadig](https://zadig.akeo.ie); without it the provider stays silent and says so in the
  diagnostics, and no other device is affected. Protocol from
  [ShadowBitBasher/DJI-Mic-Control](https://github.com/ShadowBitBasher/DJI-Mic-Control)
  (Unlicense), re-derived on a receiver here; `pyusb` and `libusb-package` are new
  dependencies, and the release workflow bundles libusb.
- **Corsair Void Elite Wireless** (`1b1c:0a55`) - the older Void exchange: output report `c9 64`, five-byte reply `64 00 <level> b1 <status>`. Unverified on hardware; a test build is out for [#330](https://github.com/HeyOkay/HaloBattery/issues/330).
- **Turtle Beach Atlas Air** (`10f5:225e`) - the receiver battery read is now
  confirmed on hardware by @Vetrices in [#310](https://github.com/HeyOkay/HaloBattery/issues/310#issuecomment-6741190943):
  the percentage matches Swarm II, charging follows the cable and updates keep working.
- **Glorious Model O Wireless** (`258a:2022`) - the Sinowealth framed battery query on the
  receiver's vendor channel (feature report `00 00 02 02 00 83`, level at byte 8, charging
  at byte 7), from the reverse-engineering work behind GloriousBatteryMonitor-Go. **Level
  confirmed on hardware by @gumocska** (#281): the percentage matched Glorious Core. While
  the mouse charges over USB it leaves the 2.4 GHz link, so the wired id (`258a:2011`) now
  tells the app it is on the cable and the icon shows charging with the last level; a wall
  adapter gives no signal, because the mouse is not talking to the receiver.
- **Razer Barracuda X (2022)** (`1532:0552`, 2.4 GHz dongle) - the dongle bridges to an
  Airoha chip and speaks RACE (`50 41`), not the Razer PA protocol the other Barracudas use;
  the PA writes were refused with "Incorrect function". Level comes from the headset's
  battery voltage through remote mode + `GET_BATTERY` (group 0x06), converted on a Li-ion
  curve, with charging inferred from the voltage spread between samples. Mirrored from
  mehdibouchami/razer-barracuda-x-battery. **Confirmed on hardware** in the test-build run:
  `3822 mV -> 38 %`, samples within 9 mV, reported as not charging; the charging inference
  still needs a run with the cable in.

- **Razer Barracuda X (2022)** (`1532:0536`) - its receiver publishes `ff00:0001`, the
  collection the PA headset path reads, and the id was simply not routed there. Unverified
  on hardware; a test build is out for [#256](https://github.com/HeyOkay/HaloBattery/issues/256).
  **Retracted after this release:** `0536` is the headset on its USB cable, not a
  receiver; that collection has no output endpoint and Windows refused every write in the
  #256 test. It never showed a battery level and is no longer sent anything (see
  Unreleased). The 2.4 GHz dongle (`1532:0552`) is the supported path.

### Not enabled in this release

- Endgame Gear 4K (`3367:1970`), AJAZZ AJ159 PRO (`3151:402d`), Kysona Uranus
  (`3151:5031`), Turtle Beach Stealth 600X Gen 3 (`10f5:2232`), Sony INZONE H9 II
  (`054c:0fa8`), Lamzu Tachi (`37b0:000c`) and Logitech PRO X 3 LIGHTSPEED
  (`046d:0b45`) remain on hold. Their current exchanges
  failed on hardware or still lack evidence of protocol compatibility. The candidate
  does not open these targets; their protocol code and simulated tests are retained
  for follow-up. Confirmed XM2we, AJ179 V2 MAX, Atlas Air and original INZONE H9
  support remains enabled. See `docs/maintenance.md` for the evidence and next steps.

### Changed

- Show charging with an unknown battery level as a steady neutral ring and a
  smoothly rotating green arc, keeping the device glyph stationary.

- Use local Lucide device pictograms inside a thin circular battery ring, with
  artwork rendered at the taskbar's physical icon size and refreshed on DPI changes.
- Refresh the icon and charging previews with explicit controller brand variants.
- Replace the remaining microphone drawing with the Lucide mic glyph, fitted and
  centered by its visible bounds with the same ring clearance as the other icons.

- Bring the community integration history back to `HeyOkay/HaloBattery`, retaining contributor credits. Updates, installer links and contribution links use the original repository again; cached offers from the fork are cleared without changing other settings.
- Document a weekly manual pre-release review and the remaining hardware follow-ups in `docs/maintenance.md`. Stable publication still requires a reviewed release PR.

### Fixed

- **ATK V75X receiver polling**: reuse successful readings for five minutes,
  retry failed requests after 30 seconds, and rate-limit typing-triggered wakes
  so bursts of input do not repeatedly poll every device.

- Softer neutral tray ink and area-sampled ring edges, avoiding excess dark/light
  coverage at small DPI sizes while preserving glyph placement and brand colors.

- Use a matching .in/.txt build requirements pair so Dependabot can update the hashed dependencies installed by CI and release builds.

- Keep unrelated devices updating and retry failed disconnected icons when one
  native tray image update fails.

- Correct colored Xbox logo alignment for light and dark taskbar themes.

- Preserve each device's stable Windows tray identity, serialize native icon-handle
  swaps during taskbar refreshes, and retry failed icon updates.

- Keep packaged modules ahead of loose source folders beside the EXE, preventing
  startup import errors when running a new build from an older checkout.

- Include the libusb backend and bundled library in pre-release builds, matching stable builds for USB devices.
- Keep Alienware and Barracuda protocol documentation in separate sections after integration; record the newer Morph 96, URX and Plantronics confirmations. A disconnected ASUS receiver no longer raises from the output-report read path.

## [1.16.0] - 2026-11-04

First release of the community fork [ahmedkhursheed23/HaloBattery](https://github.com/ahmedkhursheed23/HaloBattery): every open upstream pull request is integrated (see [HeyOkay/HaloBattery#341](https://github.com/HeyOkay/HaloBattery/issues/341)), plus fixes for open upstream issues. Updates are now checked against this fork.

### Added (integrated open upstream pull requests)
New devices (each links to the upstream pull request and its author):
- **Mice**: Hitscan Hyperlight 8K receiver ([#158](https://github.com/HeyOkay/HaloBattery/pull/158) @FisiFla); Scyrox 8K dongle and mice
  ([#182](https://github.com/HeyOkay/HaloBattery/pull/182) @antuganov); ASUS ROG OMNI receiver mice, and ASUS TX Gaming Mini Miku
  ([#185](https://github.com/HeyOkay/HaloBattery/pull/185) @metalgitter, [#205](https://github.com/HeyOkay/HaloBattery/pull/205) @miguotw); Redragon M991 ([#200](https://github.com/HeyOkay/HaloBattery/pull/200) @casparas123);
  DAREU A950 ([#212](https://github.com/HeyOkay/HaloBattery/pull/212) @6UADA); Pulsar X2 V3 Mini 8K ([#213](https://github.com/HeyOkay/HaloBattery/pull/213) @NikolaJyun); Rapoo VT7 Gen 2 /
  V700DIY-98 ([#215](https://github.com/HeyOkay/HaloBattery/pull/215) @casparas123); AJAZZ AJ179 V2 MAX ([#246](https://github.com/HeyOkay/HaloBattery/pull/246) @casparas123); ATK X1
  Ultimate Nearlink ([#279](https://github.com/HeyOkay/HaloBattery/pull/279) @mspw11); Finalmouse UltralightX ([#284](https://github.com/HeyOkay/HaloBattery/pull/284) @ArnavD74); ATK A9
  Ultimate, ATK A9 SE, NK NANO Nearlink ([#305](https://github.com/HeyOkay/HaloBattery/pull/305) @zichuanlin806-cyber,
  [#347](https://github.com/HeyOkay/HaloBattery/pull/347) @Heartestrella, [#350](https://github.com/HeyOkay/HaloBattery/pull/350) @ChristmasPika); Inphic / Attack Shark ODM family
  ([#181](https://github.com/HeyOkay/HaloBattery/pull/181) @casparas123); Razer Pro Type Ultra receiver, Viper V3 Pro SE
  ([#203](https://github.com/HeyOkay/HaloBattery/pull/203) @casparas123, [#316](https://github.com/HeyOkay/HaloBattery/pull/316) @ahmedkhursheed23); G-Wolves 8K receiver
  ([#317](https://github.com/HeyOkay/HaloBattery/pull/317) @ahmedkhursheed23); AULA V9 Max+ ([#327](https://github.com/HeyOkay/HaloBattery/pull/327) @Arborflux); LAMZU Thorn
  ([#348](https://github.com/HeyOkay/HaloBattery/pull/348) @netjabellan); EWEADN S9 ([#352](https://github.com/HeyOkay/HaloBattery/pull/352) @Rum-right); Cougar Revenger Pro 4K
  ([#354](https://github.com/HeyOkay/HaloBattery/pull/354) @Squl032).
- **Keyboards**: Lofree Flow Lite84 ([#169](https://github.com/HeyOkay/HaloBattery/pull/169) @casparas123); ASUS ROG OMNI keyboards
  ([#185](https://github.com/HeyOkay/HaloBattery/pull/185) @metalgitter); ATK V75X, with polling paused while idle ([#308](https://github.com/HeyOkay/HaloBattery/pull/308) @joeabouserhal);
  AULA F87 Pro V2C ([#327](https://github.com/HeyOkay/HaloBattery/pull/327) @Arborflux); MCHOSE K87 and MonsGeek FUN60 Pro
  ([#352](https://github.com/HeyOkay/HaloBattery/pull/352) @Rum-right); Corsair K65 PLUS Wireless ([#293](https://github.com/HeyOkay/HaloBattery/pull/293) @casparas123).
- **Headsets**: Turtle Beach Stealth Pro II and Stealth 700 Gen 3 ([#194](https://github.com/HeyOkay/HaloBattery/pull/194) @casparas123,
  [#211](https://github.com/HeyOkay/HaloBattery/pull/211) @PaulRichez); HyperX Cloud II Wireless, Kingston revision ([#198](https://github.com/HeyOkay/HaloBattery/pull/198) @casparas123);
  Skullcandy PLYR ([#207](https://github.com/HeyOkay/HaloBattery/pull/207) @casparas123); MCHOSE V9 Pro ([#248](https://github.com/HeyOkay/HaloBattery/pull/248) @AdrianH23); Sony INZONE H9
  ([#278](https://github.com/HeyOkay/HaloBattery/pull/278) @BoringMan314; needs the new `pyserial` dependency); ASUS ROG Strix Go 2.4
  ([#296](https://github.com/HeyOkay/HaloBattery/pull/296) @casparas123); HyperX Cloud Alpha Wireless ([#318](https://github.com/HeyOkay/HaloBattery/pull/318) @ahmedkhursheed23); Jabra on a
  Link 380 / 390 dongle ([#337](https://github.com/HeyOkay/HaloBattery/pull/337) @realCmdData); HyperX Cloud Flight Wireless
  ([#346](https://github.com/HeyOkay/HaloBattery/pull/346) @hahuerta); Razer BlackShark V3 and Barracuda Pro receiver
  ([#349](https://github.com/HeyOkay/HaloBattery/pull/349) @ChristmasPika, [#315](https://github.com/HeyOkay/HaloBattery/pull/315) @ahmedkhursheed23); Audeze Maxwell off-state
  ([#254](https://github.com/HeyOkay/HaloBattery/pull/254) @casparas123); SteelSeries Nova 3P confirmed on hardware ([#175](https://github.com/HeyOkay/HaloBattery/pull/175) @casparas123).
- **Controllers**: NVIDIA SHIELD Controller 2017 ([#250](https://github.com/HeyOkay/HaloBattery/pull/250) @pierreski; a charger state the
  device does not report is shown as unknown and never triggers alerts); FlyDigi Vader 5 Pro
  ([#216](https://github.com/HeyOkay/HaloBattery/pull/216) @casparas123).

App and fixes:
- **Six interface languages** (English, Spanish, French, Japanese, Simplified and Traditional
  Chinese): picked from the Windows language at first start, switchable in Preferences,
  technical output stays English. Catalogs live in `halo/i18n.py` and `halo/locales/`
  (upstream #188 Teeti, #249 AdrianH23, #345 Kosmos, with miguotw's Asian translations;
  per-device alert wording #187 casparas123).
- Windows end-session consent ([#338](https://github.com/HeyOkay/HaloBattery/pull/338) @realCmdData); idle charging animation stops waking the
  app ([#314](https://github.com/HeyOkay/HaloBattery/pull/314) @ahmedkhursheed23); history is saved when the level did not change
  ([#311](https://github.com/HeyOkay/HaloBattery/pull/311) @ahmedkhursheed23); no "use left" estimate that is not positive
  ([#223](https://github.com/HeyOkay/HaloBattery/pull/223) @kevin9327); MCHOSE G7 smoothing ([#306](https://github.com/HeyOkay/HaloBattery/pull/306) @joeabouserhal); PlayStation and Steam
  Controller polling fixes ([#312](https://github.com/HeyOkay/HaloBattery/pull/312) @ahmedkhursheed23, [#313](https://github.com/HeyOkay/HaloBattery/pull/313) @ahmedkhursheed23);
  Logitech devices are keyed by unit id alone so a cable shares the receiver's icon
  ([#253](https://github.com/HeyOkay/HaloBattery/pull/253) @Willshaper); Corsair Void v2 frames written as Windows passes them, and `--probe`
  output goes to `HaloBattery-probe.txt` when no console exists ([#176](https://github.com/HeyOkay/HaloBattery/pull/176) @casparas123).

### Changed (fork)
- **Updates come from this fork** (`ahmedkhursheed23/HaloBattery`). An update offer cached by a
  build that checked another repository is dropped at start-up and the cache is tagged with the
  repository (`update_repo`), so upstream versions are not offered again.
- Build: `pyserial>=3.5` in `requirements.txt` and `--hidden-import serial` /
  `serial.tools.list_ports` in the PyInstaller commands.

### Changed
- **A tidier repository and a shorter README**: the app's modules moved into the `halo/`
  package (`halo_battery.pyw` stays the entry point), the .bat helpers into `scripts/`
  and CONTRIBUTING.md into `.github/`. The README now fits on one screen; the full list of
  features and settings is in `docs/features.md` and the credits in `docs/credits.md`.

### Fixed
- **Start-up with portable mode no longer hangs in a folder it cannot write to**: the
  check whether the app folder is writable used `tempfile`, which on Windows retries
  forever when the folder's permissions deny creating files (Program Files). It is now one
  exclusive open, like the update check fixed in the 1.15.0 rebuild.
- **Devices show up on their own after a boot with Windows Fast Startup** (#214): when the
  first poll finds nothing, the app polls again every 10 s for the first 90 s instead of
  waiting the whole poll interval, so receivers that wake up late appear without
  **Refresh now**.
- **Xbox One S controller (first revision, 045e:02e0) over Bluetooth shows a level**
  (#236): Windows reports no Bluetooth battery for it, and the icon said only
  "connected". The controller's own coarse level (empty / low / medium / full) is shown
  instead; when Windows does report a Bluetooth level, that one is still used.
- **A Logitech mouse or headset on the charger no longer shows a false 100%** (#271): mice
  and headsets that report only the battery voltage read about 4.2 V while charging, which
  the app turned into 100%. While charging, the app now shows the level seen before the
  cable was connected ("charging, about 94% before it was plugged in"), or "level not
  reported while charging" if it never saw one; a charge-complete report still shows 100%.
- **VXE R1 Pro is no longer called "R1 Pro Max"** (#334): the R1 Pro and the R1 Pro Max
  share one 2.4 GHz dongle (`3554:F58A`) and the app cannot tell them apart, so the
  dongle's device is now named "VXE R1 Pro / R1 Pro Max (2.4 GHz)".
- **Razer Barracuda X 2.4 (`1532:0550`) is read with the headset protocol** (#332, #264):
  the receiver was found but its mouse-style battery request got no reply. Like the
  BlackShark headsets, a Barracuda receiver now also gets the headset ("PA") battery
  request when the first one fails. Not yet confirmed on a Barracuda X; a diagnostics
  report from one would settle it.

## [1.15.0] - 2026-10-12

Updates install from the app: **Update to vX.Y.Z** downloads the new version, checks it,
replaces the program files and restarts, and the first start after an update shows what
is new. Coming from 1.14.0 or older, download this one by hand; later versions install
from the app. **Check for updates now** and **Keep disconnected devices until restart** in
Preferences, and a 5% low battery alert. New devices: Steam Controller (2025), NZXT Lift
Elite, MCHOSE A5 Pro Max, HyperX Cloud II Core Wireless, Pulsar X2 CrazyLight Mini,
Corsair Virtuoso RGB Wireless SE / XT, Razer BlackShark V2 Pro (2020), SteelSeries Arctis
GameBuds X and older Logitech HID++ 1.0 keyboards and mice. Fixes for the Corsair Dark
Core RGB Pro SE, sleeping Pulsar / ATK / VXE mice, the 8BitDo Pro 3 over Bluetooth and a
switched-off WLmouse receiver.

### Added
- **Update from the app**: the **Update to vX.Y.Z** menu item (it used to open the release
  page) now downloads the new version, checks it against the size and SHA-256 that GitHub
  lists for the release zip, closes the app, replaces the program files and starts the new
  version. Settings, the log, the battery history and `portable.txt` are not touched; if
  anything goes wrong the old files are put back and the old version starts again. When
  the app is run from source or sits in a folder it cannot write to, the item opens the
  release page as before.
- **What's new** window: the first start after an update shows the new version's release
  notes in short, in a small window in the style of the tray menu (blurred background,
  light or dark like Windows), with a link to the full notes.
- **Preferences > Check for updates now**: checks at once, also when the daily check is
  off, and always answers with a notification (a newer version, the latest one already,
  or why it could not check).
- Preferences > "Keep disconnected devices until restart" (off by default): the icon of a controller, headset or Bluetooth device that disconnects stays in the tray, greyed, with its last level, until the device comes back or the app restarts (#151).
- SteelSeries Arctis GameBuds X (`1038:2317`): the existing GameBuds exchange.
  Confirmed on hardware by @DCVolo - the level matches SteelSeries GG (#146).
- A 5% level for the low battery alert, in Preferences and in the per-device
  **Low battery alert at** menu (@NuRoZ123).
- MCHOSE A5 Pro Max (2023:f013 1K receiver, 2023:f015 4K receiver, 2023:f019 wired):
  a third MCHOSE exchange on a third vendor id - 64-byte feature reports, battery on
  page 0 command 0x83 - from the community web driver for this model
  ([#149](https://github.com/HeyOkay/HaloBattery/issues/149)); only its own 0xFFFF
  collection is written to - the 0xFFA0 sibling is left alone even when the mouse is
  silent (review by @ahmedkhursheed23). Confirmed by the
  reporter's run on his 1K receiver: the level and the charging state, matching the
  MCHOSE software.
- Logitech: devices with no HID++ 2.0 feature table (the older HID++ 1.0 generation - for example the M710 keyboard of the MK710 wireless desktop in [#159](https://github.com/HeyOkay/HaloBattery/issues/159)) are read through the old battery registers (`0x0D`/`0x07`), mirrored from Solaar. Confirmed on hardware in the reporter's test-build run. On review (@ahmedkhursheed23) a HID++ 2.0 error answer to a register read is recognised too - a 2.0 device without a battery feature no longer costs a timeout per register on such a poll.
- HyperX Cloud II Core Wireless (03f0:0995 its dongle, 03f0:0795 its second mode): the
  same `66 89` battery / `66 8a` charging exchange as the Cloud III Wireless, decoded
  from the reporter's NGENUITY capture in [#155](https://github.com/HeyOkay/HaloBattery/issues/155).
  Confirmed on hardware in the reporter's run, which also showed both connection ids
  answering at once while charging - they now share one icon, with the charging reading
  winning when both answer.
- Pulsar X2 CrazyLight Mini (`3710:5406` on its dongle, `3710:3414` on the cable): the same 17-byte command-0x04 power exchange as the other Pulsar/ATK mice, mirrored from the frames the reporter of [#164](https://github.com/HeyOkay/HaloBattery/issues/164) tested on their own hardware on both transports. Confirmed on hardware - their run of the branch read both transports.
- NZXT Lift Elite Wireless (`1e71:2101`, the "NZXT Lift Elite Dongle"): the battery is read with the same telemetry request NZXT CAM uses, decoded from USBPcap captures of CAM (field map and the `ffca:0001` collection in `docs/protocols.md`). Charging follows the cable. The same mouse on its USB cable (`1e71:2129`) is read too. Confirmed on hardware by @MrBeat93 ([#148](https://github.com/HeyOkay/HaloBattery/issues/148)): both connections read (2.4 GHz and USB cable), the level tracks CAM (one step above CAM's smoothed panel), and the charging flag follows the cable. While CAM is open the dongle does not answer and the last value stays on a greyed icon. On
  review (@ahmedkhursheed23) the mouse's two ids became one icon (keyed on the receiver's
  id), and a silent id can no longer add a greyed twin while the other one answers.
- Corsair Virtuoso RGB Wireless SE over its Slipstream Multi-Device receiver (1B1C:0A40):
  the same routed exchange as the Dark Core with the receiver's measured differences - the
  frame carries a leading 0x02 (`02 09 02 0f`), Windows takes it only bare (every
  report-id-prefixed form is refused with 0x57), the full session runs first (firmware
  query, receiver heartbeat, headset heartbeat), and the headset reports the charge state
  on property 0x10 (1 charging, 2 on battery). Measured end to end with @jeffpeng3's
  on-hardware runs, and confirmed in the app on his unit - 97 % over the receiver and
  the charging state both read correctly ([#204](https://github.com/HeyOkay/HaloBattery/issues/204)).
- The rest of the Corsair Virtuoso family, on the same routed exchange: the SE's own
  receiver `1B1C:0A3E` and cable `1B1C:0A3D`, the XT's receiver `1B1C:0A64` and cable
  `1B1C:0A62` (HeadsetControl's reworked XT/SE device,
  [#570](https://github.com/Sapd/HeadsetControl/pull/570) - the wired ids try target
  `0x08` first and the receivers `0x09`, each with the other as the fallback, and reads
  need neither a session nor software mode). A product's receiver and cable ids share
  one icon, and a reading that reports charging wins the merge. The four ids are
  HeadsetControl's, run on its author's hardware; **unverified in the app** until an
  XT/SE owner runs a build.
- Steam Controller (2025) over its puck (#58): the battery is read from the controller's
  own input reports - the charge state and level in report 0x43, a connect and disconnect
  in reports 0x79 / 0x46 - listen-only, nothing is sent to the controller, so its lizard
  mode and rumble stay as the user's games set them. On review (@ahmedkhursheed23) the
  greyed value no longer expires on a timer while the puck is there (a removed icon comes
  back at a new tray position, #87), the collection under each slot interface is picked
  by usage with a logged fallback when 0xFF00:0001 is not present, and the diagnostics
  list the puck's collections when nothing matches. The puck sends its battery report
  about every 2.5 s while the controller is awake (~0.4 Hz, measured by
  [CouchTurtle/sc2-research](https://github.com/CouchTurtle/sc2-research) and
  [eva-val/steambattery](https://github.com/eva-val/steambattery)); the first tester
  run in #58 showed the original 0.4 s listen window missing it, so a slot with a
  live controller is listened to for up to 5 s per poll - twice the cadence - with a
  disconnect ending the read early. Unit tests. Confirmed on hardware (@Kosminaut13, #58): 95 % while awake and 100 % charging in the app, and an asleep slot keeping its last value greyed.
- Razer BlackShark V2 Pro (2020, receiver 1532:0528): device-reported battery level
  and charging state through its 64-byte feature report 0xFF. Reads the receiver's
  vendor collection without probing the generic mouse or 2023 PA protocols.
  Recognizes on-battery (0x01), charging (0x09) and charge-complete (0x06) states.
  Unknown power states keep fresh readings visible with charging marked unknown.
  Stale replies are rejected and the charging cable (1532:052E) gets no second icon.
  The reported battery level is imprecise: observed discharge readings were
  100 -> 80 -> 50 -> 30 -> 10, with no intermediate values.
  During active charging the unreliable percentage is hidden while the charging
  indicator remains visible; connecting the charger caused an immediate jump
  from 10 to 80. On battery and after charge completion, the reported level is
  displayed unchanged. Invalid levels are shown as unknown.

### Fixed
- Corsair Dark Core RGB Pro SE: read the battery the way the dongle actually answers (#56). The
  1.13.0 build asked with ckb-next's "nxp" packet, which this dongle never answers; it speaks the
  newer routed exchange (ckb-next's "bragi", OpenLinkHub's "slipstream") and returns the level in
  tenths of a percent behind the mouse's route byte. A frame that is not exactly an answer - the
  receiver's device records and notices - is no longer read as a level; that parsing was the 0 %
  flash. The request and the answer were captured on the reporter's dongle; the reading is
  confirmed on hardware: KKiruano ran the test build against his mouse and it showed
  the same value as SignalRGB ([#56](https://github.com/HeyOkay/HaloBattery/issues/56)).
- A sleeping Pulsar / ATK / VXE mouse keeps its place in the tray (the last reading,
  greyed out) instead of leaving it, and it is re-read as soon as the PC is used again -
  on the first input after a pause, and also while input keeps coming, which is what
  touchpad use looks like (#87). Reported with hardware measurements by @huyxs2005,
  and confirmed on his mouse after the second test build. A later screen-off report
  showed the greyed reading still expired after five minutes, and the re-created icon
  came back at a new tray position - the reading now stays for as long as the mouse's
  receiver is plugged in, however long the mouse sleeps, and the reporter confirmed it
  on both a manual and an automatic screen-off. On review (@ahmedkhursheed23)
  the input wake was narrowed to readings whose provider marks them wake-on-input: a
  greyed icon for a device that is simply off no longer re-polls the whole app on
  every keystroke, and the input class is defined once instead of on every tick.
- 8BitDo Pro 3 in D-input mode: the level is now shown at all times, over Bluetooth too.
  Its only input report is 0x04 on both transports and always carries the level, but the
  app waited for report 0x01 over Bluetooth and discarded every report, so the icon kept
  saying "level shown only while Steam or a game uses the controller". Confirmed on a
  real Pro 3 over Bluetooth, with Steam closed.
- WLmouse receiver with the mouse switched off: the walk of every vendor collection
  plus the two-second listen ran on every poll forever, even after the greyed icon
  was gone. It now runs every fifth poll once nothing is shown - and at once when
  the receiver's device set changes, such as the charging cable appearing (#62
  item 5, reported by @ahmedkhursheed23).

## [1.14.0] - 2026-10-05

Portable mode: with a `portable.txt` next to the app, settings and the log stay in its
folder. An optional sound with the low battery alert for full-screen games. New devices:
Razer DeathStalker V2 Pro / TKL and BlackWidow HyperSpeed keyboards, HyperX Cloud III S
Wireless, Logitech G PRO X 2 LIGHTSPEED headset, G-Wolves HSK Pro ACE and the other
G-Wolves models with their own receiver, and SteelSeries Arctis Nova Elite. Fixes for
Bluetooth polling, JBL Quantum 910 polls, "Hide this device" during a poll and CPU use
while charging. The README is shorter; the device list moved to `docs/devices.md`.

### Added
- **Portable mode**: put an empty `portable.txt` next to `HaloBattery.exe` and the
  settings, log, battery history, status file and diagnostics report are kept in the app's
  folder instead of `%APPDATA%\HaloBattery`. If that folder cannot be written, the app
  falls back to `%APPDATA%` and says so in the log. The diagnostics report shows the data
  folder in use.
- **Preferences > Sound with the low battery alert** (off by default), for full-screen
  games where the notification is not seen (#66). The low battery alert then also plays
  Windows' own "Battery Low" sound ("Battery Critical" at 5% or less), and plays it again
  every 5 minutes while the device stays low, awake and off the charger.
- SteelSeries Arctis Nova Elite (`1038:2244`, #138): battery level and charging of the
  headset through its base station, without SteelSeries GG. The app sends the read-only
  status request `01 b0` to interface 3 and reads the station's direct `01 b0` reply
  (headset level in byte 6, power state in byte 14, charging in byte 15), or the
  `07 b7` / `07 b5` frames. A headset reported as off shows no level; the spare battery in
  the station is not shown. The request comes from elegos/Linux-Arctis-Manager (a USB
  capture of SteelSeries GG on Windows), the reply layout from loteran/Arctis-Sound-Manager
  (SteelSeries GG's own description of the station). **Level and charging verified on
  hardware** in #138: the level matches SteelSeries GG and the charging animation works.
  A switched-off headset shows 0 %, as SteelSeries GG does in its tray (the off state does
  not arrive as power code `01` on this station).
- G-Wolves HSK Pro ACE on its receiver (33E4:5803, #105), and the other 21 G-Wolves models
  with a receiver of their own, from the model list of G-Wolves' web driver (mouse.xyz). The
  older models use the web driver's other battery request (getOldBattery). **Unverified** on
  hardware.
- Logitech G PRO X 2 LIGHTSPEED headset on its receiver (046D:0AF7, #103), over Logitech's
  Centurion transport as Solaar and HeadsetControl read it: battery and charging, read-only
  requests. Confirmed on a real headset (#103).
- HyperX Cloud III S Wireless on its dongle (03F0:02CC and 03F0:06BE, #106, #156), with the protocol of
  HyperHeadset's `cloud_iii_s_wireless`, sent as output reports the way NGENUITY sends them: battery and charging, read-only requests. **Verified on hardware** in #106 (02CC): 89 %, the same level as
  NGENUITY, and in #156 (06BE), the level and the charging state.
- Razer DeathStalker V2 Pro and V2 Pro TKL, BlackWidow V3 Mini HyperSpeed, BlackWidow V4 Mini
  HyperSpeed and BlackWidow V4 Tenkeyless HyperSpeed keyboards, on the HyperSpeed receiver or
  the cable (#106). The transaction ids (0x9F wireless, 0x1F wired) and the USB interface that
  takes the commands (2 or 3) come from OpenRazer's keyboard driver. The icon shows the
  keyboard pictogram. The DeathStalker V2 Pro TKL is confirmed on hardware (#106); the others are not tested yet.

### Fixed
- **Hide this device** clicked while the app was reading the devices could bring the
  icon of the hidden device back, or stop that reading halfway so the "no devices" icon
  did not show. Hiding and the device update now wait for each other.
- Less CPU while a device charges: each new battery level drew the charging animation
  twice, once for a light and once for a dark taskbar. Only the colour in use is drawn
  now; the other one is drawn once, the first time the taskbar or the MyDockFinder bar
  changes colour.
- The **Poll interval** was not kept while Bluetooth was on: each Bluetooth update (once a
  minute, and several times after a device connects) also polled every mouse, keyboard
  and headset, so a 5-minute interval became about one minute. A Bluetooth update now
  only refreshes the Bluetooth icons; the other devices are polled at the chosen interval.
- JBL Quantum 910: while its receiver was plugged in, every poll waited up to 10 seconds for
  the headset to speak and held back the icons of all other devices. The app now listens
  to the receiver all the time in the background, so polls do not wait, and a level the
  headset sends between polls is no longer missed.

## [1.13.0] - 2026-09-29

A new Windows 11 style tray menu and a batch of tray features: turn device types off,
an alert level per device, estimated time left, the percentage in the icon, quiet while
gaming and a status file for other apps. PS4 / PS5 controllers over Bluetooth no longer
break DirectInput games (#96), and 8BitDo controllers in D-input mode are read the same
listen-only way. New devices: Corsair Dark Core RGB Pro SE, Razer BlackWidow V3 Pro,
Hitscan Hyperlight, HyperX Cloud Alpha 2 and Angry Miao AM Infinity 8K, plus many fixes
from contributors' reviews. Notifications are now titled "HaloBattery".

### Added
- 8BitDo Pro 2, Pro 3, SN30 Pro and SF30 Pro in D-input mode (#101). The level is read
  from the controller's enhanced report while Steam or a game has switched it on; the app
  never switches it itself, because that mode hides the controller from DirectInput games
  until it is turned off. Otherwise the icon shows the controller without a level. In
  XInput mode these controllers already worked. Unverified on hardware here.
- LAMZU Maya X: confirmed on a real mouse on its 8K dongle with 1.12.0, so it is no longer
  marked unverified.
- **Device types** in Preferences: turn off any brand or device family (Razer, Logitech,
  PlayStation controllers, ...). A type that is off is not polled and its devices are not
  opened; its icons go away at once.
- **Low battery alert at** in the menu of a device: an alert level for that device only,
  or Default to follow Preferences. The red ring of the icon follows it too.
- **Estimated time left** in the tooltip ("about 5 h of use left"), from a least-squares
  fit of the level against the time the device was awake and on battery since its last
  charge. Time asleep, switched off or with the PC suspended does not count. No estimate
  until 30 minutes of use and a 3% drop; kept in `%APPDATA%\HaloBattery\history.json`
  so it survives a restart. Can be turned off in Preferences.
- **Percentage in the icon** in Preferences: the level as a number in the ring instead of
  the pictogram, sized to stay inside the ring ("100" included) and amber or red like the
  arc when the battery is low. Devices that only report rough steps keep their pictogram.
- **Quiet while gaming** in Preferences (on by default): while a full-screen app is in
  front (`SHQueryUserNotificationState`), notifications are held and shown when it
  closes, one per device and kind, and the poll interval becomes 5 minutes so the app
  talks to the devices less during a game (#76). A plug-in still polls at once.
- **Status file for other apps** in Preferences (off by default):
  `%APPDATA%\HaloBattery\status.json`, rewritten after every poll (atomically), with each
  device's name, level, charging, online, kind, alert level, seconds of use left and
  tooltip text, for Rainmeter, Stream Deck or scripts.
- Audeze Maxwell: a **stuck dongle** is recognised. An Xbox dongle (`3329:4B18`) that said a
  headset was linked, in PC mode with the headset on and playing audio, answered every
  packet with an empty echo of the request (`07 00 80 00 ...`), so no battery ever arrived
  and there was no icon; unplugging the dongle and plugging it back in fixed it at once.
  After two such polls in a row the headset now gets a greyed icon that says to replug the
  dongle, and the diagnostics say what was seen. This may be HeadsetControl #460.
- Corsair Dark Core RGB Pro SE: the battery over its 2.4 GHz dongle (1B1C:1B7F),
  through the Dark Core / Ironclaw "nxp" protocol from ckb-next. Its five-step
  level is shown as a gauge ("about 50%") and no charging state is reported.
  **Unverified** here: no Corsair mouse was on hand, so the collection and the
  offsets are the reference's until the reporter of #56 confirms.
- Razer BlackWidow V3 Pro: the battery over its 2.4 GHz receiver (1532:025C), through
  the same class 0x07 commands the mice use (OpenRazer's RazerBlackWidowV3ProWireless
  class lists them). The wired id 1532:025A has no battery and is left out.
  **Unverified** here: no Razer keyboard was on hand, so the level arrives as the
  reference describes it until the reporter of #56 confirms.
- HyperX Cloud Alpha 2 (station 03F0:08BE): the battery percentage and the charging
  state over the station's vendor collection. Decoded from the two USBPcap captures
  attached to issue #26 at 51 % and 67 % and matched to NGENUITY's own display;
  confirmed on real hardware by the reporter.
- AM Infinity 8K (Angry Miao) on its 2.4 GHz receiver (3151:5007), the same id
  as the AJAZZ AJ159 APEX (2.4G 8K): the AJAZZ Control Center project's
  AJ-series exchange over the receiver's ffff:0002 control collection - a
  zero-payload 0xF7 status poll brings the 2.4G telemetry up, then the charge
  reads from status report 0x05. No charging state is reported. **Unverified**
  here: the exchange is confirmed on the reference project's own unit, so the
  layout stands until the reporter of #72 confirms it on the AM Infinity.
- **Hitscan Hyperlight** over its receiver (3770:0200) and on the cable (3770:0100):
  the same 17-byte frame the Pulsar / ATK / VXE mice use, from @sopparus's captures, notes and
  Linux reader ([sopparus/hitscan-battery](https://github.com/sopparus/hitscan-battery)).
  Unverified: no Hyperlight was on hand, so [#105](https://github.com/HeyOkay/HaloBattery/issues/105)
  will confirm.

### Changed
- New tray menu in the Windows 11 style: Segoe UI Variable text, Fluent icons, an acrylic
  (blurred, translucent) background, rounded corners on Windows 11 and the light or dark
  app theme. It fades in, opens next to the taskbar centred on the click (like the menus
  of the Windows 11 taskbar) and opens submenus on hover; Esc or a
  click elsewhere closes it, and it works from the keyboard. Set `"fluent_menu": false`
  in the settings file to get the classic Windows menu back.
- **Poll interval** and **Low battery alert** are now − / + counters in Preferences; the
  menu stays open while you change them, and the mouse wheel works on them too.
- The top of the tray menu shows the device's name on one line and its level,
  charging state and time left on the line below. A long name or state wraps onto
  more lines instead of making the whole menu wider. A small pencil at the right of the
  name renames the device; it replaces the Rename item (the classic menu keeps it).

### Fixed
- Notifications were titled "Python" instead of the app's name: the app now sets its
  own app id and registers the name "HaloBattery" (and its icon) for the notification
  header, per user, no admin rights.
- The menu text was small and blurry on displays scaled above 100 %: the app is now DPI
  aware, so the menu and the tray icons are drawn at the display's real resolution.
- PS4 / PS5 controllers over Bluetooth stopped working in some games (DirectInput, for
  example Rocket League from the Epic launcher) until they were turned off and on (#96).
  To read the battery, the app switched the controller to its full report, and that
  mode stays on. Over Bluetooth the app now only listens: the level shows while Steam or
  a game has already switched the controller, and the icon shows no level otherwise.
  **Preferences > PlayStation full mode (Bluetooth)** brings the old behaviour back for
  those who do not play such games. USB is unchanged.
- Audeze Maxwell: no more "Low battery, 0% left" when the headset is switched on. Right
  after power-on it reports 0% for a moment (measured on an Xbox dongle: 0%, then the real
  80% a poll later). A 0% in the first 90 seconds is now shown as "battery level not
  reported yet", and the app re-checks every 3 seconds until the real level arrives
  instead of waiting a full poll interval. After 90 seconds 0% is believed.
- A Razer mouse could show "no link (off or asleep)" while in use, when Synapse or other
  RGB software was sending lighting frames to it (#108). Every reply the app read was an
  answer to the other app, and the app took that as a success without a level. It now
  asks again up to three times, keeps the last level greyed out, and the diagnostics say
  that another app is using the device.
- An Xbox controller over Bluetooth could show a wrong "10%" when **Windows Bluetooth
  devices** was off (#97, #108). Windows.Gaming.Input reports 100 of 1000 for it, and the
  app did not always see that the controller is on Bluetooth. The product ids that Xbox
  controllers use only over Bluetooth (from SDL) now say so, and the icon asks you to turn
  on **Windows Bluetooth devices** for the real level.
- An 8BitDo Ultimate controller on its dock's 2.4 GHz dongle showed "on cable, charging"
  while it was off the dock and off the cable (#110). The dongle tells XInput that the
  controller is wired, but Windows.Gaming.Input says that its battery is discharging. The
  app now believes the second: no "charging", and the icon shows no level, because the
  dongle does not report a real one (it always says 100%).
- **A device list that hidapi returned incomplete is no longer cached for the rest of the
  session.** `hidlist.enumerate()` caches its result against the set of HID paths, and only
  re-reads when that set changes - but hidapi *opens* every device it lists, so a collection it
  could not open at that moment is simply missing from the result, with the path set unchanged.
  The short list was then served from the cache indefinitely: measured on this machine, 9 of 10
  present collections came back for 5 calls in a row with a single hidapi call, and only an
  unplug cleared it. A result with fewer entries than the vendor has present interfaces is now
  re-read, at most once every `SHORT_RETRY` (30 s) so that a permanently unopenable collection
  cannot turn every call into a full enumeration. Reported by @ahmedkhursheed23 in
  [#62](https://github.com/HeyOkay/HaloBattery/issues/62).
- **The Bluetooth watcher now notices a stalled PowerShell instead of pretending to be
  healthy.** Its output was read with `for line in proc.stdout`, which parks forever on a child
  that has wedged inside a WinRT call: no snapshot arrives, `failed` stays False, `running()`
  keeps answering True, and the app never falls back to its once-a-minute polling. The child is
  read through a queue with a watchdog now (the script's slowest cadence is a snapshot every
  60 s, so 180 s of silence is a fault); it is killed and restarted, and two stalls in a row make
  the watcher give up so the fallback happens. Reported by @ahmedkhursheed23 in
  [#62](https://github.com/HeyOkay/HaloBattery/issues/62).
- **A "PA" headset (BlackShark V2 Pro 2023, Barracuda) that is switched off costs one probe per
  poll instead of one per collection.** `_poll_pa` remembered the collection that answered, but
  only on a success, so a headset that had been off since the app started had nothing remembered
  and every poll walked all of its vendor collections (~0.7 s each).
  The obvious fix - remember whichever collection reports "no reading" - would pin a *wrong*
  collection, because `read_battery`'s `offline` covers two different situations: the interface
  opened but never accepted a single command (which is exactly what a wrong collection looks
  like), and the interface accepted a command while the headset did not answer (the right
  collection, headset off). `read_battery` now says which of the two it is, and only the second
  is remembered. A switched-off headset still shows "no link" rather than losing its icon, and a
  headset switched on afterwards is still found. Reported by @ahmedkhursheed23 in
  [#62](https://github.com/HeyOkay/HaloBattery/issues/62).
- HyperX Cloud III Wireless: a dongle that takes the battery request only as a feature
  report ("Incorrect function" on a normal write) showed no level. The app now notices
  the refused write and sends the request as a feature report, as intended.
- Razer Barracuda Pro: while the headset was off, each poll waited about 4 seconds longer
  than needed and held back the icons of all other devices. The app now stops asking as
  soon as the headset does not answer, and it retries when the receiver refuses a command.
- Two PS4 / PS5 controllers of the same model on USB showed only one icon, with the
  level of one of them. Each controller now has its own icon. A single controller on
  USB keeps its icon, name and hidden setting.
- A Razer mouse plugged in by cable while its receiver stayed in showed two icons: the
  cable (charging) and a greyed copy from the receiver for 5 minutes. The greyed copy
  now goes away while the same model answers on the cable.
- A device used over Bluetooth lost its battery level when its USB receiver was also
  plugged in (for example a Razer Barracuda Pro, or a mouse switched to its Bluetooth
  channel): the Bluetooth reading was hidden as a duplicate and only the grey "no link"
  icon of the receiver was left. The Bluetooth reading is now hidden only while the
  receiver actually reads the device.
- Tray menu: the item under the mouse was not highlighted. Opening the menu brings it to
  the front, and its acrylic background then hid the highlight window behind it. The
  highlight is now put in front of the menu each time it is shown.
- The tray menu or one of its submenus could open behind the taskbar when the work area
  includes the taskbar: with an auto-hide taskbar, or over a full screen game after the
  Windows key brings the taskbar up. The menus now leave the taskbar's rectangle out.

## [1.12.0] - 2026-09-28

A big device release: support for many more mice, keyboards and headsets - ASUS, G-Wolves,
LAMZU, Lofree, Keychron, Pulsar/ATK/VXE, Nintendo Switch controllers, Logitech headsets,
more SteelSeries Arctis and Aerox models, HyperX Cloud III, Astro A50 Gen 5 and Corsair
headsets, among others. Devices can now be hidden or renamed, the app can tell you when
a device is fully charged, and each device can get the pictogram you pick. Tray icons keep
their place between starts, the extra "No devices found" icon is gone, and settings and
autostart are more robust. Many of the new devices are marked **Unverified** below: if you
own one, please tell us whether the level matches.

### Added
- **Hide a device** (#23): "Hide this device" in the menu of a device icon removes the
  icon and stops the low battery alert for that device, for example a controller that
  always reports 100%. "Hidden devices" lists them; a click shows one again.
- **Rename a device**: "Rename…" opens a Windows input box. The name is used in the
  tooltip, the menu header and the low battery alert; "Reset name" goes back to the
  device's own name. The pictogram does not change.
- **Fully charged**: a notification when a charging device reaches 100%, once per charge
  (a 99/100% wobble on the charger does not repeat it). "Alert when fully charged" in
  Preferences turns it off.
- **Icon** in the menu of a device: pick its pictogram (Automatic, Mouse, Keyboard, Headset,
  Controller, Bluetooth), for example a controller over Bluetooth that got the Bluetooth
  pictogram. The choice is kept per device, like the name.
- Logitech headsets: G533, G535, G633, G635, G733, G933, G935, G PRO, G PRO X and
  G PRO X 2 (HID++ models). The app reads the battery voltage with feature 0x1F20 and
  shows the level, charging, and "headset off". The model list comes from
  HeadsetControl; the feature layout comes from Solaar. A G733 is read on hardware (#75);
  its percentage is an estimate from the voltage and can differ from G HUB's.
- HyperX Cloud III Wireless (`03F0:05B7`) over HID: battery and charging from the dongle's `0xFF13` vendor collection, next to the Cloud II support and alongside NGENUITY. **Unverified on hardware** - the packets, the reply ids and the level byte come from LennardKittner/HyperHeadset's implementation for this product id, which also documents the Windows-only fallback where a dongle accepts the packet only as a feature report; that fallback is implemented and the diagnostics say which path was taken. A level above 100 and the reference's all-zero state are both refused rather than shown as a reading
- Lofree Hyzen keyboards on their 2.4 GHz dongle (`388D:0025`, #82), with the battery query of Lofree's
  own web driver (command `1A` in its report 0x04 transaction). **Unverified** - no Lofree keyboard was on
  hand. `tests/test_lofree.py` uses the collections from the #82 report.
- Astro A50 Gen 5 support through its base station, without G HUB: exact level, and
  charging while the headset sits on the dock (the station reports that as byte 8).
  The protocol is HeadsetControl's, reverse-engineered from G HUB captures and
  verified on the same station (046D:0B1C); it is neither HID++ nor the A50 X's
  "Centurion" protocol, and the provider only matches that USB id.
  **Unverified** here: no A50 was on hand, so a level out of 0..100 is refused
  rather than shown.
- Corsair wireless headsets (Void v2 Wireless, Virtuoso Max Wireless, HS80 Max
  Wireless) through their receiver, without iCUE: exact level, from HeadsetControl's
  corsair_void_v2w protocol. A minimal handshake wakes a sleeping headset for the
  read, the same one HeadsetControl uses, which avoids the audible pop of switching
  the headset into software mode.
  **Unverified** here: no Corsair headset was on hand, and the receiver sometimes
  answers with something other than a level, so that is retried and then refused
  rather than shown. Charging is not reported - the reply carries no such flag, and
  HeadsetControl reports this family as not charging either.
- JBL Quantum 910 Wireless support through its dongle: the headset pushes report 0x08
  with the level in byte 1, the pattern plugato/JBL_Baterry_Monitor confirmed on this
  USB id (0ECB:2088, one vendor collection `ff13:0001`, interface 5 on a real unit). There is no request to send, and the headset can
  stay quiet for long stretches, so the last level heard is kept and shown greyed out.
  Confirmed on a real unit: the provider finds the receiver, matches its collection and shows the level,
  and a capture from that unit reads `08 5f 03 ...` - report 0x08 with byte 1 = `0x5f` = 95%, at the
  moment JBL's own app showed 95%. The report is an event: it arrives when the headset is plugged into
  its charger, and pressing buttons or the volume rocker does not produce it, so the listen window is ten
  seconds and the last level heard is kept. The receiver also pushes a power report 0x09 (byte 1 is 0x00
  when the headset is off and 0x01 when it is on, confirmed on a real unit) and a 0x02 frame; none of them
  is a level, and a headset last seen switched off explains itself in the diagnostics. The report has no charging flag, so none is shown.
- Keychron support over the Ultra-Link 8K receiver (3434:D028) and the cable (3434:D048,
  the M5), without Keychron's own software: the vendor protocol - a 64-byte feature
  report `b3 06` answered by a 64-byte input report `b4 06` whose byte 20 is the level -
  as implemented by csutcliff/keychron-battery-dkms for these two ids.
  **Unverified** here: no Keychron device was on hand, so a level above 100 is refused
  rather than shown. Charging is not reported - the reply carries no such flag.
- Pulsar, ATK and VXE wireless mice (Pulsar X2 V2 Mini, ATK VXE R1 SE+) over their dongle
  or cable, without vendor software: 17-byte frames carrying a checksum, command 0x04 for
  the power details, level in byte 6 and the on-cable flag in byte 7. Protocol from
  andrewrabert/python-pulsar-mouse-tool, which also backs the "HID: pulsar" driver in
  review for Linux. **Unverified** here: no such mouse was on hand, so a frame whose
  checksum does not match is refused rather than shown.
- Pulsar/ATK: the VXE R1 Pro Max 1 kHz dongle (`3554:F58A`) reported in #87. The
  provider never queried it, because the id was not in its table. The ATK/VXE control panel of
  the OpenMouse project (`@openmouse/protocol`, `drivers/atk`) lists it as the R1 Pro Max receiver and reads
  the battery with the same command `0x04` frame this provider already speaks, from the
  collection with usage page `0xFF02` and usage `0x0002` - which is now preferred, because
  the dongle has five other interface-1 collections and the first of them is not the one
  that answers. The level, the charging flag and the millivolts come out at the same
  offsets. A collection whose output report cannot carry the 17-byte frame is skipped, so a
  dongle whose control collection only takes a longer report still gets read instead of
  looking switched off (spotted by ahmedkhursheed23). The cable id (`3554:F58C`) is added
  from the reporter's second report, where the wired mouse lists the same eight collections
  and the same frame applies. Both transports are now confirmed on the reporter's hardware:
  the receiver read the mouse's level, and on the cable the level matched ATK's own panel
  (hub.atk.pro) with the charging flag following the cable in both directions. Reported by
  huyxs2005.
- Nintendo Switch Pro Controller and Joy-Con over Bluetooth (#63). Windows does not report
  their battery, so the app reads the battery byte from the controller's own input report,
  as SDL does: five levels (full, medium, low, critical, empty) and the charging bit. The
  controller mode is never changed: the app only listens, or sends one read-only subcommand
  (0x02, request device info). **Unverified** - no Switch controller was on hand.
  `tests/test_nintendo.py` covers every battery byte, the packet, both modes and the timeouts.
- ASUS ROG / TUF wireless mice on their receiver or cable (#81: ROG Gladius III Wireless
  AimPoint), with the battery command that G-Helper uses (`12 07` on the vendor collection of
  interface 0): Gladius III / III Aimpoint / Eva 2, Chakram / Chakram X, Keris Wireless /
  Aimpoint / EVA, Harpe Ace Aim Lab, Spatha X, Pugio II, Strix Impact II Wireless, TUF M4
  Wireless and TX / TUF Gaming Mini. **Unverified** - no ASUS mouse was on hand.
  `tests/test_asus.py` uses the interfaces from the #81 report.
- G-Wolves mice on the 8K receiver (`33E4:3854`) or the cable (#82: G-Wolves WARG 8K), with the
  WLmouse feature report exchange that G-Wolves' own web driver (mouse.xyz) uses for these
  mice. The request goes only to the collection with a 64-byte feature report. **Unverified** -
  no G-Wolves mouse was on hand. `tests/test_gwolves.py` uses the collections from the #82 report.
- LAMZU Maya X on its 8K dongle (`373E:001E`) or the cable (`373E:001C`), without Lamzu's own
  software. It is the same feature report exchange as the WLmouse and G-Wolves mice - one
  request, `00 00 02 02 00 83`, answered by `a1 00 02 02 00 83 <charging> <battery %>` - sent
  only to the vendor collection (usage page `0xFFFF`) of interface 2. Protocol from
  Sheroune/lamzu-battery-monitory (MIT) and its Linux port; the collections match a
  diagnostics report from a real Maya X 8K dongle. **Unverified** on hardware here.
- SteelSeries Aerox 3 Wireless (`1038:1838`) over HID: battery and charging on the receiver's vendor protocol, next to the existing Nova headsets and alongside SteelSeries GG. **Unverified on hardware** - the interface, the `0xD2` query and the level scale come from three sources that agree on this product id (alloyctl's reverse engineering of `1038:1838`, yurtemre7/steel-mouse, and the capture notes at gort818/aerox3-wireless), but no Aerox 3 Wireless was available here. A level byte of 0 is read as off or asleep rather than empty, and a reply without the `d2` echo is refused rather than shown as a level. The CS2 Dragon Lore edition (`1038:1878`) is included untested
- SteelSeries Aerox 9 Wireless (`1038:1858`, WOW Edition `1874`, #79) and Aerox 5 Wireless (`1038:1852`, `185C`, `1860`) in 2.4 GHz mode, on the same `00 d2` exchange as the Aerox 3 Wireless: rivalcfg builds the wireless profiles of all three mice the same way. The level is confirmed on an Aerox 9 Wireless by @AJD00m (#79): the reply `d2 04 ...` gives 15 %, the same as SteelSeries GG. Not tested yet: the charging bit, and the Aerox 5. `tests/test_steelseries_aerox.py` uses the interfaces and the reply from the #79 reports.
- SteelSeries Arctis Nova Pro Wireless (base stations `1038:12E0` and `1038:12E5` X),
  ported from HeadsetControl's `steelseries_arctis_nova_pro_wireless.hpp`: the same `b0`
  exchange as the other Nova headsets, asked for with report id `06` - on interface 4 as
  HeadsetControl asks, and interface 3 too. The request reaches only a vendor collection
  of those two product ids. The level is a nine-step code in byte 6 and the state in byte
  15 (`01` off / out of range, `02` cable charging, `08` on battery), so nine steps are
  shown as "about NN%", `01` gives no reading at all instead of 0 %, and any other state
  byte, a level code above 8 or a reply shorter than 16 bytes is refused rather than
  shown. Covered by the Nova Pro cases in `tests/test_steelseries.py`. The interface and the
  collection are confirmed by the diagnostics in
  [#41](https://github.com/HeyOkay/HaloBattery/issues/41) (`1038:12e5` exposes `ffc0:0001`
  on interface 4, with a second vendor collection `ff00:0001` on the same interface, so
  both are tried and the one that answers is remembered). **Unverified**: the reply
  layout - the nine steps and the state bytes - is HeadsetControl's, not yet seen here.
- SteelSeries: older and other Arctis headsets. Not tested on these headsets; the raw
  replies go to the diagnostics.
  - On the `b0` exchange (interface 3): Arctis Nova 7P, Nova 3P / 3X Wireless,
    Arctis 7+ (and the PS5 / Xbox / Destiny editions), Arctis GameBuds.
  - With their own requests: Arctis 1 Wireless / 7X / 7P (`06 12`), Arctis 7
    (`06 14` then `06 18`), Arctis Pro Wireless 2019 (`06 18`), Arctis 9 (`00 20`),
    Arctis Pro Wireless (`41 aa` then `40 aa`).
  - Model list and layouts from HeadsetControl; the echo checks and the Arctis 7
    connection query from the Linux driver `hid-steelseries-arctis.c`. A reply that
    does not answer the request is never read as a level. Only vendor collections get
    a request. The Arctis Pro GameDAC is left out, because it is a wired headset.
- Razer Barracuda Pro (2.4 GHz) support through its receiver (1532:053a), which does not
  answer the standard Razer request: the headset speaks the "PA" protocol, decoded from a
  USBPcap capture of Razer Synapse on a real unit. Battery command 0x21, charging 0x2A, and
  the `razer` provider hands this PID over instead of reporting "no reply" for it.
  Confirmed on hardware by @phl23 in
  [#10](https://github.com/HeyOkay/HaloBattery/issues/10): the level tracks (34% while the
  capture was taken, 27% when the branch was tested), the charging state follows the
  charger, and a switched-off headset reports "no link" instead of a stale value.
- Razer: the model table now has every wireless mouse whose battery OpenRazer reads, with
  OpenRazer's transaction id: for example the Pro Click V2 Vertical Edition (#58), Pro Click V2,
  Pro Click (Mini), Naga V2 Pro, Naga V2 HyperSpeed, Viper V3 HyperSpeed, Viper Mini SE,
  DeathAdder V3 HyperSpeed, Basilisk Mobile, Orochi V2, Atheris and the older Mamba / Lancehead
  mice. Before, a mouse without "wireless" or "HyperSpeed" in its name was skipped.
  `tests/test_razer.py` checks the table against a copy of OpenRazer's list.

### Changed
- **The keyboard pictogram is a single keycap with a K.** The old one, a whole keyboard with
  rows of keys cut out, turned into a grey bar at 16 px; one square key with a bold K reads
  at tray size on a light and a dark taskbar and does not look like the mouse.
- The settings are in a **Preferences** submenu: poll interval, low battery alert,
  Bluetooth, pictogram, charging animation, icon colour, start with Windows and the
  update check. The main menu keeps the items used often.
- Logitech receivers are also recognised by their product id (Solaar's list), not
  only by "receiver" in the product name.
- **Tray icons keep their place between starts** (#38). Windows remembers whether an icon
  sits on the taskbar or in the hidden-icons flyout by the program and the icon's id, but
  pystray gave every icon a new id on every start, so a device icon moved to the taskbar
  went back to the flyout after a restart. Each device icon now has an id of its own that
  stays the same (and so does the "no devices found" icon), so the device icon and the
  empty icon can be placed separately and should stay there.

### Fixed
- Tray: an extra "No devices found" icon could stay next to a device icon, for example
  after a mouse woke up from sleep (#95, #38). The "no devices" icon is now made once
  and only shown or hidden, and an icon is shown only after its window exists. pystray
  ignores a stop and loses a show that comes before that.
- **The charging animation no longer writes a temporary file for every frame** (#61).
  pystray saves each new image to a temporary `.ico` file and loads it back, so a charging
  device meant about ten file writes a second, which disks and antivirus programs notice.
  The icon handle of every frame is now kept, and the 30 frames of a cycle are loaded
  once.
- **"Start with Windows" is not pointed at a temporary folder** (#61). Opened straight
  from the ZIP (Explorer or WinRAR unpack it into `%TEMP%` and delete it later), the app
  wrote that path into the autostart entry, which then led nowhere after the next
  reboot. It now says to extract the ZIP first instead, and a copy running from a
  temporary folder never takes over an existing autostart entry.
- **A damaged settings file no longer breaks the app** (#61). The settings are written to
  a temporary file and swapped in, so a crash or a full disk while saving cannot leave
  half a file. A file that is not valid JSON is kept as `config.json.bad` and the
  defaults are used, and a single wrong value (a string as the poll interval, an interval
  of 0) falls back to its default instead of being used.
- Logitech: "slow charging" (status 4) now shows as charging.
- Logitech: an error reply is accepted only when it answers our own request. Before,
  an error reply to G HUB's request could make a mouse show as "off".
- Logitech: the receiver's error code now tells an empty slot (08) from a device
  that is switched off (09). When a slot becomes empty, the app forgets the old
  device name, so a new device in that slot shows its own name.
- Logitech: a device that reports no percentage (unified battery level 0) showed 0%
  and could trigger the low battery alert. It now shows the approximate level from
  the level flags ("about 50% (good)"), as Solaar does.
- Logitech: each request now uses a different software id. A late reply to an earlier
  request can no longer be taken as the reply to the current one.
- Logitech: a device name that could not be read (for example just after the mouse
  wakes up) is no longer kept until the app restarts. When the icon key of a slot
  changes, the old icon goes away at once instead of staying grey for 5 minutes.
- Arctis Nova 7: while the headset is off or still switching on, the dongle repeats
  the last battery level. The app showed that old level as live for a few seconds.
  The link byte (byte 1: 03 = connected, 02 = not connected) is now checked too.
  Verified on a real Nova 7 (22A1).
- SteelSeries: the Nova headsets are read only from their 0xFFC0 collection, not from
  whatever collection comes first on interface 3.
- Razer: PIDs 008F / 0090 are the Naga Pro, not the Naga V2 Pro (OpenRazer). The Naga V2 Pro
  (00A7 / 00A8) was missing and was skipped.
- Razer: the Basilisk X HyperSpeed (0083) is asked with transaction id 0xFF first, as in
  OpenRazer, not 0x1F.
- Razer: PID 0078 is the wired Razer Viper, which has no battery. It was in the table as a
  "Viper Ultimate" and got battery requests. The Viper Ultimate is 007A / 007B.
- **SteelSeries Rival 3 Wireless replies are read in either layout.** flozz/rivalcfg sends the same `aa 01` request and reads the reply with the same hidapi call, but takes a 3-byte reply with the level in byte 0 and charging in byte 2, while yurtemre7/steel-mouse reads an `aa` echo with the level in byte 1 and charging in byte 3. Nothing has been on hardware here, so both are accepted now instead of only the echo shape - a reply without the echo used to be skipped, which would have left the mouse showing nothing if rivalcfg is the correct one. The diagnostics print the raw reply and name the shape. The discrepancy was reported by @ahmedkhursheed23 in [#5](https://github.com/HeyOkay/HaloBattery/issues/5).
- **SteelSeries devices are found by usage page, not by interface number.** The configuration collection is `0xFFC0`, and the Rival 650 exposes it on interface 0 (rivalcfg's profile says endpoint 0, and rivalcfg issue #202 is about needing the usage page to find it dependably). Filtering on interface 3 skipped that mouse entirely. When the page appears more than once the collection on interface 3 wins, so the Nova headsets and the Rival 3 are read exactly as before. Pointed out by @ahmedkhursheed23 in [#5](https://github.com/HeyOkay/HaloBattery/issues/5).
- **Keyboards were drawn with a mouse pictogram.** Both providers report
  `kind="keyboard"` for the keyboards they support (Logitech HID++ over a receiver, and
  anything Bluetooth whose class says keyboard), but the badge list did not know the
  kind: a Logitech keyboard fell through to the mouse badge, and a Bluetooth one to the
  Bluetooth badge. There is a keyboard pictogram now, wide and low enough to read
  against the mouse at 16 px.
- **A short device name could hide an unrelated Bluetooth device.** The duplicate check
  accepted a match whenever the Bluetooth name was at least six characters and contained
  the HID name (or vice versa), without looking at the second name's length, so an HID
  device named "Razer" dropped a Bluetooth "Razer Barracuda Pro" and an HID "G Pro"
  dropped a "Logitech G Pro X Wireless". Both names now have to be at least six
  characters for a substring match; identical names still match as before.
- A wired Xbox-compatible controller could show **5%** while on the cable: `BatteryLevel`
  is documented as valid only for wireless devices, and a wired pad's byte is whatever the
  driver left in the field, so it is no longer read as a level (the last wireless reading
  is still kept, and a pad with none says full).
- With two Xbox-compatible controllers, one could take the *other* controller's level and
  name: `RawGameControllers` was indexed by slot number, but it is not the XInput slot list
  - it also holds controllers XInput cannot see (a DualSense, a wheel) whose order is not
  the slot order. Only the vendors this provider reads are considered now, and the reports
  are paired with the slots only when the two counts agree; otherwise the coarse XInput
  level is used instead of another controller's report.
- A controller connected over Bluetooth could appear twice - its XInput icon plus the
  Windows Bluetooth one - whenever Windows.Gaming.Input returned no report. The transport
  is now also derived from the HID device paths, which cannot mistake a 2.4 GHz receiver
  for a Bluetooth link because such a receiver also exposes a non-Bluetooth interface. A
  game controller of these vendors on a Bluetooth path counts on its own, so another device
  of the same vendor on USB - a Microsoft mouse or keyboard - no longer switches that
  detection off for Xbox pads.
- Windows.Gaming.Input is now asked only for controllers Windows can hand out as a
  **Gamepad**. `RawGameControllers` lists wheels, flight sticks and other controllers XInput
  cannot see as well, and they were being matched against the XInput slots they do not have.
- A controller that Windows.Gaming.Input cannot place on Bluetooth, because its device path
  carries no Bluetooth service guid, still showed a second icon: "Xbox controller: 10%" (the
  unusable remain=100 against full=1000) next to the correct "Xbox Wireless Controller: 77%"
  from Windows' own Bluetooth battery. A Bluetooth gamepad of the same device family now
  counts as the same device, compared exactly so the "Xbox controller 1"/"Xbox controller 2"
  names of two controllers cannot collapse into one icon. Reported by a reader on Reddit.
- **The MCHOSE G7 request goes only to the G7.** `0xA8A5` is a chip maker's vendor id
  ("YJX-CHIP") rather than a model, so other devices can sit behind it - and the G7's output
  report was written to the `0xFF01` collection of any of them. `G7_PID` was defined but never
  checked. Devices on that vendor id that are not the G7 are now left alone completely.
- **The Audeze sequence goes only to known Maxwells, and only to a vendor collection.** The 14
  packets were written to any device with vendor `0x3329` (`KNOWN` was only used to pick the
  display name), and on a device that has no `0xFF13` collection they went to *every* collection
  it exposes, including the consumer-control and telephony pages that answer nothing at all.
  Only the product ids in `KNOWN` are talked to now, and the sequence only ever goes to a vendor
  collection; a known Maxwell without one gets an icon and nothing is written to it.
- **The Audeze docstring no longer claims the sequence writes nothing.** It said the byte that
  marks a write (`0x00` or `0x82`) never appears in the sequence, but the seventh packet -
  `06 07 00 05 5A 03 00 07 1C` - has `0x00` there. That packet is HeadsetControl's own, byte for
  byte (`lib/devices/audeze_maxwell.hpp`, `UNIQUE_REQUESTS`), so either that byte is not a
  read/write marker or that packet is not a plain read: the claim was asserted rather than
  measured and is withdrawn. Reported by @ahmedkhursheed23 in
  [#62](https://github.com/HeyOkay/HaloBattery/issues/62).
- **Two Logitech receivers of the same kind** (any two Unifying receivers share
  `0xC52B`, and Lightspeed receivers share ids too) were merged into one group, so the
  second receiver's interface paths overwrote the first one's and the devices paired to
  the first receiver were never read. Receivers are now grouped by product id *and*
  device instance, which the HID path carries; two receivers of the same kind say which
  one they are in the diagnostics, and their devices get keys of their own. A single
  receiver keeps the plain keys, so existing icons do not move.
- **The receiver instance key stops short of the collection number.** One interface numbers
  its collections in the last part of that path segment (`Col01` ends in `&0000`, `Col02` in
  `&0001`), so keeping the whole segment split a single receiver into two groups: the group
  holding only the long-report collection was polled without the short-report one, the empty
  slots' error reports could therefore never be read, every slot burnt its full timeout and
  was then pinged with the short one ever after - about 11 s for the first poll and 3.3 s for
  each one after, on a receiver with a single paired mouse, with slots 2-6 wrongly reported
  as "no answer (asleep or off)". Reported by @ahmedkhursheed23 with hardware measurements,
  and reproduced here on a `046D:C539` receiver: 11.08 s -> 1.06 s and 3.33 s -> 0.34 s.
  The rest of the segment comes from the interface, so two receivers still differ.
- **The module compiles without an invalid-escape warning.** The `_instance` docstring shows
  a Windows device path and was not a raw string, so Python 3.12 warned about `\H`.
- The PlayStation provider waited out its full 1.5 s window on *every* collection a
  controller exposes, so a DualShock 4 or DualSense that answered on none of its audio,
  touch or sensor collections held the poll loop for up to 6 s and delayed every other
  device's update behind it (measured: 6.0 s with four silent collections, 4.5 s when
  the gamepad collection was listed third). The gamepad collection - the one that
  carries the battery - is now tried first, and one controller may cost the poll at most
  2.5 s in total, after which the remaining collections are skipped and the diagnostics
  say so.
- A controller that is connected but whose battery can never be read - another app such as
  DS4Windows or HidHide holding the device, so every attempt to open it fails - kept the app's
  fast re-check running indefinitely: that path shortens the poll interval for *every* provider
  to 3 s, not just this one, so it never got cheaper. The fast path is now given up 120 s after
  a reading first goes missing, with the reason in the diagnostics; the icon stays, the poll
  cost does not.
- **A DualShock 4 wireless adapter with no controller on it no longer shows a 0% icon.** The
  adapter (`054C:0BA0`) streams report `01` whether or not a controller is paired with it, and
  fills the battery field with zeros in that case - which was read as a real 0% reading, and at
  0% the app also raises its low-battery alert, for a controller that is not there. Bit 2 of
  `status[1]` is the adapter's "no controller connected" flag: the Linux driver calls it
  `DS4_STATUS1_DONGLE_STATE` and treats it as not connected (`hid-playstation.c`; `hid-sony.c`
  has no DualShock 4 or dongle code any more). The adapter is now left without a reading when
  that bit is set, and the diagnostics say so. Reported by @ahmedkhursheed23 in
  [#62](https://github.com/HeyOkay/HaloBattery/issues/62).
- The menu header of a device said "No devices found" instead of the device and its
  level. pystray builds the Windows menu once, before the first reading; the menu is
  now rebuilt when the device's text changes.
- `--probe` now always lists every HID device it can see. The list was only printed when
  the poll found nothing at all, so on a machine whose other devices answered, a device
  that no provider sees - the case the list exists for - never appeared (found while
  answering #21).

## [1.11.0] - 2026-09-27

### Added
- **Update check**: once a day the app asks GitHub for the latest release. When a newer
  one is out, a notification says so once, and the tray menu gets a "Download vX.Y.Z…"
  item that opens the release page. Nothing is downloaded or installed automatically,
  and "Check for updates" in the menu turns it off (#14).
- Sony DualShock 4 and DualSense / DualSense Edge over USB and Bluetooth, read straight
  from the controller's HID input report (the same source as the Linux drivers and
  DS4Windows): exact level and charging state. A controller on the cable and on
  Bluetooth at once keeps one icon. Thanks to @dendr203 (#7).
- HyperX Cloud II Wireless over HID (`03F0:0696`, `03F0:018B`): battery and charging, using the exchange HeadsetControl documents for these product ids. **Unverified** - no Cloud II Wireless was on hand, so a reply that does not echo the command is ignored and a level above 100 refused rather than shown
- SteelSeries Rival 3 Wireless (`1038:1830`) over HID: battery and charging on the mouse exchange, next to the existing Nova headsets and alongside SteelSeries GG. **Unverified** - the reply layout is the open question in [#5](https://github.com/HeyOkay/HaloBattery/issues/5), so a reply without the command echo is skipped and a level above 100 refused rather than shown
- Logitech support over HID++ 2.0, without G HUB (and alongside it). Every device
  paired to a Lightspeed or Unifying receiver gets its own icon, named as the device
  reports itself; the level comes from the unified battery, battery status or battery
  voltage feature, whichever the device has. The icon follows the device's unit id, so
  two identical mice get two icons and a mouse keeps its icon between the receiver and
  the cable. Tested on the G502 LIGHTSPEED (voltage, matches G HUB) and the G502 X PLUS
  (unified battery); other HID++ 2.0 mice and keyboards should work the same way.
  A dozing radio takes up to half a second to answer, so the first request waits up
  to 2 s; once a paired device stops answering (asleep or switched off) it is only
  pinged briefly until it answers again, and keeps its last level, greyed out, for
  5 minutes.
- SteelSeries Arctis Nova 7 support through its 2.4 GHz dongle, without SteelSeries GG
  (and alongside it): exact level and charging state. The other Arctis Nova 7 / 7X /
  7x variants and the Arctis Nova 5 / 5X are included from HeadsetControl's device
  list but not tested; new models with the same protocol are one line in
  `providers/steelseries.py`.
- Audeze Maxwell support, over the 2.4 GHz dongle (3329:4B19) and the USB-C cable
  (3329:4B1A), reading the vendor collection (usage page 0xFF13) with the sequence
  HeadsetControl uses: no Audeze HQ needed, and it works alongside it. The battery is
  attribute 0x0CD6, so the level is read as an attribute rather than hunted as an
  offset. Dongle and cable are one headset and share one icon, keyed on the serial
  number they report, so plugging in the cable does not make the icon disappear and
  come back. The Maxwell counts as a headset, so its icon gets the headset pictogram.
- Razer DeathAdder V4 Pro (1532:00BF) confirmed on hardware, listed in the README's
  table: transaction id 0x1F, command class 0x07, command 0x80 answers
  `02 1f 00 00 00 02 07 80 00 ab`, raw 0xAB = 171/255 = 67%, stable across polls and
  unchanged while Razer Synapse runs.
- MCHOSE M7 Ultra (5253:1020) over the 2.4 GHz receiver, on the vendor collection
  (usage page 0xFF01, whose sibling 0xFF0B never answers): feature report 0x11 (the shorter
  report, tried first) or 0x12 with command 0x06, every payload byte inverted, which returns
  `53 52 31 00 02 05 07 00 09 64 00 64` (vid, model, firmware, flags, level, charging).
  The request has to be repeated for every read, and the receiver only relays a real
  value while the mouse is awake - asleep it answers with zeros, so a silent mouse keeps
  its last level on a greyed icon, the same as an idle Razer mouse. On the cable the mouse
  answers on its own PID (5253:0031) with the charging byte set to 1 while the receiver
  goes quiet, and the two connections still share one icon.
- MCHOSE G7 (A8A5:2255, chip 'YJX-CHIP'), which is a different chip and a different
  protocol from the M7 Ultra: a 65-byte output report `00 55 30 A5 0B 2E 01 01 01`,
  answered by an input report starting `AA 30` with the level at byte 8 and the charging
  flag at byte 9. Implemented from @kek353's monitor and the device dump in #8 and
  **confirmed on their G7**: it answers `aa 30 a5 0b 0a 01 01 01 2e 00 00 00`, byte 8 =
  0x2E = 46% and byte 9 = 0 on the dongle, the same level their own tool shows. On its cable
  the same 0xFF01 read answers with the same level and the PID unchanged (`aa 30 a5 3c 0a 01
  01 01 2e 01 00 00`, byte 9 = 1 while charging), so a G7 keeps one icon either way; only the
  `AA 30` header is relied on, since byte 3 differs between dongle (`0x0b`) and cable (`0x3c`).
  A level out of range is still refused rather than reported as a made-up number. It gets an icon
  of its own, so it and an M7 Ultra on the same machine do not fight over one.
- MCHOSE A7 V2 Ultra (3837:100B), which is the same protocol as the M7 Ultra on MCHOSE's
  newer vendor id: the reference driver treats both identically and matches on the vendor
  id plus the vendor collection rather than by model list, which is what this provider
  does too. Its status read is documented on the shorter 0x11 report, so both report ids
  are tried, and a model the name table does not know is named from the receiver's own
  product string. **Unverified** - from the diagnostics in #4, no device here - and it
  gets an icon of its own, so it and an M7 Ultra on one machine stay two icons.

### Changed
- Audeze: the poll sends one packet instead of twenty. The packet that asks for
  attribute 0x0CD6 comes back with the marker on its own, on the dongle and on the
  USB-C endpoint alike: 0.19 s against 1.48 s. Both ran against each other every 30 s
  through a charge from 85% to 91% and agreed in 19 of 20 cycles, the one difference
  being the long sequence reading an older copy out of the device's rolling buffer.
  The full sequence stays as the fallback for a firmware that only reports after the
  initialisation.
- Audeze: charging is inferred from the cable endpoint answering, because the protocol
  carries no charging flag. Verified by diffing every record the headset returns while
  charging and while running off the dongle: identical apart from the echo of the query
  that was just sent. Docked and already full the icon still breathes where the LED is
  solid green, which is the trade for not telling someone to charge a headset that is
  plugged in.
- Razer: a sleeping mouse now keeps its last level on a greyed icon for five minutes
  instead of losing the icon after two failed polls (`STATUS_TIMEOUT`, "receiver
  present, device not responding"). That is what the README already described; the
  behaviour is gated so a switched-off headset still loses its icon.
- New controller pictogram for Xbox-compatible controllers (XInput and
  Windows.Gaming.Input), traced from the Xbox controller glyph: flat top, rounded
  shoulders, straight sides down to the grips, and the two sticks in the Xbox layout
  (left stick high, right stick low and nearer the middle). Nothing else is cut out,
  so it stays readable at 16 px.
- PlayStation controllers get a DualShock 4 pictogram in the same style: the outline
  with its stepped shoulder buttons and long grips, the touchpad and the two symmetric
  sticks cut out. The DualSense uses it too for now.
- HyperX: when the dongle has no 0xFF90:0x0303 collection, nothing is written to any
  other collection; the diagnostics list what the dongle offers instead.

### Fixed
- Razer mice that answer a battery request with somebody else's packet first are no
  longer written off as "off or asleep". Razer Synapse polls LED state on the same
  collection and its replies carry the same status byte as the battery reply, so the
  first packet could belong to a different command (seen on a DeathAdder V2 Pro in
  #3). The reply is now read on - bounded by the same deadline - until the answer to
  the request arrives, and a packet that is not that answer is never turned into a
  level, so a device that never answers still shows nothing rather than a number.
- After a device went missing (e.g. a Razer headset switched off while its receiver
  stays plugged in), all devices were polled every 3-4 seconds for as long as the app
  ran, instead of at the poll interval: the quick re-check that confirms a disconnect
  never stopped after the icon had been removed. Besides filling the log, this would
  keep waking wireless mice (e.g. Logitech) over the radio.
- A Razer device that is switched off while its receiver stays plugged in no longer
  writes the same six log lines on every poll: the failure is logged once, and again
  only when the reason changes or the device answers again.
- Bluetooth: a device that is also read over HID no longer gets a second icon from
  Windows' own Bluetooth battery API. A paired Maxwell reports the same level over both
  transports at once (90% over the cable endpoint and 90% over Bluetooth), so the
  Bluetooth copy is dropped and the HID reading - the device's own protocol, carrying
  the charging state - is kept. A device only Bluetooth can see keeps its Bluetooth
  icon, which is how a Maxwell used purely over Bluetooth is covered at all: the vendor
  collection the provider needs does not exist over Bluetooth. Game controllers are
  left out of this: for a controller on Bluetooth, Windows' own value is still the one
  shown, as in 1.10.1.
- Audeze: a switched-off headset no longer pays for the battery packet that cannot be
  answered (1.5 s per poll instead of 1.7 s), and its failure block is written once per
  outage instead of every poll.
- Audeze: a Maxwell that is switched off is no longer reported at the level it was
  on before. The dongle keeps answering with that value as if it were live (nine
  answers out of nine over two and a half minutes, all the same), so the dongle's
  own product string decides instead - "Audeze Maxwell Dongle" with no headset
  linked, "Audeze Maxwell HID" with one. Nothing is reported while it says Dongle,
  so the icon leaves the tray the way the README says a switched-off device does,
  and the 1.5 s battery sequence is not sent at all.

## [1.10.1] - 2026-09-26

### Added
- **Icon colour** in the tray menu: Automatic (as before), White or Black. For a
  transparent taskbar (e.g. TranslucentTB), where the Windows theme does not match
  what is behind the icons.
- README: the Razer Basilisk V3 Pro and Basilisk Ultimate, the FlyDigi Vader Pro
  controller, and Audio-Technica and JBL Tune 760NC Bluetooth headphones,
  confirmed working by users.

### Changed
- Releases are now a zip with a `HaloBattery` folder (`HaloBattery.exe` plus its
  libraries in `_internal`) instead of a single `HaloBattery.exe`. The single-file
  .exe unpacked Python into a temp folder at every start, which Windows Defender
  and other antivirus machine-learning heuristics flagged as a trojan by mistake
  (e.g. `Trojan:Win32/Sabsik.TE.A!ml`). The .exe now also carries version
  information (name, version, description) in its Properties, and is built
  without UPX compression. To update, replace the old `HaloBattery.exe` with the
  folder; "Start with Windows" is pointed at the new copy the first time it runs.
- "Windows Bluetooth devices" is now on by default for new installations, since
  many people use the app with Bluetooth headphones and controllers. Existing
  settings are kept: if the option was saved as off, it stays off.
- Bluetooth devices get a pictogram by their type instead of the Bluetooth rune:
  headphones and headsets the headset, mice the mouse, controllers the gamepad.
  The type comes from the device itself (the Bluetooth Class of Device, or the
  Appearance value for Bluetooth LE) or from its audio services; devices of other
  types, or whose type is unknown, keep the Bluetooth rune. Diagnostics show the
  detected type.

### Fixed
- An Xbox controller connected over Bluetooth showed up twice with "Windows
  Bluetooth devices" on: once as a Bluetooth device with the level Windows shows
  in Settings, and once as a controller with a wrong level (e.g. 10% instead of
  71%) and a generic "HID-compliant game controller" name. When the Bluetooth
  entry is there, the controller entry is now dropped; with Bluetooth devices
  turned off, it is shown without a level instead of the wrong one (over
  Bluetooth, Windows.Gaming.Input reported 100 of 1000 mWh for a controller at
  82%). Controllers named with a generic HID name are now called by their vendor
  ("Xbox controller") instead.
- Wired Razer devices without a battery (e.g. the Huntsman V2 keyboard) could show
  up as a tray icon: some of them answer the battery command too. Razer devices are
  now polled only when they are on the list of known wireless models or their name
  suggests a battery (HyperSpeed, wireless, receiver, dongle, dock, or a BlackShark,
  Barracuda or Nari headset). Skipped devices are still listed in the diagnostics.

## [1.10.0] - 2026-09-26

### Added
- MyDockFinder support. MyDockFinder draws its own macOS-style menu bar and switches
  it between light and dark by the wallpaper or the full-screen app, while the Windows
  theme stays the same. While MyDockFinder is running, the icon colour now follows the
  same rule as its bar: when windows cover the whole area right under the bar
  (maximized, full-screen or snapped side by side), by their title bars (a thin strip
  at the top right of the screen is sampled; no cursor flicker, nothing is saved);
  as soon as the desktop shows anywhere under the bar, by the wallpaper as a whole,
  so a dark sky over a light landscape still counts as light. Shell overlays such as
  Task View, Snap Assist, Alt+Tab and the Start menu do not count as windows.
  The colour is re-checked the moment a window is maximized, restored, snapped,
  moved, minimized, closed or brought to the front (the same system window events
  MyDockFinder reacts to), again as the window animation settles, and every
  0.25 seconds otherwise; both colour variants of each icon are drawn in advance,
  so the icons switch together with the bar. The icons are black on a
  light bar and white on a dark one. With the standard Windows shell nothing changes:
  the icons follow the Windows theme as before.

## [1.9.1] - 2026-09-26

### Fixed
- Possible USB keyboard dropouts while the app is running. To notice devices being
  plugged in or removed, the app listed all HID devices every 2.5 seconds through
  hidapi, which briefly opens every HID device on the system, the keyboard included;
  some high-polling-rate keyboards (e.g. NuPhy Air75 HE) may not tolerate that.
  - Plug and unplug detection now reads only the list of device paths from the
    Windows configuration manager and does not open any device.
  - The full device list is re-read only when a device is actually plugged in or
    removed, and only for the vendors the app supports (Razer, WLmouse, and the
    controller vendors used for naming); vendors that are not present are skipped.
  - Controller polls no longer read the product strings of every HID device.
- The icon of a device whose receiver was unplugged or that was switched off could
  stay for up to a minute: the second, confirming check waited for the next
  scheduled poll. It now runs 3 seconds after the first miss.
- Bluetooth devices took about a minute to appear after connecting and up to two
  minutes to disappear after disconnecting: they were checked by a new PowerShell
  run once a minute, and a disconnect had to be confirmed by the next run.
  One long-lived PowerShell process now checks only the connection state every
  2 seconds (a direct WinRT query by MAC address, no device scan) and reads the
  battery levels right after a device connects or disconnects, again at +3, +8 and
  +15 seconds (Windows reports the battery a moment after connecting) and once a
  minute. A connected device now shows up within a few seconds, and a disconnected
  one disappears in about 5 seconds (a disconnect is still confirmed once, so a
  momentary dropout does not hide the icon). If that process cannot run, the app
  falls back to the old once-a-minute check. The process exits together with the app.

## [1.9.0] - 2026-09-25

### Added
- Xbox-compatible controllers, tested with the GameSir G7 Pro on its 2.4 GHz receiver.
  The battery is read through Windows.Gaming.Input (the API the Xbox Accessories app
  uses): an exact percentage and the charging state. XInput is used as a fallback;
  it only reports four levels, so the tooltip then shows an approximate value
  such as "about 55% (medium)".
- Gamepad pictogram: an Xbox controller silhouette with symmetric sticks.
- A controller's icon appears within a few seconds of switching it on and
  disappears within a few seconds of switching it off. Until Windows reports the
  battery, the icon is shown without an arc ("connected, battery level not reported yet").
- Automatic release builds: pushing a `v*` tag builds `HaloBattery.exe` on GitHub
  Actions and attaches it to the release. "Run workflow" builds it without releasing.
- The .exe has its own icon (a green ring on a dark disc), also used by `build_exe.bat`.

### Changed
- Devices that are switched off no longer stay in the tray as grey icons:
  - a Razer headset that is off while its receiver stays plugged in is hidden after
    two failed polls in a row;
  - a silent WLmouse keeps its greyed-out last level for 5 minutes (the receiver
    cannot tell a switched-off mouse from one that fell asleep) and is then hidden.
  Both come back as soon as the device answers again.
- The low battery notification says "battery is low" for devices that only report
  approximate levels, instead of an invented percentage.
- README: the supported devices table lists only hardware tested for real, and
  installation starts with the ready-made .exe.

### Fixed
- `--probe` no longer crashes on a cp1252 console when a device name contains
  non-ASCII characters.

## [1.8.0] - 2026-09-25

First public release.

### Added
- One tray icon per device: a battery ring with the device pictogram inside
  (headset, mouse or Bluetooth). The arc uses the taskbar colour, turns amber near
  the alert threshold and red at or below it; while charging it is green and slowly
  "breathes" (can be turned off).
- Razer BlackShark V2 Pro (2023) through the headset's own "PA" protocol, and the
  standard Razer HID battery command for the 2020 headset and wireless Razer mice.
  No Synapse required.
- WLmouse Beast X Max: receiver and USB cable share one icon; the cable wins while charging.
- Windows Bluetooth devices (optional): only devices connected right now are shown,
  using the WinRT connection status; the last known level covers polls where
  Windows omits it.
- Low battery notifications, poll interval and alert threshold settings, start
  with Windows, and a diagnostics report with raw protocol replies and recent log entries.
- Icons and the device list update within 2-3 seconds when a USB device is plugged
  in or unplugged.
- Settings and the autostart entry are migrated from the app's earlier name, Battery Tray.

[2.1.2]: ../../compare/v2.1.1...pre-release
[2.1.1]: ../../compare/v2.1.0...v2.1.1
[2.1.0]: ../../compare/v2.0.0...v2.1.0
[2.0.0]: ../../compare/v1.18.0...v2.0.0
[1.18.0]: ../../compare/v1.17.0...v1.18.0
[1.17.0]: ../../compare/v1.15.0...v1.17.0
[1.15.0]: ../../compare/v1.14.0...v1.15.0
[1.14.0]: ../../compare/v1.13.0...v1.14.0
[1.13.0]: ../../compare/v1.12.0...v1.13.0
[1.12.0]: ../../compare/v1.11.0...v1.12.0
[1.11.0]: ../../compare/v1.10.1...v1.11.0
[1.10.1]: ../../compare/v1.10.0...v1.10.1
[1.10.0]: ../../compare/v1.9.1...v1.10.0
[1.9.1]: ../../compare/v1.9.0...v1.9.1
[1.9.0]: ../../compare/v1.8.0...v1.9.0
[1.8.0]: ../../releases/tag/v1.8.0
