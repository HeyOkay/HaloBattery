# Real tray runtime corrections - 2026-12-04

## Scope and result

OBSERVED CRASH-LIVENESS PASS. PID 15200, 724.7s observed, 3 Settings shows / 2 closes, 3 successful event-driven trims, 43 Flyout shows. Ordinary real-provider process, no debugger, demo, run-for, report flag or verification window.

Only the isolated D: candidate was replaced/restarted. Desktop/installed copies, accepted UI design, material, animations, HICON renderer, SettingsWindow/Iconify and all provider protocols remain unchanged. No commit/push/release, Corsair or Wave2.

## Implemented and checked

- **C# ownership:** Bluetooth native factory/operation/result/Close/Release are confined to one initialized MTA worker; cancellation drains actual completion before releasing the guard. No projected async-operation RCW/Completed callback reaches a finalizer in this path.
- **Native HID ownership:** new `native/hidapi/` contains the exact HIDAPI 0.15.0 Windows patch, hardware-free tests, pinned-source builder/verifier and BSD notice. `hid_write` timeout/error and `hid_close` cancel with CancelIoEx and drain completion before returning/freeing buffers, events or OVERLAPPED. No device requests, report bytes, feature-report semantics or vendor code changed.
- **Tray identity:** shared UID0x4D10/noNIF_GUID, one hidden per-device owner, application branding on ADD and unchanged actual HICON on MODIFY. Successful removal releases images immediately, reserves/rebinds the same-key HWND, caps inactive reservations at64 and ignores inactive callbacks. One persisted preference identity cannot guarantee independent saved ordering after restart/DELETE+ADD; maintainer accepted this limitation.
- **Pictograms:** Python badge_for inference is restored only in presentation; BlackShark uses headset metadata, manual overrides win. Original provider Kind/golden output and renderer stay unchanged.
- **Checks:** Release and NativeAOT0errors/0warnings/noIL2xxx/IL3xxx; .NET983passed/0failed/0skipped, all906 WLmouse-baseline cases retained plus77new. Native16passed/0failed plus2 intended upstream ownership failures; 28 export-name/ordinal pairs and KERNEL32-only dependencies match, x64/MT. Golden16726/28659 both orders remains unchanged. Earlier Python27checks were not repeated because all167 Python source SHA remain unchanged.
- **Freeze:** all479 built C# production source hashes remain identical after native preparation, all311 protected and167Python unchanged;366 frozen entries have ONLY3 authorized metadata/identity exceptions: NativeTrayHost.cs, NativeTrayShell.cs, UnifiedTrayHost.cs. Core/Tray direct+Release/AOT graphs remain WindowsAppSDK/UseWinUI-free; no CoreCLR/clrjit loaded.
- **Local migration:**28 obsolete HaloBattery preference rows were backed up and removed individually earlier, without changing global UIOrderList/other applications. Do NOT repeat cleanup. Fresh read-only check now confirms exactly 1 current HaloBattery row. This is not startup cleanup code.
- **Exact live candidate:** EXE SHA256 `F0D38E8D3E257E6807CD779904FAC7B60EDDF79C15C9774D541D65967BFA7D4C`, patched DLL SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. DLL was built by the repository recipe into hidapi-repo-repro2 and deployed only to D:/.../publish-final. D:/Dev original and a task-local rollback remain unchanged. Future publishes MUST set HALOBATTERY_HIDAPI_PATH to the reviewed patched DLL via the existing project input; do not silently reuse the original dependency. No csproj/default-environment setting changed.
- **Fresh patched-DLL probe:** exit0, validJSON, no errors; Razer BlackShark V2 Pro (2023): 21%; WLmouse Beast X Max: 71%; Flow100@Lofree: 55%. Other hardware appeared later in normal polling, so these are only fresh probe readings, not a simultaneous five-device certification.
- **OBSERVED CRASH-LIVENESS PASS:** PID 15200, 724.7s observed, 3 Settings shows / 2 closes, 3 successful event-driven trims, 43 Flyout shows. Ordinary real-provider process, no debugger, demo, run-for, report flag or verification window. The user physically reconnected BlackShark after DLL deployment; advancing native charging frames and continued UI interaction were logged. No immediate charging-triggered exit. This observed interval is not proof of indefinite stability.
- **Residual evidence limits:** the original DLL also survived720.43s in the debugger baseline, so a before/after crash-rate improvement is NOT established. Two prior Bluetooth finalizer AVs and one different XAML tracker AV remain preserved. The HIDAPI defect is reproduced by deterministic negative controls; it is not proven to be the first corrupting write in those dumps. A synthetic Settings callback took48.55s before showing (the foreground request was denied), despite the process staying alive and later completing; the original12s startup check FAILED. Do not relabel it a startup/performance PASS or modify protected Settings without new authority.

## Exact failure evidence

| Candidate / PID | Actual result | Proven path |
| --- | --- | --- |
| Original WLmouse /40928 | native0xC0000005, about70s | Windows.Devices.Bluetooth.dll+0x6d87, AsyncOperation<BluetoothDevice*> destruction via WinRT.IObjectReference.Finalize |
| Projected cancellation fix /54304 | native0xC0000005, about379s | combase!CFreeMarshaler::Release+7, same native async-operation finalizer chain; prior310s observation was insufficient |
| Native-owned Bluetooth /40756 | native0xC0000005,35.2s | Microsoft.UI.Xaml.dll+0x92406a, ctl::WeakReferenceSourceNoThreadId::OnReferenceTrackerWalk during GC reference tracking |
| Same C#EXE, original HIDAPI /23892 |720.43s debugger baseline, no AV/fatal/dump |3Settings closes,5trims; explicit later owned test stop0xC0DE0001, not a crash/naturalExit0 |
| Same C#EXE, patched HIDAPI /15200 |724.7s observed pass |user real BlackShark reconnect; ordinary process/no debugger; original12s Settings startup test failed separately |

Matching Microsoft PDBs prove the first two destruction paths. The original corrupting write is not established by those minidumps. For the third crash, exact XAML symbols/types identify m_trackers at offset0x48 in WeakReferenceSourceNoThreadId: its value0x14 leads to a read at0x1c before traversal. Missing heap pages prevent identifying the original damaged object/type or attributing it to HIDAPI. Do not claim a proven OS/CsWinRT bug or a proven link between the new native fix and all three failures.

## Why the native patch is required

Official HIDAPI0.15.0 leaves an overlapped read pending after a normal read timeout. Its old hid_close used CancelIo (only the issuing thread), then freed native buffers/events/device memory immediately. A C# poll can resume and dispose on a different worker. Separately, a timed-out hid_write could return while Windows still held a directly pinned caller buffer. A managed call gate does not solve native I/O that remains pending after a call has returned.

The local patch adds a private write-pending flag, resets its event on reuse, and performs cross-thread CancelIoEx plus actual GetOverlappedResult(TRUE) completion draining before caller buffers unpin or device memory frees. Timeout return remains-1 even if completion wins the cancellation race; ERROR_TIMEOUT is recorded. Feature paths are untouched. All28 public exports/ordinals and the KERNEL32-only dependency footprint match. The static CRT's allocations stay within the DLL.

A broken driver that never completes cancellation can block this drain, and SafeHandle finalizer fallback can consequently block finalizers. This patch cannot safely promise a hard deadline by freeing active kernel-owned memory. Existing transport/provider gates retain the actual operation and prevent unbounded replacement workers; independent providers can continue. Unsynchronized concurrent native close/use remains unsupported.

The repo recipe uses an SHA-pinned official source archive, applies an exact reviewed patch and compares all unchanged source hashes. Sixteen fake-Win32 tests compile the extracted production bodies. Two untouched-upstream controls reproduce pending-write-at-return and pending-read-at-first-close on another real thread. Compilation is checked separately, so a build error cannot count as a successful negative control. No guessed device command or native layout extraction from C# was introduced.

## Live controls and limits

- Demo: more than5min/three Settings closes/normal trims, no crash; no history is expected in demo. Later forced stop was not a clean-exit test.
- Bluetooth-only: about130s, normal Exit0; one scripted complete cycle and manual interaction. A later close raced the user already closing the window and was safely refused.
- Razer-only:125.1s,three Settings closes/four trims; actual user charging transition at05:29 passed; timed normalExit0.
- All except XInput:230.7s/three closes; controller-only125.2s/three closes, both timed normalExit0. These run-for controls enable a1s UI maintenance tick, unlike the failing ordinary run; they cannot establish WGI as the cause.
- Bluetooth+XInput: ordinary/no run-for200.7s/three scripted closes then about10min alive, followed by an explicit owned forced test stop. No supported evidence justified changing WGI apartment scheduling.
- Current final candidate: PID 15200, 724.7s observed, 3 Settings shows / 2 closes, 3 successful event-driven trims, 43 Flyout shows. Ordinary real-provider process, no debugger, demo, run-for, report flag or verification window. User manual card/menu interaction occurred too; the observer does not capture the pointer or keyboard. The resumed observer is passive.
- Synthetic callback startup: first Settings completed about0.68s; second took48.55s and exceeded the driver12s limit. No process exit or Event1000 accompanied it. Foreground activation was denied and its startup awaits composition rendering; this is a possible contributor, not a proven causal diagnosis. The slow result remains an explicit failed startup check, not a claimed successful latency benchmark.

## Build and verification

- dotnet build HaloBattery.sln --configuration Release:0errors/0warnings (build-release.log).
- dotnet test HaloBattery.sln --no-build --configuration Release:983passed/0failed/0skipped (tests-release.log). All906 baseline cases retained;77new cases:26Bluetooth ownership/guard,42presentation and9identity. Intermediate12helper tests were replaced with22 actual native-ownership tests; no baseline case was removed.
- NativeAOT:0errors/0warnings/noIL2xxx/IL3xxx (publish-native.log). Core/Tray direct and Release/AOT graphs contain no WindowsAppSDK/UseWinUI. No CoreCLR/clrjit payload or loaded module.
- Repo native recipe:16passed/0failed and2expected negative controls, x64,28exports/ordinals, matching dependencies, MSVC/MT/O2/Zi/W3/WX. Final DLL SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. No C: installation; existing C:SDK headers were read-only, all outputs on D:.
- Existing C# build/test results remain applicable after native preparation: all479 production source hashes are unchanged (hidapi-final-scope.json). Python's earlier27checks are prior evidence, not a newly repeated run; all167PythonSHA unchanged. Golden16726/28659bothorders unchanged.

## Exact runnable candidate and future builds

EXE SHA256 `F0D38E8D3E257E6807CD779904FAC7B60EDDF79C15C9774D541D65967BFA7D4C`. DLL SHA256 `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`. The DLL hash is necessary: the executable alone is the same as the earlier failed native-owned Bluetooth candidate.

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-wlmouse\manual-profile' --verbose
```

For future publishing, first build native/hidapi using its README and set the existing HALOBATTERY_HIDAPI_PATH input to the resulting reviewed DLL. No pinned D:/Dev dependency or persistent environment setting was changed. Do not silently publish against the original0.15DLL. Source patch/build recipe are in native/hidapi; generated binaries, source archive, symbols and receipts remain on D: only. Keep the existing BSD notice in binary distributions.

## Evidence index

D:/Ai/Codex/2026-12-04/halobattery-bluetooth-crash/:

- native-probe* and hidapi-final-probe-verified.json/hidapi-final-probe-receipt.json: fresh pre/post native dependency probes (actual readings differ; do not conflate).
- hidapi-repo-repro2/preparation-receipt.json: exact native inputs,16tests,2negative controls, exports/dependencies and all artifact SHA.
- hidapi-deployment.json + hidapi-original-0.15.0.dll: isolated deployment and exact rollback.
- hidapi-live-continuation.json + live-hidapi-final.stdout.log/stderr.log: current ordinary process, physical charge, UI and stability. live-hidapi-final.json is the initial driver snapshot that stopped on the12s startup failure; it is not a completed720sPASS.
- full-crash/baseline-final-receipt.json and owned-baseline-stop-reconstructed.json: completed original-DLL control and confirmed explicit stop. Diagnostic launcher failures from invalid report-only arguments are separate from runtime/device failures.
- raw-crash/, new-crash/ and originaldump evidence: all three actual native crashes, matching symbols and exact failed executables/PDBs retained.
- hidapi-final-scope.json, final-audit.json: source/freeze/dependency boundaries.
- tray-one-row-final.json; earlier exact typed backup/deletion receipts: one current registry row,28old rows removed earlier, no global order edits.

No repeated tray-history cleanup, installed/Desktop replacement or publication is authorized by this corrective task.
