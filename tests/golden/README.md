# Python protocol golden observations

Exported from Python `pre-release` `761a1f2aa51b0c00f17c5337576f8f874a095ee7` (Python 3.11.15).
The first corpus (28659 observations) was frozen from Python `origin/main`
`3c2a07260ee0946879dbf4851939506ee20ef72f` for migration Phase 0.
Regenerate with `python -B tools/export_golden_vectors.py`; verify with
`python -B tools/export_golden_vectors.py --check` from the repository root.
Use the existing source-run Python requirements; no additional package is needed.
The original suite is unittest. The exact requested migration handoff uses the
word pytest in its diagram, but the exporter runs the repository's unittest suite.

## Contents

`<provider>.json` contains source SHA-256 and deterministic provider observations.
`index.json` contains test-source hashes, selection rule, counts, per-provider
coverage and the complete unextracted/excluded/partially extracted lists with
rejected callable reasons. All direct providers imports are selected by AST;
tests without those imports are outside protocol extraction. This covers
33064 observations from 3447 executed tests (2820 of them with observations),
including 22506 with bytes and 1342 with HID/USB transcripts.
The matrix in MIGRATION_STATUS.md includes every providers file, including the
registry and shared helpers. An empty transport transcript does not prove that
a provider never sends requests on hardware.

## Record schema (schema_version = 1)

- `provider`, `callable`, `test` identify the observed Python function and fixture.
- `scope` is `test-boundary` or `nested-helper`. `replay` is always
  `python-test-context`; neither scope asserts a function is pure.
- `input.values` contains serializable arguments. `self` is deliberately absent;
  its initial state belongs to the named original test. Unsupported argument
  objects reject the observation and are recorded in the index.
- `enumeration` records observed fixture entries, retaining any VID/PID,
  usage_page/usage/interface_number, path, serial and product/manufacturer strings.
  Missing values stay missing. Multiple enumerations retain observation order.
- `transport` is an ordered list of mocked operations (open_path/write/read/
  read_timeout/send_feature_report/get_feature_report/set_nonblocking/close/
  ctrl_transfer). Each has arguments and either result or raises. Delegation from
  a fake device into a fake bus does not duplicate the same I/O boundary.
- `expected` contains either `return` or propagated exception class in `raises`.
  DeviceStatus returns preserve all dataclass fields, including nullable level,
  charging_known, online, polling_paused/stale, ui_message and ui_params.
- `observability` states limits. There is no generic rate_limited/deduplicated bit
  in Python. Use result keys/request presence and the original timed assertions;
  never interpret a missing field as false. Phase 1's runner needs explicit
  adapters for instance state, private caches, module dependencies and handles.

## Reversible value encoding

Bytes, bytearray and nonempty lists of exact byte integers use
`{"hex":"00 80 ff","length":3,"python_type":"bytes|bytearray|list"}`.
Restore the indicated Python-shaped input before applying equivalent C# parsing.
Empty lists stay `[]`; invalid byte arrays (including bool, -1, 256) stay arrays,
so garbage-input tests cannot silently become valid packets. Ordinary tuples use
`{"tuple":[...]}`, sets use a canonically sorted `{"set":[...]}`, nonstring-keyed
maps use `{"map":[[key,value],...]}`, dataclasses use type plus fields, and nonfinite
float fixtures use `{"float":"nan|inf|-inf"}`. Original object maps are retained
as maps. Escaped unpaired surrogate strings preserve malformed input fixtures.
Structured native tuples such as os.stat_result require adapters and are rejected.

## Extraction limits and safety

The exporter installs the existing _sandbox guards for network, HID, serial, USB
and real Phone Link cache access before test discovery. During execution it also
blocks native-library loading and subprocess creation. Explicit native-reader,
worker and subprocess self-check fixtures are listed as excluded in the index;
their assertions are exercised in the separate full suite. Production modules
are imported under the existing test fixtures, without probing hardware.

Real clock/sleep dependencies and thread scheduling invalidate affected scenario
transcripts. Nested serializable parser observations can still be retained.
Transport accumulation is capped at 512 events per observation;
overflow rejects the whole observation. Exceptions through finally are detected
from Python return/unwind opcodes. Ambiguous exception types are rejected.
Set-derived list ordering is not frozen into a guessed deterministic order.
Duplicates within the same fixture/call/input/output are collapsed, so this
corpus does not assert repetition counts or test timing by itself.

All 33064 observations were recorded while the original Python tests passed.
On Python 3.11 a list comprehension runs in its own frame, so the exporter also
records the descriptor lists that comprehensions return; adapters account for
these extra `enumeration` entries (see `Golden/GoldenEnumerations.cs`).
Observations the C# port cannot replay are listed one per line in
`tests/HaloBattery.Tests/Fixtures/golden-pending.json`; the suite fails when a
listed observation replays or an unlisted one does not, and `GoldenPendingTests`
allowlists which provider/callable pairs (and how many records of each) may be listed,
each with its reason.
A passing export is evidence for its recorded boundary.

The corpus is the reference recording of the Python app's behaviour, not a
requirement that the C# app stay identical to it. The C# app may deliberately
differ where that fixes a bug; such a difference changes the specific adapter
expectation that covers it, with a comment naming the reason, and is listed in
CHANGELOG.md. The recorded JSON itself is never edited to make a test pass.
`--check` compares every generated JSON byte and the set of JSON filenames;
`.gitattributes` pins the generated JSON to LF on Windows checkouts.
normal export refuses stale JSON rather than deleting it. Regenerate in a fresh
process because tests monkey-patch module globals. Review source hashes and
reported gaps whenever the Python baseline changes.
