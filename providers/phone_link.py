"""Read only Phone Link's selected-device companion cache, never the phone.

File-format evidence (independently implemented; no upstream code copied):
PaulBayfield/devices.bayfield.dev, revision 4cd6e3c4fc3b7d61837e60b933318e51b620d253,
agent/src/devices/phonelink/__init__.py:47-111; krisgfx9/Wireless-Device-Battery-Monitor,
revision bbc203045b185ce3f0b1fe66597830515822e849, src/drivers/phonelink.cpp:79-109.
The observed 1.26092.119.0 header/status-row shape is checked explicitly below.
Identity uses the per-entry Metadata.Id, not the shared outer metadata group.

This is an undocumented, localized Windows 11 cache, not a real-time API. Even
its connected label can be stale. Previously accepted values remain explicitly
last-reported; an ancient cache cannot seed a level on cold startup.
No device request, app launch, network, service activation or private-content
database access is performed. See docs/protocols.md#phone-link-selected-cache.
"""
from __future__ import annotations

from dataclasses import dataclass
import base64
import binascii
import io
import json
import math
import os
from pathlib import Path
import re
import stat
import sys
import time
import unicodedata
import uuid

from .base import DeviceStatus, Provider


PACKAGE = "Microsoft.YourPhone_8wekyb3d8bbwe"
MAX_BYTES = 1024 * 1024
FRESH_CACHE_AGE = 300.0
# Admission policy for a previously unseen cached reading, not a heartbeat or
# a sensor timestamp. Once admitted, an unchanged reading is kept as last-known.
INITIAL_CACHE_MAX_AGE = 3 * 3600.0
CLOCK_TOLERANCE = 5.0
CARD_PATH = Path("LocalState", "StartMenu", "StartMenuCompanion.json")
IDENTITY_PATH = Path("LocalCache", "DeviceMetadataStorage.json")
_CONNECTED_SUFFIX = " - Connected to your PC"
# Phone Link fills "Battery {0} remaining[, charging | , power saving]" with
# the percentage formatted by the Windows region. Across Windows' regions that
# is "24%", "24 %" (lt-LT, fr-FR, de-DE), "%24" (tr-TR), "% 24" (eu-ES) or
# "24\u066a" (ur-IN, ar-SO); the space may be a no-break or narrow no-break one.
_SPACE = "[ \u00a0\u202f]?"
_PERCENT = "[%\u066a]"
_BATTERY = re.compile(
    f"Battery (?:(?P<after>[0-9]{{1,3}}){_SPACE}{_PERCENT}|{_PERCENT}{_SPACE}(?P<before>[0-9]{{1,3}}))"
    " remaining(?:(?P<charging>, charging)|, power saving)?")
# Any display language: Phone Link translates the words but always fills in the
# level with digits and a percent sign. Such a label must hold exactly one
# number, next to a percent sign (optionally after one regional space).
_SPACES = " \u00a0\u202f"
_PERCENT_SIGNS = "%\u066a\uff05"
# Hyphen-minus, hyphen, non-breaking hyphen, figure dash, en dash, minus sign,
# small and fullwidth hyphen-minus: any of them right before the number is a sign.
_MINUS_SIGNS = "-\u2010\u2011\u2012\u2013\u2212\ufe63\uff0d"
_DIGITS = re.compile(r"\d+")
ICON_MAX_BYTES = 64 * 1024
ICON_MAX_SIDE = 128
_MESSAGES = {
    "stale": ("state.phone_link_stale", "Phone Link status is out of date; open Phone Link to refresh"),
    "unavailable": ("state.phone_link_unavailable", "Phone Link battery status unavailable"),
}


@dataclass(frozen=True)
class CacheSnapshot:
    card: dict
    metadata: dict
    card_mtime: float


def _text(value, limit=256):
    return (type(value) is str and 0 < len(value) <= limit
            and not any(ord(c) < 32 or 0xD800 <= ord(c) <= 0xDFFF for c in value))


def _unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError("duplicate cache key")
        result[key] = value
    return result


def _invalid_constant(_value):
    raise ValueError("invalid cache number")


def _bounded_shape(value):
    pending = [(value, 0)]
    count = 0
    while pending:
        node, depth = pending.pop()
        count += 1
        if count > 12000 or depth > 24:
            raise ValueError("cache structure too large")
        if isinstance(node, dict):
            if len(node) + len(pending) + count > 12000:
                raise ValueError("cache structure too large")
            pending.extend((child, depth + 1) for child in node.values())
        elif isinstance(node, list):
            if len(node) + len(pending) + count > 12000:
                raise ValueError("cache structure too large")
            pending.extend((child, depth + 1) for child in node)
        elif isinstance(node, str) and len(node) > MAX_BYTES:
            raise ValueError("cache string too large")


def _stamp(info):
    return info.st_dev, info.st_ino, info.st_size, info.st_mtime_ns


def _no_links(path):
    for parent in (path, *path.parents):
        info = parent.lstat()
        if stat.S_ISLNK(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
            raise ValueError("linked cache path refused")


def _read_document(path):
    _no_links(path)
    with path.open("rb") as stream:
        before = os.fstat(stream.fileno())
        if not stat.S_ISREG(before.st_mode) or not 0 < before.st_size <= MAX_BYTES:
            raise ValueError("cache file size refused")
        raw = stream.read(MAX_BYTES + 1)
        after = os.fstat(stream.fileno())
    if len(raw) > MAX_BYTES or _stamp(before) != _stamp(after):
        raise OSError("cache changed during read")
    value = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=_unique_object,
                       parse_constant=_invalid_constant)
    _bounded_shape(value)
    if not isinstance(value, dict):
        raise ValueError("cache root refused")
    return value, after


def _read_snapshot(package_root=None):
    """The single injectable local-I/O boundary; no I/O at import/construction."""
    if package_root is None:
        local = os.environ.get("LOCALAPPDATA")
        if sys.platform != "win32" or not local:
            return None
        package_root = Path(local) / "Packages" / PACKAGE
    root = Path(package_root)
    card_path, metadata_path = root / CARD_PATH, root / IDENTITY_PATH
    # A producer can atomically replace either file while the other is read.
    # At most one retry; no locks or writes to Phone Link's private state.
    for attempt in range(2):
        try:
            card, card_info = _read_document(card_path)
            metadata, metadata_info = _read_document(metadata_path)
            if (_stamp(card_path.stat()) == _stamp(card_info)
                    and _stamp(metadata_path.stat()) == _stamp(metadata_info)):
                return CacheSnapshot(card, metadata, card_info.st_mtime)
        except FileNotFoundError:
            return None
        except OSError:
            if attempt:
                raise
    raise OSError("cache snapshot changed")


def selected_identity(card, metadata):
    """Bind the card's selected name to ONE linked mobile's per-entry UUID."""
    if not isinstance(card, dict) or card.get("type") != "AdaptiveCard":
        return None
    speak = card.get("speak")
    if not _text(speak, 320):
        return None
    linked = _linked_entries(metadata)
    if linked is None:
        return None
    if is_english(card):
        name = speak[:-len(_CONNECTED_SUFFIX)]
    else:
        # The words after " - " are translated; the name before it is the
        # phone's own. Connection is then confirmed by the status icon only.
        names = {inner.get("DisplayName") for _wrapper, inner in linked}
        fits = [n for n in names if _text(n) and speak.startswith(n + " - ")
                and speak[len(n) + 3:].strip()]
        if len(fits) != 1 or not connected_icon(card):
            return None
        name = fits[0]
    if not _text(name):
        return None
    matches = {}
    for wrapper, inner in linked:
        if inner.get("DisplayName") == name:
            # The same metadata file can contain Windows PCs. IsLinked alone
            # is not a phone classification. Unknown platforms fail closed.
            platform = inner.get("OsName")
            ident = wrapper.get("Id")
            if type(platform) is not str or platform.casefold() not in ("android", "ios"):
                return None
            if not _text(ident, 36) or len(ident) != 36:
                return None
            try:
                parsed = uuid.UUID(ident)
            except ValueError:
                return None
            if parsed.int == 0:
                return None
            matches[str(parsed)] = name
    if len(matches) != 1:
        return None
    ident, name = next(iter(matches.items()))
    return "phone_link:" + ident, name


def _linked_entries(metadata):
    """(Metadata wrapper, inner metadata) of every linked entry; None if malformed."""
    groups = metadata.get("DeviceMetadatas") if isinstance(metadata, dict) else None
    if not isinstance(groups, dict) or len(groups) > 64:
        return None
    linked, count = [], 0
    for entries in groups.values():
        if not isinstance(entries, list):
            return None
        count += len(entries)
        if count > 256:
            return None
        for entry in entries:
            if not isinstance(entry, dict) or entry.get("IsLinked") is not True:
                continue
            wrapper = entry.get("Metadata")
            inner = wrapper.get("Metadata") if isinstance(wrapper, dict) else None
            if isinstance(inner, dict):
                linked.append((wrapper, inner))
    return linked


def is_english(card):
    speak = card.get("speak") if isinstance(card, dict) else None
    return _text(speak, 320) and speak.endswith(_CONNECTED_SUFFIX)


def connected_icon(card):
    """Phone Link's connected status icon is a green disc with a check mark.

    It is the same picture in every display language, so it confirms the
    connection when the words cannot be read. Anything else (grey, red, a
    different shape, an unreadable or oversized image) is not a confirmation.
    """
    try:
        item = card["body"][5]["columns"][1]["items"][0]
        url = item.get("url")
        if item.get("type") != "Image" or type(url) is not str:
            return False
        prefix = "data:image/png;base64,"
        if not url.startswith(prefix) or len(url) > ICON_MAX_BYTES * 2:
            return False
        raw = base64.b64decode(url[len(prefix):], validate=True)
        if not 0 < len(raw) <= ICON_MAX_BYTES:
            return False
        from PIL import Image  # bundled; only imported for non-English cards
        with Image.open(io.BytesIO(raw)) as image:
            if image.format != "PNG" or not all(8 <= side <= ICON_MAX_SIDE for side in image.size):
                return False
            pixels = list(image.convert("RGBA").getdata())
    except Exception:  # noqa: BLE001 - any undecodable icon is simply not a confirmation
        return False
    solid = [(r, g, b) for r, g, b, a in pixels if a >= 200]
    green = sum(1 for r, g, b in solid if g >= 90 and g - r >= 40 and g - b >= 40)
    return len(solid) >= 0.3 * len(pixels) and green >= 0.9 * len(solid)


def _level_any_language(text):
    """The one percentage in a translated label, or None."""
    if not _text(text, 100):
        return None
    runs = list(_DIGITS.finditer(text))
    if len(runs) != 1:
        return None
    digits = runs[0].group()
    # One script only, at most three digits, no padding: "52", "\u0665\u0662".
    scripts = {unicodedata.name(c, "").rsplit(" ", 1)[0] for c in digits}
    if len(digits) > 3 or len(scripts) != 1 or (len(digits) > 1 and int(digits[0]) == 0):
        return None
    after, before = text[runs[0].end():], text[:runs[0].start()][::-1]

    def sign(side):
        side = side[1:] if side[:1] and side[0] in _SPACES else side
        return side[:1] != "" and side[0] in _PERCENT_SIGNS
    if not (sign(after) or sign(before)):
        return None

    def negative(index):
        # The character before index, skipping invisible direction marks (LRM, ALM).
        index -= 1
        while index >= 0 and unicodedata.category(text[index]) == "Cf":
            index -= 1
        return index >= 0 and text[index] in _MINUS_SIGNS
    start = runs[0].start()
    if negative(start):
        return None
    if not sign(after):                     # "%52" / "% 52": the sign comes first
        start -= 2 if before[:1] in tuple(_SPACES) else 1
        if negative(start):
            return None
    level = int(digits)
    return level if level <= 100 else None


def _battery_any_language(columns):
    image, container = columns[4]["items"][0], columns[6]["items"][0]
    if image["type"] != "Image" or container["type"] != "Container":
        return None
    block = container["items"][0]
    if block["type"] != "TextBlock":
        return None
    levels = {_level_any_language(image.get("tooltip")),
              _level_any_language(container.get("tooltip")),
              _level_any_language(block.get("text"))}
    if len(levels) != 1 or None in levels:
        return None
    # The words saying "charging" or "power saving" are not known here.
    return levels.pop(), None


def battery_from_card(card, english=True):
    """Only the known header status row, never arbitrary card/notification text."""
    try:
        row = card["body"][5]
        if row["type"] != "ColumnSet":
            return None
        columns = row["columns"]
        if not english:
            return _battery_any_language(columns)
        readings = []
        for index, expected in ((4, "Image"), (6, "Container")):
            column = columns[index]
            if column["type"] != "Column":
                return None
            item = column["items"][0]
            if item["type"] != expected:
                return None
            label = item.get("tooltip")
            if not _text(label, 100):
                return None
            match = _BATTERY.fullmatch(label)
            level = int(match["after"] or match["before"]) if match else None
            if level is None or level > 100:
                return None
            # Bare "remaining" and "power saving" prove percentage, not charger
            # state. Only explicitly reported charging is known.
            readings.append((level, True if match["charging"] else None))
        return readings[0] if readings[0] == readings[1] else None
    except (KeyError, IndexError, TypeError):
        return None


class PhoneLinkProvider(Provider):
    name = "phone_link"

    def __init__(self, *, snapshot_reader=None, clock=None):
        self._reader = snapshot_reader
        self._clock = clock if clock is not None else time.time
        self._diag = []
        self._accepted = None  # one (UUID key, mtime, percent, charger), never a card/metadata DOM

    def poll(self):
        self._diag = []
        try:
            snapshot = (self._reader or _read_snapshot)()
            if not isinstance(snapshot, CacheSnapshot):
                self._accepted = None
                self._diag.append("[Phone Link] companion cache unavailable")
                return []
            identity = selected_identity(snapshot.card, snapshot.metadata)
            if identity is None:
                self._accepted = None
                self._diag.append("[Phone Link] selected mobile identity unavailable or ambiguous")
                return []
            if self._accepted is not None and self._accepted[0] != identity[0]:
                self._accepted = None
            now, modified = self._clock(), snapshot.card_mtime
            if (type(now) not in (int, float) or type(modified) not in (int, float)
                    or not math.isfinite(now) or not math.isfinite(modified)):
                self._accepted = None
                return [self._unavailable(identity, "unavailable")]
            age = now - modified
            if age < -CLOCK_TOLERANCE:
                self._accepted = None
                return [self._unavailable(identity, "stale")]
            reading = battery_from_card(snapshot.card, english=is_english(snapshot.card))
            if reading is None:
                self._accepted = None
                return [self._unavailable(identity, "unavailable")]
            level, charging = reading
            signature = (identity[0], modified, level, charging)
            if age > INITIAL_CACHE_MAX_AGE and signature != self._accepted:
                self._accepted = None
                return [self._unavailable(identity, "stale")]
            self._accepted = signature
            if age > FRESH_CACHE_AGE:
                self._diag.append("[Phone Link] last-reported level retained; connection and charging unconfirmed")
                key, name = identity
                return [DeviceStatus(key, name, level, False, False, self.name,
                    kind="phone", charging_known=False,
                    ui_message="state.phone_link_last_reported", ui_params={"level": level})]
            self._diag.append("[Phone Link] selected companion-cache level accepted; measurement time unverified")
            key, name = identity
            return [DeviceStatus(key, name, level, charging is True, True, self.name,
                                 kind="phone", charging_known=charging is not None)]
        except (OSError, ValueError, TypeError, RecursionError):
            self._accepted = None
            # No raw exception strings, paths, card text or metadata are logged.
            self._diag.append("[Phone Link] companion cache unreadable or unsupported")
            return []

    def _unavailable(self, identity, reason):
        message, text = _MESSAGES[reason]
        self._diag.append("[Phone Link] " + reason + "; percentage withheld")
        key, name = identity
        # Expected source unavailability, not a failed native poll. Keeping
        # polling_stale False preserves the specific translated ui_message.
        return DeviceStatus(key, name, None, False, False, self.name, text,
                            kind="phone", charging_known=False, ui_message=message)

    def diagnostics(self):
        return list(self._diag)
