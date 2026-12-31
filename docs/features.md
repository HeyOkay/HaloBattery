# Features

[← Back to the README](../README.md)


## The icon

- **Centre**: Lucide device pictograms inside a thin circular ring (1 logical pixel at 16×16). The pictogram can be turned off or replaced by the percentage. A device that only reports coarse steps shows its number like any other device; the tooltip and status file keep the “about NN%” wording. A level the device did not report as a number (a wired controller shown as full on its cable, a level remembered from before the cable was plugged in) keeps the pictogram. Controller logos are chosen manually and the default is a generic controller.
- **Custom pictograms**: the Devices page can search a reviewed [Iconify catalogue](iconify.md), preview a symbol inside the real ring and save it for one device. Monochrome symbols follow the theme; colored artwork keeps its original colors, including fixed parts of mixed icons. Selections work offline. Search uses pages of 50 candidates with round arrow and number buttons; neighboring previews are prepared ahead of time. Temporary gallery caches are cleared when Settings closes. Complete attribution and licenses are available in Settings; the existing percentage and ring-only modes retain priority.
- **Ring thickness**: choose the current thin ring or the classic thicker ring on the Tray icons page. The same style applies to previews, charging animations and the no-device indicator.
- **Display scaling**: tray artwork is rendered at the taskbar's physical icon size and refreshed when its DPI changes, keeping the thin ring and pictograms sharp.
- **Colour**: follows the taskbar (white on a dark bar, black on a light one). With [MyDockFinder](https://store.steampowered.com/app/1787090/MyDockFinder/) running it follows its top menu bar instead, reading the colour of the bar's own text: the logo and app name at its left end, or its clock when those can't be read. A window over any part of the bar where its text is read doesn't count as its text; while the text can't be read the last colour read from it stays, and the wallpaper/window guess is used only until text has been read once. With a transparent taskbar (e.g. TranslucentTB) pick **Icon colour → White** or **Black**.
- **Ring colour**: a separate setting next to Icon colour picks what colours the ring and the percentage in the icon. **Default** keeps the colours below. **By battery level** shows green above 50 %, amber from the alert threshold up to 50 % and red at or below the threshold (never below 10 %). **Windows accent colour** matches the active window indicator on the taskbar and follows changes to the system theme and accent. **Custom** opens a colour wheel with a brightness slider and a HEX field. Choose **OK** to save or **Cancel** to keep your previous settings. Click the swatch to edit a saved colour. Charging green and the amber/red low-battery warnings keep their colours in every choice, the device pictogram stays white or black from Icon colour, and greyed (asleep/offline) icons look the same as before. The taskbar widget and the Settings preview follow the same choice; Diagnostics name it in the Icon colour section.
- **Amber**: close to the alert threshold. **Red**: at or below it.
- **Green**: charging. A known battery level breathes in brightness until the device is fully charged, then the ring stays steady green; an unknown level uses a rotating green arc over a steady neutral ring. Turning animation off in Settings leaves the arc still.
- **Translucent**: the mouse is asleep and keeps its last level for 5 minutes. That kept level is never shown as charging or fully charged. A device that is switched off leaves the tray and comes back when it is switched on.

The low battery notification fires once, and again only after the device has been charged.

## Reading failures

Windows HID reads use bounded in-process transport workers. A failed or timed-out
query keeps any previous result marked unavailable rather than replaying it as a
new measurement. Refresh retries a paused provider. No process is started for
each device or protocol. Drivers that refuse cancellation can still occupy the
fixed worker budget; Diagnostics distinguishes unavailable readings from an
ordinary sleeping device.

Transport deadlines and cancellation remain distinct from a valid battery
reply. A failed operation cannot be interpreted as a fresh reading; native
cleanup remains with the transport owner until outstanding I/O is drained.

If the native HID module is missing or blocked, HaloBattery explains the failure
and keeps Settings and Windows Bluetooth support available. USB/2.4 GHz support
is not emulated; Diagnostics includes the native loader error.

Full-charge notifications cannot cross a disconnect or an unavailable transport
reading. Reconnecting at 100% is not a newly completed charge. Temporary unknown
values from a still-connected device wait for confirmation without firing an alert.

## Tray menu

Right-click a device icon for **This device**, **Settings**, **Refresh now**,
**Diagnostics** and **Exit**, plus an update action when a release is available.
**This device** contains Hide, the per-device low-battery alert threshold, and a
shortcut to that device's Settings page. **Settings** opens the General page.
In the fluent menu, hover the bold device name for a system rename hint above it
and double-click it to edit the name directly in a rounded field. Enter saves;
Escape or dismissing the menu cancels.
Names can contain up to 60 characters. Status details use a smaller font below
the name. Device-action and alert-threshold submenus fit their contents within
the available display area; the main menu retains its compact width.
Submenus close after a short delay when the pointer leaves both their contents
and the opening row, allowing movement between the two. Returning to an ancestor's
opening row keeps its direct submenu and closes any deeper levels after that delay.
Hover highlights have
smooth edges at fractional display scales; the rename hint fades in above the name.
Double-click an icon to open settings for that exact device, even when several
devices have the same name. Other customization and app preferences remain in
the settings window.

The menu follows the Windows light or dark app theme and display scale. If it
does not work on your PC, set `"fluent_menu": false` in
`%APPDATA%\HaloBattery\config.json` to use the classic Windows menu.

## Windows tray visibility

By default, all device icons share one Windows visibility preference per executable path.
Use the HaloBattery switch under **Taskbar → Other system tray icons** to choose
the taskbar or hidden-icons flyout for the whole application. Per-device hiding
remains available on the Devices page in HaloBattery.

Because the icons share that one preference, Windows also moves them together
when you drag one. Turn on **Settings > Appearance > Separate tray icons** (tray
display mode) to give each device its own Windows preference instead. Windows
then remembers the position and visibility of each device icon on its own and
lists each device under **Other system tray icons** by its own name. A device
icon that Windows has not seen before starts wherever Windows places a new icon,
usually the hidden-icons flyout: drag it onto the taskbar once. A device on
another USB port, or on its cable instead of its receiver, counts as a new icon,
and the entries Windows has recorded stay in its list after the setting is turned
off. The no-devices icon and the application icon shown in widget mode keep the
shared entry.

In widget display mode the rings sit on the taskbar, left of the notification
area. Besides the Windows 11 taskbar, the widget is meant to work on a classic
(Windows 10 style) taskbar restored by StartAllBack, ExplorerPatcher or a similar
tool: there it keeps itself above the taskbar's task button area, which otherwise
can cover it (confirmed with StartAllBack 3.9.30, taskbar at the top or bottom,
icons left-aligned or centred). Explorer's own taskbar windows are never moved or
resized, so when task buttons are not combined and fill the taskbar up to the
notification area, the widget is drawn over the last of them, as on a crowded
Windows 11 taskbar; combining the buttons or using tray icons avoids that.
Diagnostics in widget mode have a Taskbar widget section that says whether the
widget is shown or what hid it, and how many seconds ago the widget captured and
last checked that; a last check 30 s or older is marked, since the widget may have
stopped responding.

The packaged app migrates its old per-device Windows records after creating the
shared entry. It backs up removed values to `tray-history-backup-*.json` in the
app's data folder and preserves the existing shared preference. Cleanup matches
only the current executable's exact path, so installed and portable copies remain
separate. Source launches never clean shared Python executable records. Explorer
can retain old rows in memory until the next Windows sign-in; the app does not
restart Explorer or clear other applications' tray history.

## Settings

Settings uses WinUI 3 in an on-demand child process of the same NativeAOT
`HaloBattery.exe`. The native background process owns device polling,
configuration, notifications and CPU-rendered tray cards and menus. The Settings
shell uses Mica on supported Windows 11 systems and an opaque themed background
on Windows 10.

Release packages bundle the Windows App SDK, native graphics libraries and all
required fonts, catalogs and resources. No external Python or .NET runtime is
needed. Keep the complete application folder together. Closing the last Settings
window releases temporary page/gallery resources; the child exits after about
45 idle seconds once accepted saves finish. The background tray process continues
monitoring devices.

For source builds, use the pinned .NET SDK 10.0.404 and the supported PowerShell
publisher described in [Building](building.md). The application icon is committed
as `assets/halo.ico`; no icon-generation step is required. NativeAOT is the default
for self-contained Release publication. Debug, verification and explicit
`-PublishMode Jit` builds use the managed development path. The publisher uses
fresh staging and retains a previous publication in a named backup for review,
including any portable data stored there. No SDK or shared-runtime installer is
run by the publisher.

Open **Settings** from the tray menu. Changes apply immediately and are saved;
there is no separate Save button. Position, size, monitor and the navigation
panel state are restored before the window is shown. Closing Settings releases temporary resources and allows the idle child process to exit. Reopening restores
the saved page and scroll position while the app splash covers loading.
Window preferences are stored natively in `settings-window.json` inside the
active installed or portable profile. Settings remain available when no devices are
connected. The interface supports twelve languages: English, Spanish, French, German, Polish,
Portuguese, Japanese, Kazakh, Ukrainian, Russian, Simplified Chinese and Traditional Chinese.

Scrolling beyond the top or bottom of a settings page fills a small neutral
ring. Continuing past its resistance threshold opens the adjacent page; a pause
or reverse scroll cancels the gesture. Content stretches slightly and springs
back, while the ring fades, slides and scales through native Composition animations.

- **General**: language, **Start with Windows**, the normal polling interval
  (15 seconds to 5 minutes), update preferences and manual update checks.
  Existing custom intervals are preserved. **Exit HaloBattery** stays fixed at
  the bottom of this page while its settings scroll.
- **Devices**: select a device, rename it or reset its name, show or hide its
  tray icon, choose its pictogram and controller logo, and set its own low-battery
  threshold (off, 5–30%, or the app default). Hidden devices can be shown again
  here. **Show only when battery is low** keeps a device monitored, with its
  alerts, history and status file entry unchanged, but shows its tray icon or
  widget entry only while its level is at or below its low-battery threshold
  (10% if the alert is off for that device). Once shown, the icon stays until the
  level is more than 5 points above the threshold, where the low-battery alert
  also re-arms, so a reading that wavers around the threshold doesn't make it
  blink. Plugged in while low, the icon stays until the charge is above that
  point, but only for a device whose reader keeps reporting a level while it
  charges: one that shows "charging (level not reported while charging)" instead
  (some Logitech, Corsair, Razer and Roccat devices, among others) has no level
  then, so its low-only icon goes away as soon as the cable goes in. With **Separate
  tray icons** on, the first time a low-only device gets low its icon may appear
  in the hidden-icons flyout, like any device icon Windows has not seen before:
  drag it onto the taskbar once, and Windows keeps it there each later time it
  appears. Windows Bluetooth discovery and keeping disconnected devices until restart
  are also configured here. A kept disconnected device is drawn greyed with its last
  level, never as live, paused or asleep: in the taskbar widget it has no percentage
  and is never the One Ring device.
  **Hide disconnected devices** (off by default) removes
  the tray icon and widget row of a device that is off or asleep, also when its
  receiver or dock stays plugged in, and brings them back with the device. It also
  hides a device that shows "no link (off or asleep)": its reader found no battery
  level, charging state or reason. That is not always a confirmed disconnect, so a
  connected device can be hidden too. A device stays visible when its reader gives
  a reason for the missing level, such as a PlayStation controller in basic
  Bluetooth mode. Hidden devices are still monitored and listed here. When these
  two options leave no device to draw, the tray's app icon and the taskbar widget
  say "No devices to show right now" instead of "No devices found".
  Controller logos include generic, Xbox, PlayStation and Nintendo Switch,
  with optional brand colors. These choices do not change the device type in
  the status file. The device summary always uses a basic outline glyph for the
  detected device type, without a battery ring or tray artwork customizations.
- **Tray icons**: choose **Outline** or **Filled** pictograms, automatic/white/black
  icon color, pictogram/percentage/ring-only content, a pictogram fallback when
  percentage is unavailable, charging animation and estimated time left.
  The remaining-time estimate appears in the tooltip after at least 30 minutes
  of use and a 3% drop. Only time awake and on battery counts; history is saved
  in `%APPDATA%\HaloBattery\history.json`. The preview uses the actual
  tray icon renderer and current device state at 80 × 80 pixels (500% of a
  16 × 16 icon), including per-device artwork choices.
- **Notifications**: the default low-battery threshold, fully charged alerts,
  low-battery sound and **Quiet while gaming**. Visual low-battery alerts fire
  once per discharge cycle. Sound is off by default; when enabled, it repeats
  every 5 minutes while low and off the charger, even in full-screen apps.
  Quiet mode is on by default: it holds visual alerts during full-screen apps
  and polls no more often than every 5 minutes. Plugging in a device still
  updates at once; a queued low alert is dropped if charging has begun.
- **Advanced**: supported device families,
  **PlayStation full mode (Bluetooth)**, **AirPods (experimental)**, **Fast Pair
  earbuds (experimental)**, **HUAWEI FreeBuds (experimental)** and the status file
  integration. Disabled
  families are not opened or queried. PlayStation full mode is off by default;
  some games may stop seeing the controller until it is turned off and on.
  The two earbud readers are off by default, each with its own warning and toggle:
  turned on, the app listens for the battery the earbuds broadcast over Bluetooth
  LE (earbuds and case; AirPods in 10% steps), and earbuds of the same kind nearby
  can show instead of yours. AirPods are shown only while AirPods of the same model
  are connected to this PC (the Bluetooth device type has to be on); without them,
  nearby AirPods never show. While both are off, no Bluetooth LE scan runs.
  The HUAWEI FreeBuds reader, also off by default with its own warning and toggle,
  asks FreeBuds connected to this PC for each earbud and the case over Bluetooth, at
  most every 5 minutes; Windows' own single-level entry for them is then hidden.
  The optional `%APPDATA%\HaloBattery\status.json` is written after every poll
  for Rainmeter, Stream Deck and scripts. It includes device `name`, `level`,
  `charging`, `full`, `asleep`, `online`, `kind`, `seconds_left` and tooltip
  `text`, plus `running` and `updated_unix`. These follow the tooltip: a sleeping
  mouse's kept level is never `charging` or `full`. Turning the option off
  deletes the file.
- **About**: version, diagnostics, the data folder, the website, the Discord
  community, the GitHub page, issue reporting, and authors and licenses for the
  interface fonts, Lucide glyphs and downloaded icons.

## Updates

The app checks for a new stable release once a day (or at once with **Settings >
General > Check for updates now**) and adds **Update to vX.Y.Z** to the menu when
there is one. By default, one click downloads it, verifies the release checksum,
closes the app, replaces the program files in the same folder and starts the new
version. Settings, battery history and `portable.txt` are kept. Download or
installation failures are shown in the app, where the same button can retry.

**Automatically download and install updates** in General settings is off by
default. When enabled together with update checks, installation waits until
Settings is closed and no full-screen app is active. Conditions are checked again
after downloading; turning the option off cancels the automatic handoff. Network
or download failures wait three hours before another automatic attempt. If a
replacement fails and the old version starts again, that version needs a manual
retry rather than repeatedly restarting. A later release can update normally.
Local installation or settings-save failures also stop automatic retries for
that version until a manual retry or a newer release. If the failure state cannot
be saved, this block lasts only for the current session; restarting may retry.
A copy that runs through a junction (such as a Scoop install's `current` folder)
or whose temporary folder sits behind one is never installed automatically. When
Halo sees the junction before it downloads the update, that refusal is not saved
as a block: the next update check (daily or manual) or the next start looks
again, so a copy whose junction is gone updates as usual. A junction that appears
only after the update was downloaded, during the last checks before installing,
counts as an installation failure: that version then waits for a manual retry or
a newer release, like the failures above.
After fixing folder permissions or repairing an installation with leftover
update backups, use the manual update action to try again. If in-app installation
is still unavailable, **Download** opens the release page for a setup repair.
Program files are replaced transactionally; errors during replacement or starting
the new process restore the previous files. This does not detect a later crash in
the newly started application.

Source runs open the release page instead. A built copy in a folder it cannot
write to, or awaiting recovery, reports the problem in the app; its manual
**Download** action opens the release page. From version 1.14.0 or older, update by
hand: tray menu > **Exit**, then replace the folder; **Start with Windows** follows
the new copy. If you used the old single-file `HaloBattery.exe`, delete it before
you start the new copy: the startup entry is moved only once the program it names
is gone.

Before replacing files, the updater saves `.halobattery-update.json` beside the
executable. Startup removes only that transaction’s `.old` backups after it
verifies a completed install or complete rollback against the executable hash
and an independent stage-local ownership receipt. The receipt binds the owning
app, staging root, file inventory and transaction token; an edited path alone
cannot authorize deletion. Cleanup keeps that receipt until other staged files
are removed, so a locked file can be retried. If the receipt is lost after all
backups were already removed, startup finishes the transaction without deleting
the unowned staging remainder; inspect that remainder manually.
Interrupted updates, failed restores and unreadable recovery records keep the
backups and downloaded files, and block another in-app install. Exit the app
before repairing or restoring those files by hand; keep the recovery record
until recovery is complete. Old backups without a transaction record are also
left in place for manual inspection. Saved Iconify artwork and native window
settings are preserved during replacement.

## SmartScreen and antivirus warnings

Windows SmartScreen may warn about an unrecognized app on first launch, because the file is not code-signed: **More info → Run anyway**. Unsigned builds may also trigger antivirus heuristics. Verify downloads against their release checksums and review the [code-signing policy](code-signing.md). The release is built by GitHub Actions straight from this repository, with public build logs; if you would rather not trust it, run it from source (see below).

## Portable mode

To keep the settings, the log and the battery history next to the app instead of in `%APPDATA%\HaloBattery` (for a USB stick or a folder you sync), create an empty file named `portable.txt` in the app's folder, next to `HaloBattery.exe`, and restart the app. The folder must be writable: if it is not (e.g. inside `C:\Program Files`), the app keeps using `%APPDATA%\HaloBattery`. Settings are not moved over by themselves: copy `config.json` from `%APPDATA%\HaloBattery` to keep them. **Start with Windows** still adds an entry to the registry of the current user. If you move the folder, that entry is corrected the next time you start the app from its new place, once the old copy is gone. An entry that still names an existing copy is never changed.

Setup shows the installation folder and remembers a previous custom location.
Choose a folder writable by your Windows account; administrator permission is
not required. Updates and repairs use that same folder. To relocate a registered
installation, uninstall it while keeping its settings, then install in the new
folder. If the remembered installation folder no longer contains the application
or its uninstaller, setup permits a new destination without registry editing.
The in-app updater always follows the running executable's directory.

Setup and uninstall close only the app and Settings from the selected install
folder. Uninstall preserves settings, history, custom icons and other user files
stored beside the executable. Deleting `%APPDATA%\HaloBattery` remains an
explicit choice in interactive uninstall; silent uninstall keeps that data.
Uninstall removes the installer’s recorded program files and `_internal`
contents. An additional top-level program file introduced by an in-app update
can remain if it was never recorded by Setup; the install folder is removed
only when empty. Inspect such leftovers manually rather than deleting the
folder recursively, which would also remove portable user data.

## Run from source

Clone this repository and follow [Building](building.md) for SDK 10.0.404,
PowerShell 7.2+, native prerequisites, tests and publication. Run `HaloBattery.exe`
from the complete published folder. For a single headless poll, use
`HaloBattery.exe --probe --json` from that folder; it does not initialize XAML.
Enable **Settings > General > Start with Windows** only from a permanent folder.

Release packaging and the separate signed and unsigned-draft CI paths are also
described in Building. A local build does not publish a release.

## Phone Link mobile battery

Phone Link appears under Device types. Its selected mobile device appears in
the tray and Devices with a phone pictogram when its identity can be proved.
This source is independent of Windows Bluetooth battery reporting: no Bluetooth
connection is required by HaloBattery, and Phone Link may obtain status over Wi-Fi.

It reads the Windows 11 Phone Link Start-menu companion cache, not the phone.
Only the selected companion device's battery is available; this does not provide
real-time telemetry or every linked phone's level. An unchanged, previously
accepted level remains visible as **last reported**, rather than disappearing
after five minutes. The ring and percentage stay visible; the source is marked
offline/unconfirmed and old charging animation, alerts and use-time estimates
are disabled. On a cold start, a cache older than three hours cannot seed a
reading. This is an admission policy, not a measurement or heartbeat guarantee.
Missing/unsupported cache or ambiguous identity clears admission. HaloBattery
will not launch Phone Link or change device settings.

The initial card parser recognizes the observed English status format even
when HaloBattery uses another UI language. Other card formats are refused.
Unknown charger state is shown as unknown and cannot trigger battery alerts or
use-time estimates. See [source and verification limits](protocols.md#phone-link-selected-cache).

Ongoing updates depend on Phone Link's background synchronization. HaloBattery
does not keep it alive or refresh it by opening its window. If Phone Link omits
charging status, HaloBattery cannot reconstruct it from the battery percentage.

### Guarded device diagnostics

Explicit [local diagnostic commands](device-diagnostics.md) are separate from
normal polling and require acknowledgement before opening hardware. Reports
contain sanitized status and phase information, not raw HID paths or serials.
Families with no enabled normal target are hidden from provider switches;
saved preferences are retained and mixed families remain available.
