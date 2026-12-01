"""Export the existing unittest oracle without opening devices or using the network.

Run from the checkout with ``python tools/export_golden_vectors.py``. ``--check``
repeats extraction and compares it with the checked-in JSON. No production module
is changed. The schema and the boundary of automatic replay are in
docs/migration/contracts.md and tests/golden/README.md.
"""
from __future__ import annotations

import argparse
import ast
from collections import defaultdict
from dataclasses import fields, is_dataclass
import dis
import hashlib
import ctypes
import subprocess
from contextlib import ExitStack
from unittest.mock import patch
import inspect
import io
import json
import math
from pathlib import Path
import sys
import unittest
from unittest.mock import Mock


TRANSPORT_METHODS = frozenset({
    "open_path", "open", "write", "read", "read_timeout", "send_feature_report",
    "get_feature_report", "set_nonblocking", "close", "ctrl_transfer",
})
IGNORED_CALLS = frozenset({"__init__", "__repr__", "__eq__", "diagnostics"})
IDENTITY_FIELDS = (
    "vendor_id", "product_id", "usage_page", "usage", "interface_number", "path",
    "serial_number", "manufacturer_string", "product_string",
)


class UnsupportedValue(ValueError):
    pass


def encode(value):
    """Keep byte type/length, unknown booleans and tuple shape explicit."""
    if value is None or type(value) in (str, bool, int):
        return value
    if type(value) is float:
        if not math.isfinite(value):
            return {"float": str(value)}
        # Real wall/monotonic clocks are not portable fixture values. Tests with
        # explicit small fake clocks remain usable as ordinary scalar inputs.
        if abs(value) > 1_000_000:
            raise UnsupportedValue("wall-clock-dependent float")
        return value
    if isinstance(value, (bytes, bytearray)):
        return {"hex": bytes(value).hex(" "), "length": len(value),
                "python_type": type(value).__name__}
    if isinstance(value, tuple) and type(value) is not tuple:
        raise UnsupportedValue("native/structured tuple requires an explicit fixture adapter")
    if isinstance(value, tuple):
        return {"tuple": [encode(item) for item in value]}
    if isinstance(value, list):
        if value and all(type(item) is int and 0 <= item <= 255 for item in value):
            return {"hex": bytes(value).hex(" "), "length": len(value), "python_type": "list"}
        return [encode(item) for item in value]
    if isinstance(value, (set, frozenset)):
        items = [encode(item) for item in value]
        return {"set": sorted(items, key=lambda item: json.dumps(item, sort_keys=True))}
    if isinstance(value, dict):
        if all(isinstance(key, str) for key in value):
            return {key: encode(value[key]) for key in sorted(value)}
        pairs = [[encode(key), encode(item)] for key, item in value.items()]
        return {"map": sorted(pairs, key=lambda pair: json.dumps(pair[0], sort_keys=True))}
    if is_dataclass(value) and not isinstance(value, type):
        return {"dataclass": type(value).__name__,
                "fields": {field.name: encode(getattr(value, field.name))
                           for field in fields(value)}}
    raise UnsupportedValue(f"requires Python fixture object {type(value).__name__}")


def arguments(frame, mock_call=False):
    if mock_call:
        return {"args": encode(frame.f_locals["args"]),
                "kwargs": encode(frame.f_locals["kwargs"])}
    info = inspect.getargvalues(frame)
    values, unsupported = {}, []
    for name in info.args:
        if name in ("self", "cls"):
            continue
        try:
            values[name] = encode(info.locals[name])
        except UnsupportedValue as error:
            unsupported.append(f"{name}: {error}")
    if info.varargs:
        try:
            values[info.varargs] = encode(info.locals[info.varargs])
        except UnsupportedValue as error:
            unsupported.append(f"{info.varargs}: {error}")
    if info.keywords:
        try:
            values[info.keywords] = encode(info.locals[info.keywords])
        except UnsupportedValue as error:
            unsupported.append(f"{info.keywords}: {error}")
    return {"values": values, "unsupported": unsupported}


def provider_tests(root):
    """Select tests by actual provider imports, including imports inside tests."""
    selected = []
    for path in sorted((root / "tests").glob("test_*.py")):
        tree = ast.parse(path.read_text(encoding="utf-8-sig"), filename=str(path))
        imports_provider = any(
            isinstance(node, ast.ImportFrom)
            and (node.module or "").split(".")[0] == "providers"
            or isinstance(node, ast.Import)
            and any(alias.name.split(".")[0] == "providers" for alias in node.names)
            for node in ast.walk(tree)
        )
        if imports_provider:
            selected.append(path.stem)
    return selected


class Recorder:
    """Record bounded observations, never infer that a Python callable is pure."""
    MAX_TRANSPORT_EVENTS = 512

    def __init__(self, root):
        self.root = root
        self.providers = str(root / "providers").casefold()
        self.tests = str(root / "tests").casefold()
        self.test_id = None
        self.contexts = {}
        self.events = {}
        self.vectors = defaultdict(list)
        self.reasons = defaultdict(set)
        self.rejected = defaultdict(lambda: defaultdict(set))
        self.observed = set()
        self.seen = set()
        self.hazards = defaultdict(set)

    def start(self, test):
        self.test_id = test.id()

    def stop(self):
        self.test_id = None
        self.contexts.clear()
        self.events.clear()

    def invalidate(self, reason):
        for context in self.contexts.values():
            context["reject"].add(reason)
            context["vector"]["transport"].clear()

    def profile(self, frame, event, value):
        if self.test_id and self.contexts and event == "c_call":
            if getattr(value, "__module__", None) == "time" and getattr(value, "__name__", "") in {
                    "time", "monotonic", "perf_counter", "process_time", "thread_time",
                    "time_ns", "monotonic_ns", "perf_counter_ns", "sleep"}:
                self.invalidate("real clock or sleep dependency (not replayable)")

    @staticmethod
    def unwinding(frame):
        # A trace return occurs for BOTH normal return and exception propagation.
        # finally blocks emit line events while the exception is still in flight.
        return dis.opname[frame.f_code.co_code[frame.f_lasti]] not in {
            "RETURN_VALUE", "RETURN_CONST"}

    def trace(self, frame, event, value):
        if self.test_id is None:
            return None
        filename = frame.f_code.co_filename.casefold()
        in_provider = filename.startswith(self.providers + "\\") or filename.startswith(self.providers + "/")
        in_tests = filename.startswith(self.tests + "\\") or filename.startswith(self.tests + "/")
        name = frame.f_code.co_name
        if event == "call":
            if frame.f_globals.get("__name__") == "threading" and name in {"start", "wait", "join"}:
                reason = "thread/synchronization scenario; scheduling not captured"
                self.hazards[self.test_id].add(reason)
                self.rejected[self.test_id]["<test-scenario>"].add(reason)
                self.reasons[self.test_id].add(reason)
                self.invalidate(reason)
            # Keep nested standalone parsers/builders even when an outer poll is
            # rejected. Instance methods need their original fixture and are only
            # recorded at the outer boundary, without inventing initial state.
            if in_provider and name not in IGNORED_CALLS and not name.startswith("<"):
                if frame.f_code.co_flags & (inspect.CO_GENERATOR | inspect.CO_COROUTINE | inspect.CO_ASYNC_GENERATOR):
                    reason = "generator/coroutine suspension is not a function return"
                    self.rejected[self.test_id][frame.f_code.co_qualname].add(reason)
                    self.reasons[self.test_id].add(reason)
                    return self.trace
                if not self.contexts or "self" not in frame.f_locals:
                    inp = arguments(frame)
                    vector = {
                        "test": self.test_id, "provider": Path(frame.f_code.co_filename).stem,
                        "callable": frame.f_code.co_qualname, "input": inp,
                        "transport": [], "enumeration": [], "replay": "python-test-context",
                        "scope": "nested-helper" if self.contexts else "test-boundary",
                    }
                    rejected = set(inp["unsupported"])
                    if vector["scope"] == "test-boundary":
                        rejected.update(self.hazards[self.test_id])
                    self.contexts[frame] = {"vector": vector, "reject": rejected,
                                            "exceptions": set()}
            if not self.contexts:
                return None
            mock_self = frame.f_locals.get("self")
            mock_call = name == "_execute_mock_call" and isinstance(mock_self, Mock)
            operation = mock_self._mock_name if mock_call else name
            if operation in TRANSPORT_METHODS and (in_tests or mock_call):
                ancestor = frame.f_back
                while ancestor is not None:
                    if ancestor in self.events:
                        return None
                    ancestor = ancestor.f_back
                try:
                    call_args = arguments(frame, mock_call)
                except UnsupportedValue as error:
                    self.invalidate("unsupported transport argument: " + str(error))
                    return None
                if call_args.get("unsupported"):
                    self.invalidate("unsupported transport arguments")
                    return None
                entry = {"operation": operation, "arguments": call_args}
                recipients = []
                for context in self.contexts.values():
                    if context["reject"]:
                        continue
                    transport = context["vector"]["transport"]
                    if len(transport) >= self.MAX_TRANSPORT_EVENTS:
                        context["reject"].add("transport event limit exceeded")
                        transport.clear()
                    else:
                        transport.append(entry)
                        recipients.append(context)
                if recipients:
                    self.events[frame] = (entry, recipients, set())
                return self.trace
            return self.trace if in_provider or in_tests or mock_call else None
        if event == "exception":
            if frame in self.contexts:
                self.contexts[frame]["exceptions"].add(value[0].__name__)
            if frame in self.events:
                self.events[frame][2].add(value[0].__name__)
        elif event == "return":
            if frame in self.events:
                entry, recipients, errors = self.events.pop(frame)
                if self.unwinding(frame):
                    if len(errors) == 1:
                        entry["raises"] = next(iter(errors))
                    else:
                        for context in recipients:
                            context["reject"].add("ambiguous transport exception unwind")
                else:
                    try:
                        entry["result"] = encode(value)
                    except UnsupportedValue as error:
                        for context in recipients:
                            context["reject"].add("unsupported transport result: " + str(error))
            if isinstance(value, list) and value and all(
                    isinstance(item, dict) and "product_id" in item for item in value):
                try:
                    entries = [{key: encode(item[key]) for key in IDENTITY_FIELDS if key in item}
                               for item in value]
                    for context in self.contexts.values():
                        if not context["reject"] and entries not in context["vector"]["enumeration"]:
                            context["vector"]["enumeration"].append(entries)
                except UnsupportedValue:
                    self.invalidate("unsupported enumeration identity")
            if frame in self.contexts:
                self.finish(frame, value)
        return self.trace

    def finish(self, frame, value):
        context = self.contexts.pop(frame)
        vector = context["vector"]
        if isinstance(value, list) and value and '"set":' in json.dumps(vector["input"], sort_keys=True):
            context["reject"].add("list order derived from a set input; no ordered oracle")
        if self.unwinding(frame) and len(context["exceptions"]) != 1:
            context["reject"].add("ambiguous exception unwind; multiple caught/propagated types")
        if not context["reject"]:
            try:
                vector["expected"] = ({"raises": next(iter(context["exceptions"]))}
                                      if self.unwinding(frame) else {"return": encode(value)})
            except UnsupportedValue as error:
                context["reject"].add(str(error))
        if not context["reject"] and not vector["transport"] and not vector["input"]["values"] and value is None:
            context["reject"].add("no serializable input/output or mocked transport")
        if context["reject"]:
            self.reasons[self.test_id].update(context["reject"])
            self.rejected[self.test_id][vector["callable"]].update(context["reject"])
            return
        vector["observability"] = {
            "rate_limit_dedup": "returned DeviceStatus fields only; additional assertions remain in Python test",
            "initial_state": "original Python test fixture; not serialized",
            "missing_identity_fields": "not observed; not fabricated",
            "replay_limit": "observation only; dependencies, object state and handles are not a standalone replay recipe",
        }
        # Call counts inside timeout loops cannot affect the exported identity.
        payload = json.dumps(vector, sort_keys=True, ensure_ascii=True)
        if payload not in self.seen:
            self.seen.add(payload)
            self.vectors[vector["provider"]].append(vector)
        self.observed.add(self.test_id)


class RecordingResult(unittest.TextTestResult):
    def __init__(self, stream, descriptions, verbosity, recorder):
        super().__init__(stream, descriptions, verbosity)
        self.recorder = recorder
        self.test_ids = []

    def startTest(self, test):
        super().startTest(test)
        self.test_ids.append(test.id())
        self.recorder.start(test)

    def stopTest(self, test):
        self.recorder.stop()
        super().stopTest(test)


def extract(root):
    sys.path[:0] = [str(root / "tests"), str(root)]
    import _sandbox
    _sandbox.install_guards()
    selected = provider_tests(root)
    suite = unittest.TestSuite(unittest.defaultTestLoader.loadTestsFromName(name)
                               for name in selected)
    def iter_tests(item):
        if isinstance(item, unittest.TestSuite):
            for child in item:
                yield from iter_tests(child)
        else:
            yield item
    # These tests deliberately use native readers or real worker scheduling.
    # The full baseline covers them separately; extraction must not invoke them.
    excluded = []
    safe = []
    for test in iter_tests(suite):
        if test.id().startswith(("test_bluetooth_native.", "test_00_guards.",
                                 "test_experimental_hid.NamedPipeAdapterTests.")):
            excluded.append({"test": test.id(), "reason": "native-reader/thread/subprocess fixture; baseline only"})
        else:
            safe.append(test)
    suite = unittest.TestSuite(safe)
    recorder = Recorder(root)
    output = io.StringIO()
    runner = unittest.TextTestRunner(
        stream=output, verbosity=0,
        resultclass=lambda *args: RecordingResult(*args, recorder=recorder),
    )
    previous_trace = sys.gettrace()
    previous_profile = sys.getprofile()
    try:
        sys.setprofile(recorder.profile)
        sys.settrace(recorder.trace)
        def blocked(*args, **kwargs):
            recorder.invalidate("native loader/subprocess boundary blocked")
            if recorder.test_id:
                reason = "native loader/subprocess boundary blocked"
                recorder.hazards[recorder.test_id].add(reason)
                recorder.rejected[recorder.test_id]["<test-scenario>"].add(reason)
                recorder.reasons[recorder.test_id].add(reason)
            raise AssertionError("oracle may not load native libraries or start subprocesses")
        with ExitStack() as guards:
            for name in ("CDLL", "WinDLL", "OleDLL", "PyDLL"):
                if hasattr(ctypes, name):
                    guards.enter_context(patch.object(ctypes, name, blocked))
            guards.enter_context(patch.object(subprocess, "Popen", blocked))
            result = runner.run(suite)
    finally:
        sys.settrace(previous_trace)
        sys.setprofile(previous_profile)
    if not result.wasSuccessful():
        raise RuntimeError("The Python oracle failed; no vectors were written.\n" + output.getvalue())
    # A thread can start after a boundary call already completed in the same
    # test. Retain nested helper observations, but retract its scenario vectors.
    for provider in recorder.vectors:
        recorder.vectors[provider] = [v for v in recorder.vectors[provider]
                                    if v["scope"] != "test-boundary" or not recorder.hazards[v["test"]]]
    recorder.observed = {v["test"] for vectors in recorder.vectors.values() for v in vectors}
    generated = {}
    for provider, vectors in sorted(recorder.vectors.items()):
        unique = {}
        for vector in vectors:
            payload = json.dumps(vector, sort_keys=True, ensure_ascii=False)
            unique[payload] = vector
        generated[provider + ".json"] = {
            "schema_version": 1, "provider": provider,
            "source_sha256": hashlib.sha256((root / "providers" / (provider + ".py")).read_bytes()).hexdigest(),
            "vectors": sorted(unique.values(), key=lambda item: json.dumps(item, sort_keys=True)),
        }
    skipped = {test.id(): reason for test, reason in result.skipped}
    unextracted = [{"test": name, "reasons": sorted(recorder.reasons[name]) or [
        "no directly serializable provider call observed (table/config/native/mock-only test)"
    ]} for name in sorted(set(result.test_ids) - recorder.observed - skipped.keys())]
    generated["index.json"] = {
        "schema_version": 1, "selection": "test_*.py containing a providers import (AST)",
        "test_framework": "unittest", "test_modules": selected,
        "test_source_sha256": {name + ".py": hashlib.sha256(
            (root / "tests" / (name + ".py")).read_bytes()).hexdigest() for name in selected},
        "tests_run": result.testsRun, "tests_failed": len(result.failures),
        "tests_errors": len(result.errors),
        "tests_skipped": [{"test": name, "reason": reason} for name, reason in sorted(skipped.items())],
        "tests_with_vectors": len(recorder.observed), "unextracted_tests": unextracted,
        "excluded_tests": excluded,
        "rejected_calls": [{"test": test, "callable": callable_, "reasons": sorted(reasons)}
                           for test, calls in sorted(recorder.rejected.items())
                           for callable_, reasons in sorted(calls.items())],
        "partially_extracted_tests": sorted(recorder.observed & recorder.rejected.keys()),
        "replay_contract": "Python-test-context observations; no standalone replay guarantee",
        "transport_event_limit": recorder.MAX_TRANSPORT_EVENTS,
        "vector_count": sum(len(doc["vectors"]) for doc in generated.values()),
        "provider_counts": {name[:-5]: len(doc["vectors"]) for name, doc in generated.items()},
    }
    return generated


def render_document(document):
    """One observation per line keeps byte transcripts reviewable and compact."""
    if "vectors" not in document:
        return json.dumps(document, ensure_ascii=True, indent=2, sort_keys=True) + "\n"
    header = {key: value for key, value in document.items() if key != "vectors"}
    prefix = json.dumps(header, ensure_ascii=True, indent=2, sort_keys=True).rstrip()[:-1].rstrip()
    observations = ["    " + json.dumps(vector, ensure_ascii=True, sort_keys=True)
                    for vector in document["vectors"]]
    return prefix + ',\n  "vectors": [\n' + ",\n".join(observations) + "\n  ]\n}\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--output", type=Path)
    parser.add_argument("--check", action="store_true", help="compare without writing")
    args = parser.parse_args()
    root = args.root.resolve()
    destination = args.output or root / "tests" / "golden"
    generated = extract(root)
    encoded = {name: render_document(doc)
               for name, doc in generated.items()}
    if args.check:
        existing = {path.name for path in destination.glob("*.json")}
        differences = sorted(existing ^ encoded.keys())
        differences += [name for name, content in encoded.items()
                        if name in existing and (destination / name).read_bytes() != content.encode("utf-8")]
        if differences:
            print("Golden output differs: " + ", ".join(sorted(set(differences))), file=sys.stderr)
            return 1
    else:
        destination.mkdir(parents=True, exist_ok=True)
        stale = {path.name for path in destination.glob("*.json")} - encoded.keys()
        if stale:
            raise RuntimeError("Stale JSON exists; review explicitly before removing: " + ", ".join(sorted(stale)))
        for name, content in encoded.items():
            (destination / name).write_text(content, encoding="utf-8", newline="\n")
    report = generated["index.json"]
    print(json.dumps({key: report[key] for key in (
        "tests_run", "tests_failed", "tests_errors", "tests_with_vectors", "vector_count"
    )}, sort_keys=True))
    print(f"Providers: {len(report['provider_counts'])}; unextracted tests: {len(report['unextracted_tests'])}; "
          f"skipped: {len(report['tests_skipped'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
