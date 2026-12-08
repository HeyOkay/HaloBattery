"""Gentle access to the list of HID devices.

hidapi's hid.enumerate() briefly opens EVERY HID device on the system (the
keyboard included) to read its attributes, even when filtering by vendor id.
Doing that every couple of seconds can upset sensitive devices such as
high-polling-rate keyboards. So:

  * interface_paths() lists the HID device paths through the Windows
    configuration manager (cfgmgr32) WITHOUT opening any device. It is cheap
    and is what the app uses to notice devices being plugged in or removed.
  * enumerate(vid) returns hid.enumerate(vid), but only calls hidapi when the
    device list has actually changed since the last call; otherwise it returns
    the cached result. If no device with that vendor id is present at all,
    hidapi is not called.

On other platforms (and in tests) it falls back to plain hid.enumerate().
"""
from __future__ import annotations

import ctypes
import itertools
import re
import sys
import threading
import time
from typing import Dict, FrozenSet, List, Optional, Tuple

try:
    import hid
except ImportError:          # pragma: no cover
    hid = None

_lock = threading.Lock()
_cache: Dict[int, Tuple[FrozenSet[str], List[dict]]] = {}
_short_at: Dict[int, float] = {}      # vid -> when a short result was last re-read
# vid -> the ticket of the snapshot in _cache: a refresh that read the devices earlier
# (lower ticket) never replaces a newer list, whatever order the calls finish in (#718)
_cache_ticket: Dict[int, int] = {}
_inflight: Dict[int, "_Refresh"] = {}  # vid -> the newest hid.enumerate(vid) still running
_tickets = itertools.count(1)          # next() is atomic under the GIL
_stats = {"hidapi": 0, "cached": 0, "skipped": 0, "short": 0}

# hidapi opens every device it lists to read its attributes, so it can return fewer entries
# than there are interfaces for that vendor: a collection it could not open right then is
# simply missing. The path set is unchanged by that, so the short list would be cached until
# the device is unplugged. Re-read when the cached result is short, but at most this often -
# a collection that is permanently unopenable must not turn every call into an enumeration.
SHORT_RETRY = 30.0

# USB paths carry the vendor id as "VID_054C"; Bluetooth HID paths use
# "VID&0002054C" (eight hex digits, the vendor id is the low four). Match both.
_VID_RE = re.compile(r"vid[_&]([0-9a-f]{4,8})")


def _path_vids(path: str) -> FrozenSet[int]:
    return frozenset(int(m.group(1)[-4:], 16) for m in _VID_RE.finditer(path))


class _GUID(ctypes.Structure):
    _fields_ = [("Data1", ctypes.c_ulong), ("Data2", ctypes.c_ushort),
                ("Data3", ctypes.c_ushort), ("Data4", ctypes.c_ubyte * 8)]


# GUID_DEVINTERFACE_HID {4D1E55B2-F16F-11CF-88CB-001111000030}
_HID_GUID = _GUID(0x4D1E55B2, 0xF16F, 0x11CF, (ctypes.c_ubyte * 8)(0x88, 0xCB, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30))
_CR_SUCCESS = 0x00
_CR_BUFFER_SMALL = 0x1A
_PRESENT = 0x00              # CM_GET_DEVICE_INTERFACE_LIST_PRESENT

_cfgmgr = None
if sys.platform == "win32":
    try:
        _cfgmgr = ctypes.WinDLL("cfgmgr32")
        _cfgmgr.CM_Get_Device_Interface_List_SizeW.argtypes = [
            ctypes.POINTER(ctypes.c_ulong), ctypes.POINTER(_GUID), ctypes.c_wchar_p, ctypes.c_ulong]
        _cfgmgr.CM_Get_Device_Interface_List_SizeW.restype = ctypes.c_ulong
        _cfgmgr.CM_Get_Device_Interface_ListW.argtypes = [
            ctypes.POINTER(_GUID), ctypes.c_wchar_p, ctypes.c_wchar_p, ctypes.c_ulong, ctypes.c_ulong]
        _cfgmgr.CM_Get_Device_Interface_ListW.restype = ctypes.c_ulong
    except (OSError, AttributeError):
        _cfgmgr = None


def interface_paths() -> Optional[FrozenSet[str]]:
    """Paths of the present HID interfaces, lower-case, without opening any device.
    None if the configuration manager is not available (non-Windows)."""
    if _cfgmgr is None:
        return None
    for _ in range(4):                       # the list can grow between the two calls
        size = ctypes.c_ulong(0)
        if _cfgmgr.CM_Get_Device_Interface_List_SizeW(ctypes.byref(size), ctypes.byref(_HID_GUID),
                                                      None, _PRESENT) != _CR_SUCCESS:
            return None
        buf = ctypes.create_unicode_buffer(size.value + 1)
        rc = _cfgmgr.CM_Get_Device_Interface_ListW(ctypes.byref(_HID_GUID), None, buf,
                                                   size.value + 1, _PRESENT)
        if rc == _CR_BUFFER_SMALL:
            continue
        if rc != _CR_SUCCESS:
            return None
        raw = ctypes.wstring_at(ctypes.addressof(buf), size.value)
        return frozenset(p.lower() for p in raw.split("\0") if p)
    return None


def vendor_present(paths: FrozenSet[str], vid: int) -> bool:
    return any(vid in _path_vids(p) for p in paths)


def paths_for(paths: FrozenSet[str], vid: int) -> List[str]:
    """The present interfaces of one vendor. hidapi lists one entry per collection, so this
    is the number of entries a complete result has."""
    return [p for p in paths if vid in _path_vids(p)]


def present_vids(paths: FrozenSet[str]) -> FrozenSet[int]:
    out = set()
    for p in paths:
        out |= _path_vids(p)
    return frozenset(out)


def depends_on(paths: FrozenSet[str], vid: int) -> FrozenSet[str]:
    """The interfaces a cached hid.enumerate(vid) result depends on: the vendor's own, plus
    any whose path names no vendor (a Bluetooth LE HID path, ``\\?\\BTHLE\\DEV_<mac>``,
    could belong to anyone). For vid 0 (every device), all of them.

    hidapi opens every HID device on the PC to build any list, so a device Windows is still
    setting up can hold that call for seconds, and while it does every other list waits
    behind it (#660: plugging a mouse's cable in froze a headset's icon too). Keying each
    vendor on its own interfaces means a device arriving leaves the other vendors' lists
    cached, so their readers never make that call."""
    if not vid:
        return paths
    return frozenset(p for p in paths if vid in _path_vids(p) or not _path_vids(p))


class _Refresh:
    """One hid.enumerate(vid) in flight, for the devices in `key`."""

    def __init__(self, key: FrozenSet[str], ticket: int):
        self.key, self.ticket = key, ticket
        self.done = threading.Event()
        self.result: List[dict] = []
        self.error: Optional[BaseException] = None


def _store_locked(vid: int, key: FrozenSet[str], result: List[dict], ticket: int) -> None:
    if ticket > _cache_ticket.get(vid, 0):
        _cache[vid] = (key, result)
        _cache_ticket[vid] = ticket


def enumerate(vid: int = 0) -> List[dict]:  # noqa: A001  (mirrors hid.enumerate)
    """hid.enumerate(vid), re-run only when this vendor's HID interfaces change.

    Two readers of one vendor can miss at once (#718 review). A second reader asking for
    the same devices waits for the call already running instead of starting another slow
    one; a reader that sees different devices starts its own. Each call carries a ticket
    taken before it looked at the devices, and only a newer ticket replaces the cached
    list, so an older call that returns last cannot put back a list that is out of date.
    Cache hits and other vendors never wait on any of this."""
    if hid is None:
        return []
    ticket = next(_tickets)
    paths = interface_paths()
    if paths is None:                        # no cfgmgr32: nothing to compare against
        _stats["hidapi"] += 1
        return hid.enumerate(vid)
    key = depends_on(paths, vid)
    with _lock:
        if vid and not vendor_present(paths, vid):
            _store_locked(vid, key, [], ticket)
            _stats["skipped"] += 1
            return []
        hit = _cache.get(vid)
        if hit is not None and hit[0] == key:
            # A short result means hidapi could not open one of the vendor's collections and
            # left it out. Serving that from the cache would hide the collection for the life
            # of the process, so ask again - rate limited, because a permanently unopenable
            # collection would otherwise cost a full enumeration on every single call.
            short = len(hit[1]) < len(paths_for(paths, vid))
            if not short or time.time() - _short_at.get(vid, 0.0) < SHORT_RETRY:
                _stats["cached"] += 1
                return list(hit[1])
            _short_at[vid] = time.time()
            _stats["short"] += 1
        running = _inflight.get(vid)
        joined = running is not None and running.key == key
        if not joined:
            running = _inflight[vid] = _Refresh(key, ticket)
    if joined:
        running.done.wait()
        if running.error is not None:
            raise running.error
        return list(running.result)
    # Outside the lock: a call held up by a device Windows is still setting up must not
    # keep the other vendors from their cached lists meanwhile (#660).
    try:
        result = hid.enumerate(vid)
    except BaseException as e:
        running.error = e
        raise
    else:
        running.result = result
        with _lock:
            _stats["hidapi"] += 1
            _store_locked(vid, key, result, running.ticket)
        return list(result)
    finally:
        with _lock:
            if _inflight.get(vid) is running:
                del _inflight[vid]
        running.done.set()


def stats() -> Dict[str, int]:
    return dict(_stats)


# --- report lengths -------------------------------------------------------------
# hidapi 0.15 on Windows leaves input/output/feature_report_byte_length out of the
# enumeration entirely. A provider that read a missing length as 0 skipped the very
# collection it was written for (#656: the Fractal Scape reader never ran on Windows).
# report_length() fills the gap from Windows' own HID parser - a zero-access open
# (no read/write rights, nothing sent to the device) and HidP_GetCaps, cached per
# collection path - and returns None when the length is still unknown.

_LENGTH_FIELDS = {"input_report_byte_length": 0, "output_report_byte_length": 1,
                  "feature_report_byte_length": 2}
_caps_lock = threading.Lock()
# path -> (input, output, feature) once Windows answered, or the monotonic time of a
# failed lookup: a transient open or parser failure is retried after _CAPS_RETRY_S
# instead of being kept for the life of the app (review on #687).
_caps_cache: Dict[str, object] = {}
_CAPS_RETRY_S = 30.0


def _now() -> float:
    return time.monotonic()


class _HIDP_CAPS(ctypes.Structure):
    _fields_ = [("Usage", ctypes.c_ushort), ("UsagePage", ctypes.c_ushort),
                ("InputReportByteLength", ctypes.c_ushort),
                ("OutputReportByteLength", ctypes.c_ushort),
                ("FeatureReportByteLength", ctypes.c_ushort),
                ("Reserved", ctypes.c_ushort * 17)] + [
                (name, ctypes.c_ushort) for name in (
                    "NumberLinkCollectionNodes", "NumberInputButtonCaps",
                    "NumberInputValueCaps", "NumberInputDataIndices",
                    "NumberOutputButtonCaps", "NumberOutputValueCaps",
                    "NumberOutputDataIndices", "NumberFeatureButtonCaps",
                    "NumberFeatureValueCaps", "NumberFeatureDataIndices")]


_DLLS: list = []


def _dlls():
    if not _DLLS:
        k32 = ctypes.WinDLL("kernel32", use_last_error=True)
        k32.CreateFileW.restype = ctypes.c_void_p
        k32.CreateFileW.argtypes = [ctypes.c_wchar_p, ctypes.c_uint32, ctypes.c_uint32,
                                    ctypes.c_void_p, ctypes.c_uint32, ctypes.c_uint32,
                                    ctypes.c_void_p]
        k32.CloseHandle.argtypes = [ctypes.c_void_p]
        hidd = ctypes.WinDLL("hid")
        hidd.HidD_GetPreparsedData.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
        hidd.HidD_FreePreparsedData.argtypes = [ctypes.c_void_p]
        hidd.HidP_GetCaps.argtypes = [ctypes.c_void_p, ctypes.POINTER(_HIDP_CAPS)]
        hidd.HidP_GetCaps.restype = ctypes.c_uint32
        _DLLS.extend((k32, hidd))
    return _DLLS[0], _DLLS[1]


def _query_caps(path) -> Optional[Tuple[int, int, int]]:
    """(input, output, feature) report lengths from HidP_GetCaps, or None."""
    if sys.platform != "win32" or not path:
        return None
    try:
        p = path.decode("utf-8", "ignore") if isinstance(path, (bytes, bytearray)) else str(path)
        # private DLL instances: setting prototypes on ctypes.windll's shared
        # function objects would change them for every other module
        k32, hidd = _dlls()
        handle = k32.CreateFileW(p, 0, 3, None, 3, 0, None)     # no access rights
        if handle in (None, ctypes.c_void_p(-1).value):
            return None
        try:
            pp = ctypes.c_void_p()
            if not hidd.HidD_GetPreparsedData(ctypes.c_void_p(handle), ctypes.byref(pp)):
                return None
            try:
                caps = _HIDP_CAPS()
                if hidd.HidP_GetCaps(pp, ctypes.byref(caps)) != 0x00110000:
                    return None
                return (caps.InputReportByteLength, caps.OutputReportByteLength,
                        caps.FeatureReportByteLength)
            finally:
                hidd.HidD_FreePreparsedData(pp)
        finally:
            k32.CloseHandle(ctypes.c_void_p(handle))
    except Exception:
        return None


def report_length(d: dict, field: str) -> Optional[int]:
    """A collection's report length: hidapi's value when it gave one, else Windows'."""
    value = d.get(field)
    if value:
        return value
    path = d.get("path")
    if not path:
        return None
    key = path.decode("utf-8", "ignore") if isinstance(path, (bytes, bytearray)) else str(path)
    with _caps_lock:
        entry = _caps_cache.get(key)
        if entry is None or (isinstance(entry, float) and _now() - entry >= _CAPS_RETRY_S):
            caps = _query_caps(path)
            entry = caps if caps else _now()       # only a real answer is kept for good
            _caps_cache[key] = entry
    return entry[_LENGTH_FIELDS[field]] if isinstance(entry, tuple) else None   # 0: none


def length_at_least(d: dict, field: str, minimum: int) -> bool:
    """False only when the length is known and below ``minimum``; unknown is not zero."""
    length = report_length(d, field)
    return length is None or length >= minimum


def length_is(d: dict, field: str, expected: int) -> bool:
    """False only when the length is known and differs from ``expected``."""
    length = report_length(d, field)
    return length is None or length == expected
