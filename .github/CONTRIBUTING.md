# Contributing to Halo Battery

Thank you for helping. This page tells you how to:

1. [Report a device that is not detected or shows a wrong level](#1-report-a-device)
2. [Record a USB capture when the protocol is not known](#2-record-a-usb-capture)
3. [Open a pull request](#3-pull-requests)
4. [Understand the branches and releases](#4-branches-and-releases)
5. [See who the maintainers are](#5-maintainers)
6. [Support development with a donation](#6-donations)

## 1. Report a device

Before you report, do these steps:

1. Close the maker's software (Synapse, G HUB, the web driver and similar). It can hold the receiver.
2. Wake the device: move the mouse, press a key, or turn the headset on.
3. Right-click a Halo Battery icon and select **Diagnostics**. The "No devices found" icon has this item too. For a developer build, run the published `HaloBattery.exe --probe --json` from its complete output directory and include the result.

   <picture>
     <source media="(prefers-color-scheme: dark)" srcset="../docs/contributing/diagnostics-menu-dark.png">
     <img src="../docs/contributing/diagnostics-menu-light.png" alt="The tray menu of a device, with the Diagnostics item marked" width="216">
   </picture>

4. The report opens in your text editor (usually Notepad). It is a text file, `diagnostics.txt`, in `%APPDATA%\HaloBattery`. It starts like this:

   ```
   === Poll result ===
   G502 LIGHTSPEED Wireless Gaming Mouse: 71%   [logitech:xxxxxxxx]

   === Protocol details ===
   [Logitech] pid=c539 'USB Receiver'
     idx=1 'G502 LIGHTSPEED Wireless Gaming Mouse' unit=xxxxxxxx feature 1001: 0f 57 00 00 -> 71%

   === All HID devices ===
   VID=046d PID=c539 if=2 usage=ff00:0001 'Logitech' 'USB Receiver'
   ```

   The **All HID devices** part is the most important for a device that is not supported: it shows the ids (`VID`, `PID`) and the collections (`usage`) of your device.

Then [open an issue](https://github.com/HeyOkay/HaloBattery/issues/new?template=device.yml) and:

- Write the device name, and how it is connected (receiver, cable or Bluetooth).
- Drag `diagnostics.txt` into the comment box (type `%APPDATA%\HaloBattery` in the address bar of File Explorer to find it). Do not paste only a part of it.
- If the maker's app shows a battery level, write that level and the level that Halo Battery shows.

The report contains Bluetooth MAC addresses and device serial numbers. You can replace them with `xx` before you post.

## 2. Record a USB capture

Halo Battery reads a battery only with a known protocol. The protocol comes from the maker's documentation, from an open-source project (for example OpenRazer, Solaar, HeadsetControl, rivalcfg or SDL), or from a capture of the maker's own app. Halo Battery does not send guessed commands to a device, because a wrong command can change the device's settings.

If you know an open-source project that reads your device's battery, put the link in your issue. That is the fastest way.

If there is no such project, and the maker's app (or web driver) shows the battery, a capture of that app gives the exact request and reply. USBPcap's [illustrated guide](https://desowin.org/usbpcap/tour.html#use-usbpcap-as-wireshark-extcap) has screenshots of each Wireshark window in these steps, and the [Wireshark USB page](https://wiki.wireshark.org/CaptureSetup/USB) has more detail.

1. Install [Wireshark](https://www.wireshark.org/download.html). In the installer, select **USBPcap**. Restart the computer.
2. **Close the maker's app completely** (also from the tray).
3. Start Wireshark and start a capture on the **USBPcap** interface that has your receiver or cable. If you are not sure which one, try each until moving the mouse makes packets appear.
4. **Start the maker's app** and wait until it shows the battery level. If it has a battery or device page, open it.
5. Wait approximately 10 seconds, then stop the capture.
6. Select **File > Save As** and save as `.pcapng`. Upload the file (for example with WeTransfer or Google Drive) and put the link in your issue.

If the capture has no packets from the maker's app, change one setting in the app (for example the DPI) during the capture and then change it back. That shows whether the capture sees the app at all.

Bluetooth devices: Halo Battery shows the level that Windows itself reports. If **Settings > Bluetooth & devices** shows no battery for your device, Halo Battery cannot show one either.

## 3. Pull requests

AI coding agents: read [AGENTS.md](../AGENTS.md) first.

- **Target `pre-release`**, never `main`. Fork, then branch from the latest `pre-release`.
- Branch names: `feat/`, `fix/`, `device/`, `docs/` or `test/` plus a short name, for example `device/razer-viper-v3`.
- One change per pull request. Keep the diff minimal; do not reformat unrelated code.
- Put a new device in its existing protocol family under `src/HaloBattery.Core/Providers/`. Use `Providers/Definitions/` for the established declarative protocols and `Vendors/` for stateful implementations. Add a provider only for a new protocol; register it in `ProviderRegistry.cs`, preserve admission order and update presentation labels and every registered JSON locale catalog consistently.
- **Only send commands that come from a source you can name.** Put the source (project, file and line, documentation or your capture) in a comment at the top of the provider and in `docs/protocols.md`. Never invent VID/PID pairs or wire bytes.
- Add .NET unit tests in `tests/HaloBattery.Tests/` for short or garbage replies, null/0/100/out-of-range levels, device disappearance, unknown charging state and malformed settings. Use fake transports: no network or real hardware in tests. Preserve the immutable `tests/golden/` observations and SHA-pinned `Fixtures/` provenance/model tables; never weaken replay or edge-case assertions. Run from the repository root with .NET SDK 10.0.404:

  ```powershell
  dotnet build HaloBattery.sln --configuration Release
  dotnet test HaloBattery.sln --no-build --configuration Release --settings tests/native-accounting.runsettings
  ```

- For a user-visible change, add one [changelog fragment](../changelog.d/README.md) such as `changelog.d/lenovo-legion-m410.md`. Leave `CHANGELOG.md` and the reviewed What's New hash to the release PR. For a device, also add a row to `docs/devices.md` and a section to `docs/protocols.md` that explains how the device is read and names the source.
- The Tests job requires exactly one new fragment. For documentation, tests or other internal work with no user-visible change, ask a maintainer to add `skip-changelog`. Adding or removing it reruns CI. All fragments still undergo format checks.
- `src/HaloBattery.App/` publishes the single NativeAOT `HaloBattery.exe`. Core, Tray and Host stay WinUI-free; the native tray process launches the same EXE with `--settings` for the on-demand WinUI child implemented in `ui/HaloBattery.Settings/`. Keep the complete native dependency/resource folder. Tests and builds require no Python interpreter or source tree.
- SDK provisioning, native dependency locks, compiler pins and packaging are described in [Building](../docs/building.md). If SDK 10.0.404 is missing, explicitly run `scripts/install-dotnet-sdk.ps1` and select that SDK in the current shell. Ordinary builds must not install toolchains or regenerate locks. Keep NuGet graph and complete-archive hash pins consistent during a separately reviewed dependency update.
- Do not change `HaloBatteryReleaseVersion` in `Directory.Build.props`; only a "Release X.Y.Z" pull request changes it.
- Before authorized publication, install/load the exact candidate and verify its affected behavior in the target application. Build/test success does not replace live verification. Preserve the upgrade `AppId` in `installer/HaloBattery.iss`.
- In the description (the template asks for it) write:
  - which issue it closes;
  - the source of the protocol;
  - if you tested it on real hardware, and with which device;
  - which other open pull requests change the same files.
- The `Tests` check must pass; a maintainer then squash-merges it. No approval is required for `pre-release`, but maintainers should still read the diff.

Look at the open issues and pull requests first, so that two people do not do the same work.

### Contribution license

Submit project-code contributions under the same **GPL-3.0-only** terms in
[LICENSE](../LICENSE), together with the existing Section 7 additional permission
in [LICENSE-EXCEPTION.txt](../LICENSE-EXCEPTION.txt). No contributor license
agreement (CLA) or copyright assignment is required. Contributors retain their
copyright. Preserve existing copyright notices, dependency licenses and
attributions; third-party material retains its applicable terms. Published
versions through 1.18.0 retain their original MIT license.

## 4. Branches and releases

- `main`: stable, released code only. Tags `vX.Y.Z` are cut from `main`; `.github/workflows/release.yml` builds and publishes on a tag. The app's updater uses `/releases/latest`, so only `main` releases reach users.
- `pre-release`: integration branch. **All contributions open pull requests against `pre-release`.** They need passing CI (no approval required); any maintainer with write access merges them. Squash merge.
- Release preparation: a dedicated "Release X.Y.Z" pull request into `pre-release`
  sets the next numeric `HaloBatteryReleaseVersion` in `Directory.Build.props` if needed.
  [Assemble the pending entries](../docs/building.md#prepare-the-changelog) with
  `./tools/changelog.ps1 -Prepare` and review the bundled notes before release.
  Apply `skip-changelog` to this preparation PR because it consumes existing entries.
- Stable release: a maintainer opens a "Release X.Y.Z" pull request from
  `pre-release` into `main`. Set `HaloBatteryReleaseVersion` in `Directory.Build.props` if not already prepared, and replace the
  `Unreleased` marker on the versioned changelog heading with the release date. It needs passing CI and
  approval from a code owner (see `.github/CODEOWNERS`). Merge with a merge commit
  (not squash), then tag on `main`.
- Stable publication requires repository release immutability and the owner-set
  `STABLE_RELEASE_IMMUTABILITY_ENABLED=true` variable. The workflow uploads to a
  new draft, verifies asset digests and provenance attestations, then publishes.
  It refuses existing releases/drafts; inspect a partial failure before recovery.
  See [Building](../docs/building.md#ci-and-release-publication).
- Hotfix: branch `hotfix/<name>` from `main`, pull request into `main` (code-owner approval).
- After **every** release or hotfix, merge `main` back into `pre-release` (fast-forward when possible), so the two never drift apart.
- **Test builds**: every push to `pre-release` runs tests and builds Actions
  artifacts (`.github/workflows/prerelease.yml`), without publishing a release.
  To publish a selected candidate, use **Actions > Pre-release build > Run
  workflow**, select `pre-release` and enable **Publish this candidate**
  (`publish_prerelease`), or run
  `gh workflow run prerelease.yml --ref pre-release -f publish_prerelease=true`.
  If Actions still shows the older default-branch form without this input, use
  the CLI command above to pass it to the selected `pre-release` ref.
  The boolean input defaults to false; ordinary manual runs only build artifacts.
  Publication is allowed only from `pre-release` and creates a separate
  [pre-release](https://github.com/HeyOkay/HaloBattery/releases). Each
  `pre-<version>-<short SHA>-<run ID>-<attempt>` tag points
  to the exact build commit; previous builds and source archives stay unchanged.
  These releases never become the stable updater's Latest release. A failed
  publication can leave a draft for inspection; a rerun uses a new tag and never
  overwrites the old attempt.


```
feat/* fix/* device/* --PR (squash)--> pre-release --release PR (merge commit)--> main --tag vX.Y.Z--> release
                                           ^                                       |
                                           +-------- merge back after release ---- hotfix/* branches from main
```

### Weekly manual release review

Once per week, a lead reviews `pre-release` for a possible stable release. This is a
manual decision: there is no scheduled merge or automatic stable publication. If the
candidate is not ready, keep testing on `pre-release` and review it the following week.

Before opening the release PR:

1. Read new issue replies, PR review comments and hardware-test results, including
   follow-ups on the community fork. Record unresolved work in the original tracker.
2. Check the latest `Tests` run and selected pre-release candidate. Test the
   packaged app and installer, and verify the updater points to `HeyOkay/HaloBattery`.
3. Review known regressions and experimental device paths. A passing simulated test
   is not hardware confirmation. Do not promote guessed protocol changes without a
   named source and the required tester confirmation.
4. Choose a version newer than every previous stable release, including the community
   fork's 1.16.0, and prepare the version/changelog change through the release PR.
5. Obtain another lead's approval, merge the release PR with a merge commit, tag the
   reviewed commit on `main`, and wait for successful release packaging. Merge `main`
   back into `pre-release` afterwards.

The [current follow-up register](../docs/maintenance.md) lists the consolidation's
remaining test evidence and release holds. Resolve or explicitly exclude each hold
before promoting a candidate.

## 5. Maintainers

- **Contributors**: anyone. Fork, and open pull requests against `pre-release`.
- **Maintainers**: have write access. They review and merge pull requests into `pre-release`.
- **Lead maintainers** (2 to 5 of the most active people): also review, approve and merge `pre-release` into `main` and hotfixes, and cut releases. They are listed in `.github/CODEOWNERS`.
- Sustained good pull requests and reviews lead to an invitation from the owner.
- Even leads use pull requests: no direct pushes to `main` or `pre-release`. Only the owner may bypass this in an emergency.

Lead reviewers listed in CODEOWNERS: `HeyOkay`, `ahmedkhursheed23` and `casparas123`. Collaborators must accept their invitations and have write access for their code-owner approvals to count. A lead's pull request into `main` needs approval from another lead.

## 6. Donations

You can support Halo Battery development through [Ko-fi](https://ko-fi.com/halobattery) or [PayPal](https://paypal.me/hellobattery).
