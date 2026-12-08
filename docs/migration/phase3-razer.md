# Phase 3 - Wave 3 task 2: Razer

Completed 2026-12-04. The maintainer accepted Logitech and authorized only this nine-module cluster in attachment 77a4add0-b59e-4d40-855f-28e79d6a03a9. Stop before WLmouse; Wave 2 remains unstarted. No publication or Desktop/installed-app replacement.

## Implementation and boundaries

RazerProvider owns three distinct helpers: BlacksharkProtocol (PA2023), Blackshark2020Protocol (FF feature dialect), and BlacksharkV3Protocol (persistent input/push session). BarracudaProvider, BarracudaXProvider, BlackSharkMtkProvider, BlackSharkV3XProvider and KrakenV4Provider remain concrete independent providers. No protocol is inferred from a similar name. All 89 generic PID/name/TID entries independently match the Python table.

Registry follows providers/__init__.py: barracuda, barracuda_x, razer, bluetooth, xinput, logitech, logitech_g435_rtk, logitech_centurion, playstation, 8bitdo, nintendo, kraken_v4, blackshark_mtk, phone_link, blackshark_v3x. Only six new concrete Razer providers are admitted. Construction does no hardware/file I/O. All share the existing HidEnumerationCache; authoritative cfgmgr32 absence of VID 1532 produces no HIDAPI enumeration/open calls across the entire cluster.

The generic protocol sends a 90-byte payload plus report ID 0; PA, 2020, V3, MTK and V3X retain their own framing and collection gates. Generic foreign-buffer handling, bounded source resends, proven-collection caching, serial regrouping, keyboard interface priority, cable/offline dedup and source charging semantics are retained. Unsourced 0550, Barracuda cable 0536, V3X 057c/057d and other protocol-specific exclusions remain enforced. V3/V3 Pro 057a/0577 are distinct from V3X; V3 reads buffered pushes and queries only at the source's connect/link-up/300-second refresh points. Unplug, read failure, cancellation and explicit disposal close retained V3 handles. Frozen host lifecycle was not changed; normal application exit closes remaining native handles through the OS as Python does.

Session cleanup uses only sourced remote-off/local commands. Cancellation does not cancel cleanup. The maintainer explicitly required cleanup on errors as well: after a throwing remote-on may have reached a PA receiver, one best-effort remote-off runs before close/reopen. This narrowly extends Python's unprotected exception paths. Explicit negative refusal alone does not arm restoration; an earlier ambiguous state survives later negative writes. Off-attempt marking prevents a second off retry after cancellation. Normal recorded I/O stays identical. No extra battery query, guessed command, recovery procedure or recurring retry was added. Unconfirmed restoration is diagnosed; software cannot guarantee a device accepted it.

Barracuda X preserves its process-global rolling sequence, app-mode handshake, local restoration, source sample/trend and curve behavior. Optional enumeration report lengths live only in BarracudaXCandidate; production HIDAPI supplies no such fields and uses the same first-vendor fallback as Python. No transport expansion or additional opens were introduced.

Compatibility TODO(v2-behavior): MTK/Kraken retain Python's IndexError for structurally matching checksum payloads shorter than the indexed checksum byte. Explicit tests preserve this quirk instead of silently hardening a parity port. Parent 2020 ChargingKnown/default behavior also stays unchanged when its approximate text reports unknown charging. A future behavior correction must be separately authorized and tested.

## Final validation

| Check | Result |
| --- | --- |
| dotnet build HaloBattery.sln --configuration Release | 0 errors / 0 warnings |
| dotnet test HaloBattery.sln --no-build --configuration Release | **868 passed / 0 failed / 0 skipped** |
| Baseline preservation | all 715 cases retained, 153 new |
| Python build/settings | 20 + 7 passed / 0 failed |
| Final NativeAOT publish | 0 errors / 0 warnings; no IL2xxx/IL3xxx |
| Core/Tray direct and transitive Release/AOT packages | no WindowsAppSDK/UseWinUI |
| Protected/frozen/Python source SHA-256 | 311/366/167 unchanged |
| Existing source/resource baseline | 459 unchanged, except registry excluded by design |
| Native payload and loaded probe modules | no CoreCLR/clrjit |
| Exact headless probe | exit0, valid JSON, no XAML module/app window |

The 715 baseline cases are compared as a discovery-name multiset, preserving multiplicity where theory display names are truncated. No tests/assertions were removed, skipped or relaxed. Dedicated runtime tests cover foreign frames, gates, states/caches, V3 lifecycle, errors/cancellation and exactly-once cleanup. Unit tests use fake I/O and clocks, without network/hardware. Independent source/adapter review found and fixed ambiguous remote-state cleanup and cancellation edge cases before final validation.

| Module | Individual | Complete-fixture group | Unique total |
| --- | ---: | ---: | ---: |
| razer | 698 | 46 | 744 |
| blackshark | 27 | 12 | 39 |
| blackshark2020 | 1551 | 0 | 1551 |
| blackshark_v3 | 261 | 0 | 261 |
| barracuda | 34 | 8 | 42 |
| barracuda_x | 95 | 25 | 120 |
| blackshark_mtk | 48 | 2 | 50 |
| blackshark_v3x | 157 | 3 | 160 |
| kraken_v4 | 72 | 2 | 74 |
| Razer added | 2943 | 98 | **3041** |
| Previous waves | 13377 | 192 | 13569 |
| All migrated | 16320 | 290 | **16610 /28659** |

Both forward and reverse corpus orders pass; 12049 later-wave observations remain pending, not skipped tests. Every group rebuilds its complete named Python scenario and consumes/compares observed I/O before returning covered records. Expected output only appears in final assertions.

The three-poll 2020 offline/reconnect fixture requires explicit capture provenance: all three source outcomes are asserted, but only ordinal 1 has a captured poll oracle. tests/golden/index.json rejected_calls records the later poll boundary as a real-clock dependency: failure/recovery logging invoked the Python logging clock. No actual result was selected by consulting Expected, and uncaptured outcomes are not counted as golden records. Other source stub/sequence groups likewise reconstruct their original named fixtures explicitly.

## Exact NativeAOT and live result

Final executable SHA-256:

`99126F61A0CCCBFC34156253519BEEDA76781567DA8ACA208C383556104D9721`

An initial publish began before the last V3 empty-read cancellation check. Its log and reason for repeating publication are preserved; the exact candidate above was republished after the change, then used for the live probe. No hardware run on the earlier candidate is claimed.

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-razer\publish-razer\HaloBattery.exe' --probe --json --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-razer\probe-profile' --timeout 60
```

Actual result: exit 0 in 1.24 seconds, valid JSON, 22 HID interfaces, 1 accepted battery device, 0 errors. Flow100@Lofree: 65%, online, not charging, charging known. Receiver 1532:0555 exposes two collections, including interface 3 ff00:0001. The PA collection opened but battery command 21 received no reply on its three source-specified attempts. **No BlackShark battery status was accepted.** No inference is made that the headset was powered off; its actual powered state was not independently established. Receiver 046D:C547 was also enumerated, but no G502 X Plus battery status was accepted. This is actual enumeration/protocol execution, not a successful hardware battery validation for those devices.

No Microsoft.UI.Xaml/WinUI module or app window initialized, and no CoreCLR/clrjit loaded. The native theme/IME helper windows and host bootstrap DLL are not XAML initialization. The pre-existing diagnostic version marker 2.0.0-wave1 remains unchanged under the frozen Wave 1 rule; identify the candidate by exact path/SHA above.

Optional normal manual launch:

```powershell
& 'D:\Ai\Codex\2026-12-04\halobattery-razer\publish-razer\HaloBattery.exe' --profile-dir 'D:\Ai\Codex\2026-12-04\halobattery-razer\manual-profile'
```

The probe is closed; no new normal tray is left running. No mouse/keyboard/foreground automation, installed preview replacement, visual acceptance claim or new idle-RAM benchmark was needed. Existing accepted Demo/Desktop/installed copy remain untouched.

## Evidence and stop

Evidence root: `D:/Ai/Codex/2026-12-04/halobattery-razer/`.

- build-release.log, tests-release.log, test-results/razer-final.trx.
- publish-native.log, publish-before-v3-empty-cancel.log, republish-reason.json.
- python-build.log, python-native.log, baseline-preservation.json, golden-coverage.json.
- frozen-scope.json, dependency-boundaries.json, final-source-manifest.json.
- native-probe.json contains the complete actual JSON; native-probe-receipt.json records modules/path/hash/exit.
- main-receipt.json, barracuda-receipt.json, mtk-v3x-kraken-receipt.json contain scoped results and SHA.
- final-receipt.json, RESULT.md and ACTIVE-HANDOFF.md hold the final state and exact stop.
- Repro scripts: build-and-test.ps1, publish-candidate.ps1, run-native-probe.ps1, verify-results.py.

Stop before WLmouse. No Wave 2 work, Python change, push or release.
