"""Halo Battery: battery levels of wireless devices in the Windows system tray.

Supported:
  * Razer (BlackShark V2 Pro headset, mice, Barracuda Pro, etc.): directly over USB/HID, no Synapse
  * Audeze Maxwell (2.4 GHz dongle or USB-C cable)
  * WLmouse (Beast X / Beast X Max / Mini Pro)
  * Logitech (HID++ 2.0 mice, keyboards and headsets: Lightspeed / Unifying / Bolt receivers, G HUB not needed)
  * SteelSeries (Arctis Nova, Arctis 1 / 7 / 9 / Pro Wireless / 7+ headsets, GameBuds, Aerox mice,
    GG not needed)
  * MCHOSE (M7 Ultra and the rest of the 0x5253 family, on the 2.4 GHz receiver)
  * HyperX (Cloud II, Cloud III Wireless and Cloud Flight Wireless), JBL Quantum 910,
    Corsair, Astro A50 Gen 5,
    Keychron, Lofree, Pulsar / ATK / VXE, ASUS ROG / TUF (and ASUS ROG keyboards on the OMNI receiver), G-Wolves,
    LAMZU Maya X, VAXEE, DAREU A950, MCHOSE V9 Pro and AM Infinity 8K mice
  * Finalmouse UltralightX (on its 2.4 GHz dongle)
  * Jabra headsets behind a Link 380 / 390 dongle (Evolve2 and others, Jabra Direct not needed)
  * NVIDIA SHIELD Controller (2017)
  * Xbox-compatible controllers (Windows.Gaming.Input / XInput)
  * PlayStation controllers (DualShock 4, DualSense): directly over USB/HID
  * 8BitDo controllers in D-input mode (Pro 2, Pro 3, SN30 / SF30 Pro), while Steam
    or a game has them in the enhanced mode (never switched by the app, #101)
  * Nintendo Switch Pro Controller and Joy-Con over Bluetooth
  * Bluetooth devices whose battery level Windows knows (enabled from the menu)

Run:   pythonw halo_battery.pyw
Debug: python halo_battery.pyw --probe
"""
from __future__ import annotations

import json
import logging
import os
import subprocess
import sys
import tempfile
import threading
import time
import uuid
from dataclasses import replace
from logging.handlers import RotatingFileHandler
from typing import Callable, Dict, List, Optional, Set

APP_NAME = "HaloBattery"
# Stable registration label for the branded app preference. Explorer also
# caches the initial tooltip; do not reuse the unbranded prototype's label.
TRAY_APP_TIP = "HaloBattery - wireless device batteries"
APP_TITLE = "Halo Battery"
VERSION = "1.18.0"
PRETEND_VERSION = ""             # --pretend-version 1.0.0: test the updater with a built copy
LEGACY_NAME = "BatteryTray"      # the app's previous name (settings and autostart are migrated)

if getattr(sys, "frozen", False):
    BASE_DIR = os.path.dirname(sys.executable)
else:
    BASE_DIR = os.path.dirname(os.path.abspath(__file__))
    # Frozen builds use PyInstaller's module path. Loose sources beside the EXE
    # must not override its bundled packages (for example an older halo/ folder).
    sys.path.insert(0, BASE_DIR)

# Disposable icon work must not initialize profiles, UI, providers or app mutexes.
if "--iconify-worker" in sys.argv[1:]:
    if sys.argv[1:] != ["--iconify-worker"]:
        raise SystemExit(2)
    from halo.iconify_worker import main as _iconify_worker_main
    raise SystemExit(_iconify_worker_main())

# Explicit diagnostics dispatch before profiles, logging, UI or HID imports.
from halo import device_diagnostics as _device_diagnostics
_diagnostic_exit = _device_diagnostics.dispatch(sys.argv[1:])
if _diagnostic_exit is not None:
    raise SystemExit(_diagnostic_exit)

from halo.provider_policy import available_provider_labels, provider_available

APPDATA_DIR = os.environ.get("APPDATA", os.path.expanduser("~"))
PORTABLE_MARKER = "portable.txt"   # next to the app: keep settings and the log in its folder


def _writable(folder: str) -> bool:
    """True if a file can be created in the folder (os.access is not reliable on Windows).

    One exclusive open, not tempfile: on Windows tempfile retries PermissionError while
    os.access says the folder is writable, even when its ACL denies creating files
    (Program Files), and start-up hung in that loop (same fix as updates.can_install)."""
    probe = os.path.join(folder, f".halobattery-write-{uuid.uuid4().hex}.tmp")
    flags = os.O_RDWR | os.O_CREAT | os.O_EXCL | getattr(os, "O_TEMPORARY", 0)
    try:
        fd = os.open(probe, flags, 0o600)
        os.close(fd)
        if os.name != "nt":
            os.unlink(probe)
    except OSError:
        return False
    return True


def startup_retry_due(nothing_shown: bool, seconds_since_start: float) -> bool:
    """True while the app has found no device yet and is still in its start-up window (#214)."""
    return nothing_shown and seconds_since_start < STARTUP_RETRY_WINDOW


def _calculate_data_dir(base_dir: str, appdata_dir: Optional[str] = None):
    """Pick the folder for settings, the log, the history and the diagnostics report.

    Portable mode: with a portable.txt file next to the app, everything stays in the app's
    own folder. Without it, or when that folder cannot be written (e.g. Program Files),
    the data goes to %APPDATA%\\HaloBattery. Returns (portable_mode, data_dir).
    """
    if appdata_dir is None:
        appdata_dir = APPDATA_DIR
    if os.path.exists(os.path.join(base_dir, PORTABLE_MARKER)) and _writable(base_dir):
        return True, base_dir
    return False, os.path.join(appdata_dir, APP_NAME)


def _data_base_dir(argv: List[str]) -> str:
    """The folder whose portable.txt decides where the data goes. The copy that
    finishes an update (--finish-update) runs from %TEMP%, so it uses the folder of the
    app it updates; everything else uses its own folder."""
    if "--finish-update" in argv and "--app-dir" in argv:
        i = argv.index("--app-dir")
        if i + 1 < len(argv) and os.path.isdir(argv[i + 1]):
            return argv[i + 1]
    return BASE_DIR


DATA_BASE_DIR = _data_base_dir(sys.argv)
PORTABLE_REQUESTED = os.path.exists(os.path.join(DATA_BASE_DIR, PORTABLE_MARKER))
PORTABLE, DATA_DIR = _calculate_data_dir(DATA_BASE_DIR)
os.makedirs(DATA_DIR, exist_ok=True)
CONFIG_PATH = os.path.join(DATA_DIR, "config.json")
LOG_PATH = os.path.join(DATA_DIR, "halo_battery.log")
DIAG_PATH = os.path.join(DATA_DIR, "diagnostics.txt")
HISTORY_PATH = os.path.join(DATA_DIR, "history.json")
STATUS_PATH = os.path.join(DATA_DIR, "status.json")

log = logging.getLogger("halo_battery")
log.setLevel(logging.INFO)
_fh = RotatingFileHandler(LOG_PATH, maxBytes=512_000, backupCount=1, encoding="utf-8")
_fh.setFormatter(logging.Formatter("%(asctime)s %(levelname)s %(message)s"))
log.addHandler(_fh)
if PORTABLE_REQUESTED and not PORTABLE:
    log.warning("%s found, but %s cannot be written: settings and the log stay in %s",
                PORTABLE_MARKER, BASE_DIR, DATA_DIR)

from halo.hid_backend import load_hid  # noqa: E402
hid, HID_BACKEND_ERROR = load_hid()
if HID_BACKEND_ERROR:
    log.error("HID support unavailable: %s", HID_BACKEND_ERROR)
try:
    import winsound  # noqa: E402
except ImportError:
    winsound = None
import pystray  # noqa: E402
from pystray import Menu, MenuItem as Item  # noqa: E402

from halo import app_icon, build_info, day_history, device_events, flyout, history, icons, tray_history, updates, whatsnew, winevents  # noqa: E402
from halo import i18n, tray_dpi  # noqa: E402

from providers import hidlist  # noqa: E402
from providers.base import is_coarse_reading  # noqa: E402
from providers import (AmInfinityProvider, AstroProvider, AsusProvider,  # noqa: E402
                       AudezeProvider, BarracudaProvider, BarracudaXProvider, BlackSharkMtkProvider, BluetoothProvider, CorsairProvider,
                       DeviceStatus, DjiProvider, DarmosharkProvider,
                       EightBitDoProvider, PhoneLinkProvider,
                       GWolvesProvider, HyperXAlpha2Provider, HyperXCloud3Provider, HyperXCloud3SProvider,
                       HyperXCloudCoreProvider, HyperXProvider, IoAuroraProvider, JblProvider,
                       JblQuantum350Provider, KeychronProvider, AkgProvider, AlienwareAw920hProvider, AulaA7ProProvider, PsLinkProvider, NuphyProvider, DarkrimProvider, AtkExtraProvider, CrocirisProvider, ScyroxProvider, SemicoProvider, ZebronicsProvider, EvgaProvider, NiceboyProvider, PiaoProvider, PressPlayProvider, LamzuProvider, LofreeProvider,
                       LogitechProvider, LogitechCenturionProvider, LogitechG325Provider,
                       LogitechG435RtkProvider,
                       MchoseProvider, NintendoProvider, NzxtProvider, PlayStationProvider, PulsarProvider,
                       RazerProvider, SteelSeriesEliteProvider, SteelSeriesProvider,
                       VaxeeProvider, WLmouseProvider, XInputProvider, SteamProvider, EndgameWEProvider,
                       AjazzProvider, AtkKeyboardProvider, AtkNearlinkProvider, AttackSharkX66Provider, AttackSharkR11Provider, AulaProvider, AulaF108Provider, DareuProvider,
                       EweadnProvider, EweadnYdxProvider, FinalmouseProvider, HyperXAlphaWirelessProvider, HyperXCloudFlightProvider,
                       InphicProvider, JabraProvider, LamzuAtlantisProvider, MchoseKbProvider, MchoseV9Provider, MonsGeekProvider, RoyuanProvider, RapooProvider, ShieldProvider, SkullcandyProvider, SonyInzoneProvider, AtkN9Provider, TurtleBeachProvider, Endgame4kProvider, PlantronicsProvider, HyperXNgenuityProvider, IRocksProvider, AlienwareProvider, GloriousProvider, Gs3075tProvider, LamzuSinowealthProvider, UrxProvider, WaizowlProvider, KrakenV4Provider, BlackSharkV3XProvider, NinjutsoSoraV3Provider, AkkoS9Provider,
                       RedSquareProvider,
                       MchoseK99Provider,
                       CherryProvider, CoolerMasterProvider, JblHidV3Provider, RoyalKludgeProvider, ZowieProvider, FractalProvider,
                       AresonProvider, FantechProvider, MsiProvider, WraithProvider, ArbiterProvider, MachenikeProvider, MoondropProvider, NinjutsoSprimeProvider,
                       AttackSharkR5Provider, SonyH9IIProvider, HidBatteryProvider,
                       MchoseV9Pro2Provider, VgnProvider,
                       RoccatProvider, MaonoProvider)
from providers.bluetooth import BluetoothWatcher  # noqa: E402
from providers.jbl import PROBE_LISTEN_S as JBL_PROBE_LISTEN_S  # noqa: E402
from providers.bluetooth import NativeBluetoothWatcher  # noqa: E402

BUILD_CHANNEL = build_info.channel(VERSION)


def release_notes() -> dict:
    """Preview builds use their own bundled notes, not an unpublished stable tag."""
    if BUILD_CHANNEL == build_info.PRE_RELEASE:
        return {"version": VERSION, "notes": build_info.preview_notes(),
                "url": f"https://github.com/{updates.REPO}/blob/pre-release/CHANGELOG.md#unreleased", "date": ""}
    try:
        rel = updates.fetch_release(VERSION, VERSION)
        return {"version": rel.version, "notes": rel.notes, "url": rel.url, "date": rel.published}
    except Exception as e:
        log.info("what's new: release notes not available (%s)", e)
        return {"version": VERSION, "notes": "", "url": updates.RELEASES_URL, "date": ""}


# Development-only escape hatch for controlled comparisons; the Windows app
# uses the bounded native transport by default, without a bundle marker.
def native_transport_enabled(argv=None) -> bool:
    argv = sys.argv if argv is None else argv
    return sys.platform == "win32" and "--legacy-native-io" not in argv


def verification_stop_file(argv=None):
    argv = sys.argv if argv is None else argv
    if "--verify-native-io" not in argv:
        return None
    if "--test-stop-file" in argv:
        index = argv.index("--test-stop-file")
        if index + 1 < len(argv):
            return os.path.abspath(argv[index + 1])
    return None


HEADSET_WORDS = ("blackshark", "kraken", "barracuda", "nari", "thresher", "headset",
                 "headphone", "earbud", "buds", "hammerhead", "airpods")

DEFAULTS = {
    "language": "en",   # initial Windows UI detection happens only in App(), never in --probe
    "interval": 60,      # seconds between polls
    "low": 20,           # low battery notification threshold, %
    "full_alert": True,  # notification when a charging device reaches 100 %
    "low_sound": False,  # also play a Windows sound with the low battery alert (#66)
    "notify": True,
    "bluetooth": True,   # Windows Bluetooth devices
    "badges": True,      # device pictogram inside the ring
    "animation": True,   # "breathing" arc while charging
    # icon colour: "auto" follows the Windows theme, or the top menu bar while
    # MyDockFinder is running; "white" / "black" are fixed (tray menu > Icon colour);
    # "windows" / "topbar" force one automatic source (config file only)
    "icon_theme": "auto",
    "update_check": True,   # once a day: is there a newer release on GitHub?
    "update_auto": False,   # explicit opt-in to download, install and restart
    # the Windows 11 style menu (flyout.py); false = the classic Windows menu (config file only)
    "fluent_menu": True,
    # PlayStation controllers over Bluetooth: switch them to the full report to read the
    # battery. Off by default: that mode stays on until the controller is turned off and
    # games that use DirectInput stop seeing the controller (#96)
    "playstation_full_mode": False,
    "disabled_providers": [],     # provider names turned off in Preferences > Device types
    "time_left": True,      # "about N h of use left" in the tooltip (history.py)
    "percent_in_icon": False,  # the level as a number in the ring, instead of the pictogram
    "custom_icons": {},   # device key -> verified locally cached Iconify asset ID
    "ring_style": "thin",  # thin=1 logical px; classic restores the former 1.625 px
    "filled_icons": False,  # global device pictogram style; outline remains the default
    "quiet_fullscreen": True,  # while a game is full screen: hold alerts, poll every 5 min
    "keep_disconnected": False,  # keep a gone device's icon, greyed with its last level, until restart (#151)
    "status_file": False,      # write status.json for Rainmeter, Stream Deck, scripts
}

# Preferences > Device types: provider name -> what the user sees. Windows Bluetooth
# devices keep their own switch ("bluetooth" above), as before.
PROVIDER_LABELS = {
    "endgame_we": "Endgame Gear XM2we",
    "8bitdo": "8BitDo controllers",
    "ajazz": "AJAZZ mice",
    "akko_s9": "Akko Verge S9 Ultra headset",
    "alienware": "Alienware Pro Wireless keyboard",
    "am_infinity": "AM Infinity 8K (Angry Miao)",
    "arbiter": "Arbiter Studio mice",
    "areson": "Areson / Redragon mice",
    "astro": "Astro A50",
    "asus": "ASUS ROG / TUF mice, keyboards and headsets",
    "atk_keyboard": "ATK V75X keyboard",
    "atk_nearlink": "ATK X1 Nearlink mice",
    "audeze": "Audeze Maxwell",
    "aula": "AULA F87 Pro V2C keyboards",
    "aula_f108": "AULA F108 Pro keyboards",
    "barracuda": "Razer Barracuda Pro",
    "barracuda_x": "Razer Barracuda X",
    "blackshark_mtk": "Razer BlackShark V2 HyperSpeed",
    "blackshark_v3x": "Razer BlackShark V3 X HyperSpeed",
    "cherry": "CHERRY MX 3.0S Wireless",
    "corsair": "Corsair headsets",
    "coolermaster": "Cooler Master mice",
    "crociris": "CROCIRIS X7 mice",
    "dji": "DJI Mic Mini 2",
    "akg": "AKG N9 Hybrid",
    "alienware_aw920h": "Alienware AW920H",
    "aula_a7pro": "AULA A7Pro",
    "maono": "MAONO PD200W",
    "pslink": "PULSE Explore",
    "evga": "EVGA X20",
    "niceboy": "Niceboy MW400",
    "piao": "IPI PIAO mice",
    "pressplay": "Press Play ICARUS V2",
    "darmoshark": "Darmoshark N5",
    "dareu": "DAREU mice",
    "eweadn": "EWEADN / 前行者 mice",
    "eweadn_ydx": "EWEADN X23 Pro",
    "fantech": "Fantech Helios Go XD5",
    "finalmouse": "Finalmouse UltralightX",
    "fractal": "Fractal Scape",
    "glorious": "Glorious Model O Wireless",
    "gs3075t": "GANSS GS3075T keyboards",
    "gwolves": "G-Wolves mice",
    "hid_battery": "Other standard-HID devices",
    "hyperx": "HyperX Cloud II Wireless",
    "hyperx_alpha2": "HyperX Cloud Alpha 2",
    "hyperx_alpha_wireless": "HyperX Cloud Alpha Wireless",
    "hyperx_cloud3": "HyperX Cloud III Wireless, Cloud II Core Wireless",
    "hyperx_cloud_core": "HyperX Cloud Core Wireless",
    "hyperx_cloud3s": "HyperX Cloud III S Wireless",
    "hyperx_cloud_flight": "HyperX Cloud Flight Wireless",
    "hyperx_ngenuity": "HyperX Pulsefire mice",
    "inphic": "Inphic / Attack Shark mice",
    "attackshark_r5": "Attack Shark R5 Ultra",
    "io_aurora": "IO Aurora",
    "irocks": "iRocks M31R",
    "kraken_v4": "Razer Kraken V4",
    "jabra": "Jabra headsets (Link 380 / 390 dongle)",
    "jbl": "JBL Quantum",
    "keychron": "Keychron",
    "nuphy": "NuPhy keyboards",
    "darkrim": "DARKRIM SHADOW",
    "atk_extra": "ATK headsets, Z87 and 8K Nano",
    "lamzu": "LAMZU mice",
    "lamzu_sw": "Lamzu Tachi (8K receiver)",
    "machenike": "Machenike L7",
    "mchose_k99": "MCHOSE K99 V3",
    "moondrop": "MOONDROP GM01 Pro",
    "ninjutso_sprime": "Ninjutso / Sprime mice",
    "roccat": "ROCCAT Syn Max Air",
    "scyrox": "Scyrox V12M",
    "semico": "Semico keyboards",
    "zebronics": "Zebronics wireless mouse",
    "royal_kludge": "Royal Kludge MG6 Pro",
    "urx": "URX Core75",
    "waizowl": "Waizowl mice",
    "lofree": "Lofree keyboards, AULA V9 mice",
    "logitech": "Logitech",
    "logitech_g325": "Logitech G325 LIGHTSPEED",
    "logitech_centurion": "Logitech G PRO X 2 LIGHTSPEED",
    "logitech_g435_rtk": "Logitech G435 LIGHTSPEED (046D:0ACB)",
    "mchose": "MCHOSE mice",
    "attackshark_x66": "ATTACKSHARK X66",
    "attackshark_r11": "Attack Shark R11 Ultra",
    "mchose_kb": "MCHOSE keyboards",
    "mchose_v9": "MCHOSE V9 Pro",
    "mchose_v9pro2": "MCHOSE V9 Pro 2",
    "vgn": "VGN OMNISOUND",
    "monsgeek": "MonsGeek keyboards",
    "royuan": "ROYUAN keyboards",
    "msi": "MSI wireless devices",
    "nintendo": "Nintendo Switch controllers",
    "ninjutso_sora_v3": "Ninjutso Sora V3",
    "nzxt": "NZXT mice",
    "endgame_4k": "Endgame Gear 4K mice (XM2w / OP1w)",
    "plantronics": "Plantronics headsets (BT600 adapter)",
    "phone_link": "Phone Link",
    "playstation": "PlayStation controllers",
    "pulsar": "Pulsar / ATK VXE / Redragon mice",
    "rapoo": "Rapoo mice and keyboards",
    "redsquare": "Red Square Alumix TKL keyboard",
    "razer": "Razer mice and headsets",
    "shield": "NVIDIA SHIELD controllers",
    "skullcandy": "Skullcandy headsets",
    "sony_inzone": "Sony INZONE H9 / H5",
    "atk_n9": "ATK N9 Pro headset",
    "sony_h9ii": "Sony INZONE H9 II",
    "steam": "Steam Controller (2025)",
    "steelseries": "SteelSeries",
    "steelseries_elite": "SteelSeries Arctis Nova Elite",
    "turtlebeach": "Turtle Beach headsets",
    "vaxee": "VAXEE mice",
    "wlmouse": "WLmouse",
    "wraith": "Wraith W1",
    "xinput": "Xbox-compatible controllers",
    "zowie": "ZOWIE mice",
}


def make_providers(jbl_listen_first: float = 0.0) -> list:
    # jbl_listen_first: only --probe passes it, so its single poll waits for a JBL level
    return [RazerProvider(), BlackSharkV3XProvider(), AudezeProvider(), WLmouseProvider(), MchoseProvider(),
            HyperXAlpha2Provider(), HyperXCloud3Provider(), HyperXCloudCoreProvider(), HyperXProvider(),
            KeychronProvider(), RoccatProvider(), MaonoProvider(), MchoseV9Pro2Provider(), VgnProvider(), AkgProvider(), AlienwareAw920hProvider(), AulaA7ProProvider(), PsLinkProvider(), NuphyProvider(), DarkrimProvider(), AtkExtraProvider(), CrocirisProvider(), ScyroxProvider(), SemicoProvider(), ZebronicsProvider(), EvgaProvider(), NiceboyProvider(), PiaoProvider(), PressPlayProvider(), PulsarProvider(), AresonProvider(), ArbiterProvider(), FantechProvider(), MsiProvider(), WraithProvider(), MachenikeProvider(), MoondropProvider(), NinjutsoSprimeProvider(),
            JblProvider(listen_first=jbl_listen_first), JblHidV3Provider(), CherryProvider(), CoolerMasterProvider(), RoyalKludgeProvider(), ZowieProvider(), FractalProvider(), LogitechProvider(), SteelSeriesProvider(), XInputProvider(),
            PlayStationProvider(), EightBitDoProvider(), BarracudaProvider(), BarracudaXProvider(), NintendoProvider(),
            AsusProvider(), GWolvesProvider(), AulaProvider(), AulaF108Provider(), LofreeProvider(), AstroProvider(), CorsairProvider(),
            LamzuProvider(), IoAuroraProvider(), VaxeeProvider(), AmInfinityProvider(),
            SteelSeriesEliteProvider(), LogitechCenturionProvider(), LogitechG435RtkProvider(), HyperXCloud3SProvider(), NzxtProvider(),
            SteamProvider(), EndgameWEProvider(), PhoneLinkProvider(),
            MchoseV9Provider(), DareuProvider(), ShieldProvider(), LamzuAtlantisProvider(),
            InphicProvider(), AttackSharkR5Provider(), TurtleBeachProvider(), SkullcandyProvider(), RapooProvider(), AjazzProvider(),
            BlackSharkMtkProvider(),
            IRocksProvider(),
            SonyInzoneProvider(), AtkN9Provider(), SonyH9IIProvider(), AtkNearlinkProvider(), FinalmouseProvider(), AtkKeyboardProvider(), AttackSharkX66Provider(),
            AttackSharkR11Provider(),
            HyperXAlphaWirelessProvider(), JabraProvider(), HyperXCloudFlightProvider(), MonsGeekProvider(), RoyuanProvider(),
            EweadnProvider(), EweadnYdxProvider(), MchoseKbProvider(), Endgame4kProvider(), PlantronicsProvider(), HyperXNgenuityProvider(), AlienwareProvider(), DjiProvider(), DarmosharkProvider(), GloriousProvider(), Gs3075tProvider(), LamzuSinowealthProvider(), UrxProvider(), WaizowlProvider(), MchoseK99Provider(), RedSquareProvider(), KrakenV4Provider(), NinjutsoSoraV3Provider(), AkkoS9Provider(), LogitechG325Provider(), JblQuantum350Provider(),
            # last: it is the fallback for devices no vendor driver above can read
            HidBatteryProvider()]


# ---------------------------------------------------------------- config
def migrate_legacy_config() -> bool:
    """Copy settings from the old %APPDATA%\\BatteryTray folder on the first run."""
    old = os.path.join(APPDATA_DIR, LEGACY_NAME, "config.json")
    if os.path.exists(CONFIG_PATH) or not os.path.exists(old):
        return False
    temporary = None
    try:
        import shutil
        descriptor, temporary = tempfile.mkstemp(prefix=".config-migration-", suffix=".tmp",
                                                dir=os.path.dirname(CONFIG_PATH))
        os.close(descriptor)
        shutil.copyfile(old, temporary)
        with open(temporary, "r+b") as saved:
            os.fsync(saved.fileno())
        # Both operations publish a complete file without replacing settings
        # created by another copy between the existence check and publication.
        if os.name == "nt":
            os.rename(temporary, CONFIG_PATH)
        else:
            os.link(temporary, CONFIG_PATH)
        return True
    except OSError:
        return False
    finally:
        if temporary is not None:
            try:
                os.remove(temporary)
            except OSError:
                pass


LIMITS = {"interval": (5, 3600), "low": (0, 100)}   # a hand-edited value outside is not used
_config_lock = threading.Lock()


def _valid_setting(key: str, value) -> bool:
    """A value from the settings file has the type of its default (and a sane range)."""
    default = DEFAULTS[key]
    if key == "custom_icons":
        return (isinstance(value, dict) and len(value) <= 1024 and
                all(isinstance(k, str) and 0 < len(k) <= 512 and isinstance(v, str) and
                    len(v) == 64 and all(c in "0123456789abcdef" for c in v)
                    for k, v in value.items()))
    if key == "ring_style":
        return isinstance(value, str) and value in ("thin", "classic")
    if key == "language":
        return isinstance(value, str) and value in i18n.LANGUAGES
    if isinstance(default, bool):
        return isinstance(value, bool)
    if isinstance(default, int):
        if isinstance(value, bool) or not isinstance(value, int):
            return False
        lo, hi = LIMITS.get(key, (value, value))
        return lo <= value <= hi
    return isinstance(value, type(default))


def load_config(*, initialize_language: bool = False) -> dict:
    """The defaults, overridden by the settings file. A damaged file (not JSON, or
    not a JSON object) is kept as config.json.bad and the defaults are used; a
    single wrong value (a string for the poll interval, an interval of 0) falls
    back to its default instead of breaking the app. Only application startup
    opts into detecting and persisting a missing language; ordinary reads and
    technical tools have no language initialization side effects."""
    cfg = dict(DEFAULTS)
    try:
        with open(CONFIG_PATH, encoding="utf-8-sig") as f:      # editors may add a BOM
            data = json.load(f)
    except FileNotFoundError:
        data = {}                                # no settings yet
    except OSError:
        return cfg
    except ValueError as e:
        data = e
    if not isinstance(data, dict):
        log.warning("config: %s is damaged (%s), using the defaults", CONFIG_PATH,
                    data if isinstance(data, Exception) else type(data).__name__)
        try:
            os.replace(CONFIG_PATH, CONFIG_PATH + ".bad")
        except OSError:
            return cfg                           # never overwrite an unpreserved damaged file
        data = {}                                # startup initializes language after recovery
    for key, value in data.items():
        if key in DEFAULTS and not _valid_setting(key, value):
            log.warning("config: ignoring %s=%r, using %r", key, value, DEFAULTS[key])
            continue
        cfg[key] = value
    if initialize_language and "language" not in data:
        cfg["language"] = i18n.detect_language()
        save_config(cfg)                          # remember it before the first tray icon
    return cfg


def save_config(cfg: dict) -> bool:
    """Write the settings to a temporary file first and then swap it in, so a crash
    or a full disk in the middle of writing cannot leave half a file behind."""
    tmp = CONFIG_PATH + ".tmp"
    with _config_lock:                           # the menu and the update check both save
        try:
            text = json.dumps(cfg, ensure_ascii=False, indent=2)
            with open(tmp, "w", encoding="utf-8") as f:
                f.write(text)
                f.flush()
                os.fsync(f.fileno())
            os.replace(tmp, CONFIG_PATH)
            return True
        except (OSError, TypeError, ValueError, RuntimeError) as e:
            log.warning("save_config: %s", e)
            try:
                os.remove(tmp)
            except OSError:
                pass
            return False


# ------------------------------------------------------------ status file
def write_json(path: str, data: dict) -> None:
    """Write to a temporary file and swap it in, so a reader (Rainmeter reads the
    status file every few seconds) never sees half a file."""
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
    os.replace(tmp, path)


def remove_status_file() -> None:
    try:
        os.remove(STATUS_PATH)
    except OSError:
        pass


# ------------------------------------------------------------- autostart
RUN_KEY = r"Software\Microsoft\Windows\CurrentVersion\Run"


def _launch_command() -> str:
    if getattr(sys, "frozen", False):
        return f'"{sys.executable}"'
    exe = sys.executable
    pyw = os.path.join(os.path.dirname(exe), "pythonw.exe")
    if os.path.exists(pyw):
        exe = pyw
    return f'"{exe}" "{os.path.abspath(__file__)}"'


def running_from_temp() -> bool:
    """True when this copy runs from a temporary folder: opened straight from the
    ZIP in Explorer or WinRAR, which unpack it into %TEMP% and delete it later.
    "Start with Windows" must not point there - after the next reboot the entry
    would lead nowhere."""
    me = sys.executable if getattr(sys, "frozen", False) else os.path.abspath(__file__)
    me = os.path.normcase(os.path.abspath(me))
    temps = {tempfile.gettempdir(), os.environ.get("TEMP", ""), os.environ.get("TMP", "")}
    for d in temps:
        if d:
            d = os.path.normcase(os.path.abspath(d)).rstrip("\\/")
            if me.startswith(d + os.sep):
                return True
    return False


# The texts of the app's notifications.
def low_battery_text(name: str, level: Optional[int], approx: bool, *, language: str = "en") -> str:
    key = "notification.low_approx" if approx else "notification.low"
    return i18n.translate(key, language=language, name=name, level=level)


def fully_charged_text(name: str, *, language: str = "en") -> str:
    return i18n.translate("notification.full", language=language, name=name)


def update_text(latest: str, install: bool = True, *, language: str = "en") -> str:
    key = "notification.update_install" if install else "notification.update"
    return i18n.translate(key, language=language, version=latest)


def update_item_text(latest: str, install: bool, progress: Optional[int] = None,
                     *, language: str = "en", status: str = "") -> str:
    if status in ("waiting", "installing"):
        return i18n.translate("settings.update_" + status, language=language)
    if progress is not None:
        return i18n.translate("menu.downloading", language=language, version=latest, progress=progress)
    key = "menu.install_update" if install else "menu.download"
    return i18n.translate(key, language=language, version=latest)


# Windows titles a notification with the app that sent it. Without an id of its own the
# process is "Python" (pythonw.exe) - that is what the notifications said. The id is set
# for the process at start-up and registered under HKCU with the name (and icon) to show
# in the notification header; nothing needs admin rights.
APP_ID = "HaloBattery"
APP_ID_NAME = "HaloBattery"
APP_ID_KEY = "Software\\Classes\\AppUserModelId\\" + APP_ID
APP_ICON_PATH = os.path.join(DATA_DIR, "notification_icon.png")


def app_icon_png(path: str) -> bool:
    """The app icon (the same drawing as halo.ico) as a PNG for the notification header."""
    try:
        os.makedirs(os.path.dirname(path), exist_ok=True)
        app_icon.render(64).save(path)
        return True
    except Exception as e:
        log.warning("notification icon: %s", e)
        return False


def set_app_id() -> None:
    """Name the notifications "HaloBattery" instead of "Python"."""
    if sys.platform != "win32":
        return
    try:
        import winreg
        with winreg.CreateKey(winreg.HKEY_CURRENT_USER, APP_ID_KEY) as k:
            winreg.SetValueEx(k, "DisplayName", 0, winreg.REG_SZ, APP_ID_NAME)
            if app_icon_png(APP_ICON_PATH):
                winreg.SetValueEx(k, "IconUri", 0, winreg.REG_SZ, APP_ICON_PATH)
    except OSError as e:
        log.warning("app id registration: %s", e)
    try:
        import ctypes
        ctypes.windll.shell32.SetCurrentProcessExplicitAppUserModelID(APP_ID)
    except (OSError, AttributeError) as e:
        log.warning("app id: %s", e)


TEMP_AUTOSTART_TEXT = i18n.translate("notification.temp_autostart")


def autostart_enabled() -> bool:
    if sys.platform != "win32":
        return False
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY) as k:
            winreg.QueryValueEx(k, APP_NAME)
            return True
    except OSError:
        return False


def set_autostart(on: bool) -> bool:
    """Turn "Start with Windows" on or off. Returns False when it was not turned on
    because this copy runs from a temporary folder."""
    if sys.platform != "win32":
        return True
    if on and running_from_temp():
        log.warning("autostart: not set, running from a temporary folder (%s)", _launch_command())
        return False
    import winreg
    with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0, winreg.KEY_SET_VALUE) as k:
        if on:
            winreg.SetValueEx(k, APP_NAME, 0, winreg.REG_SZ, _launch_command())
        else:
            try:
                winreg.DeleteValue(k, APP_NAME)
            except FileNotFoundError:
                pass
    return True


def migrate_legacy_autostart() -> bool:
    """Replace the old "BatteryTray" autostart entry with the new name and path."""
    if sys.platform != "win32" or running_from_temp():
        return False
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY, 0,
                            winreg.KEY_QUERY_VALUE | winreg.KEY_SET_VALUE) as k:
            try:
                winreg.QueryValueEx(k, LEGACY_NAME)
            except FileNotFoundError:
                return False
            # Preserve an existing current entry, including a portable copy's
            # path. Only retire the old entry once its replacement is durable.
            try:
                winreg.QueryValueEx(k, APP_NAME)
            except FileNotFoundError:
                if not set_autostart(True):
                    return False
            winreg.DeleteValue(k, LEGACY_NAME)
        return True
    except OSError as e:
        log.warning("autostart migration: %s", e)
        return False


def refresh_autostart() -> bool:
    """If "Start with Windows" is on but points at another copy of the app
    (e.g. the old single HaloBattery.exe after moving to the folder build),
    point it at the copy that is running now. Only for the built .exe, and never
    at a copy in a temporary folder."""
    if sys.platform != "win32" or not getattr(sys, "frozen", False) or running_from_temp():
        return False
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, RUN_KEY) as k:
            current, _ = winreg.QueryValueEx(k, APP_NAME)
    except OSError:
        return False                         # autostart is off: leave it off
    if str(current).strip().lower() == _launch_command().lower():
        return False
    try:
        return set_autostart(True)
    except OSError as e:
        log.warning("autostart refresh: %s", e)
        return False


# Written by the installer (installer/HaloBattery.iss, AppId + "_is1").
UNINSTALL_KEY = (r"Software\Microsoft\Windows\CurrentVersion\Uninstall"
                 r"\{1E3A3904-9F39-4150-82EA-25D23968E2D6}_is1")


def sync_installed_version(app_dir: str = BASE_DIR, version: str = VERSION) -> bool:
    """After an in-app update, show the new version in Settings > Apps. Only when this
    copy is the one the installer put there; a portable copy leaves the entry alone."""
    if sys.platform != "win32" or not getattr(sys, "frozen", False) or PRETEND_VERSION:
        return False
    import winreg
    try:
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, UNINSTALL_KEY, 0,
                            winreg.KEY_QUERY_VALUE | winreg.KEY_SET_VALUE) as k:
            where, _ = winreg.QueryValueEx(k, "InstallLocation")
            if os.path.normcase(os.path.abspath(str(where))) != os.path.normcase(os.path.abspath(app_dir)):
                return False
            try:
                shown, _ = winreg.QueryValueEx(k, "DisplayVersion")
            except OSError:
                shown = ""
            if shown == version:
                return False
            winreg.SetValueEx(k, "DisplayVersion", 0, winreg.REG_SZ, version)
            return True
    except OSError:
        return False                         # not installed by setup


# Keep the app's named-object handle alive, just like probes and diagnostics.
_app_instance_guard = None


def single_instance() -> bool:
    global _app_instance_guard
    if sys.platform != "win32":
        return True
    if _app_instance_guard is not None:
        return True
    from halo.diagnostic_guard import InstanceGuard
    try:
        guard = InstanceGuard()
        if not guard.acquire():
            if not guard.close():
                log.error("startup: instance guard cleanup incomplete")
            return False
    except (OSError, AttributeError):
        # No exception text: native errors may contain local paths. A missing
        # console must not turn an unavailable lease into permission to start.
        log.error("startup: exclusive device access unavailable")
        return False
    _app_instance_guard = guard
    return True


# SHQueryUserNotificationState: what Windows itself uses to hold back notifications.
# 2 = a full-screen app (a borderless game too), 3 = a Direct3D exclusive full-screen
# game, 4 = presentation mode. 5 = normal; 1, 6 and 7 are not about the screen.
QUNS_FULLSCREEN = (2, 3, 4)
QUIET_INTERVAL = 300       # s between polls while a game is full screen
# Right after start-up (logon, or a boot with Windows Fast Startup) receivers can still be
# waking up when the first poll runs. While nothing has been found yet, poll again every
# STARTUP_RETRY_INTERVAL s during the first STARTUP_RETRY_WINDOW s instead of waiting the
# whole poll interval (#214).
STARTUP_RETRY_INTERVAL = 10
STARTUP_RETRY_WINDOW = 90
INPUT_WAKE_GAP = 5          # s between input-driven re-reads of a greyed (asleep)
                            # device: the first input re-reads it at once, and while
                            # input keeps coming (touchpad, typing) a poll every few
                            # seconds still sees the device wake (see wait_next, #87)


def fullscreen_app_running() -> bool:
    if sys.platform != "win32":
        return False
    import ctypes
    state = ctypes.c_int(0)
    try:
        if ctypes.windll.shell32.SHQueryUserNotificationState(ctypes.byref(state)) != 0:
            return False
    except (AttributeError, OSError):
        return False
    return state.value in QUNS_FULLSCREEN


# ------------------------------------------------------------- tray icons
WM_RBUTTONUP = 0x0205
WM_LBUTTONUP = 0x0202
WM_LBUTTONDBLCLK = 0x0203
WM_QUERYENDSESSION = 0x0011
WM_ENDSESSION = 0x0016
ICON_HANDLE_CACHE = 128    # bounded handles per tray icon; fits a full 90-frame charging cycle
IDLE_KEY = "HaloBattery:idle"   # the "no devices found" icon's id
_tray_classes: Dict[type, type] = {}


def icon_uid(key: str) -> int:
    """One persistent Windows preference for this app's distinct owner windows.

    Shell_NotifyIcon identifies a live icon by (hWnd, uID). pystray gives every
    device its own hWnd, so they can share uID without sharing callbacks or
    images. Explorer remembers the executable path and uID; using one value
    avoids another Windows Settings row for every device/reconnection.
    https://learn.microsoft.com/windows/win32/api/shellapi/ns-shellapi-notifyicondataw
    """
    return tray_history.MASTER_UID


def _destroy_handles(cache: dict) -> None:
    handles = [h for _img, h in cache.values()]
    cache.clear()
    if sys.platform == "win32":
        for h in handles:
            try:
                tray_dpi.destroy_icon_handle(h)
            except Exception:
                pass


def _make_tray_class(base: type) -> type:
    class TrayIcon(base):
        """pystray's icon with shared identity, branding and cached image handles,
        which are the same in pystray 0.19.0 - 0.19.5 (the Windows backend):

        * every owner window uses the stable app-wide icon_uid(key);
        * the icon handle of every image is kept. pystray writes each new image to a
          temporary .ico file and loads it back, so the charging animation wrote
          a file for every charging frame, which a disk and an antivirus notice
          (#61). A full 90-frame cycle is loaded once and then reused."""

        def __init__(self, *args, **kwargs):
            # Explorer's window thread can restore an icon during an app-thread
            # DPI swap. Keep handle loading, notification and disposal atomic.
            self._hb_handle_lock = threading.RLock()
            self._hb_handles_closed = False
            self._hb_brand_icon_handle = None
            self._hb_pending_brand_restore = False
            super().__init__(*args, **kwargs)

        def _update_icon(self):
            with self._hb_handle_lock:
                if self._hb_handles_closed:
                    return None
                self._icon_valid = False
                if sys.platform == "win32" and not getattr(self, "_visible", True):
                    # pystray normally MODIFYs before its first ADD. There is no
                    # shell entry yet; prepare the handle and let _show add it.
                    self._release_icon()
                    self._assert_icon_handle()
                    return None
                return super()._update_icon()

        def _show(self):
            with self._hb_handle_lock:
                if self._hb_handles_closed:
                    return None
                self._icon_valid = False
                result = super()._show()
                self._icon_valid = True
                return result

        def _hide(self):
            with self._hb_handle_lock:
                # DELETE must follow any in-flight Explorer ADD, including stop.
                return super()._hide()

        def _message(self, code, flags, **kwargs):
            uid = getattr(self, "_hb_uid", None)
            if uid is None or sys.platform != "win32":
                return super()._message(code, flags, **kwargs)
            import ctypes
            from pystray._util import win32
            if code == win32.NIM_ADD and self._hb_pending_brand_restore:
                # A failed MODIFY and failed compensating DELETE can leave a
                # registered icon that pystray still considers invisible. Repair
                # it first, rather than retrying ADD forever against that HWND.
                try:
                    self._message(win32.NIM_MODIFY, flags, **kwargs)
                except OSError:
                    self._message(win32.NIM_DELETE, 0)
                else:
                    self._hb_pending_brand_restore = False
                    return True
            actual_tip = kwargs.get("szTip") if code == win32.NIM_ADD else None
            registration_tip = TRAY_APP_TIP if getattr(self, "_hb_branding", False) else APP_NAME
            actual_icon = None
            if (code == win32.NIM_ADD and flags & win32.NIF_ICON
                    and getattr(self, "_hb_branding", False)):
                brand = self._brand_icon_handle()
                if brand:
                    actual_icon = kwargs.get("hIcon")
                    kwargs["hIcon"] = brand
            if actual_tip is not None:
                # Keep the persisted preference app-wide; the live tooltip is
                # restored immediately after ADD and remains device-specific.
                kwargs["szTip"] = registration_tip
            succeeded = win32.Shell_NotifyIcon(code, win32.NOTIFYICONDATAW(
                cbSize=ctypes.sizeof(win32.NOTIFYICONDATAW),
                hWnd=self._hwnd,
                uID=uid,
                uFlags=flags,
                **kwargs))
            if not succeeded and (code == win32.NIM_ADD or
                                  (code == win32.NIM_MODIFY and flags & win32.NIF_ICON)):
                # Keep pystray's best-effort tooltip/balloon updates. Only failed
                # image swaps need retrying; GetLastError is not reliable here.
                raise OSError(f"Shell_NotifyIcon failed (operation={code}, uid={uid})")
            if succeeded and code == win32.NIM_DELETE:
                self._hb_pending_brand_restore = False
            if succeeded and code == win32.NIM_ADD:
                self._hb_pending_brand_restore = actual_icon is not None
                live_flags, live = 0, {}
                if actual_icon is not None:
                    live_flags |= win32.NIF_ICON
                    live["hIcon"] = actual_icon
                if actual_tip and actual_tip != registration_tip:
                    live_flags |= win32.NIF_TIP
                    live["szTip"] = actual_tip
                if live_flags:
                    try:
                        self._message(win32.NIM_MODIFY, live_flags, **live)
                    except OSError:
                        # ADD was accepted but pystray has not marked it visible.
                        # Roll it back so the next attempt can ADD cleanly.
                        self._message(win32.NIM_DELETE, 0)
                        raise
                self._hb_pending_brand_restore = False
            return succeeded

        def _brand_icon_handle(self):
            # Explorer caches the first registered artwork for this executable's
            # shared Settings row. Device frames/animation stay separate and are
            # restored immediately in the same native transaction.
            if not self._hb_brand_icon_handle:
                try:
                    self._hb_brand_icon_handle = tray_dpi.load_icon_handle(app_icon.render(32))
                except (OSError, ValueError) as error:
                    log.warning("tray application logo: %s", error)
                    self._hb_branding = False
            return self._hb_brand_icon_handle

        def _assert_icon_handle(self):
            with self._hb_handle_lock:
                cache = getattr(self, "_hb_handles", None)
                if cache is None or self._icon_handle:
                    return super()._assert_icon_handle()
                img = self.icon
                hit = cache.get(id(img))
                if hit is not None and hit[0] is img:     # the cache holds img, so its id is not reused
                    self._icon_handle = hit[1]
                    return None
                if sys.platform == "win32":
                    self._icon_handle = tray_dpi.load_icon_handle(img)
                else:
                    super()._assert_icon_handle()
                if self._icon_handle:
                    if len(cache) >= ICON_HANDLE_CACHE:
                        _destroy_handles(cache)           # the handle just loaded is not among them
                    cache[id(img)] = (img, self._icon_handle)
                return None

        def _release_icon(self):
            with self._hb_handle_lock:
                if getattr(self, "_hb_handles", None) is None:
                    return super()._release_icon()
                self._icon_handle = None                  # the handle stays in the cache
                return None

        def _on_notify(self, wparam, lparam):
            # a right-click opens the Windows 11 style menu (flyout.py); the classic
            # menu is pystray's own and is still there when the flyout cannot open
            host = getattr(self, "_hb_flyout", None)
            if host is not None and lparam == WM_RBUTTONUP and self.menu:
                try:
                    if host.show(self.menu, self):
                        return None
                except Exception as e:
                    log.warning("menu: %s", e)
            return super()._on_notify(wparam, lparam)

        def discard_cached_handles(self) -> None:
            """After a successful DPI swap, retain only the currently loaded HICON."""
            with self._hb_handle_lock:
                cache = getattr(self, "_hb_handles", None)
                if cache:
                    stale = {k: v for k, v in cache.items() if v[1] != self._icon_handle}
                    for k in stale:
                        del cache[k]
                    _destroy_handles(stale)

        def forget_handles(self) -> None:
            """Free cached handles and reject late Explorer restores during stop."""
            with self._hb_handle_lock:
                self._hb_handles_closed = True
                cache = getattr(self, "_hb_handles", None)
                if cache:
                    _destroy_handles(cache)
                if self._hb_brand_icon_handle:
                    tray_dpi.destroy_icon_handle(self._hb_brand_icon_handle)
                    self._hb_brand_icon_handle = None
                self._icon_handle = None

    return TrayIcon


def _pystray_known() -> bool:
    """True for the pystray versions whose private methods TrayIcon overrides (0.19.x).
    A newer pystray gets its plain icon, which works as before 1.12.0."""
    try:
        from pystray import _info
        return tuple(_info.__version__[:2]) == (0, 19)
    except Exception:
        return False


def tray_icon(key: str, *args, **kwargs):
    """A pystray icon with a stable id and cached icon handles (TrayIcon above).
    The class is made from whatever pystray.Icon is at the time of the call."""
    base = pystray.Icon
    if sys.platform == "win32" and not _pystray_known():
        return base(*args, **kwargs)
    cls = _tray_classes.get(base)
    if cls is None:
        cls = _tray_classes[base] = _make_tray_class(base)
    ic = cls(*args, **kwargs)
    ic._hb_uid = icon_uid(key)
    # Branding belongs to this application's EXE, never to a shared Python
    # interpreter used by developer scripts or unrelated programs.
    ic._hb_branding = bool(getattr(sys, "frozen", False))
    ic._hb_handles = {}
    handlers = getattr(ic, "_message_handlers", None)
    if handlers is not None:
        # pystray's window procedure answers every message it has no handler for with 0, and
        # 0 to WM_QUERYENDSESSION means "do not end the session": the icon vetoed every
        # shutdown, log-off and restart until Windows gave up on it (#242)
        handlers.setdefault(WM_QUERYENDSESSION, lambda wparam, lparam: 1)
    return ic


def connect_session_end(icon, callback) -> None:
    """Persist synchronously on ENDSESSION; QUERY never performs cleanup.

    https://learn.microsoft.com/windows/win32/shutdown/wm-queryendsession
    https://learn.microsoft.com/windows/win32/shutdown/wm-endsession
    """
    handlers = getattr(icon, "_message_handlers", None)
    if sys.platform != "win32" or handlers is None:
        return
    handlers[WM_QUERYENDSESSION] = lambda wparam, lparam: 1
    def end_session(wparam, lparam):
        if wparam:
            log.info("shutdown: Windows session end requested (flags %#x)", lparam)
            callback()
        return 0
    handlers[WM_ENDSESSION] = end_session


def tray_icon_rect(icon):
    """Physical bounds of this exact shell icon, including the overflow tray.

    https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shell_notifyicongetrect
    """
    import ctypes
    from ctypes import wintypes
    try:
        class Identity(ctypes.Structure):
            _fields_ = [("size", wintypes.DWORD), ("hwnd", ctypes.c_void_p),
                        ("uid", wintypes.UINT), ("guid", ctypes.c_byte * 16)]
        identity = Identity(ctypes.sizeof(Identity), getattr(icon, "_hwnd", None),
                            getattr(icon, "_hb_uid", 0))
        shell = ctypes.WinDLL("shell32", use_last_error=True)
        shell.Shell_NotifyIconGetRect.argtypes = [ctypes.POINTER(Identity), ctypes.POINTER(wintypes.RECT)]
        shell.Shell_NotifyIconGetRect.restype = ctypes.c_long
        bounds = wintypes.RECT()
        if shell.Shell_NotifyIconGetRect(ctypes.byref(identity), ctypes.byref(bounds)) == 0:
            if bounds.right > bounds.left and bounds.bottom > bounds.top:
                return (bounds.left, bounds.top, bounds.right, bounds.bottom)
    except (AttributeError, OSError):
        pass
    return None


def connect_settings_click(icon, callback, single=None) -> None:
    """Add double-click activation without replacing pystray's menu handling.

    The shell may report either DBLCLK or two button releases (pystray's hidden
    window has class style 0). Consume single releases so Refresh is explicit.
    """
    handlers = getattr(icon, "_message_handlers", None)
    if handlers is None or sys.platform != "win32":
        return
    try:
        from pystray._util import win32
        notify_message = win32.WM_NOTIFY
    except (ImportError, AttributeError):
        # A future backend can retain the menu's Settings default action.
        return
    original = handlers.get(notify_message)
    if original is None:
        return
    if single is not None:
        # A window timer runs on this icon's existing native message pump, never
        # a new Python timer thread or the Tk/Settings companion.
        import ctypes
        from halo.tray_click import ClickSequence
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        user32.SetTimer.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint, ctypes.c_void_p]
        user32.SetTimer.restype = ctypes.c_size_t
        user32.KillTimer.argtypes = [ctypes.c_void_p, ctypes.c_size_t]
        user32.KillTimer.restype = ctypes.c_int
        timer_id = 0x484244
        interval = user32.GetDoubleClickTime()
        sequence = ClickSequence(single, callback,
                                 lambda: user32.SetTimer(icon._hwnd, timer_id, interval, None),
                                 lambda: user32.KillTimer(icon._hwnd, timer_id), interval / 1000.0)
        previous_timer = handlers.get(0x0113)
        previous_stop = handlers.get(win32.WM_STOP)

        def timer(wparam, lparam):
            if wparam == timer_id:
                sequence.expire()
            elif previous_timer:
                return previous_timer(wparam, lparam)
            return 0

        def stop(wparam, lparam):
            sequence.clear()
            if previous_stop:
                return previous_stop(wparam, lparam)
            return 0

        def notify(wparam, lparam):
            if lparam == WM_LBUTTONDBLCLK:
                sequence.double_click()
            elif lparam == WM_LBUTTONUP:
                # Capture before the double-click delay: overflow may retract
                # and the pointer may move before a single click is committed.
                if not sequence.suppress_release and not sequence.pending:
                    icon._hb_day_anchor = tray_icon_rect(icon)
                sequence.release(time.monotonic())
            else:
                if lparam == WM_RBUTTONUP:
                    sequence.clear()
                    close = getattr(icon, "_hb_close_day", None)
                    if close:
                        close()
                return original(wparam, lparam)
            return None

        handlers[0x0113], handlers[win32.WM_STOP], handlers[notify_message] = timer, stop, notify
        return
    last_up = None
    suppress_up = False

    def clicked(wparam, lparam):
        nonlocal last_up, suppress_up
        if lparam == WM_LBUTTONDBLCLK:
            last_up, suppress_up = None, True
            callback()
            return None
        if lparam == WM_LBUTTONUP:
            if suppress_up:
                suppress_up = False
                return None
            now = time.monotonic()
            import ctypes
            interval = ctypes.windll.user32.GetDoubleClickTime() / 1000.0
            if last_up is not None and now - last_up <= interval:
                last_up = None
                callback()
            else:
                last_up = now
            return None
        return original(wparam, lparam)

    handlers[notify_message] = clicked


# ------------------------------------------------------------ formatting
# a device that reports its own kind wins; otherwise the name decides. " mic" catches
# "DJI Mic Mini 2 TX1" without dragging in names that merely contain the letters.
MIC_WORDS = ("microphone", " mic", "mic ")


def badge_for(st: DeviceStatus) -> str:
    if st.kind in ("headset", "mouse", "gamepad", "keyboard", "microphone",
                   "speaker", "webcam", "health", "smart_home",
                   "watch", "display", "tracker", "phone"):   # from the device
        return st.kind
    n = st.name.lower()
    if any(w in n for w in MIC_WORDS):
        return "microphone"
    if any(w in n for w in HEADSET_WORDS):
        return "headset"
    if st.source == "playstation":
        return "dualsense" if "dualsense" in n else "dualshock"
    if st.source == "xinput":
        return "gamepad"
    if st.source == "bluetooth":
        return "bluetooth"
    return "mouse"


# the pictograms a user can pick for one device ("Icon" in its menu); "" = automatic
PICTOGRAM_CHOICES = (("", "Automatic"), ("mouse", "Mouse"), ("keyboard", "Keyboard"),
                     ("microphone", "Microphone"), ("speaker", "Speaker"), ("webcam", "Webcam"),
                     ("health", "Health device"), ("smart_home", "Smart home"),
                     ("watch", "Smartwatch"), ("display", "Display / TV"), ("tracker", "Tag / Tracker"),
                     ("phone", "Phone / tablet"), ("headset", "Headset"), ("gamepad", "Controller"), ("bluetooth", "Bluetooth"))

CONTROLLER_BRANDS = ("default", "xbox", "playstation", "nintendo")
CONTROLLER_PICTOGRAMS = ("gamepad", "dualshock", "dualsense")

GAMEPAD_WORDS = ("controller", "gamepad", "joystick", "joy-con")


def dedupe_controllers(results: List[DeviceStatus], bt: List[DeviceStatus]) -> List[DeviceStatus]:
    """A controller connected over Bluetooth is seen twice: by the controller
    provider and as a Bluetooth device. Windows' own Bluetooth battery value is
    the one shown in Settings, so the controller provider's entry is dropped."""
    bt_pads = [s for s in bt if s.online and not s.polling_stale and
               (s.kind == "gamepad" or any(w in s.name.lower() for w in GAMEPAD_WORDS))]
    if not bt_pads:
        return results
    families = {f for f in (device_family(s.name) for s in bt_pads) if f}
    out: List[DeviceStatus] = []
    for s in results:
        if s.source != "xinput":
            out.append(s)
            continue
        if s.via == "bluetooth":
            log.info("[XInput] %s is connected over Bluetooth and shown as a Bluetooth device", s.name)
            continue
        # The provider only knows the transport when the device paths say so, and they do not
        # always: an Xbox Wireless Controller over Bluetooth can come back without the service
        # guid in its path, and Windows.Gaming.Input's unusable report for it (remain=100
        # against full=1000, i.e. 10%) then sat next to the correct Bluetooth value as a second
        # icon. A Bluetooth gamepad of the same device family is the same device. Compared
        # exactly, not as a substring, so the "Xbox controller 1"/"Xbox controller 2" names of
        # two controllers cannot collapse into one icon.
        fam = device_family(s.name)
        if fam and fam in families:
            log.info("[XInput] %s: the Bluetooth reading of the same controller is shown instead", s.name)
            continue
        out.append(s)
    return out


# Words that describe how a device is connected or what shape it is, rather than which
# device it is. The two dedupe helpers pick opposite winners on purpose: for a
# controller over Bluetooth, Windows' own value is the one Settings shows and the
# controller provider's is wrong (see above), while a headset read over HID carries its
# own charging state and the Bluetooth copy of it lags a percent behind.
_TRANSPORT_WORDS = frozenset((
    "bt", "ble", "bluetooth", "wireless", "dongle", "receiver", "headset", "usb",
))


def device_family(name: str) -> str:
    """A device name reduced to what identifies the device, not the connection.

    "Audeze Maxwell", "Audeze Maxwell Headset" and "Audeze Maxwell BT" are one headset
    seen over three connections and have to come out equal.
    """
    words = "".join(c if c.isalnum() else " " for c in (name or "").lower()).split()
    return " ".join(w for w in words if w not in _TRANSPORT_WORDS)


def level_in_range(level) -> bool:
    """A battery level is a number from 0 to 100. True and False are not levels."""
    return (isinstance(level, (int, float)) and not isinstance(level, bool)
            and 0 <= level <= 100)


_refused_levels: Dict[str, str] = {}   # device key -> the refused value, so it is logged once


def refuse_bad_levels(results: List[DeviceStatus]) -> List[DeviceStatus]:
    """The last check before a reading can reach an icon, the history or an alert.

    Each provider validates its own replies, but a missed check there showed a wrong
    percentage as if it were real. A level that is not a number from 0 to 100 is
    refused here for every provider: the device keeps its icon with the level unknown,
    which is what a provider reports when it has no reading. Logged once per device and
    value, not on every poll.

    DeviceStatus.level is a whole number. A fraction inside the range is a real reading,
    so it is rounded to the nearest percent instead of refused."""
    out: List[DeviceStatus] = []
    for st in results:
        if st.level is None or level_in_range(st.level):
            _refused_levels.pop(st.key, None)
            if isinstance(st.level, float):
                st = replace(st, level=int(round(st.level)))
            out.append(st)
            continue
        if _refused_levels.get(st.key) != repr(st.level):   # repr: NaN is not equal to itself
            _refused_levels[st.key] = repr(st.level)
            log.warning("%s (%s): level %r is not 0-100, refused", st.name, st.key, st.level)
        out.append(replace(st, level=None, approx="", ui_message="", ui_params={}))
    return out


def drop_bluetooth_duplicates(results: List[DeviceStatus],
                              logged: Set[str]) -> List[DeviceStatus]:
    """One icon per device, not one per transport.

    A device that is read over HID is also visible to Windows' own Bluetooth battery
    API once it is paired: a Maxwell reports the same level over the USB-C endpoint and
    over Bluetooth at the same time, which put a second icon in the tray next to the
    live one. The HID reading wins here - it is the device's own protocol and it
    carries the charging state - so the Bluetooth copy is dropped and said so once per
    device rather than every poll. A device HID cannot see (Bluetooth only, nothing
    plugged in) keeps its Bluetooth icon, which is how a headset used purely over
    Bluetooth is covered at all: the vendor collection the provider needs does not
    exist over Bluetooth.
    """
    # controllers are left to dedupe_controllers(): for them the Bluetooth value wins.
    # Only a live HID reading counts: a receiver whose device is not linked (no level)
    # or a greyed-out last value (not online) means the device is elsewhere, often on
    # Bluetooth right now, and dropping that live copy left only the grey icon
    hid = [device_family(st.name) for st in results
           if not st.key.startswith("bt:") and st.source not in ("bluetooth", "xinput")
           and st.online and not st.polling_stale and st.level is not None]
    live_pads = [device_family(st.name) for st in results if st.source == "xinput"
                 and st.online and not st.polling_stale]
    kept: List[DeviceStatus] = []
    for st in results:
        if st.key.startswith("bt:") or st.source == "bluetooth":
            fam = device_family(st.name)
            # both sides need a name long enough to be a device rather than a fragment:
            # a short HID family ("razer", "g pro") used to match inside an unrelated
            # longer Bluetooth name ("razer barracuda pro", "logitech g pro x") and
            # drop that device's icon
            duplicate = bool(fam) and any(
                fam == h or (min(len(fam), len(h)) >= 6 and (fam in h or h in fam))
                for h in (hid + live_pads if st.polling_stale else hid))
            if duplicate:
                if st.key not in logged:
                    logged.add(st.key)
                    log.info("[Bluetooth] %s is already read over HID, the "
                             "Bluetooth copy is not shown", st.name)
                continue
            logged.discard(st.key)
        kept.append(st)
    return kept


def drop_hid_battery_duplicates(results: List[DeviceStatus],
                                logged: Set[str]) -> List[DeviceStatus]:
    """A vendor reading beats the standard-HID fallback for the same device.

    The fallback reads collections whose own top-level usage is a battery level. A
    vendor driver can read the same physical device through a different collection,
    which would otherwise put two icons in the tray; the device family name ties
    them together, exactly as it does for Bluetooth copies. A fallback reading stays
    when no vendor provider reports the device at all, which is the case it exists for.
    """
    vendors = [device_family(st.name) for st in results
               if st.source != "hid_battery" and st.level is not None]
    kept: List[DeviceStatus] = []
    for st in results:
        if st.source == "hid_battery":
            fam = device_family(st.name)
            # both sides need enough of a name to be a device, not a fragment
            duplicate = bool(fam) and any(
                fam == v or (min(len(fam), len(v)) >= 6 and (fam in v or v in fam))
                for v in vendors)
            if duplicate:
                if st.key not in logged:
                    logged.add(st.key)
                    log.info("[HID] %s is read by its own driver, the standard-HID "
                             "copy is not shown", st.name)
                continue
            logged.discard(st.key)
        kept.append(st)
    return kept


try:                             # Win32 only; harmless to define elsewhere
    import ctypes as _ctypes

    class LASTINPUTINFO(_ctypes.Structure):
        """Defined once: this used to be re-declared on every wait-loop tick
        (review by @ahmedkhursheed23, #202)."""
        _fields_ = [("cbSize", _ctypes.c_uint), ("dwTime", _ctypes.c_uint)]
except Exception:                # pragma: no cover
    LASTINPUTINFO = None


def last_input_ms() -> Optional[int]:
    """The tick of the last keyboard or mouse input anywhere on Windows, or None.

    Used to notice the user coming back to the PC: a sleeping mouse is awake by the
    time its first movement lands here, so a device whose reading is greyed out
    (asleep) can be re-read right then instead of at the next scheduled poll - see
    wait_next(). A few seconds of accuracy are irrelevant; only "there was a pause,
    then input" matters."""
    if sys.platform != "win32" or LASTINPUTINFO is None:
        return None
    try:
        import ctypes

        info = LASTINPUTINFO()
        info.cbSize = ctypes.sizeof(LASTINPUTINFO)
        if not ctypes.windll.user32.GetLastInputInfo(ctypes.byref(info)):
            return None
        return int(info.dwTime)
    except Exception:            # a probe must never take the app down
        return None


def describe(st: DeviceStatus, name: Optional[str] = None, left: str = "", *, language: str = "en") -> str:
    """The tooltip text. `name` replaces the device's own name (set with "Rename..."),
    `left` is the estimated time left ("about 5 h of use left"), shown only while the
    device is awake and on battery."""
    return i18n.translate("device.description", language=language,
                          name=name or st.name, state=device_state(st, left, language=language))


def phone_link_last_reported(st: DeviceStatus) -> bool:
    """A known cached percentage can be drawn without claiming a live connection."""
    return (st.source == "phone_link" and st.ui_message == "state.phone_link_last_reported"
            and type(st.level) is int and 0 <= st.level <= 100)


def with_power_state(st: DeviceStatus) -> DeviceStatus:
    """Mark a charging device at 100 % as full, and an asleep reading as not charging.

    Providers with a real "charged" flag may set `full` themselves (and at a lower
    level); every other protocol only has a charging bit, so 100 % on the charger is
    the point where the icon should stop breathing and the tooltip says "fully charged".
    Only a live reading gets there: a greyed one is a last known value.

    A reading kept for an asleep device is its last level, not a charger report
    (#109), so it keeps neither a charging nor a full flag. A device that is switched
    off on its cable is not asleep and keeps the charging its provider reports.
    """
    if st.asleep and not st.online:
        if st.charging or st.full:
            return replace(st, charging=False, full=False)
        return st
    if (st.charging and not st.full and st.online and st.level is not None
            and st.level >= 100 and st.charging_known):
        return replace(st, full=True)
    return st


def device_state(st: DeviceStatus, left: str = "", *, language: str = "en") -> str:
    """The part of describe() after the name: "85%, charging", "no link ..."."""
    if phone_link_last_reported(st):
        return i18n.translate("state.phone_link_last_reported", language=language, level=st.level)
    if st.polling_stale:
        return i18n.translate("state.poll_unavailable" if st.level is None else "state.poll_stale",
                              language=language, level=st.level)
    if st.polling_paused:
        # an idle keyboard whose polling is parked until it is used (#308): the last level
        if st.level is None:
            return i18n.translate("state.not_reported", language=language)
        return i18n.translate("state.level", language=language, level=st.level)
    if st.approx:
        state = st.approx          # XInput: coarse levels or "not reported yet", never a fake "NN%"
        if language != "en" and getattr(st, "ui_message", ""):
            params = dict(getattr(st, "ui_params", {}))
            if "grade" in params:
                params["grade"] = i18n.translate("level." + params["grade"], language=language)
            state = i18n.translate(st.ui_message, language=language, **params)
            if params.get("bluetooth"):
                state = i18n.translate("state.over_bluetooth", language=language, state=state)
            if params.get("charging"):
                state = i18n.translate("state.charging", language=language, state=state)
            if params.get("last_known"):
                state = i18n.translate("state.last_known", language=language, state=state)
    elif st.level is None:
        state = i18n.translate("state.no_link", language=language)
    else:
        state = i18n.translate("state.level", language=language, level=st.level)
        if st.full:
            state = i18n.translate("state.fully_charged", language=language, state=state)
        elif st.charging:
            state = i18n.translate("state.charging", language=language, state=state)
        elif not st.charging_known:
            state = i18n.translate("state.charging_unknown", language=language, state=state)
        if not st.online:
            state = i18n.translate("state.asleep", language=language, state=state)
        elif left and not st.charging and st.charging_known:
            state = i18n.translate("state.time_left", language=language, state=state, left=left)
    return state


# ------------------------------------------------------------- low battery sound
LOW_SOUND_REPEAT = 300     # seconds between low battery sounds while the device stays low
CRITICAL_LEVEL = 5         # at or below this %, the "critical" sound instead of the "low" one
# Windows' own sounds in %WINDIR%\Media, and the system sound used when the file is missing
LOW_SOUNDS = {"low": ("Windows Battery Low.wav", "SystemExclamation"),
              "critical": ("Windows Battery Critical.wav", "SystemHand")}


def low_battery_sound(level: Optional[int], charging: bool, online: bool, low: int,
                      last: Optional[float], now: float) -> Optional[str]:
    """The sound to play now for a device, "low" or "critical", or None for no sound.

    A device at or below the alert level `low`, awake and not charging, gets a sound
    at once (`last` is None) and then again every LOW_SOUND_REPEAT seconds. `last` and
    `now` are time.monotonic() values."""
    if not low or level is None or not online or charging or level > low:
        return None
    if last is not None and now - last < LOW_SOUND_REPEAT:
        return None
    return "critical" if level <= CRITICAL_LEVEL else "low"


def play_low_sound(kind: str) -> None:
    """Play the sound in the background (SND_ASYNC), so the poll thread does not wait."""
    if winsound is None:
        return
    name, alias = LOW_SOUNDS[kind]
    path = os.path.join(os.environ.get("WINDIR", r"C:\Windows"), "Media", name)
    try:
        if os.path.isfile(path):
            winsound.PlaySound(path, winsound.SND_FILENAME | winsound.SND_ASYNC | winsound.SND_NODEFAULT)
        else:
            winsound.PlaySound(alias, winsound.SND_ALIAS | winsound.SND_ASYNC)
    except Exception as e:
        log.warning("low battery sound: %s", e)


# ------------------------------------------------------------- hide / rename
def ask_name(current: str, *, language: str = "en") -> Optional[str]:
    """Show a Windows input box for a new device name.
    -> the new name, or None when the user cancels or leaves it empty.

    The box comes from PowerShell (Windows Forms), which is on every
    Windows. The current name goes to PowerShell in an environment variable, not in
    the command line, so quotes or other characters in a name do no harm."""
    if sys.platform != "win32":
        return None
    # Text stays out of the script, including translations containing apostrophes.
    # AutoSize measures the prompt and buttons at the Windows DPI/font size.
    script = """
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Add-Type -AssemblyName System.Windows.Forms
$form = New-Object System.Windows.Forms.Form
$form.Text = $env:HALO_BATTERY_TITLE
$form.StartPosition = 'CenterScreen'
$form.FormBorderStyle = 'FixedDialog'
$form.MinimizeBox = $false; $form.MaximizeBox = $false
$form.AutoSize = $true; $form.AutoSizeMode = 'GrowAndShrink'
$layout = New-Object System.Windows.Forms.TableLayoutPanel
$layout.AutoSize = $true; $layout.Dock = 'Fill'; $layout.Padding = 12
$label = New-Object System.Windows.Forms.Label
$label.Text = $env:HALO_BATTERY_PROMPT; $label.AutoSize = $true
$tb = New-Object System.Windows.Forms.TextBox
$tb.Text = $env:HALO_BATTERY_NAME; $tb.MaxLength = 60; $tb.Width = 340
$buttons = New-Object System.Windows.Forms.FlowLayoutPanel
$buttons.AutoSize = $true; $buttons.FlowDirection = 'RightToLeft'
$ok = New-Object System.Windows.Forms.Button
$ok.Text = $env:HALO_BATTERY_OK; $ok.AutoSize = $true; $ok.DialogResult = 'OK'
$cancel = New-Object System.Windows.Forms.Button
$cancel.Text = $env:HALO_BATTERY_CANCEL; $cancel.AutoSize = $true; $cancel.DialogResult = 'Cancel'
$buttons.Controls.Add($cancel); $buttons.Controls.Add($ok)
$layout.Controls.Add($label, 0, 0); $layout.Controls.Add($tb, 0, 1)
$layout.Controls.Add($buttons, 0, 2); $form.Controls.Add($layout)
$form.AcceptButton = $ok; $form.CancelButton = $cancel
$form.Add_Shown({ $tb.Focus(); $tb.SelectAll() })
if ($form.ShowDialog() -eq 'OK') { [Console]::WriteLine($tb.Text) }
$form.Dispose()
"""
    try:
        res = subprocess.run(
            ["powershell", "-NoProfile", "-STA", "-NonInteractive", "-ExecutionPolicy", "Bypass",
             "-Command", script],
            capture_output=True, timeout=600, creationflags=0x08000000,   # CREATE_NO_WINDOW
            env=dict(os.environ, HALO_BATTERY_NAME=current,
                     HALO_BATTERY_TITLE=i18n.translate("rename.title", language=language),
                     HALO_BATTERY_PROMPT=i18n.translate("rename.prompt", language=language),
                     HALO_BATTERY_OK=i18n.translate("rename.ok", language=language),
                     HALO_BATTERY_CANCEL=i18n.translate("rename.cancel", language=language)))
    except (OSError, subprocess.SubprocessError) as e:
        log.warning("rename: %s", e)
        return None
    name = res.stdout.decode("utf-8", "replace").strip()
    return name[:60] or None


# ------------------------------------------------------------- application
# how long to wait for a tray icon's own thread to create its window. pystray makes
# the window in that thread; until then, showing, hiding or stopping the icon has no
# effect (stop() is ignored, and a show is lost).
ICON_READY_TIMEOUT = 5.0


class DeviceIcon:
    """A separate tray icon for one device."""

    def __init__(self, app: "App", key: str):
        self.app = app
        self.key = key
        self.status: Optional[DeviceStatus] = None
        self.frames: Optional[list] = None      # "breathing" frames while charging
        self._state = None                      # to avoid redrawing when nothing changed
        self._images: Dict[tuple, object] = {}  # state -> image or frames, per colour
        self.icon = tray_icon(key, f"{APP_NAME}_{abs(hash(key))}",
                              icons.render(None, False, False, light_taskbar=app.light_taskbar,
                                           size=getattr(app, "tray_size", icons.SIZE),
                                           ring_style=app.cfg.get("ring_style", "thin")),
                              APP_TITLE, app.build_tray_menu(self))
        self.icon._hb_flyout = getattr(app, "flyout", None)
        self.icon._hb_close_day = app.close_day_card
        connect_settings_click(self.icon, lambda: app.open_settings(self.key, page="devices"),
                               single=lambda: app.open_day_card(self.key))
        connect_session_end(self.icon, app.begin_shutdown)
        # pystray calls the setup function once the icon's window exists. The app shows
        # the icon itself (in _update), after that, so a show is never lost.
        self.ready = threading.Event()
        self.thread = threading.Thread(target=self.icon.run, args=(lambda icon: self.ready.set(),),
                                       daemon=True)
        self.thread.start()

    def update(self, st: DeviceStatus) -> None:
        with self.app.lock:
            self._update(st)

    def _update(self, st: DeviceStatus) -> None:
        if getattr(self.app, "_shutdown_started", False):
            return
        paused_changed = bool(self.status and self.status.polling_paused) != st.polling_paused
        self.status = st
        state = App.icon_render_state(self.app, st)
        animate = state[6]
        if state != self._state:
            art = self._art(state)
            if animate:
                self.frames = art
                self.icon.icon = art[self.app.anim_tick % len(art)]
                wake = getattr(self.app, "anim_wake", None)
                if wake is not None:
                    wake.set()                  # anim_loop sleeps while nothing charges
            else:
                self.frames = None
                self.icon.icon = art
        title = describe(st, self.app.display_name(st), self.app.time_left_text(st),
                         language=self.app.cfg.get("language", "en"))
        # the tray tooltip is limited to 127 characters
        title = i18n.tooltip(title)
        if self.icon.title != title or paused_changed:
            self.icon.title = title
            # pystray builds the Windows menu once and keeps its texts. The menu header
            # shows the same text as the tooltip, so rebuild the menu when it changes;
            # otherwise the header keeps "No devices found" from before the first reading
            try:
                self.icon.update_menu()
            except Exception:
                pass
        ready = getattr(self, "ready", None)
        if not self.icon.visible and (ready is None or ready.wait(ICON_READY_TIMEOUT)):
            self.icon.visible = True
        self._state = state                     # commit only after native update/show succeeds

    def _art(self, state: tuple):
        """The image (or the charging frames) for a state. Only the colour in use is
        drawn; the other colour is drawn the first time the bar flips to it and then
        kept with the state, so a MyDockFinder bar that flips back and forth does not
        draw anything again. The cache holds one state, in at most both colours."""
        art = self._images.get(state)
        if art is None:
            level, charging, online, low, light, badge, animate, text, paused, size, brand, color, filled = state[:13]
            custom_id = state[13] if len(state) > 13 else None
            asset = getattr(self.app, "_custom_assets", {}).get(custom_id) if custom_id else None
            custom = {"custom_glyph": asset.glyph} if asset is not None else {}
            if len(state) > 14:
                custom["ring_style"] = state[14]
            other = (level, charging, online, low, not light, badge, animate, text, paused,
                     size, brand, color, filled) + state[13:]
            kept = self._images.get(other)
            self._images.clear()
            if kept is not None:
                self._images[other] = kept      # the same state in the other colour
            if animate:
                art = icons.charging_frames(level, online, low, light, badge, text=text,
                                            size=size, brand=brand, brand_color=color, filled=filled, **custom)
            else:
                art = icons.render(level, charging, online, low, light, badge, text=text,
                                   force_active=paused, size=size, brand=brand, brand_color=color, filled=filled, **custom)
            self._images[state] = art
        return art

    def tick(self, i: int) -> None:
        with self.app.lock:
            if getattr(self.app, "_shutdown_started", False):
                return
            frames = self.frames
            if frames:
                try:
                    self.icon.icon = frames[i % len(frames)]
                except Exception:
                    pass

    def stop(self) -> None:
        self.app.close_day_card(self.key)
        with self.app.lock:
            self.frames = None                  # the animation stops touching the icon
        try:
            self.icon.stop()
        except Exception:
            pass
        forget = getattr(self.icon, "forget_handles", None)
        if forget is not None:
            forget()                            # free the cached icon handles


class WakeEvent(threading.Event):
    """Wakes the poll thread. set() asks for a full poll of every device ("Refresh
    now", a changed setting, diagnostics). bluetooth() only asks to show new
    Bluetooth results: the watcher sends one at least once a minute and several
    after each connect, and a full poll for each of them would query the HID
    devices far more often than the user's "Poll interval"."""

    def __init__(self):
        super().__init__()
        self._full = False
        self._full_lock = threading.Lock()

    def set(self):
        with self._full_lock:
            self._full = True
        super().set()

    def bluetooth(self):
        super().set()

    def clear(self):
        self.take()

    def take(self) -> bool:
        """Clear the event. True when a full poll was asked for since the last clear."""
        with self._full_lock:
            full, self._full = self._full, False
            super().clear()
        return full


def show_settings_error(text: str) -> None:
    """Keep a native error available even when the WinUI companion cannot run."""
    try:
        import ctypes
        from ctypes import wintypes
        message_box = ctypes.WinDLL("user32", use_last_error=True).MessageBoxW
        message_box.argtypes = [wintypes.HWND, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.UINT]
        message_box.restype = ctypes.c_int
        # MB_OK | MB_ICONERROR. No topmost window or foreground-focus workaround.
        message_box(None, text, APP_NAME, 0x10)
    except (OSError, AttributeError):
        log.exception("settings: could not show the launch error")


def low_choices(tr):
    """Alert thresholds shared by Preferences and both device menu renderers."""
    return [(0, tr("choice.off"))] + [(p, tr("state.level", level=p))
                                     for p in (5, 10, 15, 20, 25, 30)]


class App:
    def __init__(self):
        self.config_existed = os.path.exists(CONFIG_PATH)   # before language initialization
        self.cfg = load_config(initialize_language=True)
        self.light_taskbar = False
        self.theme_evt = threading.Event()   # "re-check the icon colour now"
        self.win_events: Optional[winevents.WindowEventWatcher] = None
        self.device_events: Optional[device_events.DeviceEventWatcher] = None
        self.device_event_at = 0.0            # monotonic time of the last arrival, removal or resume
        self.device_event_reason = ""
        self.light_taskbar = self.compute_light()
        self.tray_size = tray_dpi.tray_pixels()
        self.providers = make_providers()
        self.key_provider: Dict[str, str] = {}   # device key -> provider name
        self.history = history.History(HISTORY_PATH)
        self.history.load()
        self.day_history = day_history.DayHistory(os.path.join(DATA_DIR, "day-history.json"))
        self.day_history.load()
        self.held: Dict[tuple, tuple] = {}      # (device key, kind) -> English text/title + parameters
        self.was_quiet = False
        self.bt = BluetoothProvider(native=True)
        self.icons: Dict[str, DeviceIcon] = {}
        self.started = time.monotonic()
        self.placeholder: Optional[pystray.Icon] = None
        self.lock = threading.RLock()
        self._bt_dup_logged: Set[str] = set()   # Bluetooth copies already reported
        self._hid_dup_logged: Set[str] = set()  # standard-HID copies already reported
        self.wake = WakeEvent()
        self.stop_evt = threading.Event()
        self.diag_requested = threading.Event()
        self.alerted: Dict[str, bool] = {}
        self.low_sound_at: Dict[str, float] = {}   # key -> time.monotonic() of the last sound
        self.full_state: Dict[str, str] = {}   # key -> charging / full / idle
        self.missing: Dict[str, int] = {}
        self.input_wake_at = 0.0               # last input-driven poll of a greyed device (#87)
        self.bt_cache: List[DeviceStatus] = []
        self.hid_results: List[DeviceStatus] = []   # the last poll, before the Bluetooth merge
        self.anim_tick = 0
        self.anim_wake = threading.Event()    # an icon has started its charging frames
        self.bt_wake = threading.Event()      # "poll Bluetooth now"
        self.bt_fresh = threading.Event()     # fresh result for diagnostics
        self.bt_watch: Optional[BluetoothWatcher] = None
        self.bt_watch_failed = False
        self.bt_native_failed = False       # the in-process watcher gave up: use PowerShell's
        # Ownership of a snapshot: bumped whenever a watcher is abandoned, so a
        # Windows call that returns minutes later cannot publish into the cache.
        self._bt_generation = 0
        # Retired watchers whose thread still runs: a native call can stay blocked in
        # Windows, and no second in-process watcher is started next to one.
        self._bt_orphans: List[BluetoothWatcher] = []
        self.update: Optional[updates.Release] = None   # a newer release, when there is one
        self.update_wake = threading.Event()  # "check for updates now"
        self.update_manual = False            # the check was asked for from the menu
        self.update_progress: Optional[int] = None   # percent while the update downloads
        self.update_status = ""
        self.update_error = ""
        self.update_lock = threading.Lock()   # one check or install at a time
        self.install_ok, self.install_why = updates.can_install(
            bool(getattr(sys, "frozen", False)), BASE_DIR)
        # the tray menu (flyout.py); None = pystray's classic menu
        self.flyout: Optional[flyout.FlyoutHost] = (
            flyout.FlyoutHost() if sys.platform == "win32" and self.cfg.get("fluent_menu", True) else None)
        # Settings and What's new must also work with the classic tray menu.
        self.ui_host = self.flyout or flyout.FlyoutHost()
        from halo.settings_model import SettingsController
        self.settings = SettingsController(self)
        self.settings.load_custom_icons()  # immediately display verified local PNGs
        self.settings.schedule_custom_icon_upgrade()  # one background upgrade for old masks

    def start_native_transport(self):
        if not native_transport_enabled():
            return
        from halo.hid_transport import TransportRuntime
        from halo.polling import PollingRuntime
        transport = TransportRuntime()
        self._native_transport = transport
        if hid is not None:
            transport.install(hid)
        else:
            log.warning("native HID backend unavailable; Bluetooth and settings remain available")
        self._polling_runtime = PollingRuntime(
            self.providers, lambda full: self.wake.set() if full else self.wake.bluetooth(),
            signature_reader=self.usb_signature, diagnostics_reader=dump_hid,
            provider_scope=transport.provider_scope,
            transport_idle=transport.transport_idle, cancel_owner=transport.cancel_owner)
        self._polling_bt_revision = getattr(self, "_bt_revision", 0)
        log.info("native I/O enabled: in-process transport, two provider workers")

    def report_hid_backend_failure(self):
        if not HID_BACKEND_ERROR:
            return
        with self.lock:
            if self.stopping() or getattr(self, "_hid_error_shown", False):
                return
            self._hid_error_shown = True
            text = self.tr("startup.hid_unavailable")
        # Basic Windows UI does not depend on the blocked extension or WinUI.
        # Leave the Bluetooth worker and Settings running while the message is open.
        threading.Thread(target=self._show_hid_backend_error, args=(text,), daemon=True).start()

    def _show_hid_backend_error(self, text):
        with self.lock:
            if self.stopping():
                return
        show_settings_error(text)

    def report_custom_icon_failure(self):
        with self.lock:
            if (self.stopping() or not getattr(self, "_custom_icon_errors", [])
                    or getattr(self, "_custom_icon_error_shown", False)):
                return
            self._custom_icon_error_shown = True
            text = self.tr("settings.iconify_saved_unavailable")
        threading.Thread(target=self._show_custom_icon_error, args=(text,), daemon=True).start()

    def _show_custom_icon_error(self, text):
        with self.lock:
            if self.stopping() or not getattr(self, "_custom_icon_errors", []):
                return
        show_settings_error(text)

    # ---------------- menu
    def tr(self, key: str, **params) -> str:
        return i18n.translate(key, language=self.cfg.get("language", "en"), **params)

    def settings_context(self) -> dict:
        """Dependencies for the UI controller, without importing this entry module."""
        return dict(defaults=DEFAULTS, valid_setting=_valid_setting, save_config=save_config,
                    autostart_enabled=autostart_enabled, set_autostart=set_autostart,
                    remove_status_file=remove_status_file, provider_labels=PROVIDER_LABELS,
                    controller_brands=CONTROLLER_BRANDS, controller_pictograms=CONTROLLER_PICTOGRAMS,
                    device_state=device_state, device_kind=badge_for, version=VERSION, data_dir=DATA_DIR, status_path=STATUS_PATH,
                    repo=updates.REPO, has_translation=lambda key: key in i18n.LANGUAGES["en"].catalog)

    def icon_render_state(self, st: DeviceStatus, *, size: Optional[int] = None) -> tuple:
        """The shared tray/Settings render contract; size is physical pixels."""
        badge = self.pictogram(st) if self.cfg["badges"] else ""
        animate = self.cfg["animation"] and st.charging and st.online and not st.full
        # Exact and coarse ("about NN%") levels show the number; the tooltip and
        # status file keep the "about" wording. Any other approx text marks a
        # level the device did not report as a number (a wired pad's placeholder
        # 100, a level from before the cable went in): no number for those.
        text = ""
        if (self.cfg.get("percent_in_icon") and st.level is not None
                and (not st.approx or is_coarse_reading(st))):
            text = str(st.level)
        brand, color = self.controller_style(st)
        state = (st.level, st.charging, st.online or st.polling_paused or phone_link_last_reported(st), self.low_for(st),
                self.light_taskbar, badge, animate, text, st.polling_paused,
                size if size is not None else getattr(self, "tray_size", icons.SIZE), brand, color,
                self.cfg.get("filled_icons", False))
        saved = self.cfg.get("custom_icons", {})
        custom_id = saved.get(st.key) if isinstance(saved, dict) else None
        # Only an offline verified asset loaded before polling can enter the frame
        # cache. Global percentage/ring-only modes retain their existing priority.
        if not (self.cfg["badges"] and not text and isinstance(custom_id, str) and custom_id in getattr(self, "_custom_assets", {})):
            custom_id = None
        if self.cfg.get("ring_style", "thin") == "classic":
            state += (custom_id, "classic")
        elif custom_id is not None:
            state += (custom_id,)
        return state

    def open_settings(self, device_key: Optional[str] = None, *, page: Optional[str] = None) -> None:
        from halo.settings_host import SettingsHost
        with self.lock:
            if self.stopping() or getattr(self, "_update_handoff", False):
                return
            if getattr(self, "_settings_host", None) is None:
                self._settings_host = SettingsHost(
                    self.settings, on_failure=self._settings_unavailable,
                    on_ready=self._settings_available)
            # Host.open only admits/queues asynchronous work. Serialize that
            # admission with automatic-update handoff, including a new host.
            self._settings_host.open(device_key, page=page)

    def day_card_model(self, key: str):
        """Detached presentation data; never queries hardware or reads history files."""
        from halo.day_model import build_model
        with self.lock:
            owner = self.icons.get(key)
            journal = getattr(self, "day_history", None)
            if self.stopping() or owner is None or owner.status is None or journal is None:
                return None
            st = owner.status
            now = time.time()
            model = build_model(st, self.display_name(st), journal.snapshot(key, now),
                                self.history.seconds_left(key, st.level) if self.cfg.get("time_left", True) else None,
                                self.cfg.get("language", "en"), flyout.apps_use_light_theme())
            model["kind"] = self.pictogram(st)
        language = self.cfg.get("language", "en")
        if language in ("zh-CN", "zh-TW", "ja"):
            model["font_family"] = {"zh-CN": "Microsoft YaHei UI", "zh-TW": "Microsoft JhengHei UI",
                                    "ja": "Yu Gothic UI"}[language]
        return model

    def close_day_card(self, key=None):
        host = getattr(self, "_settings_host", None)
        close = getattr(host, "close_day", None)
        if close is not None and (key is None or getattr(host, "day_key", None) == key):
            close()

    def open_day_card(self, key: str):
        """Admit an on-demand WinUI card; do not query devices or launch Settings."""
        if sys.platform != "win32":
            return
        from halo.settings_host import SettingsHost
        model = self.day_card_model(key)
        if model is None:
            return
        with self.lock:
            if self.stopping() or getattr(self, "_update_handoff", False):
                return
            owner = self.icons.get(key)
            if owner is None:
                return
            if getattr(self, "_settings_host", None) is None:
                self._settings_host = SettingsHost(
                    self.settings, on_failure=self._settings_unavailable,
                    on_ready=self._settings_available)
            host = self._settings_host
        try:
            native = flyout._Win32()
            rect = getattr(owner.icon, "_hb_day_anchor", None) or tray_icon_rect(owner.icon)
            owner.icon._hb_day_anchor = None
            if rect is None:
                # Do not silently anchor a device card to a moved cursor when
                # Explorer cannot identify its icon.
                log.info("battery day card: tray icon bounds unavailable for %s", key)
                return
            x, y = (rect[0] + rect[2]) // 2, (rect[1] + rect[3]) // 2
            work, scale = native.monitor(x, y)
            taskbar = native.taskbar(x, y)
            work = flyout.usable_area(work, taskbar)
            model.update(anchor=list(rect), work=list(work), scale=scale,
                         taskbar=list(taskbar) if taskbar is not None else [], gap=flyout.MENU_GAP)
            with self.lock:
                # Placement can run while the updater is deciding to hand off.
                # Serialize the actual UI admission, like open_settings().
                if (self.stopping() or getattr(self, "_update_handoff", False)
                        or self.icons.get(key) is not owner):
                    return
                host.open_day(model, refresh=lambda: self.day_card_model(host.day_key) if host.day_key else None)
        except Exception:
            log.exception("battery day card could not open")
            host.close_day()

    def _settings_unavailable(self, reason: str) -> None:
        """Offer basic tray preferences without blocking the transport workers."""
        with self.lock:
            if self.stop_evt.is_set():
                return
            self._settings_fallback = True
            self.refresh_menus()
            if getattr(self, "_settings_error_pending", False):
                return
            self._settings_error_pending = True
        threading.Thread(target=self._show_settings_error, daemon=True).start()

    def _show_settings_error(self) -> None:
        try:
            with self.lock:
                if self.stop_evt.is_set() or not getattr(self, "_settings_fallback", False):
                    return
                text = self.tr("settings.open_failed", preferences=self.tr("menu.preferences"))
            show_settings_error(text)
        finally:
            with self.lock:
                self._settings_error_pending = False

    def _settings_available(self) -> None:
        with self.lock:
            if getattr(self, "_settings_fallback", False):
                self._settings_fallback = False
                self.refresh_menus()

    def _device_menu_access(self, owner: Optional[DeviceIcon]):
        """Resolve this icon's current identity, and guard actions against retirement."""
        def current_status():
            st = owner.status if owner is not None else None
            return st if st is not None and self.icons.get(st.key) is owner else None

        def with_device(action):
            with self.lock:
                st = current_status()
                if st is not None:
                    action(st)

        return current_status, with_device

    def _device_low_menu(self, tr, current_status, apply_low) -> Menu:
        """One radio menu; callers supply their guarded device action."""
        def pick(value):
            return lambda icon, item: apply_low(value)

        def checked(value):
            def is_checked(item):
                st = current_status()
                return st is not None and self.device_low(st.key) == value
            return is_checked

        def default_text(item):
            low = self.cfg["low"]
            return tr("menu.default_low", level=low) if low else tr("menu.default_off")

        return Menu(Item(default_text, pick(None), checked=checked(None), radio=True),
                    *[Item(text, pick(value), checked=checked(value), radio=True)
                      for value, text in low_choices(tr)])

    def build_tray_menu(self, owner: Optional[DeviceIcon]) -> Menu:
        """Quick app actions and essential actions for this icon's current device."""
        def clean(text):
            text = text.strip()
            while text.endswith(("…", "...")):
                text = text[:-1 if text.endswith("…") else -3].rstrip()
            return text

        def label(key, **values):
            return clean(self.tr(key, **values))

        current_status, with_device = self._device_menu_access(owner)

        def title():
            st = current_status()
            return self.display_name(st) if st is not None else self.tr("settings.header_app")

        def detail():
            st = current_status()
            return device_state(st, self.time_left_text(st), language=self.cfg["language"]) if st is not None else ""

        def begin_rename():
            with self.lock:
                st = current_status()
                if st is None:
                    return None
                key, current = st.key, self.display_name(st)

            def commit(value):
                if not isinstance(value, str) or any(
                        ord(c) < 32 or 127 <= ord(c) <= 159 or c in "\u2028\u2029" for c in value):
                    return False
                new = value.strip()[:60]
                if not new:
                    return False
                with self.lock:
                    status = current_status()
                    if status is None or status.key != key:
                        return False
                    if new == self.display_name(status):
                        return True
                    names = self._settings_map("names")
                    if new == status.name:
                        names.pop(key, None)
                    else:
                        names[key] = new
                    hidden = self._settings_map("hidden")
                    if key in hidden:
                        hidden[key] = new
                    save_config(self.cfg)
                    owner.update(status)
                    self.refresh_menus()
                log.info("renamed [%s] to %r", key, new)
                return True

            return current, commit

        device_menu = Menu(
            Item(label("menu.hide"), lambda i, it: with_device(lambda st: self.hide(owner))),
            Item(label("menu.low_battery"), self._device_low_menu(label, current_status,
                 lambda value: with_device(lambda st: self.set_device_low(owner, value)))),
            Item(label("settings.open_device"),
                 lambda i, it: with_device(lambda st: self.open_settings(st.key, page="devices"))))

        return Menu(
            flyout.HeaderItem(title, detail, begin_rename=begin_rename if owner is not None else None,
                              rename_hint=label("menu.rename_hint")),
            Item(label("menu.this_device"), device_menu, visible=lambda it: current_status() is not None),
            Item(label("settings.open_app"), lambda i, it: self.open_settings(page="general"), default=True),
            Item(label("menu.refresh"), lambda i, it: self.request_refresh()),
            Item(lambda it: clean(update_item_text(self.update.version, getattr(self, "install_ok", False),
                                            getattr(self, "update_progress", None), language=self.cfg["language"],
                                            status=getattr(self, "update_status", "")))
                 if self.update else label("menu.download_update"),
                 lambda i, it: self.start_update(), visible=lambda it: self.update is not None),
            Item(label("menu.preferences"),
                 Menu(lambda: self.build_menu(owner, preferences_only=True).items),
                 visible=lambda it: bool(getattr(self, "_settings_fallback", False))),
            Item(label("menu.diagnostics"), lambda i, it: self.request_diag()),
            Item(label("menu.exit", version=VERSION), lambda i, it: self.quit()))

    def set_language(self, language: str) -> None:
        """Refresh presentation under the same lock as polls, without polling hardware."""
        if language not in i18n.LANGUAGES:
            return
        with self.lock:
            self.cfg["language"] = language
            save_config(self.cfg)
            for ic in list(self.icons.values()):
                ic.icon.menu = self.build_tray_menu(ic)
                if ic.status is not None:
                    ic.icon.title = i18n.tooltip(describe(ic.status, self.display_name(ic.status),
                                                         self.time_left_text(ic.status), language=language))
            if self.placeholder is not None:
                self.placeholder.menu = self.build_tray_menu(None)
                self.placeholder.title = i18n.tooltip(self.tr("tooltip.no_devices", app=APP_TITLE))
            self.refresh_menus()

    def build_menu(self, owner: Optional[DeviceIcon], *, preferences_only=False) -> Menu:
        """Legacy configuration; its Preferences submenu is also the launch fallback."""
        host = getattr(self, "flyout", None)
        if host is not None:
            host.language = self.cfg.get("language", "en")
        tr = self.tr
        # the flyout shows the state on the line below the name (flyout.HeaderItem)
        def header_title():
            if owner and owner.status:
                return self.display_name(owner.status) or owner.status.name
            hidden = len(self._settings_map("hidden"))
            return tr("menu.none_shown", count=hidden) if hidden else tr("menu.no_devices")

        def header_detail():
            if owner and owner.status:
                if owner.status.polling_paused:
                    return (device_state(owner.status, language=self.cfg.get("language", "en"))
                            + "; " + i18n.translate("state.polling_paused",
                                                    language=self.cfg.get("language", "en")))
                return device_state(owner.status, self.time_left_text(owner.status),
                                    language=self.cfg.get("language", "en"))
            return ""

        def set_interval(sec):
            self.cfg["interval"] = sec
            save_config(self.cfg)
            self.wake.set()

        def set_low(p):
            self.cfg["low"] = p
            save_config(self.cfg)
            self.wake.set()

        def toggle(key):
            def _f(icon, item):
                self.cfg[key] = not self.cfg[key]
                if key == "playstation_full_mode":
                    self.configure_polling()
                save_config(self.cfg)
                if key == "bluetooth":
                    self._bt_clear()
                    self.bt_wake.set()
                if key == "update_check":
                    if self.cfg[key]:
                        self.cfg["update_last"] = 0     # turned back on: check right away
                        self.update_wake.set()
                    else:
                        self.update = None
                        self.refresh_menus()
                if key == "update_auto":
                    self.update_wake.set()
                if key == "status_file" and not self.cfg[key]:
                    remove_status_file()        # no stale levels left behind for other apps
                self.wake.set()
            if key == "status_file":
                def _status_file(icon, item):
                    with self.lock:
                        _f(icon, item)
                return _status_file
            return _f

        def set_theme(mode):
            def _f(icon, item):
                self.cfg["icon_theme"] = mode
                save_config(self.cfg)
                self.refresh_theme()
                self.theme_evt.set()
            return _f

        def toggle_autostart(icon, item):
            try:
                if not set_autostart(not autostart_enabled()):
                    icon.notify(tr("notification.temp_autostart"), tr("preferences.autostart"))
            except OSError as e:
                log.warning("autostart: %s", e)

        intervals = [(seconds, tr("interval." + str(i)))
                     for i, seconds in enumerate((15, 30, 60, 120, 300))]
        themes = [(m, tr("choice." + m)) for m in ("auto", "white", "black")]
        lows = low_choices(tr)

        def pick_language(language):
            return lambda icon, item: self.set_language(language)

        def update_text(_item):
            if not self.update:
                return tr("menu.download_update")
            return update_item_text(self.update.version, getattr(self, "install_ok", False),
                                    getattr(self, "update_progress", None),
                                    language=self.cfg.get("language", "en"),
                                    status=getattr(self, "update_status", ""))

        def renamed(_item):
            return bool(owner and owner.status and owner.status.key in self._settings_map("names"))

        def picked(value):
            return lambda _item: bool(owner and owner.status) and (
                self._settings_map("icons").get(owner.status.key, "") == value)

        def pick(value):
            # pystray accepts only actions with 0-2 parameters
            return lambda icon, item: self.set_pictogram(owner, value)

        def controller_visible(_item):
            return bool(owner and owner.status and self.pictogram(owner.status) in CONTROLLER_PICTOGRAMS)

        def brand_picked(value):
            return lambda _item: bool(owner and owner.status) and self.controller_style(owner.status)[0] == value

        def pick_brand(value):
            return lambda icon, item: self.set_controller_brand(owner, value)

        def color_picked(_item):
            return bool(owner and owner.status and self.controller_color(owner.status.key))

        def flip_controller_color(icon, item):
            if owner and owner.status:
                self.set_controller_color(owner, not self.controller_color(owner.status.key))

        def show_again(key):
            # pystray accepts only actions with 0-2 parameters, so no "k=key" default here
            return lambda icon, item: self.unhide(key)

        current_status, with_device = self._device_menu_access(owner)

        def provider_on(name):
            return lambda _item: name not in self.disabled_providers()

        def flip_provider(name):
            return lambda icon, item: self.toggle_provider(name)

        def provider_items():
            labels = [(name, tr("provider." + name) if "provider." + name in i18n.LANGUAGES["en"].catalog
                       else label) for name, label in available_provider_labels(PROVIDER_LABELS).items()]
            for name, label in sorted(labels, key=lambda kv: kv[1].lower()):
                yield Item(label, flip_provider(name), checked=provider_on(name))

        def hidden_items():
            # built each time the menu opens, so it always shows the current list
            hidden = self._settings_map("hidden")
            for key, name in sorted(hidden.items(), key=lambda kv: str(kv[1]).lower()):
                yield Item(tr("menu.show", name=name), show_again(key))

        # items for the device of this icon only (the "no devices" icon has none)
        device_items = [
            # the flyout has the pencil next to the name instead
            flyout.classic_only(Item(tr("menu.rename"), lambda i, it: self.rename(owner))),
            Item(tr("menu.reset_name"), lambda i, it: self.reset_name(owner), visible=renamed),
            Item(tr("menu.icon"), Menu(*[Item(tr("icon." + value) if value else tr("choice.auto"),
                                              pick(value), checked=picked(value), radio=True)
                                       for value, _label in PICTOGRAM_CHOICES])),
            Item(tr("menu.controller_logo"), Menu(
                *[Item(tr("controller." + brand), pick_brand(brand),
                       checked=brand_picked(brand), radio=True) for brand in CONTROLLER_BRANDS],
                Menu.SEPARATOR,
                Item(tr("controller.color"), flip_controller_color, checked=color_picked,
                     visible=lambda it: bool(owner and owner.status and
                                             self.controller_style(owner.status)[0] != "default"))),
                 visible=controller_visible),
            Item(tr("menu.device_low"), self._device_low_menu(tr, current_status,
                 lambda value: with_device(lambda st: self.set_device_low(owner, value)))),
            Item(tr("menu.hide"), lambda i, it: self.hide(owner)),
        ] if owner is not None else []

        # all settings in one submenu, so the main menu keeps only the things used often
        preferences = Menu(
            Item(tr("preferences.language"), Menu(*[
                Item(details.name, pick_language(language), radio=True,
                     checked=lambda it, language=language: self.cfg.get("language", "en") == language)
                for language, details in i18n.LANGUAGES.items()])),
            # - / + in the menu; the classic menu shows them as a list to pick from
            flyout.CounterItem(tr("preferences.interval"), intervals, lambda: self.cfg["interval"], set_interval),
            flyout.CounterItem(tr("preferences.low"), lows, lambda: self.cfg["low"], set_low),
            Item(tr("preferences.full"), toggle("full_alert"),
                 checked=lambda it: self.cfg.get("full_alert", True)),
            Item(tr("preferences.time_left"), toggle("time_left"),
                 checked=lambda it: self.cfg.get("time_left", True)),
            Item(tr("preferences.quiet"), toggle("quiet_fullscreen"),
                 checked=lambda it: self.cfg.get("quiet_fullscreen", True)),
            # for full-screen games, where the notification is not seen (#66)
            Item(tr("preferences.low_sound"), toggle("low_sound"),
                 checked=lambda it: self.cfg.get("low_sound", False)),
            Item(tr("preferences.keep_disconnected"), toggle("keep_disconnected"),
                 checked=lambda it: self.cfg.get("keep_disconnected", False)),
            Menu.SEPARATOR,
            Item(tr("preferences.bluetooth"), toggle("bluetooth"),
                 checked=lambda it: self.cfg["bluetooth"]),
            # off: a PS4 / PS5 controller over Bluetooth shows its level only while Steam or a
            # game has it in the full mode; on: the app switches it, which some games do not
            # survive until the controller is turned off and on (#96)
            Item(tr("preferences.playstation"), toggle("playstation_full_mode"),
                 checked=lambda it: self.cfg.get("playstation_full_mode", False)),
            Item(tr("preferences.providers"), Menu(provider_items)),
            Item(tr("preferences.badges"), toggle("badges"),
                 checked=lambda it: self.cfg["badges"]),
            Item(tr("preferences.percent"), toggle("percent_in_icon"),
                 checked=lambda it: self.cfg.get("percent_in_icon", False)),
            Item(tr("preferences.icon_style"), Menu(
                Item(tr("icon_style.outline"), lambda i, it: self.set_icon_style(False),
                     checked=lambda it: not self.cfg.get("filled_icons", False), radio=True),
                Item(tr("icon_style.filled"), lambda i, it: self.set_icon_style(True),
                     checked=lambda it: self.cfg.get("filled_icons", False), radio=True))),
            Item(tr("preferences.animation"), toggle("animation"),
                 checked=lambda it: self.cfg["animation"]),
            Item(tr("preferences.theme"), Menu(*[
                Item(t, set_theme(m), checked=lambda it, m=m: self.cfg.get("icon_theme", "auto") == m, radio=True)
                for m, t in themes])),
            Menu.SEPARATOR,
            Item(tr("preferences.status_file"), toggle("status_file"),
                 checked=lambda it: self.cfg.get("status_file", False)),
            Item(tr("preferences.autostart"), toggle_autostart,
                 checked=lambda it: autostart_enabled()),
            Item(tr("preferences.updates"), toggle("update_check"),
                 checked=lambda it: self.cfg.get("update_check", True)),
            Item(tr("preferences.auto_updates"), toggle("update_auto"),
                 checked=lambda it: self.cfg.get("update_auto", False)),
            Item(tr("preferences.check_now"), lambda i, it: self.check_update_now()),
        )

        if preferences_only:
            return preferences

        return Menu(
            flyout.HeaderItem(header_title, header_detail,
                              edit=(lambda icon: self.rename(owner)) if owner is not None else None),
            Item(update_text, lambda i, it: self.start_update(),
                 visible=lambda it: self.update is not None),
            *device_items,
            Menu.SEPARATOR,
            Item(tr("menu.refresh"), lambda i, it: self.request_refresh(), default=True),
            Item(tr("menu.preferences"), preferences),
            Item(tr("menu.hidden"), Menu(hidden_items),
                 visible=lambda it: bool(self._settings_map("hidden"))),
            Menu.SEPARATOR,
            Item(tr("menu.diagnostics"), lambda i, it: self.request_diag()),
            Item(tr("menu.exit", version=VERSION), lambda i, it: self.quit()),
        )

    # ---------------- hide / rename
    def _settings_map(self, key: str) -> Dict[str, object]:
        """cfg["hidden"] or cfg["names"] (device key -> name), or cfg["icons"] (device
        key -> pictogram), and controller brand/colour maps. A value that is not a dict (a hand-edited or damaged settings
        file) is replaced by an empty one."""
        value = self.cfg.get(key)
        if not isinstance(value, dict):
            value = self.cfg[key] = {}
        elif value is DEFAULTS.get(key):
            value = self.cfg[key] = dict(value)  # mutable defaults belong to one app
        return value

    def display_name(self, st: DeviceStatus) -> str:
        """The name the user gave the device, or the device's own name."""
        name = self._settings_map("names").get(st.key)
        return name if isinstance(name, str) and name else st.name

    def hide(self, owner: Optional[DeviceIcon]) -> None:
        """Remove the icon and remember the device, so it does not come back."""
        if owner is None or owner.status is None:
            return
        st = owner.status
        with self.lock:
            self._settings_map("hidden")[st.key] = self.display_name(st)
            save_config(self.cfg)
            ic = self.icons.pop(st.key, None)
            self.missing.pop(st.key, None)
            self.alerted.pop(st.key, None)
            self.low_sound_at.pop(st.key, None)
        log.info("hidden: %s [%s]", self.display_name(st), st.key)
        if ic is not None:
            # stop the icon from another thread: this runs in the icon's own menu callback
            threading.Thread(target=ic.stop, daemon=True).start()
        self.refresh_menus()
        self.wake.set()           # the next poll shows the "no devices" icon if none is left

    def unhide(self, key: str) -> None:
        with self.lock:
            name = self._settings_map("hidden").pop(key, None)
            save_config(self.cfg)
        log.info("shown again: %s [%s]", name, key)
        self.refresh_menus()
        self.wake.set()           # the next poll gives the device its icon again

    def rename(self, owner: Optional[DeviceIcon]) -> None:
        if owner is None or owner.status is None:
            return
        # the input box waits for the user: do not block the tray menu while it is open
        threading.Thread(target=self._rename, args=(owner,), daemon=True).start()

    def _rename(self, owner: DeviceIcon) -> None:
        st = owner.status
        if st is None:
            return
        new = ask_name(self.display_name(st), language=self.cfg.get("language", "en"))
        if new is None or new == self.display_name(st):
            return
        with self.lock:
            names = self._settings_map("names")
            if new == st.name:
                names.pop(st.key, None)       # back to the device's own name
            else:
                names[st.key] = new
            hidden = self._settings_map("hidden")
            if st.key in hidden:
                hidden[st.key] = new
            save_config(self.cfg)
        log.info("renamed [%s] to %r", st.key, new)
        owner.update(owner.status or st)      # new tooltip at once
        self.refresh_menus()

    def reset_name(self, owner: Optional[DeviceIcon]) -> None:
        if owner is None or owner.status is None:
            return
        with self.lock:
            self._settings_map("names").pop(owner.status.key, None)
            save_config(self.cfg)
        owner.update(owner.status)
        self.refresh_menus()

    def pictogram(self, st: DeviceStatus) -> str:
        """The pictogram the user picked for this device, or the automatic one."""
        choice = self._settings_map("icons").get(st.key)
        if isinstance(choice, str) and choice in icons.PICTOGRAM_KINDS:
            return choice
        return badge_for(st)

    def set_pictogram(self, owner: Optional[DeviceIcon], value: str) -> None:
        """"Icon" in the device menu: "" goes back to the automatic pictogram."""
        if owner is None or owner.status is None:
            return
        if not isinstance(value, str) or (value and value not in icons.PICTOGRAM_KINDS):
            return
        with self.lock:
            chosen = self._settings_map("icons")
            if value:
                chosen[owner.status.key] = value
            else:
                chosen.pop(owner.status.key, None)
            save_config(self.cfg)
        log.info("icon of [%s]: %s", owner.status.key, value or "automatic")
        owner.update(owner.status)            # redraw at once
        self.refresh_menus()

    def set_icon_style(self, filled: bool) -> None:
        """Persist the global pictogram style and redraw every current device."""
        if not isinstance(filled, bool):
            return
        with self.lock:
            self.cfg["filled_icons"] = filled
            save_config(self.cfg)
            for owner in list(self.icons.values()):
                if owner.status is not None:
                    try:
                        owner.update(owner.status)
                    except Exception:
                        log.warning("icon style redraw failed for [%s]", owner.key, exc_info=True)
        self.refresh_menus()

    def controller_color(self, key: str) -> bool:
        """Only a real boolean enables the per-device logo colour."""
        return self._settings_map("controller_colors").get(key) is True

    def controller_style(self, st: DeviceStatus) -> tuple:
        """Presentation only: pictogram/status.json keep their existing device kind."""
        if self.pictogram(st) not in CONTROLLER_PICTOGRAMS:
            return "default", False
        brand = self._settings_map("controller_brands").get(st.key, "default")
        if not isinstance(brand, str) or brand not in CONTROLLER_BRANDS:
            brand = "default"
        return brand, brand != "default" and self.controller_color(st.key)

    def set_controller_brand(self, owner: Optional[DeviceIcon], brand: str) -> None:
        if owner is None or owner.status is None or brand not in CONTROLLER_BRANDS:
            return
        with self.lock:
            chosen = self._settings_map("controller_brands")
            if brand == "default":
                chosen.pop(owner.status.key, None)
            else:
                chosen[owner.status.key] = brand
            save_config(self.cfg)
        owner.update(owner.status)
        self.refresh_menus()

    def set_controller_color(self, owner: Optional[DeviceIcon], enabled: bool) -> None:
        if owner is None or owner.status is None or not isinstance(enabled, bool):
            return
        with self.lock:
            chosen = self._settings_map("controller_colors")
            if enabled:
                chosen[owner.status.key] = True
            else:
                chosen.pop(owner.status.key, None)
            save_config(self.cfg)
        owner.update(owner.status)
        self.refresh_menus()

    # ---------------- low battery alert per device
    def device_low(self, key: str) -> Optional[int]:
        """The alert level set for this device only, or None to follow Preferences.
        A value that is not a whole number 0..100 (a hand-edited settings file) is ignored."""
        value = self._settings_map("lows").get(key)
        if isinstance(value, int) and not isinstance(value, bool) and 0 <= value <= 100:
            return value
        return None

    def low_for(self, st: DeviceStatus) -> int:
        """The low battery level of this device: its own, or the one in Preferences."""
        own = self.device_low(st.key)
        return self.cfg["low"] if own is None else own

    def set_device_low(self, owner: Optional[DeviceIcon], value: Optional[int]) -> None:
        """"Low battery alert at" in the device menu: None goes back to the default."""
        if owner is None or owner.status is None:
            return
        key = owner.status.key
        with self.lock:
            lows = self._settings_map("lows")
            if value is None:
                lows.pop(key, None)
            else:
                lows[key] = value
            save_config(self.cfg)
            self.alerted.pop(key, None)       # the new level may alert at once
            self.low_sound_at.pop(key, None)  # and sound at once
        log.info("low battery alert of [%s]: %s", key, "default" if value is None else f"{value}%")
        owner.update(owner.status)            # the ring turns red at the new level
        self.refresh_menus()

    # ---------------- device types
    def disabled_providers(self) -> Set[str]:
        """Providers turned off in Preferences > Device types. A value that is not a
        list (a hand-edited settings file) counts as none turned off."""
        value = self.cfg.get("disabled_providers")
        if not isinstance(value, list):
            return set()
        return {v for v in value if isinstance(v, str)}

    def toggle_provider(self, name: str) -> None:
        """Turn one device type on or off. Off, its devices are not opened at all, and
        their icons go away at once rather than after the next two polls."""
        if not provider_available(name, PROVIDER_LABELS):
            raise ValueError("provider is not available for normal polling")
        with self.lock:
            off = self.disabled_providers()
            if name in off:
                off.discard(name)
                gone = []
            else:
                off.add(name)
                gone = [k for k, p in self.key_provider.items() if p == name]
            self.cfg["disabled_providers"] = sorted(off)
            self.configure_polling()
            save_config(self.cfg)
            stopped = []
            for key in gone:
                ic = self.icons.pop(key, None)
                self.missing.pop(key, None)
                self.alerted.pop(key, None)
                self.low_sound_at.pop(key, None)
                if ic is not None:
                    stopped.append(ic)
        log.info("device type %s: %s", name, "off" if name in off else "on")
        for ic in stopped:
            # stop the icon from another thread: this runs in an icon's own menu callback
            threading.Thread(target=ic.stop, daemon=True).start()
        self.refresh_menus()
        self.wake.set()

    # ---------------- time left
    def time_left_text(self, st: DeviceStatus, *, language: Optional[str] = None) -> str:
        """"about 5 h of use left", or "" when turned off or not known yet."""
        if not self.cfg.get("time_left", True) or st.approx or not st.charging_known:
            return ""
        seconds = self.history.seconds_left(st.key, st.level)
        return i18n.format_left(seconds, language=language if language is not None else
                                self.cfg.get("language", "en")) if seconds is not None else ""

    # ---------------- icon colour
    def compute_light(self) -> bool:
        """True when the icons should be drawn for a light bar (black icons).
        With the standard Windows shell this is the Windows theme, as before.
        MyDockFinder draws its own macOS-style menu bar and switches it between
        light and dark by the wallpaper or the full-screen app, so while it is
        running the icons follow what is on screen at the top instead."""
        mode = self.cfg.get("icon_theme", "auto")
        if mode in ("white", "black"):          # set by hand (e.g. a transparent taskbar)
            return mode == "black"
        if mode == "auto":
            mode = "topbar" if icons.mydockfinder_running() else "windows"
        if mode == "topbar":
            res = icons.top_bar_is_light(self.light_taskbar)
            return self.light_taskbar if res is None else res
        return icons.taskbar_is_light()

    def refresh_theme(self) -> None:
        light = self.compute_light()
        size = tray_dpi.tray_pixels()
        with self.lock:
            if App.stopping(self):
                return
            resized = size != getattr(self, "tray_size", icons.SIZE)
            if light == self.light_taskbar and not resized:
                return
            previous = self.light_taskbar, getattr(self, "tray_size", icons.SIZE)
            self.light_taskbar, self.tray_size = light, size
            try:
                for ic in list(self.icons.values()):
                    if ic.status is not None:
                        if resized:
                            ic.frames = None
                            ic._images.clear()
                            ic._state = None
                        ic.update(ic.status)
                        if resized:
                            discard = getattr(getattr(ic, "icon", None), "discard_cached_handles", None)
                            if discard is not None:
                                discard()
                if self.placeholder is not None:
                    self.placeholder.icon = icons.render(None, False, False, light_taskbar=light, size=size,
                                                         ring_style=self.cfg.get("ring_style", "thin"))
                    if resized:
                        discard = getattr(self.placeholder, "discard_cached_handles", None)
                        if discard is not None:
                            discard()
            except Exception:
                # theme_loop will retry the remaining swaps on its next tick.
                self.light_taskbar, self.tray_size = previous
                raise
        log.info("icon colour: %s (%s%s)", "black" if light else "white", self.cfg.get("icon_theme"),
                 ", MyDockFinder" if icons.mydockfinder_running() else "")

    def follows_top_bar(self) -> bool:
        mode = self.cfg.get("icon_theme", "auto")
        return mode == "topbar" or (mode == "auto" and icons.mydockfinder_running())

    def theme_loop(self):
        """Keep the icon colour in step with the bar.

        With the standard Windows shell: a registry read every 1.5 s, as before.

        While MyDockFinder is running: the colour is re-checked the moment a
        window is maximized, restored, snapped, moved, minimized, closed or
        brought to the front (system window events, the same ones MyDockFinder
        reacts to), and again 0.1, 0.3 and 0.6 s later, when the window
        animation has settled. A poll every 0.25 s covers everything else
        (a new wallpaper, a page turning dark inside a maximized window).
        One check is five window lookups under the bar plus, when windows
        cover it, a small screen sample: a few milliseconds."""
        checks: List[float] = []        # scheduled re-checks (time.monotonic())
        last = 0.0
        while True:
            fast = self.follows_top_bar()
            if fast and self.win_events is None:
                self.win_events = winevents.WindowEventWatcher(self.theme_evt)
                log.info("window events: %s", "on" if self.win_events.start() else "unavailable")
            elif not fast and self.win_events is not None:
                self.win_events.stop()          # fixed colour chosen, or MyDockFinder closed
                self.win_events = None
            now = time.monotonic()
            if checks:
                timeout = max(0.0, checks[0] - now)
            else:
                timeout = 0.25 if fast else 1.5
            hit = self.theme_evt.wait(timeout)
            if self.stop_evt.is_set():
                return
            now = time.monotonic()
            if hit:
                self.theme_evt.clear()
                if not fast:
                    continue
                # right away (at most every 30 ms while a window is being dragged),
                # then once the maximize / restore animation has finished
                checks = sorted({max(now, last + 0.03), now + 0.1, now + 0.3, now + 0.6})
                if checks[0] > now:
                    continue
            checks = [t for t in checks if t > now + 0.005]
            last = now
            try:
                self.refresh_theme()
            except Exception:
                log.exception("theme")

    def configure_polling(self):
        runtime = getattr(self, "_polling_runtime", None)
        if runtime is not None:
            runtime.configure(self.disabled_providers(), bool(self.cfg.get("playstation_full_mode")))
        return runtime

    def request_refresh(self):
        with self.lock:
            runtime = self.configure_polling()
            if runtime is not None:
                runtime.request_poll(force=True)
        self.wake.set()

    # ---------------- diagnostics
    def request_diag(self):
        runtime = getattr(self, "_polling_runtime", None)
        if runtime is not None:
            self._polling_diag_event = runtime.request_diagnostics()
        self.diag_requested.set()
        if self.cfg["bluetooth"] and not (self.bt_watch and self.bt_watch.running()):
            # fallback mode: fresh Bluetooth poll first, then the report
            self.bt_fresh.clear()
            self.bt_wake.set()
            threading.Thread(target=self._diag_after_bt, daemon=True).start()
        else:
            self.wake.set()

    def _diag_after_bt(self):
        self.bt_fresh.wait(70)
        self.wake.set()

    def write_diag(self, results: List[DeviceStatus]):
        lines = [f"{APP_TITLE} v{VERSION}  {time.strftime('%Y-%m-%d %H:%M:%S')}",
                 f"Python {sys.version.split()[0]}  {sys.platform}",
                 f"data folder: {DATA_DIR}" + ("  (portable)" if PORTABLE else ""), ""]
        if HID_BACKEND_ERROR:
            lines += ["HID support unavailable: " + HID_BACKEND_ERROR, ""]
        lines.append("=== Poll result ===")
        lines += [describe(s) + f"   [{s.key}]" for s in results] or ["(nothing)"]
        hidden, names = self._settings_map("hidden"), self._settings_map("names")
        lines += [f"hidden by the user: {n}   [{k}]" for k, n in hidden.items()]
        lines += [f"renamed by the user: {n}   [{k}]" for k, n in names.items()]
        lines += [f"icon picked by the user: {v}   [{k}]"
                  for k, v in self._settings_map("icons").items()]
        lines += [f"low battery alert set by the user: {v}%   [{k}]"
                  for k, v in self._settings_map("lows").items()]
        disabled = self.disabled_providers()
        if disabled:
            lines.append("device types turned off: " + ", ".join(sorted(disabled)))
        lines.append(f"quiet while gaming: {'on' if self.cfg.get('quiet_fullscreen', True) else 'off'}, "
                     f"full-screen app in front now: {fullscreen_app_running()}, "
                     f"{len(self.held)} notification(s) held")
        lines.append("status file: " + (STATUS_PATH if self.cfg.get("status_file") else "off"))
        lines.append("")
        lines.append("=== Battery history (time left) ===")
        lines += self.history.report()
        lines.append("")
        lines.append("=== Icon colour ===")
        lines.append(f"mode: {self.cfg.get('icon_theme', 'auto')}, icons drawn for a "
                     f"{'light' if self.light_taskbar else 'dark'} bar")
        we = self.win_events
        lines.append("window events: " + ("not used" if we is None else
                     f"{'on' if we.running() else 'unavailable'}, {we.count} received"))
        try:
            lines += icons.theme_report()
        except Exception as e:
            lines.append(f"(failed: {e})")
        lines.append("")
        lines.append("=== Protocol details ===")
        lines.append("PlayStation full mode over Bluetooth: "
                     + ("on (the app switches the controller)" if self.cfg.get("playstation_full_mode")
                        else "off (listen only)"))
        runtime = getattr(self, "_polling_runtime", None)
        if runtime is not None:
            lines += runtime.diagnostics()
            lines.append("")
            lines.append("=== Cached HID inventory ===")
            lines += self._native_transport.diagnostics()
        else:
            for p in self.providers + ([self.bt] if self.cfg["bluetooth"] else []):
                if p.name not in disabled:
                    lines += p.diagnostics()
            lines.append("")
            lines.append("=== All HID devices ===")
            lines += dump_hid()
        lines.append("")
        lines.append("=== Recent log entries ===")
        try:
            with open(LOG_PATH, encoding="utf-8", errors="replace") as f:
                lines += [l.rstrip("\n") for l in f.readlines()[-120:]]
        except OSError:
            lines.append("(log is empty)")
        text = "\n".join(lines)
        with open(DIAG_PATH, "w", encoding="utf-8") as f:
            f.write(text)
        if sys.platform == "win32":
            try:
                os.startfile(DIAG_PATH)  # type: ignore[attr-defined]
            except OSError:
                pass
        return text

    # ---------------- polling
    def poll_once(self) -> List[DeviceStatus]:
        runtime = getattr(self, "_polling_runtime", None)
        if runtime is not None:
            runtime.configure(self.disabled_providers(), bool(self.cfg.get("playstation_full_mode")),
                              refresh=not self.quiet())
            runtime.request_poll()
            return self.consume_polling()
        results: List[DeviceStatus] = []
        disabled = self.disabled_providers()
        for p in self.providers:
            if self.stopping():
                return []
            if p.name in disabled:
                continue          # turned off in Preferences > Device types: not opened at all
            try:
                if isinstance(p, PlayStationProvider):
                    p.switch_bluetooth = bool(self.cfg.get("playstation_full_mode", False))
                if isinstance(p, (AtkKeyboardProvider, MchoseK99Provider)):
                    p.activity.wake = self.wake.set
                found = refuse_bad_levels(p.poll())
                if self.stopping():
                    return []
                provider_keys = {st.key: p.name for st in found}
            except Exception:
                # Validate/normalize the whole result inside the provider's
                # boundary too; malformed output must not skip healthy devices.
                log.exception("provider %s", p.name)
                continue
            self.key_provider.update(provider_keys)
            results += found
        self.hid_results = results
        return self.merge_bluetooth(results)

    def migrate_device_keys(self, aliases):
        """Preserve per-device choices when a provider proves a unique key alias."""
        if not isinstance(aliases, dict):
            return
        aliases = {old: new for old, new in list(aliases.items())[:256]
                   if isinstance(old, str) and isinstance(new, str)
                   and 0 < len(old) <= 512 and 0 < len(new) <= 512 and old != new}
        if not aliases:
            return
        changed = False
        with self.lock:
            if self.stopping():
                return
            for name in ("names", "hidden", "icons", "lows", "controller_brands",
                         "controller_colors", "custom_icons"):
                values = self.cfg.get(name)
                if not isinstance(values, dict):
                    continue
                for old, new in aliases.items():
                    if old in values:
                        previous = values.pop(old)
                        values.setdefault(new, previous)  # keep an existing newer choice
                        changed = True
            history_changed = self.history.migrate_device_keys(aliases)
            journal = getattr(self, "day_history", None)
            if journal is not None:
                journal.migrate_device_keys(aliases)
            if changed:
                save_config(self.cfg)
            if history_changed:
                self.history.save(force=True)

    def consume_polling(self) -> List[DeviceStatus]:
        batch = self._polling_runtime.consume()
        with self.lock:
            if self.stopping():
                return []
            self.migrate_device_keys(getattr(batch, "aliases", {}))
            self.hid_results = refuse_bad_levels(batch.hid)
            self.key_provider.update(batch.owners)
            fresh = set(batch.fresh_keys)
            completed = set(batch.completed)
            revision = getattr(self, "_bt_revision", 0)
            if revision != getattr(self, "_polling_bt_revision", -1):
                self._polling_bt_revision = revision
                if self.cfg["bluetooth"]:
                    fresh.update(st.key for st in self.bt_cache)
                completed.add("bluetooth")
            self._polling_fresh = fresh
            self._polling_completed = completed
            self._polling_raw_keys = {st.key for st in self.hid_results + self.bt_cache}
            return self.merge_bluetooth(list(self.hid_results))

    def apply_polling(self, results):
        fresh = self._polling_fresh
        completed = self._polling_completed
        self.apply(results, fresh_keys=fresh,
                   may_go=lambda key: (self.key_provider.get(key, "bluetooth" if key.startswith("bt:") else "")
                                       in completed or (key in self._polling_raw_keys and bool(fresh))))

    def poll_diagnostics_ready(self):
        event = getattr(self, "_polling_diag_event", None)
        return event is None or event.is_set()

    def show_polling(self):
        results = self.consume_polling()
        if not self.stopping():
            self.apply_polling(results)
            self.write_status(results)
            if self.diag_requested.is_set() and self.poll_diagnostics_ready():
                self.diag_requested.clear()
                self.write_diag(results)

    def merge_bluetooth(self, results: List[DeviceStatus]) -> List[DeviceStatus]:
        if self.cfg["bluetooth"]:
            # Bluetooth is polled in its own thread (bt_loop); only the cache is used here
            bt = list(self.bt_cache)
            results = dedupe_controllers(results, bt) + bt
            results = drop_bluetooth_duplicates(results, self._bt_dup_logged)
        # A vendor protocol always wins over the standard-HID fallback.
        logged = getattr(self, "_hid_dup_logged", None)
        if logged is None:                 # apps built in tests skip __init__
            logged = self._hid_dup_logged = set()
        return drop_hid_battery_duplicates(results, logged)

    def show_bluetooth(self):
        """New Bluetooth results between two polls: merge them with the last poll's
        HID results and show them. No HID device is queried."""
        hid = list(self.hid_results)
        polled = {s.key for s in hid}
        # A Bluetooth device can go at once, and so can a HID reading that the merge
        # now drops for its Bluetooth copy. A device the last poll did not see is
        # counted as missing by the polls only, not again by each snapshot.
        results = self.merge_bluetooth(hid)
        self.apply(results, may_go=lambda key: key.startswith("bt:") or key in polled)
        try:
            self.write_status(results)      # the status file follows the icons
        except Exception:
            log.exception("status file")

    def _bt_update(self, res: List[DeviceStatus], generation: Optional[int] = None):
        """A snapshot from the Bluetooth watcher: show it right away.

        `generation` ties the snapshot to the watcher that produced it. A watcher
        the loop abandoned - failed, stalled, or Bluetooth switched off - may still
        return from a blocked Windows call, and must not touch the cache."""
        with self.lock:
            if self.stopping():
                return
            if generation is not None and generation != self._bt_generation:
                return
            if self.cfg["bluetooth"]:
                self.bt_cache = refuse_bad_levels(res)
                self._bt_revision = getattr(self, "_bt_revision", 0) + 1
            self.bt_fresh.set()
            self.wake.bluetooth()

    def _bt_retire(self, watcher) -> None:
        """Take a watcher out of service before anything replaces it - it failed, stalled or
        Bluetooth was switched off. A late result (a Windows call can return minutes later)
        can no longer change the provider's cache (`release`) or reach the tray (the
        generation), and a thread still blocked in a call is remembered, so no second
        in-process watcher starts next to it (#513 review)."""
        self.bt.release(watcher)
        with self.lock:
            self._bt_generation += 1
        watcher.stop()
        if watcher.alive:
            self._bt_orphans.append(watcher)

    def _bt_clear(self):
        """Bluetooth switched off: drop its readings. The revision bump makes the next
        poll treat Bluetooth as completed, so its icons are removed instead of kept."""
        with self.lock:
            if self.bt_cache:
                self.bt_cache = []
                self._bt_revision = getattr(self, "_bt_revision", 0) + 1
                self.wake.bluetooth()

    def bt_loop(self):
        """Separate thread: a Bluetooth read can take a few seconds and must not delay
        the mouse and headset icons. On Windows a watcher reports connects and
        disconnects within a few seconds: the in-process one first (no PowerShell
        process), the PowerShell one if that fails; if neither can run, one-shot
        polls once a minute are the fallback."""
        while not self.stop_evt.is_set():
            if self.cfg["bluetooth"] and sys.platform == "win32" and not self.bt_watch_failed:
                if self.bt_watch is None:
                    with self.lock:
                        if self.stopping():
                            return
                        self._bt_orphans = [w for w in self._bt_orphans if w.alive]
                        native = not self.bt_native_failed
                        # Never two in-process watchers: a retired one still blocked in a
                        # Windows call is waited for, and given up on once it has stalled.
                        blocked = [w for w in self._bt_orphans
                                   if native and isinstance(w, NativeBluetoothWatcher)]
                        if any(w.failed for w in blocked):
                            log.warning("bluetooth: a retired in-process read never came back, "
                                        "starting the PowerShell watcher")
                            self.bt_native_failed = True
                            self.bt.native = False
                            native, blocked = False, []
                        if not blocked:
                            watcher = NativeBluetoothWatcher if native else BluetoothWatcher
                            self._bt_generation += 1
                            generation = self._bt_generation
                            self.bt_watch = watcher(
                                self.bt,
                                lambda res, g=generation: self._bt_update(res, g)).start()
                    if self.bt_watch is None:          # waiting for the retired call
                        self.bt_wake.wait(2)
                        self.bt_wake.clear()
                        continue
                if self.bt_watch.failed:
                    abandoned = self.bt_watch
                    if isinstance(abandoned, NativeBluetoothWatcher):
                        log.warning("bluetooth: in-process watcher failed, starting the PowerShell watcher")
                        self.bt_native_failed = True
                        self.bt.native = False      # no in-process reads from now on
                    else:
                        self.bt_watch_failed = True
                    self._bt_retire(abandoned)
                    self.bt_watch = None
                    continue
                self.bt_wake.wait(2)
                self.bt_wake.clear()
                continue
            if self.bt_watch is not None:            # Bluetooth turned off in the menu
                self._bt_retire(self.bt_watch)
                self.bt_watch = None
            if self.cfg["bluetooth"]:
                if self.bt_native_failed and getattr(self.bt, "native", False):
                    self.bt.native = False          # the fallback loop must not retry it
                t0 = time.time()
                try:
                    res = self.bt.poll()
                except Exception:
                    log.exception("bluetooth")
                    res = []
                log.info("bluetooth: %d device(s) in %.1f s", len(res), time.time() - t0)
                self._bt_update(res)            # same checked path as the watcher
            else:
                self._bt_clear()
                self.bt_fresh.set()
            self.bt_wake.wait(60)
            self.bt_wake.clear()

    def apply(self, results: List[DeviceStatus], may_go: Optional[Callable[[str], bool]] = None,
              *, fresh_keys: Optional[Set[str]] = None):
        """Show the results. `may_go` limits which missing devices count as gone."""
        seen = set()
        hidden = self._settings_map("hidden")
        now = time.time()
        for st in results:
            st = with_power_state(st)
            # "Hide this device" runs in a menu thread: with the lock, a device is
            # either hidden before this check or has its icon removed after the update
            with self.lock:
                if self.stopping():
                    return
                if fresh_keys is not None and (
                        self.key_provider.get(st.key, st.source) in self.disabled_providers()
                        or ((st.source == "bluetooth" or st.key.startswith("bt:")) and not self.cfg["bluetooth"])):
                    continue
                if st.key in hidden:
                    continue      # hidden by the user: no icon and no low battery alert
                seen.add(st.key)
                fresh = fresh_keys is None or (st.key in fresh_keys and not st.polling_stale)
                if fresh_keys is not None and st.polling_stale:
                    self.full_state.pop(st.key, None)
                if fresh or st.polling_stale:
                    self.history.record(st.key, st.level, st.charging,
                                        st.online and st.charging_known and not st.polling_stale, now,
                                        coarse=bool(st.approx))
                    journal = getattr(self, "day_history", None)
                    if journal is not None:
                        # Do not graph derived placeholders or a cached failed query
                        # as a new battery observation. Real coarse grades retain
                        # their explicit approximation flag.
                        level = st.level if not st.approx or is_coarse_reading(st) else None
                        journal.record(st.key, level, st.charging,
                                       st.online and not st.polling_stale and not st.polling_paused, now,
                                       charging_known=st.charging_known, asleep=st.asleep,
                                       coarse=bool(st.approx))
                self.missing.pop(st.key, None)
                ic = self.icons.get(st.key)
                try:
                    if ic is None:
                        ic = DeviceIcon(self, st.key)
                        self.icons[st.key] = ic
                    ic.update(st)
                except Exception as e:
                    # A failed native swap must not discard the other readings
                    # or prevent missing-device cleanup in this poll cycle.
                    log.warning("tray: update %s: %s", st.key, e)
                    continue
            with self.lock:
                if self.stopping():
                    return
                if fresh and (fresh_keys is None or (
                        self.icons.get(st.key) is ic and st.key not in self._settings_map("hidden")
                        and self.key_provider.get(st.key, st.source) not in self.disabled_providers()
                        and (self.cfg["bluetooth"] or not st.key.startswith("bt:")))):
                    self.check_alert(ic, st)
                    self.check_full(ic, st)

        # device gone (receiver unplugged): remove the icon after 2 misses in a row;
        # XInput reports a switched-off controller reliably, the Bluetooth provider
        # already confirms a disconnect itself, and a PlayStation controller's
        # presence comes from the reliable HID list (and its key switches between
        # the cable-only and Bluetooth forms when a cable is added to a BT pad),
        # so those go at once
        keep = bool(self.cfg.get("keep_disconnected", False))
        gone = []
        with self.lock:
            if self.stopping():
                return
            for key in list(self.icons):
                if key not in seen and (may_go is None or may_go(key)):
                    self.full_state.pop(key, None)
                    st = self.icons[key].status
                    journal = getattr(self, "day_history", None)
                    if journal is not None:
                        journal.record(key, None, False, False, now)
                    if (keep and st is not None and not st.online and not st.polling_paused
                            and key not in self.missing):
                        continue      # already kept: greyed with its last level
                    self.missing[key] = self.missing.get(key, 0) + 1
                    limit = 1 if key.startswith(("xinput:", "bt:", "ps:")) else 2
                    if self.missing[key] >= limit and keep and st is not None:
                        # "keep disconnected devices": grey icon, last level, no alerts
                        try:
                            self.icons[key].update(replace(st, online=False, charging=False, polling_paused=False))
                        except Exception as e:
                            log.warning("tray: disconnect %s: %s", key, e)
                            continue    # retain the missing marker so this image is retried
                        self.missing.pop(key, None)
                    elif self.missing[key] >= limit:
                        gone.append(self.icons.pop(key))
                        # the icon is gone: stop counting, otherwise the quick
                        # 3-second re-check in wait_next() would go on forever
                        self.missing.pop(key, None)
        # stop() waits for the icon's thread: not while the menu threads wait for the lock
        for ic in gone:
            ic.stop()

        self.show_placeholder(not self.icons)
        host = getattr(self, "_settings_host", None)
        if host is not None and getattr(host, "day_key", None) is not None:
            model = self.day_card_model(host.day_key)
            if model is None:
                host.close_day()
            else:
                host.update_day(model)
        self.history.save()
        journal = getattr(self, "day_history", None)
        if journal is not None:
            journal.save(now=now)
        self.deliver_update_failure()

    def show_placeholder(self, show: bool, *, ensure_owner=False) -> None:
        """The "no devices" icon. It is made once and after that only shown or hidden.

        Stopping it and making a new one each time a device came or went could leave
        a copy in the tray: pystray ignores stop() until the icon's thread has made
        its window, and its default setup can show the icon again after stop() (#38,
        #95). Showing and hiding one icon, after its window exists, has neither problem.
        """
        with self.lock:
            if self.stopping():
                return
            if self.placeholder is None:
                if not show and not ensure_owner:
                    return
                ready = threading.Event()
                self.placeholder = tray_icon(IDLE_KEY, f"{APP_NAME}_idle",
                                             icons.render(None, False, False, light_taskbar=self.light_taskbar,
                                                          size=getattr(self, "tray_size", icons.SIZE),
                                                          ring_style=self.cfg.get("ring_style", "thin")),
                                             i18n.tooltip(self.tr("tooltip.no_devices", app=APP_TITLE)),
                                             self.build_tray_menu(None))
                self.placeholder._hb_flyout = getattr(self, "flyout", None)
                connect_settings_click(self.placeholder, self.open_settings)
                connect_session_end(self.placeholder, self.begin_shutdown)
                self.placeholder_ready = ready
                threading.Thread(target=self.placeholder.run, args=(lambda icon: ready.set(),),
                                 daemon=True).start()
            if not self.placeholder_ready.wait(ICON_READY_TIMEOUT):
                log.warning("tray: the \"no devices\" icon did not start in %.0f s", ICON_READY_TIMEOUT)
                return
            if bool(self.placeholder.visible) != show:
                try:
                    self.placeholder.visible = show
                except Exception as e:
                    log.warning("tray: %s", e)

    def check_alert(self, ic: DeviceIcon, st: DeviceStatus):
        low = self.low_for(st)
        if not low or st.level is None or not st.online or not st.charging_known:
            return
        if st.charging or st.level > low + 5:
            self.alerted[st.key] = False
            self.low_sound_at.pop(st.key, None)
            return
        if st.level <= low and not self.alerted.get(st.key):
            self.alerted[st.key] = True
            try:
                self.notify(ic.icon, st.key,
                            low_battery_text(self.display_name(st), st.level, bool(st.approx)),
                            "Low battery", kind="low",
                            params={"name": self.display_name(st), "level": st.level, "approx": bool(st.approx)})
            except Exception as e:
                log.warning("notify: %s", e)
        self.check_low_sound(st, low)

    def check_low_sound(self, st: DeviceStatus, low: int) -> None:
        """"Sound with the low battery alert": a Windows sound with the notification, and
        again every 5 minutes while the device stays low, awake and off the charger."""
        if not st.charging_known:
            return
        if not self.cfg.get("low_sound", False):
            self.low_sound_at.pop(st.key, None)
            return
        now = time.monotonic()
        kind = low_battery_sound(st.level, st.charging, st.online, low,
                                 self.low_sound_at.get(st.key), now)
        if kind:
            self.low_sound_at[st.key] = now
            play_low_sound(kind)

    def check_full(self, ic: DeviceIcon, st: DeviceStatus):
        """A notification when a charging device reaches 100 %, once per charge.

        Only a device that was seen charging below 100 % gets it, so a device that is
        already full when the app starts does not. Some devices stop reporting
        "charging" when they are full, so 100 % right after charging counts too. A level
        that goes 100 -> 99 -> 100 on the charger does not give a second one: the alert
        comes again only after the device leaves the charger or drops below 95 %."""
        if not st.online or st.polling_stale:
            self.full_state.pop(st.key, None)
            return
        if st.level is None or not st.charging_known:
            return  # Still connected: wait for confirmation, never alert on this sample.
        prev = self.full_state.get(st.key)
        is_full = st.full or st.level >= 100
        if is_full and prev == "charging" and self.cfg.get("full_alert", True):
            try:
                self.notify(ic.icon, st.key, fully_charged_text(self.display_name(st)),
                            "Fully charged", kind="full", params={"name": self.display_name(st)})
            except Exception as e:
                log.warning("notify: %s", e)
        if is_full:
            self.full_state[st.key] = "full"
        elif not st.charging:
            self.full_state[st.key] = "idle"
        elif not (prev == "full" and st.level >= 95):
            self.full_state[st.key] = "charging"

    def loop(self):
        while not self.stop_evt.is_set():
            try:
                # snapshot BEFORE polling: anything that changes while the poll runs
                # (a controller switched off mid-poll) still triggers the next poll
                sig = self.change_signature()
                results = self.poll_once()
                if self.stopping():
                    return
                try:
                    if getattr(self, "_polling_runtime", None) is not None:
                        self.apply_polling(results)
                    else:
                        self.apply(results)
                except Exception:
                    log.exception("apply")
                if self.stopping():
                    return
                quiet = self.quiet()
                if quiet != self.was_quiet:
                    self.was_quiet = quiet
                    log.info("full-screen app %s", "in front: quiet" if quiet else "gone")
                if not quiet and self.held:
                    self.flush_held()
                try:
                    self.write_status(results)
                except Exception:
                    log.exception("status file")
                if self.diag_requested.is_set() and self.poll_diagnostics_ready():
                    self.diag_requested.clear()
                    try:
                        self.write_diag(results)
                    except Exception:
                        log.exception("diag")
                self.wait_next(sig)
                if getattr(self, "_polling_runtime", None) is None:
                    self.wake.clear()
            except Exception:
                log.exception("poll loop: cycle failed; retrying in five seconds")
                # Interruptible and bounded: a persistent failure must not spin
                # or prevent Exit from stopping the worker promptly.
                if self.stop_evt.wait(5):
                    return

    @staticmethod
    def usb_signature():
        """Set of present HID interfaces, used to notice plug and unplug events
        (mouse put on the cable, receiver removed, etc.). On Windows this only
        lists device paths and does not open any device; hid.enumerate() would
        open every HID device, the keyboard included, every 2.5 s."""
        try:
            paths = hidlist.interface_paths()
        except Exception:
            paths = None
        if paths is not None:
            return paths
        if hid is None:
            return None
        try:
            return frozenset((d["vendor_id"], d["product_id"]) for d in hid.enumerate())
        except Exception:
            return None

    def change_signature(self):
        """Cheap snapshot of what is connected: HID devices (receivers, cables)
        plus XInput controller slots (a controller switched on behind a receiver
        that stays plugged in does not change the HID list)."""
        runtime = getattr(self, "_polling_runtime", None)
        if runtime is not None:
            return runtime.signature()
        xs = None
        disabled = self.disabled_providers()
        for p in self.providers:
            if isinstance(p, XInputProvider) and p.name not in disabled:
                try:
                    xs = p.connected_slots()
                except Exception:
                    xs = None
        return (self.usb_signature(), xs)

    def stale_device_shown(self) -> bool:
        """True while a greyed reading is one that new input can wake - the provider
        marks those (a sleeping receiver mouse is awake by the time its first movement
        lands in GetLastInputInfo). wait_next() uses this to decide whether the user
        coming back is worth a poll at once. A device that is greyed because it is
        *off* (a headset waiting for its power button, an icon brought back by the
        "keep disconnected devices" option) is deliberately not one of these: firing a
        full poll on every keystroke, all day, was too wide a gate (review by
        @ahmedkhursheed23, #202)."""
        for ic in list(self.icons.values()):
            st = getattr(ic, "status", None)
            if st is not None and not st.online and getattr(st, "wake_on_input", False):
                return True
        return False

    def wait_next(self, sig=None):
        """Wait for the next scheduled poll, but wake up early when a device is
        plugged in, unplugged, switched on or off."""
        interval = self.cfg["interval"]
        disabled = self.disabled_providers()
        runtime = getattr(self, "_polling_runtime", None)
        if ((runtime is not None and runtime.pending()) or
                any(getattr(p, "pending", False) for p in self.providers if p.name not in disabled)):
            interval = min(interval, 3)   # a new controller has no battery info yet: re-check soon
        if any(self.missing.values()):
            interval = min(interval, 3)   # a device just went missing: confirm quickly instead of in a minute
        started = getattr(self, "started", None)
        if started is not None and startup_retry_due(not self.icons, time.monotonic() - started):
            interval = min(interval, STARTUP_RETRY_INTERVAL)   # receivers may still be waking up (#214)
        quiet = self.quiet()
        if quiet:
            # a game is full screen: every poll talks to the devices, so do it rarely.
            # Plugging something in still polls at once (the signature check below)
            interval = max(self.cfg["interval"], QUIET_INTERVAL)
        deadline = time.time() + interval
        if sig is None:
            sig = self.change_signature()
        prev_input = last_input_ms()
        maintenance_at = 0.0
        while not self.stop_evt.is_set():
            left = deadline - time.time()
            if left <= 0:
                return
            if runtime is not None:
                runtime.pump()
            if self.wake.wait(min(0.05 if runtime is not None else 2.5, left)):
                if self.wake.take():
                    return
                # only new Bluetooth results: show them and keep the poll interval
                try:
                    if runtime is not None:
                        self.show_polling()
                    else:
                        self.show_bluetooth()
                except Exception:
                    log.exception("apply")
                continue
            if runtime is not None:
                tick = time.monotonic()
                if tick < maintenance_at:
                    continue
                maintenance_at = tick + 2.5
                if (not quiet and any(getattr(p, "refresh_interval", None) for p in self.providers)
                        and self.quiet()):
                    # A game went full screen mid-wait: stop receiver refresh polls now,
                    # not at the next scheduled poll (up to the whole interval away).
                    quiet = True
                    runtime.configure(self.disabled_providers(), bool(self.cfg.get("playstation_full_mode")),
                                      refresh=False)
            now = self.change_signature()
            if now != sig:
                time.sleep(1.0)          # give Windows time to finish setting up the device
                return
            if quiet and not self.quiet():
                return                   # the game is closed: poll now and show what was held
            if not quiet:
                # the user is at the PC: a sleeping mouse is awake by the time its
                # first movement lands here, so a greyed (asleep) reading is re-read
                # at once instead of up to a minute later. That first input is the
                # instant re-read. And while input simply keeps coming - the mouse
                # can sleep during touchpad use, so when the hand comes back there
                # was no pause for the old gate to see (#87) - a poll every few
                # seconds notices the waking too, without a tight poll loop.
                # Only readings whose provider marks them wake-on-input take part:
                # an icon greyed because its device is off stays quiet (#202 review).
                in_now = last_input_ms()
                if in_now is not None:
                    if in_now != prev_input and self.stale_device_shown() \
                            and time.time() - self.input_wake_at >= INPUT_WAKE_GAP:
                        self.input_wake_at = time.time()
                        log.info("input while a reading is greyed: polling at once (#87)")
                        return
                    prev_input = in_now

    def anim_loop(self):
        """Advances charging frames at 30 FPS; other icons are left alone.
        While nothing charges, the thread sleeps until an icon starts its frames instead of
        waking for animation ticks with nothing to animate."""
        step = icons.BREATH_PERIOD / icons.BREATH_FRAMES
        while not self.stop_evt.is_set():
            self.anim_wake.clear()      # before the check: frames set after it wake the wait
            if self.stop_evt.is_set():
                return
            if not any(ic.frames for ic in list(self.icons.values())):
                self.anim_wake.wait()   # DeviceIcon._update or quit() sets it
                continue
            if self.stop_evt.wait(step):
                return
            self.anim_tick += 1
            for ic in list(self.icons.values()):
                ic.tick(self.anim_tick)

    # ---------------- update check
    def refresh_menus(self) -> None:
        """Rebuild the tray menus, so an item that appeared or went away shows up."""
        targets = [ic.icon for ic in list(self.icons.values())]
        if self.placeholder is not None:
            targets.append(self.placeholder)
        for icon in targets:
            try:
                icon.update_menu()
            except Exception:
                pass

    def notify_any(self, text: str, title: str, key: str = "", *, kind: str = "", params=None) -> None:
        """A tray notification from whichever icon is there."""
        icon = next((ic.icon for ic in list(self.icons.values())), None) or self.placeholder
        if icon is not None:
            try:
                self.notify(icon, key, text, title, kind=kind, params=params)
            except Exception as e:
                log.warning("notify: %s", e)

    # ---------------- status file for other apps
    def status_data(self, results: List[DeviceStatus], running: bool = True) -> dict:
        """What status.json holds: every device that has an icon, as the tooltip shows
        it. `running` is false in the file the app leaves behind when it exits."""
        hidden = self._settings_map("hidden")
        devices = []
        for st in results:
            if st.key in hidden:
                continue
            st = with_power_state(st)  # the same charging and full states as the tooltip
            secs = None if st.approx else self.history.seconds_left(st.key, st.level)
            if st.charging or not st.online or not st.charging_known:
                secs = None
            devices.append({
                "key": st.key,
                "name": self.display_name(st),
                "level": st.level,
                "charging": st.charging,
                "full": st.full,
                "charging_known": st.charging_known,
                "online": st.online,
                "asleep": st.asleep,
                "polling_stale": st.polling_stale,
                "kind": self.pictogram(st),
                "approx": st.approx or None,
                "low_alert_at": self.low_for(st),
                "seconds_left": None if secs is None else int(secs),
                "text": describe(st, self.display_name(st), self.time_left_text(st, language="en")),
            })
        now = time.time()
        return {"app": APP_TITLE, "version": VERSION, "running": running,
                "updated": time.strftime("%Y-%m-%dT%H:%M:%S", time.localtime(now)),
                "updated_unix": int(now), "devices": devices}

    def write_status(self, results: List[DeviceStatus]) -> None:
        with self.lock:
            if not self.stopping() and self.cfg.get("status_file"):
                write_json(STATUS_PATH, self.status_data(results))

    # ---------------- quiet while a game is full screen
    def quiet(self) -> bool:
        """True while "Quiet while gaming" is on and a full-screen app is in front."""
        return bool(self.cfg.get("quiet_fullscreen", True)) and fullscreen_app_running()

    def notify(self, icon, key: str, text: str, title: str, *, kind: str = "", params=None) -> None:
        """Show a notification now, or hold it until the full-screen app is gone. Only
        the newest one per device and kind is kept, so a long game ends with one
        "Low battery" per device rather than a pile of them. English text/title
        remain available for logs; kind/params are rendered in the selected
        language only on delivery, including after a game."""
        with self.lock:
            if self.stopping():
                return
            if self.quiet():
                self.held[(key, kind or title)] = (text, title, kind, dict(params or {}))
                log.info("held while full screen: %s", text)
                return
            language = self.cfg.get("language", "en")
            if kind == "low":
                text = low_battery_text(**params, language=language)
                title = self.tr("notification.low_title")
            elif kind == "full":
                text = fully_charged_text(**params, language=language)
                title = self.tr("notification.full_title")
            elif kind == "update":
                text = update_text(params["version"], params.get("install", False), language=language)
                title = self.tr("notification.update_title", app=APP_TITLE)
            elif kind.startswith("notification.update_"):
                text = i18n.translate(kind, language=language, **params)
                title = self.tr("notification.update_title", app=APP_TITLE)
            icon.notify(text, title)

    def flush_held(self) -> None:
        """The full-screen app is gone: show what was held, except a low battery alert
        for a device that has been put on the charger (or topped up) since."""
        with self.lock:
            held, self.held = self.held, {}
        for (key, notice_kind), (text, title, kind, params) in held.items():
            ic = self.icons.get(key)
            st = ic.status if ic is not None else None
            if notice_kind in ("low", "Low battery") and st is not None and (
                    not st.charging_known or st.charging or
                    (st.level is not None and st.level > self.low_for(st))):
                continue
            self.notify_any(text, title, key, kind=kind, params=params)

    def open_update(self) -> None:
        url = self.update.url if self.update else updates.RELEASES_URL
        try:
            import webbrowser
            webbrowser.open(url)
        except Exception as e:
            log.warning("open %s: %s", url, e)

    def update_loop(self):
        """Once a day ask GitHub for the latest release; "Check for updates now" wakes
        it at once. After an update: clean up and show "What's new"."""
        # what the last check found is shown right away, without waiting for the network
        if updates.invalidate_cache_for_repo(self.cfg):
            save_config(self.cfg)                # an offer cached from another repository is dropped
        seen = self.cfg.get("update_latest", "")
        if self.cfg.get("update_check", True) and updates.is_update_available(
                seen, VERSION, current_prerelease=BUILD_CHANNEL == build_info.PRE_RELEASE):
            self.update = updates.Release(seen, self.cfg.get("update_url") or updates.RELEASES_URL)
        self.after_update()
        if self.stop_evt.wait(30):               # let the icons come up first
            return
        # Serialize with a user-triggered installation: cleanup must not consume
        # the staging path of a new attempt while its download/runner is starting.
        if getattr(sys, "frozen", False) and self.update_lock.acquire(blocking=False):
            try:                                    # never in a source folder
                with self.lock:
                    staging = self.cfg.get("update_staging")
                if updates.cleanup(BASE_DIR, staging):
                    install_ok, install_why = updates.can_install(True, BASE_DIR)
                    with self.lock:
                        self.cfg.pop("update_staging", None)
                        self.install_ok, self.install_why = install_ok, install_why
                        save_config(self.cfg)
            finally:
                self.update_lock.release()
        while not self.stop_evt.is_set():
            # cleared before the check: a click on "Check for updates now" during the
            # check wakes the next round instead of being lost
            self.update_wake.clear()
            try:
                last = float(self.cfg.get("update_last", 0) or 0)
            except (TypeError, ValueError):      # a hand-edited settings file: check now
                last = 0.0
            manual, self.update_manual = self.update_manual, False
            if manual or (self.cfg.get("update_check", True)
                          and time.time() - last >= updates.CHECK_EVERY):
                self.check_update(manual)
            self.maybe_auto_update()
            self.update_wake.wait(30 if self.cfg.get("update_auto") is True and self.update else 3600)

    def check_update_now(self) -> None:
        """Menu: "Check for updates now", whether or not the daily check is on."""
        self.update_manual = True
        self.update_wake.set()

    def notify_update(self, key: str, **params) -> None:
        # English for logs; translate at delivery if held while gaming.
        text = i18n.translate(key, **params)
        self.notify_any(text, f"{APP_TITLE} update", kind=key, params=params)

    def check_update(self, manual: bool = False) -> None:
        try:
            rel = updates.fetch_latest(VERSION)
        except Exception as e:
            log.info("update check failed: %s", e)   # offline, rate limit: try again later
            self.cfg["update_last"] = time.time() - updates.CHECK_EVERY + 3 * 3600
            save_config(self.cfg)
            if manual:
                self.notify_update("notification.update_check_failed", error=str(e))
            return
        self.cfg.update(update_last=time.time(), update_latest=rel.version, update_url=rel.url,
                        update_repo=updates.REPO)
        if updates.is_update_available(rel.version, VERSION,
                                       current_prerelease=BUILD_CHANNEL == build_info.PRE_RELEASE):
            log.info("update available: v%s (running v%s)", rel.version, VERSION)
            self.update = rel
            self.refresh_menus()
            if manual or self.cfg.get("update_notified") != rel.version:
                self.cfg["update_notified"] = rel.version
                self.notify_any(update_text(rel.version, self.install_ok), f"{APP_TITLE} update", kind="update",
                                params={"version": rel.version, "install": self.install_ok})
        else:
            self.update = None
            self.refresh_menus()
            if manual:
                self.notify_update("notification.update_current", version=VERSION)
        save_config(self.cfg)

    # ---------------- installing an update
    def update_message_text(self) -> str:
        status = getattr(self, "update_status", "")
        if status == "waiting":
            return self.tr("settings.update_waiting_hint")
        if status == "installing":
            return self.tr("settings.update_installing")
        if status in ("failed", "unavailable"):
            return self.tr("notification.update_failed", error=getattr(self, "update_error", ""))
        return ""

    def _automatic_update_ready(self) -> bool:
        if self.stopping() or fullscreen_app_running():
            return False
        host = getattr(self, "_settings_host", None)
        return host is None or not host.busy_for_update()

    def maybe_auto_update(self) -> bool:
        rel = self.update
        if rel is None or not updates.auto_update_due(self.cfg, rel.version, time.time()):
            return False
        return self.start_update(automatic=True)

    def start_update(self, *, automatic: bool = False) -> bool:
        """Install in-app when possible; otherwise a manual click opens the release."""
        with self.lock:
            if self.stopping() or getattr(self, "update_progress", None) is not None:
                return False
        if automatic and (not getattr(sys, "frozen", False) or self.update is None or
                not updates.auto_update_due(self.cfg, self.update.version, time.time()) or
                not self._automatic_update_ready()):
            return False
        if getattr(sys, "frozen", False):
            self.install_ok, self.install_why = updates.can_install(True, BASE_DIR)
        if not self.install_ok:
            if automatic:
                with self.lock:
                    if self.update is not None and updates.parse_version(self.update.version) is not None:
                        updates.defer_auto_update(self.cfg, self.update.version, time.time(), permanent=True)
                        save_config(self.cfg)
                return False
            if getattr(sys, "frozen", False):
                self.update_status, self.update_error = "unavailable", self.install_why
                self.refresh_menus()
            self.open_update()
            return False
        with self.lock:
            if self.stopping() or getattr(self, "update_progress", None) is not None:
                return False
            if not automatic:
                self.cfg.pop("update_auto_failure", None)
            self.update_status, self.update_error, self.update_progress = "downloading", "", 0
        threading.Thread(target=lambda: self.install_update(automatic=automatic), daemon=True).start()
        return True

    def _wait_automatic_update(self, version: str) -> bool:
        while not self.stopping() and updates.auto_update_due(self.cfg, version, time.time()):
            if self._automatic_update_ready():
                return True
            self.update_status = "waiting"
            event = getattr(self, "stop_evt", None)
            if event is None or event.wait(30):
                return False
        return False

    def install_update(self, *, automatic: bool = False) -> None:
        rel = self.update
        handed_off = False
        permanent_failure = False
        try:
            with self.update_lock:
                if self.stopping():
                    return
                if rel is None or not rel.zip_url:   # only the version is known (the last check)
                    rel = updates.fetch_latest(VERSION)
                    if not updates.is_update_available(
                            rel.version, VERSION, current_prerelease=BUILD_CHANNEL == build_info.PRE_RELEASE):
                        raise ValueError(f"v{VERSION} is already the latest version")
                    self.update = rel
                if automatic and not self._wait_automatic_update(rel.version):
                    return
                if getattr(sys, "frozen", False):
                    self.install_ok, self.install_why = updates.can_install(True, BASE_DIR)
                    if not self.install_ok:
                        permanent_failure = True
                        raise OSError(self.install_why)
                self.update_status = "downloading"
                self.notify_update("notification.update_downloading", version=rel.version)
                staging = updates.staging_dir()
                new_app = updates.download(rel, staging, VERSION, progress=self._update_progress)
                # Once the verified download is complete, failures concern the
                # local installation. Re-downloading cannot repair that state.
                permanent_failure = True
                self.update_progress = 100
                if self.stopping() or (automatic and not self._wait_automatic_update(rel.version)):
                    return
                runner = updates.prepare_runner(BASE_DIR, staging)
                creation_time = updates.current_process_creation_time()
                while True:
                    if automatic and not self._wait_automatic_update(rel.version):
                        return
                    with self.lock:
                        if self.stopping():
                            return
                        # Settings edits/opening share this admission lock: an
                        # earlier readiness observation cannot authorize restart.
                        if automatic:
                            if not updates.auto_update_due(self.cfg, rel.version, time.time()):
                                return
                            if not self._automatic_update_ready():
                                continue
                        if getattr(sys, "frozen", False):
                            self.install_ok, self.install_why = updates.can_install(True, BASE_DIR)
                            if not self.install_ok:
                                raise OSError(self.install_why)
                        self.cfg.update(update_from=VERSION, update_target=rel.version, update_staging=staging,
                                        whats_new_notes={"version": rel.version, "notes": rel.notes,
                                                         "url": rel.url, "date": rel.published})
                        if save_config(self.cfg) is not True:
                            raise OSError("could not save the update state")
                        self.update_status = "installing"
                        self._update_handoff = True
                        updates.start_detached(
                            updates.finish_command(runner, new_app, BASE_DIR, os.getpid(),
                                                   expected_creation_time=creation_time), cwd=runner)
                        handed_off = True
                        break
                log.info("update: v%s downloaded, restarting to install it", rel.version)
        except Exception as e:
            log.warning("update failed: %s", e)
            # The runner did not start, so this is already reported here. Do not
            # report a second failed attempt at the next application startup.
            with self.lock:
                self._update_handoff = False
                if self.cfg.pop("update_target", None) is not None:
                    self.cfg.pop("update_from", None)
                    self.cfg.pop("whats_new_notes", None)
                if rel is not None and updates.parse_version(rel.version) is not None:
                    updates.defer_auto_update(self.cfg, rel.version, time.time(), permanent=permanent_failure)
                try:
                    save_config(self.cfg)
                except Exception as save_error:
                    # Failure reporting must survive an unexpected persistence
                    # exception too. The retry policy still applies in memory.
                    log.warning("save update failure state: %s", save_error)
            self.update_status, self.update_error = "failed", str(e)
            self.update_progress = None
            self.refresh_menus()
            self.notify_update("notification.update_failed", error=str(e))
            return
        finally:
            if not handed_off and getattr(self, "update_status", "") != "failed":
                self.update_progress, self.update_status = None, ""
        self.quit()                                  # the runner waits for this exit

    def _update_progress(self, pct: int) -> None:
        self.update_progress = pct

    # ---------------- after an update: "What's new"
    def after_update(self) -> None:
        """Remember the running version; when it is newer than the one that ran before,
        show the "What's new" window once."""
        if PRETEND_VERSION:
            return
        with self.lock:
            prev = self.cfg.get("last_version")
            prev_channel = self.cfg.get("last_channel", build_info.STABLE)
            had_attempt = "update_from" in self.cfg or "update_target" in self.cfg
            from_version = self.cfg.pop("update_from", None)
            target = self.cfg.pop("update_target", None)
            # Older installers stored the target only alongside cached notes.
            notes = self.cfg.get("whats_new_notes")
            if target is None and from_version is not None and isinstance(notes, dict):
                target = notes.get("version")
            # All updater targets come from the stable release API. A preview
            # still running at the same version has not completed that update.
            failed = isinstance(target, str) and len(target) <= 64 and updates.is_update_available(
                target, VERSION, current_prerelease=BUILD_CHANNEL == build_info.PRE_RELEASE)
            if failed:
                self.cfg.pop("whats_new_notes", None)
                updates.defer_auto_update(self.cfg, target, time.time(), permanent=True)
                self._pending_update_failure = dict(target=target, version=VERSION)
                log.warning("update: v%s was requested, but v%s is still running", target, VERSION)
            if prev != VERSION or prev_channel != BUILD_CHANNEL or had_attempt:
                if had_attempt and not failed:
                    self.cfg.pop("update_auto_failure", None)
                self.cfg["last_version"] = VERSION
                self.cfg["last_channel"] = BUILD_CHANNEL
                save_config(self.cfg)
        if failed:
            self.deliver_update_failure()
            return
        if prev is None:
            # settings from a version before 1.15.0, which did not note its version
            upgraded = bool(getattr(self, "config_existed", False))
        else:
            upgraded = updates.is_update_available(
                VERSION, prev, current_prerelease=(prev_channel == build_info.PRE_RELEASE
                                                   and BUILD_CHANNEL == build_info.STABLE))
        if upgraded and self.cfg.get("whats_new", True):
            self.show_whats_new(from_version or prev or "")

    def deliver_update_failure(self) -> None:
        # Startup may reach update handling before the first poll creates a tray
        # icon. Keep the message until there is a notification target.
        with self.lock:
            pending = getattr(self, "_pending_update_failure", None)
            ready = any(bool(getattr(owner.icon, "visible", False)) for owner in self.icons.values())
            ready = ready or bool(self.placeholder is not None and self.placeholder.visible)
            if self.stopping() or pending is None or not ready:
                return
            self._pending_update_failure = None
        self.notify_update("notification.update_not_completed", **pending)

    def show_whats_new(self, from_version: str = "") -> None:
        with self.lock:
            notes = self.cfg.pop("whats_new_notes", None)
            language = self.cfg.get("language", "en")
            save_config(self.cfg)
        if (BUILD_CHANNEL == build_info.PRE_RELEASE or not isinstance(notes, dict)
                or notes.get("version") != VERSION or not notes.get("notes")):
            notes = release_notes()
        host = self.ui_host
        whatsnew.show(host, VERSION, notes.get("notes", ""), notes.get("url") or updates.RELEASES_URL,
                      from_version=from_version, date=notes.get("date", ""), open_url=self.open_url,
                      language=language)

    def open_url(self, url: str) -> None:
        try:
            import webbrowser
            webbrowser.open(url)
        except Exception as e:
            log.warning("open %s: %s", url, e)

    def stopping(self) -> bool:
        event = getattr(self, "stop_evt", None)
        return event is not None and event.is_set()

    def begin_shutdown(self) -> None:
        """Stop publication and persist before native teardown or session exit."""
        with self.lock:
            if getattr(self, "_shutdown_started", False):
                return
            self._shutdown_started = True
            self.close_day_card()
            log.info("shutdown: stopping publication and saving state")
            self.stop_evt.set()
            runtime = getattr(self, "_polling_runtime", None)
            if runtime is not None:
                runtime.stop_admission()
            for name in ("update_wake", "anim_wake", "theme_evt", "wake", "bt_wake"):
                event = getattr(self, name, None)
                if event is not None:
                    event.set()
            try:
                self.history.save(force=True)
            except Exception:
                log.exception("shutdown: history could not be saved")
            journal = getattr(self, "day_history", None)
            if journal is not None:
                try:
                    journal.save(force=True)
                except Exception:
                    log.exception("shutdown: day history could not be saved")
            if self.cfg.get("status_file"):
                try:
                    write_json(STATUS_PATH, self.status_data([], running=False))
                except Exception:
                    log.exception("shutdown: status file could not be saved")

    def quit(self):
        self.begin_shutdown()
        with self.lock:
            if getattr(self, "_quit_started", False):
                return
            self._quit_started = True
            if getattr(self, "_shutdown_done", None) is None:
                self._shutdown_done = threading.Event()
            done = self._shutdown_done
            owners = list(self.icons.values())
            placeholder = self.placeholder
        try:
            # Closing native windows/processes can wait for another worker. Never
            # hold App.lock here; a Settings reader may itself be requesting quit.
            cleanup = []
            runtime = getattr(self, "_polling_runtime", None)
            transport = getattr(self, "_native_transport", None)
            if runtime is not None:
                cleanup.append(("provider workers", runtime.close))
            if transport is not None:
                cleanup.append(("HID transport", transport.close))
            settings_host = getattr(self, "_settings_host", None)
            if settings_host is not None:
                cleanup.append(("settings", settings_host.close))
            for provider in self.providers:
                if isinstance(provider, AtkKeyboardProvider):
                    cleanup.append(("ATK", provider.close))
                elif isinstance(provider, MchoseK99Provider):
                    cleanup.append(("MCHOSE K99", provider.close))
            for name in ("win_events", "device_events", "bt_watch"):
                target = getattr(self, name, None)
                if target is not None:
                    cleanup.append((name, target.stop))
            cleanup.extend(("device icon", owner.stop) for owner in owners)
            if placeholder is not None:
                cleanup.append(("placeholder", placeholder.stop))
            host = getattr(self, "flyout", None)
            ui_host = getattr(self, "ui_host", None)
            if host is not None:
                cleanup.append(("flyout", host.stop))
            if ui_host is not None and ui_host is not host:
                cleanup.append(("UI host", ui_host.stop))
            for name, close in cleanup:
                started = time.monotonic()
                log.info("shutdown: closing %s", name)
                try:
                    if close() is False:
                        log.warning("shutdown: %s cleanup unconfirmed; ownership retained until process exit", name)
                except Exception:
                    log.exception("shutdown: %s cleanup failed", name)
                finally:
                    log.info("shutdown: finished %s in %.3f s", name, time.monotonic() - started)
        finally:
            done.set()

    def start_tray_history_cleanup(self):
        """Only the normal frozen app owns this executable's shell preferences."""
        if sys.platform != "win32" or not getattr(sys, "frozen", False) or not _pystray_known():
            return
        try:
            # run() calls this before launching the first polling/icon worker.
            # Capture the old visibility now; preparing in the cleanup thread
            # can lose that preference if Explorer registers the new row first.
            prepared = tray_history.prepare(sys.executable)
            threading.Thread(target=self.cleanup_tray_history, args=(prepared,),
                             name="tray-history-cleanup", daemon=True).start()
        except Exception:
            log.warning("tray history: unable to start migration", exc_info=True)

    def cleanup_tray_history(self, prepared=None):
        if prepared is None:
            try:
                # Usually precedes the first ADD. If Explorer wins the race,
                # prepare preserves its existing master preference instead.
                prepared = tray_history.prepare(sys.executable)
            except Exception:
                log.warning("tray history: unable to prepare migration", exc_info=True)
                return
        # Explorer creates its cache asynchronously. Keep registry/disk work off
        # icon, animation and Settings threads, and stop promptly with the app.
        for _ in range(30):
            if self.stop_evt.wait(1):
                return
            result = tray_history.reconcile(sys.executable, DATA_DIR, prepared)
            if result.status == "pending":
                continue
            if result.status == "error":
                log.warning("tray history: %s", result.error)
            elif result.removed or result.visibility_migrated:
                log.info("tray history: removed %d old records (visibility migrated: %s)",
                         result.removed, result.visibility_migrated)
            return
        log.info("tray history: shell preference not ready; migration deferred")

    def _on_device_change(self, reason: str) -> None:
        """A receiver arrived or left, a Bluetooth link came up, or the PC resumed.

        Runs on the watcher's timer thread. A full poll is what makes a cable,
        a dongle or a dock visible on screen at once instead of at the next
        interval; the signature check in wait_next() stays as the fallback.
        """
        self.device_event_at = time.monotonic()
        self.device_event_reason = reason
        self.wake.set()

    def run(self):
        log.info("start v%s", VERSION)
        try:
            self.start_tray_history_cleanup()
            # A hidden top-level owner receives session broadcasts even while the
            # first device poll is still running. It never shows a loading icon.
            self.show_placeholder(False, ensure_owner=True)
            with self.lock:
                if self.stopping():
                    return
                self.start_native_transport()
            worker = threading.Thread(target=self.loop, daemon=True)
            worker.start()
            self.device_events = device_events.DeviceEventWatcher(self._on_device_change)
            log.info("device events: %s", "on" if self.device_events.start() else "unavailable")
            threading.Thread(target=self.theme_loop, daemon=True).start()
            threading.Thread(target=self.anim_loop, daemon=True).start()
            threading.Thread(target=self.bt_loop, daemon=True).start()
            threading.Thread(target=self.update_loop, daemon=True).start()
            # The flyout's tkinter thread starts on the first menu or window (show()/call()
            # start it, ~70 ms): starting it here kept about 4 MB of Tcl/Tk in memory for
            # sessions that never open the menu.
            self.report_hid_backend_failure()
            self.report_custom_icon_failure()
            stop_file = verification_stop_file()
            while not self.stop_evt.is_set():
                if stop_file and os.path.isfile(stop_file):
                    break
                self.stop_evt.wait(0.1 if stop_file else 1)
        except KeyboardInterrupt:
            pass
        finally:
            self.quit()
            # A tray/Settings daemon may own cleanup. Let it close the companion
            # before main returns; repeated quit calls themselves never wait.
            done = getattr(self, "_shutdown_done", None)
            if done is not None and not done.wait(5):
                log.warning("shutdown: native cleanup exceeded five seconds")
        time.sleep(0.5)


def dump_hid() -> List[str]:
    if hid is None:
        return ["HID support unavailable: " + HID_BACKEND_ERROR] if HID_BACKEND_ERROR else ["hidapi is not installed"]
    lines = []
    try:
        devs = hid.enumerate()
    except Exception as e:
        return [f"hid.enumerate: {e}"]
    for d in sorted(devs, key=lambda x: (x["vendor_id"], x["product_id"], x.get("interface_number", 0))):
        lines.append(
            f"VID={d['vendor_id']:04x} PID={d['product_id']:04x} if={d.get('interface_number')} "
            f"usage={d.get('usage_page', 0):04x}:{d.get('usage', 0):04x} "
            f"'{d.get('manufacturer_string') or ''}' '{d.get('product_string') or ''}'")
    return lines


def _probe_emit(sections):
    """Show the probe's output.

    In a console this prints. Without one - a windowed build started plainly,
    where `print()` goes nowhere - the text goes to `HaloBattery-probe.txt`
    next to the executable and is opened with the default editor, so a probe
    run is never silent (this is how the first probe build looked blank in #28).
    """
    text = "\n".join(sections)
    if sys.stdout is not None:
        try:
            print(text)
            return None
        except (OSError, ValueError):
            pass
    if getattr(sys, "frozen", False):
        base = os.path.dirname(os.path.abspath(sys.executable))
    else:
        base = os.getcwd()
    path = os.path.join(base, "HaloBattery-probe.txt")
    try:
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(text + "\n")
    except OSError:
        path = os.path.join(tempfile.gettempdir(), "HaloBattery-probe.txt")
        with open(path, "w", encoding="utf-8") as fh:
            fh.write(text + "\n")
    try:
        os.startfile(path)
    except OSError:
        pass
    return path


def probe():
    """Console mode: a single poll with verbose output."""
    # providers can deepen their diagnostics for this run (the Corsair receiver
    # family logs every write and every frame; see #28)
    os.environ["HALO_PROBE"] = "1"
    # device names come from Windows and may contain any characters; a cp1252
    # console would otherwise crash on them
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    app = App.__new__(App)
    app.cfg = load_config()
    app.providers = make_providers(jbl_listen_first=JBL_PROBE_LISTEN_S)
    app.bt = BluetoothProvider(native=True)
    res = []
    sections = []
    for p in app.providers + [app.bt]:
        if isinstance(p, PlayStationProvider):
            p.switch_bluetooth = bool(app.cfg.get("playstation_full_mode", False))
        res += p.poll()
        sections.append("\n".join(p.diagnostics()))
    sections.append("\n=== Summary ===")
    for s in res:
        sections.append(describe(s))
    if not res:
        sections.append("Nothing found.")
    # always list every HID device: the case worth dumping is a device that did
    # not answer while others did, and that never reaches the branch above
    sections.append("\nAll HID devices:")
    sections.append("\n".join(dump_hid()))
    _probe_emit(sections)


def show_whats_new_only() -> None:
    """--whats-new: show the "What's new" window of this version and exit (no tray)."""
    app = App.__new__(App)
    app.cfg = load_config()
    app.flyout = None
    host = flyout.FlyoutHost()
    notes = release_notes()
    closed = whatsnew.show(host, VERSION, notes["notes"], notes["url"], from_version="", date=notes["date"],
                           open_url=app.open_url, language=app.cfg.get("language", "en"))
    closed.wait()
    host.stop()


def main():
    global VERSION, PRETEND_VERSION
    # before any window exists: without it Windows draws the app at 100 % and
    # stretches it on a scaled screen, which made the menu text small and blurry
    flyout.enable_dpi_awareness()
    if "--probe" in sys.argv:
        # Do not let a generic probe interleave with the app or a targeted
        # diagnostic. Keep its kernel lease until process exit, including when
        # a synchronous native call does not return.
        from halo.diagnostic_guard import InstanceGuard
        global _probe_instance_guard
        error = None
        try:
            _probe_instance_guard = InstanceGuard()
            if not _probe_instance_guard.acquire():
                _probe_instance_guard.close()
                error = "probe: HaloBattery or another diagnostic is running"
        except OSError:
            error = "probe: exclusive device access unavailable"
        if error is not None:
            log.error("%s", error)
            if sys.stderr is not None:
                try:
                    print(error, file=sys.stderr)
                except (OSError, ValueError):
                    pass  # A missing/unusable console must not permit polling.
            raise SystemExit(1)
        probe()
        return
    try:
        finish = updates.parse_finish_args(sys.argv)
        creation_time = updates.parse_finish_creation_time(sys.argv)
    except ValueError as e:
        log.error("update: %s", e)
        return
    if finish is not None:
        # a copy of this app in %TEMP%: put the downloaded version in place and start it
        app_dir, new_app, pid = finish
        log.info("update: installing %s into %s (old pid %d)", new_app, app_dir, pid)
        updates.finish_update(app_dir, pid, new_app, expected_creation_time=creation_time)
        return
    if "--pretend-version" in sys.argv:
        i = sys.argv.index("--pretend-version")
        if i + 1 < len(sys.argv) and updates.parse_version(sys.argv[i + 1]):
            PRETEND_VERSION = VERSION = sys.argv[i + 1].lstrip("vV")
            log.info("pretending to be v%s (update test)", VERSION)
    if "--whats-new" in sys.argv:
        show_whats_new_only()
        return
    if not single_instance():
        return
    set_app_id()                   # before the tray icons: notifications say "HaloBattery"
    # Observer profiles must not repoint the real user startup registration.
    if not verification_stop_file():
        # the app used to be called "Battery Tray": pick up its settings and autostart
        if migrate_legacy_config():
            log.info("settings migrated from %%APPDATA%%\\%s", LEGACY_NAME)
        if migrate_legacy_autostart():
            log.info("autostart entry migrated from %s", LEGACY_NAME)
        elif refresh_autostart():
            log.info("autostart entry now points at %s", sys.executable)
        if sync_installed_version():
            log.info("uninstall entry now shows v%s", VERSION)
    App().run()


if __name__ == "__main__":
    main()
