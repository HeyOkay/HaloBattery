"""WinUI companion transport over inherited private UTF-8 standard handles."""
from __future__ import annotations

import base64
from dataclasses import dataclass, field
import io
import json
import logging
import os
from pathlib import Path
import queue
import subprocess
import sys
import threading
import time
import uuid
import weakref

from . import i18n

log = logging.getLogger("halo_battery")
MAX_MESSAGE = 4 * 1024 * 1024
PAGES = frozenset(("general", "devices", "icons", "notifications", "advanced", "about"))
GLOBAL_KEYS = frozenset(("language", "interval", "low", "bluetooth", "keep_disconnected", "filled_icons", "ring_style",
    "badges", "animation", "time_left", "icon_theme", "full_alert", "low_sound", "quiet_fullscreen",
    "playstation_full_mode", "status_file", "update_check", "update_auto", "percent_in_icon"))
_DAY_UPDATE = object()


def executable_path():
    if getattr(sys, "frozen", False):
        return Path(sys._MEIPASS) / "settings-ui" / "HaloBattery.Settings.exe"
    override = os.environ.get("HALOBATTERY_SETTINGS_EXE")
    return Path(override) if override else Path(__file__).resolve().parent.parent / ".build" / "settings-ui" / "HaloBattery.Settings.exe"


def allow_companion_foreground(process_id):
    """Transfer this user activation to our companion, never to all processes."""
    if sys.platform != "win32" or type(process_id) is not int or not 0 < process_id < 0xFFFFFFFF:
        return False
    try:
        import ctypes
        allow = ctypes.WinDLL("user32", use_last_error=True).AllowSetForegroundWindow
        allow.argtypes = [ctypes.c_ulong]
        allow.restype = ctypes.c_int
        # Called on the tray/menu caller before scheduling asynchronous refresh.
        # https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-allowsetforegroundwindow
        return bool(allow(process_id))
    except (OSError, AttributeError):
        log.debug("settings: foreground activation grant unavailable", exc_info=True)
        return False


def encode_message(message):
    return json.dumps(message, ensure_ascii=False, allow_nan=False, separators=(",", ":")) + "\n"


def decode_message(line):
    if len(line.encode("utf-8")) > MAX_MESSAGE:
        raise ValueError("settings message too large")
    def invalid(value):
        raise ValueError("invalid JSON number")
    message = json.loads(line, parse_constant=invalid)
    if not isinstance(message, dict) or not isinstance(message.get("type"), str):
        raise ValueError("invalid settings message")
    return message


@dataclass
class _Session:
    page: str
    device_key: str | None
    id: str = field(default_factory=lambda: uuid.uuid4().hex)
    outgoing: queue.Queue = field(default_factory=lambda: queue.Queue(maxsize=32))
    stop: threading.Event = field(default_factory=threading.Event)
    ready: threading.Event = field(default_factory=threading.Event)
    first_visible: threading.Event = field(default_factory=threading.Event)
    process: object = None
    cleanup_lock: threading.Lock = field(default_factory=threading.Lock)
    revision: int = 0
    last_state: str | None = None
    last_command: int = -1
    catalogs: dict = field(default_factory=dict)
    icon_jobs: object = None
    catalog_generation: int = 0
    visible: bool = False
    restore_view: bool = False
    closing: bool = False
    show_generation: int = 0
    enqueued_show_generation: int = 0
    startup_visibility_seen: bool = False
    pending_show: tuple[int, str | None, str | None] | None = None
    settings_requested: bool = True
    launch_day_only: bool = False
    day_key: str | None = None
    day_model: dict | None = None
    day_refresh: object = None
    day_request: int = 0
    day_revision: int = 0
    day_pending: str | None = None
    day_queued: bool = False
    day_pending_show: bool = False
    day_after_settings_show: bool = False


class SettingsHost:
    """Launch one on-demand companion and drain its commands before reopening."""
    def __init__(self, controller, *, popen=None, poll_interval=.75, startup_timeout=15,
                 on_failure=None, on_ready=None):
        self.controller = controller
        self._popen = popen or subprocess.Popen
        self._poll_interval = poll_interval
        self._startup_timeout = startup_timeout
        self._on_failure = on_failure
        self._on_ready = on_ready
        self._lock = threading.Lock()
        self._model_lock = threading.RLock()
        self._session = None
        self._pending_open = None
        self._pending_day = None
        self._closed = False
        self._generation = 0
        self._notifications = []
        self._notifications_running = False
        self._active_messages = 0
        self._draining_icon_jobs = weakref.WeakSet()

    def busy_for_update(self):
        """Observe restart blockers without taking a model or application lock.

        Retained hidden windows are idle, but accepted icon applies can outlive
        their view. Inspect brokers only after releasing the host lock: broker
        callbacks may themselves need the host lock.
        """
        with self._lock:
            session = self._session
            if (self._active_messages or self._pending_open is not None or self._pending_day is not None
                    or session is not None and (not session.ready.is_set()
                        or not session.startup_visibility_seen or session.visible
                        or session.day_key is not None or session.closing or session.pending_show is not None)):
                return True
            jobs = [jobs for jobs in self._draining_icon_jobs if not jobs._cleanup_done.is_set()]
            if session is not None and session.icon_jobs is not None:
                jobs.append(session.icon_jobs)
        for broker in jobs:
            if not broker._lock.acquire(blocking=False):
                return True
            try:
                if broker._accepted:
                    return True
            finally:
                broker._lock.release()
        return False

    def open(self, device_key=None, *, page=None):
        if (page is not None and (not isinstance(page, str) or page not in PAGES) or
                device_key is not None and not isinstance(device_key, str)):
            raise ValueError("invalid settings navigation")
        preserve_view = page is None and device_key is None
        with self._lock:
            if self._closed:
                return False
            self._pending_day = None
            session = self._session
            if session is not None and session.closing:
                # Leave the draining session current until EOF: its final edits
                # still belong to it. A later open supersedes this request.
                self._pending_open = (page, device_key)
                return True
            if session is None or session.stop.is_set():
                session = _Session(page or "general", device_key)
                session.restore_view = preserve_view
                self._session = session
                self._generation += 1
                self._request_show(session)
                self._thread(self._launch, session, "settings-launch")
            else:
                session.settings_requested = True
                session.day_after_settings_show = False
                session.restore_view = preserve_view
                if not preserve_view:
                    session.page, session.device_key = page or "general", device_key
                self._request_show(session)
            # The handshake publishes the latest target before the first show.
            # Reopens refresh asynchronously, without waiting for the poll timer
            # or touching the child process on the tray/menu caller.
            if session.ready.is_set():
                allow_companion_foreground(getattr(session.process, "pid", None))
                self._thread(self._show, session, "settings-show")
        return True

    @property
    def day_key(self):
        with self._lock:
            if self._pending_day is not None:
                return self._pending_day[0]["key"]
            session = self._session
            return session.day_key if session is not None and not session.stop.is_set() else None

    @staticmethod
    def _day_model_copy(model):
        if not isinstance(model, dict) or not isinstance(model.get("key"), str) or not model["key"]:
            raise ValueError("invalid day model")
        # Detach nested bins from the application and reject NaN/oversized IPC.
        wire = encode_message(dict(type="day_model", model=model))
        if len(wire.encode("utf-8")) > MAX_MESSAGE:
            raise ValueError("day model too large")
        return json.loads(wire)["model"]

    def open_day(self, model, refresh=None):
        """Toggle a card, sharing the existing companion and its writer thread."""
        model = self._day_model_copy(model)
        if refresh is not None and not callable(refresh):
            raise ValueError("invalid day refresh callback")
        with self._lock:
            if self._closed:
                return False
            session = self._session
            selected = self._pending_day[0]["key"] if self._pending_day else (
                session.day_key if session is not None else None)
            if selected == model["key"]:
                self._close_day_locked(session)
                return True
            if session is not None and session.closing:
                self._pending_open = None
                self._pending_day = (model, refresh)
                return True
            if session is None or session.stop.is_set():
                session = _Session("general", None, settings_requested=False, launch_day_only=True)
                self._session = session
                self._generation += 1
                self._set_day_locked(session, model, refresh)
                self._thread(self._launch, session, "settings-launch")
            else:
                self._set_day_locked(session, model, refresh)
                if session.ready.is_set() and not session.day_after_settings_show:
                    allow_companion_foreground(getattr(session.process, "pid", None))
                    self._send_day_locked(session, show=True)
        return True

    @staticmethod
    def _set_day_locked(session, model, refresh):
        session.day_request += 1
        session.day_key, session.day_model, session.day_refresh = model["key"], model, refresh
        session.day_pending = None
        session.day_pending_show = True
        session.day_after_settings_show = (session.pending_show is not None and
            session.pending_show[0] != session.enqueued_show_generation)

    def _send_day_locked(self, session, *, show=False):
        session.day_revision += 1
        message = dict(type="day_state", protocol=1, sessionId=session.id,
                       revision=session.day_revision, requestId=session.day_request, model=session.day_model)
        if show:
            self._send(session, message)
            self._send(session, dict(type="show_day", requestId=session.day_request))
        else:
            session.day_pending = encode_message(message)
            if not session.day_queued:
                try:
                    session.outgoing.put_nowait(_DAY_UPDATE)
                    session.day_queued = True
                except queue.Full:
                    session.day_pending = None
                    return False
        return True

    def update_day(self, model):
        """Replace only the latest pending model; never wait for the UI or snapshot."""
        model = self._day_model_copy(model)
        with self._lock:
            session = self._session
            if (session is None or session.stop.is_set() or session.closing
                    or session.day_key != model["key"]):
                return False
            self._replace_day_locked(session, model)
            return not session.ready.is_set() or self._send_day_locked(session)

    @staticmethod
    def _replace_day_locked(session, model):
        # Application refreshes carry battery data only. Keep the physical
        # monitor placement from the user's initial tray activation.
        previous = session.day_model or {}
        for field in ("anchor", "work", "scale", "taskbar", "gap"):
            if field not in model and field in previous:
                model[field] = previous[field]
        session.day_model = model

    def close_day(self):
        with self._lock:
            self._close_day_locked(self._session)

    def _close_day_locked(self, session):
        self._pending_day = None
        if session is None or session.day_key is None:
            return
        session.day_key = session.day_model = session.day_refresh = session.day_pending = None
        session.day_pending_show = False
        if not session.settings_requested:
            # The last window will retire the child. Queue subsequent user
            # activation for EOF rather than sending it behind native teardown.
            session.closing = True
        if session.ready.is_set():
            self._send(session, dict(type="close_day", requestId=session.day_request))
        elif not session.settings_requested:
            self._thread(self._cleanup, session, "settings-day-cancel")

    @staticmethod
    def _request_show(session):
        # Caller holds the host lock. Preserve intent before a worker can run or
        # native closing can arrive; an older visibility ack cannot consume it.
        session.show_generation += 1
        page, device_key = (None, None) if session.restore_view else (session.page, session.device_key)
        session.pending_show = (session.show_generation, page, device_key)

    def _show(self, session):
        with self._model_lock:
            if not self._current(session) or not session.ready.is_set():
                return
            try:
                self._publish(session)
            except Exception:
                log.exception("settings: unable to refresh companion before restore")
            finally:
                # A transient snapshot failure must not strand an already
                # initialized retained window. Its previous model remains usable.
                if self._current(session) and session.ready.is_set():
                    self._show_window(session)

    def _show_window(self, session):
        with self._lock:
            if self._session is not session or session.stop.is_set() or session.closing:
                return
            if session.show_generation == 0:
                self._request_show(session)
            request = session.pending_show
            if request is None or request[0] == session.enqueued_show_generation:
                return
            generation, page, device_key = request
            message = dict(type="show", page=page or "general", deviceKey=device_key, requestId=generation)
            if page is None:
                # Native navigation may have changed since the last tray request.
                # Restore its live or persisted page and device selection.
                message["restoreView"] = True
            if self._send(session, message):
                session.enqueued_show_generation = generation
                if session.day_key is not None and session.day_after_settings_show:
                    # A newer card activation arrived while Settings was still
                    # starting. Preserve that order on the single writer.
                    session.day_after_settings_show = False
                    self._send_day_locked(session, show=True)
                else:
                    # Native show constructs Settings before destroying the card.
                    session.day_key = session.day_model = session.day_refresh = session.day_pending = None
                    session.day_pending_show = False
            else:
                session.pending_show = None

    def _launch_args(self, session=None):
        # The context is fixed at application startup, including portable mode.
        # Do not assemble a presentation snapshot merely to find its profile.
        context = getattr(self.controller, "context", None)
        data_dir = context.get("data_dir") if isinstance(context, dict) else None
        if data_dir is None and (session is None or not session.launch_day_only):
            data_dir = self.controller.snapshot().get("data_dir")
        args = [str(executable_path())]
        if session is not None and session.launch_day_only:
            args.append("--day-flyout")
        if data_dir:
            args.extend(("--data-dir", str(Path(data_dir).resolve())))
        return args

    @staticmethod
    def _thread(target, session, name):
        threading.Thread(target=target, args=(session,), daemon=True, name=name).start()

    def _current(self, session):
        with self._lock:
            return self._session is session and not session.stop.is_set()

    def _send(self, session, message):
        if session.stop.is_set():
            return False
        try:
            session.outgoing.put_nowait(encode_message(message))
            return True
        except queue.Full:
            log.warning("settings: companion writer queue is full")
            # Never block a caller behind a stalled native UI.
            self._thread(self._transport_failed, session, "settings-backpressure")
            return False

    def _launch(self, session):
        try:
            process = self._popen(self._launch_args(session), stdin=subprocess.PIPE,
                stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, encoding="utf-8",
                errors="strict", bufsize=1, creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
            session.process = process
            if not self._current(session):
                self._cleanup(session)
                return
            allow_companion_foreground(getattr(process, "pid", None))
            for target, name in ((self._write, "settings-writer"), (self._read, "settings-commands"),
                                 (self._stderr, "settings-log"), (self._poll, "settings-state")):
                self._thread(target, session, name)
        except Exception:
            log.exception("settings: unable to start WinUI companion at %s", executable_path())
            self._cleanup(session, failure="launchFailed")

    def _write(self, session):
        try:
            while not session.stop.is_set():
                try:
                    wire = session.outgoing.get(timeout=.2)
                except queue.Empty:
                    continue
                if wire is _DAY_UPDATE:
                    with self._lock:
                        if not session.outgoing.empty():
                            # Latest-only updates cannot overtake an older
                            # queued show/state pair and regress its request ID.
                            try:
                                session.outgoing.put_nowait(_DAY_UPDATE)
                            except queue.Full:
                                session.day_pending = None
                                session.day_queued = False
                            continue
                        wire, session.day_pending = session.day_pending, None
                        session.day_queued = False
                    if wire is None:
                        continue
                session.process.stdin.write(wire)
                session.process.stdin.flush()
        except (OSError, ValueError):
            self._transport_failed(session)

    def _transport_failed(self, session):
        self._cleanup(session, failure="transportError")

    def _read(self, session):
        failure = "unexpectedExit"
        try:
            while self._current(session):
                line = session.process.stdout.readline(MAX_MESSAGE + 1)
                if not line:
                    break
                if not line.endswith("\n"):
                    raise ValueError("unterminated or oversized settings message")
                self._handle(session, decode_message(line))
        except Exception:
            failure = "protocolError"
            log.warning("settings: companion protocol closed", exc_info=True)
        finally:
            self._cleanup(session, failure=failure)

    def _stderr(self, session):
        try:
            while not session.stop.is_set():
                line = session.process.stderr.readline(8192)
                if not line:
                    return
                log.warning("settings UI: %s", line.rstrip())
        except (OSError, ValueError):
            pass

    def _poll(self, session):
        deadline = time.monotonic() + self._startup_timeout
        if not session.ready.wait(self._startup_timeout):
            log.warning("settings: companion handshake timed out")
            self._cleanup(session, failure="startupTimeout")
            return
        # A hello only proves that the bridge started. Native XAML/window
        # creation can still fail or hang before displaying its startup splash.
        if not session.first_visible.wait(max(0, deadline - time.monotonic())):
            log.warning("settings: companion visibility timed out")
            self._cleanup(session, failure="visibilityTimeout")
            return
        while not session.stop.wait(self._poll_interval):
            if not self._current(session):
                return
            if session.process is not None and session.process.poll() is not None:
                self._cleanup(session, failure="unexpectedExit")
                return
            try:
                with self._model_lock:
                    if session.settings_requested:
                        self._publish(session)
            except Exception:
                log.exception("settings: snapshot failed")

    def _state(self, session):
        state = self.controller.snapshot()
        cfg = state["cfg"]
        language = cfg.get("language", "en")
        tr = lambda key, **kw: i18n.translate(key, language=language, **kw)
        if language not in session.catalogs:
            catalog = i18n.LANGUAGES.get(language, i18n.LANGUAGES["en"]).catalog
            session.catalogs[language] = {key: value for key, value in catalog.items() if isinstance(value, str)}
        devices = []
        for item in state.get("devices", []):
            status = item["status"]
            level = status.level
            if isinstance(level, bool) or not isinstance(level, int) or not 0 <= level <= 100:
                level = None
            devices.append(dict(key=item["key"], name=item["name"], kind=item.get("kind", "bluetooth"), description=item.get("state", ""),
                customIconId=item.get("custom_icon_id", ""), customIconName=item.get("custom_icon_name", ""),
                customIconUnavailable=bool(item.get("custom_icon_id")) and
                    item["custom_icon_id"] in state.get("custom_icon_errors", []),
                pictogram=item.get("pictogram", ""), controller=bool(item.get("controller")),
                brand=item.get("brand", "default"), brandColor=bool(item.get("brand_color")),
                lowOverride=item.get("low_override"), hidden=bool(item.get("hidden")), level=level,
                charging=status.charging if type(status.charging) is bool and
                    getattr(status, "charging_known", True) is not False else None, online=bool(status.online),
                paused=bool(getattr(status, "polling_paused", False))))
        with self._lock:
            keys = [item["key"] for item in devices]
            if session.device_key not in keys:
                session.device_key = keys[0] if keys else None
            selected, page = session.device_key, session.page
        def options(values):
            return [dict(value=value, label=label) for value, label in values]
        intervals = [(value, tr("interval." + str(index))) for index, value in enumerate((15, 30, 60, 120, 300))]
        if cfg.get("interval") not in [value for value, _ in intervals]:
            intervals.append((cfg["interval"], str(cfg["interval"]) + " s"))
        thresholds = [(0, tr("choice.off"))] + [(value, str(value) + "%") for value in range(5, 31, 5)]
        if cfg.get("low") not in [value for value, _ in thresholds]:
            thresholds.append((cfg["low"], str(cfg["low"]) + "%"))
        themes = [(value, tr("choice." + value)) for value in ("auto", "white", "black")]
        if cfg.get("icon_theme") not in [value for value, _ in themes]:
            themes.append((cfg["icon_theme"], cfg["icon_theme"]))
        update = state.get("update") or {}
        progress = state.get("update_progress")
        return dict(type="state", protocol=1, sessionId=session.id, version=str(state.get("version", "")),
            language=language, dataDir=str(state.get("data_dir", "")), statusPath=str(state.get("status_path", "")), selectedDeviceKey=selected, page=page,
            labels=session.catalogs[language], settings={key: cfg[key] for key in GLOBAL_KEYS if key in cfg and type(cfg[key]) in (str, int, bool)},
            autostart=bool(state.get("autostart")), iconLightTaskbar=bool(state.get("icon_light_taskbar")), devices=devices,
            providers=[dict(name=p["name"], label=p["label"], enabled=bool(p["enabled"])) for p in state.get("providers", [])],
            options=dict(languages=options((key, value.name) for key, value in i18n.LANGUAGES.items()),
                intervals=options(intervals), thresholds=options(thresholds),
                pictograms=options((value, tr("icon." + value) if value else tr("choice.auto")) for value in
                    ("", "mouse", "keyboard", "microphone", "speaker", "webcam", "health", "smart_home", "watch", "display", "tracker", "phone", "headset", "gamepad", "bluetooth")),
                brands=options((value, tr("controller." + value)) for value in ("default", "xbox", "playstation", "nintendo")), iconThemes=options(themes)),
            update=dict(version=update.get("version", ""), progress=progress, installOk=bool(state.get("install_ok")),
                        status=state.get("update_status", ""), message=state.get("update_message", "")))

    def _publish(self, session, result=None):
        if not self._current(session):
            return
        state = self._state(session)
        # Navigation travels in the small show message. It must not cause an
        # unchanged retained page to receive and reapply the entire model.
        wire = encode_message({key: value for key, value in state.items()
                               if key not in ("page", "selectedDeviceKey")})
        changed = wire != session.last_state
        if changed:
            session.revision += 1
            session.last_state = wire
        if result is not None:
            self._send(session, dict(result, revision=session.revision))
        if changed or result is not None:
            self._send(session, dict(state, revision=session.revision))

    def _visibility(self, session, message):
        if not session.ready.is_set():
            raise ValueError("settings handshake required")
        if (set(message) not in ({"type", "visible"}, {"type", "visible", "requestId"}) or
                type(message["visible"]) is not bool or
                "requestId" in message and (type(message["requestId"]) is not int or message["requestId"] < 1)):
            raise ValueError("invalid settings visibility")
        with self._lock:
            if self._session is not session or session.stop.is_set() or session.closing or self._closed:
                return
            session.visible = message["visible"]
            if session.visible:
                first_visible = not session.startup_visibility_seen
                # The startup splash appears before the first show is read.
                # Its unversioned ack consumes only the original launch intent.
                startup_ack = first_visible and "requestId" not in message
                session.startup_visibility_seen = True
                session.first_visible.set()
                if (session.pending_show is not None and
                        (startup_ack and session.pending_show[0] == 1 or
                         message.get("requestId") == session.pending_show[0] and
                         message.get("requestId") == session.enqueued_show_generation)):
                    session.pending_show = None
                if first_visible:
                    self._queue_notification(session, self._on_ready)
        if not message["visible"]:
            self._end_browse(session)

    def _queue_notification(self, session, callback, *args, failure=False):
        # Caller holds the host lock, ordering notifications with session changes.
        # A single worker preserves ready/failure ordering without holding any
        # transport lock while calling application code, even on reentrant retry.
        if callback is None:
            return
        self._notifications.append((session, self._generation, callback, args, failure))
        if not self._notifications_running:
            self._notifications_running = True
            self._thread(self._dispatch_notifications, None, "settings-lifecycle")

    def _dispatch_notifications(self, _unused=None):
        while True:
            with self._lock:
                if not self._notifications:
                    self._notifications_running = False
                    return
                session, generation, callback, args, failure = self._notifications.pop(0)
                if (self._closed or generation != self._generation or
                        not failure and (self._session is not session or session.stop.is_set() or session.closing)):
                    continue
            self._notify(callback, *args)

    @staticmethod
    def _notify(callback, *args):
        if callback is not None:
            try:
                callback(*args)
            except Exception:
                log.exception("settings: lifecycle callback failed")

    def _handle(self, session, message):
        with self._lock:
            self._active_messages += 1
        try:
            return self._handle_message(session, message)
        finally:
            with self._lock:
                self._active_messages -= 1

    def _handle_message(self, session, message):
        if message["type"] in ("day_visible", "day_closed", "day_refresh"):
            self._day_message(session, message)
            return
        if message["type"] == "visibility":
            if self._current(session):
                self._visibility(session, message)
            return
        if message["type"] == "catalog":
            from .iconify_host import IconCatalogJobs, validate_request
            if not self._current(session):
                return
            if not session.ready.is_set():
                raise ValueError("settings handshake required")
            validate_request(message)
            if message["action"] == "cancel" and session.icon_jobs is None:
                return
            jobs = self._ensure_icon_jobs(session)
            if jobs is not None:
                jobs.submit(message)
            return
        with self._model_lock:
            if not self._current(session):
                return
            kind = message["type"]
            if kind == "hello":
                if session.ready.is_set() or set(message) != {"type", "protocol", "uiVersion"} or type(message["protocol"]) is not int or message["protocol"] != 1 or not isinstance(message["uiVersion"], str):
                    raise ValueError("unsupported settings handshake")
                self._send(session, dict(type="welcome", protocol=1, sessionId=session.id))
                if session.settings_requested:
                    self._publish(session)
                session.ready.set()
                if session.settings_requested:
                    self._show_window(session)
                elif session.day_key is not None:
                    with self._lock:
                        self._send_day_locked(session, show=True)
                if session.settings_requested and callable(getattr(type(self.controller), "create_browse_catalog", None)):
                    jobs = self._ensure_icon_jobs(session)
                    if jobs is not None:
                        jobs.prewarm()
                return
            if not session.ready.is_set():
                raise ValueError("settings handshake required")
            if kind == "settings_closed":
                if (set(message) != {"type", "requestId"}
                        or type(message["requestId"]) is not int
                        or not 0 <= message["requestId"] <= session.show_generation):
                    raise ValueError("invalid settings closed")
                with self._lock:
                    request = session.pending_show
                    stale = message["requestId"] < session.show_generation
                    if stale and request is None:
                        return  # A newer Settings HWND is already visible.
                    # A queued activation is newer than the closing HWND. It
                    # may already have sent its state to the dying HWND, so
                    # repeat initialization only after this definitive close.
                    retry = stale and request is not None
                    session.settings_requested = retry
                    session.visible = False
                    # The next Settings activation must initialize a new HWND,
                    # even when its presentation model has not changed.
                    session.last_state = None
                    if retry:
                        session.enqueued_show_generation = 0
                    else:
                        session.pending_show = None
                self._end_browse(session)
                if retry:
                    self._thread(self._show, session, "settings-show")
                return
            if kind == "closing":
                if set(message) != {"type"}:
                    raise ValueError("invalid settings closing")
                with self._lock:
                    if self._session is not session or session.stop.is_set():
                        return
                    session.closing = True
                    if self._pending_open is None and session.pending_show is not None:
                        self._pending_open = session.pending_show[1:]
                    if (self._pending_open is None and self._pending_day is None
                            and session.day_key is not None and session.day_pending_show):
                        self._pending_day = (session.day_model, session.day_refresh)
                    session.day_key = session.day_model = session.day_refresh = session.day_pending = None
                    session.day_pending_show = False
                    session.pending_show = None
                return
            request_id = message.get("id")
            if not session.settings_requested:
                raise ValueError("settings window required")
            if type(request_id) is not int or not 0 <= request_id <= 2147483647:
                raise ValueError("invalid settings request id")
            if kind == "preview":
                if (set(message) not in ({"type", "id", "deviceKey"}, {"type", "id", "deviceKey", "transition"})
                        or message["deviceKey"] is not None and not isinstance(message["deviceKey"], str)
                        or "transition" in message and type(message["transition"]) is not bool):
                    raise ValueError("invalid preview request")
                transition = None
                if message.get("transition", False):
                    image, transition = self.controller.preview_transition(message["deviceKey"], size=80)
                else:
                    image = self.controller.preview(message["deviceKey"], size=80)
                if image.size != (80, 80):
                    raise ValueError("invalid settings preview size")
                output = io.BytesIO()
                image.save(output, format="PNG")
                response = dict(type="preview", id=request_id, deviceKey=message["deviceKey"], size=80,
                                png=base64.b64encode(output.getvalue()).decode("ascii"))
                if transition is not None:
                    response["transition"] = transition
                self._send(session, response)
                return
            result = dict(type="result", id=request_id, ok=False)
            deferred = None
            try:
                if kind != "command" or set(message) != {"type", "protocol", "id", "name", "args"} or type(message["protocol"]) is not int or message["protocol"] != 1:
                    raise ValueError("invalid settings command")
                if request_id <= session.last_command:
                    raise ValueError("duplicate or out of order command")
                session.last_command = request_id
                deferred = self._command(session, message["name"], message["args"])
                result["ok"] = True
            except (ValueError, TypeError, KeyError) as exc:
                result.update(errorCode="invalidCommand", message=str(exc))
            except Exception as exc:
                log.exception("settings: command failed")
                result.update(errorCode="commandFailed", message=str(exc))
            self._publish(session, result)
            if deferred is not None:
                deferred()

    def _day_message(self, session, message):
        if not self._current(session):
            return
        if not session.ready.is_set():
            raise ValueError("settings handshake required")
        if (set(message) != {"type", "sessionId", "requestId", "key"}
                or message["sessionId"] != session.id
                or type(message["requestId"]) is not int or message["requestId"] < 1
                or not isinstance(message["key"], str)):
            raise ValueError("invalid day message")
        with self._lock:
            if (self._session is not session or session.closing
                    or message["requestId"] != session.day_request or message["key"] != session.day_key):
                return
            if message["type"] == "day_closed":
                session.day_key = session.day_model = session.day_refresh = session.day_pending = None
                session.day_pending_show = False
                return
            if message["type"] == "day_visible":
                session.day_pending_show = False
                session.startup_visibility_seen = True
                session.first_visible.set()
                return
            refresh, key, request = session.day_refresh, session.day_key, session.day_request
        if refresh is not None:
            # Runs on the existing reader, never creates a timer/worker per card.
            try:
                model = refresh()
            except Exception:
                log.exception("settings: day model refresh failed")
                return
            if model is not None:
                model = self._day_model_copy(model)
                with self._lock:
                    if (self._session is session and session.day_key == key
                            and session.day_request == request and not session.closing):
                        if model["key"] == key:
                            self._replace_day_locked(session, model)
                            self._send_day_locked(session)

    def _ensure_icon_jobs(self, session):
        from .iconify_process import IconifyProcessJobs
        with session.cleanup_lock:
            if not self._current(session):
                return None
            if session.icon_jobs is None:
                generation = session.catalog_generation
                session.icon_jobs = IconifyProcessJobs(self.controller,
                    lambda result: self._send(session, result),
                    lambda: self._catalog_changed(session),
                    lambda: self._current(session) and generation == session.catalog_generation)
            return session.icon_jobs

    def _end_browse(self, session):
        with session.cleanup_lock:
            with self._lock:
                jobs, session.icon_jobs = session.icon_jobs, None
                if jobs is not None:
                    self._draining_icon_jobs.add(jobs)
            session.catalog_generation += 1
            if jobs is not None:
                # Its asynchronous disposal clears temporary search caches while
                # preserving selected icons, just as a destroyed window did.
                jobs.close()

    def _catalog_changed(self, session):
        with self._model_lock:
            self._publish(session)

    def _command(self, session, name, args):
        fields = dict(setGlobal={"key", "value"}, setDevice={"deviceKey", "field", "value"},
            setProvider={"name", "enabled"}, setIconContent={"mode"}, selectDevice={"deviceKey"})
        actions = dict(refresh="refresh", diagnostics="diagnostics", checkUpdate="check_update", startUpdate="start_update",
            openData="open_data", openProject="open_project", openIssue="open_issue", openWebsite="open_website",
            openDiscord="open_discord", quit="quit", showWhatsNew="show_whats_new")
        if not isinstance(name, str) or not isinstance(args, dict) or name not in fields and name not in actions:
            raise ValueError("unknown settings command")
        if set(args) != fields.get(name, set()):
            raise ValueError("invalid settings command fields")
        if name == "setGlobal":
            key = args["key"]
            if not isinstance(key, str) or key not in GLOBAL_KEYS | {"autostart"}:
                raise ValueError("unknown global setting")
            self.controller.set_global(key, args["value"])
        elif name in ("setDevice", "selectDevice"):
            key = args["deviceKey"]
            if not isinstance(key, str) or key not in [d["key"] for d in self.controller.snapshot()["devices"]]:
                raise ValueError("device no longer available")
            if name == "selectDevice":
                with self._lock:
                    session.device_key = key
            else:
                if not isinstance(args["field"], str):
                    raise ValueError("invalid device field")
                self.controller.set_device(key, args["field"], args["value"])
        elif name == "setProvider":
            if not isinstance(args["name"], str) or type(args["enabled"]) is not bool:
                raise ValueError("invalid provider setting")
            self.controller.set_provider(args["name"], args["enabled"])
        elif name == "setIconContent":
            self.controller.set_icon_content(args["mode"])
        elif name == "showWhatsNew":
            # The existing window may fetch release notes. Acknowledge the click
            # first, then keep that work off the command/state serialization lock.
            return lambda: self._thread(self._show_whats_new, session, "settings-whats-new")
        elif name == "quit":
            # Ack and state enter the writer queue before App.quit enqueues
            # shutdown. App.quit may be called on this very reader thread.
            return lambda: self.controller.action("quit")
        else:
            self.controller.action(actions[name])

    def _show_whats_new(self, session):
        if not self._current(session):
            return
        try:
            self.controller.action("show_whats_new")
        except Exception:
            log.exception("settings: unable to open the existing what's new window")

    def _cleanup(self, session, graceful=False, *, failure=None):
        if not session.cleanup_lock.acquire(blocking=False):
            return
        try:
            # Jobs callbacks capture this session. Detach before closing so a
            # retired session/process does not wait for cyclic GC to release.
            with self._lock:
                jobs, session.icon_jobs = session.icon_jobs, None
                if jobs is not None:
                    self._draining_icon_jobs.add(jobs)
            if jobs is not None:
                jobs.close()
            if graceful:
                self._send(session, {"type": "shutdown"})
            if not graceful:
                session.stop.set()
            process = session.process
            if process is not None:
                try:
                    try:
                        process.wait(timeout=.6 if graceful else .1)
                    except subprocess.TimeoutExpired:
                        process.kill()
                        try:
                            process.wait(timeout=1)
                        except subprocess.TimeoutExpired:
                            log.warning("settings: companion did not exit after termination")
                except OSError:
                    # Security software or an invalidated process handle may
                    # prevent reaping. Still release the session and report the
                    # original failure so tray preferences remain reachable.
                    log.warning("settings: unable to reap companion", exc_info=True)
                finally:
                    session.stop.set()
                    # Once the child has exited, inherited handles cannot leave
                    # writers blocked indefinitely. Never join the calling reader.
                    try:
                        exited = process.poll() is not None
                    except OSError:
                        exited = False
                        log.warning("settings: unable to check companion exit", exc_info=True)
                    if exited:
                        for stream in (process.stdin, process.stdout, process.stderr):
                            try:
                                stream.close()
                            except (OSError, ValueError):
                                pass
            session.stop.set()
            session.ready.set()  # Wake pending startup deadline workers.
            session.first_visible.set()
            with self._lock:
                if self._session is session:
                    session.day_key = session.day_model = session.day_refresh = session.day_pending = None
                    self._session = None
                    pending, self._pending_open = self._pending_open, None
                    pending_day, self._pending_day = self._pending_day, None
                    if pending is not None and not self._closed:
                        page, device_key = pending
                        successor = _Session(page or "general", device_key)
                        successor.restore_view = page is None and device_key is None
                        self._request_show(successor)
                        self._session = successor
                        self._generation += 1
                        self._thread(self._launch, successor, "settings-launch")
                    elif pending_day is not None and not self._closed:
                        successor = _Session("general", None, settings_requested=False, launch_day_only=True)
                        self._set_day_locked(successor, *pending_day)
                        self._session = successor
                        self._generation += 1
                        self._thread(self._launch, successor, "settings-launch")
                    elif failure is not None and not self._closed and not session.closing:
                        self._queue_notification(session, self._on_failure, failure, failure=True)
        finally:
            session.cleanup_lock.release()
            # Match the model -> host lock order used by message handling. The
            # cleanup lock must be released before waiting for the model lock.
            with self._model_lock:
                with self._lock:
                    retired = self._session is None
                release = getattr(self.controller, "release_preview", None)
                if retired and callable(release):
                    release()

    def close(self):
        with self._lock:
            self._closed = True
            self._pending_open = None
            self._pending_day = None
            session = self._session
        if session is not None:
            self._cleanup(session, graceful=True)
