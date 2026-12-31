# Privacy

HaloBattery processes battery and device information on your PC. It does not
automatically upload your device inventory, battery history, settings, logs,
diagnostics or screen samples. It has no built-in analytics or crash-report upload.

## Network connections

- **Updates:** automatic update checks are enabled by default and can be disabled
  in General. Checks request release metadata from `api.github.com` and identify
  the app as `HaloBattery/<version>`. Installing an update downloads release assets from GitHub's release-asset
  infrastructure over HTTPS.
- **What's new:** opening release notes can request the current version's release
  from GitHub. This may also happen after an upgrade when automatic What's new
  is enabled and notes are not cached. Disabling update checks does not disable
  these separate release-note requests.
- **Iconify:** browsing the catalog downloads collection metadata and icon artwork
  from `api.iconify.design`, including neighboring page previews. Requests identify
  the app as `HaloBattery/IconPicker` and contain collection/icon names. Search
  text is matched against the local index. Startup and saved-icon rendering do
  not contact Iconify. Applied artwork and attribution remain available offline.
- **Links:** following a project, release, author or license link opens your browser,
  which has its own privacy settings and network behavior.

These services receive ordinary connection metadata, including your IP address
and the requested URL and headers. Their server logging is controlled by the
service operator. See [GitHub's privacy statement](https://docs.github.com/en/site-policy/privacy-policies/github-general-privacy-statement)
and the [Iconify API documentation](https://iconify.design/docs/api/).

## Local data and Windows integration

Configuration, device customizations, battery history, logs, optional `status.json`,
requested diagnostics and selected icon artwork/licenses are kept in
`%APPDATA%\HaloBattery`, or the writable application folder in portable mode.
The settings companion also stores window position and view state locally.
The Perixx PERIBOARD keyboard reader keeps the keyboard's last reported battery level
and the time it was heard (no device identifiers) in `perixx-last-level.json` there,
so it can be shown after a restart.
Temporary icon-gallery caches are cleared when Settings closes.

Device identifiers can contain Bluetooth addresses, Windows device container IDs,
serial numbers, HID paths or hashes of those values. Diagnostics can include device inventory, names, paths,
recent history/logs and theme/process context. Review a diagnostic report before
posting it publicly; generating it does not upload it.

Windows registration, optional autostart and tray-visibility migration use the
current-user registry. Old tray records are backed up locally before cleanup.

Adaptive icon contrast can inspect Windows theme/accent information, window/process
context and the desktop wallpaper. The MyDockFinder contrast path samples small strips
at both ends of its menu bar (the logo and app name, and the clock) to see its text colour, checks which
windows are on top over any part of those strips (so another window's content isn't taken for the bar), and can fall back
to downscaled screen samples when the wallpaper cannot be read. These samples
are processed locally in memory and are not uploaded.

The taskbar widget checks the foreground window's size, whether it is maximized
and whether it has a title bar, so it can step aside for full-screen apps and
games. Nothing about that window is stored.

To place itself, the taskbar widget reads the position and visibility of
Explorer's taskbar windows: the taskbar, its notification area, and the Windows 11
taskbar's content window or a classic taskbar's task button area. In widget display
mode, Diagnostics have a Taskbar widget section with these positions and with the
window class name and position of any visible window inside the taskbar that lies
over the widget, which can be another program's taskbar window. Window titles and
contents are not read. The section is kept in memory and written only into a
Diagnostics report you create.

With **Ring colour → Windows accent colour** the tray reads the Windows accent
colour (Personalisation → Colours), only while that choice is selected and again
when Windows announces a settings change. It is used to draw the ring and is
named in Diagnostics; it is not saved or uploaded.

## Keyboard activity

A few keyboards are asked for their battery only after you type on them, because every question
counts as activity for the keyboard and would keep it awake: the Lofree Hyzen, the ATK, VGN and VXE
keyboards on the 2.4 GHz receiver read by the ATK reader, and the MCHOSE K99. While such a receiver
is plugged in and its device type is on, Halo registers with Windows' Raw Input for keyboard events.
For each event it reads only the event header (which keyboard sent it) and that keyboard's device
name, compares the name with the collections of the receiver being watched, and keeps the time of
the last match in memory. It never asks for the key itself: no key codes, characters, text or other
input data are read, and nothing about typing is written to settings, history or logs. The one
exception is the Lofree Hyzen's lines in Diagnostics, which say how many whole seconds ago the last
key was pressed on it, because about 4 minutes after that Halo asks its receiver whether the
keyboard has gone to sleep (#943).

Listening stops when the receiver is unplugged (its device names and last typing are forgotten), when
its type is turned off in Settings (the Lofree Hyzen also forgets its last level then) and when Halo
exits. For the ATK and MCHOSE keyboards it also stops while the PC sleeps and while the ATK keyboard
is on its cable.

Exit HaloBattery before manually removing its local data. Removing settings or
artwork resets the corresponding preferences and custom icons. Windows registry
entries are separate from these files.

## Experimental earbud readers

The AirPods and Fast Pair earbud readers are off by default. Only while one of them
is turned on, Windows' Bluetooth LE advertisement watcher runs in passive mode: it
receives what nearby devices broadcast to everyone anyway, sends no scan request
and connects to nothing. Of each advertisement only Apple's proximity-pairing
message or Fast Pair's battery values are decoded, in memory. Senders' Bluetooth
addresses are used only to tell devices apart while listening; they and the raw
advertisements are never written to settings, history, logs or diagnostics, since
the earbuds heard may be a bystander's. Turning a reader off stops listening and
forgets what it heard.

The AirPods reader keeps an advertisement only while AirPods of the same model are
connected to this PC. It takes the model from the Bluetooth reader's list of
connected devices (the product id Windows records when AirPods pair, part of the
Bluetooth device names the Bluetooth reader already reads), so it asks Windows for
nothing more. With no AirPods connected, nearby AirPods are ignored.

The HUAWEI FreeBuds reader is off by default too. Turned on, it connects only to
earbuds that Windows reports as connected to this PC and are named FreeBuds or
HUAWEI, at most once every 5 minutes, and sends them one battery request; nothing
else is written to them. The readings stay in memory and are forgotten when the
earbuds disconnect, the reader is turned off or the PC goes to sleep. Diagnostics
show only the last two bytes of the earbuds' Bluetooth address.

## Phone Link cache

The Phone Link provider reads two existing local JSON files in the current
user's `Microsoft.YourPhone_8wekyb3d8bbwe` package: the Start-menu companion
card and device identity metadata. It uses only the selected mobile device's
identity, battery/charging text and cache timestamp. Unrelated card text,
notifications, images, links, certificate fields and other metadata are not
used or logged. Files are bounded, read-only, and never copied into diagnostics.

The selected device's UUID/name and accepted battery status use the same local
settings/history/status paths as other devices. The provider adds no phone,
Bluetooth, network, app-launch or account request. It does not access message,
contact, notification or photo databases or decode media from the card. Only one
sanitized admission tuple (device key, cache timestamp, level and charger flag)
is retained in memory, never the card or other private content. Older admitted
levels are explicitly last-reported, not current; a cold-start cache older than
three hours cannot seed a level. Disable Phone Link under Device types to stop
its local cache reads.
