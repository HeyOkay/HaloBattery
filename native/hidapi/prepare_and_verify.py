"""Prepare/verify pinned HIDAPI source and deterministic native lifetime tests.

Writes only below the explicit absolute output directory. Never loads a HID DLL
itself (the build script's DLL thread test loads only the candidate it built).
"""
import argparse
import datetime
import hashlib
import json
from pathlib import Path
import re
import shutil
import stat
import subprocess
import zipfile

SOURCE_URL = "https://github.com/libusb/hidapi/archive/refs/tags/hidapi-0.15.0.zip"
SOURCE_SHA256 = "dea0c29849e7cac86a4561bf36ba0d97a755a16dc99b9e75714f4af7ea2af2f1"
OFFICIAL_SHA256 = "d4c05ba2138cb5259a7f796464b5eaa63b9f8f67bb5cb003f96989244ee01583"
UPSTREAM_HID_SHA256 = "d7f2e2302d49550aba46decd90e4f0bd21a358c21fce9a9508e0ea02025c8877"
CANDIDATE_HID_SHA256 = "ff408ebb6a816a2180bddf801e719dc24ea4ac0b9267c2b0e8ca1d5bf4b3bbd9"
SOURCE_DIRECTORY = "hidapi-hidapi-0.15.0"
REPARSE_POINT = 0x400


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def sha256(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def output_root(value):
    path = Path(value)
    require(path.is_absolute() and re.fullmatch(r"[A-Za-z]:", path.drive) is not None
            and path != Path(path.anchor),
            "OutputRoot must be an absolute local drive directory, not a drive root or UNC path")
    require(".." not in path.parts, "OutputRoot may not contain parent traversals")
    for parent in [*reversed(path.parents), path]:
        if parent.exists():
            require(not (parent.lstat().st_file_attributes & REPARSE_POINT),
                    f"OutputRoot parent is a reparse point: {parent}")
    return path


def write_text(path, value):
    path.write_bytes(value.encode("utf-8"))


def write_json(path, value):
    write_text(path, json.dumps(value, ensure_ascii=False, indent=2) + "\n")


def apply_exact_patch(source, patch):
    lines = source.splitlines(keepends=True)
    diff = patch.splitlines(keepends=True)
    require(diff[:2] == ["--- a/windows/hid.c\n", "+++ b/windows/hid.c\n"],
            "Patch must target only windows/hid.c")
    cursor = 0
    result = []
    index = 2
    while index < len(diff):
        header = re.fullmatch(r"@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@.*\n", diff[index])
        require(header is not None, f"Invalid unified patch hunk: {diff[index]!r}")
        start = int(header[1]) - 1
        require(cursor <= start <= len(lines), "Overlapping/out-of-range patch hunk")
        result.extend(lines[cursor:start])
        cursor = start
        old_count = new_count = 0
        index += 1
        while index < len(diff) and not diff[index].startswith("@@ "):
            line = diff[index]
            require(line[:1] in (" ", "+", "-"), "Unexpected patch content")
            if line[0] in " -":
                require(cursor < len(lines) and lines[cursor] == line[1:],
                        f"Patch context mismatch at upstream line {cursor + 1}")
                cursor += 1
                old_count += 1
            if line[0] in " +":
                result.append(line[1:])
                new_count += 1
            index += 1
        require(old_count == int(header[2] or 1) and new_count == int(header[4] or 1),
                "Unified patch hunk length mismatch")
    result.extend(lines[cursor:])
    return "".join(result)


def extract_function(source, name):
    match = re.search(r"^.*\b" + re.escape(name) + r"\([^\n]*\)\n\{", source, re.M)
    require(match is not None, f"Function not found: {name}")
    index = source.index("{", match.start()) + 1
    depth = 1
    while depth:
        if source[index] == "{":
            depth += 1
        elif source[index] == "}":
            depth -= 1
        index += 1
    return source[match.start():index]


def fixture(source, baseline=False):
    structure = re.search(r"struct hid_device_ \{.*?\n\};", source, re.S)
    require(structure is not None, "Missing private HID structure")
    structure = structure[0]
    names = ["free_hid_device", "hid_write", "hid_close"]
    if baseline:
        # Unused by original function bodies; allows the same test harness to compile.
        structure = structure.replace("\n};", "\nBOOL write_pending;\n};")
    else:
        names.insert(0, "cancel_and_drain_io")
    return "\n\n".join([structure, *[extract_function(source, name) for name in names]]) + "\n"


def extract_block(source, pattern):
    match = re.search(pattern, source, re.S | re.M)
    require(match is not None, f"Declaration not found: {pattern}")
    return match[0].rstrip("\n")


def thread_fixture(source, baseline=False):
    """Production global-error/initialisation state and bodies for thread_error_tests.c."""
    structure = re.search(r"struct hid_device_ \{.*?\n\};", source, re.S)
    require(structure is not None, "Missing private HID structure")
    parts = [structure[0], extract_block(source, r"^static BOOLEAN hidapi_initialized = FALSE;$")]
    if baseline:
        parts.append(extract_block(source, r"^static wchar_t \*last_global_error_str = NULL;$"))
    else:
        parts.append(extract_block(source, r"^/\* Local thread-safety fix: hid_enumerate.*?"
                                           r"^static SRWLOCK hidapi_init_lock = SRWLOCK_INIT;$"))
        parts.append(extract_block(source, r"^/\* Local thread-safety fix: the global .*?"
                                           r"^static HIDAPI_THREAD_LOCAL wchar_t \*last_global_error_str = NULL;$"))
    names = ["register_winapi_error_to_buffer", "register_string_error_to_buffer",
             "register_global_winapi_error", "register_global_error", "hid_init", "hid_exit", "hid_error"]
    if not baseline:
        names.append("DllMain")
    return "\n\n".join([*parts, *[extract_function(source, name) for name in names]]) + "\n"


FIXTURES = [("production-lifetime.inc", fixture, False), ("upstream-lifetime.inc", fixture, True),
            ("production-thread-error.inc", thread_fixture, False),
            ("upstream-thread-error.inc", thread_fixture, True)]


def source_files(root):
    return {p.relative_to(root).as_posix(): {"bytes": p.stat().st_size, "sha256": sha256(p)}
            for p in sorted(root.rglob("*")) if p.is_file()}


def prepare(args):
    root = output_root(args.output_root)
    archive = root / "hidapi-0.15.0-source.zip"
    require(sha256(archive) == SOURCE_SHA256, "Source archive SHA-256 mismatch")
    require(sha256(Path(args.official_dll)) == OFFICIAL_SHA256, "Official DLL SHA-256 mismatch")
    upstream = root / "upstream" / SOURCE_DIRECTORY
    candidate = root / "candidate-source"
    require(not upstream.exists() and not candidate.exists(), "Use a fresh output directory")
    with zipfile.ZipFile(archive) as source:
        for entry in source.infolist():
            parts = entry.filename.split("/")
            require(parts[0] == SOURCE_DIRECTORY and ".." not in parts and
                    "\\" not in entry.filename and ":" not in entry.filename,
                    f"Unsafe archive member: {entry.filename}")
            require(not stat.S_ISLNK(entry.external_attr >> 16), "Archive symlink forbidden")
        source.extractall(root / "upstream")
    require(sha256(upstream / "windows/hid.c") == UPSTREAM_HID_SHA256,
            "Upstream hid.c SHA-256 mismatch")
    shutil.copytree(upstream, candidate)
    patched = apply_exact_patch((upstream / "windows/hid.c").read_text(encoding="utf-8"),
                                Path(args.patch).read_text(encoding="utf-8"))
    write_text(candidate / "windows/hid.c", patched)
    require(sha256(candidate / "windows/hid.c") == CANDIDATE_HID_SHA256,
            "Patched hid.c differs from reviewed implementation")
    original = (upstream / "windows/hid.c").read_text(encoding="utf-8")
    for name, build, baseline in FIXTURES:
        write_text(root / name, build(original if baseline else patched, baseline))
    shutil.copyfile(candidate / "LICENSE-bsd.txt", root / "build/LICENSE-bsd.txt")
    write_json(root / "source-provenance.json", {
        "upstream_url": SOURCE_URL, "archive_sha256": SOURCE_SHA256,
        "upstream_hid_c_sha256": UPSTREAM_HID_SHA256,
        "candidate_hid_c_sha256": CANDIDATE_HID_SHA256,
        "patch_sha256": sha256(Path(args.patch)), "source_files": source_files(upstream),
        "licenses": ["LICENSE.txt", "LICENSE-bsd.txt", "LICENSE-orig.txt", "LICENSE-gpl3.txt"]})


def verify(args):
    root = output_root(args.output_root)
    upstream = root / "upstream" / SOURCE_DIRECTORY
    candidate = root / "candidate-source"
    originals = source_files(upstream)
    modified = source_files(candidate)
    require(originals.keys() == modified.keys(), "Candidate source membership changed")
    changed = [p for p in originals if originals[p] != modified[p]]
    require(changed == ["windows/hid.c"], f"Unexpected source changes: {changed}")
    require(sha256(root / "hidapi-0.15.0-source.zip") == SOURCE_SHA256, "Archive changed")
    require(sha256(upstream / "windows/hid.c") == UPSTREAM_HID_SHA256, "Upstream changed")
    require(sha256(candidate / "windows/hid.c") == CANDIDATE_HID_SHA256, "Candidate changed")
    for name, build, baseline in FIXTURES:
        tree = upstream if baseline else candidate
        expected = build((tree / "windows/hid.c").read_text(encoding="utf-8"), baseline)
        require((root / name).read_text(encoding="utf-8") == expected,
                f"Test fixture differs from production function bodies: {name}")
    official = Path(args.official_dll)
    require(sha256(official) == OFFICIAL_SHA256, "Pinned official DLL changed")
    exports = {}
    dependencies = {}
    for role, binary in [("official", official), ("candidate", root / "build/hidapi.dll")]:
        for kind in ["exports", "dependents", "headers"]:
            text = subprocess.check_output([args.dumpbin, "/" + kind, str(binary)], text=True)
            write_text(root / (role + "-" + kind + ".txt"), text)
            if kind == "exports":
                exports[role] = re.findall(r"^\s+(\d+)\s+[0-9A-F]+\s+[0-9A-F]+\s+(hid_\S+)", text, re.M)
            elif kind == "dependents":
                dependencies[role] = re.findall(r"^\s+(\S+\.dll)\s*$", text, re.M | re.I)
            else:
                require(re.search(r"8664 machine \(x64\)", text) is not None, "Expected x64 PE")
    require(exports["official"] == exports["candidate"] and len(exports["candidate"]) == 28,
            "Export name/ordinal ABI mismatch")
    require(dependencies["official"] == dependencies["candidate"] == ["KERNEL32.dll"],
            "Imported DLL dependencies differ")
    results = json.loads((root / "test-results.json").read_text(encoding="utf-8-sig"))
    require(results == {"passed": 16, "failed": 0, "hardware": False,
                        "production_bodies_extracted": True}, "Unexpected test results")
    thread_results = json.loads((root / "thread-error-results.json").read_text(encoding="utf-8-sig"))
    require(thread_results == {"passed": 5, "failed": 0, "hardware": False, "production_bodies_extracted": True,
                               "debug_heap_checked": True}, "Unexpected thread-error test results")
    dll_results = json.loads((root / "dll-thread-error-results.json").read_text(encoding="utf-8-sig"))
    require(dll_results == {"passed": 2, "failed": 0, "hardware": False, "threads": 16, "iterations": 300,
                            "exiting_threads": 512}, "Unexpected candidate DLL thread-error results")
    exits = json.loads((root / "test-exit-codes.json").read_text(encoding="utf-8-sig"))
    require(exits == {"candidate": 0, "upstream_write": 1, "upstream_close": 1, "thread_error": 0,
                      "upstream_thread_error": 1, "dll_thread_error": 0, "dll_without_exit_hook": 1},
            "Unexpected test exit codes")
    require("pending_write == 0" in (root / "upstream-negative-control.log").read_text(encoding="utf-8-sig"),
            "Original write did not fail the intended ownership assertion")
    require("pending_read == 0 && pending_write == 0" in (root / "upstream-close-negative-control.log").read_text(encoding="utf-8-sig"),
            "Original close did not fail the intended ownership assertion")
    require("wcscmp(hid_error(NULL), mine) == 0" in (root / "upstream-thread-error-negative-control.log").read_text(encoding="utf-8-sig"),
            "Original shared global error did not fail the intended own-text assertion")
    require("leaked < 16 * 1024" in (root / "dll-without-exit-hook-control.log").read_text(encoding="utf-8-sig"),
            "DLL built without the thread-exit hook did not fail the intended leak assertion")
    inputs = Path(__file__).parent
    record = {"utc": datetime.datetime.now(datetime.timezone.utc).isoformat(),
              "status": "PREPARED_NOT_DEPLOYED", "candidate_dll": str(root / "build/hidapi.dll"),
              "candidate_sha256": sha256(root / "build/hidapi.dll"),
              "official_dll_unchanged_sha256": sha256(official), "changed_source_files": changed,
              "exact_production_function_bodies_verified": True, "tests": results,
              "thread_error_tests": thread_results, "dll_thread_error_tests": dll_results, "test_exit_codes": exits,
              "export_name_ordinal_pairs_equal": True, "exports_count": 28,
              "dependencies": dependencies, "crt": "MSVC /MT static", "deployment_or_hardware_test": False,
              "build_inputs": json.loads((root / "build-inputs.json").read_text(encoding="utf-8-sig")),
              "repository_inputs": source_files(inputs), "artifacts": {}}
    for p in sorted(root.rglob("*")):
        if p.is_file() and p.name != "preparation-receipt.json" and "temp" not in p.relative_to(root).parts:
            record["artifacts"][p.relative_to(root).as_posix()] = {"bytes": p.stat().st_size, "sha256": sha256(p)}
    write_json(root / "preparation-receipt.json", record)
    print(json.dumps({k: v for k, v in record.items() if k not in ["artifacts", "repository_inputs", "build_inputs"]}, indent=2))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("action", choices=["prepare", "verify"])
    parser.add_argument("--output-root", required=True)
    parser.add_argument("--official-dll", required=True)
    parser.add_argument("--patch")
    parser.add_argument("--dumpbin")
    args = parser.parse_args()
    require(args.patch if args.action == "prepare" else args.dumpbin,
            "prepare requires --patch; verify requires --dumpbin")
    (prepare if args.action == "prepare" else verify)(args)


if __name__ == "__main__":
    main()