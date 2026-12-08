# Phase 3 - Wave 3 Megabatch 4 of 4 / Phase 3 complete

Authority: maintainer attachment `dd8d264a-f8dd-4b44-978e-0ac5c75d7915/Pasted text.txt`. Only the seven named remaining modules were ported, in gated Stage 4A then Stage 4B. **STOP before Phase 4.** This is local implementation and verification, not publication or a new GUI rollout.

## Final result

- Migration matrix: **115/115 modules**. Golden corpus: **28659/28659 (100.00%), zero pending**, independently replayed forward and reverse. All previous 27089 observations retained; new 1570 counted once. Full corpus =26500 standalone +2159 grouped observations.
- Stage 4A: `dotnet build HaloBattery.sln --configuration Release`, 0 errors/0 warnings, 31.40s. `dotnet test HaloBattery.sln --no-build --configuration Release`, **3635 passed/0 failed/0 skipped**, 2m22s; all 3466 baseline cases retained. +167 unit cases +2 cumulative golden-order cases. 28336/28659 golden, 323 pending at this gate. Stage 4B began ONLY after this gate PASS.
- Stage 4B/final Release: same commands, 0 errors/0 warnings, 11.99s; **3791 passed/0 failed/0 skipped**, 1m23s. All 3466 original and all 3635 prior-stage test-name/outcome multiset entries retained. +154 units +2 cumulative golden-order cases. Total additions =321 units +4 golden-order cases =325 tests. Existing serialized native-accounting.runsettings, no filters or skips.
- One final NativeAOT publish: exit0, **0 errors/0 warnings**, no IL2xxx/IL3xxx and no CoreCLR/clrjit payload. Mandatory patched HALOBATTERY_HIDAPI_PATH used. Exact candidate ran once headlessly; no new GUI/demo installation or hardware soak was performed.

## Seven-module golden accounting

| Python module | New unique observations | Result |
| --- | ---: | --- |
| `endgame4k_protocol.py` | 459 | PASS, forward and reverse |
| `endgame_4k.py` | 36 | PASS, forward and reverse |
| `endgame_we.py` | 647 | PASS, forward and reverse |
| `finalmouse.py` | 105 | PASS, forward and reverse |
| `eweadn.py` | 28 | PASS, forward and reverse |
| `eweadn_ydx.py` | 116 | PASS, forward and reverse |
| `ajazz.py` | 179 | PASS, forward and reverse |
| **Total new** | **1570** | **PASS** |
| **Complete corpus** | **28659/28659** | **100.00%, zero pending** |

Stage4A =1230 standalone +17 grouped observations across9 source contexts. Stage4B =261 standalone (including54 nested Ajazz candidate ranks) +62 poll observations across42 source contexts. Original source maps remain immutable: Stage4A `6d9bd21f70a8685c4a53546a19a0290249e03c7c498fec275451a375a6e3b4c4`; Stage4B `fb75b7d709dc0c42f1b9416473b0c03a4c8fd36062aabe8bbea8c3acafe8a826`. Source inputs construct fixtures; Expected/transcripts are comparison-only. Strict enumeration, wire order/cardinality, states and all source observations remain asserted. Python-wrapper failed-open closes are explicitly distinguished from acquired native handles. YDX's source-mocked read and Ajazz's source-patched allowlist have declared dependency/diagnostic projections, not invented wire or oracle-driven state.

## Protocol, state and policy review

- Independent AST audits: **31/31 Stage4A +51/51 Stage4B**, including every ordered model/VID/PID/allowlist/curve table. Full source-to-source and independent golden reviews completed. All7 new modules use their source protocols; none imports CompX, so no fictitious CompX state/instance was added. Frozen CompX remains unchanged.
- Endgame4kProtocol is a helper and is NEVER registered. Source A1 has no checksum or reliable successful-command/target correlation; none was invented. Exact explicit63/64-byte replies, 64-byte writes, shared6s Reader budget, 350ms first wait, busy3 rereads with200/400/600ms pacing, no resend. Protocol/status failures retain diagnostic command/reply-count/length/status; cancellation restores the pre-exchange snapshot.
- Endgame4K is registered but ordinary Poll/--probe ALWAYS remains release-held before enumeration/open, with no environment opt-in. Explicit acknowledged receiver/wired diagnostic path remains separate. Identity precedes one battery request; wired percentage/samples are omitted and inferred charging is unknown-quality; freshness stays unverified. Transport failures are sanitized and close failure refuses a successful-looking result.
- Endgame WE is **stateless**, does NOT use CompX, and queries **battery04 before link03**, including when battery is invalid. The old matrix text was wrong. FF02:2 sender pairs with the same receiver's FF01:0 input, opens reader first and closes sender first. Byte-ASCII receiver identity includes Python regex `$` behavior before one terminal LF; original raw sender path supplies SHA256 identity. Native enumeration contract is explicitly guarded against injected foreign VID. All acquired handles are attempted in finally even if an unexpected first-close failure escapes; this narrow cleanup extension follows the user's explicit all-handles requirement.
- Finalmouse only uses361D:0100;0102 cable is never queried. Source order is LINK36 -> STATUS38 -> voltage5 only if needed -> CHARGING37 only with a level. Exact voltage curve/half-up rounding, unknown link, raw negative write semantics and strict<300s retained cache are preserved, with cancel/error rollback.
- Eweadn only sends the sourced33-byte00/30 query to089D:062F FF01:0010. Wired088D:062E stays held. D1 pushes appear in prose but the executable parser accepts only30 info, so no D1 support was invented. ASLEEP_KEEP300 is unused in Python; indefinite retained level/name is preserved. Unknown/sleeping status is not a fabricated fresh0%.
- YDX uses04F3:026F IF1 page000A usage0, exactly2 unambiguous collection roles, GET_FEATURE05/32 only, drain limit32, one1.5s protocol deadline, fair remaining-response shares, byte-sorted256-group bound, cache pruning and rotating cursor. Deferred cached values remain stale, offline, charging-unknown, not paused and without input wake. Present-but-rejected metadata never falls back to descriptors or optional metadata. Only the known frozen HidApiNative implementation's absent caps uses the existing read-only native metadata reader; opaque/injected backends are never replaced. Legacy descriptor mode is explicit. Source zero receivers_left raises after the trigger and still closes both handles, rather than silently changing the source behavior.
- Ajazz preserves primary/wired/alternate state, accepted-path caching, info priority over announcements and wireless-announcement charging rules. **AJ1593151:402D is enabled by the actual source allowlist**; Kysona3151:5031 remains held in ordinary Poll/--probe, even after diagnostic state exists. Immutable allowlist; no environment or constructor policy opt-in. Explicit acknowledged diagnostic alternative polling mirrors source tests that patch the allowlist, validates only named sourced targets before I/O, and is never called by the normal host/probe. Series feature lengths33/65/67 and nested GET lengths retain source order/counts and accept nonnegative partial sends as source does. Diagnostic AJ159 uses exact native caps length and exact full write, separately from the normal series reader.
- Local raw signed-result sessions reuse the accepted frozen typed backend/HyperX pattern. No reflection, guessed native ABI, configuration writes, new recovery commands, package or common transport changes. Per-provider state rollback and post-I/O cancellation checks reject late publication; handles close in finally.

## Full registry and freeze audit

The full factory matches **ALL98 concrete classes/instances in providers/__init__.py, in exact order and with all exact Name values**. There are95 distinct source names; source duplicates remain separate instances. AdmittedNames also exactly matches the actual factory names. Six new concrete provider admissions only; helper unregistered. Source import/AST and C# registry audit: `registry-full-python-ast.json` and `stage-4b/registry-order-current.json`.

- SHA freeze PASS:366 shell files (including accepted tray identities),311 protected HICON/Settings/Iconify files,167 Python sources,6 native/hidapi files,24 Wave2 JSON definitions, Generic engine, all existing csproj, Bluetooth MTA ownership, CompX and keyboard activity gate/listener/hub, all prior provider logic and every tested Stage4A input.
- Of603 baseline production inputs ONLY ProviderRegistry changed; seven new files bring final production inputs to610. Four old test files contain ONLY explicit admission-array/count updates (98 final instances); exact reverse byte proofs saved for both stages. Old WLmouseRegistryTests is byte-identical. All2568 final tested inputs still match the successful build snapshot, except authorized documentation updates after testing.
- Core/Tray project files AND both Release/NativeAOT transitive package graphs contain no Microsoft.WindowsAppSDK or UseWinUI. No new NuGet dependency, C: installation or default D:/Dev HIDAPI edit.

## Actual final native probe

- Exit **0**, **1.90s**, PID13032; valid JSON,23 HID interfaces,0 errors,16 loaded-module snapshots, no top-level XAML window, no XAML/WinUI or CoreCLR/clrjit loaded modules.
- Actual accepted readings: WLmouse Beast X Max **57%**, Flow100@Lofree **91%**, Xbox One Game Controller **100%**, all online/not charging. Phone Link returns S24+ **73%**, Online=true/Charging=true; this is a companion-cache result and its measurement time remains unverified, not proof of a fresh direct phone query.
- All new target VIDs3367/361D/089D/088D/04F3/249A/248A/3151 are absent in this actual HID inventory. The seven new protocols are golden/unit verified, **not physically verified** on their devices. Do not reuse earlier hardware measurements. Existing Razer1532:0555 and Logitech046D:C547 receivers are enumerated, but this run returns no accepted headset/G502 battery reading; Razer PA records three no-reply attempts. Those frozen providers were not modified.
- User manually closed the Desktop copy before this probe. Agent killed/stopped no app, replaced no Desktop/installed file and ran no new GUI. Probe exited normally; no new candidate process remains running. No registry cleanup, Git push, PR update, release, version/UI/installer change or Phase4 work.

## Exact candidate and evidence

- HaloBattery.exe SHA256: `580971E7D7253D9C11E4714C734CB3858619882A87A13F256096FBBD7ACFB416`
- Mandatory source, copied AND actually loaded hidapi.dll SHA256: `73216E18F875EA9E7366E8B2DC70CC12D042FDD82830EAEB5789E7E18E667EB2`
- Actually loaded DLL: `D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch4\publish-final\hidapi.dll`
- NativeAOT executable: [HaloBattery.exe](D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4/publish-final/HaloBattery.exe)
- Raw actual output: [native-probe.json](D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4/native-probe.json)
- Exact process/module/hash receipt: [native-probe-receipt.json](D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4/native-probe-receipt.json)
- Evidence root: `D:/Ai/Codex/2026-12-05/halobattery-wave3-megabatch4`; staged logs/TRX and gate receipts, immutable source maps, AST/independent reviews, byte-exact correction proofs, successful tested-input snapshots, dependency-boundaries/native-publish receipts and final receipt.

Initial failed4B compilations and the first test run are preserved in attempt-1-compile, attempt-2-compile and attempt-3-test-fixture. Corrections were ONLY two explicit ulong key literals, one missing golden-fixture namespace import, and four new unit response-owner IDs(a->i). Exact reverse proofs and independent reviews confirm no assertion removal, oracle weakening, filter, skip or unrelated production change. First full4B run was3786passed/5failed/0skipped; final3791/0/0. Stage4A passed on its first build/run. Test logger's notice about replacing the current TRX does not discard earlier evidence; original failure TRX is archived separately.

## Manual commands

Run a headless snapshot only when another HaloBattery copy is not polling the same hardware:

```powershell
$env:HALOBATTERY_HIDAPI_PATH = 'D:\Ai\Codex\2026-12-04\halobattery-bluetooth-crash\hidapi-repo-repro2\build\hidapi.dll'
& 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch4\publish-final\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch4\manual-profile' --timeout 60
```

Optional isolated normal tray (not automatically launched or GUI-verified by this task):

```powershell
& 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch4\publish-final\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-05\halobattery-wave3-megabatch4\manual-profile'
```

**All requested Phase3 work is complete. Stop and await the maintainer before Phase4.**
