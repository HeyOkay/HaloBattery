"""Bluetooth LE advertisements heard inside the app, through Windows' own WinRT watcher.

    watcher = AdvertWatcher(0x004C, callback).start()                       # Apple's data
    watcher = AdvertWatcher(None, callback, service_uuid16=0xFE2C).start()  # Fast Pair's
    ...
    watcher.stop()

``callback(address, rssi, data)`` gets, for every advertisement that carries it, either the
manufacturer-specific data of ``company_id`` (the bytes after the two-byte company id, which
WinRT strips) or the service data of the 16-bit service UUID ``service_uuid16`` (the bytes
after the two-byte UUID): ``address`` is the 48-bit sender address as an int, ``rssi`` in dBm.

Listen only. The watcher runs a *passive* scan: Windows reports what devices broadcast to
everyone anyway, sends no scan request and never connects to anything.

It is BluetoothLEAdvertisementWatcher, driven with ctypes the same way
providers/bluetooth_native.py drives BluetoothDevice - no package, no PowerShell. Interface
ids and vtable slots are read from the metadata Windows ships
(C:\\Windows\\System32\\WinMetadata\\Windows.Devices.winmd, Windows.Foundation.winmd,
Windows.Storage.winmd): slot = 6 + method index for a WinRT interface (IUnknown 3 +
IInspectable 3), 3 + method index for a delegate and for IBufferByteAccess (IUnknown only).

The Received handler is a small COM object built here: Windows calls its Invoke on one of
its own pool threads, so it only copies the bytes out and returns at once. Its interface id
is the parameterised one for TypedEventHandler<BluetoothLEAdvertisementWatcher,
BluetoothLEAdvertisementReceivedEventArgs>, derived with the WinRT rule (see
``pinterface_iid``) and pinned in a test.

A handler outlives its watcher (a call may still be on its way) and is reused by a later
one, so it only passes on events whose sender is the watcher it serves now - compared by
COM identity, the IUnknown pointer - and is not reused until REUSE_AFTER_S after its watcher
let go of it, so a new watcher can never sit at the address of the one it replaced while
that one's late events are still about.
"""
from __future__ import annotations

import ctypes
import hashlib
import threading
import time
import uuid
from ctypes import (POINTER, Structure, byref, c_int16, c_int32, c_int64, c_uint16, c_uint32,
                    c_uint64, c_ulong, c_void_p)
from typing import Callable, List, Optional

from .bluetooth_native import GUID, RPC_E_CHANGED_MODE, _call, _dlls, _guid, _hr, _qi, _release

WATCHER_CLASS = "Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher"

IID_IUnknown = _guid("{00000000-0000-0000-C000-000000000046}")
IID_IAgileObject = _guid("{94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90}")
IID_IBluetoothLEAdvertisementWatcher = _guid("{A6AC336F-F3D3-4297-8D6C-C81EA6623F40}")
IID_IBluetoothLEAdvertisementReceivedEventArgs = _guid("{27987DDF-E596-41BE-8D43-9E6731D4A913}")
IID_IBluetoothLEAdvertisement = _guid("{066FB2B7-33D1-4E7D-8367-CF81D0F79653}")
IID_IBluetoothLEManufacturerData = _guid("{912DBA18-6963-4533-B061-4694DAFB34E5}")
IID_IBluetoothLEAdvertisementDataSection = _guid("{D7213314-3A43-40F9-B6F0-92BFEFC34AE3}")
IID_IBuffer = _guid("{905A0FE0-BC53-11DF-8C49-001E4FC686DA}")
IID_IBufferByteAccess = _guid("{905A0FEF-BC53-11DF-8C49-001E4FC686DA}")

# TypedEventHandler`2 {9de1c534-...} over the watcher class and its event-args class, each
# named with its default interface - the signature WinRT hashes into the delegate's IID.
RECEIVED_HANDLER_SIGNATURE = (
    "pinterface({9de1c534-6ae1-11e0-84e1-18a905bcc53f};"
    "rc(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementWatcher;"
    "{a6ac336f-f3d3-4297-8d6c-c81ea6623f40});"
    "rc(Windows.Devices.Bluetooth.Advertisement.BluetoothLEAdvertisementReceivedEventArgs;"
    "{27987ddf-e596-41be-8d43-9e6731d4a913}))")
RECEIVED_HANDLER_IID = "{90EB4ECA-D465-5EA0-A61C-033C8C5ECEF2}"
IID_ReceivedHandler = _guid(RECEIVED_HANDLER_IID)

# IBluetoothLEAdvertisementWatcher
S_W_STATUS, S_W_PUT_MODE, S_W_START, S_W_STOP = 10, 12, 17, 18
S_W_ADD_RECEIVED, S_W_REMOVE_RECEIVED = 19, 20
# IBluetoothLEAdvertisementReceivedEventArgs
S_A_RSSI, S_A_ADDRESS, S_A_ADVERTISEMENT = 6, 7, 10
S_ADV_BY_COMPANY = 13               # IBluetoothLEAdvertisement.GetManufacturerDataByCompanyId
S_ADV_BY_TYPE = 14                  # IBluetoothLEAdvertisement.GetSectionsByType
S_SECTION_DATA = 8                  # IBluetoothLEAdvertisementDataSection.get_Data
SERVICE_DATA_16 = 0x16              # AD type: Service Data - 16-bit UUID
S_VIEW_GET_AT, S_VIEW_SIZE = 6, 7   # IVectorView<T>
S_MD_DATA = 8                       # IBluetoothLEManufacturerData.get_Data
S_BUF_LENGTH = 7                    # IBuffer.get_Length
S_BYTES = 3                         # IBufferByteAccess.Buffer

SCAN_PASSIVE = 0                    # BluetoothLEScanningMode.Passive
STATUS_NAMES = {0: "created", 1: "started", 2: "stopping", 3: "stopped", 4: "aborted"}
STATUS_STARTED, STATUS_ABORTED = 1, 4
S_OK, E_NOINTERFACE, E_POINTER = 0, -2147467262, -2147467261
MAX_DATA = 64                       # an advertisement carries at most 31 bytes (legacy) here
REUSE_AFTER_S = 30.0                # a returned handler rests this long before reuse
_now = time.monotonic


def pinterface_iid(signature: str) -> uuid.UUID:
    """The WinRT rule for a parameterised type's IID: SHA-1 over a fixed namespace id and
    the type signature, first 16 bytes, stamped as a version-5 UUID."""
    namespace = uuid.UUID("11f47ad5-7b73-42c0-abae-878b1e16adee").bytes
    h = bytearray(hashlib.sha1(namespace + signature.encode("utf-8")).digest()[:16])
    h[6] = (h[6] & 0x0F) | 0x50
    h[8] = (h[8] & 0x3F) | 0x80
    return uuid.UUID(bytes=bytes(h))


def _same(a: GUID, b: GUID) -> bool:
    return bytes(a) == bytes(b)


def _identity(ptr) -> int:
    """The COM identity of an object: its IUnknown pointer (the same for every interface
    pointer of one object), or 0."""
    if not ptr:
        return 0
    unknown = _qi(ptr, IID_IUnknown)
    if not unknown:
        return 0
    _release(unknown)          # the caller holds the object; only the address is kept
    return unknown


# ----------------------------------------------------------------------------- the handler

_QI = ctypes.WINFUNCTYPE(c_int32, c_void_p, POINTER(GUID), POINTER(c_void_p))
_REF = ctypes.WINFUNCTYPE(c_ulong, c_void_p)
_INVOKE = ctypes.WINFUNCTYPE(c_int32, c_void_p, c_void_p, c_void_p)


class _HandlerVtbl(Structure):
    _fields_ = [("QueryInterface", _QI), ("AddRef", _REF), ("Release", _REF), ("Invoke", _INVOKE)]


class _HandlerObject(Structure):
    _fields_ = [("lpVtbl", POINTER(_HandlerVtbl))]


class _ReceivedHandler:
    """The COM delegate Windows calls. Never freed: a call already on its way when its
    watcher stops must still find valid code, so a stopped watcher's handler goes back to a
    pool with no target, and a later watcher reuses it once it has rested (see
    _acquire_handler). Only events from the watcher it currently serves are passed on."""

    def __init__(self):
        self._lock = threading.Lock()
        self._target: Optional[Callable[[int], None]] = None
        self._sender = 0              # COM identity of the watcher served now; 0: none
        self.idle_since = 0.0         # when it last went back to the pool
        self.stray = 0                # events from any other sender, dropped
        self._refs = 1
        self._vtbl = _HandlerVtbl(_QI(self._query), _REF(self._add_ref), _REF(self._release),
                                  _INVOKE(self._invoke))
        self._obj = _HandlerObject(ctypes.pointer(self._vtbl))
        self.pointer = ctypes.addressof(self._obj)

    def retarget(self, target: Optional[Callable[[int], None]], sender: int = 0) -> None:
        """Serve the watcher whose COM identity is ``sender``; None/0 serves nobody."""
        with self._lock:
            self._target, self._sender = (target, sender) if target and sender else (None, 0)

    def _query(self, this, riid, out):
        if not out:
            return E_POINTER
        iid = riid.contents
        if _same(iid, IID_IUnknown) or _same(iid, IID_IAgileObject) or _same(iid, IID_ReceivedHandler):
            out[0] = this
            self._add_ref(this)
            return S_OK
        out[0] = None
        return E_NOINTERFACE

    def _add_ref(self, this):
        with self._lock:
            self._refs += 1
            return self._refs

    def _release(self, this):
        with self._lock:
            self._refs = max(1, self._refs - 1)     # the module keeps the last reference
            return self._refs

    def _invoke(self, this, sender, args):
        try:
            with self._lock:
                target, expected = self._target, self._sender
            if target is None or not args:
                return S_OK
            if _identity(sender) != expected:
                with self._lock:                      # a late event from a watcher we no
                    self.stray += 1                   # longer serve: not for this target
                return S_OK
            target(args)
        except Exception:                             # never let an exception cross into Windows
            pass
        return S_OK


_handler_lock = threading.Lock()
_idle_handlers: List[_ReceivedHandler] = []


def _acquire_handler() -> _ReceivedHandler:
    """A handler for one watcher: a pooled one that has rested REUSE_AFTER_S, so restarts
    do not pile up objects; otherwise a new one. Two watchers running at once (AirPods and
    Fast Pair) get one each."""
    now = _now()
    with _handler_lock:
        for i, handler in enumerate(_idle_handlers):
            if now - handler.idle_since >= REUSE_AFTER_S:
                return _idle_handlers.pop(i)
    return _ReceivedHandler()


def _return_handler(handler: _ReceivedHandler) -> None:
    handler.retarget(None)
    handler.idle_since = _now()
    with _handler_lock:
        _idle_handlers.append(handler)


# ----------------------------------------------------------------------------- reading one advert

def _buffer_bytes(buf: int) -> Optional[bytes]:
    length = c_uint32(0)
    if _call(buf, S_BUF_LENGTH, byref(length), argtypes=(POINTER(c_uint32),)) < 0:
        return None
    if length.value == 0:
        return b""
    access = _qi(buf, IID_IBufferByteAccess)
    if not access:
        return None
    try:
        ptr = POINTER(ctypes.c_ubyte)()
        if _call(access, S_BYTES, byref(ptr), argtypes=(POINTER(POINTER(ctypes.c_ubyte)),)) < 0 or not ptr:
            return None
        return ctypes.string_at(ptr, min(length.value, MAX_DATA))
    finally:
        _release(access)


def _items(view: int, iid: GUID, data_slot: int) -> List[bytes]:
    """The bytes of each element of an IVectorView whose elements have a get_Data at
    ``data_slot`` of interface ``iid`` (manufacturer data, data sections)."""
    size = c_uint32(0)
    if _call(view, S_VIEW_SIZE, byref(size), argtypes=(POINTER(c_uint32),)) < 0:
        return []
    blobs: List[bytes] = []
    for i in range(min(size.value, 8)):
        item = c_void_p()
        if _call(view, S_VIEW_GET_AT, c_uint32(i), byref(item),
                 argtypes=(c_uint32, POINTER(c_void_p))) < 0 or not item.value:
            continue
        try:
            obj = _qi(item.value, iid)
            if not obj:
                continue
            try:
                buf = c_void_p()
                if _call(obj, data_slot, byref(buf), argtypes=(POINTER(c_void_p),)) < 0 or not buf.value:
                    continue
                try:
                    data = _buffer_bytes(buf.value)
                finally:
                    _release(buf.value)
                if data:
                    blobs.append(data)
            finally:
                _release(obj)
        finally:
            _release(item.value)
    return blobs


def read_advert(args_ptr: int, company_id: Optional[int], service_uuid16: Optional[int] = None):
    """(address, rssi, [data, ...]) of one Received event, or None when it carries nothing
    from ``company_id`` (manufacturer data) or for ``service_uuid16`` (service data, UUID
    removed). Releases everything it takes."""
    args = _qi(args_ptr, IID_IBluetoothLEAdvertisementReceivedEventArgs)
    if not args:
        return None
    adv = view = 0
    try:
        rssi, address = c_int16(0), c_uint64(0)
        _call(args, S_A_RSSI, byref(rssi), argtypes=(POINTER(c_int16),))
        _call(args, S_A_ADDRESS, byref(address), argtypes=(POINTER(c_uint64),))
        out = c_void_p()
        if _call(args, S_A_ADVERTISEMENT, byref(out), argtypes=(POINTER(c_void_p),)) < 0 or not out.value:
            return None
        adv = out.value
        out = c_void_p()
        if service_uuid16 is not None:
            if _call(adv, S_ADV_BY_TYPE, ctypes.c_ubyte(SERVICE_DATA_16), byref(out),
                     argtypes=(ctypes.c_ubyte, POINTER(c_void_p))) < 0 or not out.value:
                return None
            view = out.value
            prefix = bytes([service_uuid16 & 0xFF, service_uuid16 >> 8])   # little endian
            blobs = [d[2:] for d in _items(view, IID_IBluetoothLEAdvertisementDataSection,
                                           S_SECTION_DATA) if d[:2] == prefix]
        else:
            if _call(adv, S_ADV_BY_COMPANY, c_uint16(company_id), byref(out),
                     argtypes=(c_uint16, POINTER(c_void_p))) < 0 or not out.value:
                return None
            view = out.value
            blobs = _items(view, IID_IBluetoothLEManufacturerData, S_MD_DATA)
        return (address.value, rssi.value, blobs) if blobs else None
    finally:
        _release(view)
        _release(adv)
        _release(args)


# ----------------------------------------------------------------------------- the watcher

class AdvertWatcher:
    """One passive BluetoothLEAdvertisementWatcher on a thread of its own.

    ``status`` is the last state Windows gave (``started``, ``aborted`` when the radio is off
    or refuses the scan, ...), ``error`` the reason it could not start, ``heard`` the number
    of matching advertisements so far."""

    CHECK_EVERY_S = 1.0
    START_GRACE_S = 5.0

    def __init__(self, company_id: Optional[int], on_advert: Callable[[int, int, bytes], None],
                 service_uuid16: Optional[int] = None):
        self.company_id = company_id
        self.service_uuid16 = service_uuid16
        self.on_advert = on_advert
        self.status = "not started"
        self.error: Optional[str] = None
        self.heard = 0
        self.idle: Optional[Callable[[], bool]] = None   # True: nobody reads us any more, stop
        self._stop = threading.Event()
        self._ready = threading.Event()
        self._thread = threading.Thread(target=self._run, name="ble-advert-watcher", daemon=True)

    def start(self) -> "AdvertWatcher":
        self._thread.start()
        return self

    def wait_started(self, timeout: float) -> bool:
        return self._ready.wait(timeout)

    @property
    def alive(self) -> bool:
        return self._thread.is_alive()

    def running(self) -> bool:
        return self.alive and self.status == "started"

    def stop(self) -> None:
        self._stop.set()

    def _received(self, args_ptr: int) -> None:
        if self._stop.is_set():
            return
        got = read_advert(args_ptr, self.company_id, self.service_uuid16)
        if got is None:
            return
        address, rssi, blobs = got
        for data in blobs:
            self.heard += 1
            self.on_advert(address, rssi, data)

    def _run(self) -> None:
        handler = _acquire_handler()
        watcher = 0
        token = c_int64(0)
        registered = uninit = False
        com = None
        try:
            _, com = _dlls()
            hr = com.RoInitialize(1)                             # RO_INIT_MULTITHREADED
            if hr < 0 and hr != RPC_E_CHANGED_MODE:
                raise OSError(f"RoInitialize failed: {_hr(hr)}")
            uninit = hr >= 0
            watcher = _activate(com, WATCHER_CLASS, IID_IBluetoothLEAdvertisementWatcher)
            _check(_call(watcher, S_W_PUT_MODE, c_int32(SCAN_PASSIVE), argtypes=(c_int32,)),
                   "put_ScanningMode")
            sender = _identity(watcher)
            if not sender:
                raise OSError("the watcher has no IUnknown")
            handler.retarget(self._received, sender)
            _check(_call(watcher, S_W_ADD_RECEIVED, c_void_p(handler.pointer), byref(token),
                         argtypes=(c_void_p, POINTER(c_int64))), "add_Received")
            registered = True
            _check(_call(watcher, S_W_START), "Start")
            # Start() returns before the scan runs: the watcher reports "created" for a moment
            starting_until = time.monotonic() + self.START_GRACE_S
            while True:
                self.status = _status(watcher)
                if self.status == "created" and time.monotonic() < starting_until:
                    if self._stop.wait(0.05):
                        break
                    continue
                self._ready.set()
                if self.status != "started":
                    self.error = self.error or f"the watcher is {self.status} (Bluetooth off?)"
                    break
                if self._stop.wait(self.CHECK_EVERY_S):
                    break
                if self.idle is not None and self.idle():
                    self.status = "stopped"
                    break
        except Exception as e:
            self.error = str(e)
            self.status = "failed"
        finally:
            self._ready.set()
            handler.retarget(None)
            if watcher:
                try:
                    _call(watcher, S_W_STOP)
                    if registered:
                        _call(watcher, S_W_REMOVE_RECEIVED, token, argtypes=(c_int64,))
                finally:
                    _release(watcher)
            _return_handler(handler)
            if uninit and com is not None:
                com.RoUninitialize()
            if self.status == "started":
                self.status = "stopped"


def _check(hr: int, what: str) -> None:
    if hr < 0:
        raise OSError(f"{what} failed: {_hr(hr)}")


def _status(watcher: int) -> str:
    value = c_int32(-1)
    if _call(watcher, S_W_STATUS, byref(value), argtypes=(POINTER(c_int32),)) < 0:
        return "unknown"
    return STATUS_NAMES.get(value.value, f"status {value.value}")


def _activate(com, name: str, iid: GUID) -> int:
    """RoActivateInstance(name) and the interface asked for; the IInspectable is released."""
    activate = com.RoActivateInstance
    activate.argtypes = [c_void_p, POINTER(c_void_p)]
    activate.restype = c_int32
    hs, inst = c_void_p(), c_void_p()
    hr = com.WindowsCreateString(name, len(name), byref(hs))
    if hr < 0:
        raise OSError(f"WindowsCreateString failed: {_hr(hr)}")
    try:
        hr = activate(hs, byref(inst))
    finally:
        com.WindowsDeleteString(hs)
    if hr < 0 or not inst.value:
        raise OSError(f"RoActivateInstance({name}) failed: {_hr(hr)}")
    try:
        ptr = _qi(inst.value, iid)
    finally:
        _release(inst.value)
    if not ptr:
        raise OSError(f"{name} has no expected interface")
    return ptr
