# Python persistence and diagnostics contracts

Phase 0 audit, 2026-12-02. Baseline `3c2a07260ee0946879dbf4851939506ee20ef72f` (`origin/main`, migration branch `v2-csharp`), app version `1.18.0`. This describes source behavior, including quirks. Repository-relative evidence links assume this document is copied to `docs/migration/contracts.md`. No Python implementation was changed and no application, device probe, build, network request or profiler was run.

## Approved v2 contract changes (2026-12-02)

The Python behavior below remains the compatibility reference. The maintainer approved these v2 differences before Phase 1.

- Every project targets net10.0-windows10.0.19041.0. Core and Tray use native WinRT without Windows App SDK/WinUI. Settings remains a separate process.
- Config/history reads accept comments, trailing commas, quoted numbers and named floating-point strings. Bare Python NaN/Infinity/-Infinity and overflowing nonfinite numeric lexemes are handled at the input boundary. Nonfinite numeric values become null or field-specific safe defaults. Strict writes emit RFC 8259 JSON. Literal user names such as "NaN" remain text. History uses a temporary numeric view to distinguish poisoned numeric use from an actual null, defaulting use to zero while preserving valid samples. Nonfinite seen/sample coordinates/levels are refused.
- Core ProfileResolver/AppPaths chooses the profile once for the unified WinUI application. One in-process application service owns config/history writes, with live canWrite admission in ConfigStore and BatteryHistory. Settings uses direct services; the Phase 2.5 single-process decision supersedes the earlier companion ownership plan.
- Technical report section names and keys remain stable. The header includes Runtime: .NET 10 (C#), actual runtime version and Processes: Single WinUI 3 process.

Current implementation and checkpoint evidence are recorded in [Phase 1](phase1.md) and [migration status](../../MIGRATION_STATUS.md).

## 1. Data directory and portable mode

Evidence: [startup identity](../../halo_battery.pyw#L43), [paths](../../halo_battery.pyw#L75), [tests](../../tests/test_portable.py#L39).

* `BASE_DIR` is `dirname(sys.executable)` for frozen builds, otherwise `dirname(abspath(__file__))`, independent of cwd.
* `DATA_BASE_DIR` normally equals `BASE_DIR`. With both `--finish-update` and `--app-dir` in argv, the argument after the first `--app-dir` is used if it is an existing directory. Otherwise use `BASE_DIR`. Supplied directories are not canonicalized here.
* `APPDATA_DIR = environ.get("APPDATA", expanduser("~"))`. Only an absent variable falls back to home; an empty variable stays empty.
* `DATA_BASE_DIR/portable.txt` is tested using `exists`, not `isfile`; contents are ignored. If it exists and the base directory is writable, `PORTABLE=True`, `DATA_DIR=DATA_BASE_DIR`; otherwise `PORTABLE=False`, `DATA_DIR=APPDATA_DIR/HaloBattery`. Changing mode does not copy existing profile data.
* Writable detection creates one `.halobattery-write-<uuidhex>.tmp` with `O_RDWR|O_CREAT|O_EXCL`, mode `0600`; Windows adds `O_TEMPORARY`, other systems explicitly unlink. `OSError` means unwritable. No `os.access` or retrying tempfile probe.
* Startup calls `makedirs(DATA_DIR, exist_ok=True)`; failures are not swallowed here. Requested-but-unwritable portable mode logs a warning. Quirk: warning displays `BASE_DIR`, although the tested directory can be `DATA_BASE_DIR` for an update runner.

All these paths are directly under `DATA_DIR`:

| File | Role |
| --- | --- |
| `config.json` | Settings plus retained extension data |
| `config.json.bad` | Damaged config moved aside; an earlier `.bad` can be replaced |
| `config.json.tmp` | Fixed-name transient settings replacement |
| `history.json`, `history.json.tmp` | Battery discharge history and transient replacement |
| `status.json`, `status.json.tmp` | Optional external-consumer snapshot, not input history |
| `halo_battery.log`, `halo_battery.log.1` | INFO rotating UTF-8 log; maxBytes=512000, backupCount=1, format `%(asctime)s %(levelname)s %(message)s` |
| `diagnostics.txt` | Explicitly requested technical report |
| `tray-history-backup-<16 hex>.json` | Explorer preference backup, not battery history |
| `settings-window.json` | Existing native Settings geometry/view preferences |
| `iconify/` | Custom artwork, attribution/source metadata, pins and browsing caches |

Explicit experimental diagnostics [dispatch before these paths/logs/imports](../../halo_battery.pyw#L67). Their reports differ from `diagnostics.txt` (section 7).

## 2. config.json

### Schema and defaults

Evidence: [all defaults](../../halo_battery.pyw#L223), [validation/load/save](../../halo_battery.pyw#L408), [edge tests](../../tests/test_edge_config.py#L23).

Root must be a JSON object. There is no schema/version property or closed property list. Missing defaulted fields get values below. Unknown properties are retained without load validation, including device maps/updater state. A C# DTO must preserve extension data to round-trip current files.

```json
{
  "language": "en",
  "interval": 60,
  "low": 20,
  "full_alert": true,
  "low_sound": false,
  "notify": true,
  "bluetooth": true,
  "badges": true,
  "animation": true,
  "icon_theme": "auto",
  "update_check": true,
  "fluent_menu": true,
  "playstation_full_mode": false,
  "disabled_providers": [],
  "time_left": true,
  "percent_in_icon": false,
  "custom_icons": {},
  "ring_style": "thin",
  "filled_icons": false,
  "quiet_fullscreen": true,
  "keep_disconnected": false,
  "status_file": false
}
```

Validation rejects to default; no coercion/clamping:

| Field | Accepted loaded value |
| --- | --- |
| `interval` | Integer excluding bool, inclusive 5..3600 seconds; `60.0`, `"60"` rejected |
| `low` | Integer excluding bool, inclusive 0..100 |
| Every boolean default | Actual true/false only, not 0/1/string/null |
| `language` | Exact code `en`, `fr`, `es`, `pt`, `pl`, `zh-TW`, `zh-CN`, `ja`, `kk`, `uk`, `ru` |
| `ring_style` | String `thin` or `classic` |
| `custom_icons` | Object <=1024 entries; string keys length 1..512, each value exactly 64 lowercase hex characters (verified local Iconify asset identifier) |
| `disabled_providers` | Any array; members not validated on load |
| `icon_theme` | Any string, including empty/unrecognized; normal consumer choices are `auto`, `white`, `black`, `windows`, `topbar`, not a load-time enum |

Python integers are arbitrary precision. Duplicate JSON object names resolve to the last value. Python decoder accepts `NaN`/`Infinity`: known numeric/bool defaults reject by type, but unknown fields can retain them. Save uses default `allow_nan=True`. A strict RFC JSON schema alone cannot express this entire accepted input surface.

Formal JSON Schema (2020-12) for the **normalized known-property projection**, with extension data retained. All 22 known properties are required here because this projection describes default-expanded output. The Python serializer itself does not enforce this schema: callers can save partial/invalid dictionaries. This is not a new strict import validator. JSON Schema's mathematical `integer` also cannot distinguish lexical `60.0` from `60` as the Python loader does; preserve that distinction in parity tests/reader logic. `default` is descriptive and does not populate missing fields automatically.

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "Default-expanded HaloBattery config known-property projection",
  "type": "object",
  "required": ["language", "interval", "low", "full_alert", "low_sound", "notify", "bluetooth", "badges", "animation", "icon_theme", "update_check", "fluent_menu", "playstation_full_mode", "disabled_providers", "time_left", "percent_in_icon", "custom_icons", "ring_style", "filled_icons", "quiet_fullscreen", "keep_disconnected", "status_file"],
  "properties": {
    "language": {"type": "string", "enum": ["en", "fr", "es", "pt", "pl", "zh-TW", "zh-CN", "ja", "kk", "uk", "ru"], "default": "en"},
    "interval": {"type": "integer", "minimum": 5, "maximum": 3600, "default": 60},
    "low": {"type": "integer", "minimum": 0, "maximum": 100, "default": 20},
    "full_alert": {"type": "boolean", "default": true},
    "low_sound": {"type": "boolean", "default": false},
    "notify": {"type": "boolean", "default": true},
    "bluetooth": {"type": "boolean", "default": true},
    "badges": {"type": "boolean", "default": true},
    "animation": {"type": "boolean", "default": true},
    "icon_theme": {"type": "string", "default": "auto"},
    "update_check": {"type": "boolean", "default": true},
    "fluent_menu": {"type": "boolean", "default": true},
    "playstation_full_mode": {"type": "boolean", "default": false},
    "disabled_providers": {"type": "array", "items": {}, "default": []},
    "time_left": {"type": "boolean", "default": true},
    "percent_in_icon": {"type": "boolean", "default": false},
    "custom_icons": {"type": "object", "maxProperties": 1024, "propertyNames": {"minLength": 1, "maxLength": 512}, "additionalProperties": {"type": "string", "minLength": 64, "maxLength": 64, "pattern": "^[0-9a-f]{64}$"}, "default": {}},
    "ring_style": {"type": "string", "enum": ["thin", "classic"], "default": "thin"},
    "filled_icons": {"type": "boolean", "default": false},
    "quiet_fullscreen": {"type": "boolean", "default": true},
    "keep_disconnected": {"type": "boolean", "default": false},
    "status_file": {"type": "boolean", "default": false}
  },
  "additionalProperties": true
}
```

### Load, recovery and initial language

* Read `utf-8-sig` (optional BOM). Missing file becomes `{}`; other `OSError` returns defaults immediately without language initialization.
* JSON/encoding `ValueError` or decoded non-object means damaged. Warn and `os.replace(CONFIG_PATH, CONFIG_PATH + ".bad")`. If that fails, immediately return defaults; do not overwrite the unpreserved damaged file. Success continues with `{}`.
* Merge valid known and all unknown fields over `dict(DEFAULTS)`. One wrong known field keeps its default without quarantining the entire file. This is a shallow copy; nested defaults initially share objects. `_settings_map` detaches the default dictionary on access.
* Ordinary `load_config()` does not initialize language. Only `initialize_language=True` plus absence of `language` in decoded data invokes detection and save. Present-but-invalid language falls back to `en` without detection. Main App opts in before first tray icon. Failed save still returns detected language in memory.
* Detection uses Windows UI LANGID, exact Chinese variants or registered primary language; unsupported/non-Windows/failure gives `en`. [Source](../../halo/i18n.py#L76), [tests](../../tests/test_edge_config.py#L169).

### Optional fields and consumer semantics

Evidence: [map accessor](../../halo_battery.pyw#L2173), [presentation](../../halo_battery.pyw#L2252), [brands](../../halo_battery.pyw#L1119), [disabled providers](../../halo_battery.pyw#L2363).

These are not defaulted fields, except `custom_icons`; malformed optional fields survive loading until a consumer acts:

| Property | Normal writer shape / read fallback |
| --- | --- |
| `names` | `{deviceKey: displayName}`; use nonempty string, otherwise hardware name |
| `hidden` | `{deviceKey: displayName}`; membership hides device regardless of value type |
| `icons` | `{deviceKey: canonicalPictogram}`; unrecognized/nonstring falls back to automatic |
| `lows` | `{deviceKey: integer 0..100}`; bool/noninteger/out-of-range ignored, global `low` used; 0 valid |
| `controller_brands` | `{deviceKey: "xbox"|"playstation"|"nintendo"}`; missing/invalid gives `default`; selecting default removes entry |
| `controller_colors` | `{deviceKey: true}`; only identity `is True` enables color; disabling removes entry |
| `custom_icons` | Default-validated map above; referenced verified asset files are required as well |

`_settings_map` replaces missing/non-object maps with `{}` in memory, without itself saving. It does not sanitize individual entries. Canonical saved icon choices: `headset`, `mouse`, `bluetooth`, `gamepad`, `keyboard`, `microphone`, `speaker`, `webcam`, `health`, `phone`, `smart_home`, `watch`, `display`, `tracker`, `dualshock`, `dualsense` ([source](../../halo/icons.py#L40)). Renderer aliases `H`, `ps4`, `mic` etc. are not valid saved choices. `disabled_providers()` takes only string members into a set; unknown names remain. Menu writes sorted names.

Updater/announcement fields are retained extension data ([writer](../../halo_battery.pyw#L3336), [install writer](../../halo_battery.pyw#L3438), [after-update](../../halo_battery.pyw#L3472)):

* `update_last`: normally Unix seconds number; reader does `float(value or 0)`, catching TypeError/ValueError to 0; numeric strings/bools therefore coerce. Failed check schedules retry about 3h later.
* `update_latest`, `update_url`, `update_repo`, `update_notified`: normally strings. Repo mismatch removes all four cache fields (`update_latest`, `update_url`, `update_notified`, `update_last`) and sets `update_repo` to `HeyOkay/HaloBattery` ([source](../../halo/updates.py#L58)).
* `update_from`, `update_target`, `update_staging`: installed-update attempt strings, versions and staging path. Successful cleanup removes staging state. After-update consumes from/target markers.
* `whats_new_notes`: normally `{version:string, notes:string, url:string, date:string}`. Legacy target can be derived from its version if update_from exists. Notes consumed when shown; stale/invalid notes use current bundled release notes.
* `last_version`, `last_channel`: remembered running version/channel strings; missing prior channel means stable. `whats_new` is optional, default at consumption true, no load-time bool validation. Prior version absent with existing config means upgrade from a version that did not record versions.

### Writes and legacy migration

`save_config(cfg)` does not revalidate schema. Serialize Unicode UTF-8 without BOM, `ensure_ascii=False, indent=2`, no explicit terminal newline. Process-local Lock covers serialization, fixed `config.json.tmp` write, flush, fsync, replace destination. Success true. OSError/TypeError/ValueError/RuntimeError warns, attempts temporary cleanup, returns false. There is no directory fsync, interprocess lock or compare-and-swap; independent processes share the temporary name.

`migrate_legacy_config()` copies `%APPDATA%/BatteryTray/config.json` byte-for-byte only if current target absent. Retains source without parsing. Copy into same-directory unique `.config-migration-*.tmp`, fsync, publish without overwriting a concurrently created target (Windows rename, non-Windows hardlink followed by temporary cleanup). OSError returns false. Migrates only config, not history/log/artwork. Main startup runs after single-instance admission; verification observers skip it. Portable mode is not explicitly excluded, so target may be portable. [Source](../../halo_battery.pyw#L377), [call](../../halo_battery.pyw#L3853), [race/failure tests](../../tests/test_autostart_migrations.py#L233).

Device-key migration [source](../../halo_battery.pyw#L2652), [tests](../../tests/test_device_key_migration.py#L7): dictionary only, first 256 pairs, distinct old/new strings length 1..512. Move names/hidden/icons/lows/controller_brands/controller_colors/custom_icons and history. Existing new-key preferences/history win; remove old. Save changed config and force-save changed history independently: no cross-file transaction. Refuse during shutdown. Providers must supply proven aliases; never infer identity from display name.

## 3. history.json - discharge history

Evidence: [storage](../../halo/history.py#L60), [record/estimate](../../halo/history.py#L133), [edge tests](../../tests/test_edge_history.py#L166), [concurrency tests](../../tests/test_history_concurrency.py#L39).

One file for all devices, no schema version. Writer shape:

```json
{"devices":{"opaque-device-key":{"use":1800.0,"last":1730000000.0,"seen":1730000000.0,"samples":[[0.0,80],[600.0,79],[1200.0,78],[1800.0,77]]}}}
```

`use`/sample first coordinate are awake/on-battery usage seconds since last charge; `seen`/`last` are wall-clock Unix seconds. `last` nullable. Samples `[useSeconds, levelPercent]`, max 400. Treat device keys as opaque.

Formal schema for ordinary finite-number history records emitted from normal app observations. It specifies output structure, **not the legacy reader acceptance surface** below. No percentage bounds are imposed here because raw History.record accepts out-of-range integers; valid app readings have already passed 0..100 admission. Nonfinite Python JSON extensions cannot be represented in standard JSON Schema and require separate compatibility fixtures. Root/entry extension fields are discarded by the loader, unlike config extension data.

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "HaloBattery finite-number history writer structure",
  "type": "object",
  "required": ["devices"],
  "additionalProperties": false,
  "properties": {
    "devices": {
      "type": "object",
      "additionalProperties": {
        "type": "object",
        "required": ["use", "last", "seen", "samples"],
        "additionalProperties": false,
        "properties": {
          "use": {"type": "number"},
          "last": {"type": ["number", "null"]},
          "seen": {"type": "number"},
          "samples": {
            "type": "array", "maxItems": 400,
            "items": {"type": "array", "prefixItems": [{"type": "number"}, {"type": "integer"}], "minItems": 2, "maxItems": 2}
          }
        }
      }
    }
  }
}
```

Load:

1. No path, missing/unreadable file or JSON/encoding ValueError => return without mutation. Read `utf-8`, so unlike config a BOM is unsupported. No quarantine/deletion/rewrite.
2. Root and `devices` must be objects, otherwise iterate nothing. `load()` does not clear existing in-memory devices before merging, though startup uses a new empty instance.
3. Convert every sample pair `[float(u),int(l)]`, then keep last 400; convert use with `float(d.get("use",0.0))`, seen with `float(d.get("seen",now))`. Always load last=null regardless of file, so restart downtime is not active usage. Discard extra entry properties.
4. AttributeError/OverflowError/TypeError/ValueError in conversion/unpacking drops the entire device. Conversion precedes capping: malformed early sample invalidates good last 400.
5. Retain iff `now-seen < 60*86400` (strict boundary); future seen survives. Numeric strings/bools coerce; fractional levels truncate toward zero. No finite/range/order/monotonic validation. NaN seen fails retention, positive infinity seen survives; nonfinite use/sample times may survive. These are quirks, not sensible-estimate guarantees.

Save: instance RLock covers load/record/migration/estimates/report and entire write transaction. Requires path and dirty even when force=true. Nonforced writes need >=300 wall-clock seconds since successful save (`_saved` initially 0). UTF-8, default ensure_ascii=true, compact separators; fixed `.tmp`, close then replace. No explicit fsync, no process-shared lock. Success clears dirty/updates saved time. Only OSError swallowed; dirty remains on failure, temporary may remain. Load pruning does not mark dirty; save does not prune stale in-memory entries. App exit force-saves ([source](../../halo_battery.pyw#L3562)).

Persisted meaning:

* Coarse or level=null ignored before creating entry. Otherwise create `{use:0.0,last:null,seen:now,samples:[]}`, always update seen.
* Charging resets nonempty use/samples, sets last=null; offline sets last=null without use. Seen/last-only changes do not necessarily set dirty, so first charging/offline entry can stay unsaved.
* Online battery use adds `min(max(now-last,0),600)` when last exists, dirty even if level unchanged. Rise >=3 over last sample resets use/samples; smaller rise is jitter. Append first sample or new low, keep last 400.
* Rate = negative least-squares slope against use time, with synthetic tail at current use if unchanged. Needs >=2 samples, >=1800s span, >=3-point drop; nonnegative slope/zero variance means unknown. Seconds left = level/rate; level 0 yields zero. Format: <=0 `no use left`, <1h `less than 1 h of use left`, <48h `about N h of use left`, else rounded days; Python ties-to-even round.
* App skips hidden devices; coarse/unknown/stale/unknown-charging readings do not add active time. Raw History itself does not reject out-of-range levels; app admission is separate. [Integration](../../halo_battery.pyw#L2853), [admission](../../halo_battery.pyw#L1186).
* Key migration removes old, existing new wins; move into absent new sets last=null, marks dirty; app force-saves. No averaging/merging histories.

No BatteryTray/history.json import or alternate discharge-history filename exists here. `tray-history-backup-*` is separate below; bundled `iconify_data/historical_metadata.json.gz` is catalog/license metadata, not user history.

## 4. Explorer tray-history backup

Evidence: [schema/write](../../halo/tray_history.py#L146), [reconcile](../../halo/tray_history.py#L213), [fake-registry tests](../../tests/test_tray_history.py#L120).

`DATA_DIR/tray-history-backup-<sha256(normalizedExeUtf8)[:16]>.json` is a bounded journal written before obsolete own Explorer rows are removed. Exe normalization: slash-to-backslash, ntpath.normpath/normcase; only fully qualified local-drive EXE, no shared Python launcher/UNC/environment placeholder/NUL.

```json
{"format":1,"executable":"c:\\apps\\halobattery\\halobattery.exe","batches":[{"created_utc":"2026-12-02T00:00:00+00:00","registry":"HKEY_CURRENT_USER\\Control Panel\\NotifyIconSettings","records":[{"key":"123","children":[],"values":[{"name":"ExecutablePath","type":1,"value":"C:\\Apps\\HaloBattery\\HaloBattery.exe"},{"name":"UID","type":4,"value":0},{"name":"IconSnapshot","type":3,"value":{"base64":"AP8="}}]}]}]}
```

Type is original registry numeric kind. Value: null, exact string/integer, string array or `{base64:...}` for original bytes; supported unknown registry values preserved. Own rows require matching normalized exe, uint64 decimal key, uint32 DWORD UID, no child keys or value name containing `guid`. Master UID `0x48424D10`. Existing master visibility wins; inheritance requires pre-ADD snapshot, unchanged legacy and absent new master preference; recheck before mutation.

Existing journal read UTF-8 <=4MiB; validates root object, format comparing equal to 1, same executable, array batches. Nested batches not comprehensively validated. Existing identical records in any dict batch avoid adding batch. Max 64 batches and 4MiB final bytes; refuse rather than discard old. Unicode compact UTF-8, unique same-directory `<destination>.*.tmp`, flush/fsync, replace, finally unlink. Backup error blocks registry mutation. Reconcile never recursively removes rows; changed/disappeared/other-app/unknown-schema records preserved. Retain journal during migration; not an ETA input or authorization to clean Explorer in Phase 0.

## 5. Companion persistence

### status.json

[Schema](../../halo_battery.pyw#L3245), [atomic helper](../../halo_battery.pyw#L493), [English-output test](../../tests/test_i18n.py#L435).

```json
{"app":"Halo Battery","version":"1.18.0","running":true,"updated":"2026-12-02T12:00:00","updated_unix":1796212800,"devices":[{"key":"opaque-key","name":"My mouse","level":85,"charging":false,"charging_known":true,"online":true,"polling_stale":false,"kind":"mouse","approx":null,"low_alert_at":20,"seconds_left":7200,"text":"My mouse: 85%, about 2 h of use left"}]}
```

Updated local time without timezone; updated_unix integer Unix seconds. Level nullable integer, approx nullable descriptive string, seconds_left nullable integer truncated toward zero, suppressed for approximate/charging/offline/unknown-charging devices. `time_left=false` hides tooltip text but not numerical status ETA. Hidden devices omitted; names/pictograms/low settings honored; text English regardless of UI language. Preserve results order. No read/import of this file. Enabled by status_file; disabling removes; shutdown when enabled writes running=false/devices=[] after history save. Unicode UTF-8 indent=2, fixed same-directory `.tmp` then replace; helper has no fsync/internal lock/catch; app caller supplies lock/error handling.

### settings-window.json (already native; preserve separately)

[Reader/writer](../../ui/HaloBattery.Settings/WindowStateStore.cs#L7), [verification](../../ui/HaloBattery.Settings/MainWindow.WindowStateVerification.cs#L113). Under full path of directory supplied to Settings, independent from config.

Exact current 12-property schema: width int[320,16384], height int[240,16384] DIPs; railExpanded bool; x/y int[-1000000,1000000] or null, both null or both nonnull, physical coordinates; dpi int[48,768]; monitor string<=128 without controls; maximized bool; page enum general/devices/icons/notifications/advanced/about; selectedDeviceKey null or string length 1..1024 without controls; scrollOffset finite double[0,10000000]; expandedCards string<=256 containing only 0/1. Case-sensitive names; duplicate/unknown fields rejected by required-field/exact count checks. Accept exact old 3-field width/height/railExpanded or old 8-field geometry schema, later fields defaulted. Defaults 1280x900, expanded rail, null x/y, 96dpi, empty monitor, false maximized, general page, null device, zero scroll, empty expandedCards. Reject >16384 characters/depth>4; load also rejects >16384 file bytes. Invalid/unreadable gives defaults without overwriting. Save validates serialized state first; per-store semaphore, unique `.settings-window-<guid>.tmp`, UTF-8, flushToDisk, move overwrite, cleanup finally.

### Artwork/cache and update transaction boundary

Preserve custom_icons with referenced `iconify/assets/<id>/` source/metadata/glyph/attribution, not just hash strings. [Asset load](../../halo/iconify_catalog.py#L1174), [pins](../../halo/iconify_catalog.py#L947). A field-by-field catalog cache schema freeze is outside this config/history/report audit; browsing caches must not be equated with unique user selections. `.halobattery-update.json`, `.halobattery-stage.json` and rollback files are durable Python updater recovery state, not user settings/history. Do not reinterpret/discard during migration; separate updater handover audit needed before packaging ([protected paths](../../halo/updates.py#L82), [serialization](../../halo/updates.py#L733)).

## 6. diagnostics.txt ordered contract

Evidence: [generator](../../halo_battery.pyw#L2548), [request freshness](../../halo_battery.pyw#L2531), [language-independence test](../../tests/test_i18n.py#L448).

English technical text, not localized UI. Returned string is content passed to UTF-8 write without BOM. `"\n".join(lines)` does not explicitly add a final newline; Windows text mode translates LF to CRLF on disk. A retained blank log line can still create terminal newline. Direct truncate/write to final file, not atomic, no fsync, write errors propagate. Windows then startfile/default editor; only OSError ignored.

In this template angle-bracket substitutions and square-bracket optional groups are explanatory notation, not literal brackets except device keys:

```text
Halo Battery v<VERSION>  <local YYYY-MM-DD HH:MM:SS>
Python <sys.version first token>  <sys.platform>
data folder: <DATA_DIR>[  (portable)]

[HID support unavailable: <HID_BACKEND_ERROR>

]=== Poll result ===
<describe(status) + "   [" + key + "]", each in results order; or (nothing)>
<user-choice lines, below>
[device types turned off: <sorted names joined by ", ">]
quiet while gaming: <on|off>, full-screen app in front now: <True|False>, <N> notification(s) held
status file: <STATUS_PATH|off>

=== Battery history (time left) ===
<history.report()>

=== Icon colour ===
mode: <cfg icon_theme or auto>, icons drawn for a <light|dark> bar
window events: <not used|on, N received|unavailable, N received>
<theme_report() or (failed: EXCEPTION)>

=== Protocol details ===
PlayStation full mode over Bluetooth: <on (the app switches the controller)|off (listen only)>
<runtime or enabled providers' lines>

<inventory heading/payload, below>

=== Recent log entries ===
<last 120 log lines or (log is empty) on OSError>
```

User-choice lines: zero or more, immediately after results, no extra heading/blank, this group order, dictionary insertion order within group:

```text
hidden by the user: <value>   [<key>]
renamed by the user: <value>   [<key>]
icon picked by the user: <value>   [<key>]
low battery alert set by the user: <value>%   [<key>]
```

No custom_icons/controller brands/colors group. Maps use `_settings_map`, so report can normalize malformed map objects in memory without saving. Poll describe uses original status name and English state, no renamed name or ETA argument; rename appears separately. Empty results show `(nothing)` even if map lines follow. User values use f-string conversion without per-entry sanitation. [State formatting](../../halo_battery.pyw#L1290).

History sorted by key: `[KEY] N sample(s), U.U h of use since the last charge, R.RR %/h of use`, otherwise last phrase `no estimate yet`; empty exactly `(no history yet)` ([source](../../halo/history.py#L200)).

Theme sub-lines in exact order ([source](../../halo/icons.py#L798)):

1. Optional `process list failed: E`.
2. `MyDockFinder detected: BOOL (looking for <sorted expected names> or 'mydock' in the name)`.
3. `processes with 'dock' or 'finder' in the name: <sorted matches|none>`.
4. `Windows theme: light|dark`.
5. Optional `top bar sample failed: E`.
6. If sample exists: `top bar sample: WxH, median luminance L (light >= T, dark <= T)`.
7. Zero or more `under the bar at x=X: CLASS (EXE) window|ignored`; empty class `-`, absent exe `?`.
8. `windows under the menu bar: VALUE`.
9. `wallpaper mean luminance: VALUE (light >= T, dark <= T)`.

Last three operations share exception handler `window / wallpaper check failed: E`; thresholds/expected process names are source constants. No bitmap embedded.

Inventory branches:

* With `_polling_runtime`, protocol = runtime.diagnostics(), then blank and **`=== Cached HID inventory ===`**, then `_native_transport.diagnostics()`. Despite heading, this is transport statistics, not new enumeration. Runtime starts cached `_hid_diagnostics`; enabled slots with lines add `[Provider: OWNER]` then payload. Enabled lease/circuit messages appended per slot ([source](../../halo/polling.py#L216)).
* Exact transport lines: `Native HID transport: enabled|HID backend not installed`; `Native workers: 2; report limit: 32768 bytes`; `Native device handles: N`; `Native active calls: N`; `Native quarantined calls: N` ([source](../../halo/hid_transport.py#L462)).
* Without runtime, providers in list order then Bluetooth iff cfg.bluetooth, skipping disabled names; concatenate provider-specific diagnostics. Blank and **`=== All HID devices ===`**, then dump_hid(). Provider payload headings/text owned by providers, not fixed in write_diag.
* dump_hid() ([source](../../halo_battery.pyw#L3706)): absent backend => `HID support unavailable: ERROR` if error exists, otherwise `hidapi is not installed`. Enumeration exception => `hid.enumerate: EXCEPTION`. Otherwise sort vendor_id/product_id/interface_number(default 0), each `VID=vvvv PID=pppp if=I usage=uuuu:uuuu 'MANUFACTURER' 'PRODUCT'`; lowercase hex minimum width 4; absent maker/product empty. No path/serial in this helper. Empty inventory has no placeholder.

Read log UTF-8 errors=replace, whole file then last 120, rstrip only LF. Empty readable log contributes zero lines, not `(log is empty)`; that placeholder only on OSError. Most report sections lack general exception handlers.

Request sets runtime diagnostic event and normal request flag. Fallback Bluetooth clears fresh event, wakes Bluetooth poll, daemon waits up to 70s then wakes report processing; otherwise wake immediately. Native polling runtime has separate discovery event/deadline. Report request is not unconditional synchronous fresh poll of every device; cached/unavailable observations remain relevant.

### Privacy

Main report has no universal redaction/anonymization pass. Includes absolute data/status paths (often username-bearing), stable keys, original names and nicknames/hidden names, thresholds, use/rate data, OS/Python version, provider payload, dock/finder process names, window classes/executable names under bar, luminance summaries, exceptions, last 120 log lines. Logs/provider output can expose additional identifiers/device paths/sensitive exception content. dump_hid omits path/serial but entire report is not anonymous. Generator writes locally and opens editor, no upload. Stronger redaction needs deliberate behavior change/fixtures; do not claim Python already does it.

## 7. Other diagnostic outputs

* `--probe`: independent text sections, stdout when usable, else `HaloBattery-probe.txt` beside frozen executable or source cwd; OSError falls back to temp directory, then editor. Not diagnostics.txt or atomic writer. [Source](../../halo_battery.pyw#L3722).
* `--diagnose-device`: dispatch before app initialization, acknowledged experimental modes. Explicit **new** JSON file required for frozen/no-console, optional with console; open x/UTF-8, no overwrite or parent creation. JSON ensure_ascii=true plus newline, stdout too when present. Base fields `{experimental:true, release_hold:bool, freshness:"unverified", reading:null|providerReading, diagnostics:[string]}`. Guard/native cleanup failures discard reading; providerReading has device-specific contract. Does not publish tray/history observations. [Source](../../halo/device_diagnostics.py#L54), [CLI file handling](../../halo/device_diagnostics.py#L120), [tests](../../tests/test_device_diagnostics_entrypoint.py#L1), [offline privacy regression](../../tests/test_diagnostic_review_regressions.py#L19). Its exception sanitation does not apply to write_diag.

## 8. Unresolved migration decisions and source quirks

### DeviceStatus and fixture output contract

[Dataclass and defaults](../../providers/base.py#L12), [native publication validation](../../halo/polling.py#L387), [app backstop](../../halo_battery.pyw#L1186), [corresponding tests](../../tests/test_polling_status_validation.py#L26). DeviceStatus is an in-memory provider result, not a persisted JSON file. The following JSON projection is for migration/golden fixtures; it includes **all 15 dataclass fields**, not a proposal to store it in config/history. Only key/name are constructor-required; a complete projection materializes the other defaults. Dataclass annotations themselves do not enforce runtime types. Level below is normalized publication output; raw providers can return finite floats in 0..100, rounded ties-to-even after range validation. Invalid levels (bool/string/out-of-range/nonfinite) become null and clear approx/ui_message/ui_params, preserving identity/state metadata. The existing boundary does not generally validate every other annotated field, so this schema describes intended typed output rather than a new Python validation guarantee.

```json
{
  "$schema": "https://json-schema.org/draft/2020-12/schema",
  "title": "Complete normalized DeviceStatus fixture projection",
  "type": "object",
  "required": ["key", "name", "level", "charging", "online", "source", "approx", "kind", "via", "wake_on_input", "charging_known", "polling_paused", "polling_stale", "ui_message", "ui_params"],
  "additionalProperties": false,
  "properties": {
    "key": {"type": "string"},
    "name": {"type": "string"},
    "level": {"type": ["integer", "null"], "minimum": 0, "maximum": 100, "default": null},
    "charging": {"type": "boolean", "default": false},
    "online": {"type": "boolean", "default": true},
    "source": {"type": "string", "default": ""},
    "approx": {"type": "string", "default": ""},
    "kind": {"type": "string", "default": ""},
    "via": {"type": "string", "default": ""},
    "wake_on_input": {"type": "boolean", "default": false},
    "charging_known": {"type": "boolean", "default": true},
    "polling_paused": {"type": "boolean", "default": false},
    "polling_stale": {"type": "boolean", "default": false},
    "ui_message": {"type": "string", "default": ""},
    "ui_params": {"type": "object", "additionalProperties": true, "default": {}}
  }
}
```

`charging` is a nonnullable bool in DeviceStatus; unknown charging is represented by charging_known=false, not charging=null. Experimental diagnostic reading dictionaries are a **different type** with `percentage` rather than `level` and nullable charging: [Tachi](../../providers/lamzu_sw.py#L144), [targeted adapter](../../halo/device_test_adapters.py#L86). Endgame's wired experimental dictionary can have charging=true with charging_known=false because this is connection inference, percentage=null, freshness=unverified ([source](../../providers/endgame_4k.py#L93)). Do not collapse these into DeviceStatus or equate inferred true with a verified charger query.

`approx` is descriptive text, not a boolean or always a coarse percentage. [is_coarse_reading](../../providers/base.py#L46) requires level nonnull and approx beginning `about `; other nonempty strings include placeholders/last-known/cable-derived state. `kind`/`via`/`source` are open strings, not invented enums. wake_on_input distinguishes a sleeping receiver refreshed by activity from an off device; polling_paused is intentionally cached, polling_stale is failed native I/O; neither is a generic rate-limit flag. ui_message/ui_params retain localization keys/parameters while English approx remains available to diagnostics.

There are **no general `rate_limited` or `deduplicated` fields** in DeviceStatus or Provider.poll output. Golden vectors for these must encode observable behavior in a fixture wrapper: timed call sequences, unchanged cache or removed output keys, request counts/absence, and any actual polling_paused/stale state. Example rate-limit evidence: [ATK implementation](../../providers/atk_keyboard.py#L137), [success/retry timing tests](../../tests/test_atk_rate_integration.py#L35). Do not manufacture false rate-limit flags for unobserved internals.

Deduplication is a transformation of result lists: [controller Bluetooth winner](../../halo_battery.pyw#L1125) and [HID-vs-Bluetooth filtering](../../halo_battery.pyw#L1214), [tests](../../tests/test_bt_duplicates.py#L33). A missing key after merge demonstrates suppression; the surviving DeviceStatus does not carry a dedup bit. Provider-level transport preference can be separate from app-level dedup; preserve each fixture's observation boundary.

Aliases are separate metadata, not DeviceStatus properties: [Provider.legacy_key_aliases](../../providers/base.py#L70) returns cached old-to-new identity after a successful poll without new I/O. [PollBatch](../../halo/polling.py#L38) contains hid/fresh_keys/completed/owners/aliases. Runtime alias admission requires exact dict <=256, distinct exact strings length 1..256, no ASCII controls/DEL ([source](../../halo/polling.py#L431)); invalid metadata yields a diagnostic while keeping battery readings. Consume emits a one-shot alias only for fresh online nonstale targets, old key absent from owners, unique target observation, no conflicting old-to-target choices or multiple old keys converging on one target ([source](../../halo/polling.py#L185)). Preserve aliases alongside readings in fixtures, including empty aliases and ambiguity suppression. App's later defensive migration bound of 512 characters (section 2) is a separate boundary, not the stricter runtime admission bound.

### Decisions

Record approved behavior choices in MIGRATION_STATUS.md before implementation; this list authorizes no silent changes.

1. Python JSON leniency vs System.Text.Json: extension-data retention, duplicate last-wins, arbitrary integers and nonfinite numbers need explicit parity/recovery policy.
2. History sanitation: numeric-string/bool coercion, truncation, nonfinite/out-of-range acceptance and load-without-clear are current behavior; existing tolerance tests are not comprehensive poisoned-estimate tests.
3. Durability/concurrency: stronger history/diagnostics atomic writes and unique temp names may help, but Python has no history/status fsync, atomic diagnostics, process-shared config/history lock or cross-file transaction. The unified application service owns writes under the approved Phase 2.5 architecture; that is a design decision, not an existing Python guarantee.
4. Portable identity: which v2 executable supplies marker/profile base; retain update-runner --app-dir intent and avoid accidental profile switch. No automatic existing-profile copy occurs in Python.
5. Diagnostics runtime header currently says Python; .NET identification and cached-inventory heading semantics need review while preserving section structure. Whole-text byte parity requires normalization of time/version/platform/path.
6. Companion recovery: retain tray journals/window state/custom artwork/attribution and Python updater transactions. New exe names affect tray hash/Explorer identities. Separate updater/catalog schema audit required before packaging/data ownership changes; not completed here.
7. Coverage gap: no single complete golden diagnostics.txt fixture covers runtime/fallback, populated maps, backend error, log error/empty log and theme exceptions. Existing test verifies language independence and selected headings/content. Add deterministic file/string fixtures before porting generator.
8. **Framework decision resolved in Phase 1:** all projects now target net10.0-windows10.0.19041.0. Existing Settings retains supported OS10.0.19041.0, Windows SDK package10.0.26100.57, runtime/targeting pack10.0.15 and pinned WinUI packages. All four projects built successfully together. Core/Tray have no Windows App SDK dependency. Other original decisions1-5 above are superseded by the approved v2 changes at the top of this document. Companion recovery audits and whole-report fixture expansion remain future work as described.

## 9. Verification record

Reviewed corresponding source/tests: test_edge_config, test_portable, test_autostart_migrations, test_edge_history, test_history_concurrency, test_new_features, test_device_key_migration, test_tray_history, test_i18n, diagnostic entrypoint/regression tests, native WindowStateStore and its verification source. Assertions are evidence of expected behavior, not a claim they were executed here. Documentation-only Phase 0 subtask: no dotnet scaffold/build/test, no hardware/network, no runtime profile writes. Python source unchanged.

Parent integration verification reported the full Python suite: 4267 tests run, 5 skipped, successful. That suite was run by the parent task, not this documentation subtask. Formal snippets were parsed as JSON and checked against source DEFAULTS/dataclass fields without importing the application; they are documentation contracts, not installed/enforced runtime validators.
