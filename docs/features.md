# Features

[← Back to the README](../README.md)


## The icon

- **Centre**: Lucide device pictograms inside a thin circular ring (1 logical pixel at 16×16). The pictogram can be turned off or replaced by the percentage. A device that only reports coarse steps shows its number like any other device; the tooltip and status file keep the “about NN%” wording. A level the device did not report as a number (a wired controller shown as full on its cable, a level remembered from before the cable was plugged in) keeps the pictogram. Controller logos are chosen manually and the default is a generic controller.
- **Custom pictograms**: the Devices page can search a reviewed [Iconify catalogue](iconify.md), preview a symbol inside the real ring and save it for one device. Monochrome symbols follow the theme; colored artwork keeps its original colors, including fixed parts of mixed icons. Selections work offline. Search uses pages of 50 candidates with round arrow and number buttons; neighboring previews are prepared ahead of time. Temporary gallery caches are cleared when Settings closes. Complete attribution and licenses are available in Settings; the existing percentage and ring-only modes retain priority.
- **Ring thickness**: choose the current thin ring or the classic thicker ring on the Tray icons page. The same style applies to previews, charging animations and the no-device indicator.
- **Display scaling**: tray artwork is rendered at the taskbar's physical icon size and refreshed when its DPI changes, keeping the thin ring and pictograms sharp.
- **Colour**: follows the taskbar (white on a dark bar, black on a light one). With [MyDockFinder](https://store.steampowered.com/app/1787090/MyDockFinder/) running it follows its top menu bar instead. With a transparent taskbar (e.g. TranslucentTB) pick **Icon colour → White** or **Black**.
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

The native HID adapter keeps the last transport diagnostic as text for
`device.error()`. Reading it performs no native call, including before opening
or after closing a device; a successful transport operation clears it to
`Success`. The bounded adapter deliberately lets a `send_feature_report()`
deadline raise `TimeoutError` (an `OSError`) instead of returning HIDAPI's `-1`.
Callers keep that failure distinct from a valid reply while cancellation and
native handle cleanup continue under the existing owner.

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

All device icons share one Windows visibility preference per executable path.
Use the HaloBattery switch under **Taskbar → Other system tray icons** to choose
the taskbar or hidden-icons flyout for the whole application. Per-device hiding
remains available on the Devices page in HaloBattery.

The packaged app migrates its old per-device Windows records after creating the
shared entry. It backs up removed values to `tray-history-backup-*.json` in the
app's data folder and preserves the existing shared preference. Cleanup matches
only the current executable's exact path, so installed and portable copies remain
separate. Source launches never clean shared Python executable records. Explorer
can retain old rows in memory until the next Windows sign-in; the app does not
restart Explorer or clear other applications' tray history.

## Settings

Settings run in a native C# WinUI 3 companion process; Python remains responsible
for device polling, configuration, notifications and the tray. The shell uses
the actual Mica backdrop, ThemeShadow, custom cards and page transitions
extracted from the Chrome Mica Patcher reference implementation. Mica is enabled
on supported Windows 11 systems; Windows 10 uses an opaque theme background.

Release builds publish the companion as an unpackaged x64 NativeAOT folder with
the Windows App SDK runtime bundled. The .NET code is compiled into the native
executable; a managed .NET runtime installation is not required. Keep the entire
HaloBattery folder together. The build references only WinUI, input/composition
and runtime components; unused AI, machine-learning, search and widget components
are not included. Generated JSON metadata and explicit roots for dynamically
created XAML retain the protocol and UI activation paths while trimming unused
framework code. The separate native publish tree is added after Python dependency
analysis to avoid collecting its DLLs twice.
Wallpaper image formats, fonts and native language resources are retained.
Each native publish uses a clean staging directory; a failed build leaves the
previous output in place. Release PDBs remain in intermediate build output and
are archived separately by CI for 90 days instead of being included in the app.
Clean-machine deployment still needs verification before a stable release.

For source builds, install .NET SDK 10.0.404, generate the application icon with
`python tools/make_icon.py halo.ico`, then run `./scripts/build_settings.ps1`
in PowerShell. Its default output is `.build/settings-ui`; the Python host can
find that folder during development. `-OutputDirectory`,
`-IntermediateDirectory`, `-NuGetConfig` and `-PackagesDirectory` allow an
isolated build cache and an explicitly configured offline package feed. The
default Auto mode uses NativeAOT for self-contained Release. Debug and explicit
verification builds remain JIT; `-PublishMode Jit` is an explicit fallback.
`-SelfContained $false` supports development with matching shared runtimes.
The pinned native build toolchain is cached in a dedicated build directory via
`-ToolchainCache`; `-OfflineToolchain` requires its already verified archives.
`scripts/build_exe.bat` and both release workflows include this publish step
before freezing Python. No SDK or shared runtime installer is run by the script.

Open **Settings** from the tray menu. Changes apply immediately and are saved;
there is no separate Save button. Position, size, monitor and the navigation
panel state are restored before the window is shown. Closing Settings releases its companion process and memory. Reopening restores
the saved page and scroll position while the app splash covers loading.
Window preferences are stored natively in `settings-window.json` inside the
active installed or portable profile. Settings remain available when no devices are
connected. The interface supports eleven languages: English, Spanish, French, Polish,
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
  here. Windows Bluetooth discovery and keeping disconnected devices until restart
  are also configured here. Controller logos include generic, Xbox, PlayStation and Nintendo Switch,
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
  **PlayStation full mode (Bluetooth)** and the status file integration. Disabled
  families are not opened or queried. PlayStation full mode is off by default;
  some games may stop seeing the controller until it is turned off and on.
  The optional `%APPDATA%\HaloBattery\status.json` is written after every poll
  for Rainmeter, Stream Deck and scripts. It includes device `name`, `level`,
  `charging`, `full`, `asleep`, `online`, `kind`, `seconds_left` and tooltip
  `text`, plus `running` and `updated_unix`. These follow the tooltip: a sleeping
  mouse's kept level is never `charging` or `full`. Turning the option off
  deletes the file.
- **About**: version, diagnostics, the data folder, the website, the Discord
  community, the GitHub page, issue reporting, and authors and licenses for the
  interface fonts, Lucide glyphs and downloaded icons.

## Battery day card

Single-click a device icon to open its compact WinUI 3 battery card. Double-click
still opens that device's Settings; right-click opens its existing menu. A second
single click dismisses the card, and another device switches the card. Escape or
a click outside closes it. The information button explains the usage-time estimate.

The graph shows the local calendar day in 48 half-hour bins. It uses only battery
readings already obtained by the normal providers, including charging, coarse
grades, offline states and real gaps. A bin averages its observed covered time;
its charging colour means that charging was observed within that interval, not
that it charged throughout. No line fills unobserved gaps. Repeated/skipped civil
times at daylight-saving changes share/omit their corresponding bins.

The separate `day-history.json` journal keeps at most 48 hours, 128 devices and
512 compact segments per device. Identical readings extend an existing segment.
It is atomically saved alongside the normal history cadence, at most every five
minutes and on exit. Restarts and gaps longer than ten minutes break continuity.
The journal follows the application's existing data directory and portable mode.
It is independent of the discharge-rate history, which resets during charging.

Remaining time still means hours of device use. Only reliable live on-battery
readings with sufficient history can produce a forecast; that projection assumes
continuous use and says so in the explanation. Charging, unknown/coarse readings,
stale observations and daylight-saving transition days have no projected curve.

The C# card shares the existing Settings companion. Opening the card alone does
not create even a hidden Settings window. Dismissal destroys the card, its timers
and event subscriptions; a companion serving no other window exits. An existing
Settings window remains available when the card closes. No new hardware polling
or permanent animation loop is used. Google Sans is bundled under the SIL OFL;
Japanese/Chinese text uses the corresponding system UI font only for characters
missing from Google Sans. The bundled fonts include offline-prepared hinting for
small text; no font preparation tool runs or installs fonts on the user's PC.
The card reuses the app's device pictograms and the context menu's taskbar gap.
The background tint, acrylic material and native frame match the context menu,
with a solid background where the material is unavailable.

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
the new copy. If you used the old single-file `HaloBattery.exe`, delete it.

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

Windows SmartScreen may warn about an unrecognized app on first launch, because the file is not code-signed: **More info → Run anyway**. Some antivirus tools flag unsigned Python apps by mistake (usually a generic `!ml` detection). The release is built by GitHub Actions straight from this repository, with public build logs; if you would rather not trust it, run it from source (see below).

## Portable mode

To keep the settings, the log and the battery history next to the app instead of in `%APPDATA%\HaloBattery` (for a USB stick or a folder you sync), create an empty file named `portable.txt` in the app's folder, next to `HaloBattery.exe` (or `halo_battery.pyw` when running from source), and restart the app. The folder must be writable: if it is not (e.g. inside `C:\Program Files`), the app keeps using `%APPDATA%\HaloBattery`. Settings are not moved over by themselves: copy `config.json` from `%APPDATA%\HaloBattery` to keep them. **Start with Windows** still adds an entry to the registry of the current user.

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

1. Install [Python 3.10+](https://www.python.org/downloads/) with **Add python.exe to PATH** checked.
2. Download or clone this repository somewhere permanent, e.g. `C:\Tools\HaloBattery`.
3. Install .NET SDK 10.0.404 for the native settings window. From the repository
   root, run `python -m pip install -r requirements/requirements.txt`,
   `python tools/make_icon.py halo.ico`, then `./scripts/build_settings.ps1`
   in PowerShell. Keep its `.build/settings-ui` output in place.
4. Run `scripts\install_and_run.bat`, then right-click the tray icon → **Settings… → General → Start with Windows**.

`scripts\probe.bat` polls once and prints what was found in a console window. `scripts\build_exe.bat` builds the app yourself into `dist\HaloBattery`. Releases are built automatically: pushing a tag like `v1.8.0` makes GitHub Actions build the app and attach the zip (`.github/workflows/release.yml`).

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
