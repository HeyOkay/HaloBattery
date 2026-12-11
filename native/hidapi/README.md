# Windows HIDAPI overlapped-I/O lifetime fix

This directory contains a minimal patch and hardware-free native regression tests for the pinned official x64 HIDAPI 0.15.0 dependency. The reviewed x64 runtime dependency is stored at `bin/win-x64/hidapi.dll` with provenance in `pinned-artifact.json`; it is not a local tool installation or an unreviewed build output. The rebuild script prepares an isolated candidate only; it never replaces the pinned DLL, publishes, installs or runs HaloBattery, or sends a device command. Live verification is a separate required step.

## Build and verify

Use existing Python 3, x64 MSVC and Windows SDK files. This workflow does not install prerequisites. Choose a new empty absolute output directory on a local drive (any drive letter; the examples use D:). All downloaded/unpacked source, temporary files, tests, logs, DLLs and symbols go there. Reparse-point output parents, UNC paths, drive roots and nonempty output directories are rejected; old evidence is never deleted. Tool/SDK input paths are read-only and the process environment is restored afterward.

```powershell
pwsh -File native/hidapi/build-and-test.ps1 `
  -OutputRoot 'D:\Ai\HaloBattery\hidapi-lifetime-candidate' `
  -MsvcRoot 'D:\Dev\MSVC\VC\Tools\MSVC\14.44.35207' `
  -SdkIncludeRoot 'C:\Program Files (x86)\Windows Kits\10\Include\10.0.26100.0' `
  -SdkLibRoot 'D:\Dev\WindowsSDK\Lib\10.0.26100.0' `
  -OfficialDll 'D:\Dev\hidapi-0.15.0\hidapi.dll' `
  -SourceArchive 'D:\Dev\sources\hidapi-0.15.0-source.zip'
```

Replace the tool paths with actual existing paths. `MsvcRoot` contains `bin/Hostx64/x64`, `include` and `lib/x64`; `SdkIncludeRoot` contains `ucrt/shared/um/winrt`; `SdkLibRoot` contains `um/x64` and `ucrt/x64`. `-PythonExecutable` optionally selects an existing Python executable. `-SourceArchive` is optional: without it, the script downloads only the exact pinned source archive from GitHub into the output directory. An offline archive must be the same ZIP, not the Windows binary package.

Pinned inputs:

| Input | SHA-256 |
| --- | --- |
| [Official source archive](https://github.com/libusb/hidapi/archive/refs/tags/hidapi-0.15.0.zip) | `dea0c29849e7cac86a4561bf36ba0d97a755a16dc99b9e75714f4af7ea2af2f1` |
| Official Windows x64 `hidapi.dll` | `d4c05ba2138cb5259a7f796464b5eaa63b9f8f67bb5cb003f96989244ee01583` |
| Original `windows/hid.c` | `d7f2e2302d49550aba46decd90e4f0bd21a358c21fce9a9508e0ea02025c8877` |
| Patched `windows/hid.c` | `ff408ebb6a816a2180bddf801e719dc24ea4ac0b9267c2b0e8ca1d5bf4b3bbd9` |

The archive is SHA-verified before extraction. `prepare_and_verify.py` rejects archive path traversal/symlinks, applies the patch with exact hunk context and validates the reviewed resulting source hash. It extracts the actual production struct and functions into generated test includes. No parallel test copy of those functions is maintained here.

Success writes `preparation-receipt.json`: source provenance, repository input hashes, compiler/SDK inputs, test/control exits, artifact hashes, export ABI and dependency results. Build timestamps/PDB identities can change the binary hash on rebuild; identify the exact candidate by its receipt. Recheck existing artifacts without rebuilding:

```powershell
python native/hidapi/prepare_and_verify.py verify `
  --output-root 'D:\Ai\HaloBattery\hidapi-lifetime-candidate' `
  --official-dll 'D:\Dev\hidapi-0.15.0\hidapi.dll' `
  --dumpbin 'D:\Dev\MSVC\VC\Tools\MSVC\14.44.35207\bin\Hostx64\x64\dumpbin.exe'
```

The DLL is optimized `/O2 /MT /Zi /W3 /WX /DHIDAPI_THREAD_ERROR_DLLMAIN` with matching native PDBs. Static CRT retains the official KERNEL32-only imported-DLL footprint; all 28 export names and ordinals are checked against the pinned official DLL, both images must be x64, and the original DLL must still have its pinned hash. The existing public HIDAPI signatures and opaque-handle ABI are unchanged; `DllMain` is the CRT-called entry point, not an export. No new managed dependency is required.

## Default application build binding

Normal C# builds and NativeAOT publishes use `native/hidapi/bin/win-x64/hidapi.dll` automatically. The source, copied build output and publish output are SHA-256 checked by repository MSBuild targets. The required artifact hash is `6D537BC7BFE05AA947177A036309D9C00FA6AB57C28284F9C539F27982B4D627` (535552 bytes). A missing or mismatched file fails the build; the official unpatched DLL is never substituted. `HALOBATTERY_HIDAPI_PATH` remains an explicit path override, but its contents must have that same reviewed hash. No temporary D:/Ai path or global D:/Dev copy is needed.

`scripts/prepare_migration_hidapi.ps1 -DestinationDirectory <absolute-directory>` stages this exact verified artifact and its BSD license offline. It performs no download, application installation or global dependency replacement. Output copying is unconditional to prevent a newer stale destination from winning PreserveNewest.

The artifact is pinned for reproducible packaging. Rebuilding the reviewed source is NOT claimed to reproduce identical bytes: the recipe includes COFF timestamps, PDB identities and the historical absolute debug path. A replacement rebuild requires its own native tests, provenance receipt and reviewed hash update. `pinned-artifact.json` identifies the upstream commit, source archive, patch/source hashes, x64 ABI and license. Never silently update the pin or accept an arbitrary override hash.

## Ownership change and limits

`hid_write` records pending writes. On timeout/error it requests cancellation with `CancelIoEx`, then waits for actual completion using `GetOverlappedResult(TRUE)` before returning or reusing its `OVERLAPPED`. This keeps the caller's directly supplied buffer valid throughout kernel use. The previous timeout return remains `-1`, even when completion wins the cancellation race; timeout diagnostics now explicitly record `ERROR_TIMEOUT`. Successful partial writes retain their byte count. The write event is reset before each new write.

`hid_close` uses cross-thread `CancelIoEx` and drains recorded pending reads/writes before closing events/handle or freeing the buffers/device allocation. Read timeouts retain their existing nonblocking behavior and native-owned pending buffer. Feature-report paths are unchanged: GetFeatureReport already drains its local OVERLAPPED and SendFeatureReport is synchronous.

Cancellation request is not completion. With the valid owned handle/event retained, `GetOverlappedResult(TRUE)` waits for terminal success or a terminal failure such as operation-aborted/device removal. Only after that wait returns is pending ownership released. Cancellation errors, including completion racing with `ERROR_NOT_FOUND`, do not permit early free.

A broken driver that never completes can block this native call indefinitely. The one-second write deadline requests cancellation; it cannot safely promise a hard one-second return with a caller-owned buffer. The patch assumes the existing C# transport gate/SafeHandle serialization: native close and use of the same handle must not occur concurrently. PollingCoordinator retains each slot's operation until actual completion, and provider gates prevent replacement worker growth. Independent providers can continue. If an abandoned handle reaches SafeHandle finalizer fallback instead of explicit disposal, such a driver can block the finalizer thread too. This remains a limitation; freeing memory still owned by pending I/O is not a safe fallback.

## Per-thread global error and serialized initialisation

Upstream keeps the device-less error (`hid_error(NULL)`) in one process-wide `static wchar_t *last_global_error_str`. `hid_init` (run on entry by every `hid_enumerate`/`hid_open_path`) frees it and sets it to NULL, and failures free it and `_wcsdup`/`calloc` a new string. Two threads enumerating or opening at once can therefore free the same string twice or read text another thread just freed: rare heap corruption. The patch makes the pointer thread-local (`__declspec(thread)` under MSVC, `_Thread_local`/`thread_local` elsewhere), so each thread only ever frees and reads its own string and `hid_error(NULL)` returns the calling thread's last device-less error. Callers must read it on the same thread, before their next hidapi call on that thread; HaloBattery's `OpenPath` paths do so synchronously.

A thread's string is freed when that thread exits: when built with `/DHIDAPI_THREAD_ERROR_DLLMAIN` (this recipe) or CMake's `hidapi_winapi_EXPORTS`, `DllMain` releases it on `DLL_THREAD_DETACH`, and on `DLL_PROCESS_DETACH` from `FreeLibrary`. On process termination (`lpReserved != NULL`) nothing is freed, because other threads have already been stopped and may hold the heap lock. Static-library builds get no `DllMain`, so they cannot collide with an application's own entry point; an application thread that exits there keeps at most one small string. The static CRT (`/MT`) calls the user `DllMain` from `_DllMainCRTStartup` and still has its heap available during both detach notifications.

`hid_init`'s first-use `lookup_functions()` (LoadLibrary of hid.dll/cfgmgr32.dll and pointer resolution) and `hid_exit` were also unsynchronized; two first callers could load the libraries twice or one could use pointers another was still writing. An `SRWLOCK` now serializes the check/resolve and `hid_exit`. This was chosen over an eager managed `hid_init` call because it protects every caller of the DLL (not just one managed entry point), keeps `hid_exit`/re-initialisation semantics (an `INIT_ONCE` cannot be reset), and costs one uncontended lock per enumerate/open. `AcquireSRWLockExclusive`/`ReleaseSRWLockExclusive` are KERNEL32 imports, so the import footprint is unchanged. `hid_exit` while another thread is still using hidapi remains unsupported, as upstream documents.

## Regression coverage

`lifetime_tests.c` compiles the extracted production bodies against deterministic fake Win32 functions. It opens no HID devices and performs no network/device I/O. Sixteen cases cover immediate success/failure, delayed and partial success, timeout-to-success/abort, wait failure, cancellation/completion race, failed cancellation, unplug, real cross-thread pending read/write/both close, null close, blocked completion before timed-out write return, and subsequent safe OVERLAPPED reuse. Manual-reset barriers keep completion pending after the cancellation request, proving no early free, close or write return.

Two separately compiled untouched-upstream controls must fail the intended ownership assertion with exit 1: a write still pending when `hid_write` returns, and a read still pending at the first `CloseHandle` on another real thread. Compile failures do not count as passing controls. The original fixture appends an unused private flag solely so the same harness can compile; the original function bodies stay exact. `/wd4505` is limited to unused fake functions in the negative-control compile variants; normal tests use `/W4 /WX`.

`thread_error_tests.c` compiles the extracted production global-error state, `register_*_error*`, `hid_init`, `hid_exit`, `hid_error` and `DllMain` bodies (library loading faked) with the debug CRT (`/MTd`, `_CRTDBG_CHECK_ALWAYS_DF`, which validates the whole heap on every allocation and free). Five cases: eight threads write in turn and then read concurrently, each seeing its own text; eight threads hammer string/WinAPI error registration, `hid_init` resets and `hid_error(NULL)` at once; eight concurrent first `hid_init` calls resolve the libraries exactly once; a failed initialisation reports only on the failing thread; and the thread-exit hook frees exactly the exiting thread's string (not on attach or process termination, and on `FreeLibrary` detach). A final CRT leak check proves every thread's string was released. The same harness compiled against the untouched upstream bodies must fail the own-text assertion with exit 1.

`dll_thread_error_tests.c` loads the built candidate DLL by explicit path. Sixteen threads repeatedly call `hid_open_path` on nonexistent paths below the output `temp` directory (file-not-found vs path-not-found), `hid_init` and `hid_error(NULL)`, asserting each thread always reads its own error code; then 512 threads each exit holding an error string, and process-heap growth must stay within noise of threads that set no error. A control DLL built from the same source without `/DHIDAPI_THREAD_ERROR_DLLMAIN` must fail that leak check with exit 1 (it leaks about 72 KB); it lives under `build/control` and is never deployed. These DLL tests open no HID device; no hardware test is claimed. Page heap/Application Verifier is not used by the recipe (it needs administrator rights and Debugging Tools); the debug-CRT heap and the process-heap `HeapValidate` calls are the heap checks.

## Sources and license

- [HIDAPI 0.15.0 Windows implementation](https://github.com/libusb/hidapi/blob/hidapi-0.15.0/windows/hid.c): write, read timeout, feature reports and close.
- [Upstream cross-thread-close issue #133](https://github.com/libusb/hidapi/issues/133).
- Microsoft [CancelIo](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-cancelio), [CancelIoEx](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-cancelioex), [GetOverlappedResult](https://learn.microsoft.com/en-us/windows/win32/api/ioapiset/nf-ioapiset-getoverlappedresult), [WriteFile buffer lifetime](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-writefile).

Upstream permits choosing its BSD-style license, GPLv3 or original license. The BSD notice is retained in `LICENSE-bsd.txt`, all original source notices/license alternatives remain in the unpacked source, and the BSD notice is copied beside the prepared DLL. Any later binary distribution must preserve the BSD notice/disclaimer. The local patch/tooling/test files in this directory are provided under that BSD-style license as well.