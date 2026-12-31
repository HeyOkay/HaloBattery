# Protocols

How each device's battery level is read, linked from the [device catalog](devices.md).
The current implementation is C# / .NET NativeAOT; historical captures and pinned
upstream sources remain protocol evidence, not claims of a fresh hardware test.
These are the implementation notes: what is sent,
what comes back, and where each protocol was taken from.

## Headsets

### Astro A50 Gen 5 (Logitech 046D:0B1C)

**Connection:** Base station

The station's own vendor collection (usage page 0xFF32 / usage 0x0074): 64-byte reports, report id 0x02, `02 0c <len> 00 <cmd> <handle>`. Battery command 0x06 answers with the level in byte 6 and byte 8 set while the headset sits on the dock (charging). The protocol is HeadsetControl's, reverse-engineered from G HUB captures and verified on this USB id; it is not HID++. The A50 X base station answers the same exchange (see [ASTRO A50 X](#astro-a50-x)). **Unverified** - no A50 was on hand, so a level out of 0..100 is refused rather than shown

### Skullcandy PLYR / Crusher PLYR 720

**Connection:** `34F0:3210` / `34F0:5310` dongle, vendor page `FF13`.

The exact existing RACE battery request uses output report 6, recipient `80`,
opcode `0cd6`, role zero. Source:
[Headroom at commit 87a9892](https://github.com/patalbansishashank/Headroom/blob/87a9892/bin/headroom_race.py),
`read_battery`, `drain`, `poll`. Old input is drained with a bounded loop before
asking. A post-query interrupt packet proves new delivery even when its bytes and
percentage are unchanged. A GET_REPORT fallback must differ from a known
pre-query snapshot; an unchanged or unknown-baseline snapshot is not fresh.
Replies must stay inside the declared headset report and match recipient,
opcode, role, successful status and range. The outbound command is unchanged.
The prior PLYR reading was confirmed in [#104](https://github.com/HeyOkay/HaloBattery/issues/104);
these freshness changes were tested with fake interrupts/snapshots only and need
Windows hardware confirmation.

### Logitech G435 LIGHTSPEED (046D:0ACB, Realtek receiver)

**Connection:** LIGHTSPEED receiver

This is the original Realtek receiver, not the Holtek variant (`046D:0ADF`). It speaks no HID++, and it has no passive status channel: volume keys, mute, power cycles and USB-C charge events produced no frames on either vendor collection during two long listens. The battery is only reachable through the receiver's own PA command bridge, in bootloader mode.

Feature report 6 on usage page `0xFFC0` (63 data bytes) carries `[06, 01, 03, 0…]` to enter bootloader, `[06, 08, 03, 0…]` to leave it, and `[06, 04, 03, 00, len, …]` to forward a PA command. The commands are `LQ 0x0E E1 01` (remote mode), `OTA 0x06 31` (get battery) and `LQ 0x0E E1 00` (local mode). The reply is `06 80 00 <millivolts u16 LE> 00 00`.

Two traps: without the remote-mode switch the receiver answers locally with `102`, even with the headset switched off and even after a cold replug; and the first read after entering bootloader can arrive without the `P I` prefix, so the payload is searched for rather than indexed.

Bootloader mode mutes USB audio for about 0.8 s, so the provider reads at most once every 15 minutes and caches between reads. A headset switched off inside that window keeps showing its last level, still marked online, until the next read; the greyed state only appears once a read actually fails. The percentage is an estimate from a generic 3.7 V Li-ion curve, and the protocol exposes no charging flag, hence `approx` and `charging_known=False`.

**Verified on hardware:** running Halo from source with the receiver plugged in and the headset switched on, `--probe` reads `about 73%` (3954 mV), consistent with the headset's LED band, which shows green (31–100%). The protocol itself was measured with an independent reader (https://github.com/fr0styJS/g435-lightspeed-battery).

### Audeze Maxwell

**Connection:** 2.4 GHz dongle (3329:4B19) and USB-C cable (3329:4B1A)

The vendor collection (usage page 0xFF13): the sequence HeadsetControl uses, whose answer carries the battery as attribute 0x0CD6 (`05 5D <len> 00 D6 0C <percent>`). One packet is enough — the query for that attribute is answered with the marker on its own (0.19 s against 1.48 s for the whole sequence) — with the full sequence as the fallback. Dongle and cable are one headset and share one icon; charging is inferred from the cable answering, so the icon breathes while it sits on USB-C. With the headset switched off the dongle keeps answering with the last value it held, so the provider goes by the dongle's own product string — `"Audeze Maxwell Dongle"` with no headset linked, `"Audeze Maxwell HID"` with one — and reports nothing: the icon leaves the tray the way any switched-off device does

**Reply length and leftovers.** Input report 07 is `07 <len> <route> <fragment>`, and only the first `<len>` bytes of the fragment (at most 59) are new: everything after them is padding or a leftover copy of an older reply, and a report with `len` 0 means "nothing new yet", whatever its other bytes look like ([HeadsetControl `audeze_maxwell_device.hpp` @ `580e62d43a1f`](https://github.com/Sapd/HeadsetControl/blob/580e62d43a1f/lib/devices/audeze_maxwell_device.hpp)). The fragment holds messages `05 <type> <body length, 2 bytes LE> <body>`; the battery query `D6 0C 00` is answered `05 5B 03 00 D6 0C <status>` (`00` ok, anything else a refusal with no result to follow) and then `05 5D 05 00 D6 0C 00 00 <percent>`. Halo takes a level only from that `5D` result inside the valid fragment (clamped to 100), shows no live level for a poll whose query was refused (Diagnostics: `battery query refused, status xx`), and reads up to 8 times, 60 ms apart, after each battery query (see the next paragraph for the resend); a reply with `len` 0 counts as an empty echo for the stuck-dongle hint only when everything from byte 3 is zero as well (the 2.1.0 signature; see the next paragraph). Diagnostics print the reply the level came from, or the last reply seen, as `len=<n> <first 24 bytes>`. Until 2.1.0 Halo searched the whole report for the battery marker and so kept reading the leftover of the last result: a Maxwell on the Xbox dongle `3329:4B18` stayed at 64 % for a day ([PR #15 comment](https://github.com/HeyOkay/HaloBattery/pull/15)). Two captures on the owner's own PC dongle `3329:4B19` show the leftovers: with the headset on, the battery query was answered once by `07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 ...` (100 %), arriving at the second or fourth read, and every other read returned the same bytes with `len` 0; with the headset switched off (the dongle then re-enumerates without the `MI_00` interface suffix, named "Audeze Maxwell Dongle"), every read before and after two battery queries returned `len` 0 with that old 100 % result (`07 00 00 05 5b ...` before any write, `07 00 80 05 5b ...` after) and no report with `len` above 0 ever came.

**One input slot, shared with Audeze's software.** The dongle has a single input report slot for every app that talks to it: a fresh report is handed out once (`len` above 0) and reads as `len` 0 after that. Audeze's own tray app (Audeze Overlay, `Audeze Overlay.exe`) polls the same dongle, so it often takes Halo's answer, and Halo sees the Overlay's replies instead. Captured on the owner's PC dongle `3329:4B19` with the Overlay running (headset on, Audeze app showing 100 %), four battery queries with 25 reads each, 60 ms apart: the first and fourth saw only `len` 0 reports; the second saw 19 `len` 0 reports, then `07 0a 80 05 5b 06 00 83 2c 00 0b 00 0a ...` (the Overlay's own `83 2C` parameter reply, not ours), then `len` 0 again; the third got its answer at the first read (`07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 ...`, 100 %). The same queries without Audeze software running were answered within 1-4 reads. Test build 1 dropped the Maxwell icon after one unanswered poll and, after one miss, switched for good to the 20-packet sequence, which never caught a battery result again with the Overlay open. Since test build 2 Halo sends the battery query again when neither a result nor a refusal arrives within 8 reads (about 0.5 s), up to 3 sends per poll (at most 24 reads, about 1.5 s), and takes a `5D D6 0C` result from any fresh report, whichever app asked for it: it is the headset's current level. The 20-packet sequence, and after two such polls the unplug hint, are used only when the dongle passed nothing at all: every report a truly empty echo, `len` 0 AND nothing but zeros from byte 3, the stuck state of 2.1.0. A `len` 0 report with leftover bytes is not that state: in the first and fourth rounds above every read was `len` 0 with leftovers the Overlay kept refreshing while the headset worked, so such a poll keeps the battery query, shows the held level and never the hint (Diagnostics: `only len 0 replies with leftovers (another app may have read the answer first)`); any fresh report or leftover brings the battery query back on the next poll. A linked headset (dongle product string not `... Dongle`) that gives no answer keeps its last level for 300 s after its last good reading, live for the first 90 s (next paragraph) and greyed (offline, asleep, same `audeze:<serial>` key) after that; switching the headset off ends that at once. Diagnostics: `battery: <n> sends, <n> reads`, `other replies seen (another app may be using the headset)` when fresh reports came without the battery result, and `no answer, keeping the last level greyed (<n> s old)`.

**Grace before greying, quick first reading.** Test build 2 in the tray on the owner's `3329:4B19`, with Audeze HQ and Audeze Overlay open for the whole 10-minute run (status file every 5 s): no row for the first ~70 s (the first polls got no answer and there was no earlier level to show), then always 99 %, but flipping live, greyed, live: greyed five times for 15-45 s and again for the last 35 s, because about one poll in two or three got no answer (the Overlay took it) and build 2 greyed the icon on the first miss. The tray polls each reader every `interval` seconds (15 by default) from the end of its last poll, on a 1 s tick, so a Maxwell poll comes about every 16-18 s; the longest gap between answers in that run was about 54 s (three misses in a row). Since test build 3 a miss keeps the last level drawn live (online, same key and name) while that reading is younger than 90 s, five missed polls at that cadence; only then is it greyed, until 300 s, and after 300 s there is no row. That live row is a held reading, not a measurement: it is returned with `PollingPaused`, so the coordinator leaves it out of `FreshKeys` and the tray adds no history sample, battery-estimate time or alert for it, while the tray icon, taskbar widget and tooltip draw it like a live row (the tooltip without the time-left estimate), and an alert capsule already on screen stays open (without the time-left estimate) instead of closing as for a disconnect; only a real answer is a new reading. Nor is it a disconnect: the connection and charging continuity of the alerts carry over it, so the next real answer is no "Connected" event and a charging session still ends in its "Full" alert. An alert held back during a full-screen game (alerts "In full-screen games" set to "After game": "Full", low, critical, "Charging", or a "Connected" still in its 1.5 s debounce) is kept while the row is a held reading and decided at the next real answer: the original confirmed "Full" is shown then, a warning or "Charging" only if that answer still qualifies (a charging answer cancels a low warning), so a game that ends during a miss neither loses the alert nor raises one from the held reading. When the row is already greyed (or gone) as the game ends, that counts as a disconnect, as for any device: the held-back alert is dropped and no alert comes from a reading taken before the headset went quiet. The disconnect has also ended the charging session, so that "Full" is not shown later; a dropped low or critical warning was never shown, so the next real answer at or below its threshold shows it once. With reduced polling in full-screen games, a charging headset is polled only every 300 s, so a miss there comes at the end of the 300 s hold or after it (row greyed or gone): a held-back "Full" is dropped in that case; near the low (60 s) and critical (30 s) levels polls stay inside the 90 s grace. Its charging state is the last reading's own (charging when the cable gave it) only while the same Maxwell endpoints (cable, receiver) are present for that serial as at that reading; after the cable is plugged in or pulled out it is unknown, never inferred from the endpoint that missed (Diagnostics: `; charging unknown, the cable or receiver changed since that reading`). Switching the headset off still clears it at once, and the stuck-dongle hint still wins. Diagnostics: `no answer, showing the last level (<n> s old, greyed after 90 s)`. When a linked headset gives no level and there is nothing to show yet (first polls after start or a relink, or after the 300 s hold ran out), the reader asks the coordinator for a re-check 5 s later through its refresh interval (`IRefreshIntervalProvider`: honoured only after a successful poll, between 2.5 and 60 s, and not during a full-screen game), at most 3 times per serial until a reading or a relink resets the count, and not when the dongle passed nothing at all (the stuck path keeps its two polls at the normal interval before the hint). Diagnostics: `no reading yet, re-checking in 5 s (<n> of 3)`, then `no reading yet, 3 quick re-checks used: back to the normal interval`. The reader's older `Pending` flag (0 % right after power-on, "re-checking in a few seconds") is not read by the C# coordinator, so it schedules nothing by itself.

### Cooler Master MM712 / MM731

**Connection:** 2.4 GHz receiver (`2516:01B7`) or USB cable (MM712 `2516:0169`, MM731 `2516:0167`).

The receiver and both cables expose a vendor collection on interface 3, usage page `FF0A`. Sending the 4-byte output request `00 46 81 00` produces a `47 81 <model> ...` status report: byte 10 is the level (1-100), byte 11 charging, byte 12 the transport (0 cable, 1 receiver). On the shared dongle model byte 50 is the MM712 and 70 the MM731. Only the status request is sent. Protocol from syntactic-spice/coolermaster-usb-protocol and riVFerd/MM731-Controller; the MM712 was tested there, the MM731 path and its model byte are not. **Unverified in this app.**

### Corsair Void Elite Wireless

**Connection:** 2.4 GHz receiver (1b1c:0a55 or 1b1c:0a51)

The older Void exchange, from HeadsetControl's Void device: the battery collection is the vendor page `ffc5:0001` (interface 3), and a single output report asks for it - `c9 64` - with the answer arriving as a five-byte input report `64 00 <level> b1 <status>`. Bit 7 of the level byte is the microphone-lifted flag and is masked off; the status byte is 0 when the receiver has no headset on it, 1 normal, 2 low, 4 or 5 charging. No session and no framing are involved, unlike the family above. Both receiver ids come from HeadsetControl's Void family ([`corsair_void_rich.hpp`](https://github.com/Sapd/HeadsetControl/blob/master/lib/devices/corsair_void_rich.hpp)). **Verified** on hardware for both receivers: `0a55` in [#330](https://github.com/HeyOkay/HaloBattery/issues/330#issuecomment-6836872002), where the level matched and the icon switched to charging with the cable in; `0a51` in [#768](https://github.com/HeyOkay/HaloBattery/pull/768), where `c9 64` answered `64 00 16 b1 01` (22 %, normal) and the icon also switched to charging with the cable in. While the cable is in, the headset itself reports a fixed 100 % (HeadsetControl sees the same), so the level jumping to 100 % on the charger is expected.

### Corsair HS80 RGB Wireless (original), direct USB and wireless receiver

The powered-on headset identifies as `1b1c:0a69` by direct USB; when switched off but charging it re-enumerates as `1b1c:0a6a`; its receiver is `1b1c:0a6b`. The powered-on device and receiver expose the control HID collection on interface 3, usage page `ff42`. Halo Battery sends the 64-byte battery query `02 <target> 02 0f`: target `08` in direct USB mode and `09` through the receiver. It accepts only a matching response report `01 <channel> 02 00`, where channel is target minus `08`, with a little-endian battery value in tenths of a percent at bytes 4-5 (0..1000). The `0a6a` charging identity has no battery-control collection, so when only it is present Halo Battery keeps an unknown-level headset icon and infers charging from that USB identity; if a receiver reading is available, it reuses the level and adds the charging animation. This is distinct from the HS80 Max protocol. Reference: [ST1CKEL/HS80_Control PR #2](https://github.com/ST1CKEL/HS80_Control/pull/2).

### Corsair Void v2 Wireless, Virtuoso Max Wireless, HS80 Max Wireless

**Connection:** Wireless receiver (1B1C:2A08, 1B1C:2A02, 1B1C:0A97)

The receiver's vendor collection on interface 4: 65-byte writes `00 02 <endpoint> 02 <cmd>`, endpoint 0x08 the receiver and 0x09 the headset, and 64-byte replies. After a minimal wake handshake (the one HeadsetControl uses, which avoids the pop of switching the headset into software mode), battery command 0x0F answers with a 16-bit value in tenths of a percent (0-1000) at bytes 4-5. **Unverified** - no Corsair headset was on hand; the receiver sometimes answers with something other than a level, so that is retried and then refused rather than shown

The HS80 MAX v2 receiver (`1B1C:2A1A`, "CORSAIR HS80 v2 MAX WIRELESS Gaming Receiver") has the same control collection (`FF42:0001`) on interface 3 instead of 4, and the same exchange; OpenLinkHub ([devices.go and hs80maxV2dongle](https://github.com/jurkovic-nikola/OpenLinkHub/tree/cad8201df2e44d5f2b2c4aa8e74715f12cd7ee1f/src/devices)) opens interface 3 for it and reads the level with the same `02 0F` command to endpoint `09`. **Confirmed on hardware** by the [#783](https://github.com/HeyOkay/HaloBattery/issues/783#issuecomment-7706924793) reporter: the icon appears at 84 % shortly after a charge, where iCUE only says "High", and a Logitech mouse on the same PC is unaffected. After the level, the v2 is also asked its charge state on the same handle: the same "get" on property `0x10` (`02 09 02 10`), which OpenLinkHub sends to all four of these headsets (`updateStats` in hs80maxV2W, hs80maxW, voidV2W and virtuosomaxW) and reads from reply byte 4: `0` and `2` not charging, `1` charging, `3` full (stats.go). Values above 3 are refused, and with no answer the level stays and charging is shown as unknown. **Limit:** the `0x10` reply has the same `01 01 02 00 <value:2 LE>` frame as the level reply and doesn't echo the property (OpenLinkHub's `transfer` in hs80maxV2W reads byte 4 of whatever comes back, after emptying the input queue), so nothing in it tells a charge state from a late level reply. A late level reply above raw 3 is refused, but one of raw 0-3 (0 %) reads as a state. Before the ask, pending input is drained. A late level reply is only expected when the level took more than one ask (the first went unanswered within 500 ms or got a reply that isn't a level), so only then a reply that repeats the level frame just read is skipped (the usual late reply: a second answer to a level ask, with the same value) and the next read is used. When the level answered on the first ask, a reply with the same frame is taken as the state (raw level 1 and state 1: a nearly empty headset that just started charging). Both sides of this tradeoff are left: after a retried level ask, a real state equal to the raw level (1-3) is skipped too, and with nothing after it charging shows as unknown for that poll; and a late level reply whose value changed since that read still passes. The likely way for the second: a level ask goes unanswered within 500 ms, its late answer is read after the retry, and the retry's own answer arrives after the drain with a different value, all on a headset reporting under 0.4 % (about to switch itself off). Then the icon shows the wrong charge state for that one poll (charging or full while on battery, or no charging sign while on the cable); a false charging reading also re-arms the low-battery alert, so it can appear once more on the next poll. A duplicate level reply the headset sends on its own after a first-ask answer isn't filtered and reads the same way. In every case the next poll asks again. **Confirmed on hardware** on the v2 by the same reporter with [test build 2](https://github.com/HeyOkay/HaloBattery/issues/783#issuecomment-7709181939): the icon showed charging about a minute after the cable went in, and the charging sign went away after unplugging while the level stayed. The full state (`3`) wasn't seen. The other three headsets keep the level-only poll until one is confirmed.

### Corsair Virtuoso RGB Wireless SE / XT

**Connection:** Slipstream receiver or USB cable - SE `1B1C:0A3E` receiver / `1B1C:0A3D` cable / `1B1C:0A40` the newer Slipstream Multi-Device receiver (#204); XT `1B1C:0A64` receiver / `1B1C:0A62` cable

The routed exchange the Dark Core row describes, framed on report `0x02`: the request is a 64-byte report - `02 <target> <command> <property>`, target `0x09` the headset behind a receiver, `0x08` the device itself, command `0x02` "get property" - answered on report `0x01` with `01 01 <command echo> <status> <value:4 LE>` (`00` ok, `05` no such property, `09` refused). Property `0x0F` is the level in tenths of a percent and `0x10` the charge state (1 = charging). The wired ids read with target `0x08` first and the receivers with `0x09`, each with the other as the fallback; reads need neither a session nor software mode (HeadsetControl notes only writes need software mode), and the headset's unsolicited volume reports (report id `0x0E`) are not replies and are skipped. On Windows the frame goes out bare - the 64 bytes with `0x02` first; every report-id-prefixed form is refused with `0x57` (#204, measured on the `0A40`). One icon covers a product's receiver and cable ids together, and a reading that reports charging wins the merge. Source: HeadsetControl's reworked Virtuoso XT/SE device ([#570](https://github.com/Sapd/HeadsetControl/pull/570)), with its four XT/SE ids run on its author's hardware per the #568/#570 discussion, plus the `0A40`'s end-to-end measurement with @jeffpeng3's probe runs (#204: 96 % in both states, charge `0x10` = 1 on the cable). **Confirmed in the app on the `0A40`** - @jeffpeng3's run read 97 % over the receiver (the level frame `01 01 02 00 ca 03` twice, identical) together with the charge state; the four XT/SE ids have not answered a HaloBattery build yet and stay marked unverified


The wired XT (`0A62`) is an explicit reply-source exception: when target `08`
is queried, it responds as source `00`, not source `01`. Accept that form only
for this PID and target, with a complete `01 00 02 00 <LE32 value>` GET reply.
The wired SE and receiver routes retain their existing source checks. Source:
[HeadsetControl target/source handling](https://github.com/Sapd/HeadsetControl/blob/163c6edf744c28804d95e3653e5ea7bc9486b46c/lib/devices/corsair_virtuoso_xt.hpp#L370-L405),
[property payload](https://github.com/Sapd/HeadsetControl/blob/163c6edf744c28804d95e3653e5ea7bc9486b46c/lib/devices/corsair_virtuoso_xt.hpp#L440-L462),
and [response matching](https://github.com/Sapd/HeadsetControl/blob/163c6edf744c28804d95e3653e5ea7bc9486b46c/lib/devices/corsair_virtuoso_xt.hpp#L534-L554).
This exception has offline regression coverage; no new Corsair hardware test is claimed.

### Endgame Gear XM2w 4K, OP1w 4K (4K dongle)

**Not enabled for normal polling in v2.0.0.**
[Endgame4kProvider](../src/HaloBattery.Core/Providers/Vendors/Endgame4kProvider.cs)
has an empty enabled-target set and returns without enumerating or opening a device.
Its separately acknowledged [diagnostic reader](#explicit-diagnostic-readers)
uses A1 identity/battery reports and accepts only XM2w 4K and XM2w 4K v2
identities; OP1w models are not in that diagnostic identity table.
Confirmed XM2we support uses its separate provider.

**Historical rejected exchange:** owner tests in
[#321](https://github.com/HeyOkay/HaloBattery/issues/321) and
[#324](https://github.com/HeyOkay/HaloBattery/issues/324) reject the historical
XM2we-derived exchange below with `short send (-1)`. A later correction also has a
detection-loss report ([public status](https://github.com/nqble/HaloBattery/blob/main/docs/endgame/4k-status.md)).
Neither result enables normal polling. The 17-byte exchange below is retained
as rejected historical evidence, not as the current C# request contract.

**Connection:** the 4K dongle, "Endgame Gear HS Dongle" (`3367:1970`)

One dongle id serves several mice - the XM2w 4K, the OP1w 4K and their v2 revisions - so the adapter id alone does not identify a paired model. The rejected implementation borrowed the XM2we's 17-byte exchange from okms/xm2we-linux and Janlhin/Endgame_Gear_Web_Configurator: feature report `0x08` carried `<opcode> 00 ...` with a `0x55 - sum` checksum, and input report `0x09` was expected to carry data from byte 6 with a total sum of `0x55`. It interpreted battery opcode `0x04` as `data[0]` percentage and `data[1]` charging, and read battery before link state to accommodate cable transitions. It paired the `ff02:0002` feature collection with the receiver's `ff01` reply collection using their HID paths. These details document the failed historical approach; they do not authorize those frames on the 4K dongle. The current acknowledged A1 diagnostic contract and its freshness/recovery limitations are documented [below](#explicit-diagnostic-readers).

**BatteryTray's stale-reply workaround (reviewed; the hold stays).** [qu1ncky/BatteryTray](https://github.com/qu1ncky/BatteryTray)
`src/providers/devices/mice_brands.rs` at `0d0cb99` (MIT) polls this dongle normally. It sends the `0E`
mouse-info command first and trusts it only when the status byte is `01` and bytes 16-17 hold Endgame
Gear's vendor id (`67 33`); then `B4`, whose byte 16 is the level. If `B4` did not run, the read-back is
still the `0E` reply, and its `0x67` is refused as a level above 100. Only after a failed `0E` through the
dongle does it send a `0F` probe addressed to the mouse (`A1 0F 0F`, which Endgame Gear's own tool sends
before every command) and retry `0E` once when the probe answers `01`. Busy (`03`) replies are re-read
after 150, 200, 400 and 600 ms. On the cable it shows charging without a level unless the byte is 100.
Halo's acknowledged diagnostic reader already sends `0E` then `B4` on one handle and refuses a level above
100, so the same anchor applies there (`BatteryReplyStillHoldingTheIdentityIsRefusedAsStale` pins it). The
anchor does not cover another application writing the same feature report between the two commands,
BatteryTray marks the reader as not yet verified on hardware, and nothing shows that the `0F` probe clears
a persistent status `08`. Normal polling therefore stays held. The OP1w 4K identities (`1972`, `1984`) are
not added to the diagnostic table either: the golden corpus records `1972` as one it refuses.

### EPOS GSP 670 (GSA 70 dongle)

**Connection:** the EPOS | Sennheiser GSA 70 USB dongle `1395:0300` (product string
"EPOS GSA 70"), interface 5, vendor collection `FFFF:0001` with 107-byte input and
output reports on report id 1 (Windows counts the report id byte). The same interface
also lists the consumer collection `000C:0001`, which Halo never opens. Over Bluetooth
the headset already shows with Windows' own battery level; this reader is for the
dongle. Two owners' Diagnostics in [#854](https://github.com/HeyOkay/HaloBattery/issues/854)
show the same layout.

**Query:** Halo sends exactly the one battery question EPOS Gaming Suite sends, byte for
byte, and writes nothing else (no identity query, no settings): the output report
`01 EB FE 01 00 04 00 05 00 04 00 A5 00 12 00 03 00`, zero padded to 107 bytes. Read as
u16 little-endian words after the report id: the `EB FE` magic, `01 00`, `04 00`, the
route at [7..8] (`05 00` for the headset, `01 00` for the dongle itself; answers carry
`04 00` from the headset and `00 00` from the dongle), the length of the body after the
next word at [9..10] (`04 00`: `12 00 03 00`), a checksum-like word at [11..12] (`A5 00`;
the query is a constant, so Halo never computes it), then command class `12 00` and
command id `03 00`.

**Answer:** a 107-byte input report
`01 EB FE 01 00 04 00 04 00 06 00 5C 00 12 00 03 00 3C 00 02 00 06 00 16 00 01 ...`:
route `04 00`, body length 6 (`12 00 03 00 3C 00`), the command echoed, and the value at
[17..18] as u16 LE: `3C 00` = 60, the level the Gaming Suite showed. Halo accepts only
that shape (report id 1, `EB FE`, route `04 00`, body length `06 00`, command
`12 00 03 00`, `00` at [18]) and reads [17] as the level, 0-100. 0 is shown as 0 %, as
the Astro, HyperX and JBL headset definitions do (the Gaming Suite shows 0 only when the
battery is empty). The capture has no charging state, so charging stays unknown, and
with it the low-battery alert, which needs a known charging state.

**Leftovers:** the bytes after the declared body are left over from earlier, longer
answers in the dongle's buffer. The tail `02 00 06 00 16 00 01 ...` after the battery
answer also follows other commands' answers in the same capture (the answer to
`01 00 14 00` is `01 EB FE 01 00 04 00 04 00 06 00 8D 00 01 00 14 00 8A 00 02 00 06 00
16 00 01 ...`). So Halo reads only inside the declared length and never scans the frame,
as for the Audeze Maxwell. Answers to other commands in the capture (the dongle route
`00 00`, classes `01`, `0A` and `09`, including the `09 00 01 00` name answer "GSP 670"
in UTF-16) are skipped, and a frame whose value sits outside its declared body gives no
level.

**Polling:** per poll, the query is sent and up to 10 reports are read 100 ms apart; with
no battery answer it is sent once more (2 attempts). Diagnostics show only the outcome,
`[epos] read: N%` or `[epos] no reply of the expected shape`. The sent request and the raw
reply bytes are not written, because the reports read through the dongle also carry other
commands' answers (test build 1 wrote the first 20 bytes of each report; they are quoted
below). The Gaming Suite asks the same question about once a second through the same
dongle, so its traffic and Halo's share the dongle.

**No answer:** Halo can't tell whether the headset is off or the suite took the answer, so
the last level is shown greyed as the last known value with the battery query unavailable
(not as asleep), charging unknown, for up to 300 s after it was read. It never counts as a
new reading, so it adds no history sample. After 300 s the reader stops reporting the
headset. The tray then removes the icon, unless "Keep disconnected devices until restart"
(Settings > Devices) is on, which keeps the icon greyed with that last level until Halo
restarts. The next answer shows the level live again without restarting Halo. Closing the
Gaming Suite while Halo reads avoids the misses.

**Unplugging:** the kept level belongs to the dongle it was read from. It is dropped as
soon as a poll no longer lists the GSA 70 or its `FFFF:0001` collection, and when the GSA 70
that is listed sits at another HID path (another dongle, or the same dongle on another USB
port), before anything is asked. A different GSA 70 plugged into the same USB port between
two polls has the same path and can't be told apart: if it stays silent, the first dongle's
level can show as the last known value until its 300 s run out.

**Sources:** a USB capture of EPOS Gaming Suite reading the battery, attached to #854 by
its reporter ([comment](https://github.com/HeyOkay/HaloBattery/issues/854#issuecomment-7957401437);
the suite showed 60 %), decoded from the pcapng: the suite writes output report id 1
(SET_REPORT, `wValue 0x0201`, `wIndex 5`, 107 bytes) about once a second, and each answer
arrives 40-70 ms later as a 107-byte input report on interrupt endpoint `0x81`; the battery
query went out four times and was answered identically each time. The transport is also
described by [mrcanofcatfood/gsp670-linux](https://github.com/mrcanofcatfood/gsp670-linux)
at `fc83a7bdd0f3` (`docs/current-status.md` section 3, `docs/limitations.md` section 2;
licence NOASSERTION, facts only): SECOM-style `EB FE` frames on the GSA 70's `FFFF`
collection. Its battery query (opcode `0x0E`) only gets a link acknowledgement (`05 30`),
and it notes that the Windows suite reads the percentage through a different path: that
path is the class `0x12` / id `0x03` query above.

**Confirmed on hardware:** test build 1 (`846b5fee`) on a #854 owner's GSP 670 showed
80 %, the same as the Gaming Suite and the headset's own battery button. Diagnostics
show `[epos] sent 01ebfe0100040005000400a50012000300000000`, the answer
`01ebfe0100040004000600550012000300500001` (value `50 00` = 80 at [17..18]) and
`[epos] read: 80%`. The level moves in 20 % steps, as it does in the Gaming Suite
([comment](https://github.com/HeyOkay/HaloBattery/issues/854#issuecomment-8094176664)).
The owner ran it with the Gaming Suite closed. The review changes after that build
(`53b95595`: outcome-only Diagnostics, the last-known presentation, dropping the kept level
on unplug or a dongle swap) leave the query and the parsing unchanged, but have not run on
the owner's hardware; neither has reading again after the suite is closed while Halo keeps
running.

### HyperX Cloud Alpha 2

**Connection:** 2.4 GHz station (03F0:08BE - the station's other function, 03F0:0ABE, is the audio-only "Chat" half and has nothing to read)

The battery collection is picked by usage page, 0xFF13:0xFF00. A 64-byte output report `50 02 00 00 ...` is answered by the input report starting `51 02`: the level is index 2 as a plain percentage, and bit 7 of index 6 was set after a recharge and clear before it, so it is shown as charging. Both were taken from two USBPcap captures of NGENUITY attached to issue #26, at 51 % and 67 %, and matched to the percentage NGENUITY displayed at the time; the `61 02` frame is byte-identical across the two states, so it is not the battery, and a level above 100 is refused rather than shown. **Confirmed on real hardware** by @azizen12 - the percentage was right on the station's first test. With NGENUITY running the station also emits thousands of `ff 01` / `44`-`45` housekeeping frames (its diagnostics showed the app reading only those); stale reports are therefore drained before the request and the reply is read until it arrives, so the two applications can run side by side - both states confirmed by @azizen12 on the final build. Credit for the captures: @azizen12.

### HyperX Cloud Core Wireless

**Connection:** 2.4 GHz dongle (0951:173F) or USB-C (0951:1740); HP also lists its vendor id (03F0)

The protocol from LennardKittner/HyperHeadset's `cloud-core` branch, reverse-engineered by the reporter in its [#59](https://github.com/LennardKittner/HyperHeadset/issues/59): the battery collection is `FF00:0001` on interface 3, and a 64-byte feature report `FF 07 00 FD 04 0C F1 02 01 04 F0 0C` + zeroes asks for it. The answer is a short-lived feature report starting `FF 12`; the voltage is little-endian at bytes 11..12, and byte 9 is `03` on battery / `05` wired charging. The reference polls the feature report for about 100-150 ms instead of one delayed read, so this does too. The headset reports no percentage: the reference converts voltage with a 20-point curve and a 20-sample average. Its latest Cloud Core curve was measured on a unit whose battery later failed and maps 3.6 V to 100 %, so a healthy 3.85 V reading would look full; this uses the Cloud Flight curve the same reference used before that calibration, which reads 3.85 V as about 70 %. The level is still approximate ("about NN%"), and a reply outside 2500-4500 mV or with an unknown charge byte is not shown as a valid state. Both ids share one icon. **Unverified on hardware** - the request is the reference's; no Cloud Core Wireless was available here

### HyperX Cloud II Core Wireless

**Connection:** 2.4 GHz dongle (03F0:0995) or its second mode (03F0:0795)

The same `66 <cmd>` 62-byte exchange as the Cloud III Wireless row, from @dantifrice's USBPcap capture of NGENUITY in [#155](https://github.com/HeyOkay/HaloBattery/issues/155): NGENUITY wrote `66 89` to interface 3 as an output report and the dongle answered `66 89 0e d7 30 ...` (48 % - the level at byte 4, bytes 2-3 non-zero, as the reference parses it), and `66 8a` was answered `66 8a 00 00` (off the cable). **Verified on hardware** in the reporter's run: the icon read the level, and while charging both ids answer at once with the same reading (0995 and 0795) - they share one icon, with the charging reading winning

### HyperX Cloud II Wireless

**Connection:** 2.4 GHz dongle (03F0:0696, and 03F0:018B on the newer dongle revision)

The vendor collection, picked by usage page rather than position (0xFF90:0x0303): the dongle carries four collections on the one interface, so the first one is not the right one. A 52-byte output report `06 ff bb <command> 00` is answered by 20 bytes echoing the command: command 0x02 carries the level in byte 7 (voltage in bytes 5-6), command 0x03 reports charging in byte 4 - the same exchange HeadsetControl uses for these two product ids. **Unverified** - no Cloud II Wireless was on hand, so a reply that does not echo the command is ignored and a level above 100 refused rather than shown

The **Kingston-branded revision** (`0951:1718`, sold before HyperX moved to HP vendor ids) is the same headset with a longer exchange, documented by three sources that agree byte for byte: HeadsetControl's `hyperx_cloud_2_wireless_kingston.hpp` (written from LennardKittner/HyperHeadset), HyperHeadset's `cloud_ii_wireless.rs`, and Agustin-Jerusalinsky/hyperx-cloud-II-battery. Its vendor collection is `0xFF13:0x0001`, not the consumer pages beside it; the request is 62 bytes, `06 00 02 00 9A 00 00 68 4A 8E 0A 00 00 00 BB <cmd> <payload>`, sent after one input-report read that the references use as a prepare step. The reply is report `0x0B` (`0B 00 BB <cmd> ...`): byte 7 is the level for command `0x02`, and byte 4 is the charging state for command `0x03` (1 charging, 2 fully charged - both mean on the cable; 0 not charging). **Confirmed on hardware** in [#192](https://github.com/HeyOkay/HaloBattery/issues/192): the level and the charging indication both followed the cable on the reporter's dongle.

### HyperX Cloud III S Wireless

**Connection:** 2.4 GHz dongle (03F0:02CC, and 03F0:06BE which the reference also lists)

Another protocol again (LennardKittner/HyperHeadset's `cloud_iii_s_wireless`, and NGENUITY's USB traffic from HyperHeadset #36): a 64-byte *output* report `0c 02 03 01 00 <cmd>` (byte 3 = 01 only reads; the dongle ignores the same bytes as a feature report), command 0x06 for the battery and 0x48 for charging; the answer is input report 0x0C with the command in byte 5 and the value in byte 6 (0xFF = no value). The request goes to the collection that takes output report 0x0C, and all the dongle's collections are read for the answer. **Verified on hardware** in #106 (02CC): 89 %, the same level as NGENUITY; and in #156 (06BE), the level and the charging state

### HyperX Cloud III Wireless

**Connection:** 2.4 GHz dongle (03F0:05B7, and 03F0:0C9D which the reference also lists)

A different protocol from the Cloud II: the vendor collection is `0xFF13:0x0001`, a 62-byte `66 <command> 00 ...` packet goes out (0x66 is the report id) and 62 bytes come back whose second byte is either the command echo or the matching response id - `0x89`/`0x0D` carries the level in byte 4 (only when byte 2 or 3 is non-zero), `0x8A`/`0x0C` carries charging in byte 2 (0 not charging, 1 charging, 2 fully charged). Taken from LennardKittner/HyperHeadset, which lists this product id; that project also documents that some HyperX dongles accept these packets as **feature reports** only on Windows (`write()` fails with "Incorrect function" and the packet is retried with `send_feature_report`, which the diagnostics say either way). **Unverified on hardware for these original receiver revisions.** The separately confirmed alternate receiver is documented below.

The `03F0:0FCC` receiver is matched separately, using the same `FF13:0001`
collection and existing requests. Source:
[HyperBatteryMonitor Cloud3WirelessAlternateReceiverDevice.cs](https://github.com/davidsantanaalves/HyperBatteryMonitor/blob/main/Devices/Cloud3WirelessAlternateReceiverDevice.cs),
`Definition`, `QueryBatteryAsync`, `QueryChargeStatusAsync`, `ProcessInputReport`.
Its battery parser uses the same state gate and byte 4 percentage. HBM pads output
reports to the descriptor length; Halo retains its existing 62-byte request, which
the reporter confirmed on their receiver. HBM treats charging byte 1 as charging,
while Halo retains its existing 1/2 interpretation. No new commands or microphone
queries are introduced. The reporter confirmed this path on hardware: detection,
level, charging, restart and receiver replug all recovered.
The key remains `hyperx:0fcc`; it is not merged with another receiver PID.
This confirmation applies to the `0FCC` revision, not the unverified `05B7` and
`0C9D` revisions above. It is prior Halo hardware evidence, not a fresh test of
the current C# implementation.

### JBL Quantum 350 Wireless

**Connection:** 2.4 GHz receiver (0ECB:206B), generic-desktop HID collection `0x0001:0x0000` on interface 3 with a 2-byte feature report.

The receiver has no vendor collection. It answers two numbered one-byte feature reports, documented by [krisgfx9/Wireless-Device-Battery-Monitor's JBL driver](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/main/src/drivers/jbl.cpp) and matching the `#454` diagnostics:

    0x68  link: 1 = headset on, 0 = headset off
    0x49  battery percentage in 5 % steps; the dongle keeps the last value while the headset is off

Only read-only feature reads are sent. There is no charging byte in this protocol and no wired device is documented for the 350, so the app shows the level with the charging state unknown rather than guessing. **Test build pending** on the reporter's receiver.

The same exchange reads the Quantum 360 (`0ecb:2115`), 610 (`205c`) and 810
(`2069`) on interface 5: the 360 exposes `0x0001:0x0001`, while the 610 and 810
are matched on whichever interface-5 collection Windows lists (the 810's is
`ff13:0001`). Ids and collections are BatteryHub's `kHidv1Models` table. The 360 and
610 are not verified here; the 810's level is confirmed on hardware by the reporter of
[#701](https://github.com/HeyOkay/HaloBattery/issues/701).

The 810's receiver has no charging signal either. While the headset charges from the PC's own
USB port, it also shows up as its own USB device, `0ecb:206a` "JBL Quantum 810" (interface 0,
`000c:0001` and `ff13:0001`), next to the receiver (the #701 reporter's Diagnostics). While that
id is listed, the 810's reading is shown as charging; `206a` is only looked for in the device
list, never opened or asked. Without it the charging state stays unknown, since a wall charger
leaves no trace on the PC. The rule applies only while exactly one 810 receiver is attached: the
`206a` device carries nothing that ties it to a particular receiver, so with two receivers (counted
as physical receivers, i.e. HID device instances, not as their collections) the charging state stays
unknown and Diagnostics say why. **Confirmed on hardware** by the same reporter: with the test build the
icon showed charging while the 810 charged from the PC's USB port and went back to "charging
status unknown" after unplugging.

### JBL Quantum HIDV3 (520 / 650 / 850 / 950)

**Connection:** 2.4 GHz receiver or USB cable. PIDs: 520 `218D`/`218E`, 520X `21A7`/`21A9`, 650 `2125`/`2126`, 650X `213B`/`213D`, 850 `219A`/`219B`, 950 `2127`/`2128`, 950X `213E`/`2140`.

The newer Quantum models expose a vendor collection on usage page `0xFF12` (`featLen` at least 11, input report at least 16 bytes). A feature report `0x88` asks for the two-byte feature id `0x000D` (battery):

    request  88 00 DD 01 00 01 00 02 00 0D 00
    reply    86 00 DD 01 00 01 ... 0D 00 <size> <value...>

The reply's status bit 15 rejects an error; the feature id must match; an empty feature is refused. The value byte has bit 7 charging and bits 0-6 the level. Only the read-only device-info query is sent. The protocol comes from JBL QuantumENGINE 2.9.4 as implemented by krisgfx9/Wireless-Device-Battery-Monitor, which tested a Quantum 650; this app has **not** run it on hardware yet.

### JBL Quantum 910 Wireless

**Connection:** 2.4 GHz dongle (0ECB:2088)

The receiver exposes one vendor collection, `ff13:0001` (interface 5 on a real unit), and the headset pushes its own reports there; there is no request to send. The battery arrives as report 0x08 with the level in byte 1 - the pattern plugato/JBL_Baterry_Monitor confirmed on this USB id - and report 0x2f is the microphone mute state. The headset can stay quiet for long stretches, so the last level heard is kept and shown greyed out until something arrives. **Confirmed on a real unit**: the provider finds the receiver, matches its collection and shows the level as soon as the headset reports. That report is an event - on the unit tested it arrives when the headset is plugged into its charger (a capture read 95% at the moment JBL's own app said 95%), and pressing the buttons or the volume rocker does not produce it - so the last level heard is kept and shown greyed out until the next one. The receiver also pushes a power report (0x09 - byte 1 is `0x00` when the headset is switched off and `0x01` when it is on, confirmed on a real unit - plus a 0x02 frame); none of them is a level, and a headset last seen switched off says so in the diagnostics rather than only "nothing heard"

### Logitech G321 LIGHTSPEED

**Connection:** 2.4 GHz receiver (`046D:0B39`), interface 3, `FF00:0212` (MI_03 & COL02).

This receiver does not expose the HID++ collections the provider above uses
(`FF00:0001/0002`, `FF43:0202`). Interface 3 carries `000C:0001`, `FF00:0212` and
`FF0B:0101`, and the headset is reached through `FF00:0212` with one numbered
feature report and one input report:

    request   feature report  24 2B 00 ..   (zero-padded to the 67-byte report)
    reply     input report    27 2B 00 0B A1..A6 V1..V4 PP ..

`A1..A6` is the peer address, `V1..V4` the version and `PP` at index 14 the battery
percent (0-100). Diagnostics show the address as `xx`. The reply carries no charging flag: on the cable it is identical
apart from the level, so only the level is shown. No reply within about 800 ms
means the headset is switched off, out of range or on Bluetooth; the receiver stays
enumerated and the last level is kept greyed for a few minutes. Back on the dongle,
the next poll reads it again.

**Confirmed on hardware** by its owner with test build 3 ([#654](https://github.com/HeyOkay/HaloBattery/issues/654)):
the reply `27 2b 00 0b A1..A6 01 01 01 00 29 ..` read 41 % on the dongle,
and the level stayed with the charging cable in. Windows showed 50 % over Bluetooth
at the same time; the Bluetooth level in the same log only moves in 10 % steps (60, 70, 50). After a switch to
Bluetooth and back, the level returned on its own after about a minute, the default
poll interval.

Protocol source: [G321 Studio](https://github.com/gleyssonsc/g321-studio)
(`LightspeedConnection.cs`, MIT), which reads the same collection. The request and
reply layout are also in the BatteryHub-family Rust reader
(`src/drivers/logitech_g321.rs`), whose contributor tested them on hardware - on
battery, charging and with the headset off. Nothing is sent to `FF0B:0101`, and
no setting is changed. Not confirmed on hardware yet: readings with the headset
on its USB cable, and a charging state (the reply has none).

### Logitech G PRO X 2 LIGHTSPEED

**Connection:** 2.4 GHz receiver (046D:0AF7)

Not HID++ on ff43: Logitech's "Centurion" transport on the vendor collection `ffa0:0001`, report 0x51. The app lists the receiver's features, reaches the headset through the receiver's bridge feature (0x0003), lists the headset's features and reads its battery feature 0x0104 (percent, charging state), all with read-only functions. From Solaar (tested on this headset) and HeadsetControl; firmware without 0x0104 gets HeadsetControl's fixed request. Confirmed on hardware in #103 (75 %, level and charging equal to G HUB)

### Logitech PRO X 3 LIGHTSPEED

**Connection:** 2.4 GHz receiver (`046D:0B45`), vendor collection `ffa0:0001` on interface 3

The PRO X 2's report 0x51 is refused by this collection, which is why the PRO X 2 exchange
got no reply even to discovery ([#343](https://github.com/HeyOkay/HaloBattery/issues/343)):
collection layout alone does not establish compatibility. The 50/23 framing is used instead -
report id 0x50, marker byte 0x23, the operation in byte 2 (0x03 acknowledgement, 0x05 power,
0x0b battery) and the PRO X 2's Centurion fields one byte later. Three read-only exchanges go
out: a Root lookup for the bridge feature (0x0003), a bridge request for the battery feature
id through the bridge and a bridge read of that feature. The battery reply `50 23 0b ...`
carries the level in byte 11 and the charging state in byte 13 - 0 discharging, 1 or 2 on the
cable, anything else unknown, which also decides whether a charging ring is shown. From
HeadsetControl at `1d2ccd1412246d85b2f8733d739cc865ba466aab`
(`logitech_gpro_x3_lightspeed.hpp`, `logitech_centurion_protocol.hpp`); no FeatureSet scan,
setting, recovery or PRO X 2 fallback is sent. **Level and charging state confirmed on
hardware**: the three exchanges were replayed against a real `046D:0B45` receiver (bridge
index 3, battery feature 5) and 93 % was read, and plugging the headset into its charger
took byte 13 from `00` to `02` - which the released reader shows as charging, and which made
the running app reset that device's battery history.

### Plantronics Voyager 8200 UC (BT600 adapter)

**Connection:** the headset's Bluetooth link through the BT600 USB adapter (`047f:02ee`, `047f:02f7`)

The adapter is a Bluetooth relay rather than a vendor dongle, and its settings live on the vendor collection `ffa2:0003` (interface 3), tunnelled in HID report `0x07`: `07 01 01 10 <len> <addr> 00 00 <op> <grp> <item> ...`, where `0x00` addresses the adapter and `0x20` the headset, and replies carry `0x00` or `0x02`. Nothing answers before the attach sequence - a two-byte output report `06 01`, a HELLO to the adapter, then a HELLO to the headset (`op 0x01`, group/item `01/02`, acked with `op 0x08`); it is idempotent, so it is replayed before every read, and the catalogue frames that follow each ack are skipped by the reply matcher. The battery is `GET 0A 1A`, answered by `op 0x03 0A 1A <level> <count> <charging> <minutes hi> <minutes lo> 01`; the percentage is Poly's own `level / (count - 1) * 100` (the count includes 0, so `0x0B` is ten steps), and the minutes are the remaining talk time, not the level. Only the battery is read - no setting is written. From HeadsetControl's `plantronics_bt600.hpp`. **Confirmed on hardware by @DindonOz** (#328): the level agreed with Poly's own app and the charging state was correct.

### Royal Kludge MG6 Pro

**Connection:** 2.4 GHz receiver (`2E3C:00A6` / `00E6`) or USB cable (`2E3C:00A5` / `00E5`).

The vendor collection is `FF00:0001` on the receiver and `FFF2:0001` on the cable, with 65-byte input/output reports. RK's web driver sends a QiWang configuration frame as output report 0:

    01 01 02 01 00 ...        GET_BATTER_VOL

The reply keeps the first three bytes and sets access_res in bit 4 of byte 3; bytes 4-5 are millivolts, 6-7 the percentage, and byte 10 the USB-plugged flag. A zero access_res means the receiver answered for a mouse that did not, so it is not shown as a level. Only the read-only query is sent. **Unverified in this app.**

### ZOWIE EC-CW, DW series and U2

**Connection:** EC-CW receiver `04A5:8006` or cable `04A5:8005`; DW receiver `04A5:800A`; U2 receiver `04A5:8008`.

Two read-only battery protocols. The EC-CW receiver/cable takes an unnumbered 3-byte request `00 A5 03`; the reply is millivolts (little endian) then the percentage, and zero volts means the mouse is not linked. The DW/U2 path uses command report `0x08 B4 15` on usage page `FF03` and reply report `0x09` on `FF04`, with millivolts in bytes 1-2 times 10 and byte 4 `0xC8`. Charging is inferred from the voltage trend, as in the MIT zowie-battery-tray; ZOWIE has no charging contact over USB. From yleshchuk/zowie-battery and IgnacioBarb/zowie-battery-tray. **Unverified in this app.**

### Razer Barracuda Pro (2.4 GHz)

**Connection:** 2.4 GHz dongle (1532:053a)

Its receiver publishes two collections and neither answers the standard Razer mouse request this app sends. The headset speaks the "PA" protocol instead: 64-byte vendor frames, `P`,`A` out and `P`,`I` back, battery command `0x21` with the level in the reply's data byte, charging `0x2A`. Decoded from a USBPcap capture of Razer Synapse on a real unit (it read 34%), then confirmed on hardware with @phl23's own Barracuda Pro: the level tracks (27% at the test), charging follows the charger, and a switched-off headset reports "no link" rather than a stale value. Over Bluetooth Windows reports the level itself.

### Razer BlackShark V2 Pro (2020)

**Connection:** 2.4 GHz receiver (1532:0528)

Uses a 64-byte feature report `0xFF` on usage page `0xFF00`, with request
`FF 0A 00 FD 04 12 F1 02 05`. Reads the device-reported level and power state.
Observed states are on battery (`0x01`), low battery (`0x02`), then very low battery (`0x03`),
charging (`0x09`) and charge complete (`0x06`). An unknown state keeps a fresh
battery reading visible and marks the charging state as unknown. Stale replies
are rejected. The charging cable (1532:052E) is skipped to keep one icon;
the receiver must remain plugged in.

**The device-reported battery percentage is imprecise and should be treated as
a rough indication of charge, not an exact measurement.** Observed discharge
levels were 100 -> 80 -> 50 -> 30 -> 10, with no intermediate values.
The full set of levels and their thresholds have not been established.
Connecting the charger produced an immediate jump from 10 to 80, so the reported
percentage during charging is unreliable. At charge completion the receiver
reported 100, which remained 100 after unplugging. The application currently
hides the unreliable level during active charging and shows the charging state.
On battery and after charge completion, it displays the reported level unchanged.

### Razer BlackShark V2 Pro (2023)

**Connection:** 2.4 GHz receiver (1532:0555)

The headset's own "PA" protocol: output reports 0x02 on the vendor interface 0xFF00, remote mode 0xE1, commands 0x21 (battery) and 0x2A (charging)

Local BlackShark V2 Pro (2023) cable captures, 2026-12-21, 1532:0555, interface 3,
usage FF00:0001. The 64-byte input report (offsets include ID 02) had bytes
1/2/10 = 0E/50/04. At offsets 12-15 the receiver sent 2A 02 01 00 on unplug
and 2A 02 01 01 on plug, between queries. It also repeated the current state.
Type 01 is the ordinary reply. The read-only listener ignores those replies and
level reports (21), and only a changed flag on a known live device triggers
confirmation through the existing PA exchange on the same collection.

### Razer Kraken V4

**Connection:** 2.4 GHz receiver (1532:056C) or USB-C cable (1532:056B), both on usage page 0xFF14

The receiver presents a MediaTek command channel, the same 64-byte frame family as the BlackShark V2 HyperSpeed: report id 2, sequence in byte 2, payload length in byte 6, address/domain in byte 9 (0x80 through the receiver, 0x00 on the cable), command in byte 10 and an XOR checksum in byte 62. Commands 0x21 (battery) and 0x2A (charging) are sent in that order. The reply's value byte is the percentage for 0x21, and 0 on battery / 1 while charging for 0x2A; the data-valid byte is not the charging state. If 0x2A is silent or returns anything other than 0/1, the level is still shown with charging unknown.

OpenRGB's [Kraken V4 merge request](https://gitlab.com/CalcProgrammer1/OpenRGB/-/merge_requests/3042) documents this frame and the packet capture for this model, and [openrazer issue 2298](https://github.com/openrazer/openrazer/issues/2298) identifies the device. OpenRGB lists commands 0x21 and 0x2A as present but not decoded; the BlackShark sibling uses 0x21 for the level and 0x2A for charging. [Sebax95's Kraken V4 Pro battery tool](https://github.com/Sebax95/Razer-Kraken-V4-Pro-Battery-Detector-Linux) documents the same 0x2A mapping and warns that the reply's data-valid byte is always 1, not the charging state. Read-only: no setting, lighting or firmware command is sent.

**Status:** **confirmed on hardware by @Zireael3Z**: the level matched the receiver at 87%, and the charging ring changed and reported charging while the cable was connected.

### Razer BlackShark V2 HyperSpeed (MediaTek)

**Connection:** 2.4 GHz receiver (1532:0565, "Razer BlackShark V2 HS 2.4", manufacturer "MediaTek Inc") or USB-C cable (1532:056E)

A MediaTek command channel, not the PA protocol of the 2020/2023 models: report id 2 on usage page 0xFF14, 64-byte frames, addressed to domain `0x80` through the dongle and `0x00` on the cable. While the cable is plugged in the dongle stops answering, so the cable is read first.

    request  [0]=02 [2]=60|seq [6]=04 [9]=80/00 [10]=21/2A [62]=XOR of bytes 0..61
    reply    [0]=02 [2]&1F=seq [8]=80 [9]=domain [10]=cmd [11]=01 ack [12]=count [13]=value

`0x21` reads the percentage, `0x2A` the charging flag; both are GETs and nothing else is sent. A bad checksum, a wrong sequence/domain/command, a missing acknowledgement or a zero payload count is refused, as openrazer's kernel driver does.

Protocol from [justik13/razer-blackshark-v2-hyperspeed-webhid](https://github.com/justik13/razer-blackshark-v2-hyperspeed-webhid) (MIT), with read-only implementations in [arkady-emelyanov/blackshark-battery](https://github.com/arkady-emelyanov/blackshark-battery) and [openrazer PR #2974](https://github.com/openrazer/openrazer/pull/2974). **Confirmed on hardware** in [#86](https://github.com/HeyOkay/HaloBattery/issues/86): the reporter saw the level and the charging state; the receiver and cable paths were not reported separately and no raw reply was posted.

### Sony INZONE H9

**Connection:** the headset's USB dongle (`054C:0E53`), which exposes a serial (COM) port

Read over that COM port at 115200 baud rather than HID: the dongle answers a fixed exchange - two initialisation frames, then a status query - and replies with a 14-byte frame starting `04 FF 0B 00 96 C3 14 04`, with the level in byte 12 and the charging flag in byte 11 (1 = charging). The port is opened with DTR and RTS raised, and Sony's own app (INZONE Hub) has to be closed because it claims the same port.

The frame sequence and the reply signature come from [janit88/InZoneH9Tray](https://github.com/janit88/InZoneH9Tray) (`inzone_tray.py`), contributed for both the white and the black version in [#278](https://github.com/HeyOkay/HaloBattery/pull/278) by @BoringMan314. It needs `pyserial`, which the released builds bundle; a source run gets it from `requirements/requirements.txt`, and the provider says so in the diagnostics when it is missing.

### Sony INZONE H5

**Connection:** the headset's USB dongle (`054C:0EBF`), vendor HID collection `FF04:0001` on interface 5

The same Sony frames as the H9, carried over HID instead of a COM port (the H5 dongle has none). The request is a 64-byte output report: report id `0x02`, the frame length (`0x0C`), then the battery GET frame `01 00 FC 08 96 C3 41 04 01 <tid lo> <tid hi> <sum>` - the H9 query with our own transaction id, the last byte being the low byte of the sum of `96` through the id. The reply is `02 0E` followed by the 14-byte frame that starts with the H9 signature `04 FF 0B 00 96 C3 14 04`, then the reply type `0x10`, the echoed transaction id, the charging flag (0 on battery, 1 charging, anything else unknown), the level and a checksum over the same bytes. A reply is accepted only when the id and the checksum match, since INZONE Hub shares the channel and its own replies arrive on it too. Level `0xFF` means the dongle is in but the headset is off, and is shown as offline; any other level above 100 is refused. INZONE Hub does not need to be closed.

Sources: [Cinnabarz/InzoneBattery](https://github.com/Cinnabarz/InzoneBattery/blob/0a48f8b03fd91f26803756b28b3af486eb0ad642/src/InzoneHid.cs) (`InzoneHid.cs`: `BuildCommand`, `WriteCommand`, `Parse`, `GetBattery`; MIT, verified there on the H5) and [RobotRoss/linzone-hub](https://github.com/RobotRoss/linzone-hub/blob/d12fe2376193aecf9caec1a438369c75b1aa173a/kernel/hid-inzone-battery-dkms/hid_inzone_battery.c) (`inzone_send_hci_get`, `inzone_parse_battery_event`, and `0x0ebf` in its device table). Confirmed on an H5: the dongle answered `02 0e 04 ff 0b 00 96 c3 14 04 10 02 01 00 32 b6`, 50 % on battery; the tray showed the charging state on the cable, and the icon went away while the headset was off.

### SteelSeries Arctis and GameBuds (other models)

**Connection:** wireless base station or dongle

The same `b0` exchanges as the Nova 7 above, applied to the other Arctis Nova 7 and Nova 5 family models; and the older Arctis 1, 7, 9, Pro Wireless, the Arctis 7+ (five-step level) and the GameBuds (lower earbud level) exactly as HeadsetControl documents their requests. The Nova Pro Wireless stations (`1038:12E0`, `1038:12E5`) are handled too. The models in the support table above are the confirmed ones. The Nova 3P Wireless joined them in [#149](https://github.com/HeyOkay/HaloBattery/issues/149): 58 % on @Pekish992's unit, read with this same exchange

Direct percentages must be integer bytes in `0..100`; five-step codes must be in
`0..4`. Both active GameBuds are validated before selecting the lower level.
Out-of-range fields give no reading instead of being clamped to 100%, following
the [pinned HeadsetControl layouts](https://github.com/Sapd/HeadsetControl/tree/62e361b085d7716805a3bf524bc9cca3761e0e15/lib/devices).
Two documented conversions remain: Arctis 7 (2018) can overreport, and Arctis 9
uses a raw scale with saturated endpoints. These follow the
[Linux driver](https://github.com/torvalds/linux/blob/fe2ec83746e501645709761605c2464a44fd2929/drivers/hid/hid-steelseries-arctis.c#L144-L198);
they are not treated as invalid direct percentages.

### SteelSeries Arctis Nova 7

**Connection:** 2.4 GHz dongle (1038:22A1)

Output report `00 b0` on interface 3 (usage page 0xFFC0); the reply carries the level and the status (off / charging / on battery), as documented by HeadsetControl. Works alongside SteelSeries GG. The other Nova 7 variants and the Nova 5 / 5X use the same request and are included, but not tested

### SteelSeries Arctis Nova Elite

**Connection:** Wireless base station, interface 3 (`1038:2244`)

A read-only status request `01 b0` (a 64-byte output report, report id `01`) goes to the vendor collection of interface 3 that takes it (`0xFFC0` first; the other one refuses the report id); the station answers with a direct `01 b0` reply (headset level in byte 6, power state in byte 14, charging in byte 15, the layout loteran/Arctis-Sound-Manager takes from SteelSeries GG's own description of the station) or with `07` frames, which can arrive on the other collection, so both are read. `07 b7` carries the headset level in byte 2 and charging in byte 4 (`02` charging, `08` on battery); `07 b5` carries the power state in byte 4 (`01` off, `02` cable charging, `04` standby, `08` online). A headset reported as off (power code `01`) shows nothing, and the spare battery level in byte 3 is not shown. A `07 b7` that the station sends by itself is read as well. Exchange from elegos/Linux-Arctis-Manager (made from a USB capture of SteelSeries GG on Windows), the same in loteran/Arctis-Sound-Manager. **Level and charging verified on hardware** in #138: the level matches SteelSeries GG (31 % at the first test, from the direct reply) and the charging animation follows the charger (build 1.12.0.7). A switched-off headset shows 0 %, as SteelSeries GG also does in its tray: on this station the off state does not arrive as power code `01`, so this is parity with the vendor rather than a gap. A level above 100 is refused rather than shown. The other ids of this station (`2246`, `2249`, `2270`) are not included yet

### SteelSeries Arctis Nova Pro Wireless (`1038:12E0`, `1038:12E5` X)

**Connection:** Wireless base station, interface 3 or 4

The same `b0` exchange as the other Nova headsets, asked for with report id `06` instead of `00`, as HeadsetControl asks for these base stations: the level is a nine-step code in byte 6 (shown as "about NN%") and the state in byte 15 (`01` off / out of range, `02` cable charging, `08` on battery). A reply with any other state byte, a level code above 8 or fewer than 16 bytes is refused rather than shown. The request goes only to a vendor collection of these two ids; the diagnostics in #41 show `1038:12e5` exposing `ffc0:0001` on interface 4 (plus a second vendor collection `ff00:0001` there), so both are tried and the answering one is remembered. The reply layout is HeadsetControl's - not yet seen on hardware here

### ATK N9 Pro

Source: [ibroxiim/atk-n9-mac](https://github.com/ibroxiim/atk-n9-mac/tree/d95a2d36f673456d7cada9aa2db102d2b01064e6),
`tools/diagnose.py` lines 36-78 and `native/native_host.py` lines 68-82.
Only receiver `373B:11CB` is enabled. Discover its serial port by VID/PID,
open at 9600 baud 8N1, send the 64-byte category-0 GET link command `02 00 04`
(zero padded), then battery GET `02 00 03` only when connected.
Replies are 64 bytes, byte 0 is payload length plus 2, bytes 1/2 echo category/command,
and the second payload byte (wire byte 4) carries link 0/1 or battery.
Battery is bits 0..6 (reject >100), charging bit 7. Short frames, unrelated events,
invalid lengths and unknown link values are refused. Each query has a one-second
budget and finite serial write/read timeouts; handles are closed on errors.
No EQ, microphone, firmware or configuration writes. The macOS-specific 63-byte
CDC workaround is not used on Windows. The source marks N9 Pro as untested. A real N9 Pro Windows poll returned
`04 00 04 00 01 ...` (connected), then `04 00 03 00 32 ...` (50%, not charging).
Confirmed on hardware by the reporter of [#621](https://github.com/HeyOkay/HaloBattery/issues/621)
(Neptune N9 Pro): the level matches ATK's own app, and with the headset on its charging
cable and still linked to the dongle the icon shows it charging.

#### Receiver power-cycle refresh

The Redragon M916 Pro 4K and ATK N9 Pro providers opt into a faster refresh only
while their supported receiver is enumerated: 5 s for the ATK N9 Pro, whose
provider reads only that one serial port, and 15 s for the Redragon, because the
Pulsar provider re-reads every receiver it covers (Pulsar, ATK, VXE and other
CompX devices) on each refresh. The polling coordinator caches
this optional metadata on the provider worker and schedules that provider alone;
it does no device I/O in pump/consume and retains its two-worker/lease limits,
error backoff, disabled-provider handling and fullscreen quiet mode. Removing the
receiver clears the opt-in on the next poll. The general configured battery
interval remains unchanged for other providers. This is a bounded query cadence,
not an immediate USB hotplug event: the receivers stay enumerated when their
wireless device switches off.

Measured on the F54F receiver with the mouse's physical switch off: command 04
stopped answering; the existing CompX cache therefore preserves the last percent
with online=False (off/asleep) and input-wake recovery. No new device commands
are needed for these power-cycle fixes. A mouse sleeping and a mouse switched off
are indistinguishable when the receiver is silent.

Hardware cycle verification on Windows: with both receivers left connected, the
M916 Pro 4K and N9 Pro were switched off together and both live application
statuses changed to online=False. Switching them back on restored online=True
without restarting the application (mouse 55%, headset 50%). Hardware charging
transitions and comparisons against vendor battery displays remain untested.

### Actions ATS28xx dongles

Deliberately not read. 2.4 GHz dongles built on Actions' ATS28xx wireless-audio chip expose the
same shape as the Dark Project HS6 PRO in [#632](https://github.com/HeyOkay/HaloBattery/issues/632):
on interface 0 a consumer collection (`000c:0001`), a telephony one (`000b:0001`) and two 64-byte
vendor collections, `ff90:0001` and `ff82:0001`, with no feature report and no standard battery
field (page `0x06` usage `0x20`). The dongle carries audio and media/telephony keys only; the
level comes over Bluetooth, which is what the HS6 PRO's owner saw - 70 %, then "battery query
unavailable" once that copy went stale.

**Never write to these vendor collections.** On the same family (`10d6:4802`, a Baseus AeQur GH02)
writing to report id `0x55` (`ff90`) or `0x41` (`ff82`) puts the dongle into Actions' ADFU
bootloader (`10d6:10d6`) until it is unplugged and replugged: those ids are firmware-update
triggers, not battery channels. Source: [ryan-mant/AreYouLowBattery](https://github.com/ryan-mant/AreYouLowBattery/blob/main/areyoulowbattery/handlers/actions.py)
(`ActionsHandler`), a hardware finding on `4802`; #632's descriptor set matches it.

## Mice

### AM Infinity 8K (Angry Miao)

**Connection:** 2.4 GHz receiver (3151:5007)

The receiver is a Rongyuan receiver, but this JSON definition reads one status per exchange.
So the keyboard slot of the reply (see
[Rongyuan 2.4 GHz receivers](#rongyuan-24-ghz-receivers-keyboard-and-mouse-slots)) is not read here.

The AJAZZ Control Center project's AJ-series exchange: a zero-payload `0xF7` status poll brings the receiver's 2.4G telemetry up, then the charge reads from status report `0x05` (`05 00 00 64 01 01 01 02`, charge at byte 3 on Windows). A zero charge or junk bytes are shown as no level rather than a wrong value, and no charging state is reported. **Unverified** - no AM Infinity was on hand; the exchange is confirmed on the reference project's own unit, so the layout stands until the reporter of #72 confirms it

### ASUS ROG Gladius III Aimpoint and other ROG / TUF wireless mice

**Connection:** 2.4 GHz receiver or USB cable (for example 0B05:1A72)

The current exact model/transport list is in the sourced `Known` table in
[AsusProvider.Protocol.cs](../src/HaloBattery.Core/Providers/Vendors/AsusProvider.Protocol.cs),
including the Gladius, Chakram, Keris, Pugio, Spatha, Strix Impact and TUF/TX
variants. A shared product family name does not authorize an unlisted USB ID.

The battery command G-Helper uses: output report 0 `12 07` (65 bytes) on the vendor collection of interface 0, answered by a report echoing `12 07` with the battery in byte 5 (a percentage, or a level 0-4 on older models such as the Chakram and Keris Wireless) and charging in byte 10. 0 without charging is standby, not empty, so it shows nothing; `ff aa` (command not known) and an all-zero reply are not read as a level. Receiver and cable share one icon. Other layouts are described in their own sections below. **Unverified** - no ASUS mouse was on hand

**Wake resend.** A mouse that answers its battery request with `ff aa` is asked once more, 40 ms later, before the poll gives up on it; a second `ff aa` ends the ask with no level, as before. This holds for every mouse request (`00 12 07` here and on the Harpe II cable, `03 12 07` on the Harpe II receiver and on the OMNI receiver's mouse slot); the keyboards and the OMNI pair list still stop at the first `ff aa`. The resend does not count as one of the three attempts used for silence, so a mouse that answers `ff aa` costs one extra write and read per poll. Source: OpenMouse-Project/mouse-protocol `src/drivers/asus/hid.ts` (lines 124-128, 243-255, 272-275: 40 ms, one resend, `ff aa` recognised in the first two bytes) at `fbb6b751` (AGPL-3.0, facts only); its `docs/asus-harpe-ace-mini.md` ("Sleep and refusals", marked captured) notes that a mouse coming out of idle often NAKs the request that woke it. Not tried on hardware in Halo.

### ASUS ROG Harpe II Ace / Harpe II Extreme

**Connection:** its own 2.4 GHz receiver (0B05:1AD0) or USB cable (0B05:1C69)

The same `12 07` battery command as the other ROG mice, from G-Helper (`app/Peripherals/Mouse/Models/HarpeIIAce.cs`, `AsusMouse.cs`), but on the receiver it goes to the collection `mi_02&col03` with report id 3, in a 64-byte packet: `03 12 07`, answered by `03 12 07 ..` with the battery in byte 5 and charging in byte 10 (hidapi keeps report id 3 in front). On the cable it is report id 0 on the vendor collection of interface 0. The receiver is shared with the Harpe II Extreme; as in G-Helper, "EXTREME" in the product name tells them apart. 0 without charging, `ff aa` and an all-zero reply give no level. **Confirmed on hardware** for the Harpe II Ace on its receiver (product name 'ROG SPEEDNOVA 8K RECEIVER'): `03 12 07 00 00 35 02 14 fd 0e 00 00 ..` read as 53 %, not charging. Bytes 8-9 look like the cell voltage in mV (`fd 0e` = 3837) and are not used. The cable id and the Harpe II Extreme are still untried

### ASUS ROG keyboards on their own dongle

**Connection:** the keyboard's own 2.4 GHz dongle - ROG Strix Scope RX TKL Wireless (and Deluxe) `0B05:1A07`, vendor collection `FF00:0001` (interface 1)

**Source:** G-Helper (seerge/g-helper), `app/Peripherals/Keyboard/AsusKeyboard.cs` (`ReadBattery`, `ParseBattery`) and `Models/StrixScopeRX.cs` (`StrixScopeRXTKLWireless`).

```
request   00 12 01          report id 0, power query, zeros up to 65 bytes
reply     12 01 .. .. .. <level> .. .. <charging>   (hidapi leaves out report id 0;
                            G-Helper counts with it: level byte 6, charging byte 9)
asleep    ff aa, or 12 01 with ff aa where the level goes: no reading
```

Only `12 01` is sent; G-Helper's other keyboard commands change settings. The cable id `1A05` has no battery in G-Helper and is not opened.

**Confirmed on hardware** on a Deluxe by its owner ([#693](https://github.com/HeyOkay/HaloBattery/issues/693)): `12 01 00 00 00 47 04 01 00 0a 47 81` read 71 %, not charging; on a wall charger through its USB cable, still on the dongle, `12 01 00 00 00 44 04 01 01 0a 44 61` read 68 % with the charging byte at 1, and the icon showed charging.

**More ROG keyboards on their own dongle or cable**, from qu1ncky/BatteryTray src/providers/devices/asus.rs @0d0cb99 (MIT)
(facts only; after G-Helper, OpenAzoth and rogctl): the same `00 12 01` request
on the `FF00:0001` collection (interface 1 there) of the Azoth cable `0b05:1a83`,
Azoth Extreme `1b3f`, Azoth Extreme SE `1cef`, Azoth X cable `1c24`, Falchion
receiver `193e` / cable `193c`, Falchion RX Low Profile `1b04`, Strix Scope II 96
Wireless `1aae` and its RX `1b78`. The level is at byte 5 after the echo, except
on the Falchion family (`193e`, `193c`, `1b04`), which keeps it at byte 10 (byte 5
is a 0..10 gauge on the first Falchion), as the OMNI receiver's Falchion RX row
already reads it; charging is byte 8 == 1. rogctl captured
`12 01 00 00 00 34 02 01 01 14 34 84 0f` on the Falchion RX Low Profile's cable:
52 %, charging. Each of these ids names one model, so its reading takes the name
and key that model has on the OMNI receiver: one icon on either connection. Both
are asked and a charging reading wins, as for the ROG mice. BatteryTray also lists the OMNI pair ids `1a85` and
`1c25` as USB ids; no source shows them enumerating, so they are not claimed.
Untested on hardware there and in Halo.

### ASUS ROG OMNI receiver (mice and keyboards)

**Connection:** ROG OMNI receiver (0B05:1ACE), vendor collections on interface 2

The receiver holds a mouse and a keyboard and names both in a pair list, which is what lets one icon follow a device between the receiver and its own cable:

    ff02:0001 report 1   01 a0 00 00 ...   pair list from byte 5: four bytes a slot,
                                           the device pid little-endian, 0 ends
    ff01:0003 report 3   03 12 07          the mouse; the reply is the `12 07` battery
                                           frame one byte later (level byte 5, charging 10)
    ff00:0002 report 2   02 12 01          the keyboard; battery in byte 6 (byte 11 on
                                           the Falchion family, where byte 6 is a 0..10
                                           gauge) and charging in byte 9

The keyboards are named from the pair list: Azoth, Azoth Extreme (and its SE),
**Azoth X** (`1c25`, #269), Strix Scope II 96 (and its RX), Falchion RX Low
Profile, and the **Strix Morph 96 Wireless** (`1cea`, #340) - the last on the
family's byte-6 layout. The reporter confirmed an accurate level on the
test build in #340 on 2026-11-05; the separate Maono microphone request remains open.
The Azoth X itself was confirmed on hardware in #269 with test build 2 (100%).

A reply of `ff aa` means the device does not know the command (a keyboard asleep on battery answers this), and an all-zero reply or a level of 0 without charging is standby: no reading rather than an empty battery. Ids absent from the pair list are skipped, as G-Helper does; the collections of one receiver are matched by the device instance in their path, so two receivers do not mix.

Confirmed on a Harpe Ace Mini and a Falchion RX Low Profile, and on a Keris II Ace and an Azoth by @comipa in [#231](https://github.com/HeyOkay/HaloBattery/issues/231).

### ASUS ROG Pelta

**Connection:** 2.4 GHz receiver (0B05:1B84)

The newer ROG headset generation, from G-Helper's `app/Peripherals/Headset` (`AsusHeadset.cs` / `Pelta.cs`; the model is confirmed by its users in [seerge/g-helper#5161](https://github.com/seerge/g-helper/issues/5161)). Unlike the mice it is read with output reports and the input queue: on the collection with a `0xFF00` usage, the packet `CC 12 07` (64 bytes; report id `0xCC` first) asks the battery and its reply echoes `12 07` in bytes 1-2 with the level in byte 6 (byte 5 is the sleep timer); a second packet `CC 12 08` answers charging with byte 5 == 1. `FF AA` in bytes 1-2 or 5-6 is a firmware NAK, and a reply without the echo is not read as a level. A charging query that gets no state (no reply, a NAK, or an echo without byte 5) leaves charging unknown rather than "not charging". When several `0xFF00` collections are listed, each is tried until one gives a level. The headset keeps its icon, without a level, when nothing answers. The packets, the collection rule and the offsets come from G-Helper. **Confirmed on hardware** by its owner on the 2.4 GHz receiver ([#678](https://github.com/HeyOkay/HaloBattery/issues/678)): the reply `cc 12 07 00 00 05 35 ...` read 53 %, and the icon showed charging with the cable in while the headset stayed on the receiver. No Armoury Crate was installed to compare the number against.

### ASUS ROG Delta II

**Connection:** 2.4 GHz receiver (0B05:1AFA; the Phantom Blade Zero edition receiver "ROG DELTA II-PBZ (2.4GHz)" is 0B05:1E6B). Each receiver gets its own icon: the standard receiver shows as "ROG Delta II", the Phantom Blade Zero receiver as "ROG Delta II Phantom Blade Zero". With both plugged in, each icon shows only its own receiver's reading, and a receiver whose headset doesn't answer keeps its icon without a level rather than taking the other one's.

Read with the ROG Pelta exchange above, on the receiver's interface-3 collection with usage page `0xFF00` (usage `0x0001` tried first); its other collections (`000C:0001`, `FF13:0001`, `000B:0005`) are never opened. Two sources describe it, and they differ on the level:

- BatteryHub ([krisgfx9/Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor) `src/drivers/rog.cpp`, GPL-3.0, protocol reference only) lists both receivers with exactly the Pelta packets on `FF00:0001`: `CC 12 07` with the level in byte 6, then `CC 12 08` with charging in byte 5. A Delta II owner wrote in that project's issue 231 that this code works on his headset.
- [erictsai168168/delta2-battery](https://github.com/erictsai168168/delta2-battery) (MIT, `docs/PROTOCOL.md`, observed on one 0B05:1AFA unit) reads 64-byte frames `CC 12 <field> 00 00 <value>`: field `09` is the battery percent in byte 5 (seen tracking the real level and rising while charging), field `08` is charging 0/1 in byte 5. Writing `CC 12 <field>` to the `FF00` collection makes the receiver answer in the same layout; the headset also pushes `00`/`08`/`09` frames by itself on connect and `08` when the charger is plugged in or out. No "headset off" report is known; no answer means not connected.

Both agree on `CC 12 08`. Halo therefore asks `CC 12 07` first, exactly as for the Pelta (the BatteryHub owner report), and only when that gives no level (no reply, a NAK, or a level byte outside 0-100 such as `FE`) asks `CC 12 09` and takes byte 5; then `CC 12 08` for charging. Replies with or without the leading `CC` report id are read, `FF AA` is a NAK, and pushed frames for another field are skipped while waiting for the echo. Diagnostics prints `[ASUS] ROG Delta II pid=1afa usage=ff00:0001` (`ROG Delta II Phantom Blade Zero pid=1e6b` for the other receiver), the `battery reply:` line for `07` and a `level field 09 reply:` line when the fallback was asked, so a report shows which field answered. Like the Pelta, the receiver keeps its icon without a level when nothing answers. Nothing else is ever sent. **Confirmed on hardware** in [#800](https://github.com/HeyOkay/HaloBattery/issues/800) on a `1AFA` receiver: the headset answered `CC 12 07` with `cc 12 07 00 00 05 2c …` (44 % in byte 6, so `09` was not needed) and `CC 12 08` with charging `01`, and the icon showed 44 % and charging. The reporter had no Armoury Crate to compare the level with, and the `1E6B` receiver is unverified.

### CHERRY MX 3.0S Wireless

**Connection:** 2.4 GHz receiver (`046A:00EA`) or USB cable (`046A:00E3`).

A 64-byte vendor channel on `FF1C:0092`. The frame is report id `0x04`, a
little-endian checksum of bytes 3-63, type `0x1A`, then payload `03 00 00 55`.
The reply keeps report id and type; byte 8 is the percentage and byte 9 is
non-zero while USB powered. From B1Chat/BatteryWatch (MIT), verified on a real
MX 3.0S through the dongle; the cable path is assumed. **Unverified in this app.**

### Corsair Dark Core RGB Pro SE

**Connection:** 2.4 GHz dongle (1B1C:1B7F)

The newer routed exchange that ckb-next calls "bragi" and OpenLinkHub "slipstream": 64-byte frames behind report id 0, route `0x09` asks the mouse behind the receiver (the receiver itself is `0x08`), command `0x02` "get property", property `0x0F` battery. The answer `01 02 00 <value:2 LE> ...` carries the level in tenths of a percent (`26 02` = 550 = 55 %). Frames that are not exactly that shape - the receiver's device records, its notices - are not levels. The M75 Wireless (`1B1C:1BDC`, the "SLIPSTREAM WIRELESS USB Receiver") answers the same exchange and is confirmed on hardware by @SpaceJesusCosmic in #301. The request and the answer were captured from the reporter's dongle in #56 and the exchange is confirmed on hardware: KKiruano's test build run showed the same level SignalRGB does. Because the answer echoes the command and not the property, a second app on the same dongle (iCUE, SignalRGB) can put an answer for another property on the channel; the provider asks twice and takes only two equal answers, waits in a time window (traffic frames end a read early) and holds a per-dongle budget. No charging state is reported. The wired id 1B1C:1B7E is left out.

The Scimitar Elite Wireless SE's receiver (`1B1C:2B00`, also "SLIPSTREAM WIRELESS USB Receiver", [#764](https://github.com/HeyOkay/HaloBattery/issues/764)) publishes the same `FF42:0001` (interface 1) / `FF42:0002` (interface 2) pair and gets the same route-`0x09` exchange. BatteryHub (`1f964ae1`, `src/drivers/corsair.cpp`) lists `2B00` with this unnumbered framing. Like the M65 receiver it is also asked the charge property `0x10` (`1` charging, `2` on battery). **Confirmed on hardware** by the [#764](https://github.com/HeyOkay/HaloBattery/issues/764#issuecomment-7701055574) reporter: the icon appears with a level (65 %), and it switches to charging as soon as the cable is plugged in. iCUE shows no percentage for this mouse, so the level couldn't be compared.

Charge state `3` (charged) of property `0x10`, for the Bragi mice and keyboards read through their receiver (the M65 receiver `1BA6` and the Scimitar Elite Wireless SE receiver `2B00` today), is shown as charging at the level read, which Halo draws as full at 100 %. Before, a `3` was skipped like an unrelated frame: the 3-second charge window ran out and the icon showed no charging. The state table (1 charging, 2 on battery, 3 charged) is ckb-next's Bragi battery enum as OpenMouse-Project/mouse-protocol decodes it (`src/corsair/bragi.ts`, `batteryState` and property `batteryStatus` = `0x10`, at `fbb6b751`, AGPL-3.0, facts only); OpenLinkHub's `stats.go` gives the same meaning for the wireless-v2 headsets above. No `3` has been seen on hardware here. The Virtuoso headsets on this exchange keep "charging unknown" for a `3`, since HeadsetControl only defines `1` for them; the M65 on its cable (`1BB5`) keeps showing a `3` as not charging, as the reader confirmed in #411 always has (the recorded Python tests pin it). Because the answer names no property, a late level answer of 1-3 tenths of a percent in the charge slot is the same frame as a state. So when the charge answer carries the same number as either of the read's two level answers, the level is kept and charging is left unknown (the row shows charging as not known, so no charging and no full); this applies to every reader on this exchange, the receivers as well as the M65 cable (`1BB5`) and the Virtuoso RGB Wireless XT cable (`0A62`, route `0x08`). A real state at exactly that level (for example "charging" at 1 tenth) reads as unknown too; a state that differs from both level answers keeps its meaning, also at a near-empty level. Replay tests pin both sides.

### Corsair M65 RGB Ultra Wireless

**Connection:** 2.4 GHz SLIPSTREAM receiver (`1B1C:1BA6`) or USB cable (`1B1C:1BB5`)

The receiver publishes the same `FF42:0001`/`FF42:0002` pair as the Dark Core dongle and answers the routed `0x09` battery property. While the mouse is charging on its cable it changes identity to `1B1C:1BB5` and the receiver stops answering. The cable identity publishes the same pair and uses target `0x08` for both the level (`00 08 02 0F`) and the charge property (`00 08 02 10`), as OpenLinkHub's `m65rgbultraWU` package does. The two identities share the `corsair:m65` icon; when both are present the cable reading, with its charge state, replaces the receiver's. The receiver is also asked property `0x10` (it answered state 2, on battery, in #411), so the charging ring comes from the cable identity. Both identities answered on `FF42:0001` only, so the M65 is asked there and on no other collection, and the cable is asked on target `0x08` only: OpenLinkHub sends nothing to `0x09` on the cable, and in #411 that fallback only got the error `01 02 06`.

**Confirmed on hardware** in #411: test build 5 read 83-84 % while charging, which the reporter's iCUE showed as 85 %, and about 55 % unplugged. The cable's percentage rising while charging is real, not a stale or fixed value. The cable identity is preferred when it answers; the receiver is skipped while the cable owns the mouse. The receiver's own level is used when the cable is absent.

### Corsair Bragi receivers, cables and paired devices

**Connection:** Slipstream receivers `1B1C:1B81`, `1B65`, `1B66`, `1B62`, `1B94`; the devices on their own USB cable `1B1C:1B80`, `1B4C`, `2B32`, `1B5E`, `2B2E`, `1B98`, `1BD6`, `1BF1`, `2B08`, `1BF2`, `1BDB`, `2B22`, `1BB8`, `1BB2`, `1B6E`, `1BAB`, `1BB6`, `1BD3`, `2B02`, `2B10`, `2B11`, `2B23`, `2B04`; extra slots of the multi-device receivers `1BA6`, `1BDC`, `2B00`

Source: qu1ncky/BatteryTray src/providers/devices/corsair.rs @0d0cb99 (MIT), facts only (ids, models, property numbers, reply layout); its own notes credit ckb-next, OpenLinkHub, OpenRGB, Wireless-Device-Battery-Monitor (frames captured on Windows from `2B00` and `1BDC`) and BatteryWatch (the K57 RGB Wireless behind `1B62`). Nothing here has been tested on hardware by either project.

The same unnumbered `FF42:0001` exchange as the Dark Core RGB Pro SE above, described as targets and slots: a request `00 TT 02 PP` reads property `PP` of target `TT`, where `08` is the receiver itself (or a device on its own cable) and `08 + n` the device in the receiver's slot `n` (1-7; the route `09` used above is slot 1). The reply is `SS 02 ST <value:4 LE>`: `SS` is the slot that answers (`00` from the receiver or a cable device; the target's address in that place is accepted too), `ST` is `00` for a value and non-zero (e.g. `05`) when the target has no such property. Properties: `0F` level in tenths of a percent, `10` charge state (`1` charging, `2` on battery, `3` charged), `12` the device's own product id (the id it has on its cable), and `36`, asked of the receiver, the bitmap of the slots linked now (bit `n` = slot `n`). A device that is off doesn't answer its slot at all. Because the reply names no property and iCUE shares the channel, each of these new reads counts only when two reads in a row agree (levels within one percent), up to three reads of about 500 ms each.

- **One-device receivers.** `1B81` Dark Core RGB Pro, `1B65` Harpoon RGB Wireless, `1B66` Ironclaw RGB Wireless, `1B62` K57 RGB Wireless (keyboard) and `1B94` Katar Pro Wireless are read exactly like `1B7F`: slot 1 only, the level asked twice, then the charge property `10` (`1` charging, `2` on battery). The Katar Pro runs on AA cells and is not asked `10`.
- **Devices on their cable** are asked target `08` and answer as slot `00`: level, then the charge state; state `1` and `3` show charging, `3` also as full. A flat 100 % on the cable is shown as a level only when the state is `3`: the Ironclaw RGB Wireless reports 100 % on its cable whatever its charge (OpenLinkHub issue 569, as BatteryTray cites it); otherwise the icon shows no level (with "charging" when the state is `1`). Each cable id has its own icon (`corsair:<pid>`), separate from any receiver: nothing ties a cable to one receiver's device, so no handoff is assumed. The M65's first cable id `1BB5` keeps its confirmed route and shared icon (section above). The Dark Core RGB Pro SE's cable `1B7E` stays left out.
- **Multi-device Slipstream receivers** (`1BA6`, `1BDC`, `2B00`). Slot 1 is asked first, exactly as before (route `09`, level twice, then charge where the receiver had it), and keeps the receiver's icon key, so its history stays. After that, on the same handle: slot 1 is asked its product id (`09 12`), the receiver its linked-slot bitmap (`08 36`), and every slot 2-7 the bitmap lists, or that answered at the last poll, its level, charge state and product id. Slot 1 is then named after its device's product id (an M65 behind the M75's receiver shows as "Corsair M65 RGB Ultra Wireless"; before, a `1BDC` always showed "M75 Wireless" and a `2B00` "Scimitar Elite Wireless SE"); an unknown id keeps the receiver's name. A device in slots 2-7 gets its own icon `corsair:<receiver pid>:slot<n>`, named after its product id or "Corsair wireless device" when the id is not in the table. It is shown only with two agreeing levels and a product id. Every answering slot's product id is read again at every poll, because iCUE can put another device in a slot between two polls and the new one answers its level just like the old one: a first read that matches the id from the last poll confirms it (one extra exchange per slot, answered within milliseconds by a device that is on), any other id needs two agreeing reads again, and a slot whose id doesn't settle gets no icon (slot 1 falls back to the receiver's name) rather than the previous device's name. A slot that answered at the last poll but not now gets no icon and is not asked again until the bitmap lists it. Without a bitmap answer and with nothing remembered only slot 1 is asked (BatteryTray asks slots 1-3 then; this reader stays narrower). These reads have their own budget of 4 s per receiver, and a silent slot costs one 500 ms wait. Product ids name the models of BatteryTray's table: the cable ids above plus `1BB5` (M65 RGB Ultra), `1B7E` (Dark Core RGB Pro SE) and `1BFB` (M55 Wireless). Before this change only slot 1 was read; the extra reads on the confirmed receivers are read-only property gets, still **unverified** on hardware.

### G-Wolves HSK Pro ACE and the other models with a receiver of their own

The complete current model and transport tables for this and the 8K family are
in the [G-Wolves protocol definition](../src/HaloBattery.Core/Providers/Definitions/gwolves.json).

**Connection:** the model's own receiver (e.g. 33E4:5803 for the HSK Pro ACE, #105) or USB cable

HSK Pro / Plus / Lite, HSK Plus ACE, HTX, HTX ACE, HTX Mini, HTS Plus, HTS Plus ACE, HTS Ultra, HTR, HTR Pro, HT-S2, HT-S2 Pro, Fenrir, Fenrir Max, VUK; HTM Plus, HSK Pro 2.0, HTXU, Fenrir Pro. The ids and the exchange per model come from G-Wolves' web driver list (mouse.xyz, `Config/env-models.json`). Models with "IsNewProtocol" 0 use the web driver's getOldBattery: feature report `00 02 8f 01` (00 on the cable), reply `a1 02 8f .. <charging> <battery %>`; the others use the exchange of the 8K receiver below. Same 64-byte feature report collection; receiver and cable of one model share an icon. **Unverified** - no such mouse was on hand

The HT-S ACE (cable `33E4:001A`, receiver `33E4:00AA`) uses the same old exchange (`02 8F` with the receiver flag, reply byte 4 charging and byte 5 level, after the `a1 02 8f` header) and has a group of its own in the definition, cable and receiver sharing one icon like the models above. Source: OpenMouse-Project/mouse-protocol at `fbb6b751` (`src/drivers/gwolves/products.ts`, `xvi-hid.ts`; AGPL-3.0, facts only), where both ids are marked as checked on hardware. **Unverified in this app.**

### G-Wolves WARG, HTS Plus (Pro), HTXU, Lycan, Fenrir Pro / Asym, HTX Mini

**Connection:** 8K receiver or USB cable

The same feature report exchange as the WLmouse mice (`00 00 02 02 00 83` out, `a1 ... 83 <charging> <battery%>` back), which G-Wolves' web driver mouse.xyz uses where the device exposes a collection with a 64-byte feature report. The request goes only to such a collection, as Windows reports it (HidP_GetCaps), the way the web driver chooses it; a receiver or cable without one is never sent this exchange. A sleeping mouse keeps its last value on a greyed icon. **Unverified** on any such collection - no G-Wolves mouse that exposes one was on hand. The 8K receiver below has none and uses a different, confirmed read

The 8K receiver itself (`33E4:3854`) has no collection with a 64-byte feature report, so the exchange above sends nothing to it. The receiver is read instead with the 17-byte Compx power query of the [Pulsar / ATK / VXE section](#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) on its `ff02:0002` collection. That comes from the WARG owner's own read-only probe: `08 04 00 … 49` was answered by `08 04 00 00 00 02 50 00 0f ad 00 … 3b`, which is 80 %, not charging, 4013 mV. The icon is named "G-Wolves mouse (8K receiver)" because the receiver serves several G-Wolves models. **Confirmed on hardware** with a WARG on this receiver ([#82](https://github.com/HeyOkay/HaloBattery/issues/82#issuecomment-7681644362)): the level matched mouse.xyz. The cable and the other models are still unverified.

The cables of the models behind that receiver (G-Wolves' "XVI 0" generation: HTX Ultra `5618`/`5619`, HTS Plus Pro `5219`, HTS Plus `5418`/`5419`, Lycan `4718`/`4719`, Fenrir Pro `3619`, Fenrir Asym `3519`, HTX Mini `2719`, WARG `4219`, HTX Mini Asym `2619`) are also asked with that 17-byte Compx query, on their own `ff02:0002` collection, each under its own icon. OpenMouse-Project/mouse-protocol at `fbb6b751` (`src/drivers/gwolves/products.ts` and `hid.ts`, AGPL-3.0, facts only) reads this generation with report `08`, command `04` on a page-`ff02` collection with 16-byte input and output reports, the same `0x55` checksum, level in byte 6 and charging in byte 7 (after the report id), and lists the HTX Ultra cable `5618` as read on hardware; the other cables come from mouse.xyz's model list there. These ids are still bound to the 64-byte feature exchange above as well, which sends nothing to a cable without such a collection; for these ids the Compx reader in turn asks only an `ff02:0002` collection that can take the 17-byte frame and never falls back to another one. A cable that exposed both would show two icons; no capture shows such a cable. The cables are not folded into the receiver's icon (the receiver serves many models and no handoff was observed). BatteryHub's `1619` and `2119` cables are not in OpenMouse's list and stay on the feature exchange only. **Unverified in this app.**

### Hitscan Hyperlight

**Connection:** 2.4 GHz receiver (3770:0200) or USB cable (3770:0100)

The same 17-byte frames as the Pulsar / ATK / VXE row, on the vendor collection `ff02:0002`: [sopparus/hitscan-battery](https://github.com/sopparus/hitscan-battery) mapped them from USB captures of Hitscan Utility 1.0.2 (command 0x04, level in byte 6, charging in byte 7, millivolts in bytes 8-9) and reads them on Linux. Note the vendor application's own battery indicator is broken - it showed 100 % while the device answered 75 - so the raw byte is the truth. **Unverified** here: no Hyperlight was on hand, [so #105's reporter confirming the level](https://github.com/HeyOkay/HaloBattery/issues/105) would settle it

### HyperX Pulsefire Haste Wireless (original)

**Connection:** 2.4 GHz receiver `03F0:028E` or USB cable `03F0:048E`, vendor
collection `ff00:0001` on interface 2, 65-byte unnumbered reports.

This is a different protocol from the Haste 2 (see the NGENUITY section above).
The only command sent is GET_BATTERY, an output report `00 51` on report id 0.
The reply echoes `51`, carries the percentage in byte 4 and the state in byte 5
(0 discharging, 1 charging, 2 charged on the cable). A level of 0 or 0xFF means
unavailable - typically wired mode - and is shown as an unknown level rather
than 0 %. Sources: BatteryHub 1.1.2 `src/drivers/hyperx.cpp` (`HasteOriginal`,
from OpenMouse-Project/mouse-protocol and open-pulsefire-haste); BatteryHub
tested both ids on hardware at 100 %. **Unverified in Halo Battery.**

### HyperX Pulsefire Haste 2 Wireless (NGENUITY protocol)

**Connection:** 2.4 GHz dongle (03F0:0D97 and 03F0:0F98), vendor collection on interface 2 with usage page 0xFF00, 64-byte packets

NGENUITY's "universal" HID protocol, from [PMarinov1994/ngenuity-linux-cli](https://github.com/PMarinov1994/ngenuity-linux-cli), reverse engineered from NGENUITY 3.1.0's communication hub and confirmed on a Pulsefire Haste 2 Wireless:

    request   50 02                 report id = command byte, then the sub-command, zero padded to 64
    reply     51 02                 id = command + 1, byte 1 = sub-command
              [2]    level 0..100
              [3]    charge status: 0 not charging, 1 charging, 2 full, 3 charger error, FF unknown
              [4..5] temperature, i16 LE (degrees C)
              [6..7] voltage, u16 LE (mV)
              [8]    gauge chip type, [9] charger chip type
    link      52 01 -> 53 01 <connected>, 0 = asleep or off

Packets are paced at least 10 ms apart, as NGENUITY does. A full battery on the charger (status 2) counts as charging; a charger error and an unknown status still show the level but suppress the charging state and its alerts. A sleeping mouse keeps its last reading greyed for a while, the way the Finalmouse provider does.

Claimed from [#304](https://github.com/HeyOkay/HaloBattery/issues/304)'s collection list - `03F0:0D97` publishes exactly `ff00:0001` on interface 2 - and the reference project's dongle is `03F0:0F98`, while `0x0D97` appears in the device-information reply of that hardware. **Unverified on this app's side** until the reporter runs the test build.

OpenMouse-Project/mouse-protocol `docs/hyperx-pulsefire-haste-2-s.md` @fbb6b751 (AGPL-3.0) lists `03F0:0D97` as the Haste 2 Wireless **on its USB-C cable** (`bcdDevice` 0x1114) and says `52 01` answers `0` there, so it skips the link query on the cable. If that holds, the link step above hides the cable's reading (an answer of 0 means asleep here). Not changed: the id came from #304's own collection list, and the golden and transport tests pin the link-then-battery flow for it; a Diagnostics file from the cable would settle it.

### HyperX Pulsefire Haste 2 S (NGENUITY protocol on FF90)

**Connection:** 2.4 GHz receiver `03F0:0BB8` and the mouse on its USB-C cable `03F0:0AB8`, both on a vendor collection with usage page `0xFF90` and usage `0xFF00` (numbered 64-byte reports).

Source: OpenMouse-Project/mouse-protocol `src/hyperx/universal.ts` and `docs/hyperx-pulsefire-haste-2-s.md` @fbb6b751 (AGPL-3.0, facts only; Halo's definition is its own). The Haste 2 S speaks the same NGENUITY "universal" protocol as the Haste 2 Wireless above - `50 02` answered by `51 02 <level> <charge status> <temperature> <mV>`, `52 01` answered by `53 01 <connected>` - and OpenMouse marks both ids verified on hardware: battery level, charge status, temperature and millivolts read through the receiver (a real reply is `51 02 2f 00 1c 00 e8 0e ...`, 47 %, 3816 mV), and level and charging readable on the cable. Only the usage page differs, so the ids join [`hyperx_ngenuity.json`](../src/HaloBattery.Core/Providers/Definitions/hyperx_ngenuity.json) as two groups filtered on `FF90:FF00`. The receiver asks the link first, as for the other NGENUITY dongles; on the cable `52 01` answers `0`, so the cable is asked for the battery only. Each id has its own key and icon. **Unverified in Halo.**

### IO Aurora

**Connection:** the receiver `3554:fb08` (product `IO Aurora Receiver`), or the mouse on its charging cable as `3554:fb09` (product `IO Aurora`, without "Receiver").

The receiver exposes the CompX control collection `ff02:0002` on interface 1. Its battery query is the shared CompX report-8 protocol: a 17-byte output report `08 04 ... <checksum>` with the level at byte 6 and the power/cable flag at byte 7, read back as a 17-byte input report (with a feature-report fallback). The request is read-only; settings and firmware commands are never sent.

The protocol is shared with the Lamzu Thorn/Atlantis family and is taken from the open-source `lavandiI/lamzu-battery` implementation.

Pinned source: [CompX request and parser, lines 7-14 and 65-121](https://github.com/lavandiI/lamzu-battery/blob/ef51ad02a875bd386f7ba22e4e91bfc98d41fe87/src/protocol/compx.rs#L7),
[request-before-read and feature fallback, lines 125-158](https://github.com/lavandiI/lamzu-battery/blob/ef51ad02a875bd386f7ba22e4e91bfc98d41fe87/src/hid.rs#L125),
and [power states, lines 77-85](https://github.com/lavandiI/lamzu-battery/blob/ef51ad02a875bd386f7ba22e4e91bfc98d41fe87/src/protocol/mod.rs#L77).
The owner's [charging inventory](https://github.com/user-attachments/files/35143662/diagnostics-charging.txt)
at lines 84-99 proves interface 1, `ff02:0002` for both `fb08` and `fb09`, with
product strings `IO Aurora Receiver` and `IO Aurora` respectively. Only these
exact VID/PID/product/collection combinations are queried; other collections are
never tried as a fallback. Multiple matching endpoints remain ambiguous.

The cable is preferred while present. Old queued input is discarded until the
queue is empty before a new request; a queue that will not drain is not queried.
An incomplete/refused write cannot refresh the cached sample. Opened native
handles provide immutable cached input/output/feature capacities: the 17-byte
request is padded by the transport and must complete to the full output capacity.
No additional caps probe is opened. Legacy HIDAPI must complete exactly 17 bytes.
The source's feature read is tried only after an accepted request; native feature
buffers use the cached capacity; a short optional feature capacity disables only the fallback, not the
primary interrupt query. Failed reads keep the previous sample greyed,
without updating its timestamp. Power state 3 keeps the percentage with charging
unknown; states above 3 and malformed frames are refused. Shared CompX/LAMZU
protocol code and its existing normal behavior are unchanged.
These collection/freshness/capacity safeguards have offline fake-device and
mocked-native-transport coverage; they have not been retested on the owner's
hardware after the review fixes.

While the mouse charges from a PC USB port it leaves the receiver and comes back as `3554:fb09`; the same query there carries the charging flag, and that is what draws the charging ring. A wall adapter never shows a state, because the mouse has no USB link to read then.

**Confirmed on hardware** ([#493](https://github.com/HeyOkay/HaloBattery/issues/493)): the reporter compared the level against IO Hub (the vendor app) and confirmed that the charging ring appears while the mouse is on the PC cable and clears when it is unplugged.

### MonsGeek FUN60 Pro

**Connection:** `3151:5026` receiver, interface 2, `FFFF:0002`.

MonsGeek Driver v4's `resources/app/dist/js/index.bc699543.js`,
`___dongleCheck24GStatusByF7`, defines feature report ID zero plus payload `f7`
and zero padding. Payload byte 1 is the keyboard level; payload byte 3 is its
link byte, zero while the keyboard is online (the driver reads
`isOnline: n[3] === 0`; payload byte 4 is the same for the mouse); payload
byte 6 distinguishes keyboard (`1`), mouse (`2`) and both (`3`). Only online
keyboard-containing replies may publish a current keyboard level. A mouse-only frame or a disconnected keyboard cannot refresh its history;
the last confirmed value is retained greyed for the existing cache interval.
The original reading was confirmed by the reporter. The online check follows
the driver's polarity, which a real ROYUAN receiver reply with its keyboard in
use also shows (`00 64 00 00 01 01 01` after the report id, #372); it sends no
new hardware commands.

The same reply also holds the receiver's mouse slot. A mouse paired to the `5026` or `5006`
receiver gets its own row (`monsgeek:<pid>:mouse`). That row is read from the last reply of one
receiver and follows the slot rules in
[Rongyuan 2.4 GHz receivers](#rongyuan-24-ghz-receivers-keyboard-and-mouse-slots). With two
receivers of the same id plugged in, the row belongs to the one it was last read from while that one
is listed, otherwise to the first one listed; a mouse level in the other receiver's reply is not
shown, so a level, the receiver it is kept for and the row's name always come from the same
receiver. The keyboard row comes from the first receiver that answers the keyboard read; when that
is not the receiver holding the mouse row, the holder is still asked in the same poll (one more
receiver query, up to three exchanges when its keyboard doesn't answer; its keyboard level
is unused), so its mouse stays live. With no kept mouse nothing more is
sent. The keyboard row, its key, the request and the three attempts are unchanged. Unverified:
no mouse has been seen on these receivers.

### ROYUAN 2.4 GHz keyboards (3151:4011)

**Connection:** `3151:4011` receiver ("2.4G Wireless Keyboard"), interface 2, `FFFF:0002`.
The same request is also sent to the `3151:5038` receiver, which has the same collections
(interface 2 `FFFF:0002`, a 64-byte feature report with report id 0). Source: EPOMAKER Driver
v4 3.2.22 lists `3151:5038` as a `dongle` on that collection, and its
`___dongleCheck24GStatusByF7` sends `F7` and reads the keyboard level at byte 1, the device
type at byte 6 and online at byte 3 - the layout below. Read on one unit: level 80%.
Each receiver id is a separate keyboard with its own key and cached level, and its own
cable id: `3151:4015` for the `4011` receiver and `3151:5030` for `5038`. With an Epomaker
G84 HE switched to wired mode, `3151:5030` ("G84 HE") appeared next to the `5038` receiver;
EPOMAKER Driver v4 lists `3151:5030` as "G84 HE" (company EPOMAKER). As for the TH80, the
cable id is the only charging signal: the `F7` status carries no charging field, and
neither does that driver's 2.4 GHz status.

The level byte is trustworthy only while the keyboard is awake on 2.4 GHz and not charging:
on one G84 HE it read 43-46% against 45% shown for the same cell over Bluetooth on a Mac.
Asleep, the receiver repeats its last byte (`[3]` is 1); while charging the cell voltage
reads high (45% became 63% as soon as a charger was connected, and 71% back to 54% when
it was removed: about 17 points either way at that level) and a wired keyboard is offline
to the receiver. The jump is not used to infer charging: near a full charge it shrinks,
and no source documents it. So the level is not shown while the `5038` keyboard is on its
`5030` cable, only the charging state. The official driver does not read the level in wired
mode at all; it sets it to 100. The `4011` receiver keeps its existing behaviour on the
`4015` cable and still shows the level; the same charging inflation is expected there, so a
TH80 reading a few points high while it charges is the cell voltage, not a fault.

The receiver answers a status request itself, so a keyboard's level is read without
relaying anything to the keyboard. [`dniminenn/sharkfin`](https://github.com/dniminenn/sharkfin)
documents the exchange in `docs/PROTOCOL.md` and measured it on this receiver id with a
paired keyboard: a 64-byte feature report (report id 0) on `FFFF:0002`, request `F7` with
a bit7 checksum (`FF - sum`) at payload byte 7. The reply carries the keyboard level at
payload byte 1, the keyboard link byte at 3 (zero while online - the polarity the
MonsGeek driver reads too), and the device type at 6 (1 keyboard, 2 mouse, 3 both). A
level of zero is the receiver answering before the keyboard has reported, not a reading.
The status has no usable charging field: `krisgfx9/Wireless-Device-Battery-Monitor` measured
this dongle reporting "charging" with no cable attached, so it is not trusted. The charging
signal used here is the keyboard itself: when switched to wired mode (Fn+5) with a USB-C **data** cable in, it enumerates as
`3151:4015` ("EPOMAKER TH80 ISO") while the receiver reports the keyboard offline with its
cached level, and that presence is shown as charging. A wall charger cannot be seen from
the PC at all. Confirmed on hardware with test build 2: wired mode showed 74 % and
charging, while the wireless replies with and without a wall charger were identical
except for the level byte itself (`4c` -> `59`), so the status carries no charger state
there. A cable connected while the keyboard stays in 2.4 GHz mode is not part of that
confirmed signal. Only the receiver id and collection are claimed, and the request is
read-only. sharkfin is GPL-3.0 and is used as the protocol reference only; no code is
taken from it. Reported on an Epomaker TH80 ISO in
[#560](https://github.com/HeyOkay/HaloBattery/issues/560): test build 1 read 73 % against
the vendor app's coarse 70 % band. The same receiver ships with other ROYUAN-built
boards, so the icon names the receiver family.

The same reply also holds the receiver's mouse slot. A mouse paired to the `4011` or `5038`
receiver gets its own row (`royuan:<pid>:mouse`), read from the same reply under the slot rules in
[Rongyuan 2.4 GHz receivers](#rongyuan-24-ghz-receivers-keyboard-and-mouse-slots). With two
receivers of the same id, the mouse row is read only from one receiver's own reply, picked as in
the MonsGeek section above, and its holder is asked in every poll as described there. The keyboard
row, its key, its cable handling, the request and the
three attempts are unchanged. Unverified: no mouse has been seen on these receivers.

### Inphic and Attack Shark mice (1D57 receivers)

**Connection:** the model's own 2.4 GHz dongle — `1d57:fa65` (Inphic In9 Pro) or `1d57:fa60` (Attack Shark X11, R1, X3 Max)

The mouse announces its level and charging state by itself; nothing is ever written to it. The frames were decoded from INPHIC HUB, the vendor's own Windows app, which opens the status collection `000a:0000` with hidapi (and keeps `ff00:0001` for its writes). Windows hands the report id back first:

    standard frame    03 <model> 40 <sub> <level>
    X6/R1 generation  03 10 40 <state> <level/10>

`<sub>` is `0x01` for a level, `0x02` for full (shown as 100 %) and `0x03` for charging. A frame carrying only the charging state keeps the last level on screen, as in the vendor app; a level outside 1..100 is refused. On the X3 Max `0x02` is its cable state rather than a full battery — a 67 % unit sent it a minute after plugging in — so the last level stays and the icon shows charging. On the R1 (`0x10`), `03 10 40 03 07` was recorded while charging at 70% over 2.4 GHz ([RichBrokie's capture and hardware test, #567](https://github.com/HeyOkay/HaloBattery/pull/567)). `03 10 40 01 08` reported 80% on battery. Both frames carry the level in steps of ten. The dongle's config ACK (`03 10 50 ...`) and DPI-button report (`03 10 10 ...`) share the shape and are rejected by the `0x40` command check.

Model codes: `0x95 / 0x90 / 0x93 / 0x99` on the Inphic In9 Pro and `0x3F` on the Delux M900 Pro (see [Delux M900 Pro and VGN N75 PRO](#delux-m900-pro-and-vgn-n75-pro)) on `fa65`, `0x55` and `0x07` (X11), `0x4E` (X3 Max), `0x41` (Inphic IN6), `0x0E` (Attack Shark G3 Pro) and `0x10` (X6/R1) on the `fa60` receivers. Each receiver is read only for the codes proven on it. Frames arrive every couple of seconds; a poll that misses one keeps the last level, greys it out after a while, then drops the icon — a value is never invented.

Sources: INPHIC HUB's own parse (the vendor app the reporter linked in [#160](https://github.com/HeyOkay/HaloBattery/issues/160)); [blak0p/attack-shark-linux](https://github.com/blak0p/attack-shark-linux) (`docs/protocol-x6.md`, validated live on the dongle, MIT) for the X6/R1 shape. **Confirmed on hardware**: In9 Pro ([#160](https://github.com/HeyOkay/HaloBattery/issues/160), including the charging state), X11 ([#163](https://github.com/HeyOkay/HaloBattery/issues/163); the `0x07` revision in [#646](https://github.com/HeyOkay/HaloBattery/issues/646), `03 07 40 01 5f` = 95 %) and R1 ([#69](https://github.com/HeyOkay/HaloBattery/issues/69), `03 10 40 01 09` = 90 %); the X3 Max's 30 % frame was caught in its reporter's diagnostics ([#228](https://github.com/HeyOkay/HaloBattery/issues/228)). The Inphic IN6's `03 41 40 01 30` = 48 % (INPHIC HUB showed 48 %) was caught by its owner's read-only probe of `000a:0000` on its `fa60` receiver (manufacturer string `Beken`) in [#691](https://github.com/HeyOkay/HaloBattery/issues/691), and its owner's run of test build 1 showed it in the tray as it fell from 76 % to 67 %. With the charging cable in, the IN6's receiver leaves the system and the mouse enumerates as `1d57:fa41` ("USB Gaming Mouse", also `Beken`), announcing the same frame on the same `000a:0000` collection: `03 41 40 03 3b` while charging, caught by the same owner. Halo reads `fa41` for model `0x41` only and shows it on the receiver's icon, so the last level stays on screen, marked charging, while the cable is in; the charging frame's last byte is not taken as a level, as in the vendor app (the owner saw 56 % in it while charging and 68 % once unplugged; INPHIC HUB shows only "charging" with no number). Test build 2 was confirmed by the same owner running this reader directly: level on the receiver, one icon marked charging with the cable in, and the mark cleared when it came out. On that PC the receiver stays listed with the cable in but goes silent, so the icon is named from the model whose reading it shows: the IN6 reading carried over from `fa41` keeps the IN6's name (it used to fall back to the receiver's generic name from the second poll on). `fa60` also carries the other models, so `fa41` joins the receiver's icon only while the receiver's frames are model `0x41` (or it has sent none); next to an X11, R1 or X3 Max on `fa60` the wired IN6 gets an icon of its own, and on `fa60` a kept level is reused only for the model that sent it. The receiver's model counts only while the receiver is plugged in: after an X11's `fa60` is unplugged, the wired IN6 uses the `fa60` icon again, and the X11's kept level is not shown for it. **Attack Shark G3 Pro (`0x0E`):** hardware-verified on `1d57:fa60` (`03 0e 40 01 64` every 4.0 s on `000a:0000`, so `(0xfa60, 0x0e)` accepts a single frame without waiting for two in a row) and on its USB cable `1d57:212c` (`Beken` `"G3PRO Mouse"`, `03 0e 40 03 64` while charging and `03 0e 40 02 64` once full, every ~2.0 s on `000a:0000`, while the `fa60` receiver remains listed and goes silent). Once `fa60` is known to be serving an active G3 Pro, its listen window extends to 18 reads (~4.5 s) to catch the 4.0 s broadcasts without grey-outs, dropping back to 5 reads while `212c` is connected or after 300 s of silence. `212c` is read with a 12-read (~3 s) listen window for model `0x0e` only, folds onto the `fa60` icon just like `fa41` (unless another `fa60` cable such as `fa41` is connected while `fa60` is silent or absent), and reads both `03 0e 40 03 64` (charging) and `03 0e 40 02 64` (once full) as level-less charging so the last wireless level stays on screen without taking the frozen cable level byte.

### LAMZU Maya X

**Connection:** 8K dongle (373E:001E) or USB cable (373E:001C)

The same feature report exchange as the WLmouse and G-Wolves mice (`00 00 02 02 00 83` out, `a1 00 02 02 00 83 <charging> <battery %>` back), on the vendor collection `ffff:0000` of interface 2 only; protocol from Sheroune/lamzu-battery-monitory (MIT). Confirmed on a Maya X on its 8K dongle

### LAMZU Orbital 8K Dongle (LM20 mice)

**Connection:** 8K receiver (`37B0:0048`, "LAMZU Orbital 8K Dongle") or USB cable (`37B0:0044`, `0050`, `0052`, `0056`, `0058`, `005A`)

LAMZU's own web driver (`www.xvalleyinno.top/LAMZU`, `Config/env-models.json`) lists `37B0:0048` as the 4K/8K receiver of every LM20 model: Maya X, Maya M, Maya, Orcus V2, LX11 and Inca V2 (LM20), with their own cable ids (Maya X `0044`, Maya M `0052`, Maya `0050`, Orcus V2 `0056`, LX11 `0058`, Inca V2 `005A`). The reporter's receiver in [#766](https://github.com/HeyOkay/HaloBattery/issues/766) has the Maya X's layout (`ffff:0000` on interface 2; interface 1 also carries `ffa0:0001` and `ffff:0001`, which are not used). That driver is the same Aurora web driver as WL MOUSE HUB, so the receiver gets the Maya X feature exchange above (`00 00 02 02 00 83` out, `a1 00 02 02 00 83 <charging> <battery %>` back) on interface 2 only, under its own name and icon (`lamzu:37b00048`) because it can't tell which LM20 mouse is paired. **Confirmed on hardware** on the receiver by the [#766](https://github.com/HeyOkay/HaloBattery/issues/766#issuecomment-7706052222) reporter with a Maya X V2: the level is close to LAMZU's driver. With the cable in, that mouse also enumerates as `37B0:0044` ("LAMZU Maya X V2", the same `ffff:0000` on interface 2) and the dongle stops answering. Each cable id is read with the same exchange under its own icon (`lamzu:37b0<id>`, e.g. `lamzu:37b00044`), with charging from the reply, and the dongle is always asked too. No pairing query is known for this receiver (the `8B` query of the [shared LAMZU receivers](#lamzu-aurora-mice-and-shared-receivers-batterytray) has never been sent to it), so a cable joins the dongle's icon only on that observed handoff, tracked by each device's HID path: the dongle was answering, then the cable appeared in the poll in which the dongle went silent or in the next one, and it was the only cable to do so. A newly plugged cable is evidence of a handoff, not proof of pairing: a different LM20 mouse plugged in by cable just as the dongle's mouse falls asleep would also be shown on the dongle's icon. A cable that was already plugged in while the dongle answered is another mouse: it keeps its own icon when the dongle later goes silent, and the dongle's icon keeps its own greyed reading. A cable also keeps its own icon once the dongle answers next to it, when it appears two or more polls after the dongle went silent (so a mouse that was already asleep on the dongle before its cable went in gets two icons), when the dongle is unplugged or never answered, and when two cables appear together. Every cable enumerated in that window counts, also one that hasn't answered yet: if one answers first and the other only a poll later, neither takes the dongle's icon. When a cable moves onto or off the dongle's icon, its reading is not left behind greyed on the icon it left. **Confirmed on hardware** on the cable by the same reporter with [test build 2](https://github.com/HeyOkay/HaloBattery/issues/766#issuecomment-7710067758): the icon shows charging about a minute after the cable goes in and goes back to normal on the dongle, on one icon throughout. The other LM20 cable ids come from the model table and are unverified. A reply from another exchange is written to the diagnostics once per poll. The other `37B0` ids are read under their own icons ([LAMZU Aurora mice](#lamzu-aurora-mice-and-shared-receivers-batterytray)), and the LAMZU Tachi (`37B0:000C`) keeps its own held reader.

### LAMZU Aurora mice and shared receivers (BatteryTray)

**Connection:** 2.4 GHz receiver or USB cable, `ffff:0000` on interface 2.

The other `37B0` ids of LAMZU's model table take the same Aurora `0x83` feature exchange as the
[Orbital dongle](#lamzu-orbital-8k-dongle-lm20-mice) (`00 00 02 02 00 83` out,
`a1 00 02 02 00 83 <charging> <battery %>` back). Source: `qu1ncky/BatteryTray
src/providers/devices/compx_page.rs @0d0cb99 (MIT)`, facts only; untested there and in Halo.

- Maya X receiver `003B`, cable `003A`; Maya X V2 cable `001F`; Tachi Lite `001E` / cable `001C`;
  Inca `000F`, `0010` / cable `0009`; Maya `0013`, `0015` / cables `0011`, `003C`; Maya M cable
  `002C`; Paro `000D`, `000E` / cable `0007`; Thorn `0019`, `001B` / cable `0017`; Thorn V2 `0023`,
  `0032` / cables `0021`, `0030`, `0040`; Atlantis OG Champion `0027` / cable `0025`; Atlantis Mini
  `002B`, `002A` / cable `0028`; Orcus cable `0042`; Mini `0054` / cable `0046`.
- Shared receivers sold with several models: `0001` (8K), `0003` (1K), `002E` and `0036`, named
  "LAMZU mouse (... receiver)".

Each id has its own icon (`lamzu:37b0<pid>`) and its own five-minute asleep hold. None takes part
in the Orbital handoff, and no cable joins a receiver's icon, because no handoff has been observed
for them.

**Which mouse a shared receiver holds.** After a level answer, the `0001` and `0003` receivers are
asked page `00` command `8B` with target `01` (the receiver itself) and argument `02`:
`00 00 01 06 00 8b 02`. The answer `a1 00 01 06 00 8b <2 bytes> <vid hi lo> <pid hi lo>` carries the
paired mouse's own cable id; BatteryTray quotes OpenMouse's capture of a Paro behind an Aurora
receiver, `a1 00 01 06 00 8b 02 01 37 b0 00 07` (`37B0:0007`, the Paro). When the tables know the
id (these `37B0` ids, the LM20 cables, or the Maya X's `373E` ids), the receiver's icon takes that
model's name ("LAMZU Paro"); otherwise the icon takes the neutral name back (also after a known
mouse: a re-pair to a mouse the tables don't know drops the old model's name) and the id is written
to the diagnostics. A missed answer keeps the last name for as long as the receiver stays at the
same path. The key never changes. Only these two receivers are asked, as in the source: `002E`, `0036`
and the Orbital dongle `0048` are not.

Left out: the Tachi's other receiver `000B` and cable `0005` (the Tachi stays held, see
`37B0:000C` below).

### LAMZU Atlantis V2

**Connection:** 2.4 GHz receiver (3554:F50D, "LAMZU Pro 1K Receiver") or USB cable (3554:F50F)

The Compx 17-byte power query used by the Pulsar / ATK family: the receiver publishes `ff02:0002` and answers level byte 6, on-cable byte 7 and millivolts in bytes 8-9. The cable id `3554:F50F` is shared with the LAMZU Thorn; Windows exposes the product string, so only a cable whose product string contains "ATLANTIS" is treated as the Atlantis Pro, and it shares the `pulsar:3554f50d` icon with the receiver. Confirmed on hardware in [#408](https://github.com/HeyOkay/HaloBattery/issues/408): receiver 70% matching the Lamzu driver, cable 95% while charging. The Atlantis cable is shown as "LAMZU Atlantis Pro (wired)" because that is the name Windows reports.

### EWEADN X87

**Connection:** the Sonix 2.4 GHz receiver `0C45:FEFE` with the product string
"2.4G Dongle", interface 3 `FF60:0061` and interface 4 `FF59:0061`.

EWEADN's (前行者) web driver lists the X87 on exactly that receiver id and product
string, with the Huafenda keyboard driver and the `FF60` collection for 2.4 GHz
(keyboard table in the Internet Archive capture of `new-hub.eweadn.cn`
`main.84b752d991b850fda23b.js`, 2026-10-16: identifier `3141:65278:2.4G Dongle:2:5`,
`keyboardType` `huafenda87`). The same driver family's status read is the one
described under [GANSS GS3075T](#ganss-gs3075t): the 32-byte output report
`AA 10 18 00 ...` (sent as `00 AA 10 18 ...`) on `FF60:0061`, answered by
`55 10 18 00 00 00 <0|1> 00 ...` with the level at byte 25 and the charge state at
byte 26 (2 charging, 1 full on the cable, 0 on battery; both cable states are shown as
charging). Besides the GS3075T, that exchange was captured from EWEADN's own web driver
by the owner of an EWEADN Smart875 on `0C45:FEFE`
([s0ng1v/Octans#143](https://github.com/s0ng1v/Octans/issues/143)), whose receiver has
the same interface 3 and interface 4 collections as the X87 reporter's.

The receiver id and the generic product string are shared with other boards (a
"2.4G Dongle" mouse receiver lists `FF60:0061` on interfaces 3 and 4 instead), so
Halo asks only a "2.4G Dongle" receiver whose interface 3 is `FF60:0061` and which
also lists `FF59:0061` on interface 4 (the definition's `requireSibling`), once per
poll, and only a reply of that exact shape counts. Both collections must belong to the
same physical receiver: Windows gives each interface its own HID instance id, so Halo
looks up the composite USB device above each collection (`USB\VID_0C45&PID_FEFE\...`
in the device tree). With an X87 and a "2.4G Dongle" mouse receiver plugged in together,
only the X87's interface 3 is asked. If Windows can't name the receiver of the interface-3
collection or of its interface-4 sibling, Halo doesn't ask it and says so in Diagnostics,
even when the PC lists only one of each: two receivers, one listing only interface 3 and
the other only interface 4, look the same by count. So the X87 reads only on a PC where
this device-tree lookup works. With two X87 receivers, the one listed first is read for the one icon. The icon is named "2.4G Dongle
keyboard", after the receiver. The cable (`0C45:8006`) is not queried.

Test build 1 sent the GS3075T's request (`AA 10 18 00 00 00 00 00 ...`) and got no reading
on the #816 reporter's X87; the JSON reader wrote nothing to Diagnostics, so it isn't known
whether the receiver answered at all. In the Smart875 capture EWEADN's web driver sets the
request's last-packet flag (`AA 10 18 00 00 00 01 00 ...`), which a Huafenda receiver may
wait for before it answers. Test build 2 sends that exact request, drains stale reports
first, waits up to 1.5 s, and writes the request and every reply's first bytes to
Diagnostics (`traceReplies`).

**Level confirmed on hardware** by the #816 reporter with test build 3
([comment](https://github.com/HeyOkay/HaloBattery/issues/816#issuecomment-7755897777)):
the "2.4G Dongle keyboard" icon showed 88 %, close to what EWEADN's own driver showed.
Their Diagnostics show the request `00 AA 10 18 00 00 00 01 ...` and the reply
`55 10 18 00 00 00 01 00 ...` read as 88 %. Test build 2 had already read 89 % under
`--probe` on the same keyboard. Its tray copy never asked, because the tray never polled the
last-registered readers (fixed in [#837](https://github.com/HeyOkay/HaloBattery/pull/837)).
The charge state at byte 26 wasn't checked on the cable.

### GANSS GS3075T

The 2.4 GHz receiver (`0C45:FEFE`) exposes the Sonix vendor collection
`FF60:0061` on interface 3. The 32-byte query `AA 10 18 00 ...` is answered by
`55 10 18 ...` with the level at byte 25; byte 26 is `0x02` while charging,
`0x01` when the cable is in and the battery is full, and `0x00` on battery.
Both cable states are shown as charging, meaning on external power. On Windows, hidapi treats the first byte passed to `write()`
as the report id, so the query is sent as `00 AA 10 18 ...` (33 bytes to hidapi,
32 on the wire); without the leading zero the receiver answers only a short
`55 18` acknowledgement and no level arrives. The first request after the link
wakes up can be lost, and the receiver answers more readily while the 2.4 GHz
link is active; the query is still sent once per poll and never re-sent after
silence or a refused write. Measured on a GS3075T by the reporter of #379. The
same receiver ships with other Sonix boards (other GANSS T-series models, the
ATTACKSHARK X66), so only a receiver whose product string contains "GS3075T"
(the reporter's says "GS3075T 2.4G") is asked.

### GANSS GS3104T-PRO

**Connection:** 2.4 GHz receiver `05AC:024F` (Apple's vendor id, reused by the
Sonix receiver), product string `GS3104T-PRO 2.4G`, vendor collection `FF60:0061`
on interface 3 with 33-byte input and output reports. The same id and collection
are used by the AULA F108 Pro and other Sonix keyboards, and `05AC:024F` also by
Lofree Flow and MCHOSE K87 / K99 receivers, so only a receiver whose product string contains
`GS3104T` is asked (case-insensitive, trimmed).

It answers the same device-info read as the [GS3075T](#ganss-gs3075t): the 32-byte
output report `AA 10 18 00 ...` (sent as `00 AA 10 18 ...`) is answered by
`55 10 18 ...` with the level at byte 25 and the charge byte at 26 (`01`/`02` on
external power, `00` on battery). Source: a reporter's USB capture of GANSS's own
software in BatteryHub (ferloom/Wireless-Device-Battery-Monitor) issue 968, where the
keyboard answered `55 10 18 00 00 00 00 00 40 00 00 0c ac 05 4f 02 08 01 ff ff 06 00
01 00 02 4d 00 ...` (77 % at byte 25, `00` at byte 26) and BatteryHub's level was
then confirmed against the maker's software on hardware. Halo reads it with its
own definition (`gs3104t.json`, Settings toggle "GANSS GS3104T-PRO keyboards"):
one write per poll, never re-sent after silence.

**Confirmed on hardware:** an owner ran test build 2 (`6e777335`) with the keyboard
on this receiver and confirmed that Halo detects it and shows the battery level
correctly. Charging (the USB cable in while the keyboard stays on the receiver) has
not been reported yet, and the charge byte has not been seen non-zero on this model,
so byte 26 still follows the GS3075T rule unchecked. The confirming build predates a
merge of `pre-release` (Release 2.1.1 and the merges after it): `gs3104t.json` is
unchanged by it, but the shared generic HID reader and the HID transport it runs on
picked up those releases' changes, and a test now pins that the MCHOSE, AULA F108 Pro
and Lofree readers on `05AC:024F` never open a GS3104T-PRO collection.

### WEIKAV NUT75

**Connection:** 2.4 GHz receiver (`0C45:FEF9`, product `NUT75 2.4G`, manufacturer `HFD`), interface 3, usage `FF60:0061`

The same SONiX receiver family as the GANSS GS3075T above, read with the same 32-byte query `AA 10 18 00 ...` (sent as `00 AA 10 18 ...`): the reply `55 10 18 ...` has the level at byte 25 and the charge state at byte 26. This is the first packet of the GET_DEVICE_INFO request that WEIKAV's own web driver (`weikav.driveall.cn`) sends to this receiver, as recorded by [battery-hub's driver table at `380f3ff5`](https://github.com/battery-hub/battery-hub/blob/380f3ff50d93180f4c17914bd7cb6097de326c77/src/main/hid/drivers/table.js) for its issue #364 (protocol reference only): level `info[17]`, charging `info[18] == 1`. Only byte 26 value 1 is shown as charging, as in that driver's `SONIX_INFO_STEPS` (`f[26] === 1`); 2 and 0 show as not charging. The GS3075T keeps its own rule (1 and 2 charging), so the NUT75 uses its own exchange and parser for the same query. The receiver's second vendor collection (`FF70:0071`, interface 4) is never used. WEIKAV's driver lists the same receiver for the NUT65 V2 and MOX65; only a receiver whose product string contains `NUT75` is asked until their product strings are known. **Level confirmed on hardware** in [#726](https://github.com/HeyOkay/HaloBattery/issues/726): with the test build the NUT75 showed its battery level on the receiver. Charging (byte 26) is unconfirmed.

### Waizowl OGM Pro V2

**Connection:** OGM 8K 2.4 GHz receiver (`1915:0728`) or USB cable (`1915:07A2`, "OGM V2 GV"); vendor collection `ff0a:0001`, 64-byte frames on report id 0.

From Waizowl's own web driver, Waizowl Hub (owlnest.waizowl.com, bundle `assets/js/index-BRQYaWvg.js`), device module for product 1832 (the receiver): `DRIVER_NOTIFY_DONGLE_STATUS` `[01 00 81 01]` answers with byte 4 bit 3 set while the mouse is awake, and `DRIVER_NOTIFY_CMD` `[41 00 81 01]` answers with the level in byte 6 (`parseNotify`). Each request is zero-padded to 63 bytes with a checksum byte `(0xA1 - sum) & 0xFF` (the hub's `getCheckSum`). Replies are not checksum-checked, as in the hub (it routes them by byte 0 and byte 3 only): at 29 % the notify reply's last byte did not follow that rule. Measured on an OGM Pro V2 at 46 % and 29 %. The receiver exchange has no charging flag, so on the receiver charging is reported as unknown (no low-battery alert, as for the Darmoshark N5).

On its USB cable the mouse is `1915:07A2`, the hub's module for product 1954 (`wirelessOrUsb: "usb"`), same collection and framing. It sends `DRIVER_NOTIFY_CMD` `[01 00 81 01]` and reads byte 6 of the reply that starts with `01` and has byte 3 in (1, 3). That byte said 100 % while charging, although the receiver read 29 % just before plugging in and 35 % just after unplugging, so the cable level is not shown: the mouse is shown as charging with "about N % before it was plugged in" from the last receiver reading, or "level not reported while charging". The cable and the receiver share one tray icon (`waizowl:0728`) and the cable wins while both are plugged in.

### Darmoshark N5

**Connection:** 2.4 GHz receiver (`1915:0723`, "1K NRF Receiver") or USB cable (`1915:073c`)

The non-numbered 64-byte output/input pair on `ff0a:0001`. The power query is
`41 00 81 01` followed by zeroes (the `0x40` bit marks the receiver; the wired
mouse uses `01`), with the last byte completing the report's sum to `0xA1`.
The reply is matched by operation `0x01` and sub-command `0x01`; the legacy
layout carries the percentage at byte 6, and the `15 19` pair at bytes 6-7 marks
the v2 layout with the percentage at byte 11. Only 0-100 is accepted. The
charging-state byte is not decoded, so the app shows no charging ring rather
than guessing.

Protocol and offsets from [OpenLogi's Darmoshark driver](https://github.com/ayasaki-exs/OpenLogi/tree/feat/darmoshark-driver)
and [ayasaki-exs/darmoshark-battery](https://github.com/ayasaki-exs/darmoshark-battery);
the receiver and its docs were supplied by the [#430](https://github.com/HeyOkay/HaloBattery/issues/430)
reporter. **Confirmed on hardware** in #430: the receiver's power reply read
**63%**, matching the mouse. Charging is not decoded.

### Darmoshark N3 / M3 / M3S (Telink)

**Connection:** 1K RF Dongle (`248a:ff30`) or RF-2K-Link (`248a:ff31`), and the
same mice on their cable (`248a:ff10` N3, `248a:ff12` M3, `248a:ff18` M3S);
vendor collection `008c:0001`.

One numbered feature report, `0x51`, 21 bytes with its id. A command is written
into that report and the answer is read back from it, repeatedly, until the
reply echoes the command byte - until then the report still holds the answer to
the previous command, and a sleeping mouse never echoes at all.

| Command | Reply |
|---|---|
| `03` bond | from byte 3, five bytes a slot: vendor id (LE), product id (LE), `1` = connected |
| `06` status | `51 06 01 00 VV VV PP PP .. .. [10] [11] [12]` |

`[10]` bits 0-2 give the link mode (0 on the cable, 1 behind the receiver) and
bit 3 says the mouse is linked; `[11]` is the percentage; `[12]` is `1` for
charging and `2` for full. A receiver answers with the mouse's own ids, so the
model is named from the reply, and a cleared link bit means no current reading
(the receiver keeps repeating the last level it heard). Only 0-100 is accepted.

Note that the collection declares a far longer feature report (Windows reports
1001 bytes) than the 21 bytes the protocol uses; asking for the declared length
is what fails with "parameter is incorrect" / "device not functioning".

Protocol from [ayasaki-exs/darmoshark-battery](https://github.com/ayasaki-exs/darmoshark-battery)
(`docs/PROTOCOL.md`, Telink section) and [BatteryTray](https://github.com/qu1ncky/BatteryTray)
(`src/providers/devices/mice_platforms.rs`, `dms_status`), which cite
[Barba2k2/darmoshark-m3-configurator](https://github.com/Barba2k2/darmoshark-m3-configurator)
and [SwarlexBattery](https://github.com/swarlex/SwarlexBattery). Not yet confirmed
on hardware for this app; the [#616](https://github.com/HeyOkay/HaloBattery/issues/616)
report is the first test.

### MCHOSE K87 / G98 Pro

MCHOSE's web driver (M HUB) defines a 19-byte getBattery template and appends
its additive checksum, producing this complete 20-byte output report:

    13 4A 01 00 00 ... 00 5E

The full reply is:

    13 4A 01 00 02 <level> <flags> ... <checksum>

on the `ff02:0002` vendor collection; the checksum is the low byte of the sum of
bytes 0..18. The captured K87 answer (`41E4:2001`) had level `0x64` (100 %), and
the byte after the level was `0x01` with the keyboard full and **not** on the
cable, so the low nibble is a full-status flag, not "charging now".

The **G98 Pro** (`41E4:2004`, product string `MCHOSE 2.4G Wireless`) publishes
the same command collection and is queried with the identical frame. On the
reporter's hardware it answers 94 % with flags `0x00` on 2.4 GHz and 50 % with
flags `0x10` on the charging cable, so the high nibble is the charge state: the
K87's `0x01` while full and off the cable stays a full status and never shows a
ring. Level and charging confirmed in
[#378](https://github.com/HeyOkay/HaloBattery/issues/378).

### MCHOSE G75 Pro or AULA F99 Pro

The G75 Pro ships with a Compx receiver (`3554:FA09`, product string
`2.4G Wireless Receiver`) that lists the same interface-1 `ff02:0002` collection
with 20-byte reports, and answers the same getBattery frame as the K87:

    -> 13 4A 01 00 .. 00 5E
    <- 13 4A 01 00 02 2F 01 00 .. 00 90       0x2F = 47 %, checksum matches

Measured on a G75 Pro on battery. The 0x4A command and its level byte on this
receiver were first published by
[baigegege/halobattery-mchose-zh](https://github.com/baigegege/halobattery-mchose-zh),
measured on a G75 3.0. The current implementation is in
[CompXProtocol.cs](../src/HaloBattery.Core/Providers/Vendors/Shared/CompXProtocol.cs).
The charge nibble keeps the K87 /
G98 Pro meaning; a G75 on its cable was not observed.

The same receiver ships with AULA keyboards: an AULA F99 Pro answered the frame and showed
its level in [#636](https://github.com/HeyOkay/HaloBattery/issues/636). So does an AULA F87 Pro
([#360](https://github.com/HeyOkay/HaloBattery/issues/360)): with a test build asking the same question, one owner found the level in line
with the keyboard's light bar. Another owner captured the receiver's answer on the charging
cable with test build 2 ([comment](https://github.com/HeyOkay/HaloBattery/issues/360#issuecomment-7577043763)):

    <- 13 4A 01 00 02 52 10 00 .. 00 C2       0x52 = 82 %, charge nibble 1

That build still showed the keyboard as "no link" despite the charging flag, so the capture
only confirms the frame, not the icon. A later pre-release run by the same owner
([comment](https://github.com/HeyOkay/HaloBattery/issues/360#issuecomment-7624421451)) read
`13 4A 01 00 02 49 10 ..` (73 %, charge nibble 1) on the cable and showed the icon charging, in
green. Those two runs are the only cable observations on this receiver so far. The reply carries no
model byte, so the icon is named after the receiver, "Compx 2.4 GHz keyboard", rather than
after one of the keyboards it ships with; an AULA owner who saw "MCHOSE G75 Pro" there was
seeing a name that belonged to another product.

`3554:FA09` is also the receiver of the AULA F75 and LEOBOG Hi75C Pro variants, which
the Compx report-8 reader in [PulsarProvider.cs](../src/HaloBattery.Core/Providers/Vendors/PulsarProvider.cs) claims; that 17-byte collection
belongs to those variants, not to every AULA keyboard. That reader asks `FA09` only on an
interface-1 `ff02:0002` collection whose output report takes its 17-byte frame (or is of
unknown length), and sends nothing to a 20-byte one, so one keyboard does not get two icons.
Until the Redragon K673 Pro report below it still sent its frame to the 20-byte collection
when no collection fitted, and got no reply. This provider in turn only writes to an `FA09`
collection whose output report Windows reports as 20 bytes; the F75 / Hi75C Pro
collection takes the 17-byte frame (and an unknown length is not written to), so those
keyboards are never sent the MCHOSE command. A silent `FA09` receiver gets no icon at
all from this provider; a keyboard that was read before keeps its greyed level while it
sleeps.

### Redragon Ucal Pro (K673 Pro)

The Redragon Ucal Pro (K673 Pro) ships with the same Compx receiver, `3554:FA09`
(`CX` / `2.4G Wireless Receiver`), with the same interface-1 `ff02:0002` collection and
20-byte reports ([#937](https://github.com/HeyOkay/HaloBattery/issues/937)). In 2.1.1 the
keyboard showed no level and its owner saw it disconnect at every 15 s poll. Two things
reached it: the CompX mouse reader sent its 17-byte power frame to the 20-byte collection
(its fallback when no collection fitted, logged as `no power reply`), and the MCHOSE
keyboard reader above sent `13 4A 01`, which this keyboard does not answer. The mouse
reader no longer writes to an `FA09` collection that can't take its frame (see the G75
section above), so the receiver's other ids, such as the `3554:F5D5` Redragon M991 mouse
receiver on the same PC, keep their exchange unchanged.

The keyboard's read comes from
[mmaatteusz/redragon-k673-pro-protocol at `5875b97c`](https://github.com/mmaatteusz/redragon-k673-pro-protocol/blob/5875b97c0433a70697eb6c0590544ff0682cfb44/docs/protocol.md)
(no licence; facts only), measured by the keyboard's owner on this receiver id, and the same
read in BatteryHub 3.0 ([ferloom/Wireless-Device-Battery-Monitor `src/drivers/aula.rs` at
`3b206260`](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/3b20626045f4974e7de1388581b77dc81d7e533b/src/drivers/aula.rs),
GPL-3.0, cited only), where the owner confirmed it on hardware. The read-only identity query
is answered with the model bytes `03 00 00 00 00 BA` (bytes 5-10), and the keyboard pushes a
battery notification after most, not all, of those queries:

    -> 13 05 01 00 00 .. 00 19                       identity query
    <- 13 05 01 00 0A 03 00 00 00 00 BA 00 00 10 .. F0  identity: K673 Pro
    <- 13 0A 01 00 04 05 64 01 00 .. 00 8C            battery: 0x64 = 100 %, flags 01

Every frame ends with an additive checksum of bytes 0-18. Byte 6 of the notification is the
level (100, 99 and 98 % were captured), and bit `0x10` of byte 7 is cable power (flags `01`
on battery, `11` / `10` with the cable in, from the owner's earlier cable tests). Other `0A`
subtypes (`07`) are unrelated. Neither source has checked the level below 100 % with the cable
in.

Halo keeps the MCHOSE reader's `13 4A 01` first on a 20-byte `FA09` collection, so the G75 Pro
and AULA keyboards keep their single exchange. Only when that gets no answer, and the receiver
calls itself `2.4G Wireless Receiver`, does it send the identity query and listen for about half
a second. A reply naming the K673 Pro marks that collection path; from then on it gets the
identity query only (never `13 4A`), listened to for about 1.25 s. A battery notification counts
only from a path identified this way; the shared id alone never names the keyboard.

Every identity query reaches the keyboard and keeps it awake. Test build 1 asked at every 15 s
poll, and its owner saw the keyboard never go to sleep on its own while Halo ran. So Halo sends
the identity query (the first one after a silent `13 4A` too) only within 10 s of typing on that
keyboard (or after a key pressed since the last query, so one key between two polls counts), and
at most once every 5 minutes after a level (30 s after a query that brought none), so the
keyboard can still sleep. Typing is seen the way the MCHOSE K99 and ATK readers see it: Windows
Raw Input names the device a key came from (never the key), and Halo listens on the receiver's
`0001:0006` keyboard collections (interfaces 0 and 1 on the owner's receiver) while a K673 Pro,
or a receiver that may be one, is plugged in. A key seen between polls counts only while that
listener keeps running on the same collections: if it fails to start, or the receiver's
keyboard collections change, the pending key is dropped and the next query waits for a new one.
Turning the keyboard type off in Halo closes the listener at once and forgets the keys and the
held level; a verified K673 Pro and a collection held after an unanswered `13 4A` stay as they
were, so turning the type on again sends no `13 4A`. Between queries the icon shows the last
level: live for up to 5 minutes after the last notification, greyed after that or while the
keyboard isn't used, like the other keyboards on this reader. The held level is drawn like a
live one but is not a new reading, so it adds no history sample and triggers no notification. A
K673 Pro that was never read shows no icon until its first notification.

The `13 4A` question costs this keyboard its link too. Test build 2 still sent it at every poll
to a collection not yet identified, and its owner saw the keyboard disconnect and reconnect every
15 s from the moment Halo started until he typed and it was identified, and never after that
([comment](https://github.com/HeyOkay/HaloBattery/issues/937#issuecomment-8121375753)).
So a collection not yet identified gets `13 4A` once. After one unanswered `13 4A` it is not sent
`13 4A` again until the identity query names another model (then `13 4A` at every poll, as
before), or the keyboard is typed on and the identity query goes unanswered (a keyboard without
that query; then `13 4A` at most every 30 s), or the receiver is plugged in again or shows up on
another path. A collection whose `13 4A` answered keeps it at every poll (G75 Pro, AULA). A K673
Pro therefore gets at most one `13 4A` after Halo starts, then nothing until its owner types;
Diagnostics then show `13 4A not repeated: no reply last time; waiting for keyboard activity to
identify the keyboard`. A poll cancelled after a `13 4A` or an identity query went out (a later
device, the poll deadline) still counts what was sent and what the identity reply said; only a
level it read is dropped. An identity reply counts the moment it is read, also when the poll is
cancelled while Halo still waits for the battery notification after it, and an identity query cut
off before any reply is not asked again within 30 s, with no `13 4A` in its place. A receiver that
leaves the identity query unanswered
is not asked it again for 5 minutes, one that names another model is not asked it again while it
stays plugged in, and an unplugged receiver starts over. The icon is named "Redragon Ucal Pro
(K673 Pro)", under the receiver's `mchose_kb` key.

Confirmed in Halo with test build 1 (`a0fda430`) on the owner's K673 Pro
([comment](https://github.com/HeyOkay/HaloBattery/issues/937#issuecomment-8068239999)): the level
matched (100 %), charging showed with the cable in (`K673 battery notification, flags 0x10`), the
keyboard no longer disconnected, and the M991 on the same PC kept its reading. Test build 2
(`97022f66`) on the same keyboard ([comment](https://github.com/HeyOkay/HaloBattery/issues/937#issuecomment-8121375753)): once
he typed, the keyboard was identified and the icon appeared; from then on it went to sleep on its
own (with its 30 s and 3-minute sleep settings; the icon greyed about 90 s into the 3-minute
sleep), the level came back after typing (`next K673 query after the 5-minute interval (96% from
106 s ago)`), and it did not disconnect again. Test build 3 (`d4530e49`) on the same keyboard
([comment](https://github.com/HeyOkay/HaloBattery/issues/937#issuecomment-8184259560)): no
disconnect after Halo started, neither before typing nor after; the file saved before typing shows
`no reply to 13 4A; 13 4A not repeated until the keyboard is identified or in use`. The icon
appeared about 1-2 minutes after he started typing (87 %), and the keyboard still went to sleep on
its own with no disconnect afterwards. The level was compared with the keyboard only at 100 %
(test build 1), and charging was seen only while it was full; no raw notification bytes were
posted, only Halo's decoded lines.

### MCHOSE K87 V3 (2.4 GHz receiver)

**Target:** receiver `3837:1015`, interface 2 `FF80:0001` only. The same M HUB
`4D` / `0900` device-info read the K7 V2 Ultra+ uses, on the keyboard receiver's
own vendor collection instead of the mouse one: 64-byte output report
`4D 01 01 00 00 09 00 00 08` plus zeros, XOR checksum, a `37 38` payload with the
charge flag at `payload[11]` and the level at `payload[12]`. Measured on the
reporter's hardware (#618):

    -> 4d 01 01 00 00 09 00 00 08 00 ... 00
    <- 4d 01 01 14 00 09 00 00 37 38 23 20 ... 55 00 0c e4 ... 6d

`0x55` = 85 %, not charging. The length byte is `0x14` on this receiver rather
than a mouse's `0x10`, and the receiver also pushes unrelated frames - a `0700`
reply arrived first on one exchange - so only a complete 0900 answer with a
matching checksum is accepted. The keyboard's other vendor collections
(`ff70:0071`, `ff81:0001`) are never written to. The receiver takes an icon of
its own instead of the shared `3837` mouse key, so a K87 and a MCHOSE mouse
stay two devices, and a silent receiver gets no placeholder icon. The receiver
only relays a real value while the keyboard itself is awake: an idle K87
answered nothing over eight consecutive exchanges and came back on its own
without a re-plug, so a level read earlier stays greyed out until the next
keystroke (the icon is marked as refreshable on input, as the K87 / G98 Pro
provider already is). On its USB cable the keyboard stays on the same receiver
collection - no wired id appears - and only the charge flag changes
(`payload[11]` `00` -> `01`): charging confirmed on the reporter's hardware. This
receiver appends a short trailer after the checksum (`00 00` plus the checksum
byte again: `00 00 5b` after a `5b` checksum and `00 00 5a` after `5a` in the
reporter's two captures). Exactly that three-byte echo is accepted, and only on
the K87 receiver's path; the mice send only zeros there, and any other trailing
data - including a last byte that differs from the checksum - is refused.

### MCHOSE A5 Pro Max

**Connection:** 1K receiver (2023:F013), 4K receiver (2023:F015) or USB cable (2023:F019)

A third MCHOSE exchange, on a third vendor id: 64-byte feature reports on the vendor collection (usage page `0xFFFF`, report id 0), from the community web driver [z750sasr/mchose-a5-pro-max-web-driver](https://github.com/z750sasr/mchose-a5-pro-max-web-driver) - the same route/length/page/command framing for every command, battery on page `0x00` command `0x83`, whose reply carries the `0xA1` marker, echoes page and command, and holds the charging state in byte 6 and the percentage in byte 7. Halo Battery refuses values above 100 rather than turning a malformed reading into a full battery. The transport is corroborated by [Klegus/mchose-macos](https://github.com/Klegus/mchose-macos), an independent reverse-engineering of the same vendor id's driver. **Confirmed on hardware** (@Pekish992, [#149](https://github.com/HeyOkay/HaloBattery/issues/149)): his 1K receiver answered 22 % and then 25 % while charging, matching the MCHOSE software and its charging animation; the 4K receiver and cable ids are still untried. The A5 Pro ids (`2023:F017` on its cable, `F018` for the A5 Pro Max 1K receiver) come from the same Klegus table and are read with this exchange; neither has been tried here

### MCHOSE A7 V2 Ultra

**Connection:** 2.4 GHz receiver (3837:100B, RealTek strings)

The same protocol as the M7 Ultra on MCHOSE's newer vendor id, which the reference driver treats identically: the diagnostics in [#4](https://github.com/HeyOkay/HaloBattery/issues/4) show the same interface shape (collections 0xFF0B:0x104 and 0xFF01:0x01 on interface 2). The status read is documented on the shorter 0x11 report, so both report ids are tried, and the mouse is named from the receiver's own product string. Icon of its own, so it and an M7 Ultra stay two devices. **Unverified** — no A7 V2 Ultra was on hand, so a level out of range is refused rather than shown

The generic `3837` mouse exchange is restricted to two sourced identities:
`3837:100B` (A7 V2 Ultra, from [#4](https://github.com/HeyOkay/HaloBattery/issues/4)
and [#20](https://github.com/HeyOkay/HaloBattery/pull/20)) and `3837:100A`
(A7 V2 Pro, measured on one unit), always interface 2, `FF01:0001`. VID `3837`
also covers keyboards and products with different protocols: the K99 `3033` and
V7 `1016` diagnostics in [#189](https://github.com/HeyOkay/HaloBattery/issues/189)
do not justify sending the RealTek mouse feature request to them. Those and other
unmapped products remain unopened by that route. The separately confirmed V9
headset routes `6008`/`600A` are preserved. The original `5253`, G7 and A5 Pro Max
exchanges are unchanged.

### MCHOSE A7 V2 Pro

**Connection:** 2.4 GHz receiver (3837:100A, RealTek strings)

The same exchange as the A7 V2 Ultra, on the same collection (interface 2,
`FF01:0001`) and the same report ids. Measured on one unit: the 0x06 status read
is answered on the short 0x11 report with
`11 f9 c8 c7 e7 bf fa d5 fd fb f6 aa ff a8 ff ff` - 85 %, not charging, model
`0x4018`, link flag `0x09`. On its cable the mouse enumerates as `3837:4018`
(its model id, the same pattern as the M7 Ultra's `5253:0031`) and the same read
answers `11 f9 c8 c7 e7 bf fa d5 fd fb ff aa fe aa ff ff` - 85 %, charging,
flags `0x00` - while the receiver goes quiet, so the cable is the charging source.
Both identities share the family icon key, so the mouse keeps one icon. It is
named from the receiver's product string ("MCHOSE A7 V2 Pro").

### MCHOSE G7

**Connection:** USB (A8A5:2255, chip 'YJX-CHIP')

A different chip from the M7 Ultra, and a different protocol: a 65-byte output report `00 55 30 A5 0B 2E 01 01 01`, answered by an input report starting `AA 30` whose byte 8 is the level and byte 9 the charging flag. Written from @kek353's own monitor and the device dump in [#8](https://github.com/HeyOkay/HaloBattery/issues/8); only its 0xFF01 vendor collection is written to. Confirmed on @kek353's G7, which answers `aa 30 a5 0b 0a 01 01 01 2e 00 00 00` — 46%, not charging, the same level their own tool shows — and again on its cable (`aa 30 a5 3c 0a 01 01 01 2e 01 00 00`, byte 9 = 1 while charging) with the PID unchanged, so a G7 keeps one icon on the dongle or on the cable. Only the `AA 30` header is relied on: byte 3 differs between the two (`0x0b` against `0x3c`). A level out of range is refused rather than shown

### MCHOSE M7 Ultra

**Connection:** 2.4 GHz receiver (5253:1020)

The vendor collection (usage page 0xFF01; the sibling 0xFF0B never answers): feature report 0x11 (the shorter report, tried first) or 0x12 with command 0x06, every payload byte inverted, which returns `53 52 31 00 02 05 07 00 09 64 00 64` — vid 0x5253, model 0x31, firmware, flags, then the level and the charging byte (1 while charging). The request has to be repeated for each read, and the receiver only relays a real value while the mouse is awake: asleep it answers with zeros, so a silent mouse keeps its last level on a greyed icon. On the cable the mouse answers on its own PID (5253:0031, the number it reports as its model id) and the receiver goes quiet: both connections share one icon, and whichever one reports charging wins

### MCHOSE L7 Ultra and L7 Ultra+

**Connection:** 2.4 GHz receiver (5253:1020, shared with the M7 Ultra) or, for the L7 Ultra+, its USB cable (3837:4016)

The same inverted `0x06` status read as the M7 Ultra and the A7 V2 family, on `FF01:0001`. Source: OpenMouse-Project/mouse-protocol `src/mchose/index.ts`, `src/drivers/mchose/hid.ts` and `docs/mchose-protocol.md` @fbb6b751 (AGPL-3.0, facts only, no code copied). There, the L7 Ultra+ was tested on both links on retail hardware: on its cable it enumerates as `3837:4016`, its own mouse id, and answers the status read with its level and charging byte. Halo reads that cable id on `FF01:0001` on any interface (as that source matches it), under its own icon (`mchose:3837:4016`): its receiver is the `5253:1020` one, and no frame ties a cable to a particular receiver, so it is never folded into another icon.

The same source decodes the flags byte (payload byte 8) per family. For the L7 Ultra (mouse id `0x00B1`) and the L7 Ultra+ (`0x4016`), bits 0-2 are the link mode and bit 3 says the mouse is linked; read through the receiver, that source shows no level while bit 3 is clear. Halo does the same, only for those two mouse ids and only when the reply comes from a receiver (the host id is not the mouse id): such a reply gives no fresh level, and the last one stays greyed (asleep) for up to 300 s; the receiver's other collections are not asked. A linked reply reads `09` there (mode 1, linked), as in BatteryHub's L7 Ultra+ receiver capture (`37 38 16 40 22 05 05 00 09 51 00` after inversion: 81 %). That source reads bit 4 as the link flag for the other models, but its own A7 V2 Ultra+ capture answers `09` (bit 4 clear) with the mouse awake, and so do the A7 V2 Pro and M7 Ultra captures above, so bit 4 is not used. **Unverified in Halo:** no L7 Ultra or L7 Ultra+ was on hand, and no capture of a "not linked" reply exists in either source.

### MCHOSE R9

**Connection:** 2.4 GHz dongle (3837:6013, bestechnic strings)

An MC-profile audio device on the same exchange as the V9 family: M HUB's own
`readBattery` request, output report 0x55 with an AA frame (flags, length, cmdType
`Request [0, 1]`, command `0x0B`), answered on input report 0x55 with the payload
`sleepState` then `bit 7 charging | percent`, the layout `parse_audio` already
decodes. The AA frame's own XOR check has to match, and a sleep state of 0 means
"asleep" rather than an empty battery. Only the dongle's `ff07:0222` collection
answers and only that one is written to. Measured on the reporter's hardware
(#618): `55 aa 01 01 03 00 01 0b 01 2c 25` - awake, `0x2c` = 44 %, bit 7 clear.
The same unit did not answer the MC `0900` device-info read or the non-audio
`65 01` frame, so neither is sent to it. M HUB showed 50 % for that unit at the
time; the read reported 44 % and 45 % on two runs, so the vendor app's number is
not reproduced here (a later run read 95 % - 99 %, so the gap was the headset's
own level moving, not a decoding error). On its cable it keeps answering with
bit 7 set - `... 0b 01 df` = 95 %, charging - and the level keeps rising:
charging confirmed on the reporter's hardware.

### MCHOSE X9

**Connection:** 2.4 GHz dongle (3837:6045, C-Media strings)

MCHOSE's own web driver, M HUB (www.mchose.com.cn, `assets/main-DQZs6ZzX.js`, fetched 2026-11-17), lists the headset as `createAudioHidProduct({modelKey:"MCHOSE X9", vendorId:14391, productId:24645, protocolProfile:AUDIO_PROTOCOL_PROFILE.BLK})`. The only request sent is that BLK profile's `audio.blk.readBattery`: output report 0x55 with 63 data bytes, `65 01` and zeros. The reply on input report 0x55 carries the level in data byte 1 and the state in byte 2, decoded the way M HUB's `parseBatteryResponse` does it: 2 discharging, 3 charging, 4 full, 26 asleep (no level shown). Any other state, a level above 100 or a short reply is refused. The report lives on the vendor collection `ff90:0001`, the only one written to. Confirmed on an X9 on its dongle: `55 65 28 02`, which is 40 % and discharging, within 30 ms. On its cable the headset drops its radio link and the dongle stops answering. The headset then shows up as a second USB device, 3837:6044 "MCHOSE X9 HEADSET", which M HUB does not list, so nothing is written to it: a charging X9 keeps its last level greyed out for five minutes, like the other MCHOSE devices, and no charging state is shown. State 3 is decoded as charging, as M HUB decodes it, but has never been observed. The level is also confirmed on Windows by @Kolomhon in [#458](https://github.com/HeyOkay/HaloBattery/issues/458), with test builds carrying this code: it showed the correct percentage, and with the cable in, M HUB switched to wired mode without a charging state, as the app does.

### MCHOSE K99 V3 (2.4 GHz)

**Connection:** 2.4 GHz receiver (3837:3033, "MCHOSE K99 V3 2.4G"), generic-desktop HID collection `0x0001:0x0000` on interface 1.

The K99 V3 uses M HUB's **GLW func-config** read on the id-less 64-byte generic-desktop collection (usage `0x0001:0x0000`, with `0xFF31:0x0074` as the fallback that answers the same frames):

    request  00 | 55 05 00 38 38 00 00 00 ...     read 56 bytes at offset 0
    reply    AA 05 00 <checksum> 38 00 00 00 ...  payload starts at byte 8

The request header is flag `0x55`, command `0x05`, reserved, checksum, size and little-endian offset; for a read with no payload the checksum is size + offset = `0x38`. The reply carries the same fields and its checksum covers size + offset + payload. The battery byte is **payload offset 32**: bit 7 is charging, bits 0-6 are the percentage. The earlier `55 03 00 38 38` query returned a different info frame (52 % in the reporter's diagnostics while M HUB showed 90 %), so it is not used. Protocol from [krisgfx9/Wireless-Device-Battery-Monitor PR #1957](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/pull/1957), recovered from M HUB's own web driver and confirmed on a G75 V2 on the same `3837:3033` receiver. Confirmed on the reporter's K99 V3 (@Kolomhon, #458): the level agreed with M HUB within its 10 % display step, and the charging bit followed the cable. The query is only sent shortly after real keyboard input, like the ATK keyboard provider: on an idle keyboard the request itself can wake the keyboard, and the wake can reach the desktop as input (#458 follow-up).

### Zaopin Z2 4K

**Connection:** 2.4 GHz 4K receiver (`3554:F527`), USB-C (`3554:F526`), and Bluetooth LE.

The 4K receiver and the mouse on USB-C both answer the same 17-byte Compx
power query (command `0x04`) on the `ff02:0002` collection of interface 1.
The Pulsar/ATK reader uses this frame from `andrewrabert/python-pulsar-mouse-tool`.

### Pulsar mice on the 8K Dongle Gen.2 (model names)

**Connection:** 8K Dongle Gen.2 (3710:5406), LED 8K Dongle Gen.2 (3710:5502), the X2N CrazyLight's USB cable (3710:3510) and the X2 CrazyLight Medium's (3710:3524)

The battery is read with the command 0x04 frame of the next section. The dongle is shared by Pulsar's XS-1 generation, so its product id does not name the mouse: after a valid power reply the mouse is asked once for its model with command 0x10 in the same 17-byte frame (`08 10`, fourteen zeros, checksum). The command number is from DenzoNL/lamzuctl, which lists it as "16 | ReadCIDMID | Read CID/MID" (PROTOCOL.md line 933, commit 3921b2c). The reply layout is from the hardware capture below: status 0 in byte 2, the customer id in byte 6 and the model id in byte 7. The name table and its naming rule are from Pulsar's web driver (bbb.pulsar.gg/cMouse): devicename.json, customer id 87, entry = model id - 1, kept in [PulsarModelNames.cs](../src/HaloBattery.Core/Providers/Vendors/Pulsar/PulsarModelNames.cs). Ids the table lacks keep the name of the product id. Confirmed on an X2N CrazyLight Mini through the dongle and on its cable, which lists the same ff02:0002 collection: both answered `08 10 00 00 00 03 57 1a e4 00 00 00 00 00 00 00 e5` (customer 87, model 26), and on the cable the power reply carried the charging flag. The same exchange is in krisgfx9/Wireless-Device-Battery-Monitor (src/drivers/kysona.cpp, PR #4096); the other model names are from the table and are not hardware-tested.

The LED 8K Dongle Gen.2 (`3710:5502`, "Pulsar LED 8K Dongle", shipped with the X2 CrazyLight Medium in [#660](https://github.com/HeyOkay/HaloBattery/issues/660)) gets the same power and model requests. Pulsar's web driver lists `0x5502` next to `0x5406` in the single wireless-mouse id list of its `cfg.json` (v1.3.14), served by the same code (`BatteryLevel: 4`, checksum 0x55 minus the sum), and the dongle exposes the same 17-byte `ff02:0002` collection on interface 1. Until the mouse answers the model request it is shown as "Pulsar mouse (LED 8K Dongle)".

In #660 the dongle answered while the mouse ran on battery and went quiet with the mouse on its USB cable, where the mouse enumerates as `3710:3524` ("X2 CrazyLight Medium", the same `ff02:0002` collection on interface 1; `0x3524` is in the same `cfg.json`'s wired-mouse list). That id is read with the same frames and reported under the dongle's key, so the mouse keeps one icon that shows charging on the cable.

While this mouse charges, on the cable or on a power bank over the dongle, the level byte follows the charging voltage (90 % in #660 while Pulsar's driver showed 64-65 %). Pulsar's driver (`app.js`, the `batteryOptimize` path behind `BatteryLevel`) shows a smoothed level instead, and Halo does the same for `5502` and `3524`: the charge starts from the last level read on battery, if that is under 30 minutes old and within 0.028 %/s above or 0.014 %/s below it (`R()`); it then climbs one point per 10-second tick while the voltage level (the 21-step table shared with the Dark Project ME5 Pro below) is more than 10 points higher, and one point a minute from 85 % with the voltage level at 95 % or more. With no such reading to start from (Halo started while the mouse was already charging, or the last reading on battery is over 30 minutes old), Pulsar's driver starts from the voltage level, which the charger lifts to about 99 %: in #660 Halo showed 99 % while Pulsar's software showed 89 % once unplugged. Halo then shows the mouse as charging with no percentage until it has read a level off the charger. Off the charger Pulsar's driver does not show the level byte, which moves in 5 % steps (#660 test build 3: 95 % in Halo, 88 % in Pulsar's software): it shows its voltage level (`P()`, the same table, interpolated and rounded) and lets the shown number only fall, one point per 10-second tick, while the voltage level is below it; on battery it never climbs. It starts from the number shown last (the same 30-minute `R()` rule), carries on from the charge's level after unplugging, drops to 0 when the byte says 0 and, once per discharge, to 15 when the byte reaches 15 or less (`M()`); a later charge starts from that number. Halo does the same for `5502` and `3524`. After more than 30 minutes without a reading the falling number is dropped and starts again from the voltage level, the same 30 minutes `app.js` `R()` allows for a stored reading, since the mouse may have been charged elsewhere meanwhile; when the cable and the dongle both answer in one poll, the cable's reply decides and the dongle's is not used. A voltage exactly at the table's top entry (4110 mV) gives 0 in `app.js` (no entry above it is found); Halo treats it as the top. Reported working by the #660 owner: on test build 2 the cable keeping the dongle's icon and the power bank starting from the level on battery; on test build 3 the cable showing charging at the last level, and charging with no percentage when the mouse was already on the cable at start; on test build 4 the level on battery within 1-2 points of Pulsar's software and falling one point at a time.

### Dark Project ME5 Pro

The ME5 Pro's 8K receiver (`3554:F5BC`, USB product string `ME5 8k Receiver`)
exposes the CompX control collection `FF02:0002` on interface 1. Its report 8,
command 4 returns the battery percentage, charging flag and voltage using the
Pulsar framing below. The receiver ID, collection and battery command were
verified on a ME5 Pro in [ClickSync issue 13](https://github.com/Nuitfanee/ClickSync/issues/13).
[BatteryHub PR 703](https://github.com/ferloom/Wireless-Device-Battery-Monitor/pull/703)
records a power reply of 30% at 3720 mV. Halo Battery uses the collection with a
17-byte output report and ignores a copy of its battery request if the receiver
echoes it before replying. The owner ran the Windows x64 build with this 8K
receiver and saw 25% in Halo Battery over 2.4 GHz.

On its USB cable the ME5 Pro enumerates as `3554:FB2D` and exposes the same
control collection, as documented in [compx-pair](https://github.com/a-simeshin/compx-pair).
The owner's wired mouse returned `08 04 00 00 00 02 5f 01 0f f8 00 00 00 00 00 00 e0`
(95%, charging, 4088 mV). Both transports use the receiver's tray key. A valid
cable reading takes precedence when both answer. After unplugging the cable, a
silent receiver retains the last level in grey until the mouse reports again.

In a recorded USB charge the firmware rose from 15% to 95% in about three minutes.
At one point it reported 95% at 4164 mV while the vendor software recorded 32%.
The first 100% report (4197 mV) agreed with the vendor within one sampling interval.
On battery Halo Battery shows the firmware percentage directly.

While charging, Halo Battery starts from its most recent live reading on battery
(up to five minutes old) and tracks the voltage target at the rates used in
`HIDUsb.dll` 1.0.0.32 (voltage curve at 0x5e78/0x61c0, charging steps at 0x6425).
For ten-second steps, the estimate gains one point only when the voltage target
is more than ten points ahead. It holds once the target is within ten points, so
the display can stay up to ten percentage points below a steady target during
mid-charge. With a target of at least 95% and a displayed level of at least 85%,
the step interval switches to five minutes.

The step timer counts time while Windows is awake. After sleep, it continues
from the previous estimate. The first fresh USB report of 100% with a valid
voltage of at least 4110 mV immediately confirms full charge, including on
resume from sleep.

When Halo Battery first sees a mouse partway through a charge, the initial
estimate uses the single-report rule (firmware percentage, refined by voltage
above 94%). Diagnostics include firmware percentage, voltage and displayed
level. [Manufacturer's ME5 Pro software download](https://darkproject.ru/products/DP-ME5-2001)

### Pulsar X2 V2 Mini, Pulsar X2 CrazyLight Mini, ATK VXE R1 SE+, VXE R1 Pro Max

**Connection:** 2.4 GHz dongle (3554:F508, 373B:1040, 373B:1085, 3554:F58A, 3554:F505, 3710:5406) and USB cable (3554:F507, 3554:F58F, 3554:F58C, 373B:104B, 373B:1273, 3554:F506, 3710:3414)

17-byte big-endian frames, report id 0x08: command 0x04 asks for the power details and answers with the level in byte 6, the on-cable flag in byte 7 and millivolts in bytes 8-9, with a checksum (0x55 minus the sum of the first 16 bytes) in byte 16. From andrewrabert/python-pulsar-mouse-tool, which also backs the "HID: pulsar" driver in review for Linux; the Kysona M600 and VXE Dragonfly R1 Pro use the same protocol but their ids are not claimed here. The ATK/VXE control panel of the OpenMouse project (@openmouse/protocol, drivers/atk) lists the R1 Pro Max receiver as 3554:f58a and reads it with the same command 0x04 frame, opening the collection with usage page 0xFF02 and usage 0x0002 - the R1 Pro Max dongle has five other interface-1 collections and the first of them is not the one that answers, so that collection is now preferred; a collection whose output report cannot carry the 17-byte frame is skipped, because Windows refuses that write and the refusal looks exactly like a device that is switched off. The framing is also in G-Wolves' own web driver (mouse.xyz), whose Compx class sends the same report-0x08 frame with a checksum of 0x55 minus the sum of the payload. The R1 Pro Max is confirmed on hardware on both of its transports, by the reporter of #87: this provider read the mouse on its stock 1 kHz receiver, on the `ff02:0002` collection, and on its cable the level agreed with ATK's own panel (hub.atk.pro) with the charging flag following the cable in both directions, so the cable id (3554:F58C) is read on hardware as well rather than only claimed from their report. Some R1 Pro Max units enumerate on their cable under ATK's vendor id as 373B:1273 ('VXE R1 PRO MAX') with the same collections; one such unit answered the same frame on its cable (40 %, charging, 3783 mV, valid checksum), so that id is read as the same wired mouse. On either cable id the R1 Pro Max is reported under its receiver's key, so it stays one icon that turns to charging on the cable and back when the cable is out (the old cable keys are offered as aliases, so a saved name, hidden choice or history moves with it). A frame whose checksum does not match is refused rather than shown. The X2 CrazyLight Mini (#164) was tested by its reporter on both of its transports with this same frame - the dongle and the cable both answered command 0x04 with valid checksums, the cable reporting charging - so both of its ids (3710:5406, 3710:3414) are claimed from that report; the app-side reading was confirmed on their run of this branch in #164 - the dongle read 20 %, the same raw level as their own test, and the cable read while charging.

VGN's Dragonfly 4K receiver (`3554:f505`) and the same mouse on its cable (`3554:f506`) follow the same exchange - the receiver lists six vendor pages on interface 1 with `ff02:0002` among them. The receiver is **confirmed on hardware by @TweaknFreak** ([owner confirmation](https://github.com/HeyOkay/HaloBattery/issues/323#issuecomment-6637051514)): the level it showed agreed with the vendor tool's 53 %, so the id is claimed from a working read rather than from the collection shape; the owner later [confirmed the cable and return to the receiver](https://github.com/HeyOkay/HaloBattery/issues/323#issuecomment-6704340833). The maintainer [recorded both ids as confirmed](https://github.com/HeyOkay/HaloBattery/issues/323#issuecomment-6879098152).

ATK HUB 3.2.36 lists `373B:129D` as ATK F1 V3 LEVIATAN+ and `373B:12CC` as Wireless mouse 8k dongle-H. [Windows tests on both connections](https://github.com/HeyOkay/HaloBattery/pull/756#issuecomment-7675335155) confirmed the CompX power query on `ff02:0002` via normal writes and HID `SET_REPORT`. The normal write runs first. Report `08`, command `04` carries the percentage in byte 6 and charging flag in byte 7. [A power-bank test and model queries](https://github.com/HeyOkay/HaloBattery/pull/756#issuecomment-7675696826) confirmed wireless charging status and the LEVIATAN+ model code.

After a live power sample, dongle-H uses the same transport for the CompX model query (report `08`, command `0x10`). Only a valid CID/MID of `(1, 60)` matches the ATK HUB `mouseCidMid` for the LEVIATAN+. This pairing shares the wired key, with a live cable reading taking precedence. The receiver retains its confirmed identity through missed or invalid replies until another valid model answers or the receiver disconnects. Unidentified receivers have a neutral label and a separate key.

`373B:1303` ("Wireless mouse 8k dongle-M", manufacturer `compx`) is a newer 8K receiver of the ATK F1 V3 Ultimate+, reported by an owner on Discord whose mouse read on its cable (`373B:12A9`, the ATK HUB catalog id) but not on this receiver, which was in no table. Its protocol comes from [evren-oct/vigil-watt at `c97adc38`](https://github.com/evren-oct/vigil-watt/blob/c97adc38/docs/hardware/brands/atk.md) (MIT; `docs/hardware/brands/atk.md` and `src/VigilWatt.Core/Plugins/Atk/AtkPlugin.cs`, facts only), measured there on this receiver id: the battery channel is `MI_01` `ff02:0002` with 17-byte output and input reports and no feature report, and it answers the family's power query (report `08`, command `04`, zeros, checksum `49`). All five of that source's queries were answered with valid checksums: `08 04 00 00 00 02 4B 00 10 3A 00 00 00 00 00 00 B2` and `08 04 00 00 00 02 4B 00 10 35 00 00 00 00 00 00 B7` (75 %, flag 0 = not charging, 4154 / 4149 mV). The same source's capture of the wired body `373B:12A9` is `08 04 00 00 00 02 5F 01 10 E2 00 00 00 00 00 00 F5` (95 %, charging). The receiver sends nothing while the mouse is asleep or off, which that source notes is not a protocol difference. late-autumn-gif/mousedock also lists this id as a receiver (name only, no read). Its plugin writes the frame normally and falls back to `HidD_SetOutputReport` when the write fails, so Halo puts `373B:1303` with the dongle-H ids that try the normal write first and HID `SET_REPORT` second. It is asked only on its interface-1 `ff02:0002` collection with a 17-byte (or unknown) output report; the `ff03`-`ff06` collections on the same interface never get the frame, and without that control nothing is sent. Only the read-only power query is sent: no model query. The receiver keeps its own icon, separate from the `12A9` cable's, because no handoff between the two was observed. **Confirmed on hardware:** the owner ran test build 1 (`e08e85bf`) and reported that the receiver's icon appears, its level works and charging shows (reported on Discord, no Diagnostics file).

The ATK MAD R+ uses the same 17-byte report `08`, command `04` frame on interface 1 (`ff02:0002`) across the shared ATK MAD 8K dongle (`373B:1040`, `MAD 8K DONGLE`) and its USB cable (`373B:104B`, `MAD R+`), sourced from [NasirA1991/atk-control at `4822253`](https://github.com/NasirA1991/atk-control/blob/4822253b0b02036f727c130bddf4d6db156e880b/docs/PROTOCOL.md) (`atk_control/protocol.py`, `atk_control/devices.py`). Because `373B:1040` is shared across the MAD R 8K family (MAD R, MAD R MAJOR, MAD R MAJOR+, MAD R+), the receiver uses the neutral name `ATK MAD 8K Dongle`, while the MAD R+ cable maps to the receiver key (`pulsar:373b104b` -> `pulsar:373b1040`) so both transports share one tray icon. Confirmed on Windows hardware: the 8K receiver answered `08 04 00 00 00 02 37 00 0f 3c ... c5` on battery (55%, flag 0, 3900 mV) and `08 04 00 00 00 02 5f 01 0f f0 ... e8` with external power (95%, flag 1, 4080 mV), and the wired USB interface answered `08 04 00 00 00 02 5f 01 0f ec ... ec` (95%, flag 1, 4076 mV). On external power, the mouse firmware jumps to around 95% and drops back to 55-60% after unplugging; Halo Battery shows that reading raw without smoothing.

The ATK X1 Pro 1K dongle (373B:101A, #230), the ATK Fire X 8K (373B:101B) and the Compx keyboard receivers (3554:FA09 - seen on the AULA F75 in #247 and the LEOBOG Hi75C Pro in #257) list the same ff02:0002 control collection and are read with the same frame; the receiver id is shared by those keyboards, so the tray name is the receiver's, not one model's. `FA09` is asked only on its interface-1 control when that takes the 17-byte frame (or its length is unknown): other keyboards on the id have a 20-byte control there and are never sent this frame (#937). The 8K CompX dongle `373B:1278` ("Wireless mouse 8k dongle-L", shared by the ATK F1 V3 Ultimate+ and the A9 Air+) publishes the same `ff02:0002` collection and carries the same level/flag/millivolt bytes, but its firmware **refuses WriteFile** on that collection: the query is sent as HID `SET_REPORT` (`HidD_SetOutputReport`) and the reply is read from the same handle. That transport was measured on this receiver id by [sdparklab/Voltide's ATK provider](https://github.com/sdparklab/Voltide/blob/HEAD/src/Providers/ATKA9AiraddProvider.cs) (MIT); it also found that the checksum, 0x4D over bytes 1-15, is the family's 0x55 rule with the report id counted in. Reported in [#571](https://github.com/HeyOkay/HaloBattery/issues/571): test build 1 read the level on hardware. The same mouse on its USB cable enumerates as `373B:12A7` with the same `ff02:0002` collection and frame - the normal write is tried first, `SET_REPORT` if it is refused - and that is where its charging state comes from: the dongle disappears while the cable is in, so it cannot report the charger. The Corsair Sabre v2 Pro Ultralight (1B1C:2B2A, #290) is the same exchange too:
its receiver publishes ff02:0002 and no ff42 at all, so it is read here rather than by
the bragi path. The Teevolution Terra Pro (3554:F523, #300) is the same exchange behind the 'RapidSync' product string, with its vendor collection on interface 2. Its 1K sibling `3554:F520` is the same reader and is now claimed too; **confirmed on hardware** by @7-1ME in #448 at 100% (4235 mV). The ATK X1 Pro is [confirmed on hardware by @gnrlk3nobi](https://github.com/HeyOkay/HaloBattery/issues/230#issuecomment-6631717770) in #230: it read immediately, the level stayed within about 5 % of ATK HUB in both states (the two apps sample at different moments, so the sign flips), and the charging state followed the cable. The keyboard receiver and the Fire X 8K are still waiting for their testers. The GravaStar Mercury X Pro (#526) is the same exchange: its 4K receiver is `3554:F54B` and the mouse on its cable is `3554:F549`, both from the owner's GravaStar firmware tool log. The owner confirmed it on a 1.18 test build that sent this frame: the level matched GravaStar's software and the charging state followed the cable. In the C# app the cable reading is shown under the receiver's icon, like the R1 Pro Max and the ME5 Pro.

INCOTT's 2K receiver `3554:F53E` ("Compx" / "incott 2K receiver", [#744](https://github.com/HeyOkay/HaloBattery/issues/744)) lists the same CompX `ff02:0002` collection on interface 1 next to `ff03`-`ff06`, so it gets the same read-only power query. This is separate from the INCOTT mice on the PixArt ids `093A:522C`/`622C`, which use feature report `09`. **Confirmed on hardware** by the #744 reporter with an INCOTT HPC02M PRO 2K: the level matches INCOTT's software and charging shows within a minute.

The receiver `3554:F548` ("Compx" / "2.4G Wireless Receiver") came with a GravaStar Mercury M1 Pro ([#819](https://github.com/HeyOkay/HaloBattery/issues/819)). Its interface 1 lists the same CompX `ff02:0002` collection next to `ff03`-`ff05`, so it gets the same read-only power query, on that control collection only: without an interface-1 `ff02:0002` whose output report takes the 17-byte frame (or is of unknown length), the receiver is skipped rather than asked on another collection. ferloom/Wireless-Device-Battery-Monitor also lists this id for the Mercury M1 Pro (`src/drivers/compx.rs`, GPL-3.0, cited only), as reported with the same collections and not confirmed there. The product string names no brand, so the icon is called "Compx 2.4 GHz mouse". **Confirmed on hardware** by the #819 reporter: Halo showed 40 % while GravaStar's software showed 38 %, and charging showed about 10 seconds after the cable was plugged in.

OpenMouse-Project/mouse-protocol at `fbb6b751` (AGPL-3.0, facts only; cited, no code taken) lists more ids on this command-`04` read, all added here as **Unverified** with their own icons: Teevolution `3554:F5BB` and `3554:F522` (`src/teevolution/index.ts`, the Terra Pro family's id list; untested and unnamed there, so the icon says "Teevolution mouse"), and the GravaStar cable `3554:F576` (`src/drivers/gravastar/products.ts`, from GravaStar's Control Hub `cfg.json`; untested there). The same source's Pulsar 4K receiver `3554:F509` and Zaopin receiver `3554:F524` (both read on hardware there) and GravaStar `3554:F575`/`F577` are added by a separate pending change (the BatteryTray port), GravaStar `3554:F548` to its own change (#819), and the VGN F2 Master+ cable `3554:FB57` stays out: VGN's own notes (see the BatteryHub CompX section) say these mice report nothing over the cable, and OpenMouse has no test of it. OpenMouse's ATK client (`src/drivers/atk/hid.ts`, `docs/atk-testing.md`) decodes the reply by its declared length (byte 5 here): the charging flag only when it declares two bytes, millivolts only when it declares four. Halo keeps reading the flag and millivolts at fixed offsets: every real reply in our captures and theirs declares two bytes (so the flag is inside it), the millivolts after it are real on the G-Wolves 8K receiver below (`08 04 00 00 00 02 50 00 0f ad` = 4013 mV) and on LAMZU's Atlantis per OpenMouse's own notes, and the recorded test frames declare zero bytes.

For `3554:F517` and `3554:F515`, polling requires exactly one `ff02:0002` collection on interface 1 per product ID, as reported in [#743](https://github.com/HeyOkay/HaloBattery/issues/743). If the output report length is known, it must be 17 bytes. Missing, ambiguous or incompatible controls skip the poll for that ID without trying other collections.

The Compx 8K dongle `3554:F517` (interface 1 lists `ff02:0002` next to `ff03`-`ff06`) is read with the same frame. alexandrewillame/shark-deck (`docs/protocol/README.md`, GPL-3.0, cited only) documents the `08 04` power poll and its reply on that collection for this dongle id with an ATTACK SHARK V8. The id is shared by several brands, so the icon is named "Cougar Revenger Pro 8K" only when the receiver's product string contains "Revenger" ([#743](https://github.com/HeyOkay/HaloBattery/issues/743): "Revenger Pro 8K Wireless"); any other mouse on it shows as "Compx 8K receiver". **Confirmed on hardware** on the receiver by the [#743](https://github.com/HeyOkay/HaloBattery/issues/743#issuecomment-7704876738) reporter: the icon appears, and it shows charging when the mouse charges from another power source. The mouse reported `5F` (95 %) while COUGAR's software showed 99 %; Halo shows the mouse's own byte. On its USB cable the mouse is `3554:F515` ("Revenger Pro 8K") with the same `ff02:0002` collection on interface 1; that id is read with the same frame and shares the receiver's icon while no `F517` receiver is plugged in, or while the plugged-in one names a Revenger too. Next to an `F517` receiver whose product string names another mouse (or nothing), the cable keeps its own `F515` icon, so it never hides that mouse; no one has tested that mix on hardware. Once the cable is unplugged, the level it left on the shared icon is kept (greyed until the mouse answers on its receiver) only when the cable named a Revenger and every `F517` receiver plugged in names one too; next to any other `F517` receiver the cable's level is dropped, so that receiver never shows the Revenger's percentage. The cable is **confirmed on hardware** too, by the same reporter with [test build 2](https://github.com/HeyOkay/HaloBattery/issues/743#issuecomment-7707976349): on the cable the icon stays and shows the level and charging within about a minute, and it goes back to normal on the receiver.

The ARDOR GAMING Impact PRO's receiver `3554:F53C` ("Compx" / "2.4G Wireless Receiver", [#761](https://github.com/HeyOkay/HaloBattery/issues/761)) lists the same CompX `ff02:0002` collection on interface 1 next to `ff03`-`ff05`, so it gets the same read-only power query. Its product string names no brand, so the icon is called "Compx 2.4 GHz mouse". **Confirmed on hardware** on the receiver by the [#761](https://github.com/HeyOkay/HaloBattery/issues/761#issuecomment-7708071009) reporter: the level was within a few percent of ARDOR's software. With the USB cable in, the receiver stops answering and the mouse becomes `3554:F59A` ("Compx" / "2.4G Dual Mode Mouse"), with the same `ff02:0002` collection on interface 1. That id is read with the same frame. Because the receiver's product string names no brand, it may serve another mouse that answers too, so the cable shares the receiver's icon only on the handoff seen in #761: the receiver was answering, then the cable appeared in the poll the receiver went silent or the next one. Then the cable's live reading (with its charging flag) replaces the receiver's greyed last level, and after unplugging the icon goes back to the receiver. Halo asks the receiver first in each poll to tell. A cable that was already plugged in while the receiver answered, a cable plugged in later than that (the receiver's mouse was already asleep), a cable present when Halo starts, or two such cables at once keep their own `3554:F59A` icon next to the receiver's, so a second mouse on the receiver keeps its own row and level; a receiver that answers next to a cable that took its icon, or a second `3554:F59A` cable plugged in next to it, ends that for as long as the cable stays plugged in. With two `3554:F59A` cables plugged in, Halo reads one of them on the `3554:F59A` icon. A cable appearing as the receiver goes silent is evidence, not proof, that it is the same mouse. The cable is **confirmed on hardware** too, by the same reporter with [test build 2](https://github.com/HeyOkay/HaloBattery/issues/761#issuecomment-7735503159): on the cable the icon stays coloured and shows charging, and it goes back to normal on the receiver.

### CompX mice from BatteryTray

**Connection:** 2.4 GHz receiver or USB cable, CompX `FF02:0002` collection on interface 1.

These ids answer the same 17-byte `08 04` power frame as the
[Pulsar / CompX reader](#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max)
above (level byte 6, charging byte 7, millivolts bytes 8-9, `0x55`-sum checksum). Source:
`qu1ncky/BatteryTray src/providers/oem_mouse.rs @0d0cb99 (MIT)`, facts only (own C# code; that
project marks none of these as tested on hardware). Halo has not tested any of them either.

- Receivers: Pulsar X2 V2 second receiver `3554:F509`, Kysona M600 `3554:F57C`, the unbranded
  "2.4G Wireless" `3554:F524` and "2.4G Wireless Receiver" `3554:F52D` (an ARDOR GAMING Phantom
  PRO V2 was seen behind F52D; both keep the neutral name "Compx 2.4 GHz mouse"), Red Square Kiro
  `3554:FB5A`, GravaStar `3554:F575` / `F577`, VXE MAD R 1K dongle `373B:104D`, Corsair Sabre v2
  Pro MG `1B1C:2B34` and CF `1B1C:2B35`, CHERRY XTRFY `046A:0330` (CHERRY's own vendor id, now
  enumerated by this reader too; the CHERRY keyboard reader keeps its own ids), and the 8K NANO
  dongle `373B:11FE` (listed there for the ATK A9 Ultra Max 2.0; icon "ATK mouse (8K NANO
  dongle)", see below).
- Cables: Kysona M600 `3554:F57D`, the Kiro's cable `3554:F511` (also seen on other makers' mice,
  so it keeps the neutral name "Compx mouse (wired)"), VXE MAD R `373B:103F`, ATK X1 Pro Max
  `373B:1017`, A9 Plus `1115`, F1 Ultimate 2.0 `11E4`, A9 Mini+ `128E`, and the Corsair Sabre v2
  Pro Ultralight `1B1C:2B28`, MG `2B29` and CF `2B25`.

Every id has its own icon (`pulsar:<vid><pid>`). No cable listed here joins a receiver's icon: no
handoff has been observed for any of them, so the receiver is always asked and both show while both
are plugged in. The one exception is the 8K NANO dongle's own cable `373B:12FF`, and only on the observed
handoff (below).

**Link check (command 03), these receivers only.** BatteryTray asks its newer receivers whether
the mouse is linked before the level, because some receivers repeat the last level of a mouse
that is off. The same frame with command `03` (`08 03 00 .. 00 4a`) is answered
`08 03 00 00 00 <len> <linked> ..`: `<linked>` 1 means the mouse is there, 0 that it is off or on
its cable. Halo asks it, on the same handle and before `08 04`, only for the receivers in
`PulsarProvider.LinkCheckPids` (every receiver in the list above except the 8K NANO dongle
`373B:11FE`, which BatteryTray asks for the level alone). "Not linked" ends the exchange without
the level request, so the last reading stays greyed as asleep instead of showing a repeated
level. A refused or missing answer asks the level as before. Cables and every id Halo already
shipped keep their exchange unchanged (no `03` frame).

**8K NANO dongle `373B:11FE` and its cable `373B:12FF`.** The dongle ("Compx" / "Wireless mouse 8k
NANO dongle-L") ships with more than one ATK mouse: BatteryTray lists it for the A9 Ultra Max 2.0,
and the [#544](https://github.com/HeyOkay/HaloBattery/issues/544) owner uses it with an ATK V1 X2.
Its icon is therefore called "ATK mouse (8K NANO dongle)"; the key stays `pulsar:373b11fe`, so
history, a custom name and icon settings carry over from the old "ATK A9 Ultra Max 2.0 (8K NANO
dongle)" name. **Confirmed on hardware** on the dongle by the #544 owner with test build 2
(`f9eaf881`, where it was still named "ATK V1 X2 (8K dongle)"): Halo showed 55 %, the same as ATK
HUB; after unplugging the cable both apps showed 60 % and then 55 % again (the mouse's own jump).
The owner's five Diagnostics files hold four dongle replies on the interface-1 `ff02:0002`
collection (output report 17 bytes): `08 04 00 00 00 02 37 01 0f 5b .. a5` (55 %, flag 1, 3931 mV,
right after plugging in the PC cable), `08 04 00 00 00 02 3c 00 0f 6d .. 8f` (60 %, flag 0,
3949 mV, also with the cable just plugged in), `08 04 00 00 00 02 3c 00 0f 72 .. 8a` (60 %, 3954 mV,
unplugged) and `08 04 00 00 00 02 41 00 0f ad .. 4a` (65 %, 4013 mV, on a wall charger). On the PC
cable the mouse enumerates as `373B:12FF` ("Compx" / "ATK X1 ULTRA MAX 2.0", with an `ff02:0002`
collection on interface 1; the file has no report lengths), and the dongle answers for a few seconds
more, then goes quiet, so test build 2 greyed the icon as asleep. On a wall charger the dongle keeps
answering with the level and voltage rising (60 to 65 %, 3949 to 4013 mV) and byte 7 stays `00`:
the mouse does not report that charge, and Halo does not infer charging from a rising voltage or
level. The dongle's own charging flag is read as before (it was `01` once).

Since that handoff was seen, the `12FF` cable is read with the ATK HUB catalog read below (only on
its one `FF02:0002` collection with a 17-byte output report, normal interrupt write). `12FF` names a
model, not a mouse: a standalone X1 Ultra Max 2.0 on its cable has the same id and the same key. So the
cable shows on the dongle's icon only on the observed handoff (review on
[#933](https://github.com/HeyOkay/HaloBattery/pull/933)). The cable is asked after the dongle. Its
first poll must come while the mouse was on the dongle (the dongle answered, on the same path, in one
of the two polls before), and the dongle must then go quiet. Because this dongle answers for a few
seconds after the cable goes in, a dongle answer up to 20 s after the cable's first poll leaves the
cable undecided: it is not shown yet, and the dongle shows its own reading. A dongle answer after that
means another mouse is on the dongle, and the cable keeps its own "ATK X1 Ultra Max 2.0" icon. With two
`12FF` cables or two `11FE` dongles plugged in, no cable takes the icon. A cable on the dongle's icon
loses it for good when the dongle answers again, leaves or comes back at another path, or a second
cable or dongle appears; the reading the icon kept from that cable is then dropped. That end and the
drop are decided before a cable's control collection is picked, so they also happen in a poll that
reads no cable (two `12FF` cables with valid 17-byte controls, where none is asked). A cable already
plugged in when Halo starts, or plugged in after the dongle had been quiet for two polls, keeps its own
icon. The rule is checked every poll, over every enumerated cable and dongle path, and a decision is
final while that cable stays plugged in. The fold is display only: Halo emits no key alias for it, so
a `12FF` row's saved name, icon, alert levels and history are never moved to the dongle. On the
dongle's icon the cable's reading carries the dongle's name and the cable's charging flag, and a quiet
dongle doesn't grey it. A cable that answers nothing leaves the dongle as before. A new cable next to
the dongle is evidence, not proof, that it is the same mouse, so its reading is never recorded as the
dongle's measurement either (second review on #933): on the dongle's icon it is a held reading, drawn
like a live one but never counted as fresh (the same rule as the other readers' paused rows). Halo's
battery history and day history take no sample from it, and no low, critical, full or charging alert
fires from it under the dongle's key. If the cable turns out to be another mouse, a later split leaves
none of its readings under the dongle. The cost: while the dongle's own mouse shows there on its
cable, its history gets no samples, no "fully charged" alert comes, and the tooltip shows the level
without the word "charging" (the icon still shows charging). The cable gets no `SET_REPORT` fallback:
only the `373B:1278` dongle family (#571) and the LEVIATAN+ pair were measured needing or taking it,
OpenMouse measured the normal write on the ATK `1017` and `1115` cables, and this mouse's dongle
answers the normal write. **Confirmed on hardware** by the #544 owner with test build 3 (`0fd2de5b`,
[comment](https://github.com/HeyOkay/HaloBattery/issues/544#issuecomment-7976934161)): on the dongle
Halo showed 50 %, the same as ATK HUB; with the PC cable in, the same icon kept a level and showed
charging at once (70 %); after unplugging it went back to the dongle, 60 %, not charging. The 50 / 70
/ 60 % steps are the mouse's own readings (its level follows its battery voltage, which rises while it
charges, as in the wall-charger file above). The confirmation has no raw reply bytes for the cable.
Test build 3 still showed the cable on the dongle's icon whenever an `11FE` dongle was enumerated, as a
normal live reading; the handoff rule and the held reading above came with the reviews and have not
been run on hardware. The owner's sequence fits
it (the dongle went quiet a few seconds after the cable went in), but the poll right after plugging in
may show the dongle's own answer before the cable's reading, and if the dongle answered more than 20 s
after the cable's first poll, or Halo was started with the mouse already on its cable, the cable shows
on its own icon. A new test build checks this.

Left out: the VGN Dragonfly F2 cable `3554:FB57` (VGN's own notes, see the
[BatteryHub CompX section](#compx-layout-receivers-and-cables-batteryhub-114), say these mice
report nothing over the cable), the G-Wolves HTX Ultra cable `33E4:5618` (the G-Wolves definition
reads it with the 8K page exchange), GravaStar `3554:F548` (its own change, #819) and the
DAREU / Areson / Endgame Gear rows of the same file (other readers).

### Attack Shark R5 Ultra

**Connection:** 2.4 GHz receiver (373E:0047)

The R5 Ultra uses the R6/R8/M5 Ultra feature-report protocol, recovered from the
vendor WebHID driver by [mohammed-just/attack-shark-r6-cli at b343854](https://github.com/mohammed-just/attack-shark-r6-cli/blob/b3438542106999adb743858f267ddc33a167e7d7/r6ctl.py#L354-L373)
(MIT). A 64-byte feature report with report id 0 carries `02 02 00 83` at bytes
2-5; the reply starts with the `0xA1` marker and carries the battery percentage
and charging flag. Either sourced byte order is accepted only when the flag is
0/1 and the percentage is 0-100; malformed pairs cannot become a live 0% reading.
The provider sends only that read-only battery command, tries each receiver
collection in the reference's order, and sends no configuration, DPI, lighting or
firmware command. **Confirmed on hardware** by the reporter of
[#372](https://github.com/HeyOkay/HaloBattery/issues/372): the R5 read 91 % on its
2.4 GHz receiver. The X820 Ultra on its own receiver (`3151:5006`, product
`2.4G Wireless Keyboard`) reads through the ROYUAN/MonsGeek `0xF7` status query
and showed 100 %; its wired id (`3151:5002`) does not carry a battery command and
is not used. This keyboard status has no charging flag, so charging stays unknown.

### Attack Shark R11 Ultra

**Connection:** 2.4 GHz CompX 8K receiver (3554:FB44)

The pre-cable charging level belongs to one observed session. Receiver loss or
a silent poll more than 300 seconds after the last valid reply drops it. A fresh reply can retain
the hold for up to 330 seconds between successful reads, allowing 30 seconds for
query and scheduling delays beyond the five-minute fullscreen quiet interval.
Longer gaps start a new session using the fresh reply's level. Shorter unobserved
session changes cannot be distinguished by this timing policy.

The receiver publishes the same `ff02:0002` CompX control collection as the LAMZU / Pulsar mice above - next to `ff03` / `ff04` / `ff05` vendor pages - and is read with the same 17-byte report-0x08 frame: command 0x04 asks for the power details, the level is in byte 6, the on-cable flag in byte 7, and byte 16 carries the checksum (0x55 minus the sum of bytes 0-15). Nothing is written to the mouse or keyboard collections; only that one question goes to the control collection. A frame with a wrong checksum, or a level outside 0-100, is refused rather than shown.

Reported in [#525](https://github.com/HeyOkay/HaloBattery/issues/525): the id and the collection are claimed from the reporter's diagnostics. Confirmed on that unit against the vendor software at 90 % and 100 %; the charging flag held at both levels, the level stayed put instead of dropping on the cable, and the state cleared within a poll or two after unplugging.

### iRocks M31R

**Connection:** 2.4 GHz receiver (14A5:C009) and USB cable (14A5:C010)

The same 17-byte Compx frame (command 0x04, level byte 6, on-cable byte 7, checksum 0x55 minus the sum of bytes 0-15) over a **different transport**, measured on hardware by @jimchen5209 in #309:

- The request goes out as a **feature report** on `ff02:0002` (that collection has no output report); the reply arrives as an **input report** on `ff01:0000`, so both collections are opened.
- Replies may carry header **0x09** as well as 0x08; the checksum still counts the header. Bytes 8-9 are always zero on this model (no millivolt field).
- The receiver answers a power query from a **cache** while its mouse is off or asleep, so it is asked command **0x03** (connection status) first: only a valid answer with byte 2 == 0 and byte 6 == 1 means online, and only then is the battery read. Offline: no level is read, and the last online reading stays greyed for 300 s.
- The cable has no offline state and is never asked 0x03; a silent poll reports nothing for it.

Captured examples: `09 04 00 00 00 02 37 00 ... 0f` = 55 %, not charging; `09 04 00 00 00 02 4b 01 ... fa` = 75 %, charging; `09 03 00 00 00 01 01 ... 47` = online, `... 01 00 ... 48` = offline.

**Confirmed on hardware** by @jimchen5209 in #309, on the receiver and on the cable: the level matched the vendor app (80 %), charging showed 90 % and cleared to 85 % when unplugged, the sleeping receiver greyed out and came back, and with both transports connected the wired mouse was shown while the wireless one was greyed until the cable came out.

The **iRocks M49R** receiver `14A5:C018` ("Compx" / "Wireless mouse 2K", [#748](https://github.com/HeyOkay/HaloBattery/issues/748)) has no `ff01` collection: interface 1 lists the standard CompX `ff02:0002` next to `ff03`-`ff06`, like the `3554` receivers. So it is read by the Pulsar/CompX reader with the same read-only `08 04` power query, not by the M31R path above; the M31R ids stay with their own reader. **Confirmed on hardware** by the reporter of #748 with the test build: the M49R icon appears, its level is within 4 % of the iRocks app ([comment](https://github.com/HeyOkay/HaloBattery/issues/748#issuecomment-7705795828)), and it shows charging within a minute of plugging in the cable. Halo shows the mouse's own percentage byte. A slow reappearance after Windows resumes from sleep was also reported and is tracked in #748; it is not yet known whether the receiver or Halo's polling is late.

The **G-Wolves 8K receiver** `33E4:3854` ("G-Wolves Receiver RS", seen with a WARG in [#785](https://github.com/HeyOkay/HaloBattery/issues/785)) lists the same `ff02:0002` collection next to `ff03`-`ff06` and is asked the same `08 04` power query. In #785 the icon stayed greyed for minutes while the mouse was in use, and the Diagnostics showed no frame at all inside the usual 250 ms. This receiver therefore gets up to five more 250 ms waits (1.5 s in all) for the first frame; lavandiI/lamzu-battery waits up to 500 ms for the same reply. The Diagnostics say how many extra waits the reply needed, or that nothing came within 1.5 s. Other CompX ids keep the single wait. With the #785 test build the owner saw no greyed icon in about three days of normal use ([comment](https://github.com/HeyOkay/HaloBattery/issues/785#issuecomment-7828648735)); the Diagnostics sent with it had the reply inside the usual 250 ms, so no late reply has been caught in a file yet.

### Razer Basilisk V3 Pro, Razer Basilisk Ultimate

**Connection:** 2.4 GHz receiver

The standard Razer 90-byte feature report, as used by Synapse and OpenRazer: power class 0x07, commands 0x80 (battery) and 0x84 (charging)

### Razer DeathAdder V4 Pro

**Connection:** 2.4 GHz receiver (1532:00BF)

Same mice protocol: transaction id 0x1F, command class 0x07, command 0x80 answers `02 1f 00 00 00 02 07 80 00 ab`, and raw 0xAB = 171/255 = 67%, stable across polls and unchanged while Synapse runs. Idle, the mouse answers status 04 and keeps its last level on a greyed icon

### Razer wireless mice (other OpenRazer models)

**Connection:** 2.4 GHz receiver or USB cable

The same exchange as the Razer mice above: the 90-byte feature report, command class `0x07`, command `0x80`, transaction ids from OpenRazer's device entries. Pro Click, Pro Click V2 and V2 Vertical, Naga, Viper, DeathAdder, Basilisk, Mamba, Lancehead and others - the model table in [RazerProvider.cs](../src/HaloBattery.Core/Providers/Vendors/RazerProvider.cs) holds the full list. The **Viper V4 Pro** (`1532:00E5` on the cable, `1532:00E6` through the receiver, transaction id `0x1F`) is confirmed on hardware by @amlidos in #333: the level matches Synapse and the charging state follows the cable. The **Basilisk V4 Pro** (`1532:00E3` on its receiver and `1532:00E2` on its USB cable, [#514](https://github.com/HeyOkay/HaloBattery/issues/514)) is in the same table with transaction id `0x1F`; its product string does not contain a "wireless" word, so before the table entry the receiver was skipped as an unknown device. The receiver level is confirmed on the reporter's unit (53 %, matching Synapse), and the cable identity shows charging and clears when unplugged; the reporter confirmed both on test build 2. Battery is only read for the models OpenRazer itself reads.

### Razer newer mouse and keyboard ids

**Connection:** HyperSpeed receiver or USB cable

The same 90-byte feature exchange (command class `0x07`, `0x80` level, `0x84` charging) for ids the table didn't have, with the transaction ids and interfaces from qu1ncky/BatteryTray src/providers/razer_peripheral.rs @0d0cb99 (MIT), which takes them from OpenRazer and its owners' pull requests. Mice, all `0x1F`: Orochi V2 `1532:0095` and `00E0`; Cobra HyperSpeed `00DA` (cable) / `00DB` (receiver); Naga V3 Pro `00E7` (cable) / `00E8` (receiver, interface 3; BatteryTray waits about 100 ms there, this reader re-reads a "busy" answer within its 1 s deadline); Basilisk V4 HyperSpeed `00EA` (receiver) / `00EB` (cable), interface 3; DeathAdder V4 Pro `00EF` (cable) / `00F0` (receiver), newer ids next to the confirmed `00BE`/`00BF`. Keyboards: Pro Type Ergo `02C2` (receiver, `0x9F`, interface 2) / `02C4` (cable, `0x1F`, interface 3); Joro `02CD` (`0x1F`, interface 3); BlackWidow V4 Low-profile TKL HyperSpeed `02D2` (receiver, `0x9F`, interface 2) / `02D4` (cable, `0x1F`, interface 3). None of these product strings needs a "wireless" word: the table admits them. Each id has its own icon. The Pro Type Ultra's cable `0277` stays out (held since the Python reader). **Unverified** on hardware, here and in the source.

### Glorious Model O, O-, D and D- Wireless

**Connection:** 2.4 GHz receiver (258A:2022, 2024, 2023, 2025)

Sinowealth's framed battery query, documented and confirmed on hardware by Rodrigo-200/GloriousBatteryMonitor-Go (crediting AwesomeTy18/GloriousBatteryMonitor, glorious-mouse-battery-system-tray, glorious-indicator and OpenRGB's SinowealthGMOWController): a **feature report**, report id 0, of 65 bytes (id + 64) shaped `00 | 00 00 02 02 00 83 | 00 ...` - DevSel `0x02` wireless, CmdType `0x02` battery, Func `0x83` - then a ~100 ms wait for the RF round trip and a GetFeature of the same report. The answer carries `0x83` at byte 6, the charging byte at 7 (0 = no, non-zero = on the charger) and the level at 8; status byte 1 is `A1` awake, `A2` waking, `A4` asleep. Only positively awake `A1` replies publish a percentage; request echoes and provisional statuses cannot become a false 0%, while genuine awake 0% and 100% remain valid. The receiver publishes vendor collections on `ffa0` and `ffff`; the one whose feature report is 65 bytes is tried first.

The same query, with the same DevSel, is what [korkje/mxw](https://github.com/korkje/mxw) sends to the Model O, O-, D and D- (`src/report/battery.rs`, interface 2; its `SUPPORTED_MICE` table holds the wireless/wired id pairs). Those ids are now in the provider's table - 2022/2011, 2024/2013, 2023/2012, 2025/2014 - with the Model O confirmed, the Model O- confirmed by its owner in #221 (level and charging, test build `glorious-models-test1`), and the Model D and D- **untried** on hardware.

The level is **confirmed in this app on hardware by @gumocska** (#281): the icon appeared and the percentage matched Glorious Core, tracked live for hours and, after the channel-collision fix below, with SignalRGB installed. Charging is confirmed too: the state appears when the cable goes in and clears when it comes out. The percentage stays at the value from the moment charging started and blinks, because the mouse stops answering the receiver over the cable - it is read again when the cable comes out, which is when the real level appears. Charging over a cable is read the way GloriousBatteryMonitor-Go reads it - from the **wired id appearing** (`258a:2011` for the Model O, `DeviceDatabase.cs`), not from the reply: while the mouse charges over USB it leaves the 2.4 GHz link, so the receiver goes quiet and the provider reports the wired id as charging, keeping the last level. Charging from a wall adapter gives no signal at all - the mouse is not talking to the receiver, so there is nothing to read and the icon keeps its last value.

Glorious's feature report is a **shared mailbox**: any app writing report 0 on interface 2 overwrites the answer. With SignalRGB running, its lighting frames go to that report about 28 times a second, every read-back is its status frame (`a1 00 02 08 02 00 01 ff ...`, level `0xFF`), and no reply in a 33-query capture carried `0x83` (#281). The provider tells that case apart from sleep and from its own waking state: a reply from a different exchange (no `0x83` function byte) means another app is writing to the same report, while the exchange's own `A2` waking and `A4` asleep answers are reported as no level yet. When the write itself is refused (`feature write failed`) it says another app holds the feature report and marks that reading stale, without stopping the other collections or mice in the same poll. SignalRGB's own per-device setting decides which of the two happens: with its control of the mouse switched off, both apps coexist and Halo reads normally. No app can win the race by retrying, and HID offers no exclusive claim on a feature report. One capture with Glorious Core open shows Core **suppresses** SignalRGB's writes to the mouse (no lighting frames at all while Core polls), which is why the reading survives next to Core and not next to SignalRGB alone.

Lamzu Tachi no longer borrows this provider or chooses arbitrary vendor
collections. Its separately sourced Aurora diagnostic tester is documented below;
normal Tachi polling remains held.

### SteelSeries Arctis Pro Wireless

**Connection:** `1038:1290` base station.

Preserve the existing `41 aa` status and `40 aa` battery exchange first. Only if
it receives no accepted answer is the sourced report-ID-zero form tried. A valid
off reply or a partially accepted exchange prevents that fallback, following the
review of [#389](https://github.com/HeyOkay/HaloBattery/pull/389). Levels are five
coarse steps (`0/25/50/75/100`); the protocol does not supply charging state.
The PR author observed 75% on hardware. Local validation uses fake HID, including
no reply, refused writes, valid off status and partial/malformed battery replies.

### SteelSeries mice: OpenMouse notes (Aerox and Rival 3 Wireless Gen 2)

Source: OpenMouse-Project/mouse-protocol `src/steelseries/` and `docs/steelseries-testing.md`
@fbb6b751 (AGPL-3.0, facts only; Halo's C# is its own). These notes extend the two sections
below.

- **Aerox 3 Wireless, also observed by OpenMouse.** OpenMouse's hardware notes for
  `1038:1838` show the same dongle exchange Halo sends: `00 d2` answered by `d2 15`
  (discharging, 100 %), and over the cable `92 95` (charging, 100 %) on `1038:183A`. That is
  another project's capture, not a Halo report, so the Aerox 3 Wireless row stays Unverified.
  The same notes say a sleeping mouse makes the dongle answer every query with `40 ff 01`;
  that frame has no `d2` echo and gives no reading.
- **Aerox 5 / Aerox 9 Wireless full charge.** OpenMouse's Aerox 5 and Aerox 9 codecs say a
  fully charged mouse answers with `0x7f` in the level bits (bit 7 is still the charging
  flag), which the step formula `(value - 1) * 5` would turn into 630 %. Halo used to refuse
  that byte, so a full mouse lost its icon. For the Aerox 5 Wireless (`1852`, `185C`, `1860`)
  and Aerox 9 Wireless (`1858`, `1874`) exactly `7f` / `ff` now reads as 100 % (charging when
  bit 7 is set). Every other value above 100 is still refused, and the Aerox 3 Wireless,
  whose full answer is `15`, is unchanged. Not seen on hardware in Halo; Python's test corpus
  treated `d2 ff` as invalid, and the golden replay records that one deliberate difference.
- **Rival 3 Wireless Gen 2 (`1038:1872`).** OpenMouse decodes its `aa 01` answer as a
  two-byte little-endian level with **no charging flag**. Halo's Gen 1 parser took byte 2 as
  charging, so the Gen 2 could show charging from a byte that means nothing. Its charging
  state is now reported as unknown (the level is read as before). The Gen 1 (`1830`) keeps
  its charging byte.

### SteelSeries Aerox 3 Wireless

**Connection:** 2.4 GHz dongle (1038:1838)

The receiver's battery query: it flags its configuration opcodes with `0x40` over their wired values, so the wired `92` stays silent and a 64-byte `00 d2 ...` is answered by a report echoing `d2`. The level byte is the charging flag in bit 7 plus a 1..21 step value (or a direct percentage above 21), as yurtemre7/steel-mouse decodes it; the interface and the product id come from alloyctl's reverse engineering of this exact id, cross-checked against the capture notes at gort818/aerox3-wireless. A level byte of 0 means off or asleep rather than empty, and the 2.4 GHz link sleeps when the mouse is idle - it wakes on the next movement, so a poll that lands on a sleeping mouse simply shows nothing. Works alongside SteelSeries GG; the CS2 Dragon Lore edition (1038:1878) shares the protocol and is included untested The Aerox 5 Wireless (1038:1852, 185C, 1860) and Aerox 9 Wireless (1038:1858, 1874) in 2.4 GHz mode use the same battery exchange in rivalcfg (`0x92` with the wireless flag `0x40`, level `(value - 1) * 5`); the level is confirmed on an Aerox 9 Wireless by @AJD00m in #79 (`d2 04 ...` = 15 %, the same as SteelSeries GG), the charging bit is not tested yet

More ids from qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99 (MIT) (facts only; after flozz/rivalcfg), all on
the same `FFC0:0001` pick and untested on hardware there and in Halo:

- **Prime Wireless** `1038:1840` and **Prime Mini Wireless** `1038:1848`: the
  Aerox `00 d2` exchange and level byte.
- **The cables**: Aerox 3 `183a` / `187a`, Aerox 5 `1854` / `185e` / `1862`,
  Aerox 9 `185a` / `1876`, Prime `1842`, Prime Mini `184a`. A mouse on its cable
  answers the wired command `00 92` (no `0x40` wireless flag) with a `92` echo
  and the same level byte; charging is the byte's bit 7, not the connection.
  Each cable id has its own key and entry: the receiver keeps being asked, and
  while the mouse charges it finds it off and shows nothing. The cable's
  `FFC0:0001` collection is assumed from the receivers'.
- **Aerox 3 Wireless Gen 2** `1038:1890` (receiver, `d2`) and `1892` (cable,
  `92`): another reply layout, `<echo> <status> <level %> 00`, from a Gen 2
  owner's log over a full discharge and charge in rivalcfg issue 276. Status 0
  is on battery, 1 charging, 2 charged (shown as charging). A level of `ff`
  (unknown for about a minute after the cable goes in or out) and the
  `40 ff 00 00` of a sleeping or switched-off mouse give no reading.

### SteelSeries Rival 3 Wireless

**Connection:** 2.4 GHz dongle (1038:1830)

The mouse exchange on the same interface and the same `0xFFC0` configuration collection as the headsets, but not the `b0` request: a 64-byte `00 aa 01 ...` out, answered by a report carrying the level. The two references disagree about the reply and neither has been on hardware here, so both shapes are read: a reply that echoes `aa` (level in byte 1, charging in byte 3, as yurtemre7/steel-mouse reads it) and a 3-byte reply read the way flozz/rivalcfg does (level in byte 0, charging in byte 2, the same request and the same hidapi read). A leading report id byte of `0x00` is skipped, a level above 100 is refused in both shapes, and in the 3-byte shape the charging byte has to be 0 or 1 so a stray report cannot pass as a level - the diagnostics print the raw reply and say which shape was used. The collection is picked by usage page `0xFFC0` rather than by interface number, because the Rival 650 has it on interface 0 (rivalcfg issue #202). Works alongside SteelSeries GG; the Gen 2 revision (1038:1872) is included untested

### SteelSeries Apex Pro TKL Wireless

**Connection:** 2.4 GHz receiver (`1038:1630`); on its USB cable it also enumerates as `1038:1632`

Listen-only: nothing is written to the keyboard. The receiver's `FFC1:0001` collection (interface 4, 65-byte input reports, no output) carries a battery report `12 VV`, and a control-input read (`HidD_GetInputReport`, report 0) returns the latest one as `00 12 VV`. `VV` uses the same coding as the battery byte of SteelSeries' wireless mice in rivalcfg (see the Aerox 3 Wireless above): bit 7 is charging and `(VV & 0x7F) - 1` times 5 is the percentage (1-21). Key and lighting events replace that report with others (`00 BC 00 …`), so the last battery reading is kept for up to an hour. Source: an owner's listen log of `1038:1630` (`00 12 13` = 90 %, matching SteelSeries GG) in ferloom/Wireless-Device-Battery-Monitor#1212, and rivalcfg's level coding. **Level confirmed on hardware** in [#770](https://github.com/HeyOkay/HaloBattery/issues/770): the icon appeared with a level close to SteelSeries GG's.

With the cable in, the receiver's report did not turn to charging in #770; the keyboard then also enumerated as `1038:1632` with the same collections, which it did not without the cable. So while `1632` is present the icon (still keyed on the receiver) shows charging, and `1632`'s own `FFC1:0001` report is read the same listen-only way: a battery report there wins over the receiver's. If only the cable is plugged in, it is shown under the receiver's icon. **Charging confirmed on hardware** in [#770](https://github.com/HeyOkay/HaloBattery/issues/770) with test build 2: with the cable in the icon showed charging (95 %), and it went back to normal within a minute of unplugging. `1632`'s own report then read `00 12 94`, the same `12 VV` battery report with bit 7 (charging) set.

A battery reading taken while `1632` was present is held with that fact: after the cable is unplugged, if the receiver answers with a key or lighting report instead of a fresh battery report, the held reading keeps its level but is no longer shown as charging, whether the charging bit came from the cable's report or the receiver's. A charging bit the receiver reported without the cable is held as before.

The **Rival 650 Wireless** itself (receiver `1038:1726`, cable `1038:172b`, each
its own entry) takes the same `00 aa 01` exchange on that interface-0 collection,
per qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99 (MIT) (after rivalcfg). Untested on hardware there and in
Halo.

### VAXEE wireless mice (3057)

**Connection:** 4K dongle (3057:2001 and the other VAXEE receiver ids) or USB cable

64-byte feature reports `0e a5 <cmd> 01 01` (report id 0x0e, header 0xa5, read 0x01, one data byte), answered by a report that echoes the command with its value in byte 5. Command `0x0b` is the battery in 5 % steps (byte 5 × 5, accepting only raw values 0–20) and `0x10` the charging flag (non-zero = on the cable). The command echo is checked, so a stale reply is refused rather than read as a level. The receiver leaves its answer in the feature buffer after about 100 ms, and a sleeping mouse can ignore the first exchange, so the pair is tried twice 300 ms apart. Matching is by vendor id and the `0xFF05` usage page rather than product id, so the dongle and a cabled mouse are both found; they share one icon, the cable is asked first, and a reading that reports charging wins. A receiver reports its own part number rather than the paired mouse's model, so a reading taken from the dongle is shown as "VAXEE mouse" rather than a part number; a cabled mouse reports its own model. While any `0xFF05` collection remains, a silent mouse keeps its last level on a greyed icon for five minutes (the same `ASLEEP_KEEP` as the other receiver providers) - losing the receiver, or the cap expiring, drops it. The cable and its dongle share one key and one icon, so two VAXEE mice connected at once are merged into a single icon. Ported from [ryanlewis/mousebatt](https://github.com/ryanlewis/mousebatt)'s `src/protocol.rs`, whose VAXEE support was tested on an XE-S behind a VXD02 4K dongle; the battery command comes from [stuffz/mouse-battery-monitor](https://github.com/stuffz/mouse-battery-monitor) and the framing from the [VAXEE Control Center](https://vcc.vaxee.co/) web driver. **Confirmed on hardware in Halo Battery** on an E1 Wireless over its receiver; other models and the cabled path are untested

### Pulsar eS Xlite and eS X2 (eS LINK dongle)

**Connection:** eS LINK dongle (`3710:5602`, sold as the "LINK 8K" dongle) or USB cable (`3710:9604` eS Xlite, `3710:9605` eS X2)

These mice take the VAXEE exchange above (Pulsar markets the eS Xlite as co-developed with VAXEE) on the `0xFF05` usage 1 collection of interface 1. The [Pulsar eS definition](../src/HaloBattery.Core/Providers/Definitions/pulsar_es.json) sends the same 64-byte feature reports, `0e a5 0b 01 01` for the battery (byte 5 x 5 %, raw values 0-20 only, so the `0xff` "not ready" answer is refused) and `0e a5 10 01 01` for charging (1 = charging), and reads each answer back from feature report 14. The ids, the collection and the commands come from Pulsar's own WebHID driver, Bibimbap ([bb.pulsar.gg](https://bb.pulsar.gg/)): its `cfg.json` sends vendor `0x3710` products `0x9604`, `0x5602` and `0x9605` to its `/vMouse` driver, whose device table lists "Pulsar eS Xlite" with mouse id `0x9604` and dongle id `0x5602`, plus a model variant "eS X2" for mouse id `0x9605` that it picks from the mouse id the dongle reports. Only facts were taken from that driver, no code. Two of its reply rules are followed: a reply whose command byte is `0xff` (busy) is skipped, and so is a reply to the asked command whose status byte (byte 3) is 3 (pending); the next read is used instead. Like the web driver, a mouse on its cable counts as charging. Unlike it, Halo still asks the charging command on the cable, and a cable that doesn't answer it keeps its level with charging unknown; a dongle that doesn't answer it does the same.

The ids are explicit and limited to vendor `3710`, so Pulsar's CompX and Sonix receivers (read by the Pulsar provider) and every other `3710` id are never opened by this reader, and the VAXEE reader itself still enumerates only `3057`. The dongle and the eS Xlite cable share one icon and history (the handoff the reporter confirmed): the cable is asked first, the dongle is still asked, and the cable reading wins unless only the dongle reports charging. The dongle doesn't say which eS model is paired, so its reading is shown as "Pulsar eS mouse"; the cable shows "Pulsar eS Xlite". The eS X2 cable has its own icon and history (a second group in the definition, key `pulsar_es_x2`), so a USB eS Xlite and a USB eS X2 plugged in at the same time show as two icons, each with its own level, and one going quiet keeps its own greyed level instead of losing it under the other. The cost: until an eS X2 owner confirms the dongle-to-cable handoff, an eS X2 that moves from the dongle to its cable shows the cable as a second icon rather than taking over the dongle's. If the dongle stays plugged in but silent, its old icon keeps the last level greyed (asleep) for up to five minutes after its last answer, next to the live eS X2 cable icon, and then disappears; the dongle doesn't report which model is paired, so Halo doesn't guess that the two are the same mouse. A silent mouse keeps its last level on a greyed (asleep) icon for five minutes. The reader shares the VAXEE toggle under Device types, now labelled "VAXEE / Pulsar eS mice".

Evidence: the reporter of [#794](https://github.com/HeyOkay/HaloBattery/issues/794) (eS Xlite on the dongle, Halo 2.0.0, level shown in Pulsar's app) listed `3710:5602` "Pulsar eS LINK Dongle" with `0001:0006` on interface 0 and `0001:0002`, `ff00:0001`, `ff05:0001`, `000c:0001` and `0001:0080` on interface 1. BatteryHub's device-request form logged the same dongle, and once the mouse on its cable (`3710:9604`), with 64-byte feature reports on `ff00:0001` and `ff05:0001`. **Confirmed on hardware** for the eS Xlite by the [#794](https://github.com/HeyOkay/HaloBattery/issues/794#issuecomment-7735786428) reporter: on the eS LINK dongle the icon showed 100 %, matching Pulsar's web driver, and on the USB cable (`3710:9604`) the icon switched to charging / fully charged; the Diagnostics taken on the cable show "Pulsar eS Xlite: 100%, fully charged". The eS X2 (`3710:9605`) is **unverified**: its cable id comes from the web driver's table only.

### WLmouse Beast X and Beast X Mini Pro

**Connection:** 8K or 1K receiver, or USB cable

The same feature-report exchange as the Beast X Max (`00 00 02 02 00 83` out, `a1 00 02 02 00 83 <charging> <battery %>` back), on the vendor collection `ffff:0000`. The provider's receiver table lists `0xA887` (Beast X), `0xA868` (Beast X Mini Pro), `0xA856` (Beast X V2 8K receiver) and `0xA860` (Beast G 8K receiver) with `0xA861` as the Beast G cable; only the Max is confirmed, the rest are not. The V2 and Beast G ids and their cable pairing come from BatteryHub's `src/drivers/wlmouse.cpp`, which reads the same query on the same collection. `qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT)` leaves `A887` (and `A888`) out, saying those Beast X receivers never answer this query; Halo keeps `A887` because incconutwo/mouse-battery-tray (MIT) lists it in its Beast X family table, where this query comes from. Neither side has a Halo hardware result for `A887`: a reporter's diagnostics would settle it.

### WLmouse Beast X Max

**Connection:** 8K receiver (`36A7:A880`) or USB cable (`36A7:A881`).

Use the existing report-0 feature query on `ffff:0000`. The protocol framing
and preferred collection come from
[incconutwo/mouse-battery-tray, devices.py](https://github.com/incconutwo/mouse-battery-tray/blob/main/devices.py#L80-L175).
The cable identity is confirmed by the owner's 22 November 2026 capture:
`WLMOUSE BEAST MAX`, interface 2, `ffff:0000`, reply
`00 a1 00 02 02 00 83 01 60 00 00 00` = 96% and charging through the production
transport. The owner also confirmed the updated Desktop build works both on
the cable and after unplugging it back to the receiver.

Active requests are limited to the seven explicit PIDs (`A887`, `A868`, `A856`,
`A860`, `A880`, `A881`, `A861`) on `ffff:0000`. Other collections and unlisted
identities receive no
feature query; the existing passive vendor heartbeat fallback is retained.
For the Max and other documented shared-icon pairs, a valid wired battery
reply skips the matching receiver even before the charging flag changes.
Only the device-reported flag confirms charging. If the cable fails to answer
or is unplugged, the receiver remains available under the same device key.
Silent-device backoff is unchanged.

### WLmouse Sword X 8K

**Connection:** 8K receiver (`36A7:A878`).

The same report-0 feature query as the Beast X Max on `ffff:0000`. The owner's
diagnostics in [#603](https://github.com/HeyOkay/HaloBattery/issues/603) show
interface 2 answering `00 a1 00 02 02 00 83 00 2b 00 00 00` = 43 %, on battery.
Active requests stay limited to the explicit PIDs; this identity was added to
that list to restore querying of this receiver. The receiver is passive - it sends
no heartbeat of its own - so an unlisted identity showed nothing at all rather
than a stale level. Charging has not been observed on this model, and its cable
identity is unknown.

### WLmouse Beast X Pro

**Connection:** 8K receiver (`36A7:A870`) or USB cable (`36A7:A871`).

The same report-0 feature query as the Beast X Max on `ffff:0000`, sent only to
these two listed PIDs. The ids come from WL MOUSE HUB 1.0.47's own model table
(`gm.wlmouse.gg/Config/env-models.json`, entry `BEAST X PRO`: `PIDWireless4K8K`
`A870`, `PIDWired` `A871`), which describes it with the same entry shape and
`IsNewProtocol` flag as the confirmed `BEAST MAX` and `SWORD X`. The 1.18.0
diagnostics in [#720](https://github.com/HeyOkay/HaloBattery/issues/720) show
the A870 receiver with `ffff:0000` on interface 2, like the Sword X 8K receiver,
and no heartbeat on its other vendor pages: like the Sword X, it showed nothing
because it was not on the list. The owner confirmed the receiver with a 1.18
test build that sent this query, and that the icon shows charging with the
charging cable plugged in (97 %, charging). Whether that reading came from the
`A871` cable id or from the receiver's own charging byte isn't known, so the
cable id itself is still unverified. The receiver and the cable share one icon,
and a charging cable wins.

### WLmouse Huan, Strider, Ying and Beast X V2 cable (BatteryTray)

**Connection:** 8K receiver or USB cable, `ffff:0000` on interface 2.

The same report-0 `0x83` feature query as the Beast X Max, for ids from WL MOUSE HUB's model
table as `qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT)` lists them
(facts only; untested there and in Halo): Beast X V2 cable `36A7:A857`, the Huan / Huan M 8K
receiver `A863` with cables `A864` and `A859` (the table doesn't say which cable is which model, so
both carry both names), Strider `A872` / cable `A873`, Ying `A874` / cable `A875`. Unlike the older
WLmouse ids, which share one icon and let a charging cable skip the receiver, each of these has its
own icon (`wlmouse:36a7<pid>`) and its own five-minute asleep hold, and every one is asked; no
cable joins a receiver's icon. They get no passive heartbeat fallback (the source reads them only
with the feature query). The 1K receiver `A882` stays unlisted: the recorded Python tests use it as
the id that must get no feature query, and its paired-mouse answer (page 00 command 8B, as on the
LAMZU shared receivers) is therefore not read either.

### Akko Verge S9 Ultra

**Connection:** 2.4 GHz dongle (`36EB:1087`, product `Akko S9 Ultra_Dongle`); Bluetooth carries a level through Windows and needs no reader here.

The dongle is one HID interface (interface 3) whose reports are 64 bytes with **report id `0x02`**, next to the headset's audio interfaces. The vendor app's traffic was captured with USBPcap in [#505](https://github.com/HeyOkay/HaloBattery/issues/505):

    request  02 10 01 00 00 ...   link status:  02 10 01 00 01 ...  headset on
                                                  02 10 01 00 00 ...  off or out of range
    request  02 12 01 00 00 ...   battery:      02 12 01 00 64 ...  100 %
                                                  02 12 01 00 63 ...  99 %
                                                  02 12 01 01 00 ...  no level reported

Every frame ends with a two-byte trailer over its first 62 bytes (the all-zero `02 10 01 00` request carries `4B 43`, the all-zero `02 12 01 00` request `71 12` and the `02 10 01 00 01` reply `71 E1`; fitted to all 16 distinct frames in the captures). The provider checksums its requests and refuses a reply whose trailer does not match. Byte 4 is the level, a plain 0-100 percentage; the two captures read 100 and 99 while the vendor app showed the same numbers. Byte 3 reads 0 whenever a level came back and 1 in the one phase where the vendor app had no value either, so its meaning is not established and it is logged only. **The dongle exchange has no charging flag, and the vendor app did not show charging on the dongle either** - `charging_known` stays False rather than guessing. The vendor app's `0x03` frame (a 16-byte value at startup) was not needed by any later battery read and is not sent.

**Charging is on the PC cable.** Plugged in over USB the headset enumerates as `36EB:0087` (`Akko S9 Ultra_USB`, interface 3 is the same report-2 exchange) and the dongle's link goes down (`02 12 01 01 00`, no level). The vendor app shows that wired device as a separate *Charging* card without a percentage, and the wired device's own `02 12` reply carries `BC` at byte 4 - outside the 1-100 range, and the app shows no number then either - so the reply is not decoded here. The wired id's presence is the charging signal, the same way it is on the Rapoo and Corsair models: the icon keeps the last level from the dongle and shows charging. A wall charger does not enumerate and cannot be seen. **Confirmed by the reporter of #505**: the dongle level and the cable charging state both work.

### Ninjutso Sora V3 (093a:eb02)

**Connection:** 2.4 GHz receiver `093a:eb02` or USB cable `093a:e010`; the
vendor collections are on usage page `0xFF01` (main) and `0xFF00` (secure); only
`0xFF01` is asked, because no source or capture shows report 6 on `0xFF00`.

The Sora V3 uses the current NinjaForce WebHID protocol, not the Sora V2
report-5 protocol. Battery and charging are two separate read commands on
feature report 6, with a 15-byte packet:

    request  12 00 00 01 00 00 00 ...   battery
    request  11 00 00 01 00 00 00 ...   charging
    reply    06 <cmd> 00 00 01 00 01 00 <value> ...

The first data byte is the level (0-100) or the charging flag. The cable is
queried first when both connections are present, so charging follows the
cable; the receiver reports the same level wirelessly. The source is
OpenMouse-Project/mouse-protocol's Ninjutso codecs and driver, derived from the
NinjaForce client; it is not marked hardware-verified there. Tested by
@Cynersi on both connections: the wireless level and the cable level matched
NinjaForce, and the cable showed charging.

### NZXT Lift Elite Wireless (1e71:2101)

**Connection:** 2.4 GHz receiver (enumerates as "NZXT Lift Elite Dongle"); the
same mouse on its USB cable enumerates as `1e71:2129` and speaks the same
protocol, so both ids are read.

No open-source project reads this mouse's battery (OpenRGB covers the wired
Lift's LEDs only), so the protocol comes from a USBPcap capture of NZXT CAM
talking to the dongle ([#148](https://github.com/HeyOkay/HaloBattery/issues/148),
2026-09-30). CAM speaks in 64-byte reports that start `4e`: a request on
interrupt OUT, `4e 02 81 00 b0 ..` (02 = the mouse behind the dongle, `81` =
read a property, `b0` = the telemetry one), answered on interrupt IN with
`4e 02 97 ..` about 25 ms later, after a `4e e5` acknowledgement. In the
reply, bytes 17-18 little-endian are the battery percent (the captures hold
77 then 78 across the reporter's charging session, and 84 while wired) and
bytes 8-9 are the cell voltage in millivolts (4093 wireless, 4348 while
charging); byte 22's low bit reads 1 while the mouse is on its charging cable.
The wired id (`1e71:2129`) carries the identical `ffca:0001` collection and
was read by CAM with the very same request. The flags byte 7 and the
rest of the frame are not decoded and nothing is guessed from them. The
conversation rides the `ffca:0001` collection (the same page OpenRGB uses for
the wired Lift), picked by usage page. **Confirmed on hardware** by @MrBeat93:
both connections read (2.4 GHz and USB cable); the level tracks CAM (one step
above its smoothed panel) and charging follows the cable. While NZXT CAM
itself is open the dongle stops answering this request - the app keeps the
last value on a greyed icon, so live readings want CAM closed.

### Redragon M916 Pro 4K

Source: [dongkid/g49-web-control](https://github.com/dongkid/g49-web-control/tree/da76cef7822741421a7612f1db4bbdb18d199dfd),
`js/protocol.js` lines 48-79 (IDs and FF04), 581-603 (packet/checksum),
`js/mouse-api.js` lines 164-185 (battery), `js/transport.js` sendPacket/readResponse.
Receivers `3554:F54C/F54F/F55F`, cables `3554:F54E` and `3554:F54D`: output report 8, command 04,
zero address/payload, 17 bytes including report ID, checksum making the sum 55.
On Windows read only FF02:0002 with a 17-byte output report. The source's WebHID
FF04 filter describes the grouped USB device; the Windows FF04 collection has no
input/output report and only an 8-byte feature report, so it cannot carry this
exchange. FF02 carries 17-byte input/output report 8, as in the existing CompX
reader. No interface fallback, heartbeat, flash or configuration writes.
The existing CompX parser checks report ID, command, checksum and percentage
0..100; this model additionally rejects charging flags outside 0/1 and level 0,
as the source's readBattery does. Percent is wire byte 6, charge byte 7.
Do not merge the cable with an arbitrary receiver: several receiver variants are
possible and no pairing identity has been established. A real Windows poll on the
F54F receiver returned `08 04 00 00 00 02 46 00 0f 8c 00 00 00 00 00 00 66`:
70%, discharging, 3980 mV, valid checksum. The `F54D` cable is confirmed below;
the `F54E` cable and the `F54C` and `F55F` receivers remain unverified, and no
reading has been compared with the vendor app at the same time.

The cable id `3554:F54D` (product string "3-Mode Mouse") is not in the source;
it comes from a K1NG M916 PRO 4K owner's Diagnostics
([#857](https://github.com/HeyOkay/HaloBattery/issues/857)), whose `F54F` receiver
reads with this query and whose cable shows the same `FF02:0002` collection on
interface 1. It is read like `F54E`, on its own icon. **Confirmed on hardware**
by that owner: the wired icon appeared and its level rose from 75 % to 95 % over
about 4.5 minutes, charging showed while the cable was in, and after unplugging
the `F54F` receiver's icon came back within about 33 seconds (85 %, then 80 %,
not charging). Redragon's Mouse Drive Beta lists `F54D`, `F54C` and `F54F` under
`3554` in its device logs. The other cable id `F54E` and the other receivers
remain untested.

### ATK X1 Ultimate

**Connection:** receiver `373b:108c`, report `05` on `ffb3:0001`, or USB cable
`373b:108b`, report `04` on `ffb2:0001`.

[AtkNearlinkProvider](../src/HaloBattery.Core/Providers/Vendors/AtkNearlinkProvider.cs)
uses ATK HUB 3.2.28's Evision power query: a 63-byte payload with a little-endian
request code, command `1a` and zero remaining payload. The complete reply carries
percentage at byte 8 and charging at byte 9. Only these two sourced identities
and collections are queried. The versioned vendor source and the receiver/cable
hardware follow-up are retained in the [ATK X1 Nearlink evidence](protocol-fixture-evidence.md#atk-x1-nearlink-versioned-evision-vendor-source).
Those earlier hardware replies do not constitute a new C# runtime test.

### AULA V9 Max+

**Connection:** `320f:22a0` receiver or `320f:22b7` USB cable, `ff1c:0092`.

[LofreeProvider](../src/HaloBattery.Core/Providers/Vendors/LofreeProvider.cs)
retains the AULA HUB CDP capture and hardware replay from PR #327. Report `04`
uses the captured 32-byte START (`01`), power (`1a`) and END (`02`) frames,
with bounded acknowledgement waits. The reply's payload byte 7 is the 1-100
percentage and byte 8 is charging state 1 or 2. A separate `aa` link report can
mark the mouse offline. The cable is preferred and both transports use one icon.
This mouse path is separate from Lofree keyboard transactions and the AULA
keyboard receiver reader; their shared framing does not admit other products.

### DAREU A950

**Connection:** `260d:1074` A950 receiver or sourced alternate `260d:1084`.

[DareuProvider](../src/HaloBattery.Core/Providers/Vendors/DareuProvider.cs)
sends the 17-byte CompX `08 04` battery feature report on `ff02:0002` and reads
the separate `ff01:0000` input collection. Reply `09 04 00` carries percentage
at byte 6 and charging at byte 7; its checksum must make the frame sum `55`.
[Independent source and capture evidence](protocol-fixture-evidence.md#dareu-a950-compx)
pins MousePower's exchange and records a 90% hardware reply on `1074`.
The alternate `1084` target remains unverified on hardware.

### EWEADN S9 and H2

**Connection:** receiver `089d:062f`, collection `ff01:0010`.

[EweadnProvider](../src/HaloBattery.Core/Providers/Vendors/EweadnProvider.cs)
uses the EWEADN hub's read-only device-info command `30`, in a 33-byte output
report beginning `00 30`. The input reply begins `30 00`; bytes 4-7 contain
the device id (`M156` = S9, `M302` = H2), byte 12 charging and byte 13 percentage.
The reader bounds retries, validates the level and keeps the previous reading
offline after silence. Only the receiver collection is queried: cable identity
`088d:062e` has no sourced battery exchange and is deliberately skipped.
The current model table establishes support for both names; hardware confirmation
in Halo is not established by that table.

### Finalmouse UltralightX

**Connection:** `361d:0100` receiver, vendor page `ff00`; the firmware-only USB
cable identity is not queried.

[FinalmouseProvider](../src/HaloBattery.Core/Providers/Vendors/FinalmouseProvider.cs)
implements XPanel's output report `04` and input report `05`: link command
`24`, percentage `26`, fallback voltage `05` and charging `25`. The sourced
packet framing and [earlier hardware replies](protocol-fixture-evidence.md#finalmouse-ultralightx)
are retained separately from the implementation. That unit did not answer the
percentage command, so its level came from the voltage curve. Charging raises
the voltage and can overstate this estimate; no alternate curve is invented.

### LAMZU Thorn

**Connection:** `3554:f510` 4K receiver or `3554:f50f` USB cable, `ff02:0002`.

[LamzuAtlantisProvider](../src/HaloBattery.Core/Providers/Vendors/LamzuProvider.cs)
uses the Atlantis-generation CompX `08 04` power exchange: a 17-byte report with
percentage, charging and big-endian millivolts, checked against the checksum
including the report id. This is separate from Maya X's feature query.
The [source and hardware evidence](protocol-fixture-evidence.md#lamzu-thorn--atlantis-generation-compx-protocol)
records the Thorn receiver and cable reading 95%, with charging on USB; the
shared source product table does not verify every model behind those ids.

### Rapoo VT7 and VT9 Pro V2

**Connection:** VT7 Gen 2 receiver `24ae:1413` or cable `24ae:4613`; VT9 Pro V2
receiver `24ae:14a9` or cable `24ae:46a9`.

[RapooProvider](../src/HaloBattery.Core/Providers/Vendors/RapooProvider.cs)
passively reads Rapoo HUB Gen 2 report `07`: byte 7 is the state (1 on battery,
2 or 3 charging; see [Rapoo VT mice from BatteryTray](#rapoo-vt-mice-from-batterytray)) and byte 8
the percentage. The VT9 Pro V2's cable `24ae:46a9` shares its icon. No output, feature, configuration
or mode command is sent. The source record identifies Rapoo HUB's Gen 2 report
layout; the older original VT9 Pro uses its separate [captured BB/B0 reader](#passive-inphic--attack-shark-and-rapoo-readers).
Halo hardware confirmation for the Gen 2 models is not established here.

### Mice added from BatteryTray (other brands)

Ids and protocol facts from [qu1ncky/BatteryTray](https://github.com/qu1ncky/BatteryTray) at
`0d0cb99209a38fb96aaddb406ffbb043af733a2e` (v2.4.14, MIT), taken as facts only: Halo's code is its own.
Every device below is **Unverified** in Halo; BatteryTray marks only the ARDOR GAMING Renegade and the
AJAZZ T520 Max as tested on hardware. Wherever a receiver and a cable are both listed, each keeps its own
icon, the receiver is always asked, and a cable is never folded into the receiver's icon.

- **ARDOR GAMING Renegade**, receiver `25A7:FA4A` (`src/providers/oem_mouse.rs`): the Areson feature
  request on `FF02:0002` and report-9 reply on `FF01:0000`, read by `AresonProvider` like `FA07` / `FA08`.
  The level comes in tens: the owner's capture there read a level byte of `07` while Ardor's software
  showed 70 %.
- **Endgame Gear XM2we / OP1we on its cable**, `3367:1960` (`oem_mouse.rs`): the same 17-byte `08 04`
  feature request and `09 04` reply as the `1961` receiver, on the cable's own `FF02:0002` / `FF01:0000`
  pair. Only the battery is asked (no `03` link query, since the cable is the mouse itself), and the
  reading is always online with the reply's own charge byte.
- **Glorious** (`src/providers/devices/compx_page.rs`): receivers `258A:2027` (Model O PRO Wireless,
  cable `2015`), `2031` (Series One PRO Wireless, cable `2018`), `2039` (Series 2 PRO, cable `201D`) and
  `2035` (Model O 2 PRO 4K/8KHz, cable `201B`) on the same page-00 command-83 report-0 query; the cables
  `2019` (with the `2033` receiver) and `201C` (with `2036`) join the existing rows. BatteryTray calls
  `2033` "Model O 2 PRO" and `2036` the "Model D 2 PRO 4K/8KHz"; Halo keeps its existing names. As for the
  other Glorious rows, a present cable id only marks the receiver's reading as charging.
- **Attack Shark R5 Ultra cable `373E:0046`, R6 (`0022` receiver, `0021` cable), R8 (`003B` / `003A`),
  CRDRAKO KO-ONE (`006B` / `006A`), LunaFury LUNA33 (`0033` / `0032`) and TYPE33 (`0084` / `0054`)**
  (`compx_page.rs`): groups of the `attackshark_r5` definition. Feature report 0, 65 bytes, on the vendor
  collection that declares it (`FFFF`, 65-byte feature report): `00 00 00 TT 02 00 83`, with target `TT` =
  `02` (the mouse) except on the three cables `006A`, `0032` and `0054`, which answer only when asked as
  the device itself (`00`). The reply read back is `A1 00 TT 02 00 83 CC LL` (report id first): `CC` 1 =
  charging, 2 = full on the cable (both shown as charging), `LL` the percentage. Any other status (`A0`
  busy, `A2` refused, `A4` no mouse) is no reading, and so is a level of 0 on either connection: a receiver
  answers that for a mouse that is off. The R5 Ultra receiver group is unchanged.
- **Keychron 8K mice on their cable**, `3434:D049` (M6 8K), `D050` (M3 8K), `D051` (M3 Mini 8K), `D052`
  (M2 8K), `D053` (M4 8K), `D054` (M1 8K), `D055` (M2 Mini 8K), `D056` (M7 8K) and `D060` (M6)
  (`src/providers/devices/mice_platforms.rs`, from the Keychron Launcher's 8K list): the M5's `B3 06`
  exchange on `FFC1:0001`, level in bits 0-6 of byte 20 and charging in bit 7.
- **AJAZZ AJ179 cables** `248A:5C2E` and `5E2E` (`mice_platforms.rs`): the same 33-byte `10` device-info
  read as the `5D2E` cable. They are looked for in the same enumeration as `5D2E`, which runs only when the
  `249A:5C2F` receiver gave no reading, and each keeps its own icon ("AJAZZ AJ179", USB cable).
  BatteryTray reads byte 12 of the info frame as the power flag and byte 14 as "the receiver reaches the
  mouse", and names the mouse from model bytes 4-7 (`M179`, `M603`); Halo's confirmed AJ179 V2 MAX reads
  byte 14 = 0 as charging and its capture carries the model `N625`, so the parse and the name are
  unchanged.
- **AJAZZ / K-Snake / MCHOSE mice of the `2255` family on their cable**, `A8A4:2255`
  (`src/providers/ajazz_mouse.rs`): the MCHOSE G7 reader's `55 30 A5 0B 2E 01 01 01` output request on
  `FF01:0010` only, the `AA 30` reply's byte 8 the level and byte 9 the charging flag; named from the
  product string. BatteryTray tries two other forms of the request first (the checksummed
  `55 30 A5 CC 2E` and the web panel's `55 30 A5 0B 2E 01 01`); Halo sends only the form confirmed on the
  G7. `A8A4` is enumerated after the four existing MCHOSE vendor ids.
- **AJAZZ T520 Max**, receiver `A8A5:2266` and cable `A8A4:2266` (`ajazz_mouse.rs`, tested there with
  firmware `20250830111206-T520-3395`): first the read-only model report `55 52 01 00 1A`, answered
  `AA 52 ..` with the firmware id's length in byte 8 and its text from byte 9; only when the id is exactly
  that firmware is the battery asked, with the same G7 request. The reply must read
  `AA 30 A5 .. 0A 01 01 01 LL PP` (`PP` 0 or 1), and a 0 on battery is refused. The mouse can report 100
  while it charges before it is full, so a charging 100 shows charging without a level. Another firmware
  gets no battery request (its id goes to Diagnostics).
- **MCHOSE cables on `3837`** (`mice_platforms.rs`, ids from M HUB): L7 Pro+ `4015`, A7 V2 Ultra `4019`,
  A7 V2 Ultra+ `4021` and A7 V2 Pro+ `4023` on the inverted `06` status (as the A7 V2 Pro's `4018`), and
  the newer mice's cables `4026`, `4027`, `4029`, `402A` and `4030`-`4038` on the `0900` device-info
  frame (as the K7 V2 Ultra+'s `4028`), all on `FF01:0001` on any interface. Unlike the receivers, which
  share the `mchose:3837` icon, each cable has its own. M HUB's receivers `1016`, `102C` and `102D` are in
  BatteryTray's list as well, with no more evidence than before, so they stay held.
- **DAREU A980 Pro**, receiver `260D:1131` and cable `260D:1148` (`mice_platforms.rs`): the EK75 Pro's
  Togran feature exchange (report `0A`) on the consumer collection `000C:0001`. The cable answers on slot
  0; on the receiver the slot list (`00 A0`) is read and only a slot holding device id `1148` is asked
  (`07 80`: status 1 = charging, level, maximum). BatteryTray reads whichever mouse is first in the list;
  Halo stays with the one model it names.

Left out on purpose: the Endgame Gear OP1w 4K cables `3367:1972` / `1984` (the 4K reader stays held, and
the golden corpus records `1972` as an identity that reader refuses), and the MCHOSE receivers above.

## Mice and keyboards

### ATK V75X

**Connection:** 2.4 GHz receiver (`320F:5088`, product `ATK V75X 2.4G Dongle`) and USB cable (`320F:5055`, product `ATK V75X`)

Read-only battery command from [ATK HUB](https://hub.atk.pro/), Evision keyboard controller in [`keyboard-info.util-D8BvmqVT.js`](https://bpcdn.atkgear.com/hub-v3/production/3.2.29/static/keyboard-info.util-D8BvmqVT.js) (driver 3.2.29). The dedicated ATK keyboard provider ([AtkKeyboardProvider.cs](../src/HaloBattery.Core/Providers/Vendors/AtkKeyboardProvider.cs)) handles this exchange. On vendor collection `FF1C:0092`, send output report `04` followed by 31 bytes: a little-endian request id, command `1A`, then zeroes. The input report echoes the id and command; payload bytes 7 and 8 are percentage and charge state (`1` = charging on the tested V75X; `2` is also accepted, as in ATK's driver). Reject unrelated replies, nonzero offsets and levels above 100. The product string is required because other keyboard brands share this VID/PID. No configuration handshake is needed. **Confirmed on a real V75X receiver**: three matching 59% discharging replies on 2026-10-20. Charging was subsequently verified on the same 2.4 GHz receiver: `04 01 7b 1a 00 00 00 00 3c 01 ...` reported 60% with the charging cable connected, then `04 01 7c 1a 00 00 00 00 3e 00 ...` reported 62% and not charging after unplugging. State `2` remains a vendor-documented charging variant, unverified on this unit.

On the cable the keyboard answers the same request on the same `FF1C:0092` collection: **confirmed by the PR author on a real V75X** in [#368](https://github.com/HeyOkay/HaloBattery/pull/368) on 2026-11-09, three replies `04 0n 01 1a 00 00 00 00 5b 01` (91%, charging). Cable and receiver share one icon; when both are connected the cable is read. The cable powers the keyboard, so it is read on every poll without the typing pause below. After switching back to the receiver, the last level is kept but not the charging state.

Battery queries pause after ten seconds without input from this ATK keyboard.
A Windows Raw Input listener reads device headers only, retains no key contents,
and ignores mouse input, other keyboards and vendor battery reports. While typing,
a good reading is reused for five minutes before the next request, and a failed
request is not repeated within 30 seconds. An ATK key event wakes the poll loop
only when a request is due, at most once per 30 seconds, so bursts of typing do
not trigger repeated polls of every device. While idle, the tray icon keeps its normal appearance and percentage; the right-click menu alone identifies the value as cached and polling as paused
and does not claim a current charging state. Startup waits for typing rather
than waking an idle keyboard; a failed listener also leaves queries paused.
No protocol or sleep-setting writes are introduced. Physical sleep still needs
an idle test on the keyboard; absence of battery requests alone is not a power measurement.

### Reccazr R66

**Connection:** 2.4 GHz receiver (`320F:5088`, HID product string `Wireless Gaming Keyboard`).

The R66 answers the same ATK/Evision battery exchange described above for the ATK V75X: vendor collection `FF1C:0092`, output report `04 <seq_lo> <seq_hi> 1A` (written as a 64-byte report), reply `04 <seq_lo> <seq_hi> 1A 00 00 00 00 <level> <charge>`. Verified on a real receiver: `04 01 00 1A 00 00 00 00 57 00 ...` reported 87% and `... 58 00 ...` 88%, both not charging; charging itself has not been seen yet.

The product string is part of the match because other keyboard brands share this VID/PID, but it is generic: other
`320F:5088` keyboards can report `Wireless Gaming Keyboard` too, and nothing in the capture identifies the R66 itself.
So the icon keeps the receiver's own name, "Wireless Gaming Keyboard", with its own key, and when a receiver with an
ATK or VGN name is also connected, that one is read first (one receiver is read at a time).

### Keychron Ultra-Link 8K, Keychron M5

**Connection:** 2.4 GHz receiver (3434:D028) and USB cable (3434:D048)

Keychron's vendor protocol on interface 4: `b3 06` (status), normally a 64-byte feature report, answered by a 64-byte input report `b4 06`. Byte 20 holds the level in its low seven bits and the charging flag in bit 7. On the captured `ffc1:0001` collections, a refused feature request (Ultra-Link 8K, #373) or an accepted but unanswered request (Link-KM, #270) falls back to the identical output report. From csutcliff/keychron-battery-dkms, which implements it for these two ids. The **Nape Pro** (`3434:d026`, the "Keychron Link-KM" receiver, #270) speaks the same exchange but publishes its vendor collection on **interface 1** (`ffc1:0001`), not 4, so the provider picks interface 4 first and then the `ffc1` vendor page. Only a documented battery collection is ever opened: `ffc1:0001` (interface 1 on the Link-KM, interface 4 on the Ultra-Link 8K per the #373 diagnostics) or a vendor page on interface 4 other than VIA (`ff60`), the interface the Linux module binds to; the output-report retry is made only on `ffc1:0001`. A receiver that shows only keyboard, mouse, consumer, VIA or other vendor collections is skipped without opening any of them. A single receiver id can appear twice (two Ultra-Link 8K dongles); every candidate collection is queried and each answering receiver gets its own icon, keyed on its own HID path (`keychron:<pid>:<hash>`), so a receiver keeps its key, names and history when another one sleeps, is unplugged or is plugged back in. The earlier shared key `keychron:<pid>` moves to the receiver once, through the app's key migration, when exactly one receiver of that id is plugged in and answers; with two plugged in nothing moves, because which of them owned it cannot be known. The level was confirmed on hardware: the reporter's raw capture read 99 % on an M6 8K (`63`, charging bit clear) and 99 % with bit 7 set while on a charger (`e3`), and a G4 with the same `D028` receiver read correctly on the test build in #373, whose owner then confirmed the charging ring in the app. The charging indication has not been seen on the M6 8K itself yet. On the Link-KM receiver, @cocowalla confirmed the M6 level against Keychron Launcher and the charging ring following the cable in #270. A level above 100 after masking bit 7 is refused rather than shown.

### Lofree Hyzen

**Connection:** 2.4 GHz dongle (388D:0025)

The transaction Lofree's own web driver (hyzen.lofree.tech) uses, on report 0x04 of the vendor collection 0xFF1C:0x92: start (`00 00 01`), the command, end (`00 00 02`), each acknowledged in byte 2. Command `AA` asks if the keyboard is online, command `1A` returns the level in byte 7. As in the web driver, only the dongle is read, and not while the same keyboard is on its cable; no charging state. **Unverified** - no Lofree keyboard was on hand

**Asked only while typing ([#884](https://github.com/HeyOkay/HaloBattery/issues/884)).** Each question
(start, command, end, twice) counts as activity for the keyboard: a HYZEN67 set to sleep after
1 minute never slept while Halo asked every 15 s, and slept as soon as the Lofree type was turned
off. Halo now uses the same Raw Input activity gate as the ATK and MCHOSE K99 keyboards (key
events' device names only, never key contents): the dongle is asked at the first poll after a
key is pressed on one of its collections (or while typing in the last 10 s), at most once every
5 minutes after a reading. A question that got no answer is asked again by itself a few seconds later
(the wake retry below), and after those retries only 30 s later and while typing. A key press between two
polls counts only while the listener keeps running on the same collections: if the listener fails
to start, or the receiver's collections change, a key pressed before that is dropped, so the dongle
is asked again only after a new key press or at the idle sleep check below
([#952](https://github.com/HeyOkay/HaloBattery/pull/952) review). In between, the last level
stays shown like a live one ("polling paused"; in the taskbar widget too, with the percentage under
the icon, and in One Ring mode it can still be the lowest-charge device,
[#943](https://github.com/HeyOkay/HaloBattery/issues/943)); it is not a new reading, so it never
goes into the battery history or the day graph, and only an answer to a question counts as one
([#952](https://github.com/HeyOkay/HaloBattery/pull/952) review). Charging is unknown on every
Hyzen record, since command `1A` carries only the level. With no level yet the dongle is asked once
without typing (start-up question below). Halo listens for typing only while a Hyzen receiver is
plugged in and the Lofree type is on: unplugging the receiver or turning the type off closes the listener and forgets the
receiver's paths, its last typing and the last level, so plugging it back in or turning the type on
again starts over with one start-up question, then waits for new typing. With **Keep disconnected devices until restart** on, the tray keeps an
unplugged receiver's keyboard as a disconnected row: greyed with its last level, no percentage in the
taskbar widget and never the One Ring device. It is never kept as paused (drawn live) or asleep
([#952](https://github.com/HeyOkay/HaloBattery/pull/952) review). The Flow Lite84 and the AULA V9 mice
are not gated.

**Asked once at start ([#943](https://github.com/HeyOkay/HaloBattery/issues/943), test build 7).** With
nothing asked before the first key press, a fresh start showed an active row without a number until the
user typed ("it took a good minute before the widget displayed the battery percentage",
[comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8204746187)). Now, once per
session (Halo started, the receiver plugged back in, the type turned on again), while the listener runs,
there is no level yet and no key press is pending, the usual question goes out without waiting for
typing: start, `AA`, end, and start, `1A`, end only if `AA` says online, no other frames. A level is
shown live and held like one typing brought; `AA` asleep, or a start the receiver never acknowledges
within the full 3 s after it was written, shows the greyed asleep row without a level until the next
key press; no answer leaves the row as before (no number), with no retry and no 30 s wait for the next
key press. Not while the keyboard is on its cable or the listener did not start.

**Idle sleep check ([#943](https://github.com/HeyOkay/HaloBattery/issues/943)).** With no questions
while idle the keyboard sleeps again, but the held level then stayed drawn as live while the keyboard
was fully asleep. The #943 reporter's HYZEN67 is set in Lofree's driver to turn its lights off after
1 minute and sleep after 3 minutes, and Lofree's web driver does not wake a sleeping keyboard: it
just shows "Device Offline"
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8133316105)), so the
receiver can tell a sleeping keyboard without waking it (for Halo's question it turned out not to
answer at all, see below). Halo now asks that online question alone (start, `AA`, end;
never `1A`) once there was no key press for 240 s and the 5-minute hold after the last reading is
over, whichever ends later: never sooner than 240 s after the last key (past this reporter's
3-minute sleep) and never inside the hold. Byte 7 of the `AA` answer `00` = asleep: the row becomes
the asleep row the other readers use (`Online=false`, `Asleep=true`, the last level): a greyed tray
icon with "last known value, device asleep", greyed and without a percentage in the taskbar widget
(the widget draws a percentage only for live rows), never the One Ring device, no alert, and not a new
reading (no history sample, no level in the day graph). Nothing more is sent until the next key
press, which runs the usual typing path (`AA` + `1A` at the next poll) and shows the new reading
live. Online: the display stays as it is and the next check comes 8 minutes later, then 16, then
every 30 minutes, each measured from the previous check. A question to an awake keyboard most likely
restarts its own sleep timer (#884 showed this for the full `AA` + `1A` exchange; whether `AA` alone
does is unknown, so Halo assumes it does), so a keyboard set to sleep later than 4 minutes is kept
awake a little longer by these checks; the gaps grow so that such a keyboard still reaches its sleep
once a gap is longer than its timer, while a keyboard with a short timer is seen asleep after about
4 minutes. A sleep timer of 30 minutes or more may not be reached while idle at all, since the checks
then come every 30 minutes. No answer although the receiver took the question (start acknowledged and `AA`
written, the reply lost): the question may still have reached the keyboard and restarted its sleep
timer, so a silent check waits the same growing gaps as an online answer (8, 16, then every 30
minutes, measured from the silent check), never a short retry that would ask an idle keyboard every
30 s ([#952](https://github.com/HeyOkay/HaloBattery/pull/952) review). Nothing sent at all (the
receiver didn't open or took no write): one retry 30 s later, then the same growing gaps. Neither
turns the row asleep, and the last level stays. A start frame the receiver takes but never
acknowledges is different: then `AA` is never written, and the #943 reporter's Diagnostics from test
build 4 show exactly that while the keyboard slept (`cmd aa: no start acknowledgement`, at idle 353 s
and again at idle 1167 s), with Lofree's web driver showing the keyboard offline at the same time
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8168992312), [comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8169555135)). Test build 4 counted it as no answer, so the
icon and the widget never greyed. Halo now treats an unacknowledged start frame in the idle check, and
in the `AA` part of the start-up question above, as asleep, the same as an `AA` answer of `00`: the
asleep row (with the last level, if there is one), and nothing more sent until the next key press.
Only those two do this; the level question after typing is unchanged and counts an unacknowledged
start frame as no answer. Only a wait that runs its full 3 s with every read empty counts as that
unacknowledged start frame, and in the idle check and the start-up question's `AA` those 3 s count
from when the start frame's write returned, so a slow but accepted write can't shorten the wait and
still read as asleep (the level question after typing, `1A` and the other commands keep their 3 s
from before the write;
[#966](https://github.com/HeyOkay/HaloBattery/pull/966) review): a read that fails after the receiver took START (hidapi reports a read error, which ends
the wait at once) is a transport error, not an answer, so it takes the silent check's growing gaps,
keeps the last level held and never turns the row asleep, which is what such an error got before this
change ([#966](https://github.com/HeyOkay/HaloBattery/pull/966) review); a wait in which the receiver
sent other reports but no acknowledgement is no answer too. Idle time counts only while Halo's keyboard
activity listener runs on the receiver's current collections: if the listener can't start, Halo
can't see typing, so it sends nothing (no level question, no sleep check), keeps the last level held
as before the sleep check existed and drops an asleep result; once the listener runs again (or the
receiver's collections change, which makes it forget the last key press), the 240 s count starts
from then. Unplugging the receiver or turning the Lofree type off clears the asleep state and the
backoff with the last level. Diagnostics name each step (`idle 245 s: asked whether the keyboard is
online -> asleep, showing the last level`, `... -> no start acknowledgement (asleep), showing the last
level`, `... -> online, next check in 480 s`, `... -> no answer,
next check in 480 s`, `... -> the reply could not be read, next check in 480 s`, `idle 240 s: the online question could not be sent, next try in 30 s`,
`idle 120 s: online check in 120 s`, `asleep: waiting for typing`, `not asked: the keyboard activity
listener did not start, so typing can't be seen`, `woken by a key press but never answered: greyed
until the keyboard answers`).

**Five-minute sleep check with test build 4.** The #943 reporter's keyboard sleeps after 3 minutes,
before the first check at 240 s, so its normal use can't show whether Halo's check keeps an awake
keyboard from sleeping. As asked ([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8146812876)), the reporter set the sleep time to 5
minutes, pressed one key and left the keyboard alone with test build 4 running, then opened Lofree's
web driver about 6 to 7 minutes after the key press: it said the keyboard was offline, while Halo
still showed it as active with its percentage ([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8169555135)). The Diagnostics saved
afterwards show the start frame unacknowledged again (idle 1167 s). So what was observed is: with
test build 4's checks running (the first at about 4 minutes, and, since build 4 retried an
unanswered check every 30 s, start frames while the keyboard slept), the keyboard still went offline
within 6 to 7 minutes of the last key, and the start frames sent while it slept did not wake it.
What the receiver answered at the 4-minute check itself is not in the file (Diagnostics keep only
the last poll), so whether `AA` alone restarts an awake keyboard's sleep timer is still not shown
directly; Halo keeps assuming it does (the growing gaps above).

**Wake retry ([#943](https://github.com/HeyOkay/HaloBattery/issues/943), test build 5).** With test
build 5 a single key press on the sleeping keyboard did not bring the number back within 15 seconds;
more key presses did, and Lofree's web driver then showed the keyboard as ready to connect. The key
press ends the asleep state and, since the last reading is older than 5 minutes, the next poll asks the
level at once. Right after the wake key the keyboard is most likely still reconnecting to its receiver,
so that question goes unanswered, and build 5 then waited both 30 s and typing within the last 10 s
before asking again: one key press and waiting never brought the number back. Now a question that a key
press started and that got no answer is asked again by itself, with the same frames (start, `AA`, end,
then start, `1A`, end) and nothing else, 3, 5 and 7 s after each unanswered one (about 3, 8 and 15 s
after the first), without more typing, so once the keyboard answers the number can come back within
seconds of one key press. How soon is not confirmed on hardware: it depends on when the keyboard has
reconnected, on the early re-polls below (off while a full-screen game runs), and each question can use
its own 3 s timeout. The tray polls every 15 s, so the reader asks the poller for one early re-poll timed
for each retry (`IRefreshIntervalProvider`, as the Audeze reader does); a poll that comes before a
retry is due asks nothing, and a retry whose poll comes more than 15 s late (early re-polls are off
while a full-screen game runs) is dropped rather than sent long after the key press. The early re-poll
reads the whole Lofree reader, so a Flow Lite84 or AULA mouse on the same PC is asked a few extra
times too. After the third retry the old rule applies again (30 s since the last question, and
typing). Until the keyboard answers, the row stays greyed with the last level (not drawn live in the
tray icon or the taskbar widget, never the One Ring device), also after the last retry, a retry
dropped as too late, or retries ended by the listener or the receiver's collections: nothing has
confirmed that the keyboard reconnected ([#966](https://github.com/HeyOkay/HaloBattery/pull/966)
review). A real answer ends that: a level (the next key press asks as above) or the idle sleep check's
online or asleep answer, which comes at its usual time (240 s after the last key). A failed read, a
lost reply or nothing sent at that check keeps the row greyed and never counts as asleep. The retries end with a reading, when the activity listener fails to start or the receiver's
collections change, while the keyboard is on its cable, and on unplug or turning the type off; nothing
is ever retried while the keyboard sleeps without a key press. Diagnostics: `woken by a key press: no
answer yet, asking again in 3 s (attempt 1 of 3)`, `... no answer after 3 more tries, back to waiting
for typing`, `... the retry came too late, back to waiting for typing`.

**Confirmed on hardware:** the #884 reporter's HYZEN67 (1-minute sleep) went to sleep with
test build 2 (`ccc16d46`) running at a 15 s poll, and Halo still showed its level (`82%`,
`cmd 1a` reply `00 00 1A 00 00 00 00 52`)
([comment](https://github.com/HeyOkay/HaloBattery/issues/884#issuecomment-8070195581)).
Test build 1 slept too but left the icon at "Not reported yet" for about 30 s after waking,
which the any-key-since-the-last-poll rule fixed. The level's accuracy against Lofree's driver
was not compared, and how quickly the level returns after one key press was not timed. Test
build 2 predates the #952 review changes (held level not a new reading, listener closed when the
type is turned off, the widget caption while paused, One Ring keeping the paused keyboard).
With test build 3 (`c6147f95`) the #943 reporter confirmed that the taskbar widget keeps the
percentage under the paused keyboard and that the keyboard still sleeps, but saw the icon stay
active while the keyboard was fully asleep (`not asked: waiting for typing ...`, `Lofree HYZEN67:
93%`), which the idle sleep check above addresses
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8132811148)). With test
build 4 (`f07ed802`) the reporter confirmed that a key press brings the level back and that the
keyboard still sleeps (checked in Lofree's web driver), but the widget never greyed, because the
receiver did not acknowledge the start frame while the keyboard slept (see above)
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8168992312)). The #952
review changes after build 4 (a silent check waits the growing gaps, no check without a running
listener, a key press from before a listener failure or a change of collections no longer asks) change
only what happens when a reply is lost, nothing can be sent, the listener fails or the collections
change; they are covered by tests, not by that build. With test build 5 (`e106d706`) the reporter
confirmed that the tray icon turns grey once the keyboard is fully asleep (Lofree's web driver showed it
asleep too) and that the keyboard still sleeps on its own, so greying on an unacknowledged start frame
is confirmed on hardware. The grey icon showed no level, which is how Halo draws every greyed
device: the ring is drawn empty and dimmed for any row that isn't live, the number appears only with
**Percentage in icon** on (dimmed), the taskbar widget shows a percentage only under live rows, and
the tooltip keeps the last level (`last known value, device asleep`; the reporter's G-Wolves mouse,
asleep in the same file, is drawn the same way). A single key press did not bring the number back within
15 seconds ([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8194645375)),
which the wake retry above addresses; the Diagnostics file was saved after the number came back, so it
shows only the normal held state (`asked 106 s ago: next question after 300 s`). The wake retry and
the read-error distinction above came after build 5 and are covered by tests, not by that build. The
level was not compared with Lofree's driver. With test build 6 (`fc19f4f3`) the reporter again saw the
icon turn grey once the keyboard slept, but one key press still did not bring the number back and the
icon stayed grey ([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8197700445)).
The Diagnostics attached to that comment still show the asleep state (`asleep: waiting for typing`,
`Lofree HYZEN67: 90%, charging status unknown (last known value, device asleep)`) and no wake question
or wake retry line. A key press that Halo's keyboard activity listener sees ends the asleep state at the
next poll, so unless the file was saved in the seconds between the key press and that poll, the listener
never saw that key press: no wake question was sent, and build 6's wake retries never started. The
reporter then confirmed the cause with Notepad: on a sleeping HYZEN67 the first key press only wakes the
keyboard and is not sent to the PC
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8201150436)). Halo can't see
that key (nor can any other program), so the earliest point Halo can react to is the next key typed
after it; that key starts the wake question and its retries. On build 6 the reporter confirmed this:
after the wake key, one more key brought the number back without further typing
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8201561911)). Lofree's web
driver shows the keyboard as active right after the wake key because it keeps asking while the page is
open: its connection page says "The HUB keeps checking which link responds", and every input-report
listener in that page is attached for one command it sent and removed on the answer or a timeout, so
it does not rely on a report the receiver sends by itself. Halo still sends nothing while the keyboard is asleep
without typing; a periodic check while asleep would be a separate decision. The two #966 review changes after
build 6 (the idle check's 3 s window counted from the start frame's write, the row kept greyed after
unanswered wake retries) are covered by tests, not by that build.
With test build 8 (`bfb992d4`), which adds the start-up question, the reporter checked both cold starts
([comment](https://github.com/HeyOkay/HaloBattery/issues/943#issuecomment-8206401202)): Halo started
with the keyboard awake and untouched showed the percentage within a few seconds ("Yes percentage showed
in a few seconds"), and Halo restarted with the keyboard asleep and untouched showed the icon grey, with
the number back on typing ("It was grey and then number came back on typing"). The Diagnostics saved
after the awake start show `Lofree HYZEN67: 90%` drawn live with `not asked: waiting for typing on the
keyboard, so it can sleep in between` and `idle 30 s: online check in 270 s`, which fits a reading taken
about 30 s earlier without typing; the ones saved after typing in the asleep test show the usual typing
path (`cmd aa: 0000AA00000000FF0000`, `cmd 1a: 00001A00000000590000`, `-> 89%`). Both files were saved
after later polls and Diagnostics keep only the last poll, so the start-up question's own line (`asked
once at start (no level yet) -> ...`) is in neither file, and no raw reply to the start-up question
itself was captured. Whether the keyboard still goes to sleep normally after a start-up reading (the
idle check above, then the grey icon) is not confirmed yet, and the level was not compared with
Lofree's driver.

### Lofree Flow Lite84

**Target:** `05ac:024f` (Apple's id, copied by Compx) and `3554:fa0a` (Compx's own
id, #557), both with captured product `2.4G Wireless Receiver`, control
collection `FF02:0002`. Both USB ids are shared - `05ac:024f` with Apple
keyboards and AULA F108 receivers, `3554:fa0a` with every other Compx receiver -
so a matching ID elsewhere never authorizes a Flow request.

Source: Lofree Control HUB (`lofree.tech/home`, bundle `index-BTVblIUr.js`),
implemented in [LofreeProvider.cs](../src/HaloBattery.Core/Providers/Vendors/LofreeProvider.cs) and documented by
[PR #169](https://github.com/HeyOkay/HaloBattery/pull/169).
Its 17-byte output frame uses report ID `08`, keyboard flag `80` at index 5,
and a checksum whose complete-frame sum is `55`. Command `03` must report online
before command `04` supplies the percentage at index 6 and charging flag at 7.

Only that receiver product and control collection are selected. Unknown output
caps remain compatible with the previously supported path; known incompatible
caps refuse the request before opening a device. There is no fallback to another
collection or to an AULA receiver. **Confirmed on test build 1 by the reporter of
[#557](https://github.com/HeyOkay/HaloBattery/issues/557)**: with the Compx
`3554:FA0A` receiver the level showed, charging appeared on the cable, and it
cleared when unplugged.

### Logitech G502 LIGHTSPEED, G502 X PLUS

**Connection:** Lightspeed receiver (046D:C539, 046D:C547)

HID++ 2.0 on the receiver's vendor interface: the device name (feature 0x0005) and the first battery feature the device supports (0x1004 unified battery, 0x1000 battery status or 0x1001 battery voltage; the G502 LIGHTSPEED reports voltage, converted to % with the Li-ion curve used by Solaar, the G502 X PLUS the unified battery percentage). The icon follows the device's unit id (feature 0x0003). Works alongside G HUB

### Logitech G PRO X3 SUPERSTRIKE

**Connection:** LIGHTSPEED receiver (`046d:c54f`); wired mouse
`046d:c0a9`.
This is the **mouse**, not the PRO X 3 LIGHTSPEED headset.

The mouse exposes HID++ on Logitech's alternate vendor collections
`ff43:0301` (short, seven-byte reports) and `ff43:0302` (long, 20-byte reports).
For these two product IDs only, the Logitech provider treats them as the
usual short/long HID++ paths, keeping the original `ff00:0001` / `ff00:0002`
paths preferred wherever both exist. The receiver is queried through the
usual paired-device slots (1-6), while the wired mouse uses slot `0xff`.
The existing HID++ 2.0 battery feature lookup and status parsing are reused;
no new battery command or device-setting write is introduced.

**Protocol sources:** [OpenLogi PRO X3 SUPERSTRIKE receiver support
(PR #2191)](https://github.com/AprilNEA/OpenLogi/pull/2191) identifies the
`c54f` receiver and the `ff43:0302` long collection with its `ff43:0301`
short sibling on Windows. The short collection is recognized when present.
This change only maps the known collections to the existing
read-only HID++ battery requests in [LogitechProvider.cs](../src/HaloBattery.Core/Providers/Vendors/LogitechProvider.cs).

**Hardware reports:** in [PR #465](https://github.com/HeyOkay/HaloBattery/pull/465),
the author reported a physical PRO X3 SUPERSTRIKE under Windows on build `fffb327`: the reported
battery percentage matched Logitech G HUB; charging was detected; the tray
icon greyed out after powering the mouse off and returned on reconnect.
The author subsequently reported battery and charging on `c0a9` with the receiver physically unplugged.
After #512 merged, the same author tested the merged build again
([#504 follow-up](https://github.com/HeyOkay/HaloBattery/pull/504#issuecomment-7060984742)):
with the receiver removed and the mouse on USB-C the level still matched G HUB and the charging
animation appeared; reconnecting the receiver stopped the animation and returned the wireless
reading. The simulated status values (0/1/3) and low-battery notifications are still not
exercised on hardware. Automated tests cover collection routing, charging statuses and legacy
`ff00` precedence. `C54D` retains its existing route; it is excluded from the X3 fallback
following the scope review in PR #465.

### Razer BlackWidow V3 Pro

**Connection:** 2.4 GHz receiver (1532:025C), cable (1532:025A)

The standard Razer commands: class `0x07` id `0x80` for the level (0-255, shown as a percentage) and id `0x84` for charging. The keyboard answers on its own control collection, not a `ff00` vendor page - the probe order's ranking is a preference, not a filter, so it reaches any collection that answers. From OpenRazer's keyboard driver: `razer_attr_read_charge_level()` reads the wireless id with transaction id `0x9F` and the wired id with `0x3F`, and `razer_get_report_params()` puts both on USB interface 2. **Unverified** - no Razer keyboard was on hand; the diagnostics name every interface/usage they try, so a dump from the reporter of #56 settles it

### Razer DeathStalker V2 Pro TKL

**Connection:** HyperSpeed receiver (1532:0296) or USB cable (1532:0298)

The standard Razer commands (class `0x07` id `0x80` for the level, 0-255 shown as a percentage, and id `0x84` for charging) with OpenRazer's keyboard-driver values: transaction id `0x9F` on the receiver on USB interface 2, `0x1F` on the cable on interface 3 (`razer_attr_read_charge_level()` and `razer_get_report_params()`). That interface is asked first, the others stay a fallback. The receiver's product string is " DSV2Pro TKL", without a wireless word, so the PID is listed in `KNOWN` and always polled. The icon shows the keyboard pictogram. Confirmed on hardware over the receiver (#106)

### Razer DeathStalker V2 Pro, BlackWidow V3 Mini, V4 Mini and V4 Tenkeyless HyperSpeed

**Connection:** HyperSpeed receiver or USB cable

The same exchange as the DeathStalker V2 Pro TKL above, with the ids and interfaces from OpenRazer's keyboard driver: DeathStalker V2 Pro 1532:0290 (receiver, `0x9F`, interface 2) and 1532:0292 (cable, `0x1F`, interface 3); BlackWidow V3 Mini HyperSpeed 1532:0271 / 0258 and BlackWidow V4 Mini HyperSpeed 1532:02BA / 02B9 (`0x9F` / `0x1F`, both on interface 3); BlackWidow V4 Tenkeyless HyperSpeed 1532:02D5 (receiver, `0x9F`, interface 2) and 1532:02D7 (cable, `0x1F`, interface 3); BlackWidow V4 Low-profile HyperSpeed 1532:02C9 (receiver, `0x9F`, interface 2) and 1532:02CC (cable, `0x1F`, interface 3), from OpenRazer PR #2700 (open; the same switch cases as the V4 Tenkeyless pair). Tested on hardware so far: the DeathStalker V2 Pro TKL, and the BlackWidow V4 Low-profile's level on its receiver (below); the other ids are **unverified**

With Razer Synapse running, its lighting frames (`0f:03`) replace the device's single reply buffer every few tens of milliseconds, so most read-backs belong to Synapse (#108, #703). Each such packet makes the provider send its request again at once and read it back after 15 ms, up to ten times within the 1 s deadline; whether that catches the keyboard's answer next to Synapse is **unverified**. When the level gets through but the charging reply is overwritten, charging is shown as unknown rather than "not charging". The BlackWidow V4 Low-profile's level on its receiver is **confirmed** by its owner with test build 1 in #703: `0x9F` on interface 2 answered `02 9f 00 00 00 02 07 80 00 c5` = 77 % on the first request, and `07 84` answered 0 (on battery). A collection cached only because Synapse's packets came back on it does not keep a "not responding" answer: on the #703 receiver `0x1F` answered `04` with the keyboard awake, and the cached id showed it asleep until a restart.

### Rongyuan 2.4 GHz receivers (keyboard and mouse slots)

**Connection:** Rongyuan (RY) platform 2.4 GHz receivers of Attack Shark, Akko, MonsGeek and other brands, interface 2 vendor collection `FFFF:0002`. Wired mice are only looked for in the device list.

Source: [qu1ncky/BatteryTray](https://github.com/qu1ncky/BatteryTray) `src/providers/rongyuan.rs` @0d0cb99 (v2.4.14, MIT; facts only, no code taken). Its receiver and wired-mouse id lists come from the ATTACK SHARK web driver (qmk.top). BatteryTray tested the exchange on two receivers that Halo already reads through other readers: `3151:402D` (Attack Shark R3, AJAZZ AJ179 Pro) and `3151:5026` (X82 PRO HE). Every receiver listed below is **Unverified**.

Exchange: SetFeature report 0 `00 F7 00 ...`, zero filled to the collection's feature report length (65 bytes when Windows doesn't report a length; nothing is sent when it reports fewer than 8), a 20 ms wait, then GetFeature report 0. Counting the report id as byte 0, the reply carries [2] the keyboard level, [3] the mouse level, [4] the keyboard link and [5] the mouse link (0 = connected), and [7] the connected device types (1 keyboard, 2 mouse, 3 both; this is the MonsGeek / EPOMAKER driver layout described above). If bytes [2]-[6] are all zero, the receiver hasn't filled the reply yet. Halo then asks again, up to three times in all. The request is read-only.

Slots: a slot gets its own row and key (`rongyuan:<vid>:<pid>:keyboard` or `:mouse`) only after it has been seen online. Online means link 0, a level of 1-100 and the slot's device-type bit set. BatteryTray goes by the link byte alone. Halo also requires the level and the type bit, because a ROYUAN receiver with only a keyboard answers `00 01 4d 00 00 00 01 01` (mouse link 0, mouse level 0, type 1). A level of 0 means the device hasn't reported yet. Once a slot has been seen, it keeps its last level greyed while it is offline or the receiver is silent, for less than 300 s, and then its row goes away. That kept level belongs to the receiver it was read from (its HID path), not only to the receiver id: a receiver with the same id at another path never shows it, and a receiver missing from a device list that was read without error loses its kept levels (a failed enumeration keeps them). So a different receiver with the same id, plugged in later even into the same port, shows no rows until its own slots answer. Limit: a receiver swapped into the same port between two polls has the same path and is not told apart. The status has no charging field.

Names: one receiver id can ship with devices of several brands (for example `3151:5045`, product `2.4G Wireless Mouse`), and the reply never says which device it is. If the product string is made only of generic words (2.4G, wireless, receiver, dongle, mouse, keyboard, USB, 8K and similar), the rows are named "Rongyuan 2.4 GHz mouse" and "Rongyuan 2.4 GHz keyboard". Otherwise the product string names the row, with "(mouse)" or "(keyboard)" added when it doesn't say which device it is.

Wired mice: according to BatteryTray, these mice leave the receiver when they go on their cable (the receiver then reports the mouse offline). They report no level over the cable, and the vendor's driver shows none either. The receiver reports the real level again once the cable is out. BatteryTray shows any such cable as the receiver's mouse, charging, with no level. Halo does this only on the observed handoff. The wired mouse must have the same vendor id, and its interface-2 `FFFF:0002` collection must have been absent when the slot last answered online. It must appear in the poll where the slot goes offline, or in the next one. It must also be the only new wired mouse for exactly one such slot. The receiver's mouse row then shows charging without a level until the slot answers again, the wired mouse leaves, or the receiver leaves or changes path. Each offline period is decided once. A new wired mouse is evidence, not proof, that it is the receiver's mouse. Wired mice are never opened and otherwise get no row: the same ids also cover wired-only mice, which have no battery query. The receiver is still asked on every poll.

Receivers (81):

- `0DB0`: `197E`, `8E9A`
- `145F`: `0376`, `038D`
- `14A5`: `C045`
- `25AA`: `2008`, `4008`, `4018`
- `3151`: `4014`, `4017`, `4021`, `4027`, `4038`, `5008`, `5020`, `502B`, `5037`, `503D`, `503F`, `5040`, `5042`, `5045`, `504B`, `504E`, `5050`, `5052`, `5055`, `505A`
- `342D`: `E3E0`, `E3E1`, `E3E2`, `E3E6`, `E3E7`, `E3E8`, `E3F5`, `E3F6`, `E3F7`, `E3FB`, `E3FC`, `E3FD`
- `347A`: `A302`, `A305`
- `374A`: `A205`, `A217`, `A220`, `A223`, `A226`, `A229`, `A234`, `A237`, `A251`, `A263`, `A268`, `A311`, `A314`, `A319`, `A322`, `A329`, `A355`
- `379A`: `1804`, `1807`
- `38A9`: `0002`
- `38EE`: `0000`, `0002`, `0004`, `0039`
- `391D`: `1A04`, `1A08`, `1A0E`, `1A13`, `1A25`, `1A2B`, `1A34`, `2017`, `2A05`
- `39AB`: `7000`, `7003`, `7006`, `7007`, `7008`, `7009`

Wired mice (35):

- `25AA`: `4005`, `4006`, `4007`, `4019`
- `3151`: `400B`, `4026`, `402A`, `5032`, `5035`, `503A`, `5043`, `5058`
- `347A`: `A301`, `A304`
- `374A`: `A310`, `A313`, `A318`, `A321`, `A328`, `A354`
- `379A`: `3357`
- `38A9`: `0019`, `0021`
- `38EE`: `0038`
- `391D`: `1004`, `1008`, `100F`, `1015`, `1028`, `102F`, `103A`
- `39AB`: `6001`, `6003`, `6007`, `6009`

Left with their own readers: `3151:4011` and `3151:5038` (ROYUAN), `3151:5026` and `3151:5006` (MonsGeek reader), `3151:402D` and `3151:5031` (AJAZZ reader) and `3151:5007` (AM Infinity). The first six also read the reply's other slot; see their sections. The AM Infinity definition reads only the mouse slot. If two receivers with the same id are plugged in at once, only the first one is read (one key per id).

## Controllers

### 8BitDo Pro 2, Pro 3, SN30 Pro, SF30 Pro in D-input mode

**Connection:** Bluetooth (2DC8:6006 and the other ids in [EightBitDoProvider.cs](../src/HaloBattery.Core/Providers/Vendors/EightBitDoProvider.cs)) or USB

Listened to, never written: byte 14 of the controller's enhanced input report
(report `01` over Bluetooth, `04` over USB; bits 0-6 percentage, bit 7 charging),
as SDL reads it. The controller normally sends that report only after Steam or
a game has enabled enhanced reports. Switching modes makes it invisible to
DirectInput games until powered off and on, as the reporter of
[#101](https://github.com/HeyOkay/HaloBattery/issues/101) tested. HaloBattery
never switches this mode: without an existing enhanced report, the controller
appears without a level.

The Pro 3 (`2DC8:6009`) is the exception: its single input report `04` carries
the level at byte 14 on both transports without a mode switch. Its Bluetooth
level was **confirmed on hardware** with Steam closed and the controller
freshly powered on. The other DInput models remain unverified; zero and values
above 100 are refused. XInput mode uses the separate Xbox-compatible source,
subject to its coarse levels, placeholders and charging limitations.

### 8BitDo Ultimate 2 Wireless (XInput)

**Connection:** Bluetooth (level); 2.4 GHz receiver (`2dc8:310b`, level asked from the
dongle - unverified); USB (gamepad only).

An XInput pad, so Windows.Gaming.Input owns the battery report: over the dongle it
returns its placeholder (`remain=1000`, `full=1000`), and Windows Settings shows no
battery for the device either (checked by the reporter). The receiver's XInput-facing
collection `0001:0005` must never be opened: reading it makes XInput fail with
`read error` and the pad disappears on 2.4 GHz and USB (test build 3, #461).

The vendor collection (`ff7a:0001`, output report `0x81`, input report `0x02`, 64 bytes)
sends nothing by itself - test builds 1-4 recorded `nothing received` - because it is a
request/answer channel. 8BitDo Ultimate Software V2 asks the dongle about the controller
behind it with one fixed query (`getControllerVersion_CMD`), documented by
[8bitdo-ultimate2-linux](https://github.com/MiguelSanzBr/8bitdo-ultimate2-linux)
(MIT; reverse-engineered from the official app):

| Request (zero-padded to 64 bytes) | Answer | Read |
|---|---|---|
| `81 04 21 01 00 00 06` | `02 04 04 00 21 01 ...` | byte 18 = battery %; 19-20 = firmware x100; 23 = colorway |
| `81 04 00 01` | `02 04 04 00 00 01 ...` | bytes 22-23 = PID of the answering device: `0x6013` dongle, `0x6012` the controller on its cable (logged only) |

Only a dongle answers the first query; a controller on its cable or switched off does
not, and then no level is shown - in particular never Windows' `1000/1000` placeholder as
100 %, since this family's dongles also report XInput's "wired" type for a pad that is off
and not on any cable (#110). Byte 18 is a plain percentage; only 1 through 100
are shown, with 0 ignored to avoid a false low-battery alert and values above 100
refused. The answer has no documented charging flag, so the
charging state stays unknown. In XInput mode - on the dongle or on the cable - the
controller publishes no charging state at all; the only charge field it does publish is
byte 14 bit 7 of the DInput report below. Both answers are written to the diagnostics raw.
The pairing rule is the naming rule below: one XInput slot whose one
Windows.Gaming.Input report is `2dc8:310b`. The level query is confirmed on the
reporters' units in #461 and #520; the charging state remains unknown in XInput mode.

Over Bluetooth the controller reports one, and the Bluetooth provider shows it - 60 % on
the reporter's unit. The XInput provider names the pad **8BitDo Ultimate 2** from the
product id in its Windows.Gaming.Input report, because Windows calls it "Xbox 360
Controller for Windows" - but only while it is the only controller connected (one XInput
slot, one report). Windows' report order is not the XInput slot order, so next to another
controller the pad keeps the generic name rather than risk renaming the other one. Its
Windows.Gaming.Input reports are deliberately left out of the trusted set: the
`remain=full=1000` placeholder would otherwise become a false 100 % (#110, #191).

### 8BitDo Ultimate 3C+ (XInput)

**Connection:** 2.4 GHz receiver (`2dc8:2069`); Bluetooth (Windows' own reading only).

An XInput pad, so the shared controller provider owns the icon and this dongle only supplies the
level. Its vendor collection (`ffa0:0001`, output report `0x81`, input report `0x02`,
64 bytes) sends nothing by itself, but passes one query on to the controller - the packet
8BitDo Ultimate Software V2 1.38 sends in `HIDManage.readGamePadNewVersion` ->
`Dinput.loadVersion2` for PID `0x2069`:

| Request (zero-padded to 64 bytes) | Answer | Read |
|---|---|---|
| `81 85 C0` | `02 05 ...` or `02 04 ...` | byte 6 payload length, bytes 8-9 CRC-16/MODBUS of the payload, bytes 18-19 the controller's PID (the dongle forwards the query), byte 21 = battery %, bytes 22-23 firmware x100, byte 24 beta |

V2 stores byte 21 in a field it never displays, which is why its UI shows no battery for
this controller and why the earlier read-only probe found nothing. The frame and offsets
were posted by the reporter of [#553](https://github.com/HeyOkay/HaloBattery/issues/553),
who read them out of the V2 bundle and confirmed them on hardware: 98 % on the dongle
against 98 % over Bluetooth, then 89 % against 90 %, with the CRC matching. The answer is
accepted only when the CRC over the declared payload checks out, byte 21 is 1-100, and
byte 4 is `C0`; report byte 1 may be `04` or `05`, as V2 accepts both and retries.

The idle dongle re-enumerates as `2dc8:207d`, so no collection is found when the controller
is off or in Bluetooth mode. There is no charging flag - on a wall charger only the
battery byte and the CRC changed - so the charging state stays unknown and no ring is
drawn. Only the `ffa0:0001` collection is opened: the pad's XInput collection is never
touched, and the pairing rule is the one used for the Ultimate 2 (one XInput slot whose
one Windows.Gaming.Input report is this dongle). Confirmed on hardware in #553.

With other pads connected, Windows.Gaming.Input's list cannot be lined up with the XInput
slots, and on the #553 reporter's PC `XInputGetCapabilitiesEx` returned no ids either. The
slot's own XInput answer identifies the pad instead: the dongle presents it as battery type
"wired", while a pad on a wireless adapter or on Bluetooth reports its battery type
(alkaline/NiMH). So the 3C+ is the one slot whose battery query answers "wired" - used only
when more than one slot is connected, exactly one says "wired", every other slot's query
succeeds with a real battery type (alkaline/NiMH; a failed query or an unknown type names
nothing, so a USB pad can't take the 3C+'s name when the 3C+'s own query fails), Windows lists exactly one
`2dc8:2069` dongle (a pad on it; idle it is `2dc8:207d`) and no other 8BitDo device. A pad on
a USB cable also says "wired": with two "wired" slots neither is named and nothing is sent to
the dongle. When exactly one other slot and one other Windows report are left and that report
is Microsoft's or GameSir's, that pair is unambiguous: the pad takes the report's name
(normalised the way a single pad's is, so Windows' generic Xbox names read "Xbox controller");
its level stays its own slot's. Names are numbered only where two would read the same
("Gamepad 1", "Gamepad 2"). Confirmed on hardware in #553 (Python test build 3, the same rule)
with an Xbox Series controller on its own wireless dongle next to the 3C+: each kept its name
and level, and the 3C+ matched its Bluetooth reading.

### Corsair SABRE v3 PRO Ultralight

**Connection:** 2.4 GHz receiver (`1B1C:2B42`); the mouse on its cable is
`1B1C:2B43`. Both expose `FF42:0001` / `FF42:0002`.

This model does not answer the older 64-byte Bragi exchange. It uses the newer
Slipstream V2 transfer of OpenLinkHub's SABRE v3 packages: an output report with
report id 0, the endpoint, `01 01`, then the command. Through the receiver
(`sabrev3proW`) the reports are 512 bytes and the paired mouse is endpoint 1; on
the cable (`sabrev3proWU`) they are 64 bytes and the endpoint is 0. A reply
echoes the endpoint at byte 0 and the command at byte 3, carries the status at
byte 4 (0 = done) and the value from byte 5. The receiver also sends frames of
its own on that collection (`00 00 04 0d ...` arrived in place of the charge
answer in [#543](https://github.com/HeyOkay/HaloBattery/issues/543)), so only a
reply with the right endpoint and command counts.

The battery property is `0x0F`, in tenths of a percent, little-endian. Property
`0x10` is the charge state (1 charging, 2 on battery, 3 full). When the mouse
gives no charge state, its cable identity `2B43` being present means it is
charging from the PC.

Halo sends only the plain battery and charge property reads. Refusals, silence,
short replies and I/O errors do not trigger login or software/hardware-mode
writes. OpenLinkHub's full-control session also uses those handshakes, but they
were not exercised by the reporter's successful reads and are not used here.

**Confirmed on the reporter's hardware** (@ahyuk44-gif, #543, test build 3): 94 %
through the receiver (`01 00 01 02 00 ac 03` - 940 tenths - charge `0x02`), then
97 % with `0x01` and the charging animation over the PC cable (`2B43`,
`00 00 01 02 00 ca 03`), which cleared when unplugged. The plain property read
was enough on this unit - no login or software mode was needed - and the
reporter noticed no change in the mouse's buttons while the build ran.

Source: OpenLinkHub (GPL-3.0), `src/devices/sabrev3proW/sabrev3proW.go`,
`src/devices/sabrev3proWU/sabrev3proWU.go` and the `src/devices/slipstreamV2`
transport, used as the protocol reference. The frames above are from the
reporter's captures in #543.

### Corsair Slipstream v2 receiver (1B1C:2B1B)

**Connection:** `CORSAIR SLIPSTREAM v2 WIRELESS USB Receiver` `1B1C:2B1B`, collection `FF42:0001` on interface 1. OpenLinkHub (`slipstreamV2`) handles it as the generic Slipstream v2 receiver and lists the VANGUARD 96 WIRELESS (`2B0F`), VANGUARD 99 AIR (`2B21`) and NIGHTSWORD V2 (`2B1C`) behind it.

It speaks the same routed frames as the SABRE v3 PRO's receiver above: 65-byte writes `00 01 01 01 02 <property>` to endpoint 1, answered by `01 .. .. 02 <status> <value lo> <value hi>`. Halo asks the battery (`0F`, per mille) first, then the charge state (`10`: 1 charging, 2/3 not) and the product id of the paired device (`12`, `BRAGI_PID` in ckb-next's `bragi_proto.h`), which names the icon; an unknown id gets the neutral name **Corsair wireless device (Slipstream)**. Nothing else is asked unless the battery answer has status 0 and a level of 1-100 % (one exception, the zero answer below, only for Diagnostics). No login or software-mode command is sent (OpenLinkHub sends both; the SABRE v3 PRO reads without them).

**On its own cable.** With its cable plugged in, the VANGUARD 96 shows up as its own USB device `1B1C:2B0F` (`FF42:0001` on interface 2, `FF42:0002` on interface 3) and the receiver stops answering the battery question ([#729](https://github.com/HeyOkay/HaloBattery/issues/729), the reporter's charging Diagnostics: `battery: no reply`). Halo then asks the keyboard itself on `FF42:0001`, endpoint 0, the way OpenLinkHub's `vanguard96WU` driver does: one output report the size Windows gives for that collection (1024 bytes plus the report id when the size is unknown), `00 00 01 00 02 0F` for the battery and `00 00 01 00 02 10` for the charge state, answered by `00 .. .. 02 <status> <value lo> <value hi>` (same values as through the receiver; 3 = full). The cable is always asked, because the product id the receiver names is the model, not the keyboard: a second VANGUARD 96 on its cable next to an answering receiver is a separate device with its own icon `corsair:2b0f`, and the receiver's keyboard is not called charging because of it. The cable takes the receiver's icon only on the handoff seen in #729, decided once per cable path at its first answer: the 2B1B receiver at the same HID path named this model in an earlier poll, at most 2 polls before the cable appeared, gives no battery reply now, and no other cable of that model is plugged in. The claim remembers the receiver's HID path and ends for good when that receiver answers, goes away or is replaced by another one (even a silent one) while the cable stays. Otherwise (no receiver, a receiver that never answered or answered long before, a receiver at another path, two cables) the cable reading keeps its own icon. Several cables of one model plugged in at once each keep their own key while they stay plugged in: the first `corsair:2b0f`, the next `corsair:2b0f:2` (named with "(2)"), and so on. The same applies to the VANGUARD 99 AIR (`2B21`) and NIGHTSWORD V2 (`2B1C`) ids, untested.

**Reporter's hardware** (#729, test build 1): through the receiver `01 00 01 02 00 b4 00 00` = 18 %, charge `02` (on battery), product id `0f 2b` = VANGUARD 96; the reporter judged the level plausible against iCUE's red indicator (iCUE shows no percentage). Test build 2, with the cable in: the receiver stayed silent and the keyboard answered on its cable, battery `00 00 00 02 00 e8 03 00` = 100 % and charge `01`, shown on the receiver's icon as fully charged; after unplugging, the receiver's icon came straight back at 100 %. Later, with the cable plugged in below 100 %, the icon showed charging ([#729 comment](https://github.com/HeyOkay/HaloBattery/issues/729#issuecomment-7819806591)). **Verified:** the level, charging and the cable handoff are confirmed.

**Zero answer after a long idle** ([#729 comment](https://github.com/HeyOkay/HaloBattery/issues/729#issuecomment-8106657961)). After the keyboard had been idle for maybe 20 minutes or more (iCUE not running), its icon was gone although the keyboard still typed normally. The receiver still answered the battery question at once, but with `01 0f 01 02 00 00 00 00`: status 0, value 0, and byte 1 `0f` where every level answer has `00`. Restarting the keyboard cleared it: `01 00 01 02 00 76 02 00` = 63 %, charge `02`, product id `0f 2b` again. The cause is unknown. OpenLinkHub also ignores a battery value of 0, and keeps the device awake with a heartbeat and software mode, which Halo does not send (nothing new is written for this). When the 2B1B receiver at the same HID path answered a level earlier in the session and gives no level now (this zero answer, another status, a too-short answer or no reply), Halo keeps that last level on the receiver's icon `corsair:2b1b`, greyed as asleep (last known value), with the name it was shown with and charging not claimed, for as long as that receiver stays plugged in; the next level answer makes it live again. There is no time limit, because the state lasted until the keyboard was restarted and a limit would drop the icon again. A receiver that is unplugged (even one back at the same path) or replaced by one at another path forgets the level. The cable rules above still see the receiver as silent, so the hold never changes which icon a cable takes. Only a cable that took the receiver's icon through the handoff above replaces the held level: its reading is newer, the held level is forgotten, and no greyed copy is shown next to it. A cable of the same model on its own icon (one already known to be separate, a late cable, or one whose first answer hasn't come yet) does not: the product id names the model, not the keyboard, so it can be a second keyboard, and the receiver keeps its greyed last level next to the cable's live icon, also after that cable is unplugged, until the receiver gives a level again or is unplugged or replaced. The cost is that one keyboard moved to its cable without the recognised handoff (for example plugged in long after the receiver last answered) shows the receiver's greyed copy next to its own live cable row; the Diagnostics line then ends with `a cable of that model is on its own icon, not taken as this keyboard`. For the zero answer with byte 1 not 0, Halo asks the same read-only charge (`10`) and product id (`12`) once more, only so the Diagnostics show whether the receiver still reaches the keyboard; their answers decide nothing. The Diagnostics show the first 12 bytes of each receiver reply and a line such as `battery: answered 0 (byte 1 = 0f), not a level; keeping 63% greyed (last answered 21 min ago)`.

**The same state on test build 3** ([#729 comment](https://github.com/HeyOkay/HaloBattery/issues/729#issuecomment-8134372651)). The icon stayed, greyed at 60 % (`last answered 9 min ago`). In that state the charge (`10`) and product id (`12`) reads got the very same frame as the battery read, `01 0f 01 02 00 00 00 00 00 00 00 00`, so byte 1 `0f` marks the receiver's whole answer, not a battery level of 0, and the product id no longer came back as `0f 2b`. It did not clear by itself while the reporter watched, and Halo's Refresh did not clear it either (Halo already opens the receiver afresh for every poll). Unplugging the receiver, plugging it back in and waking the keyboard did: `01 00 01 02 00 58 02 00` = 60 %, charge `02`, product id `0f 2b`. For comparison, OpenLinkHub's `slipstreamV2` driver sends a heartbeat (`02 E1`) to the receiver and to each connected device every 10 s, and listens for the receiver's own status frames (byte 3 `01`, byte 4 `36`, the state at byte 6 and the device's product id at bytes 10-11), setting a device up again about 10 s after the receiver reports it back. Halo sends neither and does not act on those frames, so it can only keep the last level greyed until the receiver gives a level again.

### 8BitDo Ultimate 2 Wireless (DInput)

**Connection:** 2.4 GHz receiver or Bluetooth, after starting the controller with **B**
held while pressing **Home**. A USB cable forces XInput (the pad switches mode and cannot
be kept in DInput), where this report is not exposed. It appears as a DirectInput pad
(`2dc8:6012`), not an Xbox pad, so games that only use XInput will not see it.

Listens only; nothing is sent. The controller streams a 34-byte input report `0x01`:
byte 14 holds the level in bits 0-6 and the charging state in bit 7. SDL's 8BitDo HIDAPI
driver reads exactly that field (`data[14] >> 7` for the state and `data[14] & 0x7f` for
the level); a level of 100 is treated as charged. The same report is available over the
dongle and over Bluetooth. Older v1.02 firmware sends a 12-byte report with no charging
field; the diagnostics show the report length, so that case is distinguishable.

**Level confirmed on the reporter's unit in #520** (DInput over the dongle, 92 %).
The charging bit stayed clear with the charger connected and the icon never showed
charging, so the app shows no charging state for this controller rather than claim one.

### ASUS ROG Raikiri II

**Connection:** 2.4 GHz receiver (`0B05:1C92`), vendor collection `ff03:0001` on interface 4

Read-only output report `B0 12 04` (64 bytes, zero padded); the reply carries
the same header, the level at zero-based byte 5 and the charging state at byte
10. **Confirmed on the reporter's hardware** in #269 with test build 2: 70%
over wireless, then 69% with the charging ring on the USB cable; the diagnostic
probe showed the 64-byte write and `0x01` at byte 10. The XInput provider pairs
the reading to the controller's one slot and uses the ROG name, so the generic
Windows Xbox entry is not duplicated. Test 1's feature write was refused; test
2 uses output/input reports.

Source: no public project documents this query. The controller's owner
(@nickfizz0208) identified it as the ASUS vendor power query in #269 and checked
it with his own build against Armoury Crate (65% in both); the charging label of
byte 10 comes from the ASUS GearLink SDK, as he reported there.

### ASUS TUF Gaming H3 Wireless

**Connection:** 2.4 GHz dongle (`0B05:1963`), the first collection on interface 3
with a 64-byte feature report

Feature report `0xFF`, 64 bytes: `FF 07 00 FD 04 0C F1 02 01`, then the feature report
is read back (35 ms later, three tries, as for the ROG Strix Go 2.4). The battery
frame starts `FF 12 05 FE 0C`; bytes 11-12 are the battery voltage, little-endian.
The level is Solaar's Li-ion curve (the one the Logitech provider uses) rounded up
to Armoury Crate's 25 % steps, so it reads what Armoury Crate shows. A voltage
outside 3000-4500 mV, another header, the `FF AA` error and an all-zero frame are no
reading.

Byte 9 is the charger. With all ASUS software stopped, every frame read `0x03` on
battery (218 of 218) and `0x05` on the USB-C cable (217 of 217). While ASUS software
(`asus_framework.exe`, Armoury Crate) polls the same dongle, its traffic shows
through: on battery a short `0x0A` frame now and then, and on the cable `0x0A`,
`0x03` and `0x05` frames of about 3 s each in turn. So `0x05` is charging at once;
a `0x03` frame is read again 3 s later, and two `0x03` frames 3 s apart are on
battery; one `0x03` frame alone leaves the charger unknown; `0x0A` says nothing. At
most two re-reads (6 s) a poll, only while the answer is open. Once battery is
settled, a later poll's `0x03` frame is battery at once, with no re-read, until a
frame says anything else. **Confirmed on hardware**: 3904 mV on battery with Armoury
Crate at 75 % (the curve's 67 %, rounded up to 75 %); charging read on the cable.

Source: two USBPcap captures of Armoury Crate 6.0.0 reading the headset's Power
page: 3970 mV with Armoury Crate at 100 %, 3913-3919 mV at 75 %. Armoury Crate
shows 25 % steps; the curve gives 77 % and 69 %, which it rounds up (the ROG Strix
Go 2.4's 54 % and 28 % round up to its 75 % and 50 % the same way). It polls about
every 9 s with this request and another one (`FF 0A 00 FD 04 00 00 05 81 AA C6 01`),
and writes `FF 08 00 FF 04 0C F1 03 02 xx` after each read; the app sends neither.
Bytes 16-17 (`68 10`, 4200 mV) did not change between the captures and are not read.

### Fantech Helios Go XD5; Redragon Invader Pro

**Connection:** 2.4 GHz receiver `25A7:FA7C` or USB cable `25A7:FA7B` (Fantech Helios Go XD5, and other brands' mice on the same receiver, such as the VGN F1); `25A7:FA7E` for the Redragon Invader Pro, `25A7:FAB0` for the Invader Pro on its USB cable

**Source:** Fantech's OemDrv and [jarjut/xd5-go-web](https://github.com/jarjut/xd5-go-web); the dongle layout from [libratbag issue #1893](https://github.com/libratbag/libratbag/issues/1893).

```
request   08 04 00 .. 00 <sum>   17-byte feature report, report id 0x08, command 0x04;
                                 the whole frame sums to 0x55
reply     .. 04 .. .. .. .. <level> <charging>   on an input report of another
                                 collection, or on the feature report itself:
                                 level byte 6, charging byte 7 (1 = charging)
                                 when the report id leads; two older layouts
                                 (0x04 first: level 5/4) are accepted too
```

Only the battery request is sent. The Redragon id reports the level in tenths. Halo shows a receiver under its own product string when that name is known (`VGN F1`); otherwise as the Fantech Helios Go XD5. Because a reply can't be tied to one of two receivers on the same id, the known name is used only when every collection that names itself agrees; with a VGN F1 and another receiver plugged in together, the Fantech name is shown.

**Confirmed on hardware** on a VGN F1 on its 1K receiver by its owner ([#672](https://github.com/HeyOkay/HaloBattery/issues/672)): the level matched VGN Hub, in the same 10 % steps, and the icon showed charging with the cable in (`09 04 00 00 00 02 5f 01 ..` = 95 %, charging). The Fantech and Redragon mice themselves are still untried.

The Invader Pro's USB cable `25A7:FAB0` comes from OpenMouse-Project/mouse-protocol (`src/redragon/m719-pro.ts`, `src/drivers/vendors.ts` at `fbb6b751`, AGPL-3.0, facts only): it lists the M719RGB-PRO (Invader Pro) cable next to the `FA7E` receiver, marked hardware-tested in its catalog, with the same command (`ff02:0002`) and reply (`ff01:0001`) collections and the same `08 04` battery request (level in tenths, charging flag at the next byte). Halo asks it with the same request and parser as `FA7E`, under its own key `fantech:fab0`, in every poll after the receiver ids; the charging state comes from the cable's own reply, never from the connection. It never takes the receiver's icon (no handoff evidence). **Unverified** in Halo.

### VortexSeries IGNIX F3 Pro, Valkyrie VK M3 and AJAZZ AJ159 Apex (OpenMouse)

**Source:** OpenMouse-Project/mouse-protocol at `fbb6b751ce998f24ea3c83ce68528cc930f7c5ec` (AGPL-3.0; facts only, Halo's code is its own): `docs/vortexseries-ignix-f3-pro.md`, `src/vortexseries/index.ts`, `docs/valkyrie-m3-series.md`, `src/valkyrie/index.ts`, `captures/valkyrie-m3-lite-*.json`, `captures/ajazz-aj159-apex.json`, `docs/angry-miao-infinity-100.md`, `src/angry-miao/am30.ts` and `captures/angry-miao-infinity/`. **Unverified** in Halo.

**VortexSeries IGNIX F3 Pro on its USB cable (`1D57:211B`, BEKEN "USB Gaming Mouse").** The mouse pushes the same status report as the [Inphic and Attack Shark receivers](#inphic-and-attack-shark-mice-1d57-receivers) on its `000a:0000` collection, with model byte `BC`: OpenMouse captured `03 bc 40 03 64` on the cable while charging and `03 bc 40 01 3d` (61 %) on its `FA60` receiver, on one unit. The Inphic reader takes `211B` for model `BC` only, under its own icon (`inphic:211b`); it never joins a receiver's icon, since no frame says which receiver the mouse is paired with. It listens for up to twelve reads because the cable announces about every two seconds. The icon's level and charging belong to the cable path they came from: when that path is no longer enumerated (the cable came out, or another mouse's cable is on the id in the same poll), they are dropped, so a level-less charging frame from another cable never shows the old cable's level. Model `BC` on the `FA60` receiver is not added here (a separate change adds that code). **Disagreement:** OpenMouse also reads the level byte while charging (state `03`), so its cable frame is 100 % charging. Halo keeps its rule for every model: a state-`03` frame shows charging without a level. On our own hardware that byte is not a live level while charging (the Inphic IN6 owner saw 56 % in it while the mouse reached 68 %; the Delux M900 Pro was confirmed keeping the last level instead of jumping to 100 %), and the single IGNIX capture at 100 % can't tell a live level from such a placeholder. On the cable the icon therefore shows charging without a percentage.

**Valkyrie VK M3 and VK M3 Lite on the AJAZZ AJ179 V2 MAX ids.** The VK M3 series uses the same receiver (`249A:5C2F`, XCTECH "Wireless-Receiver") and cable (`248A:5D2E`, "VK M3 lite") ids and the same `0x10` info read as the AJ179 V2 MAX. Bytes 4-7 of the info reply are an ASCII model code: `N625` in the AJ179 V2 MAX captures, `M220` (VK M3 Lite) and `E023` (VK M3) in the VK M3 Series app's config. OpenMouse captured `M220` on the receiver (`10 00 01 0b 4d 32 32 30 84 01 11 01 00 4e 01 ..`, 78 %) and on the cable (`.. 4d 32 32 30 17 03 11 01 01 64 01 ..`, 100 %). Halo names the icon from `M220` / `E023`; any other code, including `N625`, keeps the AJ179 V2 MAX name. The key stays `ajazz:5c2f` (one mouse per receiver). The code, the held level and the charging state belong to the endpoint (receiver or cable, told apart by the HID path's device instance) whose reply produced them. A `c0` announcement carries no code, so it keeps the code of the last info reply only when it comes from that same endpoint. Another endpoint answering, or a silent one enumerated instead, is another mouse even without an empty poll in between: the code, level and charging start from nothing (an announcement then shows the AJ179 V2 MAX name and rule) and no held level is shown. When neither id is enumerated (both enumerations worked) all of it is dropped. That includes a cable that appears as the receiver goes silent or is unplugged: the ids carry several mice and no serial, and the only identity in the protocol, the info reply's model code, arrives together with the cable's own level and charging, so nothing is carried from the receiver to a cable. Until a cable sends its own info reply, its announcement shows its level with no charging state taken from the receiver (not charging), and a silent cable shows no held level. The AJ179 V2 MAX's docked case from its reporter's diagnostics is unchanged: the receiver stays plugged in with its radio down (silent) and keeps its own held level, and the cable's info reply then shows the cable's level and charging, which that cable's later announcements and silence keep. A receiver swapped into the same USB port between two polls has the same Windows path, so it can't be told apart until its first info reply. Charging: the AJ179 V2 MAX rule (byte 14 is `00` while charging) comes from that mouse's own captures and is unchanged. In the VK M3 Lite captures byte 14 reads `01` on both paths while byte 12 goes from `00` (receiver, 78 %) to `01` (cable, 100 %); OpenMouse leaves both bytes uninterpreted, and no VK M3 capture below 100 % on the cable exists. So for `M220` / `E023` Halo shows charging as unknown instead of applying either byte.

**AJAZZ AJ159 Apex on `3151:5007`.** OpenMouse captured an AJ159 Apex on the 8K receiver id that the [AM Infinity](#am-infinity-8k-angry-miao) definition reads: product `AJAZZ 2.4G 8K`, the same `ffff:0002` control collection and the same `F7` receiver status (`01 00 54 01 00 01 02`, 84 % at its byte 2, Halo's byte 3 with the report id in front). The AM Infinity .100 receiver on the same id names itself `AM INFINITY 8K MOUSE`. The definition now has one group per product string: a product containing `INFINITY` keeps the `am_infinity` key and name, one containing `AJAZZ` is shown as "AJAZZ AJ159 Apex" under its own key `am_infinity:aj159_apex`. A receiver on this id naming neither is no longer asked; none is known.

Left out on purpose:

- The AM Infinity's own battery read `D6` (byte 1: 0 on battery, 1 charging, 2 full) is relayed to the mouse: `F6 05` select, `F7` polled until ready, `FE 40`, the command, `F7` again, `FC` read, `F6 00` release. OpenMouse found that cutting a relay off midway left the receiver refusing commands until it was replugged, and the JSON reader sends one feature exchange. Charging stays not reported.
- The `F7` status also carries a mouse-offline byte (OpenMouse's byte 4, Halo's byte 5: non-zero while the mouse sleeps, is off or uses another link) and the dock's spare battery (byte 10, Halo's 11). The frame this reader was built from (`05 00 00 64 01 01 01 02`, the AJAZZ Control Center project's own AJ159 APEX) has `01` in that offline byte while carrying a level, so the two sources disagree for the same receiver; Halo keeps reading the level as before and never reads the spare battery as the mouse level. OpenMouse's byte 0 (Halo's byte 1, which must be 0) is the receiver's "relayed reply ready" flag, so a reply taken while another app relays commands can be refused for that poll.
- Angry Miao's `88` "asleep" answer belongs to its Bluetooth read (`77` on `3151:402C`), which Halo does not use.
- `3151:402D` keeps the name AJAZZ AJ159 PRO (hardware-confirmed). It also serves the Lingbao M5 Pro, Attack Shark R2 and AJ179 PRO, which OpenMouse tells apart only by a device id read through the same relay; no product strings for them are known.
- Rapoo's feature report `0x2A` on `FF0B:0104` (data byte 8 = level), which kept answering on an idle VT9 Pro when its push report stopped, was measured only on the `24AE:1205` / `4405` revision, which another open change adds; the neighbouring feature report `0x2B` disconnects that mouse. The Rapoo reader stays listen-only.

### Fractal Design Scape

**Connection:** 2.4 GHz dongle (`36BC:0001`) or the headset on its USB-C cable (`36BC:2001`).

Both expose a 64-byte vendor collection on usage page `FF00` / usage `0001`. Output report `0x02` carries the device type and command; input report `0x02` echoes them. `GET_DEVICE_STATE` (`0x21`) is sent to the dongle type `0x11` and then the headset type `0xF1`: dongle payload byte 4 is 1 when the headset is linked, headset byte 15 is the percentage and byte 23 is 1 on the cable. From Fractal's Adjust Pro WebHID configurator. Only the state query is sent. **Unverified in this app.**

### Arbiter Studio Akitsu

**Connection:** 8K receiver or USB cable, vendor 373E: Akitsu `000A`/`0009`, Akitsu 3950 `0039`/`0038`, Akitsu Medium `0067`/`0066` (receiver/cable).

Vendor collection `FFFF:0000`, 65-byte feature report 0. A feature report with bytes 3=02, 4=02, 6=83 is followed by a feature read; status A1/A2 means answered, A0 means the mouse is asleep. Byte 7 is charging and byte 8 the percentage (both shifted when the report id is present). Read-only; no mode writes. **Unverified in this app.**

### Compx: Sharkoon and Zenith

**Connection:** Sharkoon Skiller SGM50W `260D:1125`, Zenith Pro receiver
`260D:1114` or USB cable `260D:1143`, interface 1.

Both answer the shared 17-byte Compx power frame `08 04 …` with the checksum
`0x55 - sum(bytes 0..15)` in byte 16, but on different transports. The Sharkoon
takes the request as a **feature** report on `FF02:0002` and answers on the
`FF01:0000` input collection with `09 04 00`, percentage in byte 6 and the
charging flag in byte 7 (no reply checksum). The Zenith takes an **output**
report on `FF02:0002` and answers on the same collection with `08 04 …`,
percentage byte 6, charging byte 7, millivolts bytes 8-9 and a frame sum of
`0x55`. The Zenith cable and receiver share one icon; the cable is read first,
since it is the one that charges.

Sources: BatteryHub 1.1.2 `src/drivers/dareu.cpp` (the EM901X feature/input
pair also serves `1125`, named there as the Sharkoon) and `src/drivers/zenith.cpp`
(observed on hardware from Zenith's "Segment"). The Sharkoon is untested in
BatteryHub; the Zenith level was tested there, its charging flag not.
**Unverified in Halo Battery.**

### DAREU A950 PRO Mg and A950 Wing (Jm)

**Connection:** DAREU 8K receiver `260D:1154`, A950 Wing USB cable `260D:1196`, A950 PRO Mg USB cable `260D:1117`; the A950 PRO Mg's receiver is `260D:1114` above.

DAREU's "Jm" mice take the same output-report exchange as the Zenith above: report `08`, command `04`, a 16-byte body whose sum with the report id is `0x55`, answered on the same `ff02:0002` collection (16-byte input and output reports, next to an `ff05:0000` service collection) with the level in byte 6 and a status in byte 7 (counting the report id). The status follows DAREU's own definition: 1 or 2 is charging, 0 is not charging, any other value leaves charging unknown. This applies to these ids and to the shared `1114` receiver; the Zenith cable `1143` and the DAREU A950 / EM901X feature path keep their flag rule (any non-zero value is charging), which the source does not cover. A reply still has to carry the `0x55` frame sum, as on `1114`. The sources name no interface number, so on these three ids the one `ff02:0002` collection is used on any interface. Each id has its own icon: the `1154` receiver pairs with several mice, and no cable-to-receiver handoff has been observed.

Source: OpenMouse-Project/mouse-protocol at `fbb6b751` (`src/dareu/index.ts`, `src/drivers/dareu/hid.ts`, `docs/dareu-a950-pro-mg.md`, `docs/dareu-a950-wing.md`; AGPL-3.0, facts only), which read `1154` and `1196` on hardware (charging shown on the Wing's cable) and `1114`; `1117` is untested there. The same source identifies `1114` as the A950 PRO Mg's own receiver (`TM265Dongle`), while BatteryHub saw it with a Zenith Pro: the icon keeps the name "Zenith Pro" (the golden records pin it, and neither source gives the receiver's product string to tell the brands apart). **Unverified in Halo Battery.**

### Areson / Redragon M915, M913

**Connection:** 2.4 GHz receiver `25A7:FA07` / `FA08`; the Xtrfy M4 RGB Wireless on `25A7:FA99`.

GetPower feature request on `FF02:0002` (interface 1), 17 bytes, checksum `0x55 - sum(bytes 0..15)`. The reply arrives on `FF01:0000`, starts `09 04 00`, carries a 0-10 level in byte 6 and charging in byte 7, and the whole frame sums to `0x55`. Level maps to 10 % steps. The Xtrfy M4 answers the same request with a Fantech-style frame instead: the `0x04` command leads at byte 0 (level in byte 5, charging in byte 6) or at byte 1 (level 6, charging 7), and the level is a plain percentage. BatteryHub's `areson.cpp` also accepts a third layout (level 4/5) that Halo refuses, because a frame reporting 1 % at byte 5 is indistinguishable from it and would be misread. The FA7B/FA7C family uses another scale and is not claimed. **Unverified in this app.**

### Machenike L7

**Connection:** 2.4 GHz receiver `248A:FF4C` or USB cable `248A:FF4E`; product string must be an L7.

Feature report `0x51`, command `0x06`, 21 bytes. The reply has the marker `8A 24 4E FF` at bytes 4-7, link bits in byte 10, level in byte 11 and charging in byte 12. Only this read is sent; the shared 248A vendor id is why the product string is required. **Unverified in this app.**

### Delux M800 Pro, Ninjutso Sora and Machenike M7 Pro

**Connection:** 2.4 GHz receiver `248A:5B2F` or USB cable `248A:5B2E`.

Source: BatteryHub ([krisgfx9/Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor), GPL-3.0) at commit `2c90c5c0b35dce82df7c3b0258453d1f63767e13`, `src/drivers/misc_mice.cpp`, `PollDeluxM800` (added in `004d97c6`, "Add Delux M800 Pro wireless mouse support"; the Sora name in `f55a13e3`, BatteryHub issue #1070). Its README lists the Delux M800 Pro on this receiver. Halo's reader (`DeluxM800Provider`) is a clean-room rewrite from these protocol facts; no code was copied.

Only the vendor collection `FF00:0001` is used, and only when its feature report is at least 33 bytes long (or Windows can't tell its length). It has no input or output report, so only feature reports are exchanged: SET_FEATURE `0C 01 20 00 <seq>`, zero-filled to the feature length, then about 20 ms later GET_FEATURE `0C`. The receiver wants the sequence number in byte 4 to grow with every request; Halo counts it up per request and wraps after 255. A valid reply starts `0C`, echoes `20` in byte 2 and is at least 20 bytes long. Byte 6 is the link (0 = no mouse linked), bytes 8-11 an ASCII model code (`M802` on the Delux M800 Pro), byte 15 the sensor, byte 18 the percentage (a value above 100 rejects the reply) and byte 19 the state: 0 discharging, 1 charging, 2 full. When the receiver's first reply has byte 6 = 0, Halo asks once more with the next sequence number and uses that reply if it is valid. The mouse counts as linked when byte 6 is not 0 or the percentage is above 0. Full shows 100 % and charging; charging shows the level when the mouse is linked with a level from 1 to 99, otherwise "charging" without a number (a charging 100 is not a level: see the M7 Pro below); discharging shows the level under the same condition and nothing otherwise. Any other state value keeps the level with charging unknown (Halo's choice; BatteryHub treats it as discharging).

With at most one receiver plugged in, the receiver and the cable share one icon (key `delux_m800:5b2f`). The cable is asked first; while it answers with the mouse linked, the receiver is not asked. The exception is a cable whose own answer contradicts the receiver: the receiver's product string names the Sora and the cable answers as another known mouse (for example `M263`, a Machenike M7 Pro). Those can't be the same mouse, so the cable gets its own icon (`delux_m800:5b2e`) and the receiver is still asked on its own key; the Sora's level stays visible and the M7 Pro's never goes into the Sora's history. A cable answering `M802` or an unknown code is no contradiction, and a receiver whose product string names no mouse (the #792 reporter's `Wireless-Receiver`) is never contradicted, so a wired M7 Pro on his own receiver keeps the shared key. When the mouse stops answering, the last level stays greyed (asleep) for 5 minutes, then the icon goes; a contradicting cable keeps its own greyed icon while it stays plugged in, and forgets it when it is unplugged. Receivers are counted by device instance from the HID path, not by collection.

Two or more receivers (for example a Sora's and an M7 Pro's) get an icon each, so one mouse can't hide the other, and each keeps its own asleep hold. Keys follow the receiver, not its place in the list: one receiver keeps `delux_m800:5b2f` and every other one gets its device instance appended (`delux_m800:5b2f:<instance>`), which it keeps while Halo runs, also after the first receiver is unplugged, so it never takes over that receiver's settings and history. A lone receiver moved to another USB port keeps the plain key. Nothing ties the cable to one of several receivers, so in that case the cable gets its own icon (`delux_m800:5b2e`) and every receiver is still asked; when the cable's mouse is also paired with one of them, that receiver may show a second icon for the same mouse (no owner has tested two receivers at once).

Naming: the icon is named by the endpoint that answered, from its own product string and model code. A product string containing "Sora" names it Ninjutso Sora: per BatteryHub the original Sora is an M800 Pro based mouse whose receiver names itself that way. Otherwise model code `M802` names it Delux M800 Pro and `M263` Machenike M7 Pro, and any other code gets the neutral name "Wireless mouse (248A:5B2F receiver)", since this receiver ships with other mice too. Another receiver's product string never names a receiver's reading. The cable borrows the receiver's Sora name only with ownership evidence: exactly one `248A:5B2F` receiver is enumerated, its product string names the Sora, and the cable's own reply doesn't name another mouse (its code is `M802`, the M800 Pro the Sora is built on, or an unknown code). So a wired M7 Pro answering `M263` next to a Sora receiver stays a Machenike M7 Pro. Halo can't tell a wired Delux M800 Pro (`M802`) from a Sora on its cable, so an M800 Pro cable next to a lone Sora receiver is still called Ninjutso Sora. The reader's Diagnostics lines show every reply's first 20 bytes and its model code, sensor byte, byte 6, percentage and state.

**Confirmed on hardware** on the [#792](https://github.com/HeyOkay/HaloBattery/issues/792) reporter's Machenike M7 Pro on this receiver (product string `Wireless-Receiver`, manufacturer `SSCYPL`, `FF00:0001` on interface 1, 33-byte feature report): on battery it answered `0c 01 20 00 03 01 10 00 4d 32 36 33 27 01 00 95 36 ff 35 00` (model `M263`, byte 6 = `0x10`, 53 %, state 0), and Halo showed 53 %. With the charging cable plugged in it answered 100 % with state 1 (`... 64 01`) and went back to the real level about 20 seconds after the cable came out, so a charging 100 that isn't state 2 (full) shows "charging" without a number instead of a green full icon. The reporter has no maker app that shows a level to compare with. The Delux M800 Pro, the Sora and the USB cable `248A:5B2E` remain unverified. The other `248A` ids (the AJAZZ cable, Darmoshark Telink, Niceboy, Machenike L7) belong to other readers and are never opened by this one.

### PowerColor ALPHYN AM10

**Connection:** 2.4 GHz receiver `2DBF:5036` (manufacturer `PowerColor`, product string `PowerColor MD10 Wireless Receiver`).

Source: two USB captures of PowerColor's own Keystone app reading the battery, made by the [#792](https://github.com/HeyOkay/HaloBattery/issues/792) reporter. Halo's reader (`PowerColorAm10Provider`) is written from those captures; no third-party code was used.

The receiver has `0001:0002` on interface 0, `0001:0006` and `000C:0001` on interface 1, and the vendor collection `FF00:0001` on interface 2 (interrupt IN `0x83` and OUT `0x04`, 64 bytes each, a 34-byte report descriptor without report ids). Halo uses only that interface-2 collection, and only when its output report is 65 bytes (64 plus hidapi's leading report-id byte `00`) or Windows can't tell its length. It first drains queued input (at most 4 reads of 10 ms each: the receiver also sends `c0 0a` frames on its own), then writes the battery request once: `c0 0a` followed by 62 zero bytes. It then reads with 100 ms timeouts, for up to about a second, until a frame starting `c0 0a 09` arrives; other frames are logged and skipped. Keystone also sends `c0 83`, `c0 82`, `c0 81`, `c0 06`, `c0 02`, `c0 04` and `c0 15`; Halo never sends anything but `c0 0a`.

Reply: `c0 0a 09 00 00 <level> <charging> 00 <lo> <hi>`, zero-filled to 64 bytes. Byte 0 is `c0`, byte 1 echoes the command `0a`, byte 2 is `09` (most likely the payload length), byte 5 the level in percent, byte 6 charging (0 = not charging, 1 = charging) and bytes 8-9 a little-endian value that is most likely the battery voltage in millivolts (shown in Diagnostics only). The two captured replies:

- Keystone showing 100 %, not charging: `c0 0a 09 00 00 64 00 00 32 10` (4146).
- Keystone showing 100 % with the charging cable plugged in: `c0 0a 09 00 00 64 01 00 dd 0f` (4061).

Unknown: both captures show 100 %, so byte 5 being the level is inferred from Keystone showing 100; no other level has been seen, nor the reply while the mouse is off or asleep. A level byte of 0 or above 100 is therefore treated as no reading, and a charging byte other than 0 or 1 keeps the level with charging unknown. When the same receiver is present but no level comes back, the last level stays greyed for 5 minutes; a receiver at another HID path never shows a level another one gave. The reader's Diagnostics lines show the collection, how many stale reports were drained, the first 12 bytes of every frame read, and the decoded level, charging byte and voltage.

**Confirmed on hardware** by the #792 reporter with test build 3: Halo and Keystone both showed 80 %, and charging showed with the cable in. A later Diagnostics file has `c0 0a 09 00 00 5a 00 00 d0 0f` = 90 %, 4048 mV. With the cable plugged into the PC the receiver once answered `c0 0a 03 00 ec fa 0a ...` instead: a shorter frame (byte 2 `03`) with no battery fields, so Halo kept the last level greyed. Its meaning is unknown.

### MSI VERSA 300 ELITE, Clutch GM31 / GM41

**Connection:** VERSA `0DB0:9E22`; GM31 receiver `0D3C` / cable `0D3B`; GM41 receiver `0D4C` / cable `0D4B`.

VERSA and GM31 answer output request `00 0F 20 00 ...` on `FF0D:00B0` or `FF00:0001`; the reply starts `0F 20` and byte 14 is charging bit 7 plus the percentage. The GM41 only pushes `A0 <raw> 07 ...` on `FF10:0006`, mapped through MSI's curve. MSI Center's `41 80` remote-control request is deliberately not sent. **Unverified in this app.**

### MSI VERSA PRO WIRELESS and STRIKE PRO WIRELESS

**VERSA PRO WIRELESS** (`0DB0:1FC6`) and **STRIKE PRO WIRELESS**
(`0DB0:1620`) use HID interface 1, usage page `00FF`, usage `0001`.

The battery query is a 65-byte HID output report:

`00 0D B0 01 00 00 00 05` followed by 57 zero bytes.

The 65-byte response has message type `05` at byte 7, battery percentage
at byte 9, and external power state at byte 10 (`01` = external power
present, `02` = external power absent). The exact power source is not
identified. A fully charged device still reports `01` while external power
is connected; there is no separate charge-complete value. A zero battery
level may be reported during power-switch transitions with either external
power state. Zero battery levels are treated as no reading, regardless of
byte 10. The request is sent using HID output `write()`, not a feature
report.

The request and response format was verified on physical VERSA PRO WIRELESS
and STRIKE PRO WIRELESS receivers using HidSharp 2.6.4. Halo Battery polls
these devices on each poll (60 seconds by default) and maintains separate status
entries for the mouse and keyboard.

### MOONDROP GM01 Pro

**Connection:** 2.4 GHz dongle `35D8:0133`, consumer collection on interface 3; on some receivers it enumerates on interface 4 instead (Windows 11: interface 3 is `FF02:0002`, interface 4 collection 3 is `000C:0001` with 64-byte reports). Interface 3 is read for any consumer collection, as before; interface 4 only for `000C:0001` (usage 1), the collection that answered in the capture below. On its USB cable the headset has no control channel.

Report `0x4B`, read `0x80`: command `0x27` returns link in byte 8 and percentage in byte 9; command `0x31` is answered by the dongle with link in byte 4. On the cable the headset drops the radio link, so when no consumer collection answers and an interface 3 consumer path has no `&col` collection marker, Halo infers charging over USB and shows no battery level: the reader keeps no earlier receiver level. Interface 4 paths never take this inference (no capture shows the cable on interface 4); a silent interface 4 collection shows the headset offline. **Unverified in this app.**

Interface 4 evidence ([#965](https://github.com/HeyOkay/HaloBattery/pull/965), a direct hidapi capture on Windows 11 with the headset on, not a Halo build): `4B 80 27` sent to interface 4 collection 3 (64-byte output) answered `4b 80 27 06 00 00 00 00 01 32` (link 1, 50 %), and `4B 80 31` answered `4b 80 31 01 01 ...` (link 1). The integrated Halo read on that receiver and the USB cable path are not tested yet.

### Ninjutso Sora V2; Sprime PM1

**Connection:** Sora V2 receiver `1915:AE1C` / cable `AE11`; Sprime PM1 receiver `AC1C` / `AD8C`, cable `AC11` / `AC12` / `AC13`.

Collection `FFA0:0001`, feature report `0x05`, command `0x15`, 32-byte request. Reply byte 9 is the level (0 means 100), byte 10 charging, byte 11 full (Sprime), byte 12 online. Only this read is sent. **Unverified in this app.**

More Sora V2 ids from OpenMouse-Project/mouse-protocol `src/ninjutso/index.ts` and `src/drivers/ninjutso/hid.ts` @fbb6b751 (AGPL-3.0, facts only; NinjaForce's id table, not hardware-verified there): the mice `1915:AE12`-`AE16` (cable ids, like `AE11`) and the receivers `AE8C` and `AE8A` (NinjaForce's 1000-8000 Hz receivers, as the Sprime PM1's `AD8C` sits next to `AC1C`), all on the same legacy report-5 protocol. That source reads their battery from a report-4 settings block instead; Halo sends them only the `0x15` status read above. Each of these ids has its own icon (`ninjutso:sora_v2:<pid>`): no frame says which receiver a cabled mouse belongs to, so none is folded into the `AE1C` / `AE11` icon. **Unverified.**

### FlyDigi Vader 5 Pro

**Connection:** vendor HID collection `37D7:2401`, `FFA0:0001`.

Uses [SDL's Flydigi HIDAPI protocol](https://github.com/libsdl-org/SDL/blob/main/src/joystick/hidapi/SDL_hidapi_flydigi.c):
check architecture (`00 5A A5 07 00 00`), then request device info
(`00 5A A5 01 02 00`). The info reply carries the charging state and battery
level in 20% steps: byte 11's low nibble is a step of 0-5. SDL's Flydigi HIDAPI driver
reports the same 20% steps (it multiplies the step by 20 for every model but the Apex 6,
which uses 10% steps); no finer level is known from this report. No mapping,
mode-change or control-acquisition commands are sent.

The standalone HID reader runs only when no XInput slots are connected. If any
slot is connected, it defers to the existing XInput provider to avoid duplicates.
Endpoints that return no usable reading are retried after 15 seconds. Device keys
use 16 hex characters from a hash of the HID path; moving the receiver to another
USB port can change the key, separating its history and saved name. Keys from the
initial 64-character test build are migrated when the same endpoint answers.

**Confirmed on Windows (#614):** 100% battery reading and recovery after power
cycling with XInput disabled; charging indication over USB cable and while docked;
the level falling on battery (to 80%, in the report's 20% steps).

The dock test used a separate receiver plugged into the dock. Removing it left
only `37D7:6001`; `37D7:2401` and the battery reading disappeared. This provider
queries `37D7:2401` only. The tester reports that both manual power-off and sleep
also removed the interface and tray icon. Retry behaviour with a present but
unresponsive interface remains unverified on hardware.

### GameSir G7 Pro; FlyDigi Vader Pro

**Connection:** 2.4 GHz receiver (shows up as an Xbox controller)

Windows.Gaming.Input battery report: exact percentage and charging state. XInput is the fallback (four levels only)

Not every G7 Pro gives a real Windows.Gaming.Input report. On its dongle as `3537:6701` ("GameSir-G7 Pro", listed by Windows as a "HID-compliant game controller") the pad reported `Discharging`, 100 of 1000 mWh (10 %) on every read while GameSir Nexus showed 89 % ([#665](https://github.com/HeyOkay/HaloBattery/issues/665)); a full G7 Pro in its Xbox mode gave the same 100-of-1000 report in LNPANDY/NX2Apple#1033. That exact report on that identity is not shown as a level. Its XInput slot says "disconnected", so the pad is shown without a level until a source for its own battery report is found. A listen-only test build heard nothing battery-like in that mode: over two minutes of use the gamepad collection (`0001:0005`) sent a single report of centred sticks and `fff0:0040` sent nothing. The same pad in its Xbox mode, `3537:109c` ("Xbox One Game Controller"), does move: the owner's log has 700, 700, 400, 1000, 1000 and 1000 of 1000 over two days, the last while GameSir Nexus showed 91 %, so that report is shown as Windows gives it.

### GameSir G7 Pro 8K

**Connection:** 2.4 GHz dongle (`3537:10c6` for the Aimlabs edition), USB cable (`3537:10c5`) or the charging dock (the pad stays on its dongle). Requires exactly one controller in both XInput and Windows.Gaming.Input and one matching vendor collection; otherwise the existing XInput fallback is kept.

The pad is an Xbox 360 controller for Windows: XInput says "wired" and Windows.Gaming.Input returns the `1000/1000` placeholder whatever the charge, which showed as a permanent 100 %. Its second HID collection (`fff0:0040`, the one GameSir Connect uses) carries input report `0x12` with the charge state in byte 35 (`01` charging) and the level in percent in byte 36. Source: GameSir Connect 1.11.9, `proxyG7ProCE.parseGamepadState()`, and its `G7ProCE` mode table for the product ids of the other editions (Gold, Nioh 3, NBA 2K, Golden Apple - unverified). The pad does not send report `0x12` on its own (an idle pad stayed silent for minutes); it follows any request on that collection, so the read-only "read current profile" request `0F 0B` (`getReadCurrentProfileCommand`), which GameSir Connect sends when it loads the pad's profile, is written and the report arrives within 0.01 s. Only this request is sent; levels above 100 are refused. **Confirmed on hardware on Windows** by the owner on the Aimlabs edition with GameSir Connect closed: 100 / 98 / 97 % matched GameSir Connect, charging was reported on the cable and on the dock (`01 60` = charging, 96 %), idle and in game. Right after power-on the pad reported 100 % once and 98 % two minutes later: its own estimate settling.

The **GameSir Cyclone 2** (`3537:100b`, #221) exposes the same `fff0:0040` collection, and GameSir Connect's `proxyC2.parseGamepadState()` reads the charge state and level from the same bytes 35-36, so the same reader is used for it. When charging it enumerates as **`3537:0575`** with the same collection, while Windows exposes the charging identity as a generic Xbox pad (`3537:1053`); the XInput provider pairs that generic report to the GameSir collection instead of showing its `1000/1000` placeholder. The receiver was confirmed by the reporter on 2026-11-14 (85 % matching GameSir Connect); the charging identity reports an all-zero `0x12` before its real state, so the reader skips zero reports, then reads the same pad's generic `1053` collection as a fallback and keeps the Cyclone 2 name. **Confirmed on hardware** by @grimmlium on 2026-11-14: 86 %, charging, matching GameSir Connect.

### BEITONG KP40D

**Connection:** 2.4 GHz receiver (`20bc:515c`); wired and Bluetooth modes are not covered. Requires exactly one controller in both XInput and Windows.Gaming.Input and one matching receiver. With multiple controllers, the existing XInput fallback is kept; Windows.Gaming.Input enumeration order cannot identify an XInput slot.

The vendor collection on interface 1 (`00ff:0003`): a 64-byte output report `02 15` followed by zeros is answered by a report starting `02 15`, with the level in byte 2 and the charger state in byte 4 (`50` on battery, `51` charging). Source: the owner's USBPcap capture of BEITONG iControl 1.0.5 on 2026-11-10 (`beitong-battery-20261110.pcapng`). This is the controller's estimate, which rises during charging and settles after unplugging; levels above 100 and unknown charge states are refused. Only the status request is sent. The reading replaces Windows' `1000/1000` placeholder when one XInput controller and one matching receiver identify this pad. **Confirmed on hardware on Windows**, with iControl closed: receiver level, charging/unplugging transitions and wake after sleep.

### GameSir Nova, Nova Vision, T3XS, Cyclone 3, N3S

**Connection:** 2.4 GHz receiver or USB cable, XInput mode: Nova / Nova 2 / Nova 2 Lite receiver `3537:1098`, Nova Lite 2 receiver `1040`, Nova 2 Lite cable `100F`; NOVA VISION cable `1141` / receiver `10BD`; T3XS cable `105A` / receiver `10BE`; Cyclone 3 `10ED` / `10EF`; N3S `10E8` / `10E9`. Requires exactly one controller in XInput and Windows.Gaming.Input, like the other XInput vendor readers; the vendor collection is taken from the `3537` collections already enumerated for naming, so nothing else is enumerated.

XInput lists these pads as wired Xbox 360 pads, so the level comes from their vendor collection on usage page `FF7A` (64-byte reports, no report id). Nova family: the "device info" request `00 01 01` (report id 0, then `01 01`) is answered by a frame starting `01` with the battery in byte 18: `0`-`100` percent or `FF` = charging with no percentage on the Nova / Nova 2 / Nova 2 Lite; on the NOVA VISION and T3XS bit 7 is the charging flag and the low 7 bits the percentage (a value above 100 is refused). Cyclone 3 / N3S: the "BaseInfo" request `00 20 00 04 24` is answered by `20 00 23 ...` with the percentage in byte 21 and `1` in byte 22 while on USB or the dock. Unsolicited `F4 00` state frames are skipped. When a Nova says "charging" without a percentage (`FF`), it is shown as charging with no level: its answer names no pad, so a level read earlier in the same XInput slot can't be tied to it (another pad can take the slot between two polls). While the vendor query gets no answer, Windows' `1000/1000` placeholder for these ids is not shown as a level.

Source: BatteryHub ([krisgfx9/Wireless-Device-Battery-Monitor](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor), GPL-3.0) at commit `1f964ae1`, `src/drivers/gamesir.cpp` and `tests/gamesir_driver_test.cpp`; a clean-room port, used as a protocol reference only. BatteryHub took the Nova query from two MIT tray apps (GamesirBatteryTray, Gamesir-Nova-2-Lite-Battery-Detection); the NOVA VISION / T3XS bit-7 layout and the Cyclone 3 / N3S query were read out of GameSir's client and are marked untested there, as is the `1040` receiver. Only these read-only queries are sent. **Unverified in this app**: no hardware was available.

### GameSir NovaPro and Tarantula Pro (SAPJoy)

**Connection:** NovaPro (Super Nova / T4NPro) or Tarantula Pro receiver `3537:103E`, NovaPro cable `100E`, Tarantula Pro `1050`; XInput mode, exactly one controller as above.

Vendor collection on usage page `FFA0` (output report `07`, 32 bytes; input report `06`, 64 bytes). The read-only GetDeviceInfo request is `07 03 0A 01` zero padded to 32 bytes; the answer is `06 <len> 0A 01 <id> <firmware x2> <address x6> <battery> <type>`, where the length byte counts itself and must cover the type byte and fit in the read. Battery `0`-`100` is the percentage, `FF` means charging with no percentage, and other values above 100 are rejected. While `FF` is reported, the level last read on battery is shown only if this answer carries the same controller address under the same VID:PID as that reading; otherwise no level is shown. The address stays in memory for that match and is omitted from diagnostics; an all-zero or all-`FF` address counts as no address. The display name is the HID product string, since `103E` is shared by both models. Windows' `1000/1000` placeholder is not shown as a level.

Source: BatteryHub at `1f964ae1`, `src/drivers/gamesir_sapjoy.cpp`, `gamesir_sapjoy_protocol.cpp`, `docs/gamesir_sapjoy.md` and its protocol test (clean-room port, protocol reference only). BatteryHub confirmed it on a NovaPro receiver (`103E`: 96 % against the vendor app's 96 %, `FF` while charging); the cable and the Tarantula Pro are untested there. **Unverified in this app.**

### BEITONG KP20 and KP70

**Connection:** KP20 / BTP-KP20 receiver `20BC:5128`, KP70 / BTP-KP70A receiver `20BC:5130` (XInput mode; the KP70 dongle's start-up id `20DD:5130` does not answer and is left alone). Exactly one controller and exactly one `00FF:0003` collection, as for the KP40D.

The same report `02` "get base info" request as the KP40D, answered by `02 15 <level> 00 <charge>`. The KP20 scrambles every byte after the report id in both directions with a fixed nibble cipher, `enc(x) = S[x >> 4] << 4 | ((x & 0x0F) ^ 0x08)` with `S = 0 A 6 F 1 C 2 9 E 3 7 D 4 B 5 8`; zero padding stays plain, so the request goes out as `02 AD` followed by zeros. The KP70 uses plain bytes; its echo of the request (all zero after `15`) is skipped and only the low nibble of the charge byte counts. Charge `1` is charging and `0` on battery; any other charge value keeps the level with charging unknown. Levels above 100 are refused.

Source: BatteryHub at `1f964ae1`, `src/drivers/beitong.cpp` (clean-room port, protocol reference only). BatteryHub reverse engineered the KP20 from BEITONG iControl 1.0.5 and a BTP-KP20 receiver's USB traffic and tested it on hardware; the KP70 comes from a user's measurement on a KP70. BatteryHub also scrambles the KP40D request, but Halo's KP40D owner capture shows plain bytes, so the KP40D reader above is unchanged. **Unverified in this app.**

### FlyDigi Apex 5

**Connection:** 2.4 GHz receiver or USB cable, `37D7:2501`, vendor collection `FFA0:0001`. Read through its XInput slot (one controller, Windows.Gaming.Input identity `37D7:2501`) or, with no XInput slot connected, by the standalone FlyDigi reader next to the Vader 5 Pro.

The same SDL queries as the Vader 5 Pro, sent as output report `03`: architecture `03 5A A5 07 00 00`, then info `03 5A A5 01 02 00`. The answers may carry an input report id before `5A A5`. The info answer must name an Apex 5 model id in byte 5 (128, 129, 133, 134 or 135) and a link byte 6 that fits the architecture answer (`01 00` means a newer firmware where 0-1 is valid; otherwise 1-2). Byte 11 is the state (high nibble: 0 battery, 1 charging, 2 full) and a 0-5 step of 20 %; anything else is refused. Each answer is awaited for up to 0.8 s.

Source: BatteryHub at `1f964ae1`, `src/drivers/flydigi.cpp` and its README (clean-room port, protocol reference only); BatteryHub tested the Apex 5 on hardware over its receiver and a USB cable, and saw model id 135 on a real Apex 5. BatteryHub's table also lists the Apex 6 (`2502`), but its README says the Apex 6 is not covered, so Halo does not read it. **Unverified in this app.**

### 8BitDo Ultimate 2C Wireless (XInput)

**Connection:** 2.4 GHz receiver in XInput mode (`2dc8:310a`).

The receiver poses as a wired Xbox pad: XInput says "wired" and Windows.Gaming.Input returns its
`1000/1000` placeholder, so Windows has no level. Like the Ultimate 2's receiver it has the vendor
collection `ff7a:0001` (interface 2, 64-byte reports), but on hardware (an Ultimate 2C base model,
[#758](https://github.com/HeyOkay/HaloBattery/issues/758)) it answered neither of the Ultimate 2's
read-only questions ("device info" and the pad query, above), and 8BitDo's own Ultimate Software shows
no battery for the 2C either. So the receiver is never asked: the pad is named "8BitDo Ultimate 2C
Wireless" and always shown as "connected, battery level not reported", with no charging state,
whatever status Windows gives its placeholder and whatever XInput says ("wired" or a wireless grade).

Windows' own gamepad collection on interface 0 (made by Microsoft, `&IG_00` in its path) is never
opened, by this reader or by the D-input listener below: reading it makes XInput drop the pad (#461).

BatteryHub at `1f964ae1`, `src/drivers/eightbitdo.cpp` (`PollVendorCollection`), asks every 8BitDo
vendor collection the Ultimate 2's way, without marking the 2C tested; the test in #758 showed the 2C's
receiver doesn't answer it.

### 8BitDo D-input controllers from BatteryHub

**Connection:** Bluetooth, USB or the 2.4 GHz receiver in D-input mode: Ultimate 3-mode `2DC8:202F` / `202E`, Ultimate 2C Wireless `301B` / `301A` / `310A`, Ultimate 2.4G `3012` / `3013`, Ultimate Bluetooth `6007`, and `3106` (Ultimate Wireless / Pro 2 wired), which is named by its USB product string.

Listened to, never written, like the Pro 2 / Pro 3 reader above: byte 14 of the gamepad collection's (`0001:0004` / `0005`) input report `01` or `04` holds the percentage in bits 0-6 and charging in bit 7; zero and values above 100 are refused. BatteryHub reads these ids without the feature `06` switch, so a silent pad is shown as "connected, battery level not reported yet". Only a device with a gamepad collection is read: the Retro 87 keyboard receiver shares `202E` and has none, so it is left to the keyboard readers.

Source: BatteryHub at `1f964ae1`, `src/drivers/eightbitdo.cpp` (`kModels`, `PollDInputGamepad`) and `tests/eightbitdo_driver_test.cpp` (clean-room port, protocol reference only). BatteryHub's own test covers `3106`; it does not mark the others as tested. BatteryHub also sends vendor-channel queries (`81 04 ...` on `FF7A` / `FFA0`) to these ids and guesses "USB cable, charging" from the reported internal id; that guess is only established for the Ultimate 2, so Halo does not port it. **Unverified in this app.**

### LeadJoy controllers (XInput)

**Connection:** LeadJoy's LiteEMF 2.4 GHz dongle `4131:3519` in XInput mode (the cable shows the same id), vendor collection `FF80:0001` on interface 4: 64-byte input and output reports without a report ID. In XInput mode Windows calls the pad wired at full grade and Windows.Gaming.Input only has its `1000/1000` placeholder, so neither is a level. Requires exactly one controller in both XInput and Windows.Gaming.Input, as for the other dongle readers. Because the cable and the dongle share the id, more than one device can show `FF80:0001` while XInput has one pad, and nothing ties either one to that slot: each device is asked, and if more than one answers, the slot shows no level or charging state instead of whichever answer Windows listed first. Collections of one device (the same interface path apart from `&colNN` and the collection index) count as one device.

LeadJoy's PC tool (`device_manager_lib.dll`, its "Zhiwan" protocol) uses LiteEMF short frames `A5 <frame length> CC <MessagePack> <sum of the preceding bytes>`. The battery request is `A5 08 CC 81 A1 63 0E 0C` (`{"c":14}`); the answer is `{"c":14,"e":0,"r":{"mb":77,"sb":0,"cs":0}}`, with `mb` the level in percent and `cs` 1 while charging, 0 on battery. Source: [Voltide's `LeadjoyProvider.cs` at `e62007d`](https://github.com/sdparklab/Voltide/blob/e62007de0a635842724725d77ba3cda6fe01c1cf/src/Providers/LeadjoyProvider.cs) with a Saber Plus answer (`A5 1A CC 83 A1 63 0E A1 65 00 A1 72 83 A2 6D 62 4D A2 73 62 00 A2 63 73 00 69`), and JMechan/wirebatt's `leadjoy_zhiwan.rs`; protocol reference only. Halo sends only this request, at most twice per poll, and skips frames for other commands, since LeadJoy's own app talks on the same collection. Answers with `e` other than 0, a level outside 1-100 or a bad checksum are refused; a `cs` other than 0 or 1 leaves charging unknown. The dongle id is shared by more than one LeadJoy model, so the icon is a neutral **LeadJoy controller**. Without an answer the slot shows no level rather than wired-full. **Confirmed on hardware** in [#728](https://github.com/HeyOkay/HaloBattery/issues/728#issuecomment-7681019508): a Saber Plus on its dongle in XInput mode showed 26 % on battery and charging with its cable in. While it charges the controller reports a higher level (26 % became 56 %, 47 % became 63 %) and drops back when the cable comes out; the answer itself carries that level (`... a2 6d 62 38 ... a2 63 73 01 55`, `mb` 56 with `cs` 1), so Halo shows it as the controller reports it.

### Nintendo Switch Pro Controller, Joy-Con (L) / (R)

**Connection:** Bluetooth (057E:2009, 2006, 2007)

Byte 2 of the controller's own input report: level 0-8 in steps of 2 (full, medium, low, critical, empty) and the charging bit, shown as SDL shows it (level / 8, so 100 / 75 / 50 / 25 / 0 %) with the level name in the tooltip. When Steam has put the controller in the full mode, the 0x30 reports carry the byte and nothing is written; otherwise one read-only subcommand (0x02, request device info) is sent and its 0x21 reply carries the byte. The controller mode is never changed. USB is not read (the controller charges there). **Unverified** - no Switch controller was on hand, so a level above 8 is refused rather than shown

### Sony DualSense (PS5)

**Connection:** USB or Bluetooth

Read straight from the HID input report (USB byte 53, Bluetooth full report byte 54).
Bluetooth requires the full-report mode described below; USB supplies the battery
without that switch. The displayed level uses Sony's 10% bins, not a finer
measurement. DualSense Edge is an admitted identity but has no separate hardware
confirmation in this catalog.

### Sony DualShock 4 (PS4)

**Connection:** USB cable and Bluetooth (054C:09CC)

Read straight from the HID input report: level and charging state (USB byte 30,
Bluetooth full report byte 32), displayed in Sony's 10% bins.

**PlayStation Bluetooth full reports:** a DualShock 4 or DualSense sends its
battery level over Bluetooth only in full-report mode. Enabling it makes the
controller invisible to games using DirectInput until it is powered off and on
again ([#96](https://github.com/HeyOkay/HaloBattery/issues/96)). HaloBattery
therefore leaves the mode unchanged by default: a level appears if Steam or a
game has already enabled it; otherwise the controller appears without a level.
Users who accept that compatibility tradeoff can enable **Preferences >
PlayStation full mode (Bluetooth)**. USB battery reporting does not need it.

#### Sony battery validation and physical identity

Battery codes follow Sony's [Linux hid-playstation driver at
`666539e`](https://github.com/torvalds/linux/blob/666539eecdf4db623f5e3c3e55cf9f2dfad24aa4/drivers/hid/hid-playstation.c):
DualSense parsing at lines 1610-1638, DualShock 4 at 2550-2588. Keep the existing
10% display bins. DualSense state 2 means full independently of the level nibble;
DS4 cable level 11 means full. Fault/reserved states are unavailable, not full or
still connecting. For DS4 without a cable, refuse undefined bins 11-15 rather
than applying Linux's saturation-to-full behavior. Reports must include the
complete 64-byte USB or 78-byte Bluetooth input frame.

On Sony USB `054c:05c4`/`09cc` (DS4) and `0ce6`/`0df2` (DualSense/Edge), only the
explicit `0001:0005` gamepad collection receives one pairing-info GET_FEATURE on
its already-open handle per poll. Sources: SDL at `c8da179`:
[PS4 lines 266-277 and 317-344](https://github.com/libsdl-org/SDL/blob/c8da179691f909734cd1b124c930e49311428996/src/joystick/hidapi/SDL_hidapi_ps4.c#L266)
uses report `0x12` with a 64-byte caller buffer;
[PS5 lines 375-433](https://github.com/libsdl-org/SDL/blob/c8da179691f909734cd1b124c930e49311428996/src/joystick/hidapi/SDL_hidapi_ps5.c#L375)
uses report `0x09` with a 128-byte caller buffer. Both read the controller address
from bytes 6..1. Linux's `ps_get_report` (799-818), `dualsense_get_mac_address`
(1183-1199) and `dualshock4_get_mac_address` (2148-2166) establish the echoed report
ID and complete 20-/16-byte payloads required here. Zero/broadcast or malformed
addresses are refused. Larger caller buffers account for HID report padding.

No new pairing read is made on Bluetooth: SDL's PS5 lines 427-428 warn it can
enable enhanced reports there. Unknown collections, other vendors, the `05c5`
Strikepad and `0ba0` wireless adapter are excluded from these new reads. Existing
battery-trigger behavior and the Bluetooth opt-in remain unchanged. There is no
persistent path-to-address cache: a different pad may reuse the same USB path
between polls. The existing bounded native transport handles these reads; no new
worker/process or dependency is introduced. These new identity reads have only
offline coverage in this change, not hardware confirmation.

Canonical unique addresses combine only one USB and one Bluetooth connection of
the same model. Duplicate addresses or conflicting metadata keep every endpoint
visible. Only an actually observed MAC-formatted old key can prove a settings
migration; plain, port-based or arbitrary old serial keys cannot prove their
historical owner, even if one controller is present now. Ambiguous legacy settings
must be selected again. Anonymous clones remain port-dependent; no level, list
order or controller count is used as a physical identity.

### Steam Controller (2025) with its puck

**Connection:** wired USB `28de:1302`, or puck `28de:1304` (Proteus) / `28de:1305` (Nereid).

Passive input only. The wired identity requires `ff00:0001` and a nonnegative USB
interface. Puck controller slots use interfaces 2-5: prefer `ff00:0001`, then
another vendor page, then gamepad `0001:0005`, preserving the prior listen-only
fallback order. Sources: SDL at `742645f`,
its [device identities](https://github.com/libsdl-org/SDL/blob/742645fe283a0a724bb85da0e247c4ad14fc2329/src/joystick/controller_list.h#L682-L685),
[Triton driver selection](https://github.com/libsdl-org/SDL/blob/742645fe283a0a724bb85da0e247c4ad14fc2329/src/joystick/hidapi/SDL_hidapi_steam_triton.c#L444-L486)
and [battery structure](https://github.com/libsdl-org/SDL/blob/742645fe283a0a724bb85da0e247c4ad14fc2329/src/joystick/hidapi/steam/controller_structs.h#L687-L697).
Report `43` carries charge state then percentage; `79`/`46` signal connection
changes. BLE `1303`, the older `1142` dongle and other Valve products are excluded.
No output/feature reports or lizard-mode changes are sent.

The [PR #265 recovery](https://github.com/HeyOkay/HaloBattery/pull/265) observes
all slots within one shared five-second round-robin window, with a 0.4-second
quiet window, at most 16 handles and 4096 reports per slot. A battery/disconnect
reply ends that slot's observation; every handle closes after polling. Keys
include normalized USB instance, PID and interface, so duplicated serials do
not merge physical controllers. Legacy aliases are accepted only when unambiguous.

The prior [#58 puck confirmation](https://github.com/HeyOkay/HaloBattery/issues/58)
remains: `43 01 5f` reported 95%, `43 04 64` 100%/charge complete, with cached
readings greyed while quiet. Wired USB and the recovered multi-device behavior
have fake-device tests but were not tested on hardware in this change. A level
above 100 is refused rather than shown.

### Xbox-compatible controllers (other models)

**Connection:** USB or the Xbox wireless adapter

Any Xbox-compatible controller is read the same way as the GameSir G7 Pro: the battery level from `Windows.Gaming.Input.RawGameControllers`, with XInput's coarse level (low / medium / full) as the fallback. Controllers other than the GameSir have not been individually tested on hardware, apart from the third-party pad below.

A third-party Xbox-protocol pad can leave XInput's battery type at "disconnected" (or report only the coarse "medium") while Windows.Gaming.Input still returns a real percentage. When exactly one XInput slot and one WGI report are present, use that report even if its vendor id is not one this provider names; this is the `2c16:a2b3` "Xbox One Game Controller" from [#596](https://github.com/HeyOkay/HaloBattery/issues/596), which reported 70 % and answered at once in the test build. A `remain=full=1000` placeholder is still refused, and the acceptance is limited to the unambiguous one-slot/one-report case.

#### Identifying Xbox-compatible controllers and keyboard interfaces

Windows can give an Xbox-compatible controller a generic name in Windows.Gaming.Input
and a compatibility id in XInput. For each connected slot we request the optional
XInput 1.4 extended capabilities, following SDL's [ordinal lookup](https://github.com/libsdl-org/SDL/blob/main/src/core/windows/SDL_xinput.c#L89-L90),
[record layout](https://github.com/libsdl-org/SDL/blob/main/src/core/windows/SDL_xinput.h#L202-L231)
and [slot query](https://github.com/libsdl-org/SDL/blob/main/src/joystick/windows/SDL_xinputjoystick.c#L86-L96).
Missing ids never justify hiding a slot. One remaining unambiguous WGI report
can still supply a model for naming. Slot numbers and user overrides are preserved.

The Windows Configuration Manager query uses present HID nodes with an `&IG_` component.
Follow `DEVPKEY_Device_Parent` past the compatibility interface to the physical device.
Prefer its bus-reported description, then its friendly name. The Windows SDK defines
the keys in `devpkey.h`. Never use list order, a shared hub or just a vendor id to identify a pad.
Metadata is cached for up to eight seconds and refreshed on slot or id changes.
No extra HID collections are opened and no vendor commands are sent by this lookup.

On the test PC, the GameSir-G7 Pro reported `045E:02FF` through XInput and
`3537:105E` on its USB parent. The NuPhy Air75 HE (`19F5:6138`) also published a
wired XUSB slot. Filtering requires a unique slot match, wired battery type,
a USB XUSB interface and a separate boot keyboard interface
(`Class_03&SubClass_01&Prot_01`, with a `kbdhid` child) under the same USB device.
An unrelated keyboard or a macro collection is insufficient. Ambiguous devices,
receivers and controller-like product names are retained. The keyboard's battery
report cannot supply another pad with a level. The keyboard's own provider is independent.

WGI report order is not an XInput user index. Associate a level only with one
eligible WGI report and one XInput slot; multiple pads keep their own coarse
XInput levels. An ambiguous receiver's "wired" type has no trustworthy percentage
or charging state, so it stays unknown. Observed disconnects invalidate per-slot
levels and WGI associations. XInput exposes no persistent identity here; swapping
controllers between observations without an observed disconnect cannot establish
a new physical owner. WGI nullable Int32 capacities must satisfy
`0 <= remaining <= full <= 2147483647`, with `full > 0`, rather than being clamped.

GameSir Nova 2 Lite `3537:1098` has a captured false-full WGI report:
`Discharging`, `remaining=full=1000`, `rate=None` ([owner comparison](https://github.com/HeyOkay/HaloBattery/issues/142#issuecomment-5879245780),
[exact identity and report](https://github.com/HeyOkay/HaloBattery/issues/142#issuecomment-5885746260)).
The same narrow rule appeared in [the prior provider fix](https://github.com/casparas123/HaloBattery/commit/f2e6a834dde1aa829f708a16f473b5f18718f752).
Refuse that exact report on that identity only; other models and charging/idle
reports may legitimately be full. No HID request is added for this fallback.

## Microphones

### DJI Mic Mini 2

**Connection:** USB receiver (`2CA3:4011`, "Wireless Mic Rx") - interface 6, which needs WinUSB

The receiver keeps its status on a vendor-specific USB interface (class `ff`, subclass `f0`, bulk IN `0x86` / bulk OUT `0x06`), not on HID: its four HID collections are silent, and Windows reports no battery for a USB microphone. The frames are DJI's DUML framing - `0x55`, total length, `0x04`, a CRC-8 over the first three bytes, the body, then a reflected CRC-16 (`0x8408` / X-25); v2 firmware seeds that CRC with `0x3692` and the whole frame then checksums to zero. The device pushes on its own, and nothing is ever sent to it.

Three pushes arrive: a **status** push with one 32-byte slot per connected transmitter, an **identity** push (serials and product names) and an **audio-level** push. In the status push, header offset 44 is the connected bitmask (bit 0 = TX1, bit 1 = TX2) and each slot carries, at slot offset +7, the docked/charging bit (`0x02`) and a **seven-step gauge** in bits 2-4 (`1` = full, `7` = the last reading before the transmitter shuts off). That is a gauge, not a percentage, so the tray shows an estimate and says so, while the raw gauge stays in the diagnostics. A transmitter that is switched off has no slot and loses its bit, so its icon leaves the tray - after a short grace period, so a dropped push does not make it blink.

Protocol from [ShadowBitBasher/DJI-Mic-Control](https://github.com/ShadowBitBasher/DJI-Mic-Control) (PROTOCOL.md, Unlicense; its USB id table is this receiver's id). The frame layout, both CRC seeds and the gauge were re-derived against a receiver here - 118-byte status pushes, 182-byte identity pushes naming both transmitters, every frame CRC-valid - and **confirmed on hardware** with two Mic Mini 2 transmitters.

**The driver step.** The current native C# reader requires an existing **WinUSB**
binding on interface 6. With [Zadig](https://zadig.akeo.ie), select the receiver's
"Interface 6", choose **WinUSB**, replace that interface's driver and replug.
The separate audio interfaces retain their own drivers. HaloBattery never
installs or changes the binding itself. Without it the provider reports no
microphone battery and explains the failure in diagnostics. The native reader
uses Windows WinUSB directly; Python, PyUSB and libusbK are not runtime
prerequisites or interchangeable backend choices. Sources:
[`DjiProvider.cs`](../src/HaloBattery.Core/Providers/Vendors/DjiProvider.cs) and
[`DjiNativeUsb.cs`](../src/HaloBattery.Core/Providers/Vendors/DjiNativeUsb.cs).

## Bluetooth

### AirPods (experimental)

**Connection:** Bluetooth LE advertisement - listen only; shown only while AirPods of the same
model are connected to this PC.
**Off until turned on:** Settings > Advanced > Compatibility > AirPods (experimental).

AirPods give Windows no battery at all (no HID collection, no Bluetooth battery property), so
the Windows Bluetooth reader never sees a level for them. They do broadcast Apple's
"proximity pairing" advertisement - the packet an iPhone reads to show its battery card -
while the case is open or an earbud is out of it. Halo Battery runs Windows' own
`BluetoothLEAdvertisementWatcher` in passive mode inside the app, through the native WinRT ABI
([`BleAdvertisementWatcher.cs`](../src/HaloBattery.Core/Transport/BleAdvertisementWatcher.cs)):
no scan request is sent and nothing is connected to. Of Apple's manufacturer data (company
`0x004C`, the two company-id bytes already removed by Windows) it reads the message of type
`0x07` and length `0x19`
([`AirPodsAdvertisement.cs`](../src/HaloBattery.Core/Providers/Vendors/Earbuds/AirPodsAdvertisement.cs)):

| Byte | Meaning |
|---|---|
| 2 | `0x01` (paired mode; anything else is ignored) |
| 3-4 | model id, little endian: `0x2002` AirPods, `0x200F` AirPods 2, `0x2013` AirPods 3, `0x2019` / `0x201B` AirPods 4, `0x200E` AirPods Pro, `0x2014` / `0x2024` AirPods Pro 2, `0x2027` AirPods Pro 3 |
| 5 | status: bit 5 set = the left earbud is the one broadcasting ("primary"); bits 1 / 3 = primary / other earbud in an ear; bit 2 = both in the case; bit 6 = the broadcasting earbud is in the case |
| 6 | earbuds: low nibble = primary, high nibble = the other one |
| 7 | low nibble = case; bit 4 / bit 5 = primary / other earbud charging; bit 6 = case charging |

A level nibble of 0-10 is 0-100 %; `0xF` means not known (the case while both earbuds are in
ears) and `0xB`-`0xE` are treated the same way. Single-battery models (AirPods Max, Beats
headphones) and unknown model ids are not read.

Sources, for the layout only: furiousMAC/continuity `messages/proximity_pairing.md`, after
Celosia and Cunche, "Discontinued Privacy: Personal Data Leaks in Apple Bluetooth-Low-Energy
Continuity Protocols" (PoPETs 2020); bhemsen/PodBridge `docs/research/continuity-parser.md`,
which compares AirPodsDesktop, CAPod and librepods field by field and is where the status-bit-5
swap and the `0xF` rule come from. No code was taken from them. The layout was checked against
a live AirPods 3 advertisement (`07 19 01 13 20 2b 98 8f ...`: left 80 %, right 90 %, both in
ears); the app reading itself has not yet been compared with an owner's phone.

Shown: one entry with the weaker earbud (the one that runs out first) and one for the case
while its level is known, both as "about NN %" since the steps are 10 %. With the earbuds back
in the closed case the advertisements stop; the last reading stays greyed after 60 seconds and
is dropped after 30 minutes. Advertisements are public, so another pair of the same model
nearby looks exactly like yours: anything weaker than -70 dBm is ignored, of several pairs of
one model the strongest is used (within a 20-second window), and a case level is only ever
shown beside the pair that reported it. For the same reason Diagnostics list what was decoded
and how strong it was, never the sender's Bluetooth address or its raw advertisement: the
winning pair may be a bystander's.

**Only while your own AirPods are connected.** An advertisement is kept only while the
Windows Bluetooth reader's last list of devices connected to this PC (at most 240 seconds old)
holds AirPods of the same model. The model comes from the Device ID record the AirPods gave
Windows when they paired: Windows puts it into the instance id of their Bluetooth Classic
profile nodes, `BTHENUM\{0000110B-0000-1000-8000-00805F9B34FB}_VID&0001004C_PID&2014\7&...`
(source `0001` = a Bluetooth SIG company id, vendor `004C` = Apple, product `2014` = AirPods Pro
2), and that product id is the advertisement's model id (bytes 3-4). A node with
`_LOCALMFG&` or Apple's USB vendor id (`_VID&000205AC_`) gives no product. With no AirPods
connected here, AirPods of another model connected, or no recent list (the Bluetooth device
type turned off, or not read yet), every advertisement is ignored and counted in Diagnostics
("AirPods 3 heard, but no AirPods 3 connected to this PC"), so a stranger's AirPods never make
an entry. When your AirPods disconnect, nothing new is let in and the last reading follows the
usual hold (greyed after 60 seconds, dropped after 30 minutes). After sleep or turning the
reader off, the list read before is not used again until the Bluetooth reader publishes a newer
one, also for an advertisement that was being handled at that moment. What remains: the check
is per model, not per pair. An advertisement carries nothing that ties it to the pair connected
here, so Halo cannot tell two pairs of the same model apart, and while your AirPods are
connected another pair of the same model nearby that is stronger can still win. The rule and the instance-id fact come from qu1ncky/BatteryTray
`src/providers/bluetooth/windows.rs` and `src/providers/bluetooth/advertisements.rs` @0d0cb99
(MIT), which listens only while paired earbuds of that model are connected; their AirPods path
is marked "Supported", not hardware-tested, and nobody has checked the instance-id format on
hardware for Halo either. The reader stays experimental and off by default.

Beats earbuds are still not read: BatteryTray lists seven Beats earbud models (Powerbeats Pro,
Studio Buds, Fit Pro and others) with the same layout, while our parser was written on the note
that Beats use the nibbles differently. Neither app has tested a Beats model on hardware, so
they stay out until someone with Beats earbuds can compare.

**Listening.** Both earbud readers share one passive watcher
([`BleAdvertisementHub.cs`](../src/HaloBattery.Core/Transport/BleAdvertisementHub.cs)). It runs
only while at least one of them is turned on: with both off (the default) no watcher is
created and no scan runs. A reader listens for exactly as long as the polling coordinator
holds its watch lease, so turning the type off cancels the lease, which unsubscribes at once
and forgets everything heard; turned on again, a new watcher starts only after the old one has
ended. Going to sleep does the same: the reader forgets what it heard and the coordinator
drops the entries it already showed, so after resume the earbuds and case appear only once a
new advertisement arrives, also when the last reading came from a finished one-shot poll. The Received handler Windows calls is a small reference-counted native COM object;
a call still on its way when a watcher stops finds the handler detached and delivers nothing.
If Windows aborts the watcher (Bluetooth turned off), the reader reports a failure and the
coordinator retries it with its usual back-off (5 s, 10 s, then every minute).

### Google Fast Pair earbuds (experimental)

**Connection:** Bluetooth LE advertisement - listen only, no pairing to the PC needed.
**Off until turned on:** Settings > Advanced > Compatibility > Fast Pair earbuds (experimental).

Earbuds that support Google Fast Pair (Pixel Buds and many Android earbuds) advertise the
Fast Pair service, 16-bit UUID `0xFE2C`. Outside pairing mode its service data is "Fast Pair
Account Data", to which earbuds can add a battery notification - typically while the case is
open. The same in-app watcher as for AirPods hands over that service data, UUID removed
([`FastPairAdvertisement.cs`](../src/HaloBattery.Core/Providers/Vendors/Earbuds/FastPairAdvertisement.cs)):

| Byte | Meaning |
|---|---|
| 0 | version and flags, `0x00` (another version is ignored) |
| then | fields `0bLLLLTTTT` + L bytes: type 0 / 2 account key filter, 1 salt, 3 / 4 battery values (show / hide UI), 7 / 8 model id and capabilities |
| battery values | left earbud, right earbud, case; each `0bSVVVVVVV`: S = charging, V = 0-100 %, `0x7F` = unknown |

A bare three-byte service data is the pairing-mode model id and has no battery; one battery
value is shown as a single headphone ("Fast Pair headphones"). Source: Google's Fast Pair
specification (developers.google.com/nearby/fast-pair/specifications, "Advertising: When not
discoverable" and "Battery Notification", CC BY 4.0). A live advertisement heard on the test PC
(`00 40 00 08 69 80 21 ce 7a 33 ff 55 5a`: left unknown, right 85 %, case 90 %) decodes as
the specification describes; the reader has not been compared with an owner's phone.

The advertisement does not say whose earbuds they are or which model: the account key filter
can only be matched with the account key the phone holds, and the model id is sent only in
pairing mode. The entries are therefore called "Fast Pair earbuds" and "Fast Pair earbuds
case", and other Fast Pair earbuds nearby can show instead of yours; as with AirPods, signals
weaker than -70 dBm are ignored and the strongest wins. Levels are whole percent.

### HUAWEI FreeBuds (experimental)

**Connection:** Bluetooth Classic, RFCOMM channel 1 to earbuds that are connected to this PC.
**Off until turned on:** Settings > Advanced > Compatibility > HUAWEI FreeBuds (experimental).

Windows shows one battery level for HUAWEI FreeBuds. The earbuds also answer Huawei's own
control protocol on a Bluetooth Classic RFCOMM channel, which reports each earbud and the
charging case. Halo Battery opens that channel with Winsock (`AF_BTH`, `BTHPROTO_RFCOMM`,
channel 1; [`RfcommTransport.cs`](../src/HaloBattery.Core/Transport/RfcommTransport.cs)) and
reads the battery
([`HuaweiBudsProtocol.cs`](../src/HaloBattery.Core/Providers/Vendors/Earbuds/HuaweiBudsProtocol.cs),
[`HuaweiBudsProvider.cs`](../src/HaloBattery.Core/Providers/Vendors/Earbuds/HuaweiBudsProvider.cs)).

Frame, big endian, CRC-16/XMODEM (polynomial `0x1021`, start 0) over everything before the CRC:

```
5A <len:2> 00 <command:2> <type:1 length:1 value>... <crc:2>      len = 1 + 2 + length of the parameters
```

The only request ever sent is GET_BATTERY, command `0x0108`, asking for parameters 1, 2 and 3
with empty values: `5A 00 09 00 01 08 01 00 02 00 03 00 FB B9`. The reply (command `0x0108`), or
the battery notification `0x0127` that some firmware sends, carries:

| Parameter | Meaning |
|---|---|
| 1 | overall level, 0-100 |
| 2 | left, right, case, 0-100 each |
| 3 | charging flags in the same order (left, right, case) |

A level above 100, or a missing one, is unknown. Captured reply of a FreeBuds Pro 5:
`5A 00 1B 00 01 08 01 01 53 02 03 53 53 45 03 03 01 01 01 04 02 0A 14 05 02 01 01 06 01 0A 9F 73`
= overall 83 %, left 83 %, right 83 %, case 69 %, all three charging (parameters 4-6 are not
used). Garbage before a frame, split reads and frames with a wrong CRC are skipped.

Shown: one entry with the name Windows gives the earbuds, at the level of the earbud that runs
out first (an earbud reported as 0 % next to a live one is taken as absent; with no earbud
levels the overall level), charging when either earbud charges; and `<name> case` while
the case reports a level above 0. Charging is only known when all three flags are sent. While
these entries are shown, Windows' own single-level entry for the same Bluetooth address is
hidden (matched by address, not by name), also while the reading is greyed.

**Which devices are contacted.** Only devices that the Bluetooth reader's last snapshot (at
most 4 minutes old) shows as connected to this PC, whose Windows Bluetooth name contains
"FreeBuds" or "HUAWEI" (any case), and that Windows knows over Bluetooth Classic. A name with
"HUAWEI" but not "FreeBuds" must also belong to an audio device, so a Huawei phone, watch or
laptop is never contacted. The Python test build matched only "FreeBuds Pro 5", but Windows
can name the earbuds just "FreeBuds" (issue #663), so it never tried. With the Bluetooth reader
turned off, nothing is contacted.

**How often.** One session per device at most every 5 minutes and one session at a time:
connect (6 s timeout), send the request, wait up to 3 s for the reply, close at once. In
practice only one app at a time can hold this channel, so the Huawei app may briefly lose the
earbuds during a read. Between sessions the last reading is shown; it is greyed after 6 minutes
and dropped after 30 minutes. It is forgotten when the earbuds disconnect (if a newer list of
connected devices without them arrives while a reply is awaited, that reply is dropped too),
when the type is turned off and before sleep (the entries already shown go too, so none from before sleep is
shown after it); after that the reader waits for a new snapshot of connected devices, and the
5-minute spacing still applies.

**When it does not work.** Earbuds that refuse the connection, do not answer within the
timeouts or send no valid battery frame get no entry from this reader; Windows' own entry
stays. Diagnostics say which device (name and only the last two bytes of its address), the
channel, what happened (for example `WSAECONNREFUSED 10061`) and the hex of what was received.

**Confirmed on hardware** with a FreeBuds Pro 5 that Windows names just "FreeBuds"
([#663](https://github.com/HeyOkay/HaloBattery/issues/663#issuecomment-7681134587)): the
earbud and case entries appeared and matched Huawei's AI Life app, and the app kept working
while the reader was on. The earbuds report their own levels only while they are out of the
case or the case is open, as in Huawei's app. Charging was not seen: with the case on its
cable the case level rose (87 % to 88 %), but the flags stayed `00 00 00`
(`left 100%, right 100%, case 88%, overall 100%, charging flags 000000`), and the owner saw no
charging indicator in Huawei's app either. So charging shows only when the earbuds send a
non-zero flag, as in the capture above.

Sources: hrbtnog/freebuds-client (MIT) `docs/PROTOCOL.md` and `src/freebuds/core/protocol.py`,
validated there on a FreeBuds Pro 5 on channel 1, including the battery capture above;
cross-checked with melianmiko/OpenFreebuds (GPL-3.0, protocol reference only; no code taken).
**Unverified:** only the FreeBuds Pro 5 capture is known. Other FreeBuds models may use another
channel or not answer, and the flag order is the source's reading of its captures. This C#
reader has not yet been tried on hardware.

### Bluetooth devices, tested on the 1MORE SonoFlow headset

**Connection:** Bluetooth (on by default, can be turned off in the menu)

The level Windows itself knows (`DEVPKEY_Bluetooth_Battery`). Only devices connected right now are shown: the link state comes from WinRT (`BluetoothDevice.ConnectionStatus`, the same source as Windows Settings). A device that is also read over HID keeps one icon: the HID reading wins and the Bluetooth copy is dropped

For connected devices with a fresh battery reading, Halo Battery can also use the
charging state published by Windows. The value 1 means charging and 0 means
not charging; 2 (unknown), any other value, or conflicting values on the device's
nodes are treated as an unknown charging state. No device has yet been seen
publishing this property on hardware. The battery percentage alone cannot establish whether a charger
is attached. [Microsoft property reference](https://learn.microsoft.com/en-us/windows/win32/properties/props-system-devices-chargingstate)

An IO Graphite 2 Pro Wireless owner reported a battery level over Bluetooth.
Charging-state reporting on this headset is unconfirmed. The 2.4 GHz receiver
and the USB audio connection did not return a battery level in the upstream tests.
[Bluetooth report](https://github.com/HeyOkay/HaloBattery/issues/490) and [USB and receiver tests](https://github.com/HeyOkay/HaloBattery/issues/537).

**Phones listed twice.** Windows can list one phone (seen with an iPhone 15 Pro in [#774](https://github.com/HeyOkay/HaloBattery/issues/774)) as two devices: its classic hands-free link (`BTHENUM`), whose level only moves in the five HFP battery steps and so sits at 80 or 100 %, and its Bluetooth LE link (`BTHLE`), which follows the real level. When a connected LE-only phone and a classic-only phone have the same name **and** Windows puts nodes of both under the same device container (`DEVPKEY_Device_ContainerId`, `{8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C} 2`), only the LE copy is shown and the hands-free copy is noted in the diagnostics. The name alone is not enough: two different phones, both called "iPhone", one connected over classic Bluetooth and one over LE, look the same by name, so without a shared container both are shown and the diagnostics say so, with both containers. The empty container and the local-computer container (`{00000000-0000-0000-FFFF-FFFFFFFFFFFF}`, used for the PC's own radio and its services) never count as a link. Phones on one transport, differently named phones and other kinds of device are unchanged. The [#774](https://github.com/HeyOkay/HaloBattery/issues/774#issuecomment-7701038740) reporter confirmed one iPhone icon following the real level with an earlier build that matched by name alone; whether Windows links that iPhone's two copies through one container is not yet confirmed on hardware.

## Others

### Alienware Pro Wireless Gaming Keyboard

**Connection:** 2.4 GHz receiver (413C:211D, "Alienware Pro KB Gaming Receiver"), vendor collection `ff00:0001` on interface 1.

Alienware Command Center v6.14.54.0 was captured with USBPcap for #287. It sends a 64-byte **feature** report (`SET_REPORT`, **wValue 0x0300 = report id 0**) starting `0e a1 00 ...`, and the receiver answers with an input report `0e a1 <level> <state> ...` - `0x25` = 37 %, exactly what Command Center displayed in both captures. The same stream carries unsolicited state reports (`0e 05`, `0e 17`, `0e 83`, `0e 88`, `0e 89`, `0e 97`), so a reader must filter on the `a1` command rather than take the next report.

The report id is the detail that matters: hidapi treats the first byte of the buffer as the report id, so the frame must be handed over as `00 | 0e a1 ...` (65 bytes). The first build passed `0e` as the report id, the receiver ignored the writes and every poll ended in "no link (off or asleep)" - the test build's report in #287. The reply may come back with the same `0x00` in front or without it, so the mark is looked for at either position.

Byte 3 is the charger state: `0x00` on battery and `0x04` with the cable in, the only two values in the captures (the charging one is `process3`). It is reported as charging while `0x04` and as not charging otherwise; a state never seen is written to the diagnostics rather than interpreted.

**Confirmed on hardware by @notisv** on the second test build: the icon showed the level continuously (`reply: 0e a1 5c 00` = 92 %), agreed with Bluetooth, Windows and Command Center at the same time, and the charging state followed the cable in and out. They kept it running for over an hour before reporting.

### Razer BlackShark V3, BlackShark V3 Pro

**Connection:** 2.4 GHz receiver (`1532:057A` for the V3, `1532:0577` for the V3 Pro, `1532:0A55` for the V3 Pro Xbox) or USB cable (`1532:0A4E`, V3 Pro Xbox only)

All of them publish the same four collections on interface 5 - `000c:0001`, `ff13:0001`,
`000b:0005` and `ff14:0001` - and are read with the same frames on `ff14:0001`:
64-byte output reports, report id `0x02`, transaction byte `0x60`, class `0x21` for the
battery and `0x2a` for the charging state, with an XOR checksum in byte 62. The format
comes from OpenRazer PR #2794 and the Synapse capture in
[#292](https://github.com/HeyOkay/HaloBattery/issues/292). Three wake frames go out
once per connection, then the charging and battery queries; the collection stays open
so the headset's pushes arrive, and a query only goes out at connect, after a link-up
push, or after minutes of silence, because this dongle resets its radio link when it is
polled continuously. The V3 Pro identity was added from the identical collection shape
in [#519](https://github.com/HeyOkay/HaloBattery/issues/519). The reporter confirmed
that the test build made the headset appear in the tray and display its charging
animation on their hardware. The V3 Pro Xbox switches from its receiver to its USB mode (`1532:0A4E`) when plugged into a PC; both answer the same frames. The id pair comes from krisgfx9/Wireless-Device-Battery-Monitor `src/drivers/razer_headset.cpp` at `1f964ae` (lines 3, 88, 92 and 598), which reads both with this exchange, and A1mAssist/OpenSynapse `docs/SUPPORTED_DEVICES.md` at `c699f7d` (line 360). The two ids share one icon when they report the same serial, and the cable is read first. On the tested unit both report `0000000000000000`. It is not the BlackShark V3 X Xbox, which has an `ff82` collection and its own protocol.

### Razer BlackShark V3 X HyperSpeed

**Connection:** 2.4 GHz receiver (`1532:057D`, product `BlackShark V3 X`) or USB cable (`1532:057C`, product `BlackShark V3 X USB`)

This model is **not** the BlackShark V3's `0x02`/`ff14` family and not the 2023
"PA" frames. Its protocol was reverse-engineered byte-for-byte from Synapse
captures by everyoneexe/blackshark-linux (`PROTOCOL.md`,
`blackshark-rs/src/protocol.rs`, MIT) for the Xbox edition (`1532:0A5B`). Frames
are 64-byte feature reports with report id `0x07`; the battery is a read-only
GET, class `0x07`, command `0x80`, with the level in byte 10 and a CRC of XOR
bytes 3..60 in byte 62. The PC receiver (`057D`) and the cable (`057C`) publish
the same collections on interface 0 (`000c`, `000b`, `ff90`, `ff82`). In the
#280 diagnostics `ff90:0001` refused the feature write and only `ff82:0001`
answered, on both ids, so only interface 0 `ff82:0001` is written; the cable is
tried first and the two identities share one icon. The general Razer reader
skips both ids.

The Xbox edition itself (`1532:0A5B`, product `BlackShark V3 X Xbox`) is read with
the same frames: it publishes the same four collections on interface 0, and the
reference protocol above was captured on it. Read on one unit: `ff82:0001` answered both
the battery and the charging query, and the general Razer reader skips this id too. It is
a separate headset from the PC edition: its own key (`blackshark_v3x:0a5b`), cached level
and icon.

**Charging, confirmed on that unit** while the headset stayed on the 2.4 GHz link, with
its USB-C cable on a mains adapter: level 61%, charging reply `07 84 00 01`; after
unplugging, `07 84 00 00` ("on battery") at the same level.

Plugged into a PC instead, the headset switches to its USB mode: it enumerates as
`1532:0A54` ("BlackShark V3 X Xbox USB") with interface 0 collections `000c`, `000b` and
`ff90` only, there is no `ff82:0001` (the collection the queries use), and the `0A5B`
receiver stops answering because the wireless link is off. In that mode nothing is read;
while the receiver stays plugged in, the headset shows its last known level as asleep
(with only `0A54` present there is no icon). The general Razer reader skips `0A54`
too, so nothing is sent to it.

**Confirmed on hardware** in [#280](https://github.com/HeyOkay/HaloBattery/issues/280)
with test build 2: the reporter saw a live level (49%). The charging state is
class `0x07`, command `0x04` read as `0x84`; its reply carries the charge flag at
byte 10 (0 on battery, 1 charging). Test build 5 fixed the flag offset and the
reporter confirmed the charging ring follows the cable and the level returns to
the wireless reading after unplugging. The query is implemented from
[openrazer PR #2899](https://github.com/openrazer/openrazer/pull/2899), which
tested both the receiver and the cable on hardware. Test build 4 added the cable
identity `057C`.

### Razer Hammerhead V3 X HyperSpeed

The 2.4 GHz charging-case receiver uses USB ID `1532:0A64`.

Synapse 4's protocol log captured on hardware on 2026-11-25 and the official
middleware identify two read requests on interface 0, collection `ff82:0001`
(Col04). [Razer Synapse middleware](https://apps.razer.com/synapse/products/2660/mw/main.68a2d0ed664661d98c57.js)

Both use a 64-byte feature report with id `0x02`. Class `0x18`, command `0x9A`
with argument `0x01` reports the connected earbuds in byte 10 (bits 0 and 1
for left and right). When at least one earbud is connected, class `0x07`,
command `0x80` with zero arguments returns the left and right percentages in
bytes 9 and 10. Byte 62 is the XOR of bytes 3 through 61. The reader checks
the reply status, transaction, argument count, and checksum before using it.
If three reads yield no matching reply and include a checksum-valid success
reply for a different transaction or command, the reader resends the identical
captured query, up to three sends and nine reads per query. This follows the
existing Razer provider's contention handling; contention has not been confirmed
on Hammerhead hardware. Busy, missing or malformed replies alone do not trigger
a resend, and a short write stops the query immediately.

The tray shows the lowest valid level among the connected earbuds. `0xFF`
means a level is unavailable. Like Synapse, the app treats connected earbuds
as running on battery, so low-battery alerts apply. The charging-case battery
is unavailable.
Confirmed on Windows with the `1532:0A64` receiver and both earbuds connected.

**Battery fixture provenance:** `LEVEL_REPLY` in `tests/test_hammerhead_v3x.py`
is the 65-byte `get` response in Synapse 4's `--logProtocol` `protocol.log` at
`2026-11-25 14:55:59.450`. Its left/right payload is `5e 5e` (94% each).
The 93% hardware reading in PR #579 came from a later, separate
`RazerProvider.poll()` run after closing Synapse; it is not this captured frame.

**Charging-case follow-up (2026-11-26):** the owner placed the earbuds back
in the charging case and manually refreshed Halo Battery. The device then
disappeared from the tray. The previous icon can remain visible between polls.
No docked HID exchange was captured in this check, so the observation does not
distinguish a changed link bit from missing replies. The existing Synapse-based
on-battery interpretation for connected readings is retained; no charging flag
or charging-case battery reading is inferred from this observation.

### Razer Barracuda X (2021)

Unplugging the charging cable removed `1532:0535` while `1532:0536` continued
playing wireless audio. On interface 3 the FFC0:0001 collection sent
`64 03` on power-off and `64 01` on reconnect. Require this collection
and exactly one FF00:0001 collection on that interface. Only the latter
receives the existing BlackShark 2020 Avnera feature request (report FF).

Source: [Battery Hub #326](https://github.com/battery-hub/battery-hub/issues/326),
Battery Hub 2.1.2 `src/main/hid/drivers/table.js` (0536 entry and LI_ION)
and `exchange.js` (fromVoltage), verified against local Windows HID replies.
The reply prefix was `ff 0f 05 fe 12 04 1f 08 05 03 05 01 0e 40 32`.
Byte 14 stayed at 50 while bytes 12-13 fell from 3648 to 3608 mV.
Interpolate the voltage curve and mark the result approximate (27% to 21%).
Zero voltage means offline. Full (06) shows 100%. While charging (09) the
cell voltage reads higher on the charger, so Halo shows charging with no
level, like the BlackShark V2 Pro (2020) reader. Both states have only been
tested with simulated frames.

### Razer Barracuda X (2022) (2.4 GHz)

**Connection:** 2.4 GHz dongle (1532:0552, "Razer Barracuda X 2.4", Macronix bridge)

This dongle does not answer the Razer mouse request, and the headset ("PA") frames are refused
with `WriteFile: 0x00000001 Incorrect function` - the dongle bridges USB HID to an **Airoha**
chip and speaks Airoha's RACE protocol instead, framed for the Macronix bridge:

    app mode   > 01 40                    < 01 40 01 01
    request    > 01 80 <len> 50 41 <group> <seq> <body...>
    reply      < 01 80 <len> 50 49 ....... payload: [group, 0x80|seq, status, data...]

    remote mode  group 0x0E, body 02 E1 01   (the dongle forwards to the headset only then;
                                              in local mode it answers GET_BATTERY itself
                                              with a meaningless value)
    GET_BATTERY  group 0x06, body 01 00 31   -> payload[3..4] = millivolts (LE)
    local mode   group 0x0E, body 02 E1 00   (always, on the way out)

The headset reports **voltage only** over 2.4 GHz - no percentage, no charging flag (its
Bluetooth side has a standard battery level). The percentage is interpolated on a Li-ion
curve (3300 mV = 0 %, 4150 mV = 100 %), and charging is inferred the way
[mehdibouchami/razer-barracuda-x-battery](https://github.com/mehdibouchami/razer-barracuda-x-battery)
does it: several samples ~350 ms apart, charging when their spread is at least 12 mV or the
lowest is at or above 4180 mV. The read takes about 2.5 s because of those samples.

**Confirmed on hardware** in the test-build run: `3822 mV -> 38 %` on a Barracuda X (2022), the seven samples within 9 mV and reported as not charging. The charging inference itself still needs a run with the cable in.

**Earlier receivers (`1532:054E` and `1532:0550`, YS-Tech bridge).** These are read by a
separate reader in the same Settings family; the Macronix reader above never opens them, and
the Razer reader leaves them alone. Only the vendor collection `FF00:0001` is opened (never the
`000C` consumer collection on the same interface), with 64-byte input and output reports when
Windows reports their lengths. The same Airoha commands travel in a different wrapper:

    output report  02 80 <len> <crc lo> <crc hi> 50 41 <group> <seq> <body...>   (64 bytes)
                   crc = CRC-16/XMODEM (poly 0x1021, init 0) over the whole report, crc bytes zero
    status         GetInputReport(02) -> 02 'O' (taken) or 02 'F' (busy: up to 5 tries, 50 ms
                   apart); anything else is a refusal and ends the round
    input reports  02 <len> <stream...>; frames 50 49 <group> .. <len lo> <len hi> <payload>
                   (10-byte header), possibly split across reports; other frames are skipped
    remote on      group 0x0E, body 02 E1 01; ack [10] = 0E, [11] = 0x80|seq, [12] = 00 (800 ms)
    GET level      group 0x08, body 03 21 00 00; reply [2] = 08, [10] = 21, [11] = 01, level 0-100
                   at [13] when [12] >= 1 (1 s)
    GET cable      the same with 2A, only after a valid level: 01 = cable in (shown as charging)
    remote off     group 0x0E, body 02 E1 00

Remote mode is switched off again whenever the request to switch it on was taken, acknowledged
or not, and on every failure path. A headset that is off, out of range or in Bluetooth mode does
not answer. BatteryHub links a receiver left forwarding to the headset, and queries on every
refresh and around USB arrivals, to reports of the headset going mute until it was power-cycled
and the receiver replugged, so these receivers are asked at most once a minute: a receiver that
appears while the app runs is left alone for 15 seconds, and failed rounds back off 2, 4, 8, 16,
then 30 minutes. Between rounds the last reading is shown; while backing off it is shown asleep
for at most 300 seconds after it was read, then not at all.

Source: BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) `src/drivers/razer_headset.cpp`
(Barracuda X (2022), YS-Tech receiver) and `src/drivers/razer_barracuda_gate.h` at `1f964ae1`,
ported clean-room as a protocol reference only; BatteryHub took the protocol from
[mehdibouchami/razer-barracuda-x-battery](https://github.com/mehdibouchami/razer-barracuda-x-battery)
and [nightdevx/barracuda-x-battery](https://github.com/nightdevx/barracuda-x-battery) (checked on a
`0550` receiver), and says `054E` uses the same collection and protocol, verified on real
hardware. Its README lists the Barracuda X (2022) on receivers `1532:054E` and `1532:0550` under
"Tested on real hardware" with "battery level read, charging transitions untested". The reply frames in Halo's
tests are built from that description, not captured. **Confirmed on hardware** on a `054E` receiver by the
[#760](https://github.com/HeyOkay/HaloBattery/issues/760#issuecomment-7710179528) reporter: the level is
right, and the audio didn't cut out over long use with the once-a-minute reads. Charging is **not** shown:
with the cable in, that headset answered the cable question with `00` (`level 84%, cable 0`), so it was
shown as not charging. The `0550` receiver is untested in Halo. BatteryHub applies the same once-a-minute gate to the Macronix
`0552` receiver too; Halo's `0552` reader is verified on hardware without it and is unchanged.

### ATTACKSHARK X66

**Connection:** 2.4 GHz receiver (`0C45:FEFE`, product `X66 2.4G`), interface 3, usage `FF60:0061`

The receiver uses the Sonix 33-byte dongle reports documented and tested on an AJAZZ AK980 V2 by YellowHearth1/ajazz-ak980-v2-linux (`docs/PROTOCOL.md`, `crates/ak980-core/src/device.rs`): a 33-byte output report with report id 0 and the command `20 01`, zero-padded, with the byte sum in the last byte. The reply repeats `20 01 00` and carries the level in byte 3. The first request after the radio sleeps may only wake the link; the query is still sent once per poll and never re-sent after silence or a refused write, so the next poll reads the woken link. There is no charging flag in this reply, so `charging_known=False`.

The receiver is shared by several OEM keyboards; this provider claims it only when the product string contains `X66`. **Confirmed on hardware** by @VipexArtz in #446: the receiver read 41% (the software showed about 40%) and the Bluetooth reading was 47%; the level rose while charging, as it also does in the vendor software. The reply has no charging flag, so charging stays unknown by design.

### AJAZZ AK980 PRO

**Connection:** 2.4 GHz receiver (`0C45:FEFE`, product `AJAZZ AK980 PRO 2.4G`), interface 3, usage `FF60:0061`

The reporter's receiver in #723 has the same five interfaces as the AK980 V2 dongle documented by YellowHearth1/ajazz-ak980-v2-linux (`docs/PROTOCOL.md`): the 33-byte Sonix battery collection `FF60:0061` on interface 3 and an unused `FF59:0061` on interface 4. So it is asked with the ATTACKSHARK X66 exchange above (`20 01`, level in byte 3), only on interface 3, and only when the product string contains `AK980`. It gets its own icon (`ajazz:ak980`), named from the receiver's product string without its `2.4G` suffix. The reply has no charging flag. If the keyboard answers in another layout, the first eight bytes of that reply are written to the diagnostics and nothing is shown. The AK980 V2 (or a second AK980 PRO) would share the `ajazz:ak980` icon, so the last level is kept together with the product string and the HID path of the receiver collection that sent it: while the keyboard is silent, that level is shown greyed (for up to 300 s) only if that same path with the same product string is present. A silent V2, or a silent second PRO, plugged in after the first PRO therefore shows no level, while the same PRO receiver unplugged and plugged back into the same USB port (Windows keeps its path there) still shows its last level greyed. With both receivers present, the icon takes the name of the receiver whose level it shows. **Confirmed on hardware** in [#723](https://github.com/HeyOkay/HaloBattery/issues/723#issuecomment-7681249887): with the keyboard in 2.4 GHz mode the AJAZZ AK980 PRO icon showed 54 %, the same as the AJAZZ software and the keyboard itself.

### URX Core75 (2.4 GHz)

**Connection:** 2.4 GHz dongle (36B0:3002, "URX Core75 Wireless")

The dongle exposes the keyboard's **VIA raw HID** channel: usage page `0xFF60`, usage `0x61`,
interface 1, 32-byte packets, report id 0, custom channel 0. URX HUB (its public web driver)
reads the battery as VIA custom value **7**:

    request  00 | 08 00 07 00 ...        report id 0, VIA custom get (0x08), channel 0, value 7
    reply    08 00 07 4c 00 ...           echoed header, then the level: 0x4c = 76 %

The report-id byte is required: without it the keyboard answers `ff 07 ...`. VIA's
protocol-version read (`01`) answers `01 00 0d`, i.e. version 13, which is what URX HUB
expects for this model.

**Confirmed on hardware by @TheLastGamer18** (#245): the app detected the keyboard and the
percentage matched URX HUB. The charging state is **not exposed**: a second probe run with
the charging cable in returned byte-identical replies (`08 00 07 4c ...`), so the app shows
the level only rather than inventing a charger state.

The provider also requires `URX`/`Core75` in the product string. The EVO75 shares `36B0:3002` and the same `FF60:0061` collection but is not a URX Core75 and does not answer this custom value, so it is no longer claimed. **Confirmed in #448**: the false URX icon disappeared and the EVO75 is left alone.

### Red Square Alumix TKL (RSQ-20055)

**Connection:** 2.4 GHz receiver (342D:E411, product string `RSQ_20055_2.4G`)

The receiver exposes the keyboard's config channel as usage page `0xFF60`, usage `0x61`.
Red Square's web configurator (`conf.red-square.org`) sends a 32-byte tunnel frame on
output report **7**:

    request  07 | 05 01 01 0A 07 8B 00 ...        report id 7, settings read (0x8B)
    reply    07 | 05 A1 01 0A 07 8B <sleep> <debounce> <battery> <module> ...

The level is the ninth byte after the report id (offset 8). The same read is what the
configurator calls `getDeviceSleepTime`; its model table does not draw a battery icon for
this family, but the response still carries the byte. Only this product string is queried:
`342D:E411` is shared by several Red Square models, and the receiver's DFU collection is
never opened.

The configurator's wireless-module driver has **no charging query and no charging event**
for this family, so the app reports the level and marks charging unknown. Confirmed on the
reporter's hardware by @fogius (#460): the tray level appeared. Whether the keyboard exposes
a charger state at all is being checked with the reporter.

Source: Red Square's public web configurator (`conf.red-square.org`, model table and
`GskyWirelessModuleSeries` driver). Not open source; the protocol notes above are the
independently written implementation.

### Logitech (more HID++ 2.0 devices and G-series headsets)

**Connection:** Lightspeed, Unifying or Bolt receiver

The provider reads HID++ 2.0 generically from the receiver's `ff00` vendor collections (slots 1-6), so most other HID++ 2.0 mice and keyboards on a Lightspeed, Unifying or Bolt receiver should answer the same `0x1004` unified battery request. The G-series headsets - G533, G535, G633, G635, G733, G933, G935, G PRO, G PRO X - are in the headset pid table and use feature `0x1F20` (the G535 is the exception: it has no feature table and answers its 1.0 charge register, see below). Only the models listed in the support table above are confirmed so far.

Feature `0x1000` (battery status) answers `[level][next level][status]`. A level of 0 means the device gave none: with status `03` ("charge complete") it is shown as 100 % and charging, as Solaar also treats status `03` as full when the level is missing; with status `01`, `02` or `04` (charging) it is shown as charging with the level the device last had on battery, or with no level, but only when no other battery feature (`0x1001`, `0x1F20`) or the HID++ 1.0 registers give a reading; with any other status it gives no reading. An MX Ergo on a Unifying receiver answered `00 00 03` on its cable and showed nothing before this ([#878](https://github.com/HeyOkay/HaloBattery/issues/878)). **Confirmed on hardware** by its owner with test build 1 (`5a5c513b`, [comment](https://github.com/HeyOkay/HaloBattery/issues/878#issuecomment-7854513471)): on the cable it showed 100 % and charging, and on battery it answered `5a 32 00` = 90 %, both matching Logi Options+. A charging MX Ergo that isn't full yet (status `01`, `02` or `04` with level 0) hasn't been seen.

The **G535** (0AC4) is long-only: its dongle exposes just the consumer collection `000C:0001`, with no `ff00` pair, so there is no feature table to ask. Its charge register is read with a *long* report instead - `11 FF 05 0D` is answered by `10 FF 05 0D <mV hi> <mV lo> <state>` (state `01` discharging, `03` charging) - and the voltage is mapped through HeadsetControl's G535 curve. It is read *before* the HID++ 2.0 ping, because a 1.0 headset does not answer one and otherwise looks asleep. The register is answered on the `ff43:0202` collection; the consumer collection is silent, so both are tried (#339). **Confirmed on hardware** by @ti-henrq: `register 0d: 4069 mV -> 85%`, icon shown.

The **G325 LIGHTSPEED** (`046D:0B21`) does not speak HID++ at all. It uses Logitech's vendor `0x50`/`0x23` report on `ffa0:0001` (interface 3): a 64-byte output report `50 23 0b 00 03 1a 00 03 00 07 0a ...` gets an ACK (`50 23 03 ...`) and then a battery packet `50 23 0b 00 03 10 00 06 00 07 0a RAW LEVEL STATE`, with the displayed percentage at byte 12 and `0x00`/`0x02` at byte 13 for on-battery/charging. The exchange and the values are from @Platerios in [Sapd/HeadsetControl #581](https://github.com/Sapd/HeadsetControl/issues/581), cross-checked against G HUB; this app reads only that report and keeps the last level greyed when the headset is off. **Confirmed on hardware** in [#232](https://github.com/HeyOkay/HaloBattery/issues/232) with test build 2: the level matched G HUB and the charging ring followed the cable.

Receivers and direct devices, from qu1ncky/BatteryTray src/providers/logitech.rs @0d0cb99 (MIT): every `046D:C5xx` id is treated as a receiver (slots 1-6) whatever its product string says; the earlier 24-id list lay inside that range. Logitech webcams (`046D:0800`-`09FF`) are never opened, because the source reports they lock up when asked. A device connected directly (not a receiver) is asked on index `0xFF`; when that ping answers HID++ error `08` (no such device), it is asked again on index `0x00`, where a directly connected HID++ 1.0 device answers, and read from there (icon key `logitech:<pid>:0`). Headsets and the PRO X3 cable stay on `0xFF`. **Unverified** on hardware.

Devices with no feature table at all (the older HID++ 1.0 generation) are read through the old battery registers instead: a short report `10 <slot> 81 <register>` on the short collection reads register `0x0D` (a percentage with a charging status - `30` discharging, `50` recharging, `90` full) or register `0x07` (a discrete level - 7 full, 5 good, 3 low, 1 critical - beside a charging byte), the same registers and order Solaar uses. This was added for the M710 keyboard of the MK710 wireless desktop ([#159](https://github.com/HeyOkay/HaloBattery/issues/159)), built from Solaar's implementation; **confirmed on hardware** in the reporter's test-build run - the icon shows the keyboard's coarse level. The **MX Revolution** (`046D:C525`, #449) is another HID++ 1.0 device: its paired slot answers the charge register with 75%, and the receiver id is mapped to the model name because the device has no feature table to report one. **Confirmed on hardware by @breezywine**: the test build shows the MX Revolution name and mouse icon.

### Endgame Gear XM2we

Connection: original 2.4 GHz receiver (3367:1961). Windows exposes feature
report 0x08 on ff02:0002 and input report 0x09 on ff01:0000, confirmed from
the owner's receiver descriptors. Open both collections on the same receiver.

Source: [okms/xm2we-linux protocol documentation](https://github.com/okms/xm2we-linux/blob/main/PROTOCOL.md),
Framing and Battery sections, and its `xm2we` query/battery implementation.
Feature report 0x08 sends a 17-byte checksummed status request; input report 0x09
returns the same opcode. Command 0x04 returns percentage and a charging flag;
0x03 returns radio link status. Battery is queried first because charging can
briefly interrupt the radio link. No configuration commands are sent.

The receiver can return a cached battery level while the mouse is offline; such
readings are marked offline unless charging. Percentage is a coarse voltage
estimate. Wired XM2we, OP1we and the newer XM2w family are not enabled by this
provider. Verified on an XM2we receiver on Windows: 90% matched the official
tool, charging became true with USB power connected and false after unplugging.
While charging, link returned 0 but the valid charging flag kept the device online.
Verification used the provider probe; the complete tray application has not yet
been tested with this provider.

OpenMouse-Project/mouse-protocol `src/drivers/endgame/egg-we-hid.ts` and
`docs/endgame-gear-devices.md` @fbb6b751 (AGPL-3.0, facts only) name `3367:1961`
the OP1we receiver (with the OP1we cable `1962`) and list `1960` as an XM2we
receiver; its display name still says XM2we when the product string contains
"xm2". The owner above had an XM2we on `1961`, so Halo keeps that name: the
receiver id may serve both WE mice. That source also accepts the 4K
dongle ids (`1968`, `1970`, `1982`) for the same GetPower read when they lack the
OP1 8K command report; the owner tests in #321 / #324 refused this exchange on
`1970`, so those ids stay held (see the 4K dongle section).

### AJAZZ AJ159 PRO

**Connection:** 8K receiver (`3151:402d`, product `AJAZZ 2.4G 8K`)

The receiver publishes `ffff:0002` on interface 2 and has no interrupt-OUT report on any collection. The AJ-series exchange is used instead: a zero-payload `0xF7` feature poll wakes the 2.4G telemetry, then `GET_FEATURE 0x05` returns the charge (`05 00 00 64 ...`, level at byte 3 on Windows). Only that layout is accepted: the report id `05` first, zero padding at bytes 1-2 and a level of 1-100 at byte 3. Any other first byte, the reference's unnumbered Linux frame and `F7`-prefixed replies are refused, and only report `0x05` is requested. The provider tries the 33-, 65- and 67-byte poll lengths reported by the reference project, reads the answer as a feature report, and never calls `read()` on this collection. The reply carries the level only, so the app deliberately shows no charging ring (`charging_known=False`). Confirmed on hardware in [#289](https://github.com/HeyOkay/HaloBattery/issues/289): the reporter's icon shows a percentage after test build 4. The same receiver id (`3151:5031`, product `2.4G Wireless Mouse`) is enabled as well: an HP Professor 1 dongle answered this exchange in [#615](https://github.com/HeyOkay/HaloBattery/issues/615), where the reporter saw the level in the test build. That reply carries no charging flag either, so the app shows no charging ring for this id.

The report-05 frame has the same layout as the Rongyuan status reply (`05 00 00 46 01 00 01 02`
in #289: keyboard link 1, mouse link 0, device types 2). So the keyboard slot is read from replies
the mouse read already fetched: [2] level, [4] link and [7] type bit, under the slot rules in
[Rongyuan 2.4 GHz receivers](#rongyuan-24-ghz-receivers-keyboard-and-mouse-slots). A keyboard on
`3151:402D` or `3151:5031` gets its own row (`ajazz:<pid>:keyboard`), named after the receiver
collection that was asked (with two receivers of one id, not the first one listed). The mouse read still refuses a
non-zero byte 2, except when that byte is the level of an online keyboard and byte 7 says both device
types are connected (3). Before this change, a keyboard on the same receiver hid the mouse level.
Unverified: no keyboard has been seen on these receivers.

## Release holds and enabled replacements

The AJAZZ targets `3151:402d` (AJ159 PRO) and `3151:5031` (Kysona Uranus /
HP Professor 1) are enabled with their sourced feature-report exchange in
v2.0.0. The earlier AJ179-derived `0x10` request did not establish support and
is not the exchange used for these targets.

The AJ159 owner later [confirmed a percentage in test build 4](https://github.com/HeyOkay/HaloBattery/issues/289#issuecomment-6899703056).
The level reader is now enabled through [PR #427](https://github.com/HeyOkay/HaloBattery/pull/427).
Its sourced feature-report exchange replaces the old
AJ179-style request; the [dock follow-up](https://github.com/HeyOkay/HaloBattery/issues/289#issuecomment-6901993307)
records no charging flag, so a charging state must not be inferred. `3151:5031`
was first enabled through this reader because the same receiver id answered an
HP Professor 1 in [#615](https://github.com/HeyOkay/HaloBattery/issues/615). The
Kysona Uranus owner then [confirmed it](https://github.com/HeyOkay/HaloBattery/issues/251#issuecomment-7797568378)
over several days on the 2.1.0 pre-release: the level rises while charging, reads
about 100 % when full, and Halo's 20 % warning comes at the same time as the
mouse's own low-battery warning. The owner also observed that the percentage did
not drop linearly over time; it was not compared with Kysona's software, so where
that comes from is not known. The captured, confirmed AJ179 V2 MAX exchange is unchanged.

Turtle Beach Stealth 600X Gen 3 (`10f5:2232`, [#239](https://github.com/HeyOkay/HaloBattery/issues/239))
is excluded from the enabled PID allowlist until its exchange is confirmed. The
SInf/GSI and CoAP protocol tests remain; they do not establish that this model accepts
either exchange. Stealth Pro II and Stealth 700 Gen 3 remain enabled. Atlas Air
(`10f5:225e`) also remains enabled: [Vetrices confirmed](https://github.com/HeyOkay/HaloBattery/issues/310#issuecomment-6741190943)
the test build's level matches Swarm II, charging follows the cable, and the level
updates after unplugging. This confirmation applies to Atlas Air, not Stealth 600X.
A second Stealth 600X Gen 3 transmitter, `10f5:223c`
([#935](https://github.com/HeyOkay/HaloBattery/issues/935)), is enabled with the
GSI record ask only; see [Turtle Beach Stealth 600X Gen 3 transmitters](#turtle-beach-stealth-600x-gen-3-transmitters).
The `2232` hold above is unchanged.

Sony INZONE H9 II (`054c:0fa8`, [#294](https://github.com/HeyOkay/HaloBattery/issues/294))
is excluded from the old serial path: compatibility with the H9 initialization
frames has not been confirmed. The distinct bounded HID
[SonyH9IIProvider](../src/HaloBattery.Core/Providers/Vendors/SonyH9IIProvider.cs)
is enabled; see [its hardware evidence and remaining limits](#sony-inzone-h9-ii).
The sourced H9 (`054c:0e53`) serial exchange remains enabled.
Lamzu Tachi (`37b0:000c`, [#262](https://github.com/HeyOkay/HaloBattery/issues/262))
is excluded before opening HID: collection layout alone was the evidence for trying
the Glorious Sinowealth query. The captured Glorious exchange and the other Lamzu
providers are unchanged. Tests and acknowledged diagnostics do not remove the
normal-polling hold for Tachi or the old H9 II serial path.

### Phone Link selected cache

**Source:** the Windows 11 Phone Link Start-menu companion's existing local
cache; no Bluetooth, HID, GATT, network, phone command or app/service activation
is performed. The provider does not require Bluetooth and can reflect status
which Phone Link already obtained over Wi-Fi. This is not a real-time API.

File-format evidence is pinned to
[PaulBayfield/devices.bayfield.dev at 4cd6e3c](https://github.com/PaulBayfield/devices.bayfield.dev/blob/4cd6e3c4fc3b7d61837e60b933318e51b620d253/agent/src/devices/phonelink/__init__.py#L47)
and [Wireless-Device-Battery-Monitor at bbc2030](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/blob/bbc203045b185ce3f0b1fe66597830515822e849/src/drivers/phonelink.cpp#L79).
HaloBattery independently implements these file-format facts; no upstream
provider code is copied. Microsoft documents the companion's
[battery/connectivity display](https://support.microsoft.com/en-us/windows/apps/phonelink/mobile-device-in-start-menu),
not this private file format.

Two exact files under `%LOCALAPPDATA%\Packages\Microsoft.YourPhone_8wekyb3d8bbwe`
are read, with size/structure limits and at most one retry for a concurrent update:

- `LocalState\StartMenu\StartMenuCompanion.json`: root `speak` identifies the
  selected device. The observed 1.26092.119.0 profile accepts the exact English
  suffix ` - Connected to your PC`. Only the header battery row is examined:
  `body[5].columns[4].items[0].tooltip` (Image) and
  `body[5].columns[6].items[0].tooltip` (Container). Both must agree on the
  complete `Battery <0..100>% remaining` phrase, optionally followed by
  `, charging`. Other text, notification sections and media are not used.
- `LocalCache\DeviceMetadataStorage.json`: the selected name must uniquely
  match a linked Android/iOS entry's nested `Metadata.Metadata.DisplayName`.
  `Metadata.Id` is its per-device UUID; the outer `DeviceMetadatas` group key
  is shared and is never used as device identity. Windows/unknown platforms,
  duplicate names with different UUIDs and missing identity are refused.

The key is `phone_link:<canonical UUID>`. Switching selected devices never
transfers levels or preferences. The same UUID survives a display-name change;
a re-link that changes UUID is a new identity. No fuzzy Bluetooth/name merge is
performed. The companion exposes one selected battery, not all linked batteries.

File mtime is not a battery measurement timestamp or periodic heartbeat, and
metadata `LastSeenTime` is not one either. On the owner's connected phone the
file remained unchanged for about 17 minutes, so five-minute deletion was wrong.
After five minutes an accepted level is kept explicitly **last reported**,
offline/unconfirmed, with charging disabled. Only the ring's display projection
preserves that known percentage; the renderer and device connectivity are not
changed. It cannot trigger alerts or extend use-time history.

An unseen cache may seed a level only within three hours, an engineering
admission policy rather than a freshness guarantee. Beyond that, only the exact
previously admitted (UUID key, file mtime, percentage, charger) tuple survives.
Polling never refreshes that timestamp. Missing/invalid data, unlinking,
ambiguous identity or selection changes clear prior admission. Ancient or
future-dated cold caches still yield **no percentage** and an explanation.
A bare remaining-percent phrase
does not prove charger state: charging stays unknown and alerts/use-time
estimates are suppressed. Only explicit charging is accepted as known by this
initial profile. Unsupported status text is not guessed or scanned for arbitrary
percentages elsewhere in the card.

**Local field checks:** a powered-off tablet still had an old connected/46% card;
that percentage was correctly withheld. After the user connected an S24+, its
companion file was 51 seconds old, both battery fields said 42%, and the unique
matched Android UUID differed from the tablet. In the earlier composed Desktop
build, the owner also confirmed its percentage and phone glyph in the tray and
Settings with phone Bluetooth disabled and Wi-Fi available. These checks used
the same cache reader; they are not direct phone queries or a hardware test of
every prerequisite branch separately. iPhone behavior remains unverified.

Updates depend on Phone Link continuing to synchronize in the background.
During another local observation, the phone and HaloBattery both showed 93%,
but the companion cache and Start menu omitted charging status. HaloBattery
continued polling and correctly kept charging unknown. Earlier explicit charging
reports were observed, so this is not a claim that Phone Link never supports
charging. Cache polling cannot fix upstream synchronization or invent a missing
charger flag. Temporary poll-counter logging used for that check is not shipped.

Newer Windows CrossDevice can hold status only in memory. Its internal Settings
interface has a Microsoft Settings caller restriction; HaloBattery does not
activate/bypass it, scrape UI, or substitute older cached percentages. If that
is the only available source, battery status remains unavailable until a supported
companion cache is produced. Other localized card formats and iPhone charging/
disconnect behavior still need field confirmation; UI translations do not make
an unsupported cache format supported.
### MCHOSE V9 Pro

**Target:** `291d:385d` (2.4 GHz receiver, opening only `ff90:0001` when present) and `0d8c:0343` (direct USB cable, restricted to exact product string `MCHOSE V9 PRO HEADSET` and collection `ff90:0001`).
[JoaoKSS's controller at `79724bf`](https://github.com/JoaoKSS/MCHOSE_v9_PRO_Controller/blob/79724bf9c9f4405bbf08d5522f6006f5a044b257/mchose_qt.py#L146-L165)
opens `291d:385d`, sends a 64-byte output report `55 65 01 00 ...`,
and accepts `55 65 <percentage> <status>`. Halo does not send the reference's
separate EQ query. [PR #248](https://github.com/HeyOkay/HaloBattery/pull/248)
records the level rising from 20% to 60% and charging following the cable;
the `0x00` charging / `0x02` battery interpretation on the receiver comes from
that run, not the reference's UI. Hardware confirmation in
[#326](https://github.com/HeyOkay/HaloBattery/issues/326#issuecomment-7676157494)
verified both transports on Windows: on `ff90:0001`, the receiver answered `55 65 50 02`
(80%, discharging), `55 65 5a 02` (90%, discharging), and `55 65 64 00` (100%, external
power; `02 -> 00 -> 02` as the cable went in and out), and timed out silently when powered
off; direct USB (`0d8c:0343`, previously treated as audio-only in
[#378](https://github.com/HeyOkay/HaloBattery/issues/378)) answered the same `55 65 01`
query on `ff90:0001` (`55 65 50 00`, then `55 65 50 03`) while the dongle remained silent.
Polling `0d8c:0343` first lets a live cable reading win under the shared `mchose_v9` key,
using stable names (`MCHOSE V9 Pro` on the receiver and `MCHOSE V9 Pro (wired)` on the
cable). Restricting `0d8c:0343` to exact `MCHOSE V9 PRO HEADSET` + `ff90:0001` avoids
touching unrelated C-Media audio devices, and restricting `291d:385d` to `ff90:0001` avoids
writing to sibling `ff82`, `ff21`, and `ff22` vendor collections even when the headset is off.
Status byte mapping combines PR #248, #326, and MCHOSE HUB's BLK decoder
(`parseBatteryResponse$1` / `resolveChargeStatus`): `0x00` is external power / charging
(at 100%, Halo shows charging as Full), `0x02` is discharging, `0x03` is charging, `0x04`
is full (`Charging` and `Full`), `0x1A` (26) is asleep (keeps the last live reading greyed
out for up to 300 s, or omits the icon before any live reading), and other codes such as
`0x01` report unknown charging state (`ChargingKnown = false`).
Only the reference's `hid_write` output-report transport is used. A refused
write, including "Incorrect function", ends the read without a feature-report
retry. The former retry was based on another HyperX protocol; neither the
reference nor PR #248's discussion/reviews establishes it on this target.
## Guarded integrations from pending device pull requests

These are local integrations into the current native transport. The upstream
PR's owner observations establish their stated device evidence; they are not
hardware tests of this new implementation, and do not establish every charging
transition or sibling model.

### AULA F108 Pro

**Target:** `05ac:024f`, exact product `F108Pro Dongle`, interface 3 `FF60:0061`.
The same USB ID also belongs to a Lofree receiver, so USB ID alone never permits
a write. [AulaKit](https://github.com/meitar/aula-driver/blob/985df39f8224d6f031aeafdacf1a6328f458600f/Sources/AulaKit/Hardware/WirelessAulaDevice.swift#L82-L95)
sources command `20 01`; its lines 174-185 define the additive checksum.
[PR #402](https://github.com/HeyOkay/HaloBattery/pull/402) records the Windows
33-byte output request and the owner's 33% reply. The parser accepts the complete
32-byte payload, optionally preceded by report-ID zero, checks command/padding,
checksum and range, and keeps charging unknown. Native writes must complete the
actual padded output size. Stable per-path keys keep identical receivers separate;
the old singleton key is migrated only when exactly one eligible receiver exists.
No short-request fallback is added.

### MCHOSE K7 V2 Ultra+

**Target:** receiver `3837:1018`, interface 2 `FF01:0001` only. M HUB's
`assets/main-DQZs6ZzX.js` (SHA-256
`52b25bf9cdb449b84c69f50970c1612a2e33b3c98b7caffd03c1c8e9dca1ce1a`),
`getCommandBuffer`, `readDeviceInfo` and `deviceInfoToObj`, source a 64-byte output
report `4D`, command `0900`. [PR #403](https://github.com/HeyOkay/HaloBattery/pull/403)
records the 85% reply and charge flags 0/1. Validate supported flags, command,
payload length, XOR checksum, vendor identity, zero padding and percentage.
The embedded mouse PID is not required to equal its receiver's USB PID. A zero
level means unlinked, not an empty battery. Other new receiver PIDs are held;
silence never falls back to the legacy `06` feature query.

### EWEADN X23 Pro

**Target:** receiver `04f3:026f`, interface 1 `000A:0000`. The official
[device list](https://hub.eweadn.cn/deviceJson/other.json) maps it to the YDX driver.
The text-only archived [main bundle](https://hub.eweadn.cn/ydx/web/assets/index-BvEqCbAL.js)
(`ca5d68f36d8b276a7ff4386b8fc4f478b51d22f6e2813bc0f2e025e4ecefd402`)
calls `receiveFeatureReport(5)` and decodes input report 4. The
[device view](https://hub.eweadn.cn/ydx/web/assets/DeviceView-ss1Fdo4r.js)
(`80b55838f8bb10d13f6468aacc3225fbdfb15e7f0761bca0ed425d7cc1928870`)
maps charge 1 to charging and 2 to full.

[PR #406 at ad77d41](https://github.com/HeyOkay/HaloBattery/blob/ad77d41e109814df2c19d8abbe03e6000ccaad43/providers/eweadn_ydx.py)
is the pinned Windows 31-byte-payload/report-ID collection-size declaration;
an independent raw descriptor capture is not available. Cached native HID caps
must identify exactly one input-32 and one feature-32 collection on the **same
receiver**. Legacy HIDAPI uses a bounded descriptor parser. Missing/ambiguous
roles fail closed. Drain bounded old input, GET feature 5 once, then listen for
input 4 under one shared 1.5-second budget, divided fairly between receivers.
Starting receiver order rotates, and response waiting is divided only after
setup/trigger. The shared deadline stops new work; native calls already in flight
retain their own bounded completion/cleanup timeouts. Deferred receiver readings
use a bounded, unplug-pruned cache marked offline/stale, without fresh history or
alerts. No output/SET feature/configuration query or wired `026e` path is enabled.
Link, byte types, complete length and range are checked before treating a full
flag as 100%; unknown charging remains unknown.

The Remotto MadMouse (also sold as MadMouse Neo) uses the same receiver id with
the product string `MadMouse`. Its feature collection is 136 bytes instead of 32
(`if1 000A:0000 0/0/136` next to the usual `32/0/0` input collection, in Windows
in/out/feature lengths) in two independent owners' dumps in
[krisgfx9/Wireless-Device-Battery-Monitor#1453](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/1453),
and its receiver was skipped as "ambiguous or unsupported report contracts" in
[#929](https://github.com/HeyOkay/HaloBattery/issues/929). The reader now also
accepts exactly 136 for the feature collection (other sizes still fail closed)
and sizes its one GET feature 5 to that collection's own length (136 here, 32 for
the X23 Pro); nothing else is sent and the input 4 decoding is unchanged. A
receiver whose product string is `MadMouse` is named Remotto MadMouse, under the
same icon key. Diagnostics print each collection's lengths and role
(`collection 1: in/out/feature 0/0/136 -> feature`).

**Confirmed on hardware:** test build 1 (`750f492c`) on the #929 reporter's
MadMouse Neo read the level through the 136-byte collection: Diagnostics show
`collection 2: in/out/feature 0/0/136 -> feature` and the input report
`04 01 01 12 64 00 01 00 08 95` (linked, level `0x64` = 100 %, charge byte 0). Over
about two hours the icon showed 100 % and then 90 %, the same as the mouse's web
driver at the same moments; only that one step (100 % to 90 %) was observed
([comment](https://github.com/HeyOkay/HaloBattery/issues/929#issuecomment-8052164809)).
With the mouse's cable plugged in, the same build showed "Madmouse Neo: 80%,
charging" in the tray tooltip and "80 %, Charging" in the flyout: charge byte 1
with the raw level 80, so charge byte 1 = charging is confirmed on the MadMouse
([comment](https://github.com/HeyOkay/HaloBattery/issues/929#issuecomment-8116748331)).
The full state (charge byte 2, shown as 100 % on the X23 Pro) has not been seen on
a MadMouse, so for every receiver with the 136-byte feature collection Halo keeps
the raw level for charge byte 2 and leaves charging unknown. This follows the
report contract, not the product string: a 136-byte receiver with an empty, mixed
or other product string is named EWEADN X23 Pro but is still decoded this way. The
X23 Pro's 32-byte contract keeps its 100 % mapping.
[DillanCidral/Joule#355](https://github.com/DillanCidral/Joule/issues/355) also
groups the Ryunix Kojin MX10, Remotto MadMouse and SM809 Pro on this receiver.

### Delux M900 Pro and VGN N75 PRO

[PR #407 at 675198a](https://github.com/HeyOkay/HaloBattery/pull/407) records passive
`03 3f 40 01 4a` (74%) for Delux `1d57:fa65`. The existing Inphic listener accepts
model `3F` only on that PID; it sends no command. The longer twelve-read window
is limited to FA65; FA60 keeps its previous five reads and model allowlist.
Another M900 Pro on the same receiver announces model `30` instead
([#741](https://github.com/HeyOkay/HaloBattery/issues/741): `03 30 40 01 4f`, 79%), the byte
coderlife-book/delux-m900-pro-battery (MIT, `mouse_battery.py`) also records for this
receiver, so FA65 accepts `30` too and names it Delux M900 Pro. **Confirmed on hardware**
by the #741 reporter with the 2.1 test build: the level matches the Delux software, and while
charging the icon shows charging and keeps the last level instead of jumping to 100%.

VGN N75 PRO is an exact `VGN N75 PRO 2.4G Dongle` product alias on `320f:5088`,
using the existing ATK `FF1C:0092` interface-1 output `04`/command `1A` exchange
documented under ATK V75X. No generic brand match or new command is added.
Changing between VGN receiver and ATK wired identities resets the label and
cached value; the same ATK model retains cable/receiver continuity. PR evidence
confirms level observations, not a new charging transition test.
The provider supports one active keyboard at a time: an ATK cable takes
priority, otherwise the first eligible receiver in Windows enumeration is
selected. Other receivers are not queried in that poll. VGN uses the separate
`atk_keyboard:320f:5088:vgn-n75-pro` key, while ATK keeps its existing
`atk_keyboard:320f:5088` key for both cable and receiver. Shared legacy settings
are left with ATK because their former owner cannot be proved; they are not
guessed onto VGN. Separate simultaneous-keyboard polling is not provided here.

Six more exact receiver strings on `320f:5088` are read the same way, from
qu1ncky/BatteryTray src/providers/devices/keyboards.rs @0d0cb99 (MIT) (`BOARDS_5088`; facts only; its list comes from
Wireless-Device-Battery-Monitor and VGN HUB's device table): `VGN S99 2.4G Dongle`,
`VGN V98 PRO 2.4G Dongle`, `VGN V98pro V2 2.4G Dongle`, `VGN VXE75 2.4G Dongle`,
`VGN VXE75 V2 2.4G Dongle` and `VXE V87 2.4G Dongle`. Each board has its own
`atk_keyboard:320f:5088:<board>` key and the N75 PRO's request, 1 s reply window
and typing gate. The one-keyboard limit above applies to them too, and the
distinct keys do not lift it: **only one of these receivers is read at a time.**
The ATK cable wins, otherwise the first matching `320f:5088` receiver in Windows'
list is the one whose typing is watched and which is asked, even while that
keyboard is idle or does not answer. Any other receiver is neither watched nor
asked; Diagnostics names it as "also connected: not watched or asked". With an
idle VGN S99 listed before a VXE V87 in use, the V87 shows no reading until the
S99's receiver is unplugged. Reading several at once would need the typing gate
(shared with the MCHOSE K99 reader) to track activity and wake timing per
keyboard, and a cache per receiver; two receivers of the same model also can't
be matched to their own keyboard collection, since the product string is the
only link and both report the same one. That is left until someone with two of
these boards can test it. BatteryTray asks VGN boards VGN HUB's way instead (request word
0, argument `06`, up to 2.5 s for the reply); that variant is not ported, since
the N75 PRO answers the ATK request here. The same names without the dongle
suffix, `VXE V87 RGB` and `Wireless Gaming Keyboard` are not claimed, and the cable id `320f:5055` stays ATK V75X only. Untested on hardware
there and in Halo.
### Passive Inphic / Attack Shark and Rapoo readers

These enabled providers send **no requests**, so their evidence concerns input
layouts and receiver identities rather than authorization for device writes.
[Inphic PR #181](https://github.com/HeyOkay/HaloBattery/pull/181) records INPHIC
HUB's parser, the driver supplied in [#160](https://github.com/HeyOkay/HaloBattery/issues/160#issuecomment-5922153086),
and receiver reports for `1d57:fa65` and `fa60` in #160/#163/#69/#228. It
distinguishes `03 <model> 40 <subcommand> <level>` from the R1/X6 ten-step
shape, and records model-specific charging/stale-value limits.
[Rapoo PR #215](https://github.com/HeyOkay/HaloBattery/pull/215) records the
vendor HUB report-7 parser and A HUB's `RapooDevice.dll` keyboard parser,
with captured `bd 01 ...` status frames and the receiver/cable IDs in
[#193](https://github.com/HeyOkay/HaloBattery/issues/193). `24ae:14a9` was
added from [#235](https://github.com/HeyOkay/HaloBattery/issues/235).
The vendor binaries/web bundles are named historical sources, not pinned
source files in this repository; do not present them as reproducibly archived.

The older **Rapoo VT9 Pro `24ae:185a`** is a separate passive family. The
[reporter's capture in #109](https://github.com/HeyOkay/HaloBattery/issues/109#issuecomment-5880593801)
contains ten interrupt-IN packets `bb b0 42 20 03 01 64` from the same USB device
whose descriptor identifies `24ae:185a`. State byte 5 is `01` discharging or
`02` charging; byte 6 is percentage. These state meanings are retained in the
[test-build source at `d5a5a5d`](https://github.com/casparas123/HaloBattery/blob/d5a5a5dfc6e93b2b26719f590e7dc65f1e3e4bdb/providers/rapoo.py#L1-L36).
Only interface 1's `ff00:0002` / `ff00:000e` collections are listened to; no
query is sent. The logical seven-byte report can carry zero padding from
Windows HID reads. Other report families, unknown states and percentages above
100 are refused. The existing 64-byte read buffer is a caller limit, not a
claim about this receiver's missing HID report descriptor. A quiet receiver
keeps its last value greyed for up to five minutes; unplugging clears it.

On its charging cable the same mouse enumerates as **`24ae:418a`** (reporter's
list in #109, same vendor collections). That id is treated as the charging
signal for the `185a` icon: if it pushes the BB frame, its own level and state byte
decide (over the receiver's, when both answer), and if it pushes nothing at all its mere presence reports charging with the level
from before it was plugged in. **Confirmed on hardware** by the #109 reporter
(test build 7): the receiver level matched Rapoo's software (87 %, then 86 %),
the charging ring appeared on the cable and cleared a few seconds after it was
unplugged. Rapoo's own software shows only "charging" without a percentage on
the cable, so the last receiver level is what is shown there.

The receiver lists `ff00:0002` twice as separate Windows collections; every
copy is listened to, since the mouse may report on either. The receiver keeps
sending while the mouse sits still, so the icon stays live; it greys (asleep,
without a charging flag) only once the reports stop - the mouse switched off -
and the last level is kept while the receiver stays plugged in.

### Wraith W1

**Connection:** 2.4 GHz receiver `093A:522C` or USB cable `093A:622C`; the ids are shared with Incott mice.

Device-info feature report `09` / command `8F`: reply byte 3 is 18 for the W1 or 20 for the Freestyle. After that, read-only `86` button queries (0, 1, 2, 4, 3) prompt the mouse to push input report `09`, whose byte 1 is charging bit 7 plus the low 7-bit percentage. A device that does not answer 8F is left to the Incott path. Protocol from the Wraith web driver and W1 Service. **Unverified in this app.**

INCOTT mice use the same ids, the same `09 8F` identity query and the same pushed `09` status. Their reply carries a fixed `01` in byte 2 and the model in byte 3 (`01` Ghero, `02` G23, `03` G24, `06` Zero 29, `08` and `0E` G23V2, `09` Zero 39); with that guard byte one of these codes is read like a W1, under its own key (`incott:<pid>`) and the INCOTT model name. Their status byte decodes the same way: a value above 100 is charging with the level 128 below it, which is the bit-7 rule above for every value it accepts. The mouse pushes that status only while it is moved or clicked, so an idle INCOTT can show no level until it is used. Source: OpenMouse-Project/mouse-protocol at `fbb6b751` (`src/incott/index.ts`, `docs/incott-testing.md`; AGPL-3.0, facts only), where the status was checked over a full charge cycle on a G23V2 (`09 5F ..` = 95 %, `09 E1 ..` = charging at 97 %) and the two older "battery" feature replies (`09 89`, `09 8E`) proved to be constants. Wraith codes 18 and 20 read as before. **Unverified in this app.**

With two receivers (or two cables) of one id plugged in at once, for example a Wraith and an INCOTT, each physical receiver is read on its own collections only: identity, button queries and the listened status all come from that receiver's collections, so one mouse's level can never go on the other's icon. Collections of one USB interface share the device instance in their HID path; collections on different interfaces belong together only when Windows' device tree puts them under the same USB device (HID collection -> USB interface -> composite USB device). Interface numbers alone prove nothing: one receiver's collections on interface 1 and another's on interface 2 look like one device. When the USB device can't be found, interfaces are never joined: a lone receiver on one interface still reads, and a receiver spreading its collections over two interfaces then shows its name without a level rather than one that could be another receiver's. A Wraith and an INCOTT already have separate keys; two of the same family share one: the first receiver keeps the plain key (`wraithw1:<pid>` / `incott:<pid>`) and every other one gets its USB device's instance (serial number or port id; the HID instance when it is unknown) appended, which it keeps while the app runs, also after the first is unplugged. A receiver keeps the name it was first read under for as long as its collections stay listed, so a USB device lookup that fails for one poll doesn't move it to another key; that name never joins interfaces (during such a poll they stay apart as described above, under the receiver's usual key). A lone receiver moved to another USB port keeps the plain key.

### Sony INZONE H9 II

**Connection:** receiver `054C:0FA8`, interface 5, collection `FF04:0001`.

The read-only audio-status request is exactly 64 bytes:

    02 0C 01 00 FC 08 96 C3 41 06 01 01 00 A2 ...

Source: [marcinjakubowski/zoneout at 49ebedb](https://github.com/marcinjakubowski/zoneout/blob/49ebedb178f10c84c7e42e0e946c0ac971d08376/src/zoneout/device.py#L139-L167)
(MIT), with the status offsets and charging values in that revision's
[SPECS.md](https://github.com/marcinjakubowski/zoneout/blob/49ebedb178f10c84c7e42e0e946c0ac971d08376/SPECS.md).
A complete report-id-2 reply has command `0x06` at byte 9, charging at byte 14
(`0` or `1`) and the level at byte 15 (`0` through `100`). Other charging values
keep the level with an unknown charging state. The source does not establish a
status-response category, sequence or checksum, so the reader does not require
an echo of the request header. The exact outgoing request is rejected as an echo.

Only the exact receiver collection is opened. Cached native report caps are
checked before I/O, with the canonical 64-byte frame retained. Draining stops
after 32 reports, reply reads after 40 attempts or one second per receiver, and
a poll has a shared three-second budget with rotation between receivers.
Independent HID-path keys prevent one receiver's level from replacing another's.
No H9 serial initialization, setting command or alternate transport is sent.

The reporter of [#387](https://github.com/HeyOkay/HaloBattery/issues/387#issuecomment-6890208267)
confirmed the level in an earlier test build. No successful raw reply was attached;
the bounded reader and its native-transport integration have offline coverage but
have not been freshly tested on H9 II hardware. Charging is source-based and its
cable transition remains unconfirmed.

### Sony INZONE Mouse-A

**Connection:** the 2.4 GHz dongle `054C:0FAF` or the USB-C cable `054C:0FAE`, vendor collection `FF90:FF00` on the dongle and `FF00:0001` on the cable (interface 2 on both): 64-byte input and output reports without a report ID. Reports are `<command> <index> <packet> <length> <data...>`; Halo sends only the two gets `A0 04` (current battery) and `A0 09` (charge status), one at a time. The battery answer is one of four steps, 0 low, 1 moderate, 2 good, 3 high; there is no percentage, so Halo shows it as about 15 / 40 / 65 / 90 % with the step's name (step 1 is shown as "medium", the catalogs' word for it). Charge status 1 is charging. The mouse also pushes `99 03` (battery) and `99 02` (charge) notifications with the same values, which count as answers. The dongle stays silent while the mouse is off, asleep or on its cable, so the last reading is kept as asleep for five minutes. When the cable is in, it is read first and shown as a USB connection; on both connections the charge status is used as the mouse reports it (1 charging, 0 not charging), and no charge answer leaves charging unknown, so being plugged in alone never shows charging. Source: [HAK5t0n/inzone-mac at `af57dd0`](https://github.com/HAK5t0n/inzone-mac/blob/af57dd0567ba7275dbd0d0c5f99ae2d03cd7265c/docs/PROTOCOL.md) (MIT; worked out from Sony's INZONE Hub apps and tested on the mouse). **Confirmed on hardware** on the dongle in [#730](https://github.com/HeyOkay/HaloBattery/issues/730): Halo and INZONE Hub both showed the low step when the mouse's LED started blinking for low battery. Test build 1 sent nothing on the cable, because it looked for `FF90:FF00` there too; the cable's `FF00:0001` collection comes from that reporter's Diagnostics and inzone-mac's CLI, which asks for page `FF00` on `0FAE`. With test build 3 the same reporter's Diagnostics show the cable read too (`A0 04` step 3, `A0 09` charging 1). In a non-English Halo the taskbar widget still said "no devices found": the "moderate" and "high" step names had no translation, the tooltip threw, and the widget dropped every device. The steps now use translated names, and a step name without a translation keeps its own word instead of throwing. With test build 4 the same reporter's Chinese (zh-TW) taskbar widget showed the mouse on the dongle as about 90 % with the high step, and on the cable as about 90 % (high), charging, so the dongle and the cable are both confirmed.

### Sourced HID target review

See [HID target safety](hid-target-safety.md) for exact collection gates, packet
corrections, retained compatibility exceptions and hardware retest limits.

## Explicit diagnostic readers

See [device diagnostics](device-diagnostics.md) for the acknowledgement, exact
endpoint restrictions and known hardware limitations. These readers do not
change normal provider allowlists.

- AJ159 PRO: Aiacos/ajazz-control-center at
  `03a29f7a90dd32057ca7cd0d6e6fa8f13d5400f3`,
  `src/devices/mouse/src/aj_series.cpp` L225-264,290-312; same-target Windows
  GET05/65 reply in [#289 test4](https://github.com/HeyOkay/HaloBattery/issues/289#issuecomment-6899703056).
  Only 3151:402D interface2 FFFF:0002, a caps-sized `00 F7` feature poll,
  30 ms wait, then GET05. Numbered `05 00 00 <level>` requires 1-100;
  zero means unknown. Charging is unknown. The normal AJ159 reader is unchanged.
- PRO X 3: Sapd/HeadsetControl at
  `1d2ccd1412246d85b2f8733d739cc865ba466aab`,
  `lib/devices/logitech_gpro_x3_lightspeed.hpp` L14-24,46-64,80-93,
  `lib/devices/protocols/logitech_centurion_protocol.hpp`
  L89-145,237-275,305-325,394-448,554-670 and captured fixtures in
  `tests/test_protocols.cpp` L1589-1596,1643-1666. Only 046D:0B45 interface3
  FFA0:0001 and three 50/23 Root/bridge/battery exchanges. No FeatureSet scan,
  setup, settings, optional offline probe, recovery or X2 fallback.
  The hold on this PID is lifted: normal polling reads the same three exchanges
  through [the provider path](#logitech-pro-x-3-lightspeed) after they
  were replayed against a real receiver, so this diagnostic now exists for the
  strict single-target report rather than as the only way to read the headset.
- Sony H9 II uses the reviewed [SonyH9IIProvider.cs](../src/HaloBattery.Core/Providers/Vendors/SonyH9IIProvider.cs) reader without
  changes. No response category or magic is inferred from the outgoing request.
- Endgame 4K: johanneszab/vole
  [PROTOCOL.md](https://github.com/johanneszab/vole/blob/4ba29dea54b4628df03cfe2f94f4576c124afd80/re/PROTOCOL.md)
  sections1-3,12-14 and stuffz/mouse-battery-monitor `docs/ENDGAME.md` at
  `25871cce3a8266d8d2bc05b0ca81fbb74b3a38b4`. Only 3367:1970 receiver
  or cabled 1968/1982, FF01:0002; one A1/0E identity and one A1/B4 battery
  command. Busy responses are re-read, not resent. No A0/config/settings or
  recovery exchange is used. A successful reply has no command/target echo;
  repeated agreement cannot establish freshness. The source documents that
  a failed command can leave the link wedged until a successful 0F probe.
  This tool deliberately does not add automatic recovery and remains held.
- Tachi: manufacturer's Aurora `getBatPer`/`setReport`/`getReport` in
  `https://www.xvalleyinno.top/LAMZU/static/js/index-4fe8914c.js`, SHA256
  `5895a882e4e3570131044fa610a6e300ee835446c9909721f73b1e09951dd354`;
  model table `Config/env-models.json` SHA256
  `f931e5e7c11b041f74f938aeeeaf214046fc9a64af2ca822ad5afaa06cd9128b`
  and #262 HID inventory. Dorsal at
  `55f702fc70ce852228cf2c7d20173541e4f17420`, `src/dorsal/protocol.py`
  L244-260 independently supports the mouse payload but bypasses a real USB
  receiver. Only 37B0:000C interface2 FFFF:0000, report0 plus the 64-byte
  Aurora 83 payload, one 100 ms wait and GET_FEATURE. No CompX/Glorious
  fallback, wired probes or alternate-size probing. Real receiver, charging
  and recovery validation remain outstanding.

## Ported BatteryHub single-model readers

These readers follow BatteryHub 1.1.1 (GPL-3.0-or-later) protocol notes; the
Halo implementations are clean re-writes. Halo has not tested these models, so
charging transitions remain unconfirmed.

### AKG

The N9 Hybrid dongle (`0ecb:20d9`) exposes interface 3, usage `ff13:0001`,
62-byte input/output reports. A read-only RACE request is:

    write  06 07 80 05 5A 03 00 D6 0C 00 ...
    read   07 <valid> 80 ... 05 5D 05 00 D6 0C 00 00 <percent> ...

Only bytes 3 through `3 + <valid> - 1` are searched, because the rest of the
report is leftover from earlier notifications. The newest matching frame wins.
There is no charging field. The reply is polled for up to 600 ms; a failed
read is retried inside that window because the reply is not always ready on
the first read. Source: BatteryHub `src/drivers/akg.cpp`.

### ENDORFY Viro Wireless

The Viro's dongle (`3738:0072`) shows the stock Airoha layout that the AKG N9,
Audeze Maxwell and Skullcandy dongles use: usage `ff13:0001`, 62-byte reports,
report 06 out and 07 in, with the same read-only RACE battery request
`06 07 80 05 5A 03 00 D6 0C 00`. The level rides the `05 5D` indication of
opcode `0CD6`, and there is no charging flag, so the icon shows a level only.
The interface number is not pinned: the collection is matched by usage and
report lengths, as BatteryHub's `src/drivers/endorfy.cpp` does. **Unverified** -
no Viro was on hand; a silent dongle shows nothing rather than a placeholder.

### Alienware AW920H

The dongle (`413c:a515`) exposes interface 5, usage `ff13:0001`, 62-byte
output/input reports. Send `06 c0 0a 00 ...`; accept

    07 c0 0a 09 00 <linked> <percent> <charging> <critical> .. <critical pct> ...

Byte 13 is the XOR of bytes 3..12 and byte 6 must be nonzero. Byte 8 = 1 means
the level is in byte 11; otherwise it is byte 6. Charging is byte 7 = 1. The
query is retried three times over 600 ms because roughly one in a hundred is
dropped. A headset that still stays silent keeps its last level for three
minutes, marked as not current and with charging unknown, before its icon is
dropped. The Bluetooth id `413c:a514` is left to the OS Bluetooth reader.
Source: BatteryHub `src/drivers/alienware.cpp`.

### AULA A7Pro

The receiver (`38a6:0001`) exposes interface 0, usage `ff90:0001`, 64-byte
input/output reports. Send `55 65 01`; the reply is `55 65 <percent> <power>`.
Power `00` is external power (cable), `02` is battery. Below 100 % on the
cable it is shown as charging; at 100 % the charge light is off, so a full
battery on the cable is shown as fully charged, not as charging. The same id
is used by the A700, so the product string must be `AULA-A7Pro`. Source: BatteryHub `src/drivers/aula_headset.cpp`.

### PULSE Explore

The PlayStation Link adapter (`054c:0ecc`) uses usage `ff01:0020` on interface
3 with 64-byte feature reports. Read `82` for link state (byte 1 = 1 when
connected), `A0` for the ASCII device name, and `B0` for status. Status byte 55
holds the two earbud levels as nibbles: low = left, high = right, each 0..15.
Halo publishes the lower earbud; both levels are in the diagnostics. Charging and
the case level are not decoded. Source: BatteryHub
`src/drivers/playstation_link.cpp`.

### PULSE Elite

Uses the same adapter and HID collection as PULSE Explore. When feature report
`A0` identifies `PULSE Elite` and byte 1 of report `82` is 1, byte 3 of
`82` gives a 0..15 battery level. Halo rounds the corresponding percentage;
charging is not decoded. No driver changes or configuration writes.
Reference: [pslink-libusb's protocol implementation](https://github.com/Jprnp/pslink-libusb/blob/main/app/PulseTray/WinUsbDevice.cs).
Read at full charge on Windows with the stock HID driver and a `054c:0ecc`
adapter; not verified across the entire discharge range.

## Ported BatteryHub headset readers

These are clean-room ports of BatteryHub 1.1.1 (GPL-3.0-or-later) drivers. Halo
has not tested either model on hardware.

### MCHOSE V9 Pro 2

The V9 Pro 2 dongle (`3837:6011`) exposes usage `ff07:0222` with report id
`0x55` and 63-byte payloads. The frame after the report id is:

    request  AA 01 00 01 00 01 0B 00 ...
    reply    AA 01 <flags> <len> 00 01 0B <presence> <charging|percent> ... <xor>

Flags bit 0 enables an XOR checksum over the flags, length, message type,
sub-command and body. A presence byte of zero means the headset is off or
asleep. Otherwise the next byte is `charging << 7 | percent`. The same body can
arrive unsolicited as notification sub-command `0x22`. Only the V9 Pro 2 is
claimed; the R9 is untested. Source: BatteryHub
`src/drivers/mchose_headset.cpp`.

### VGN OMNISOUND

The OMNISOUND dongle (`372e:10bb`) uses collection `000c:0001`, report id
`0x55`, 32-byte input and 64-byte output reports, and feature reports of 16
bytes. Send the read-only output report `55 65 01`; the reply is either
`55 65 <percent>` or, unnumbered, `65 <percent>`. VGN's app forces charging to
false for this dongle and no charging bit is known, so Halo marks charging
unknown. Only the wireless OMNISOUND is claimed. Source: BatteryHub
`src/drivers/vgn.cpp`.
## Ported BatteryHub batch 6

Clean-room ports of BatteryHub 1.1.1 (GPL-3.0-or-later) drivers. Neither model
has been tested in Halo.

### ROCCAT Syn Max Air

The receiver (`1e7d:3a3f`) exposes usage `ff00:0001` on interface 0 with 64-byte
unnumbered reports. The read-only request is `8A 07 06 01`; the reply is

    8A 83 06 02 <coarse 0..5> 00 <mv lo> <mv hi> <mv2 lo> <mv2 hi> <charging>

`8A` is the reply tag; `E0..E6` event reports are skipped. Discharging percent
comes from the measured voltage curve (4080 mV = 100 %, 3500 mV = 0 %, with
interpolation). While charging, terminal voltage says little about state of
charge, so the reader shows "charging (level not reported while charging)"
instead of a percentage; at 4180 mV or more on the charger it shows the headset
as fully charged (100 %). A tagged reply below 3000 mV is dropped rather than
shown as 0 %. No reply within 1.5 s means the headset is off or asleep.
Source: BatteryHub `src/drivers/roccat.cpp` (Swarm USB captures, first
implemented in ferloom/Wireless-Device-Battery-Monitor `src/drivers/roccat.rs`).

### MAONO PD200W

The receiver (`352f:040e`) exposes interface 3, usage `000c:0001`, with 64-byte
input/output reports and no feature reports. The battery is a register read:

    C4 09 00 00 04 42 00 <checksum lo> <checksum hi> ...
    C4 <len> 00 00 04 <register lo> <register hi> <value lo> <value hi> ... <checksum>

The request checksum is the two's complement of bytes 0..6; the reply checksum
sits at `len - 2` and covers bytes 0..`len - 3`. Register `0x0042` carries the
percentage. Only GET is sent; charging is not established and is marked
unknown. The receiver stays enumerated while the microphone is off and its
standard battery field then reads 0 %, so the standard-HID fallback skips
`352f:040e` (the vendor-owned exclusion in [HidBatteryProvider.cs](../src/HaloBattery.Core/Providers/HidBatteryProvider.cs)). Source: BatteryHub
`src/drivers/maono.cpp`, which builds on iamsh4/maomao `protocol-pd200w.md`
(transport) and shahriyardx/maono `src/mic.rs` (PD100W battery register).
## Ported BatteryHub device families

These readers were ported from BatteryHub 1.1.1 (GPL-3.0-or-later) as protocol
references; no source code was copied. BatteryHub tested some of these devices
on hardware, but Halo has not yet seen any of the new models, so every charging
transition below remains unconfirmed in this app.

### NuPhy

- **WH80, `19f5:a011` USB cable.** Interface 1, usage `0001:0000`, unnumbered
  64-byte reports. Read-only request `55 05 00 21 01 20 00 00`; reply starts
  `aa 05 00 <sum> 01 20 00 00`, checksum is the low byte of the sum of bytes
  4..63, byte 8 holds `bit 7 = charging`, `bits 0..6 = percent`. The stock
  firmware reports in 10 % steps.
- **Halo96 V2, `19f5:3247` receiver.** Requires the custom QMK/VIA firmware
  from ollycrossley/nuphy-custom-firmware. Interface 1, usage `000c:0001`,
  input report id 3, exact product string `NuPhy Halo96 V2 Dongle`. The
  keyboard broadcasts consumer usages about every 15 s: optional `0f`
  charging prefix, `07` start, `08 + high nibble`, `10 + low nibble`, `00`
  release. Frames may not span more than 500 ms and samples expire after 35 s.
  The Bluetooth id `19f5:324a` remains with the normal Windows Bluetooth
  battery property.
  Source: BatteryHub `docs/nuphy.md`, `docs/nuphy-halo96-v2.md`.

### DARKRIM SHADOW

`3654:6901`, interface 3, usage `ff02:0002`, 64-byte reports. Read-only GET:
`fe <seq> 10 00 01 00 01 02 00 01 00 <crc16>`, where seq is a nonzero four-bit
counter and CRC-16/CCITT-FALSE (poly 0x1021, init 0xffff) is stored big-endian.
A valid reply is `fe <seq> 10 00 02 00 00 03 00 01 01 <value> <crc16>`; the
single TLV value is `bit 7 = charging`, `bits 0..6 = percent`. Wait up to 800 ms
for the matching sequence; startup notifications arrive first and are ignored.
BatteryHub measured coarse 10 % steps and confirmed charging at 90 %; the
parser does not round. Source: BatteryHub `docs/darkrim.md`.

### Pulsar X2 V3, Feinmann and ZYWOO

- **Sonix family, `3710:5402` X2 V3 1K, `5403` X2 V3 Mini 8K, `3402` Mini
  cable, `3406` X2 V3 eS cable, `5404` Feinmann FO1.** Feature report 0,
  command `08 81 01`, level at packet byte 6. Charging is a second read,
  `08 83 01`, whose packet byte 6 is 1 on the cable. The 1K dongle documents
  that charging query; on the other dongles a missing answer leaves the
  charging state unknown rather than claiming "not charging".
  **Confirmed on hardware** on the 1K dongle (`3710:5402`, product string
  "1K Dongle") with a Pulsar Xlite V4 by its owner
  ([#668](https://github.com/HeyOkay/HaloBattery/issues/668)): the level was
  right and the icon showed charging on the cable. The dongle ships with more
  than one mouse, so it is shown as "Pulsar mouse (1K Dongle)".
  The wired XS-1 ids `3710:3404` (named the X2A v3 there), `3409` and `3410` take
  the same `08 81 01` read on interface 3 and show charging, like the `3402` /
  `3406` cables: OpenMouse-Project/mouse-protocol `src/pulsar/index.ts`
  (`PULSAR_XS1_PRODUCT_IDS`) and `src/drivers/pulsar/pulsar-xs1-hid.ts` @fbb6b751
  (AGPL-3.0, facts only), which reads byte 6 of the reply from the `FFFF:0001`
  control collection. Untested there and in Halo; the interface-3 layout is
  assumed from the other cables. `3409` and `3410` are unnamed there, so they show
  as "Pulsar mouse (wired)".
- **B4 mailbox, `3710:5405` PRO Dongle/ZYWOO and `7401` wired ZYWOO.**
  65-byte Generic Desktop collection; write `b4`, read
  `b4 <percent> .. 84/85 40 <charging>` (marker 86 is also accepted on the
  wired mouse). Source: BatteryHub `src/drivers/pulsar.cpp`.

### Evision-family receivers

**Connection:** 2.4 GHz receivers `320F:226F` (Redragon K1NG M999), `320F:50C3`
(AJAZZ AK992), `38EE:000C` (Akko V9 Dash Pro) and `38EE:000F` (Akko Dash V9
Ultra), vendor collection `FF1C:0092`.

Two read-only exchanges share this collection. The ATK/Evision one sends output
report `04`, a little-endian request id, command `1A`, one flag byte and zeroes;
the reply echoes the id and command, has zeroes in bytes 5-6, and carries the
percentage in byte 8 and the state in byte 9 (0 on battery, 1 or 2 charging).
The flag is `02` on the M999 receiver (as its vendor software sends) and `00`
on the AK992. The Akko receivers replace the request id with a 16-bit sum of
bytes 3..end and ask with `03 00 00 55`; their reply keeps type `1A` in byte 3
and the same percentage/state offsets. Levels above 100, a state above 2, or a
reply without the echoed id are refused rather than shown.

Sources: BatteryHub 1.1.2 `src/drivers/redragon_evision.cpp` (M999, from a USB
capture of the vendor software), `ajazz_ak992.cpp`, and `akko.cpp` (checksum
variant, verified by its author on both Akko receivers). **Unverified in Halo
Battery** - none of the four was on hand.

### Lenovo Legion M410

**Connection:** USB cable (`17EF:6197`) or 2.4 GHz receiver (`17EF:6198`), interface 1, vendor collection `FF1C:0092` (64-byte input/output reports).

The [Lenovo Legion M410 definition](../src/HaloBattery.Core/Providers/Definitions/lenovo_m410.json)
uses the [Evision-family](#evision-family-receivers) 64-byte `FF1C:0092` output/input exchange on report ID `0x04`:
bytes 1-2 hold the little-endian 16-bit sum of bytes 3..63, byte 3 is command `0x1A`,
and byte 4 is the transport target flag (`0x38` on the wired `6197` device, `0x18` on
the `6198` receiver). Replies match `04 .. .. 1A <flag> 00 00`; byte 7 values `0xFE`
and `0xFF` indicate asleep/offline, byte 8 is the 0-100% battery level, and byte 9 is
charging (`1` = charging). When both cable and receiver are connected, the cable is
preferred and both share one icon (`lenovo:m410`).

Source: Lenovo Accessories and Display Manager (LADM) v2.0.1.1
(`ThirdPartyAccessoriesPlugins/ThirdPartySupportList.json`, `TA_1005/LenovoAPI_Ms.dll`
`ByDev_GetBattery_0x4190` / `LNV_GetBattery_0x7020` / `OpenInit_0x4D20`, `TA_1005/K510.dll`, and
`dist/js/1151.7102988b.js` `handleThirdBattery`). **Confirmed on owner hardware:**
`17EF:6198` 2.4 GHz receiver (`04 32 00 1a 18 00 00 00 38 00 ...`, 56% discharging) and
`17EF:6197` USB cable (`04 52 00 1a 38 00 00 00 52 01 ...`, 82% charging; also matched
LADM v2.0.1.1 UI side-by-side at 83% charging).

### ATK Zero, 8K Nano, Mercury and Z87

- **Zero, `373b:1154` cable and `124f` / `1155` receivers.** The same 64-byte
  BITMOUSE framing as the NK NANO, usage `ff05:0001`, but target 0 on the
  cable and 1 on a receiver, and checksum `0x7d`. Command 07 reads the level;
  command 08 answers `02` for charging on the cable. The cable is preferred
  when both identities are present. The reader itself asks command `0F` and
  needs `02` (see [the BITMOUSE disagreements](#atk-and-vxe-nearlink-bitmouse-ids-openmouse)).
- **NK 8K NANO dongle, `373b:11dc`** ("NK mouse 8K NANO dongle", shipped with
  the ATK A9 Pro Max 3.0 NK, [#671](https://github.com/HeyOkay/HaloBattery/issues/671)).
  Read exactly like the NK NANO dongle `373b:1216`, which is confirmed on
  hardware: BITMOUSE frames on usage `ff05:0001`, target 1, command 07 for the
  level and 0f for charging. ATK's web driver (ATK HUB 3.2.35,
  `filter-SLVo8CnF.js`) lists `4572` (`0x11dc`) next to `4630` (`0x1216`) in
  its BITMOUSE receiver filters with the same usage and flags, and the #671
  diagnostics show the same collections as 1216's. **Confirmed on hardware**
  by its owner on an A9 Pro Max 3.0 NK (#671): the level within 1-2 points of
  ATK HUB (`08 72 00 05 00 07 01 2d ..` = 45 %), and charging on the cable
  (`08 72 00 05 00 0f 01 01 ..`), shown at the next poll.
- **8K Nano, `373b:1178`.** Usage `ff10:0001`; feature report 0 carries
  `00 82`, the reply is an input report starting `82`, byte 9 is the link
  state (0 = no mouse), byte 8 is `bit 7 = charging`, `bits 0..6 = percent`.
- **Mercury I / M1, `373b:107c`.** Usage `ff22:0001` feature mailbox,
  `aa 01` hello, then memory reads at `0100fe94` (expected `0100fe5c`) and
  `0100fe78` (capacity). No charging state is exposed.
- **Z87, `373b:1012`.** Usage `ff1c:0092`, exact product string
  `ATK Z87 Dongle`; request `04 <seq le> 1a ...`, reply byte 8 = percent and
  byte 9 = 1 or 2 for charging. A `ff` command byte means the keyboard sleeps.
  Source: BatteryHub `src/drivers/atk_bitmouse.cpp`, `atk_mercury.cpp`,
  `atk_keyboard.cpp`.
- **A98 Pro receiver, `373b:1152`.** Interface 3, usage `ff60:0061`, 33-byte
  output report `00 02 96 24 00 ..`; the reply is `02 96 24 <percent> <state>`,
  where state 0 = on battery. A level of 0 (an echoed request) or above 100 is
  refused. An idle keyboard answered after up to 0.96 s here, so the read waits
  2 s. A silent receiver keeps the last level greyed as asleep for up to
  30 minutes. Request, reply and level come from an owner's USB capture of ATK
  HUB and its replay on the same receiver id, in
  [ferloom/Wireless-Device-Battery-Monitor #581](https://github.com/ferloom/Wireless-Device-Battery-Monitor/issues/581)
  (`02 96 24 4f` = 79 %). The charging byte comes from MoFeng2223/BrimDeck
  `src/BrimDeck.Core/Brands/AtkOfficial.cs` @5b2deaef (Apache-2.0, facts only)
  and was checked on hardware here: it was set with the cable connected and 0
  again without it. The level is read on hardware too (`02 96 24 5f 00` = 95 %). These hardware checks
  cover `373B:1152` only. The `373B:1151` id of the
  [SONiX table](#sonix-keyboard-dongles) is a different USB id with its own
  request and is unchanged: it reads the level only (no charging) and is not
  confirmed on hardware.

### Keychron additions

- **4K Link receiver, `3434:d038`.** Usage `ff0a:0001`, request
  `41 00 81 01` with the Launcher checksum; level is reply byte 6 and state
  byte 5: 1 or 3 = charging, 2 = full (shown as charging and full), anything
  else = on battery. Until this mapping, any nonzero state counted as charging
  and full was never shown. A first `01` query whose tag is `3434`/`362d`
  means the 8K Nordic layout and is not asked for the battery on this id.
  State mapping: OpenMouse-Project/mouse-protocol
  `src/drivers/keychron/mouse-4k-hid.ts` @fbb6b751 (AGPL-3.0, facts only),
  decoded from Keychron Launcher, not hardware-tested there.
- **8K Nordic (nRF54L) mice: Ultra-Link 8K receivers `3434:d05b` / `d078`,
  G3 Air `3434:d077` and LM7 Air `3434:2801` on their cable.** Same `ff0a:0001`
  collection and 64-byte framing as the 4K receiver (byte 0 command, byte 2
  `80 | payload length`, byte 3 sub-command, byte 63 = `a1` minus the sum of
  the others; `40` added to byte 0 routes a command through the receiver and
  comes back in the reply). The receiver answers the unrouted `01 00 81 01`
  itself: bytes 6-7 carry `3434` or `362d` (Lemokey) when a Nordic mouse is
  paired, bytes 8-9 that mouse's product id (`d077` G3 Air, `2801` LM7 Air;
  another id is shown as "Keychron 8K mouse"). Any other tag gets no battery
  request. The battery is the routed status `41 00 81 01`, sent again up to
  three times while unanswered (0.5 s each); the reply must echo `41`. On the
  cable the mouse answers the unrouted `01 00 81 01` once. Status bytes:
  10 = state (1 charging, 2 full, 3 none), 11 = percent; a level outside
  1-100 is no reading. Each receiver or cable collection keeps its own icon.
  Source: OpenMouse-Project/mouse-protocol `src/keychron/index.ts` and
  `src/drivers/keychron/mouse-8k-nordic-hid.ts` @fbb6b751 (AGPL-3.0, facts
  only), decoded from Keychron Launcher; neither pairing is confirmed on
  hardware there, nor in Halo.
- **More 8K-protocol receivers: TurboLink 8K `3434:d05a`, "Keychron Receiver"
  `3434:d027`, CANDYSIGN Link `3434:d024`.** Read exactly like the Ultra-Link 8K
  (`b3 06` on `ffc1:0001`, level in bits 0-6 of byte 20, bit 7 charging),
  each receiver under its own key. Ids and names from Keychron Launcher's
  receiver list as recorded in OpenMouse-Project/mouse-protocol
  `src/keychron/index.ts` @fbb6b751 (AGPL-3.0, facts only), whose 8K driver
  (`src/drivers/keychron/mouse-8k-hid.ts`) reads any Keychron `ffc1:0001`
  collection this way. That these three receivers publish `ffc1:0001` is
  inferred there; none is hardware-tested there or in Halo. So they are asked
  on `ffc1:0001` only, on whichever interface it sits: unlike the older ids
  above, they get no fallback to another vendor collection on interface 4, and
  a receiver without `ffc1:0001` is not opened.
- **1K Link receivers, `3434:d030` / `d031`.** Usage page `008c`, feature
  report `51` command `06`; reply bytes 4..5 are `3434`, 6..7 the mouse pid,
  11 the level and 12 the charging flag.
- **K5 Max, `3434:0a50`**, on the D030 receiver or its cable, and **Q6 Ultra
  8K, `3434:1260`**, on the D028 receiver or its cable: `ff60:0061`, 33-byte
  raw reports. `b2` lists the receiver slots; then `a4` (K5) returns level at
  byte 1 and state at byte 4, or `a7 31` (Q6) returns level at byte 2 and
  charging at byte 3. The first A4 may be lost while the link wakes, so it is
  retried once.
- **Link-KM mouse, `3434:d029`**, uses the existing `b3 06` Ultra-Link path.
  Source: BatteryHub `src/drivers/keychron.cpp`.

## Ported BatteryHub families (second batch)

These readers are clean-room ports of BatteryHub 1.1.1 (GPL-3.0-or-later), using
its driver notes as protocol references only. Halo has not seen any of these
models on hardware, so charging transitions remain unconfirmed.

### Zebronics

The CompX receiver exposes `ff02:0002`. Read-only GET_FEATURE for report id
`06` returns an 8-byte report whose level is byte 5:

    06 00 02 00 <rolling> <percent> <constant> <constant>

Bytes 1..3 and 6..7 stayed constant in the BatteryHub capture, including with
the battery removed; the receiver answers from cached state. The mouse is
battery-only, so `charging_known` is false.

### Semico

Attack Shark X98 and AJAZZ AK820 Max Plus use interface 0, usage `ff02:0002`,
65-byte reports, and the `AA 55 CC 33` status command `0x0e`:

    request  00 AA 55 CC 33 0E 00 ...
    reply    AA 55 CC 33 0E <percent> <state>

State 0 is offline; 1..3 is online. The state is 1 both on battery and while
charging on the X98, so charging is not inferred from it. The dongle is
`8fff`; the X98 cable is `a034` and the AK820 Max Plus cable is `a036`.

Charging comes from the cable instead: the cable ids only enumerate while the
keyboard is cabled to this PC, which powers it, so Halo shows it charging then
(also when it answers over the receiver in 2.4 GHz mode). Without the cable the
charger state is unknown and alerts stay suppressed. An offline or silent
keyboard keeps its last reading greyed for up to 30 minutes.

### CROCIRIS

The receiver's `ff0a:0001` collection takes one read-only status request:

    request  00 AA 12 00 00 ...
    reply    55 12 02 00 <charging> <percent> <full> ...

Only `charging` (0/1) and the 1..100 level are used. A zero level while the
mouse sleeps is skipped, and the previous reading is kept dimmed for up to
300 seconds. The `full` byte is not published because Halo's `DeviceStatus`
has no separate full flag.

### Scyrox

The `ff00:0002` collection on interface 2 has 64-byte reports. The read-only
profile request is `[08][01][00...][09]`. The receiver streams one `08 01`
frame per profile, plus axis frames `23`/`25`; the active profile frame has
`[3] != 0`, `[4] == [5]`, a DPI-stage count of 1..5 at `[7]`, no error at
`[62]`, and the battery level at `[20]`. A frame with `[3] == 0` ends the
stream. No charging field is confirmed, so it is marked unknown.

## Ported BatteryHub families (third batch)

These are clean-room ports of BatteryHub 1.1.1 (GPL-3.0-or-later), using its
driver notes as protocol references only. Halo has not seen these models on
hardware, so charging transitions remain unconfirmed.

### Niceboy

The MW400 receiver (`248a:fa02`) exposes interface 0, usage `0001:0000`, with
33-byte input/output reports. Send `05 24 fa 48` and accept a report whose
`[0] = 05`, `[2] = fa`, `[3] = 48`:

    05 .. FA 48 <lo> <hi> <charging> ...

`raw = lo | hi << 8`, `millivolts = raw * 990 / 240`. The vendor app maps that
voltage to 10 % steps: 4200 mV = 100 %, 4100 = 90 %, 4000 = 80 %, 3900 = 70 %,
3800 = 60 %, 3700 = 50 %, 3500 = 40 %, 3400 = 30 %, 3200 = 20 %, otherwise 10 %.
If `lo`, `hi` and `charging` are all zero the receiver answered but the mouse is
asleep or off; the last reading then stays greyed for up to 30 minutes.
Source: BatteryHub `src/drivers/niceboy.cpp`.

### Press Play

The ICARUS V2 (`7768:6434`) uses usage `ffb2:0001` with 64-byte reports. Send a
64-byte output report beginning `06 05`; a valid reply begins `06 05 26` and
carries the level at byte 13. This protocol has no charging field, so
`charging_known` is false. Only `6434` is claimed; the AJAZZ AJ159NL P on
`7768:6425` uses a different exchange. Source: BatteryHub
`src/drivers/pressplay_icarus.cpp`.

### EVGA

The X20 receiver `3842:2402` and cable `3842:2420` expose interface 2,
`ffff:0000`, as a feature-report-only collection. The request is a 65-byte
feature report 0: `00 00 00 <link> 02 00 83 ...`, with link `00` on the cable
and `02` on the receiver. The reply is `00 <status> 00 <link> 02 00 83
<charging> <percent> ...`. Status `A0` means not ready: repeat SET_FEATURE and
GET_FEATURE until the 2 s deadline. `A1` is a valid reading; `A3` is rejected;
`A4` means no mouse on the wireless link. The cable is queried first, because
the receiver answers `A4` while the mouse is on its cable. With no reading on
either link the last one stays greyed for up to 30 minutes. Source: BatteryHub
`src/drivers/evga.cpp` and `evga_protocol.h`, from EVGA Unleash captures and
OpenRGB.

### Piao

The PIAO receiver (`372e:1014`) and wired ids (`1015`, `1028`, `1056`) use
usage `ff00:0001` with 64-byte feature reports. The frame is:

    request  03 <sum> 50 00 00 <cmd> <sub> ...
    reply    03 50 00 <len> 00 <echo> <data...>

`sum` is the low byte of the sum of bytes 1..63. For the receiver, a read-only
online check `47 00` must return a nonzero first data byte; then `4f 81` returns
a battery byte where bit 7 is charging and bits 0..6 are the level. A sleeping
mouse may need the link poke and up to six 120 ms retries; while it sleeps the
last reading stays greyed for up to 10 minutes. Only the four listed PIDs are
claimed. Source: BatteryHub `src/drivers/piao.cpp`.

Windows returns only the bytes the mouse sends. A `1014` receiver and a `1015`
cable answered with 12-byte replies, for example `03 50 00 0b 00 01 e4 21 07 01
90 65` to `4f 81` (100 %, charging). Their length byte (`0b`) counts from byte 1
and runs past the end of the reply, so the data is cut to the bytes received;
at least one data byte must be there. While the mouse is asleep the receiver
answers with the 5-byte frame `03 00 02 00 00`, which is ignored.

**Confirmed on hardware** in [#659](https://github.com/HeyOkay/HaloBattery/issues/659)
with an IPI Float 88 8K: on the receiver (`1014`) the level matched IPI's web
driver (97 % and 97 %), and on the cable (`1015`) the icon showed charging. The
other wired ids, `1028` and `1056`, have no hardware confirmation.

## Ported BatteryHub mice (1.1.4)

These are clean-room ports of BatteryHub 1.1.4 (krisgfx9/Wireless-Device-Battery-Monitor
at commit `1f964ae1`, GPL-3.0), using its driver code, notes and tests as protocol
references only; no BatteryHub code or comments were copied. Halo has not tested any
of these devices on hardware; whether BatteryHub reports a hardware test is noted
for each one. All requests are reads; nothing that changes a device setting is sent.

### CompX-layout receivers and cables (BatteryHub 1.1.4)

These answer the CompX `08 04` power frame on the interface-1 `FF02:0002`
collection (17-byte report 8, `0x55`-sum checksum), handled by the
[Pulsar / CompX reader](#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max):

- Chimera V2 receiver `3554:f512` (`src/drivers/chimera.cpp`; BatteryHub
  hardware-tested from a device dump with `FF02:0002` 17/17/0).
- VXE Dragonfly R1 receiver `3554:f58e` (`kysona.cpp`, from BatteryHub issue #69;
  untested there).
- VXE R1 Pro on its cable `373b:1272` (`kysona.cpp` R1 links, from a user's device
  dump). It reports under the `3554:f58a` receiver's entry, like the R1 Pro Max
  cable.
- HECATE G5M PRO dongle `35bb:d3fb` (`kysona.cpp`, from HECATE Connect's
  configuration; BatteryHub hardware-tested).
- HATOR Quasar 3 PRO / Ultra / Ultima `379a:3328` / `0cec` / `3319` (`kysona.cpp`;
  untested there). The other `379a` ids are Rongyuan receivers and keyboards and
  are not opened.
- IO (Red Square) Aurora Pro / Ergo Pro 8K receiver `3554:fb40` (`kysona.cpp`
  IsIoMouseFb40). The id is shared with BY keyboard receivers, so a frame is sent
  only when interface 1 has `FF02:0002` with 17-byte input and output reports and
  an `FF04:0002` collection with only an 8-byte feature report. Unknown report
  lengths never match. It is named Aurora Pro when the product string says so.
- VGN "Da" family 2.4 GHz receivers (`vgn_table.inc` and `vgn_protocol.cpp`, from
  VGN VHUB's device list): `3554:f503`, `f50b`, `fb3e`, `fb49`, `fb4a`, `fb4b`,
  `fb50`, `fb52`, `fb54`, `fb56`, `fb58` and `391d:102d`, `1039`, `1a05`, `1a1a`,
  `1a2f`, `1a30`, `1a31`, `1a32`. Their request (report 8, command 04) and reply
  (level byte 6, charging byte 7, millivolts bytes 8-9) are the CompX power frame;
  BatteryHub's test frame `08 04 00 00 00 00 57 00 0F 8C` decodes to 87 %. Halo
  keeps the CompX checksum check. VGN's notes say these mice report nothing over
  the cable, so the cable ids are not listed. Untested there.

Attack Shark R11 Ultra on its USB cable `3554:fb43` (`kysona.cpp` IsR11Ultra,
BatteryHub PR #3297): the same CompX query as the `fb44` receiver, asked first and
reported under the receiver's entry. If the cable does not answer, the receiver
is asked.

### VXE R1 NK cable (BatteryHub 1.1.4)

The VXE R1 NK on its USB-C cable `373b:124c` (`src/drivers/atk_bitmouse.cpp`,
BatteryHub PR #100) answers the NANO dongle's NearLink frames on `FF05:0001`
(64-byte output report 08, `[08][sum][72][02][00][01][cmd][01]`; command `07` =
level, `0F` = charging; reply `[08][72][status][seq][00][cmd][01][value]`). It is
asked first and reports under the `373b:1216` dongle's entry. OpenMouse's capture of
the same cable uses target `00`; see [the BITMOUSE disagreements](#atk-and-vxe-nearlink-bitmouse-ids-openmouse).

### ATK HUB catalog mice on the CompX frame (OpenMouse)

Source: OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only): `src/drivers/atk/device-catalog.generated.ts` (ATK HUB's mouse list, from
`hub.atk.pro` 3.2.27 and `v3-hub.atk.store`), `src/drivers/atk/hid.ts` (`AtkHidClient.isSupported`,
`readBattery`) and `docs/atk-testing.md`. Their ATK driver asks every vendor `373B` device that has an
`FF02:0002` collection with the same request we already send to the ATK receivers in the CompX table:
output report `08`, 16 bytes plus the id, command `04`, `0x55` checksum in the last byte; the reply
carries the level in byte 6 and the charging flag in byte 7 (bytes after the declared length in byte 5
are padding). `docs/atk-testing.md` records it on hardware on two cables that HUB lists on `FF04:0002`:
the X1 Pro Max (`373B:1017`, `08 04 00 00 00 02 2d 01 0f 06 ..` = 45 %, charging; its 8K receiver
reported discharging) and the A9 Plus NK (`373B:1115`, `08 04 00 00 00 02 64 01 ..` = 100 %, charging),
both answering on a separate `FF02:0002` collection. The A9 Plus NK cable also exposes a second
`FF02:0002` collection with a 19-byte report `13`, which is not this channel. Those two cables and
`103F`, `11E4`, `128E` are left to another open change that adds them to the CompX table.

Halo reads the 126 ids below (`PulsarProvider.AtkHubPids`, the HUB catalog's names), all listed by HUB
on `FF04:0002` like the two tested cables. None is tested: each is asked only on the one `FF02:0002`
collection whose output report is exactly 17 bytes; with none, two, or an unknown length nothing is
sent, and there is no fallback to another collection. The catalog does not say which id is a cable and
which a receiver, so every id keeps its own icon and none is folded into another, except `12FF`, which
shows on the 8K NANO dongle's icon only on the observed handoff from an `11FE` dongle, display only (see
[CompX mice from BatteryTray](#compx-mice-from-batterytray)).

| Id | Name |
| --- | --- |
| `1014` | ATK F1 PRO |
| `1015` | ATK F1 PRO MAX |
| `1016` | ATK X1 PRO |
| `1018` | ATK Z1 PRO |
| `1019` | ATK Z1 PRO MAX |
| `102E` | ATK F1 Ultimate |
| `102F` | ATK X1 Ultra |
| `1030` | ATK FIERCE X |
| `103C` | ATK F1 Ultra |
| `103D` | ATK X1 Ultimate |
| `103E` | ATK MAD R MAJOR |
| `1045` | ATK F1 EXTREME |
| `104A` | ATK Z1 Ultra |
| `104C` | ATK MAD R MAJOR+ |
| `105B` | ATK F1 LEVIATAN |
| `1065` | VXE R1 NK |
| `1066` | VXE R1 NK |
| `1084` | VXE R1S+ |
| `1086` | ATK U2 MINI |
| `1087` | ATK U2 Ultimate |
| `10AC` | ATK U2 Ultra |
| `10C7` | VXE R1 NK |
| `10C8` | VXE R1 NK |
| `10E9` | ATK X1 EXTREME |
| `10FD` | ATK Y9 PRO MAX |
| `1106` | ATK X1 S NK |
| `1107` | ATK X1 SE NK |
| `110D` | ATK U2 Plus NK |
| `110E` | ATK U2 NK |
| `1116` | ATK A9 NK |
| `1117` | ATK A9 Pro Max |
| `1119` | ATK A9 Ultra |
| `1135` | ATK A9 SE NK |
| `113E` | ATK X1 Lite |
| `113F` | ATK X1E |
| `1149` | ATK U2 SE NK |
| `114A` | ATK DRAGONFLY F1 V2 Plus NK |
| `114B` | ATK DRAGONFLY F1 V2 NK |
| `114C` | ATK DRAGONFLY F1 V2 SE NK |
| `1157` | ATK A9 |
| `1158` | ATK U2 Pro Max |
| `115B` | ATK Y9 Plus NK |
| `115C` | ATK Y9 NK |
| `115D` | ATK Y9 SE NK |
| `11A0` | ATK A9 X |
| `11A6` | ATK Duckbill Ultra |
| `11AA` | ATK U2 |
| `11AB` | ATK DRAGONFLY F1 V2 PRO MAX |
| `11CC` | ATK ZERO EX |
| `11CF` | ATK Y9 Ultimate |
| `11D2` | VXE R1 Ultra |
| `11DD` | ATK A9 Ultra Max 2.0 |
| `11E3` | ATK F1 EXTREME 2.0 |
| `11E5` | ATK X1 EXTREME 2.0 |
| `11E7` | ATK X1 Ultimate 2.0 |
| `11EC` | ATK X1 Ultra Max 2.0 |
| `11ED` | ATK F1 Ultra Max 2.0 |
| `11F0` | ATK F1 LEVIATAN 2.0 |
| `11F2` | ATK A9 Ultra Max 2.0 Tri-Mode |
| `11F3` | ATK A9 NB ULTRA |
| `11F5` | ATK U2 Ultimate 2.0 |
| `11F6` | ATK U2 Mini 2.0 |
| `11F7` | ATK U2 Ultra Max 2.0 |
| `11F9` | VXE R1 Ultra |
| `1201` | ATK Z1 Ultimate 2.0 |
| `120A` | ATK A9 Air |
| `120B` | ATK X1 EXTREME GT |
| `120D` | ATK Ghost EXTREME |
| `120E` | ATK Ghost Ultimate |
| `121F` | VXE R1 S NK |
| `1230` | ATK Duckbill EXTREME |
| `1245` | ATK A9 NB |
| `1248` | VXE X3 |
| `1249` | VXE X3 Pro |
| `124A` | VXE X3 Turbo |
| `124E` | ATK ZERO |
| `1256` | ATK A9 Mini |
| `125A` | ATK A9 Mini |
| `1266` | ATK X EXTREME |
| `1269` | ATK A9 Mini + |
| `126C` | ATK U2 Plus NK |
| `126D` | ATK U2 Pro Max |
| `126E` | ATK F1 Ultra Max 2.0 |
| `126F` | ATK A9 Ultra Max 2.0 |
| `1270` | ATK A9 Ultra Max 2.0 Tri-Mode |
| `1271` | VXE R1 |
| `1274` | ATK X1 Ultra Max 2.0 |
| `127C` | ATK X1 Air + |
| `127E` | ATK A9 Ultimate + |
| `127F` | ATK A9 Air + |
| `1285` | ATK X1 EXTREME 2.0 + |
| `1286` | ATK X1 Ultimate 2.0 + |
| `1289` | ATK ZERO EX + |
| `128A` | ATK Ghost EXTREME + |
| `128B` | ATK Ghost Ultimate + |
| `128C` | ATK U2 Ultimate 2.0 + |
| `128D` | ATK U2 Mini 2.0 + |
| `1292` | ATK A9 Ultimate + |
| `1293` | ATK A9 Air + |
| `1296` | ATK PHANTOM ULTIMATE |
| `129C` | ATK F1 Ultimate 2.0 + |
| `12A2` | ATK X1 Air + |
| `12A8` | ATK F1 V3 ULTIMATE + |
| `12A9` | ATK F1 V3 ULTIMATE + |
| `12AB` | ATK A9 NB ULTRA + |
| `12B0` | ATK Z1 Ultimate 2.0 + |
| `12B3` | ATK A9 Ultimate Silent |
| `12B4` | ATK X1 Ultimate 2.0 Silent |
| `12BF` | VXE R1SE+ Silent |
| `12C6` | ATK A9 Wireless Charging |
| `12D7` | ATK Flow 7 |
| `12F7` | ATK mouse |
| `12F9` | ATK mouse |
| `12FA` | ATK F1 V3 ULTIMATE |
| `12FB` | ATK mouse |
| `12FF` | ATK X1 Ultra Max 2.0 |
| `1316` | ATK mouse |
| `131A` | ATK X1 S NK |
| `132A` | ATK F1 V3 PIKACHU Edition |
| `132B` | ATK MAD R |
| `133B` | ATK A9 Mini SPRIGATITO Edition |
| `1340` | ATK A9 MAG |
| `1341` | ATK X1 MAG |
| `1358` | VXE R1SE+ |
| `1359` | VXE R1SE+ Silent |
| `1363` | ATK mouse |

Left out on purpose: `10E7` VXE V3 NK, `10E8` VXE V3 PRO NK and `129B` ATK F1 V3 EXTREME + (HUB sets
`noShowPower`); `10D8`, `10EC`, `112D`, `112E`, `1175` (HUB page `FF10`, the 8K Nano's Holtek channel),
`1156`, `11B5` (`FFB2`, a NearLink channel), `1147` (`FFA0`), `1282` ATK Duckbill ELITE (`FF02` but a
Waizowl controller), `1319` VXE R1 SE+ (`FF05`) and `12F5` (no page). OpenMouse claims some of them
through its vendor-wide `FF02:0002` match, but nothing there shows the frame on those channels. Halo
keeps per-id tables for vendor `373B` instead of that vendor-wide match, since other `373B` boards
take firmware writes.

### ATK and VXE NearLink (BITMOUSE) ids (OpenMouse)

Source: OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only): `src/bitmouse/index.ts` (`BITMOUSE_PRODUCTS`, from ATK HUB's BITMOUSE filter list,
and the frame layout), `src/drivers/atk/bitmouse-hid.ts` (target choice, `readStatus`) and
`docs/vxe-r1-nk-testing.md` with `captures/vxe-r1-nk/`. The same 64-byte frames as the
[NK NANO dongle](#atk-zero-8k-nano-mercury-and-z87) on `FF05:0001`: command `07` is the level and
command `0F` the charging state (`1` = charging). The source addresses a mouse on its own cable on
target `0` and a mouse behind a receiver on target `1`; its VXE R1 NK cable capture shows target 0
(`08 7c 72 02 00 00 07 01` answered `.. 07 01 58` = 88 %, then `0f` answered `01`, charging) and the
receiver capture target 1 (87 %, not charging). Halo reads the 96 ids below (`BitMouseProtocol.Pids`);
none is tested here. The source tested the ATK ZERO, the VXE R1 NK and the A9 Plus 2.0+ cable `1263`.

Generic receivers, shared by several mice (neutral names, target 1, like `1216`):

| Id | Name |
| --- | --- |
| `1290` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-M1") |
| `1291` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-M1") |
| `12AF` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-L") |
| `12CD` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-M1") |
| `12D1` | ATK VXE mouse (8K TOWER receiver) (HUB: "Wireless mouse -8K TOWER dongle") |
| `12EA` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-G") |
| `1302` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-O") |
| `1315` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-M1") |
| `1332` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-G") |
| `133E` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-A1") |
| `133F` | ATK VXE NK mouse (NANO receiver) (HUB: "NK mouse NANO dongle") |
| `1346` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-M2") |
| `1347` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-M1") |
| `1348` | ATK VXE mouse (8K NANO receiver) (HUB: "Wireless mouse 8k NANO dongle-M1") |
| `134B` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle") |
| `1375` | ATK VXE mouse (8K receiver) (HUB: "Wireless mouse 8k dongle-O") |

Mice on their own USB cable (`BitMouseProtocol.CableTargetZero`, asked on target 0):

| Id | Name |
| --- | --- |
| `11DB` | ATK A9 Pro Max 2.0 NK (wired) |
| `1211` | ATK A9 Ultimate 3.0 (wired) |
| `1213` | VXE V3 NK (wired) |
| `1214` | VXE V3 PRO NK (wired) |
| `1215` | VXE V3 Plus (wired) |
| `1222` | ATK A9 SE NK (wired) |
| `1223` | ATK A9 2.0 NK (wired) |
| `1224` | ATK A9 Plus NK (wired) |
| `123A` | ATK Ghost Ultimate (wired) |
| `124D` | VXE R1 S NK (wired) |
| `1251` | ATK A9 Mini + (wired) |
| `1263` | ATK A9 Plus 2.0+ (wired) |
| `1264` | ATK A9 Pro Max 2.0 NK (wired) |
| `1268` | ATK A9 Mini (wired) |
| `127B` | VXE V3 PRO Max (wired) |
| `1287` | ATK A9 Ultimate + (wired) |
| `1288` | ATK A9 Air + (wired) |
| `128F` | ATK A9 ULTRA MAX 2.0 + (wired) |
| `1299` | ATK X1 SE Nearlink (wired) |
| `129A` | VXE R1 PRO MAX 2.0 NK (wired) |
| `129E` | ATK ZERO + (wired) |
| `12A3` | ATK mouse (wired) |
| `12B1` | VXE R2 SE NK (wired) |
| `12CE` | ATK PHANTOM ULTIMATE (wired) |
| `12D0` | ATK A9 NB ULTRA (wired) |
| `12D2` | VXE V3 NK (wired) |
| `12D8` | ATK mouse (wired) |
| `12D9` | ATK X1 ULTIMATE 2.0+ (wired) |
| `12DC` | VXE R1 SE+ (wired) |
| `12DE` | ATK X1 Ultra Max 2.0 + Tri-Mode (wired) |
| `12E1` | ATK mouse (wired) |
| `12E3` | ATK U2 Plus NK (wired) |
| `12EC` | ATK X1 Air+ (wired) |
| `12F1` | ATK A9 Ultimate + (wired) |
| `1300` | ATK A9 Plus NK (wired) |
| `1301` | ATK A9 Pro Max 2.0 NK (wired) |
| `1304` | ATK F1 V3 ULTIMATE+ (wired) |
| `1305` | ATK A9 3.0 NK (wired) |
| `1306` | VXE V3 PRO NK (wired) |
| `1307` | ATK F1 V3 ULTRA MAX (wired) |
| `1308` | ATK F1 V3 ULTIMATE+ (wired) |
| `130B` | ATK mouse (wired) |
| `130E` | ATK X1 SE NK (wired) |
| `130F` | ATK A9 SE 3.0 NK (wired) |
| `1310` | VXE R1 S NK (wired) |
| `1311` | VXE R1 NK (wired) |
| `1312` | ATK PHANTOM ULTIMATE (wired) |
| `1314` | ATK A9 Ultimate (wired) |
| `1324` | ATK mouse (wired) |
| `1325` | ATK mouse (wired) |
| `1326` | ATK mouse (wired) |
| `1331` | ATK ZERO + GENGAR EDITION (wired) |
| `1337` | ATK A9 Plus 3.0 NK (wired) |
| `1338` | ATK A9 Pro Max 3.0 NK (wired) |
| `133C` | ATK mouse (wired) |
| `133D` | ATK mouse (wired) |
| `1343` | ATK A9 Air (wired) |
| `1344` | ATK F1 V3 ULTIMATE (wired) |
| `1345` | ATK F1 V3 ULTIMATE+ (wired) |
| `134C` | ATK mouse (wired) |
| `134D` | ATK A9 SE 3.0 NK (wired) |
| `134E` | ATK A9 3.0 NK (wired) |
| `134F` | ATK A9 Plus 3.0 NK (wired) |
| `1350` | ATK A9 Pro Max 3.0 NK (wired) |
| `1357` | ATK mouse (wired) |
| `135A` | ATK mouse (wired) |
| `135B` | VXE R1 S NK (wired) |
| `135C` | VXE R1 NK (wired) |
| `135D` | VXE V3 NK (wired) |
| `135E` | ATK mouse (wired) |
| `1366` | VXE V3 Silent NK (wired) |
| `1367` | VXE V3 Pro Silent NK (wired) |
| `1368` | VXE R1 SE+ (wired) |
| `1369` | ATK mouse (wired) |
| `1371` | ATK mouse (wired) |
| `1372` | ATK mouse (wired) |
| `1374` | ATK mouse (wired) |
| `1376` | ATK X1 V3 SE NK (wired) |
| `137E` | ATK PHANTOM ULTIMATE (wired) |
| `1385` | ATK mouse (wired) |

Every id keeps its own icon: the receivers carry other mice too, so a cable is never folded into one.

Where the sources disagree (kept as shipped, since none of these is confirmed on our side):

- **VXE R1 NK cable `124C`.** OpenMouse addresses it on target 0 (its capture above); BatteryHub's
  `atk_bitmouse.cpp` (PR #100), which our port follows, sends target 1. Halo keeps target 1 for `124C`
  and uses target 0 only for the cables added from OpenMouse. If a `124C` owner sees no level or a stale
  one on the cable, switching it to target 0 is the documented alternative.
- **ATK ZERO cable charging.** Our ZERO cable read asks command `0F` and treats `02` as charging (from
  the Python port of BatteryHub). OpenMouse treats `0F` = `1` as charging for every BITMOUSE mouse, ZERO
  included, but has no ZERO charging capture; BatteryHub and Fan4Metal/mouse_tray (no licence, facts
  only) ask command `08` instead, which answers `02` on the cable and `00` off it. So our command and
  value come from different sources and may never show charging on the ZERO cable. Nothing is changed
  without a ZERO capture.

### WLmouse Beast X 8K, Beast X Pro and Beast X Mini (BatteryHub 1.1.4)

From `src/drivers/wlmouse.cpp` (model table from WLmouse's
`gm.wlmouse.gg/Config/env-models.json`): the
[WLmouse 0x83 feature query](#wlmouse-beast-x-and-beast-x-mini-pro) on `ffff:0000`
(65-byte feature report 0, reply `[a1 .. 02 .. 83 <charging> <percent>]`) for the
Beast X 8K (`36a7:a883` receiver, `a884` cable), Beast X Pro (`a870` / `a871`),
Beast X Mini (`a885` / `a886`), Beast X Mini Pro cable `a869`, Sword X 8K cable
`a879` and the Beast Miao `a866` / `a867` ([below](#wlmouse-beast-miao)). A cable that answers wins over its
receiver. BatteryHub notes the Beast X 8K receiver as verified, the Beast X Mini
Pro cable as tested by an owner (BatteryHub issue #342) and the Beast X Pro cable as
seen charging; the others are untested there.

### WLmouse Beast Miao

**Connection:** 8K receiver `36a7:a866` ("WLMOUSE MIAO 8K RECEIVER"), cable `36a7:a867`
("WLMOUSE MIAO"), each on the vendor collection `ffff:0000` of interface 2. WL MOUSE HUB's
model table (`gm.wlmouse.gg/Config/env-models.json`, entry `BEAST MIAO`: `PIDWireless4K8K`
`A866`, `PIDWired` `A867`) names the model; the ids came from BatteryHub's table above as
unnamed ones.

The same [0x83 feature query](#wlmouse-beast-x-and-beast-x-mini-pro) as the other WLmouse
mice. Halo 1.17 asked every WLmouse receiver; 1.18 limited the query to listed ids, and these
two weren't listed until 2.1.0 added them, so 1.18-2.0.0 showed nothing.

**Confirmed on hardware** by its owner with the 2.1.0 pre-release
([#881](https://github.com/HeyOkay/HaloBattery/issues/881#issuecomment-7869237248)): on the
receiver the level was within 1 % of the WL MOUSE HUB web driver and then equal to it; on the
cable the icon showed charging within a minute or two. The Diagnostics taken on the cable show
`00 a1 00 02 02 00 83 01 4a` = 74 %, charging, from `a867`; the receiver's level rests on the
owner's message.

### G-Wolves HTX Mini Asym, Fenrir Max Asym and VUK Mini cables (BatteryHub 1.1.4)

From `src/drivers/glorious.cpp` G-Wolves tables (names from mouse.xyz's
`Config/env-models.json`): the cables `33e4:2619`, `1619` and `2119` join the
[shared G-Wolves 8K exchange](#g-wolves-warg-hts-plus-pro-htxu-lycan-fenrir-pro--asym-htx-mini)
on the 65-byte feature collection. Untested there.

### LAMZU Maya X V2 (BatteryHub 1.1.4)

From `src/drivers/lamzu.cpp` (ids from `lamzu.net/Config/env-models.json`): the
Maya X V2 receiver `373e:0016` and the Maya X's other receiver `373e:001d` take the
[Maya X feature query](#lamzu-maya-x). Untested there.

### Darmoshark M3 PRO (BatteryHub 1.1.4)

From `src/drivers/darmoshark.cpp` (frames from a USB capture of Darmoshark's
software; untested on hardware there). On the 65-byte `FF0A:0001` collection:

    receivers 1915:0725 / 0734   write 41 00 81 01 00 .. <sum>   reply 41 00 8C 01 00 <charging> <percent> .. <sum>
    cable     1915:072d          write 01 00 81 01 00 .. <sum>   reply 01 00 8C 01 00 <charging> <percent>

The 64 bytes of a receiver frame sum to `0xA1`; the cable reply has no checksum and
a zero level is rejected. The cable is asked first and both share one entry. A
silent mouse keeps its last level greyed for 300 seconds while a receiver or the
cable is plugged in.

### Finalmouse Starlight X (BatteryHub 1.1.4)

From `src/drivers/finalmouse.cpp` (protocol from Finalmouse's xpanel web app;
BatteryHub hardware-tested on a Starlight X dongle). Dongles `361d:0300` / `0301`,
usage page `FF00` collection (usage 1 tried first). Two GETs on output report 01,
`01 02 B9 00` (profile roster) and `01 02 E0 00` (wake / all), then the dongle
pushes a status burst on input report 02, `[02][2 + n][command][n][payload]`:
command 38 = `[percent][mV lo][mV hi]`, 37 = charging, 36 = link (0 = mouse off or
asleep), 5 = millivolts. The burst is read for up to one second, and for 150 ms
more once the percentage is in. Without a percentage the voltage goes through the
xpanel curve already used for the UltralightX. The mouse on its own cable
(`0310` / `0311`) is not covered by BatteryHub and is not opened.

### VGN Dragonfly Turbo (BatteryHub 1.1.4)

From `src/drivers/ajazz_aula_receivers.cpp` PollVgnTurbo (protocol from MyFinder's
`vgn_kc2.py`; untested on hardware there). Receivers `391d:1a20`, `1a21`, `1a22`,
`1a23`, `1a35`, `1a36`, `1a3b`, `1a3c`, `1a3e`, on the `FFC1:0001` collection with
64-byte input and output reports:

    write  B3 06 00 ...
    read   B4 06 .. [20]    bits 0-6 = percent, 0 = the mouse is asleep

The query is written only when the collection's input and output reports are
known to be 64 bytes: the opened handle's own sizes, else the sizes Windows reports
for the collection. A collection whose sizes are unknown or different gets nothing.
No charging state is known. An asleep or silent mouse keeps its last level greyed
for 300 seconds.

## Ported BatteryHub headsets

These readers are clean-room ports of BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor,
GPL-3.0) at commit `1f964ae1`. Only the protocol facts were taken from its drivers, tests and
README; no code was copied. Where BatteryHub's README marks a device as tested on hardware it
is noted below. Rows are Unverified unless a Halo user confirmed them, as noted per device. All
exchanges are read-only: nothing writes a device setting.

### ASTRO A50 X

The A50 X base station (`046d:0b0b`) speaks the A50 Gen 5 status exchange on interface 8,
collection `ff32:0074`, 64-byte reports: request `02 0c 03 00 06 0c`, reply
`02 0c <len> 00 06 <handle> <percent> .. <charging>`. It is one more group in
`Definitions/astro.json`. Source: BatteryHub `src/drivers/astro.cpp`; its README marks the
A50 X as tested.

**Confirmed on hardware** by its owner in
[#793](https://github.com/HeyOkay/HaloBattery/issues/793#issuecomment-7719073586): the level
matched G HUB (95 % in both; 100 % once while G HUB said 99 %), the icon showed charging with the
headset on the base station, and it kept updating with G HUB open. That station has no
`ffa0:0001` collection, so the Centurion transport (report `0x51`) that a HeadsetControl comment
attributes to the A50 X isn't involved. The A50 Gen 5 (`046d:0b1c`) is still unverified.

### SteelSeries Arctis Nova Pro additions

The Nova Pro Wireless base station `1038:225d` takes the existing Nova Pro `06 b0` exchange
(coarse 0-8 level). BatteryHub's README marks the battery reading tested and charging untested.
Source: BatteryHub `src/drivers/steelseries.cpp`.

The Arctis Nova Pro Omni GameHub (`1038:2290`) is read on the interface-3 `ffc0` collection:
a 64-byte output report `01 b0`, reply `01 b0 ..` with `[6]` the headset level (99 reads as
100), `[14] = 08` when the headset is linked and `[15]` = `01` off, `02` charging. An unlinked
or switched-off headset gives no status. BatteryHub also lists `2270` from a single source;
Halo does not read it. Source: BatteryHub `src/drivers/steelseries_elite.cpp`
(`PollSteelSeriesOmni`, after elegos/Linux-Arctis-Manager and HeadsetControl); untested there.

### Jabra Link 390 variant and Evolve3 75 cable

The Link 390 variant `0b0e:2e51` and the Evolve3 75 USB cable `0b0e:2548` carry GN Protocol on
`ff00:0005` (falling back to `ff00:0001`), report 05, 64 bytes. The query is the same as for
the Link 380 (`05 <dst> 00 <seq> 40|len <class> <op>`; battery class 12 op 02, name 02/00),
addressed to `04` (headset behind the dongle) on the Link 390 and to `08` (the headset itself)
on the cable. They are read in their own pass so the Link 380 / Link 390 exchanges recorded in
the golden corpus stay unchanged. Source: BatteryHub `src/drivers/jabra.cpp` and
`tests/jabra_driver_test.cpp`; its README marks the Evolve3 75 on a Link 390 (`2e51`) tested.

### Corsair Void wireless family

The rest of the Void / Void Pro / Void Elite / HS70 receivers (`1b1c:` `1b27`, `0a14`, `0a16`,
`0a17`, `0a1d`, `0a1a`, `1b2a`, `1b23`, `1b29`, `0a51`, `0a52`, `0a38`, `0a4f`, `0a2b`, `0a75`,
`0a56`) take the Void Elite exchange: `c9 64` on `ffc5:0001`, reply
`64 .. <level | mic bit 7> b1 <status>` (status 1-2 on battery, 4-5 charging, 0 offline gives
no status). The headset is named by its USB product string. Source: BatteryHub
`src/drivers/corsair.cpp` (`kVoidPids`), matching HeadsetControl `corsair_void_rich.hpp`;
untested there.

### Logitech G522 LIGHTSPEED and ASTRO A20 X

The G522 LIGHTSPEED (`046d:0b18`, interface 3) and ASTRO A20 X (`046d:0b35`, interface 5)
receivers use the Centurion bridge on `ffa0:0001` with the `50 23 <len> 00` frame prefix:
Root `getFeature(0003)` for the bridge index, then the bridged `getFeature(0104)` and battery
function 0, which answers `[level][..][state]` (state 1 or 2 charging, 3 charged). A
disconnected headset gives no status. Unlike the PRO X 2 path there is no fixed-request
fallback. Source: BatteryHub `src/drivers/logitech_centurion.cpp` (after HeadsetControl);
untested there.

**Confirmed on hardware** for the G522 by its owner in
[#763](https://github.com/HeyOkay/HaloBattery/issues/763): the level matched G HUB, charging
showed within a minute of plugging the cable in, and the reporter's G913 TKL, PRO X SUPERLIGHT 2
DEX and MX Vertical kept reading alongside it. The ASTRO A20 X is still unverified.

### Logitech G735

The G735 LIGHTSPEED dongle (`046d:0ad8`) has no classic HID++ collections. Centurion-style
HID++ 2.0 messages travel in vendor report `f2` (271 bytes each way) on `ff03:0001`:

    request  f2 01 05 1e fa 82 40 ce 00 00 00 20 00 00 00 00 | index | fn<<4 | 0b | params
    reply    f2 00 .. (16-byte header)                        | index | fn<<4 | 0b | data

Root `getFeature(0104)` gives the battery feature; its function 0 answers
`[level][next level][state]`, state 1 or 2 charging. Software id `0b` keeps the replies apart
from G HUB's. An HID++ error, silence or a level above 100 gives no status. Source: BatteryHub
`src/drivers/logitech_g735.cpp` (from a USB capture of G HUB); its README marks it tested.

### HyperX Cloud Stinger Core Wireless

Receivers `03f0:0a93`, `03f0:0a8e` (DTS), `03f0:0b93`, `0951:170b` and `0951:1713` are read
with feature report `ff` on `ff00:0001`. The connection request is
`ff 07 00 fd 04 00 00 02 82 03 05 29 0f 00 00 03 68 10 00 00` (byte 11 of the reply `01` =
headset on); the battery request is `ff 07 00 fd 04 0c f1 02 01 04 f0 0c`, reply
`ff 12 05 .. [9] state [11..12] millivolts` with state 03 on battery, 05 charging, 06 full.
Each request is sent once and the reply read up to ten times 20 ms apart, skipping the stale
`ff 01 00` replies the receivers return first. Millivolts map to a percentage through the
source's 10 %-step curves (one charging, one on battery), so the level is approximate. A
headset that is off gives no status. Source: BatteryHub `src/drivers/hyperx.cpp` (after
davidsantanaalves/HyperBatteryMonitor) and `tests/hyperx_stinger_driver_test.cpp`; its README
marks the DTS receiver and `0951:1713` tested.

### HyperX Cloud Stinger 2 Wireless

The receiver `03f0:0d93` takes the Cloud II Wireless request `06 ff bb <cmd>` on
`ff90:0303`: `01` link (`[4] = 01` linked), `02` level (`[7]`), `03` charge state (`[4]` 01
charging, 02 full). BatteryHub reports that bursts of queries knock the headset off its link,
so the limits are ported exactly: at most one round a minute, a receiver that appears while the
app runs is left alone for 15 seconds, and failed rounds back off 2, 4, 8, 16, then 30
minutes. Between rounds the last reading is shown; while backing off it is shown asleep for at
most 300 seconds after it was read. With two or more receivers plugged in, each physical
receiver (grouped by the device instance in its HID path) has its own limits and one
`ff90:0303` collection asked; the first receiver keeps the plain device key and the others
get their instance appended. Source: BatteryHub `src/drivers/hyperx.cpp` and
`hyperx_stinger2_gate.h`; untested there.

**Confirmed on hardware** by the [#751](https://github.com/HeyOkay/HaloBattery/issues/751)
owner with test build 1 (`b264fdb4`, [comment](https://github.com/HeyOkay/HaloBattery/issues/751#issuecomment-7847347177)):
the icon appeared with a level close to NGENUITY's, charging showed within a couple of
minutes of plugging the cable in, and the headset never dropped its link or cut out while
Halo ran. That build sent the same request, read the same bytes and had the same one round a
minute, 15-second settle and backoff for a single receiver. The per-receiver keys and limits
described above came later, after review, and were not part of it; one receiver keeps the
same plain key.

Keys follow the receiver's device instance for as long as the app runs. A receiver that was
given a suffixed key keeps it after the plain-key holder is unplugged, and the holder gets the
plain key back when it returns. The plain key moves to another instance only while no receiver
has been given a suffixed key, so a single receiver moved to another USB port (Windows gives
it a new instance) keeps its settings and history. Once a second receiver has been seen, the
plain key stays reserved for its holder until the app exits: a receiver attached while the
holder is unplugged gets its own suffixed key. The instance is the only identity the receiver
offers, so two limits remain. The holder moved to another port after a second receiver was
seen is treated as a new receiver and gets a suffixed key until the next start. After a
restart, the first receiver seen gets the plain key, whichever one held it before.

### HyperX ids on existing readers

- Cloud Flight for PlayStation `03f0:0c8c`: the Cloud II Wireless request on `ff90:0303`
  (BatteryHub device request, untested).
- Cloud Flight S `0951:16ea` / `16eb`: the Kingston Cloud II 62-byte frame on `ff13:0001`,
  without the report-6 pre-read only the Cloud II dongle needs (after HyperHeadset; untested).
- Cloud II Core Wireless `03f0:069f`: the Cloud II Core `66 <cmd>` exchange.
- Cloud Stinger 3 Wireless `03f0:03c6`: the Cloud III S `0c` exchange (BatteryHub notes a user
  confirmation in code; its README does not mark it tested).

Source for all four: BatteryHub `src/drivers/hyperx.cpp`.

### Razer Barracuda X Chroma

The `1532:0574` headset is read on interface 3, collection `ff14:0001`, 64-byte reports:
request `02 00 60 00 00 00 04 00 00 80 <cmd>` with the XOR of bytes 0..61 in byte 62, reply
`02 02 60 00 00 00 05 00 80 80 <cmd> 01 01 <value>` with the XOR of bytes 1..61 in byte 62.
`21` is the battery level, `2a` the charging flag. Every header byte and the checksum are
checked. Sources: BatteryHub `src/drivers/razer_headset.cpp` and
`tests/razer_barracuda_chroma_test.cpp` (untested in BatteryHub).

**Confirmed on hardware** in [#757](https://github.com/HeyOkay/HaloBattery/issues/757) by two
owners on the 2.4 GHz receiver, both with the USB-C cable used only for charging:

- a1171686-coder: a level was read (45%) and charging showed within about a minute of plugging
  in the cable. No side-by-side comparison with Razer Synapse.
- sebby-049: the level matched Razer Synapse and the charging icon showed with the cable in
  (no time given).

Both reported no audio problems while Halo read the headset.

### Razer BlackShark V3 cables, V2 Pro Xbox and Nari

- BlackShark V3 (`1532:0579`) and V3 Pro (`1532:0576`) on their USB cables take the V3
  receivers' exchange on `ff14:0001`.
- BlackShark V2 Pro for Xbox (`1532:0a49`) takes the same `PA` exchange as the 2023 V2 Pro
  receiver. **Confirmed on hardware** by the [#739](https://github.com/HeyOkay/HaloBattery/issues/739)
  reporter ([comment](https://github.com/HeyOkay/HaloBattery/issues/739#issuecomment-7771001173)):
  with the receiver's switch on USB, where it shows up as `1532:0a49` with the vendor collection
  `ff00:0001` on interface 3, the level matched Razer Synapse and charging showed within a minute
  of plugging the cable in. In Xbox mode the same receiver shows up as `1532:0a41`, which Halo
  has no reader for.
- Nari (`1532:051c`) takes the 2020 Avnera feature report `ff` on interface 5 only
  (request `ff 0a 00 fd 04 12 f1 02 05`), shown as an approximate level.

Source: BatteryHub `src/drivers/razer_headset.cpp`; none is marked tested there.

### Sony INZONE Buds

The INZONE Buds USB-C dongle (`054c:0ec2`) takes the INZONE HCI battery GET (event 04 to the
headset, address 41) as report 02 on the `ff04` collection. The reply payload holds three
`[status][percent]` pairs, left bud, right bud and case; percent `ff` means that bud is in the
case. The level shown is the lower of the buds that are out. With both buds in the case the
dongle does not answer and no status is shown. Charging is not reported. Source: BatteryHub
`src/drivers/sony_inzone.cpp` and `sony_inzone_protocol.h` (after HeadsetControl and the
inzone-buds-battery-tray projects); not marked tested there.

## Ported BatteryHub keyboards

Clean-room ports of BatteryHub 1.1.4 (krisgfx9/Wireless-Device-Battery-Monitor,
commit `1f964ae1`, GPL-3.0), used as a protocol reference only: no BatteryHub code
or comments were copied. Each section says what BatteryHub reports as tested on
hardware. **Halo has not tested any of these devices**; every row is Unverified
until an owner confirms it.

### SONiX keyboard dongles

**Connection:** the keyboard's own 2.4 GHz dongle, vendor collection
`FF60:0061` with 33-byte input and output reports (report id 0 + 32 bytes).
The dongle ids are BatteryHub's `kDongles` table in `src/drivers/sonix.cpp`
that no other Halo reader claims:

- interface 3: `0C45:FDFD` AJAZZ AK820 Pro
- interface 2: `342D:E489` EPOMAKER Galaxy100
- any interface: `342D:E479` EPOMAKER P75, `E485` Royal Kludge R75, `E4BC`
  Redragon Arlokks K742B, `E4C2` and `E4C5` M1 V5 VIA, `E407` WEIKAV Lucky65 V2,
  `E51A` NUT65, `E487` RK 2.4G Dongle, `E537` WEIKAV MAX102, `E49F` Spade65,
  `E471` EPOMAKER TIDE 75, `EA80` IO Custom 68; `388D:0003` Lofree Flow2;
  `0DB0:0CA0` MSI FORGE TKL W FRIEREN EDITION, `0DB0:8A8F` MSI FORGE GK600 TKL
  WIRELESS; `36B0:30BD` Essential75, `3122` CIDOO QK104 PRO, `3035` CIDOO QK61,
  `3005` Linky87, `2003` "wireless 2.4G Dongle"; `19F5:3245` NuPhy Air75 V2,
  `32F5` NuPhy Halo75 V2; `362D:D028` SKN Qinglong, `D030` Lemokey Link, `D101`
  Wireless Link, `D107` JZM5; `373B:111F` ATK A87 Pro, `1053` MAD60, `1151`
  ATK A98 Pro, `1193` REKT Hiro 60, `11FF` ATK YOGO 75 PRO; `55D4:0664`
  W-SOFLE; `FFFE:003D` CM81 Zeno, `0047` Vortex NS75; `6D66:8888` Zoom75,
  `8572` Meletrix Zoom64.

One read-only request; the reply is recognised by its echoed first three bytes
(the checksum is not checked), as BatteryHub and the AK820 tools do:

    request  00 | 20 01 00 .. 00 21     byte 32 = byte sum of the 31 bytes before it
    reply         20 01 00 <level> ...  level in percent

A level of 0 means the keyboard is off, out of range or not in 2.4 GHz mode;
then, or when the dongle stays silent for 500 ms (asked once more, because the
first request after idle can be lost), nothing is shown, or the last level for
up to 30 minutes, greyed as asleep. That level belongs to the dongle's HID path:
a poll that lists the dongle at another path (another receiver in its place) or
not at all drops it, while a failed device enumeration keeps it. There is no
charging field. On the AK820 Pro
dongle only, a missing or zero level is followed by AJAZZ's web-driver
`GET_DEVICE_INFO` on the same collection, two 24-byte reads:

    request  00 | AA 10 18 <addr lo> <addr hi> 00 <last> 00 ..   addr 0, then addr 24 with last = 1
    reply         55 10 18 <addr lo> <addr hi> .. .. .. <24 data bytes>

In the 48 joined data bytes, byte 16 is the work mode (0..3), 17 the level
(1..100) and 18 the charging flag.

BatteryHub marks every one of these ids hardware untested. Most were added by its
device-request bot because the dongle's HID layout matched and the vendor already
had a SONiX entry; `FF60:0061` with 33-byte reports is also the generic QMK/VIA
raw-HID channel, so an owner's confirmation matters more than usual here. The
`20 01` exchange itself is confirmed on other SONiX dongles (AJAZZ AK820 MAX and
EPOMAKER EA75 in BatteryHub, ATTACKSHARK X66 and AULA F108 Pro in Halo), and the
GET_DEVICE_INFO fallback on an AK820 Max Plus (BatteryHub issue 2854, reporter's
capture). The shared receivers `05AC:024F`, `0C45:FEFE` and `342D:E411` stay
with their existing Halo readers. Source: BatteryHub `src/drivers/sonix.cpp`
and `tests/sonix_driver_test.cpp`.

### CHERRY MX-LP 2.1 Compact Wireless

**Connection:** 2.4 GHz dongle `046A:01B7` or USB cable `046A:01B2`, the same
64-byte `FF1C:0092` collection and read-only status query as the
[CHERRY MX 3.0S Wireless](#cherry-mx-30s-wireless) (report `04`, 16-bit sum of
bytes 3..63 in bytes 1-2, type `1A`, payload `03 00 00 55`). The reply keeps type
`1A` in byte 3, the level in byte 8 and a nonzero byte 9 while the keyboard is
USB powered, shown as charging. A second `FF1C:0092` collection with 9-byte
reports is not used. BatteryHub reports both ids tested on hardware: on the
dongle an acknowledgement (type `AA`) came before the status reply
`04 72 00 1A 03 00 00 55 21 00` (33 %), and the cable returned the same level
with byte 9 = 1. The cable is asked first and wins when both are present; the
model has its own key next to the MX 3.0S. A silent keyboard keeps its last level
greyed as asleep for up to 30 minutes, tied to the HID path it was read from: a
poll without that path (dongle or cable gone, or another one in its place) drops
it, so a level read on the cable is not carried over to the dongle. The CHERRY
PIXIU 75 receiver (`01E4`), where the community tool first verified this query,
is not read by BatteryHub; it is read since the BatteryTray port below. Source:
BatteryHub `src/drivers/cherry.cpp`, `tests/cherry_driver_test.cpp`.

### CHERRY PIXIU 75 and MX 2.0S Wireless

**Connection:** PIXIU 75 receiver `046A:01E4`; MX 2.0S Wireless `046A:01AC`;
MX 2.0S WL Pro receiver `046A:01E0` and cable `046A:01DE` (interface 1). The
same 64-byte `FF1C:0092` Evision channel as the
[CHERRY MX 3.0S Wireless](#cherry-mx-30s-wireless).

From qu1ncky/BatteryTray src/providers/devices/keyboards.rs @0d0cb99 (MIT) (facts only; its sources are BatteryWatch,
cherry-battery-state `cherry_battery.py` for the MX 2.0S and
myfinder-device-battery for the WL Pro). The PIXIU 75 takes the MX 3.0S query
and reply unchanged. The MX 2.0S boards take argument `06` instead of
`03 00 00 55`:

    request  04 20 00 1a 06 00 ..     report 04, sum of bytes 3..63 (1a + 06), 64 bytes
    reply    04 20 00 1a 06 00 00 xx LL PP
             LL level 1..100, PP 0 on battery, 1 or 2 on USB power (shown as charging)
    asleep   04 20 00 ff ..

The reply must repeat the word and the argument and keep bytes 5-6 at zero; a
level of 0 or a power byte above 2 is not a reading. One request is sent and its
reply waited for up to 1.5 s (the MX 2.0S answers late). Each id has its own key,
the WL Pro's receiver and cable included, and a silent keyboard shows nothing.
Untested on hardware there and in Halo.

### I-CHIP keyboard receiver

**Connection:** 2.4 GHz receiver `056D:C077` (Yunzii B87, MageGee Light87 and
other boards on the same I-CHIP dongle), interface 1, vendor collection
`FF00:0001` with 64-byte input and output reports.

    request  0A 05 00 .. 00            report id 0A, 64 bytes
    reply    0A 05 .. <level> <volt>   level at byte 14 (1..100), voltage at byte 15 in 100 mV steps

Other input reports are skipped for up to 500 ms. The receiver answers from the
level the keyboard last reported when it connected, so the reading can be stale
until the keyboard reconnects, and it says nothing about sleep or charging:
charging is unknown, and a silent receiver shows nothing. The product string is
used as the name unless it only says "receiver". BatteryHub took the protocol
from jordan-lee-code/yunzii-applet `battery_reader.py` (confirmed there on a
Yunzii B87) and did not test it itself. Source: BatteryHub
`src/drivers/ichip_keyboard.cpp`, `tests/ichip_keyboard_driver_test.cpp`.

### 8BitDo Retro 87 Mechanical Keyboard

**Connection:** 2.4 GHz receiver `2DC8:202E` ("8BitDo Retro 87 Adapter X") or
USB cable `2DC8:2028` ("8BitDo Retro 87 Keyboard X"), vendor collection
`FFA0:0001` with 64-byte input and output reports. The receiver id is also the
8BitDo Ultimate 3-mode controller's, so a product is read only when it has a
keyboard collection (`0001:0006`) and no gamepad or joystick collection.

    request  81 04 0B   reply  02 04 03 0B 01 00 00 00 00 00 <linked>          receiver only
    request  81 04 0A   reply  02 04 03 0A 06 00 00 00 00 00 <percent> 6B ..

`02 04 C0` means "not available" (seen while the keyboard is on its cable);
`02 04 03 09 ..` pushes are ignored; each request waits up to 300 ms. The cable
is asked first and wins; it powers the keyboard, so it is shown charging (full
at 100 %). When the receiver says the keyboard is not linked nothing is shown;
when it is silent the last level stays greyed as asleep for up to 30 minutes.
That level is tied to the HID path it was read from: a poll without that path
(receiver or cable gone, or another one in its place) drops it, so a level read
on the cable is not carried over to the receiver. Both share the key
`8bitdo:retro87`. BatteryHub took the requests from a USB
capture of 8BitDo Ultimate Software V2 and tested both ids on Windows 11. The
Retro 18 Numpad (`5204`) did not answer these requests there and is not read.
Source: BatteryHub `src/drivers/eightbitdo.cpp`, `docs/8bitdo_retro87.md`.

### DAREU EK75 Pro, Husky Nomadic and A84

- **EK75 Pro**, 2.4 GHz receiver `260D:0042` or USB cable `260D:0046`. DAREU's
  web-driver "Togran" protocol (dr.dareu.com, `js/device/ohiddevice.js`): a
  65-byte feature report `0A` on the consumer-control collection `000C:0001`,
  read only when exactly one such collection exists for the id.

      request  0A <slot << 4> <len> <class> <cmd> 00 ..   then GET_FEATURE 0A, up to 15 times 30 ms apart,
      reply    0A <slot << 4 | 2> .. <class> <cmd> ..     until (byte 1 & 0F) = 2, the slot (byte 1 & F0) and class/cmd echo
      slot list   slot 0, len 6, class 00, cmd A0   reply [7] = count, then per slot from [8]: present, pid hi, pid lo
      battery     slot n, len 4, class 07, cmd 80   reply [7] status (1 or 2 = charging), [8] level, [9] maximum (0 = 100)

  The cable answers the battery request on slot 0 and is asked first; when it
  answers, it gives the EK75 Pro's icon and the receiver's `0046` slot is not
  read. Level = `[8] * 100 / maximum`; a level above the maximum is refused.
  Both share one key. BatteryHub tested battery and charging on both ids.
  Status 2 counts as charging because DAREU's web driver battery module
  (`pages/subpage/ohid/module/batterymodule.html`) reads the status that way;
  BatteryHub checks status 1 only.
- **Husky Nomadic** (Husky HTG800, a DAREU keyboard) on the same receiver
  `260D:0042`, device pid `0101` in its slot. The receiver is asked for its slot
  list once per poll; a slot holding `0046` (unless the EK75 Pro's cable already
  answered) or `0101` gets a battery request, and other paired devices are left
  alone. The Nomadic has its own key and the name "Husky Nomadic". DAREU's web
  driver lists `0042` as FwType 0 (`products/0042/0042.json`), which
  `js/device.js` maps to report ID 0 with 64-byte reports, and
  `js/device/tgdevice.js` asks the slot list with length 7 and the battery with
  length 3:

      request     00 <slot << 4> <len> <class> <cmd> 00 ..   GET_FEATURE 0, same reads and checks, reply byte 0 = 00
      slot list   slot 0, len 7, class 00, cmd A0
      battery     slot n, len 3, class 07, cmd 80

  Halo sends the report-0A form first (the one BatteryHub tested on the EK75
  Pro) and the report-0 form when the receiver refuses 0A or never answers it.
  The form that answered is used first on later polls while that receiver
  collection stays plugged in, and forgotten when it disappears. The receiver
  lists `000C:0001` on interfaces 2 and 3; when both pass the report-length
  check, interface 3 is asked. Replies echo the slot in the high nibble of
  byte 1 (the Nomadic's captured battery reply starts `12` for slot 1); a reply
  for another slot is skipped and the read goes on, so a late answer for one
  keyboard is never taken as the other's. One slot's I/O failure loses only
  that slot's reading for the poll.

  Confirmed on hardware by a Nomadic owner with a test build of this exchange
  (report-0 form only, interface 3): an icon with a level, and charging on the
  cable. Its Diagnostics, replies printed without their report-ID byte:
  `report 00: 1 slot(s); connected: slot 1 pid 0101` and
  `battery: 12 03 07 80 00 00 01 1c 64 00` (status 1, 28 of 100 = 28 %, charging).
  No vendor software exists for the keyboard, so the level was not compared.
  That test build was a separate reader; the reader described here (0A first,
  then report 0) has not been retested on the Nomadic yet.
- **A84**, `260D:0022` (BatteryHub: untested). The official "DAREU A84 THREE
  MODE MECHANICAL KEYBOARD V1.6" driver's launcher sends one command on
  interface 0's keyboard collection (`0001:0006`, 65-byte feature report):
  `SET_FEATURE 00 04 F6 00 ..`, then discards three `GET_FEATURE 0` reads (10 ms
  apart) and reads up to three more until byte 15 is nonzero; byte 5 is the
  level in percent. No charging state.

Source: BatteryHub `src/drivers/dareu.cpp`. BatteryHub's tests have no frames for
the EK75 Pro and A84 paths, so Halo's tests build those replies from its parser;
the Husky Nomadic tests use the owner's reply bytes above.

### Compx BY keyboard receiver 3554:FB40

BatteryHub's AULA/MCHOSE "BY" keyboard reader (`src/drivers/aula.cpp`,
`kReceivers`) lists `3554:FB40` next to `3554:FA09`. Halo reads it with the same
read-only M HUB battery frame as [FA09](#mchose-g75-pro-or-aula-f99-pro): a 20-byte
output report `13 4A 01 00 .. 5E` on the interface-1 `FF02:0002` collection; the
reply `13 4A 01 00 .. <level> <flags> .. <sum>` carries the level in byte 5 and
the charging nibble in byte 6. The id is shared with IO by Red Square mice
(Aurora Pro 8K) that take 17-byte Compx frames on the same collection, so, as on
FA09, the frame is sent only when Windows reports the 20-byte output report, and
a silent receiver gets no placeholder icon. It is named "Compx 2.4 GHz keyboard",
like FA09. BatteryHub does not mark FB40 tested for keyboards; Halo has not
tested it. Source: BatteryHub `src/drivers/aula.cpp`, `src/drivers/kysona.cpp`
(the FB40 layout notes).

### MCHOSE A5 V2 Ultra, K7 Ultra and K7 V2 Ultra+ (BatteryHub ids)

- **A5 V2 Ultra** (2.4 GHz receiver `3837:100C`) and **K7 Ultra** (receiver
  `3837:1001`) take the inverted feature-report status query the existing MCHOSE
  reader already sends to the Realtek `3837` dongles: report `11` (20 bytes) or
  `12` (64 bytes), command `06`, every byte inverted; the reply's inverted
  payload is paired vid, model, firmware, flags, level and charging. The A5 V2
  Ultra answers with the vid field `41E4` instead of `3837`; that value is
  accepted only from a `3837` dongle, never from a `5253` receiver. BatteryHub
  tested both (the A5 V2 Ultra level against the vendor software).
- **K7 V2 Ultra+** on its receiver `3837:1014` or USB cable `3837:4028` takes
  the M HUB device-info frame (output report `4D`, command `0900`) that Halo
  already reads on the `1018` receiver; data byte 11 is the charge state
  (1 = charging) and byte 12 the level. BatteryHub tested both ids (29 % on the
  receiver matching M HUB, 25 % with charge status 1 on the cable).

All four are read on their `FF01:0001` collection on any interface, as
BatteryHub matches them (the older `3837` ids stay on interface 2). They share
the `mchose:3837` key with the other `3837` mice. M HUB's other new receiver ids
(`1016`, `102C`, `102D`) and `1012` stay unopened: BatteryHub lists them without
a test, and Halo's own fixtures keep `1016` closed. Source: BatteryHub
`src/drivers/mchose.cpp`, `src/drivers/mchose_modern.cpp` and their tests.

### MCHOSE G3 V2

**Connection:** 2.4 GHz receiver `3837:4245` or USB cable `3837:418C`, vendor
collection `FF01:0010` (65-byte input and output reports). The request is the
[MCHOSE G7](#mchose-g7)'s own read-only frame, `00 55 30 A5 0B 2E 01 01 01`
(report id 0, zero padded); the reply starts `AA 30`, byte 8 is the level and
byte 9 is 1 while charging. Receiver and cable share the key
`mchose:3837:g3v2` (kept apart from the other `3837` mice); when both answer, the
charging reading is shown. BatteryHub took the protocol from Jstdi001/MCHOSE-Monitor
(MIT) and tested both ids. Its tests have no frame, so Halo's test uses the G7
reply layout captured by a Halo owner. Source: BatteryHub `src/drivers/mchose_g3.cpp`.

### NuPhy Kick75 IO 2.4 GHz dongle

Not readable. The NuPhy 2.4 GHz receiver `19F5:2620` (it comes with the
Kick75 IO, the Node 100 and the Air75/Air100 V3, among others; an Air75 V3
owner asked in [#909](https://github.com/HeyOkay/HaloBattery/issues/909)) has
no battery read, and Halo opens none of its collections. Halo 2.1 sent it the
[NuPhy WH80](#nuphy)
`getBatteryState` query on its interface-3 `0001:0000` collection, a port of
BatteryHub's auto-detect pass that only a unit test covered. On hardware the
receiver answers that query itself with status byte `FF` (unknown command) and
the request echoed, `AA 05 FF 21 01 20 00 00 ..`, never with a level:
a Node 100 owner's Diagnostics in
[#940](https://github.com/HeyOkay/HaloBattery/issues/940), and in another
battery monitor's tracker a second Node 100 owner (the same reply on two
receivers,
[krisgfx9/Wireless-Device-Battery-Monitor#5137](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/5137))
and a Kick75 IO owner (the same `FF` reply, and no input report in 90 s of
passive listening,
[#4433](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/4433)).
A firmware analysis of the receiver (version 4.0.5.6) in gig3m/nuphykit
[`PROTOCOL.md` section 83](https://github.com/gig3m/nuphykit/blob/d92d8ae748705dd938363268d7328a2c67e5dd66/PROTOCOL.md)
(MIT) finds that it handles every vendor command locally and forwards none to
the keyboard; unknown commands get status `FF` with the payload echoed, and
command `EF` restarts the receiver into its bootloader, so Halo sends it no
guessed commands. NuPhy's own NuPhyIO web app shows a battery level only for
the WH80 (cable and dongle).

So the receiver has no supported battery read. Bluetooth is an alternative
where Windows reports a level for the keyboard: Halo then shows that Windows
level, nothing of its own. The Node 100 owner in
[#940](https://github.com/HeyOkay/HaloBattery/issues/940#issuecomment-8063718841)
confirmed this. The Windows level stayed at 100 % for hours at first, then
started moving: a [later Diagnostics file](https://github.com/HeyOkay/HaloBattery/issues/940#issuecomment-8124848886)
taken over Bluetooth shows 85 %, so the keyboard reports rarely or in steps
rather than not at all. The Air75 V3 owner in #909 has not confirmed
Bluetooth, and no other keyboard on this receiver has been checked.

### PMO Hub keyboards (PMO Wave 75, Aurora 80, PMO P75, PMO 80)

**Connection:** the shared "Wireless 2.4G Dongle" `36B0:3002`, or the
keyboard's USB cable (`36B0:3009` Wave 75, `3004` Aurora 80, `302B` PMO P75,
`3012` PMO 80). Interface 1, vendor collection `FF60:0061`, equal input and
output reports: 33 bytes on the dongle, 65 on the cable (report id 0 + payload).

    START_COMM   00 | AA 10 00 00 <len> ..   len = payload - 8 (18 dongle, 38 cable)
                 reply AA 10 00 00 .. .. .. 55 00 B0 36 <pid lo> <pid hi>   paired keyboard (dongle)
    GET_BATTERY  00 | AA 30 00 00 18 ..      reply AA 30 00 00 .. .. .. 55 <percent>
    STOP_COMM    00 | AA 11 00 00 <len> ..   always sent to close the session

`0F` instead of `55` is an error (GET_BATTERY without START answers it). The
byte after the percent is not a usable charging flag. The first START is
repeated once while the link wakes up. A keyboard on its cable leaves the
dongle silent, so the dongle is not asked while the cable of the board it last
named answers. A cable of another model doesn't stop it, so one PMO board on
its cable and another on the dongle both show. Until the dongle has named its
board it is asked, and a reply naming a board whose cable answered is dropped
(the cable wins, since both would carry that board's key). The named board is
tied to the dongle's HID path: a poll without the dongle, or with it at another
path, forgets it, so a dongle that comes back paired with another board is
asked again. A silent dongle or cable is asked again after 30 s doubling to
300 s, and the dongle's last level stays greyed as asleep for up to 30 minutes.
The delay and the greyed level belong to the HID path that went silent: a
dongle or cable found at another path (another receiver or board in its place)
is asked on the next poll, and a dongle that leaves or moves drops its greyed
level. The dongle and the cable share the key
of the paired keyboard. A dongle whose product string names URX or Core75 is
left to the [URX Core75](#urx-core75-24-ghz) VIA reader and never gets these
frames. Source: BatteryHub `src/drivers/via_dongle.cpp` (from a reverse
engineering of pmohub.cn's web driver, protocol 1); BatteryHub tested the
Wave 75 RGB on the dongle and the cable, not the other boards.

### ENDORFY Celeris 1800

The Celeris 1800 keyboard's 2.4 GHz receiver (`3738:00BB`) is read by the
[Evision](#evision-family-receivers) reader with the seq frame and flag `00` on its
64-byte `FF1C:0092` collection: `04 <id lo> <id hi> 1A 00 ..`; the reply echoes
the id and command, byte 8 is the level and byte 9 the charge state (1 or 2 =
charging). Source: BatteryHub `src/drivers/endorfy.cpp`, which does not mark
it hardware-tested; Halo has not tested it either.

### AULA HERO 68 Air

**Connection:** "8K Wireless Receiver" `372E:106C`, vendor collection
`FF60:0061` (interface 2), reports of at least 20 bytes. The receiver speaks an
acknowledged framing:

    frame     09 66 <c2> <c3> <c4> <14 payload bytes> <sum>
              c3 & 7F = frame index 1..5, c4 & 7F = type (0E data, 00 ack, 08 host trailer, 07 keyboard trailer),
              the top bits of c2, c3, c4 = a 3-bit counter that advances with each frame a side sends
    data      byte 19 = sum of bytes 1..18
    trailer   (host) byte 12 = FF - sum of the 56 message bytes, byte 13 = sum of bytes 1..12
    ack       09 66 <c2> <c3> <c4 & 80> <sum of bytes 1..4>

A message is four data frames (56 bytes) plus a trailer, each sent only after
the previous one was acknowledged (resent after 150 ms); Halo acknowledges the
keyboard's frames the same way. The read-only battery request is the message
`09 87 00 00 01 00`; the reply message is `87 00 00 01 00 02 <level> <flags>`
(any bit of the flags' high nibble = charging, any bit of the low nibble =
full, shown as charging and full; until this change only `10` counted as
charging and full was never shown). The keyboard may also push `FE 05 <level> <flags>`,
which is used only if no reply arrives. The whole exchange has a 1 s
deadline; a keyboard that does not answer keeps its last level greyed as
asleep for up to 30 minutes, as long as the receiver stays at the HID path the
level was read from (a receiver that leaves or is replaced drops it). Bluetooth and wired modes are not read. Source:
BatteryHub `src/drivers/aula.cpp` (from a USB capture of AULA Hub), which lists
the HERO 68 Air as tested on real hardware; Halo has not tested it.

Also observed by OpenMouse: OpenMouse-Project/keyboard-protocol
`docs/aula-support.md` @53c81135 (AGPL-3.0, facts only) records the same
`87 00` battery read as tested on hardware with an AULA HERO 68 XS (model id
`120000000010`, firmware `0117`) on this receiver id, with the same framing
(four 14-byte chunks plus an 8-byte trailer, acknowledged both ways) and the
same reply bytes. Halo's own reader is still untested on hardware, so the
status stays Unverified. The flags decode above follows that source's
`src/aula/index.ts` and `src/aula/transport.ts`.

**HERO 68 XS on its USB cable** (`372E:103E`, `FF60:0061` on interface 2,
reports of 64 bytes): the same V3 message, unfragmented and unacknowledged.
The request is the single report `09 87 00 00 01 00 00 .. <sum>` (64 bytes,
last byte = `FF` minus the sum of bytes 0-62, here `6E`); the reply is
`09 87 00 00 01 00 02 <level> <flags> .. <sum>` with the same checksum rule
and the same flags. A report with a wrong checksum is ignored; a pushed
`09 FE 05 <level> <flags>` counts only if no reply arrives within the 1 s
deadline. The cable has its own icon ("AULA HERO 68 XS") and the receiver is
still asked next to it; nothing moves between the two keys. Source:
OpenMouse-Project/keyboard-protocol `docs/aula-support.md` and
`src/aula/transport.ts` @53c81135 (AGPL-3.0, facts only), tested on hardware
there (battery and charging); Halo has not tested it.

### MCHOSE K87 / K99 on the 05AC:024F receiver

Some MCHOSE K87 / K99 receivers enumerate as `05AC:024F` (Apple's vendor id,
also used by SONiX dongles, the [AULA F108 Pro](#aula-f108-pro) and the
[Lofree Flow Lite84](#lofree-flow-lite84)). They take the same read-only M HUB
battery frame as the other [MCHOSE BY receivers](#mchose-g75-pro-or-aula-f99-pro):
`13 4A 01 00 .. 5E` on the interface-1 `FF02:0002` collection; the 20-byte
reply carries the level in byte 5 and the charging nibble in byte 6. Only the
MCHOSE layout is asked: that collection must report a 20-byte output report and
sit next to an interface-1 `FF04:0002` collection. Lofree's 17-byte `FF02`
collection and the SONiX / F108 `FF60` collection never get the frame. A
receiver that stops answering keeps its last level greyed as asleep for up to
30 minutes, as long as it stays at the HID path the level was read from: a poll
that lists another MCHOSE receiver, or no longer lists that path (even while
another device uses the shared id), drops it. Source: BatteryHub `src/drivers/aula.cpp` (`kReceivers`, the MCHOSE
layout check; from a MCHOSE K87 report), not marked hardware-tested there;
Halo has not tested it.

### VGN and iLovBee keyboard receivers

**Connection:** VGN V98 Pro V3 `258A:024F` / `258A:027F`, VGN V87 V2
`258A:027B`, VGN N75 V2 `391D:2A01`, VGN V108 `391D:2A02`, `258A:01BB`, the
receiver of the iLovBee B75 that other brands' keyboards use too (shown as
"2.4 GHz keyboard (iLovBee receiver)"), and `258A:0233`, SinoWealth's "Gaming KB"
receiver used by EWEADN X98 Touch, RK X98 and iRocks K107R keyboards (shown as
"2.4 GHz keyboard (SinoWealth receiver)").

The same read-only M HUB battery frame as the
[MCHOSE BY receivers](#mchose-g75-pro-or-aula-f99-pro) (`13 4A 01 00 .. 5E`;
20-byte reply, level byte 5, charging in the high nibble of byte 6), read by
`MchoseKbVgnProvider` under the MCHOSE keyboard family. Ids, names and gates from
qu1ncky/BatteryTray src/providers/aula_mchose.rs @0d0cb99 (MIT) (facts only; its sources are myfinder-device-battery's
notes on VGN's receivers, cheshub's iLovBee B75 notes and owners' captures).
Owners captured `13 4a 01 00 02 63 00 .. c3` (99 %) and, with the cable in,
`13 4a 01 00 02 63 10 .. d3` (99 %, charging) on `258A:024F`, and
`13 4a 01 00 02 64 01 .. c5` (100 %, not charging) on `258A:01BB`. Unrelated
devices carry these ids (`258A` is a SinoWealth vendor id, `391D` VGN's mouse
id), so a receiver is asked only when its `FF02:0002` collection reports exactly
20-byte input and output reports, and a level of 0 (the receiver answering for
a keyboard that is off) is no reading. Each receiver has its own key; a silent
one keeps its last level greyed as asleep for up to 30 minutes while it stays at
the same HID path. BatteryTray also names the keyboard on `258A:01BB` by a
`13 05` model-code read and asks these receivers every 5 minutes only; neither
is ported. Untested on hardware
there and in Halo.

`258A:0233` (manufacturer `SINOWEALTH`, product `Gaming KB `) is not in
BatteryTray. In myfinder-device-battery (AGPL; facts only) issue #1933, an EWEADN
X98 Touch on this receiver (version 0116, `FF02:0002` collection with 20-byte
input and output reports) read 75 % with this frame, and its owner confirmed the
level matched EWEADN's web driver. BatteryHub's `device-library/rules/258A-0233.json`
(GPL-3.0; facts only) is the second source: the same usage 2 collection, a
`13 4A 00 .. 5D` request with `13 4A 01 .. 5E` as its alternate, a 20-byte reply
echoing `13 4A`, level byte 5 (1-100) and charging when the high nibble of byte 6
is 1. Halo sends only the `13 4A 01` frame, behind the same 20/20 gate, and
writes nothing to the receiver's other vendor collections (`FF02:0001`,
`FF00:0001`, `FF01:0001`). BatteryHub's `13 05` model read is not ported, and
neither is its rule of showing no level while charging below 100 %. The iRocks
K107R's Diagnostics show the same collections on this receiver. Confirmed in Halo
by a K107R owner on this receiver: an icon with a level matching the keyboard's
Bluetooth reading and the iRocks software, charging with the USB cable in, and the
keyboard still going to sleep on its own while Halo runs. The EWEADN X98 Touch,
RK X98 and other keyboards sharing this receiver are unverified in Halo. As for
every id here, only the first `258A:0233` receiver connected is read.

Not read: `258A:0150`, another SinoWealth "Gaming KB" receiver (Royal Kludge,
RedThunder and BASIKE keyboards). BatteryHub credits the same `13 4A 01` read to
RK's keyboard software, but that software never builds a `13 .. 4A` frame, and
a Halo test build that sent it to a keyboard on that receiver got no input report
to any of three requests, so the id stays out of this table.

## Additional enabled device protocols

### Standard HID battery

The fallback [`HidBatteryProvider`](../src/HaloBattery.Core/Providers/HidBatteryProvider.cs)
uses Windows' HID parser through
[`WindowsStandardHidBattery`](../src/HaloBattery.Core/Transport/StandardHidBattery.cs).
Only a collection whose own top-level usage is a standard battery-level usage
is opened. It reads feature/input reports without sending output reports or
configuration writes; unrelated keyboard, digitizer and vendor collections are
not probed. Invalid or out-of-range levels are discarded. Charging is shown
only when the standard report supplies it.

A vendor reader takes priority over this fallback. The MAONO PD200W receiver
is explicitly excluded because its standard field can describe the receiver,
including a misleading zero while its microphone is off. This is conditional
standard-HID support, not a promise that every USB receiver exposes a battery.

### ASUS ROG Strix Go 2.4

**Connection:** `0B05:18D6` receiver or `18D7` USB identity, with a collection
supporting a 64-byte feature report.

[`AsusProvider`](../src/HaloBattery.Core/Providers/Vendors/AsusProvider.cs) uses
the read-only feature request `FF 08 00 FD 04 12 F1 03 52 01`, zero-padded to
64 bytes. [`AsusProvider.Protocol.cs`](../src/HaloBattery.Core/Providers/Vendors/AsusProvider.Protocol.cs)
records the source as G-Helper's Strix Go calibration (berkaykrc,
[G-Helper #6067](https://github.com/seerge/g-helper/issues/6067)) and the owner's
voltage captures in [#190](https://github.com/HeyOkay/HaloBattery/issues/190).
The reply supplies voltage and power state, converted to coarse estimated
levels. The USB identity implies cable charging; the receiver uses the reported
state. These historical measurements do not establish fresh hardware testing
of the current native reader.

### Corsair K65 PLUS Wireless

**Connection:** Slipstream receiver `1B1C:2B07`.

This target uses the existing Corsair Bragi routed property reader. The battery
property is `0F`; the implementation reads the receiver/device routes and
validates the reply through
[`CorsairProvider.Bragi.cs`](../src/HaloBattery.Core/Providers/Vendors/CorsairProvider.Bragi.cs).
Its source is OpenLinkHub's `k65plusWdongle` and the Bragi protocol in ckb-next,
named in [`CorsairProvider.Protocol.cs`](../src/HaloBattery.Core/Providers/Vendors/CorsairProvider.Protocol.cs).
K65 PLUS is a keyboard target, not a mouse. The normal reader does not enable
the charging-property query for this PID, so charging remains unknown. The
source establishes the protocol; no successful Halo hardware run is claimed.

### Razer Pro Type Ultra

**Connection:** HyperSpeed receiver `1532:027B`.

The existing Razer keyboard table selects transaction ID `9F` for this receiver.
It uses the family's sourced battery/charging queries and bounded reply
matching, implemented in
[`RazerProvider.cs`](../src/HaloBattery.Core/Providers/Vendors/RazerProvider.cs).
That file names OpenRazer's battery and charge readers and the
[#196](https://github.com/HeyOkay/HaloBattery/issues/196) retest record. A missing
or invalid charging answer stays unknown rather than being inferred from the
percentage. This entry records the enabled receiver path; it does not claim a
successful new hardware test or support for an unspecified USB cable identity.

### Jabra Link 380 / Link 390

The [`JabraProvider`](../src/HaloBattery.Core/Providers/Vendors/JabraProvider.cs)
reads compatible headsets through the listed Link 380 and Link 390 adapters
on `FF00:0001`. Only GN Protocol name (`02/00`) and battery (`12/02`) requests
are used, directed to the headset at destination `04`, report `05`. The battery
payload carries flags followed by percentage; flag bit 0 means charging.

Pinned jabridge source locations, exact adapter IDs and Windows framing evidence
are retained in [the independent evidence record](protocol-fixture-evidence.md#jabra-link-380--link-390).
The prior Link 380/Evolve2 65 run confirmed the name and level; charging was not
observed set. That run does not verify every Link 380 revision, Link 390 or
headset combination, and is not a new test of the C# implementation.

### NVIDIA SHIELD Controller (2017)

**Connection:** `0955:7214`, USB or Bluetooth.

[`ShieldProvider`](../src/HaloBattery.Core/Providers/Vendors/ShieldProvider.cs)
uses the upstream Linux `hid-nvidia-shield` read-only host commands: battery
`07`, charger `3A`, and board information `10`, in 33-byte output reports.
Replies carry report ID `03` and the echoed command. Battery is byte 14;
charger state 2 means charging. Board information supplies a serial that keeps
one identity across USB and Bluetooth; it is read afresh rather than guessed
from a previous battery sample.

The [pinned source and prior Windows 11 hardware evidence](protocol-fixture-evidence.md#nvidia-shield-controller-2017)
cover both transports, charging and serial-based deduplication. They do not
claim testing two physical controllers or a fresh run of the current C# build.

### HyperX Cloud Alpha Wireless

**Connection:** `03F0:098D`, `FF43:0202` on interface 3.

The enabled [declarative reader](../src/HaloBattery.Core/Providers/Definitions/hyperx_alpha_wireless.json)
sends the 31-byte output request `21 BB <selector>`: `03` for connection,
`0C` for charging and `0B` for percentage. The value is reply byte 3; missing
charging is kept unknown. This is a separate protocol from Cloud Alpha 2.
The [pinned HeadsetControl source and Windows target evidence](protocol-fixture-evidence.md#hyperx-cloud-alpha-wireless)
establish these requests. The prior integration reported fake-device tests,
not a successful hardware run; there is no feature-report fallback claim.

### HyperX Cloud Flight Wireless

**Connection:** receivers `0951:16C4` and `1723`, usage `0303` on `FF53` or
`FF90` as admitted by the
[declarative reader](../src/HaloBattery.Core/Providers/Definitions/hyperx_cloud_flight.json).

The 20-byte output request is `21 FF 05 00 ...`. A 15- or 20-byte reply carries
big-endian millivolts at bytes 3-4. The sourced voltage curve estimates the
discharging level; voltage at or above the source's `100B` charging threshold
indicates charging, with no percentage invented from the elevated voltage.
The [pinned protocol and target evidence](protocol-fixture-evidence.md#hyperx-cloud-flight-wireless)
also records the gaps: a local receiver probe received no battery answer, and
the exact second-revision Windows descriptor has not been independently
recovered. Both variants remain unverified in Halo.

### Bluetooth-only headset limits

**Dark Project HS6 PRO**, `10D6:4801` (Actions ATS28xx): the USB receiver exposes
audio, consumer and telephony collections, plus two 64-byte vendor collections
with no known battery field. Battery is reported through Bluetooth only
([#632](https://github.com/HeyOkay/HaloBattery/issues/632)). No requests are sent
to these receiver collections; see [Actions ATS28xx dongles](#actions-ats28xx-dongles)
for the firmware-update-trigger hazard.

**ONIKUMA B2** ("GAMING HEADSET B2"), `3634:4155` (Jieli): its receiver exposes
media keys and a 64-byte `FF02:0002` vendor collection. A read-only test received
no answer to the published Jieli battery requests and heard no unsolicited
battery report during 164 seconds, including a power cycle and charging.
The USB cable identity `4C4A:4155` supplies media keys only. Battery is available
through Bluetooth only ([#657](https://github.com/HeyOkay/HaloBattery/issues/657));
neither USB path is advertised as a supported battery source.

### AULA keyboards

The AULA F87 Pro V2C family receiver uses `0C45:FEFC`, usage `FF80:0001`.
The enabled [AULA protocol definition](../src/HaloBattery.Core/Providers/Definitions/aula.json)
sends a 33-byte output report beginning `00 AA 10`. The full `55 10` reply
contains the level at offset 25 (with optional report-ID padding). A level outside
1-100 is refused. Offset 26 is the charging flag (nonzero = charging); a frame
that ends at the level byte still gives the level, as before. The USB cable
identity is not substituted for the receiver.

The flag comes from OpenMouse-Project/keyboard-protocol `src/aula/index.ts`
(`decodeAulaHfdDeviceInfo`), `src/aula/transport.ts` and
`docs/aula-hfd-support.md` @53c81135 (AGPL-3.0, facts only): the reply is the
first chunk of the SONiX HFD device-info block (8-byte `55 <cmd> <len>
<addr lo> <addr hi> 00 <last> 00` header, then the block), whose byte 17 is
the level and byte 18 the charging flag. That source tested battery and
charging on hardware with an AULA MINI60HE MAX (firmware 1.53) on this
receiver id (product string "MINI60HE MAX Dongle"). Our own
[GS3075T](#ganss-gs3075t) reader already reads the same byte on the same
SONiX layout. On the F87 Pro V2C, whose level is confirmed, the charging flag
has not been seen on hardware; the frames recorded for it carry 0 there.

The **MINI60HE MAX on its USB cable** (`0C45:80A1`, collection `FF68:0061`,
64-byte reports) takes the same read as one 65-byte output report
`00 AA 10 38 00 00 00 01 00 ..` (chunk length `38` = the whole 56-byte block,
address 0, last chunk); the 64-byte `55 10` reply carries the level at 25 and
the flag at 26 like the receiver's. The cable has its own icon (key
`aula:80a1`, "AULA MINI60HE MAX") and never replaces the receiver, which is
still asked. Tested on hardware in the same source; Halo has not tested the
MINI60HE MAX on either connection.

Sources are the AULA HUB HID capture and replay in
[#325](https://github.com/HeyOkay/HaloBattery/issues/325) and
[PR #327](https://github.com/HeyOkay/HaloBattery/pull/327), retained by the
definition's provenance. Shared AULA branding or a copied USB ID does not
authorize another model's request: F108 Pro, Flow Lite84 and Compx keyboard
variants have their own guarded readers.

### Turtle Beach enabled headsets

[`TurtleBeachProvider.Tables.cs`](../src/HaloBattery.Core/Providers/Vendors/TurtleBeachProvider.Tables.cs)
keeps an explicit enabled allowlist: Stealth Pro II (`229B`, `229E`, Xbox
`2285`, PC charging dock `2287`), Stealth 700 Gen 3 (`2250`, `2251`, headset
`2253`, PC transmitter `2262`, PlayStation transmitter `226B`), Atlas Air
(`225E`) and one Stealth 600X Gen 3 transmitter (`223C`), all under vendor
`10F5`.

The sourced `FF13:0001` control exchange uses 62-byte reports. Stealth Pro II
and Atlas Air use the existing SInf/GSI status reads; the Stealth 700 family
uses the captured RACE/CoAP tunnel. Sources named in the provider are Swarm II
captures from [#173](https://github.com/HeyOkay/HaloBattery/issues/173),
[PR #194](https://github.com/HeyOkay/HaloBattery/pull/194), Stealth 700 captures
from [#211](https://github.com/HeyOkay/HaloBattery/issues/211), and the Xbox
Pro II record in [#401](https://github.com/HeyOkay/HaloBattery/issues/401) /
[PR #423](https://github.com/HeyOkay/HaloBattery/pull/423). The PC transmitter's
same-collection evidence is recorded from BatteryHub's `turtlebeach.cpp`.

The PlayStation transmitter `226B` ("Stealth 700P Gen 3") was added for
[#856](https://github.com/HeyOkay/HaloBattery/issues/856): the reporter's
Diagnostics list the same `FF13:0001` collection on interface 3 (next to a
consumer `000C:0001` one), and lykosapps/Neap `FINDINGS.md` @42b514d2 (GPL-3.0,
facts only) lists the 700's PC, PlayStation and Xbox versions in Swarm II's
catalogue as the same Airoha chip family. It takes the same two CoAP writes as
`2251` and `2262`, but, like the `223C` below, it is written to only on that exact
`FF13:0001` collection on interface 3 (or when Windows exposes no interface
number): with it absent nothing is opened, and it never falls back to another
`FF13` usage or another vendor page as the older ids do. The reporter's file lists
exactly that collection, so their transmitter takes this path.
**Confirmed on hardware** by that reporter: the level matched
Swarm II's. Its status record (`"240":"69"`) kept `"250":"0"` while the headset
charged, as on the 700 Gen 3 in [#211](https://github.com/HeyOkay/HaloBattery/issues/211),
so charging is not shown for this transmitter either.

The PC charging dock `2287` ("Stealth Pro II PC") is the "PC base, Charging
Dock" of Swarm II's product catalogue, listed in
[Turt's FINDINGS.md](https://github.com/shteeeb/Turt/blob/e74a5bf/FINDINGS.md)
(GPL-3.0, facts only). Turt reads the same `GSI` keys 240 (level) and 250
(charging) from it with the same report 6 / report 7 exchange on `FF13:0001`.
Like the `226B` above and the `223C` below, the dock is written to only on that
exact `FF13:0001` collection on interface 3 (or when Windows exposes no interface
number): with it absent nothing is opened, and it never falls back to another
`FF13` usage or another vendor page as the older ids do.
On hardware this provider read 45 % and saw charging start and stop; with the
headset off the dock sends only empty reports.
Replies go to whichever program reads them first, so with Swarm II or Turt
running Halo can see only empty reports, and Halo's reads can take theirs.

Atlas Air's earlier [owner confirmation](https://github.com/HeyOkay/HaloBattery/issues/310#issuecomment-6741190943)
covered level agreement, cable charging and updates after unplugging. This
does not verify every transmitter revision or the current C# build. Stealth
600X Gen 3 (`2232`) remains release-held and is never opened by ordinary
polling; enabled siblings do not establish its protocol compatibility.

#### Turtle Beach Stealth 600X Gen 3 transmitters

| Transmitter | Ordinary polling |
| --- | --- |
| `10F5:223C` ("Stealth 600X Gen 3") | Read: GSI record ask only, written only to the `FF13:0001` control collection on interface 3 |
| `10F5:2232` | Release-held: never opened |

The Stealth 600X Gen 3 transmitter `223C` (product string "Stealth 600X Gen 3")
was added for [#935](https://github.com/HeyOkay/HaloBattery/issues/935). The
reporter's Diagnostics list the same `FF13:0001` collection on interface 3, next
to a consumer `000C:0001` one, that `2232` shows. Its only exchange is the GSI
record ask (`GET /GSI` with Observe over RACE `0x9902`, then the same ask with a
fresh token); it never gets the SInf opener or the RACE `0x9942` CoAP enable. The
source is an owner's USBPcap capture of Swarm II reading a `2232`, posted in
krisgfx9/Wireless-Device-Battery-Monitor
[issue #243](https://github.com/krisgfx9/Wireless-Device-Battery-Monitor/issues/243)
(that project's `src/drivers/turtlebeach.cpp` at `c46ba832`, GPL-3.0, facts only):
Swarm II sends no `0x9942` frame, asks `GET /GSI` with an Observe option, and the
JSON reply's `240` matched Swarm II's level (71 % and 72 %) while `250` was `1`
with the charging cable in and `0` without. With the headset switched off the
transmitter sent no fragment at all. Only the reply's JSON text was published,
not its raw report bytes, so the tests replay that text. That capture is for
`2232`, not `223C`: battery-hub/battery-hub `src/main/hid/drivers/audeze.js` at
`b4062f7d` records Swarm II's device list putting `223C` (white Xbox) and `2232`
(black Xbox) on the same `STEALTH_600` plugin, which is a lead only. The same file
reads the 600 Gen 3 transmitters with a different request (Airoha `D6 0C`), also
unconfirmed on hardware; Halo does not send it. Charging is read from `250`.

`223C` is written to only on that exact `FF13:0001` collection on interface 3; a
collection whose interface number Windows does not expose (hidapi reports `-1`)
also qualifies. Unlike the older Turtle Beach ids, it never falls back to another
`FF13` usage or to another vendor page (`>= FF00`): when the exact collection is
missing, Halo opens nothing, lists the headset without a level, and Diagnostics
say `no FF13:0001 control collection on interface 3`. Both of the #935 reporter's
Diagnostics files list `FF13:0001` on interface 3, and test build 1 used that
collection, so the confirmation below still covers this rule; the build itself
predates it (it still had the older fallbacks, which this layout never reaches).

**Confirmed on hardware:** test build 1 (`9bac69a3`) on the #935 reporter's
`223C` showed the level and, with the cable in, charging. The Diagnostics show
`GSI: 6 replies` and the record `"240":"97"`, `"250":"1"` (97 %, charging)
([comment](https://github.com/HeyOkay/HaloBattery/issues/935#issuecomment-8061860533)).
This worked with Swarm II fully closed, including its tray icon. Not tested:
reading while Swarm II runs, and whether Halo recovers by itself when Swarm II is
closed while Halo keeps running (no restart of Halo). `2232` stays release-held.

## Ported BatteryHub 1.1.4 mouse readers

These readers and ids are clean-room ports of BatteryHub 1.1.4
(krisgfx9/Wireless-Device-Battery-Monitor, commit `1f964ae1`, GPL-3.0), used as a
protocol reference only: no BatteryHub code or comments are copied. Each section
names the BatteryHub driver file, what BatteryHub reports as hardware-tested, and
the replies the Halo tests replay. Every request is a read; nothing writes a
device setting. Halo has not tested any of these devices on hardware, so all of
them are listed as Unverified. Readers that hear nothing keep the last reading
greyed (asleep) for at most 300 s; a receiver that says the mouse is not linked
gives no device.

### Glorious Model O 2 Wireless and Model D 2 PRO

**Connection:** Model O 2 Wireless receiver `258a:2033`; Model D 2 PRO receivers
`258a:2034` / `258a:2036` and cable `258a:201a`.

Source: `src/drivers/glorious.cpp`. The same report-0 feature query as the
Model O Wireless (`00 00 00 02 02 00 83`, 65-byte report; reply status `a1`,
charging at byte 7, percentage at byte 8), added to the
[GloriousProvider](../src/HaloBattery.Core/Providers/Vendors/GloriousProvider.cs)
model table. Only the receiver is queried; the Model D 2 PRO cable marks the mouse
as charging, as for the other Glorious models. BatteryHub hardware-tested only the
Model O Wireless; these ids are untested there.

### Glorious Model I 2 Wireless

**Connection:** 2.4 GHz receiver `093a:821d`, vendor collection `ff00:ff00` on
interface 1 (Windows report lengths input 8, output 0, feature 0); cable `093a:821a`
(presence only). Bluetooth (`093a:821b`) uses another layout and is not read.

The receiver can't be asked: the collection has no output or feature report, and
the mouse answers no battery query. It sends input report 6 by itself, roughly every
20-40 s while the mouse is in use:

```
06 FB <percent> <toggle> 00 00 00 00     battery frame, percent 0..100
06 00 00 00 00 00 00 00                  follows each battery frame (ignored)
```

[GloriousModelI2Provider](../src/HaloBattery.Core/Providers/Vendors/GloriousModelI2Provider.cs)
keeps one read-only handle open on that collection and takes the percent from the
last `06 FB` frame. It never writes. The handle closes when the receiver goes away
and when no poll has come for 15 minutes (the type turned off). A frame up to 90 s
old is shown as current; after that the last level is shown greyed (asleep) for
5 minutes, then the icon goes. Before the first frame after Halo starts there is
no icon.

`<toggle>` flips between 0 and 1 on consecutive frames. Glorious CORE shows it as
charging; the sources below say it isn't, and Halo ignores it. On its cable the
mouse sends no frames at all (from neither the cable nor the receiver), so while
`093a:821a` is present the last level heard is shown as charging, the same way
Logitech devices show a charge with no level ("about N% before it was plugged in").
Once the cable is gone that level is from before the charge, so Halo doesn't show it
as current again: until the first `06 FB` frame heard after the cable left, the icon
says "connected, battery level not reported yet" (no level, charging unknown). If no
frame comes within 6.5 minutes of unplugging (90 s + the 5-minute asleep window), the
icon goes. With a wall charger the PC sees no cable, and the icon goes asleep as above.

Sources (facts only, no code copied): tvollstaedt/glorious-i2-battery
`1ebd2d5c` README (GPL-2.0; derived from Glorious CORE 2.1.21's
`MouseI2DeviceHandler` and checked on the mouse, Linux), Krodity/glorious-i2
`381b15d7` `PROTOCOL.md` "Input reports" (MIT), and BatteryHub
`src/drivers/glorious_model_i2.cpp` at `2c90c5c0` (GPL-3.0, protocol reference
only; its device requests list the 8/0/0 report lengths). BatteryHub also lists
`093a:822d` / `822a` / `824d` / `826d` (Model O 2 / D 2 / O 2 Mini Wireless) on the
same frame, untested there; Halo leaves them out until an owner's Diagnostics shows
the same collection.

**Confirmed on hardware** with test build `7c8bb1bb` on the receiver: the level
matched Glorious CORE; with the cable plugged into the PC the icon showed charging
within seconds, and after unplugging the mouse's new level appeared straight away.
That build showed the pre-charge level as current until the new frame; the
"not reported yet" wait after unplugging came later, from review, and hasn't run on
the mouse. Untested: a wall charger (the icon should go asleep as described above) and the
Model O 2 / D 2 / O 2 Mini ids, which stay out.

### ASUS ROG mice on their own receiver

**Connection:** interface 0, vendor page, unnumbered `00 12 07` query:
Keris II Ace `0b05:1b16`, Harpe Ace Mini `0b05:1b63`, Harpe Ace Extreme
`0b05:1b67`, Keris II Origin `0b05:1c0c`, Keris II Origin KJP `0b05:1d4c`.

Source: `src/drivers/rog.cpp` (its model table comes from peripheral-battery-tray
and G-Helper). These are the receiver/cable ids of mice Halo already reads through
the OMNI receiver; they join the
[AsusProvider](../src/HaloBattery.Core/Providers/Vendors/AsusProvider.Protocol.cs)
`Known` table with a percentage level (scale 1) and keep the OMNI name, so the
mouse has one icon on either receiver. Untested in BatteryHub; in Halo only the Harpe
Ace Mini on its USB cable has been confirmed (below), the other ids and receivers are untested.

**Harpe Ace Mini on its USB cable confirmed on hardware** (#915): `0b05:1b63` is the id the mouse
shows on its cable (product 'ROG HARPE ACE MINI', interface 0, `ff01:0001`). The reply
`12 07 00 00 60 01 14 80 10 01 00 01` was read as 96 %, charging, the same level as ASUS Gear
Link. While charging the level rose from 79 % to 96 % in 1 % steps, the icon went away after
the cable was unplugged and came back charging when it was plugged in again. The mouse's own
2.4 GHz receiver and the other ids above are still untested in Halo.

Four more mice take the same `00 12 07` query on the vendor collection of
another interface, from qu1ncky/BatteryTray src/providers/devices/asus.rs @0d0cb99 (MIT)
(facts only; its own sources are G-Helper and OpenRGB's detector tables):
MD200 `0b05:1a24` (interface 2, percent), ProArt Mouse MD301 `0b05:1cd3`
receiver / `0b05:1cd5` cable (interface 3, percent), Gladius II Wireless
`0b05:18a0` (interface 2, quarters 0..4 shown as about 25 % steps) and Strix
Carry `0b05:18b4` (interface 1). The Strix Carry runs on AA cells: its quarter
level is at byte 6 after the `12 07` echo (byte 7 counting report id 0) and no
byte of its reply is read as charging. `AsusProvider.MouseInterfaces` holds the
interface per id; every other mouse is still asked on interface 0 only.
Untested on hardware there and in Halo.

### HyperX Pulsefire Haste 2 Core Mini Saga Pro and Dart

**Connection:** Haste 2 Core Wireless dongle `03f0:0ab5`, Haste 2 Mini dongle
`03f0:0da0`, Pulsefire Saga Pro `03f0:06bf` (vendor collection, interface 2);
Pulsefire Dart Kingston dongle `0951:16e1` (`ff00:0001`, interface 2, 65-byte
reports).

Source: `src/drivers/hyperx.cpp`. The Haste 2 Core, Mini and Saga Pro take the
same NGENUITY `52 01` link / `50 02` battery pair as the Haste 2 Wireless, so they
are new groups in
[`hyperx_ngenuity.json`](../src/HaloBattery.Core/Providers/Definitions/hyperx_ngenuity.json).
BatteryHub hardware-tested the Core Wireless and the Mini; a BatteryHub user tested
the Saga Pro. BatteryHub also ignores the first ~6 s of readings after the Core
Wireless powers on (it reports 40 % then); Halo does not port that settle window.
The Dart uses the heartbeat output report `00 51`, answered by
`51 00 00 03 <percent> <1 = charging>`; any other heartbeat reply (such as the
`51 00 02 ec 05` BatteryHub saw for minutes on real hardware) ends the exchange
without a level. It lives in
[`hyperx_dart.json`](../src/HaloBattery.Core/Providers/Definitions/hyperx_dart.json)
under the same HyperX Pulsefire Settings toggle. BatteryHub read the Dart's level
on hardware; charging was not observed.

### Rapoo VT mice from Rapoo HUB manifests

**Connection:** interface 1, `ff00:0002`, passive status reports.

Source: `src/drivers/rapoo.cpp`, `rapoo_protocol.h` and `docs/rapoo.md`. Nordic 54L
VT mice push report `07` (state at byte 7, percentage at byte 8; state 1 on
battery, 2 charging), the format the
[RapooProvider](../src/HaloBattery.Core/Providers/Vendors/RapooProvider.cs)
already reads for the VT7 Gen 2. Added receiver / cable pairs (one icon per mouse,
keyed by the receiver id): VT0 `1410`/`4610`, VT0 Max `1420`/`4620`, VT1
`1415`/`4615`, VT1 Max `1444`/`4644`, VT2 `1422`/`4622`, VT2 Max `1423`/`4623`, VT3
`1412`/`4612`, VT3 Max Gen 2 `1417`/`4617`, VT3 Max V2 `1b06`/`4b06`, VT3S
`1411`/`4611`, VT3S Max `1421`/`4621`, VT7 Max `1416`/`4616`, VT9 Gen 2
`1414`/`4614`, VT9 Max `1418`/`4618`, and the "Rapoo Gaming Device" receiver
`1214` (shown as a generic Rapoo wireless mouse). Older firmware pushes the
7-byte `bb b0 <mode> <dpi> <dpi> <state> <percent>` report instead; it is parsed
only for the VT3 Pro `1215`/`4415`, VT1 Pro Max `1233`/`4433`, VT3 Pro Max `1244`
and VT9 Air `1200` (a level above 100, such as `7f` while charging, is not a
reading). The tests replay BatteryHub's captured frames: VT3 Max Gen 2 receiver
`07 20 03 20 03 20 03 01 19 ...` (25 %) and cable `... 02 19 ...` (charging),
VT9 Gen 2 `07 10 03 40 06 40 06 01 64 ...`, and the VT1 Pro Max owner's
`bb b0 71 84 03 01 64` / `bb b0 71 84 03 02 5f`. BatteryHub hardware-tested the
VT3 Max Gen 2 and the VT9 Gen 2; the others are untested there. The VT3SE
(`189f`, a feature-report trigger) is not ported. State `3`, level `0`, the receiver's link bit and
the paired-mouse id were added later from BatteryTray: see
[Rapoo VT mice from BatteryTray](#rapoo-vt-mice-from-batterytray).

### Xenta receivers Inphic IN10 MAX family Attack Shark X8 Pro V6 X6 and IO Nova SE

**Connection:** `1d57:fa65`, `1d57:fa60` and `1d57:fa61` status collection
(`000a:0000`, or `ff00:0001` on the FA65 "8K HS Receiver" variant), passive
`03 <model> <event> <state> <level>` frames.

Source: `src/drivers/misc_mice.cpp` (PollXenta, its model table) and
`docs/inphic.md`. New model codes in the
[InphicProvider](../src/HaloBattery.Core/Providers/Vendors/InphicProvider.cs):
FA65 `73` Inphic IN10R MAX (`03 73 41 01 64`, hardware-tested in BatteryHub), `74`
Inphic IN10 MAX (Inphic HUB's model table, untested), `08` Attack Shark X8 Pro
(`03 08 40 01 41`, read by a BatteryHub user); FA60 `24` Attack Shark V6
(`03 24 41 01 64`) and `47` IO Nova SE (`03 47 40 01 64`); FA61 `10` Attack Shark
X6 (level in tens, a device request, untested). Event byte `41` is accepted only
for the codes captured with it (`73`, `74`, `24`). As in BatteryHub, an on-battery
level of these codes counts only when two frames in a row agree (within one
listening window or across polls), because the first frame after a link-up can
claim a false 100 %; charging and full frames need no second frame. Both frames
must come from the same HID path, and a receiver missing from one enumeration
forgets its last frame, so a frame from before a reconnect never confirms the
first one after it. Existing codes
keep their previous behaviour. The cable ids `fa55`, `2155` and the IO Nova SE cable
`2015`, and further Attack Shark, FURYCUBE, Delux, Inphic and MAMBASNAKE codes, came later from
BatteryTray: see [Xenta model codes and cables from BatteryTray](#xenta-model-codes-and-cables-from-batterytray).

### Rapoo VT mice from BatteryTray

**Connection:** interface 1, `ff00:0002`, passive status reports; each model has its own receiver
and cable id.

Source: qu1ncky/BatteryTray `src/providers/devices/passive_mice.rs` @0d0cb99 (MIT; facts only, own
code). Its model table comes from Rapoo Hub's hardware manifests and the hub's Nordic 54L report
decoder. Added receiver / cable pairs, read from report `07` like the rows in
[Rapoo VT mice from Rapoo HUB manifests](#rapoo-vt-mice-from-rapoo-hub-manifests) and shown on the
receiver's icon (the cable id is the model's own, so both name the same model): VT0 Air Max `14a1`/`46a1`, VT0 Max Master `144a`/`464a`, VT1S Max V2 `1b0a`/`4b0a`, VT1S V2 `146a`/`466a`, VT2 Air Max V2 `1b12`/`4b12`, VT2 Max Master V2 `1475`/`4675`, VT2 Max V2 `1b09`/`4b09`, VT2 V2 `1468`/`4668`, VT2K Max `14a4`/`46a4`, VT2S Air Max V2 `1b13`/`4b13`, VT2S Max Master V2 `1476`/`4676`, VT2S Max V2 `1b04`/`4b04`, VT2S V2 `145d`/`465d`, VT3 Air Max V2 `1b0c`/`4b0c`, VT3 Max Master V2 `146d`/`466d`, VT3 Pro V2 `14a5`/`46a5`, VT3 V2 `1462`/`4662`, VT3S Air Max `14a2`/`46a2`, VT3S Air Max V2 `1b0d`/`4b0d`, VT3S Max Master `144b`/`464b`, VT3S Max Master V2 `146e`/`466e`, VT3S Max V2 `1b07`/`4b07`, VT3S Pro V2 `14a6`/`46a6`, VT3S V2 `1464`/`4664`, VT4 Air Max V2 `1b14`/`4b14`, VT4 Max Master V2 `1477`/`4677`, VT4 Max V2 `1b03`/`4b03`, VT4 V2 `145b`/`465b`, VT6 `1451`/`4651`, VT6 Max `1452`/`4652`, VT7 Air Max V2 `1b0e`/`4b0e`, VT7 Max Master V2 `1470`/`4670`, VT7 Max V2 `1b05`/`4b05`, VT7 Pro V2 `14a7`/`46a7`, VT7 V2 `1460`/`4660`, VT7S Air Max V2 `1b0f`/`4b0f`, VT7S Max Master V2 `1471`/`4671`, VT7S Max V2 `1b02`/`4b02`, VT7S Pro V2 `14a8`/`46a8`, VT7S V2 `1459`/`4659`, VT8 Air Max V2 `1b15`/`4b15`, VT8 Max Master V2 `1478`/`4678`, VT8 Max V2 `1b0b`/`4b0b`, VT8 V2 `146c`/`466c`, VT9 Air Max V2 `1b10`/`4b10`, VT9 Max Master V2 `1473`/`4673`, VT9 Max V2 `1b08`/`4b08`, VT9 V2 `1466`/`4666`, VT9S Air Max V2 `1b11`/`4b11`, VT9S Max Master V2 `1474`/`4674`, VT9S Max V2 `1b01`/`4b01`, VT9S Pro V2 `14aa`/`46aa`, VT9S V2 `1453`/`4653`.
The VT9 Pro V2 gains its cable `46a9` (shown on the `14a9` icon). A VT9 Pro on receiver `1205` /
cable `4405` (OpenMouse's VT9 Pro captures, cited by BatteryTray, e.g. `bb b0 51 20 03 01 62` = 98 %)
pushes the older 7-byte `bb b0` report and gets only that parser, under its own `rapoo:1205` icon;
the original VT9 Pro on `185a` keeps its separate reader. BatteryTray marks none of these as tested
on hardware; owners' captures exist only for the VT3 Max Gen 2 and the VT9 Gen 2.

Reader changes for report `07` (every Nordic id; not the keyboard's `bd 01` report, not the `bb b0`
mice), from the same file:

- Byte 7 state `3` is charging, as in Rapoo Hub's decoder. Halo used to drop the frame (the golden
  corpus recorded that refusal for `07 02 01 d0 07 d0 07 03 64 ...`; its replay now pins the
  charging reading for that frame and returns the recorded refusal).
- Byte 8 level `0` means the mouse has not measured yet: the mouse is shown without a level instead
  of at 0 %, and the last level is kept in the reader's memory for the greyed reading.
- The low nibble of byte 1 is the link (0 receiver, 1 Bluetooth, 2 cable). In the receiver's 19-byte
  report, bit 7 of byte 18 says the mouse is linked; with it clear the level byte is not current, so
  the report is not a reading and the last level greys out as when the mouse sleeps (nothing is
  shown without an earlier level). Only reports of exactly 19 bytes are checked, and only on the
  receiver link: on the cable that byte is 0.
- Bytes 13-14 of reports of 15 bytes or more carry the paired mouse's own cable id, little-endian
  (`17 46` = `4617` from a VT3 Max receiver, `14 46` = `4614` from a VT9). When that id is the cable
  id of a report-07 mouse in the table, the icon takes that model's name (also on the generic
  `1214` receiver); the key and its history stay the receiver's. An unknown id, a receiver id, the
  V700DIY-98 keyboard, the older `bb b0` mice and the original VT9 Pro's cable leave the table name.
  The last level is kept together with the name of the reading it came from, so a greyed row never
  shows one mouse's level under another's name. When a report names another model than the one the
  kept level belongs to (the receiver was paired with another mouse), that level is dropped, also
  when the new mouse has no level yet; a report without a known paired id keeps it.

Not taken: BatteryTray's rule that a VT9 on its cable reporting "charging, 1 %" (power switch off)
has no level, its check that the link nibble is at most 2, and its `7f` = "charging, level not
known" reading of the `bb b0` report; the Incott mice on `093a:522c`/`622c` belong to another reader.

### Xenta model codes and cables from BatteryTray

**Connection:** `1d57:fa60` and `1d57:fa65` status collection as above; the mouse on its USB cable
as `1d57:fa55`, `2155`, `fa71`, `2015` (FA60 mice) or `2126` (the FA65 X8 Pro), same collections.

Source: qu1ncky/BatteryTray `src/providers/xenta.rs` @0d0cb99 (MIT; facts only, own code). Model
codes added on both FA60 and FA65 (BatteryTray reads every known code on either receiver; Halo's
earlier codes keep their per-receiver gate): `e5` Attack Shark V3 Pro (tested by BatteryTray on FA60
with its charging dock), `20` Delux M600 Pro (`03 20 40 01 4d` = 77 %), `50` Delux M900 Pro, `66`
FURYCUBE G3 (`03 66 41 01 50`), `05` FURYCUBE F1 Pro / F3 (`03 05 43 01 57`), and from the model
table of these brands' common web driver (bk-gmice.com): `c2` FURYCUBE F1, `c3` G9, `c9` G9 Pro, `77`
G11, `9f` G13S, `01` Attack Shark X3 Pro, `4d` X3, `85` X6, `b1` X1, `be` X11 Pro, `02` X8 SE, `06` X8
Plus, `ea` V3, `0e` G3 Pro (now hardware-verified on `fa60` with its `212c` USB cable), `3d` Delux M900 Mini, `92` Inphic IN6 SE, `42` Inphic IN9 and `bc`
MAMBASNAKE M3. The icon is named after the model the code is listed for. An on-battery level of
these codes counts only once two frames in a row agree, as for the BatteryHub codes above (except
`(fa60, 0e)`, which accepts a single frame once hardware-confirmed; its frame and receiver path
are still recorded, so a receiver that leaves or is replaced by another `fa60` drops the kept level
instead of showing it on the new one). Event
byte `41` is also accepted for `66`, and `43` only for `05`. A level up to 10 from `85` is not shown:
its `10` sibling counts in tens (BatteryTray's rule). On `fa65` a frame with no level keeps the last
level only while its code names the same model as the code that left it (the In9 Pro's own codes
`95`/`90`/`93`/`99` count as one model, since it changes the code with the frame type): an In9 Pro
charging frame after an Attack Shark V3 Pro's reading shows no level instead of the V3 Pro's.

State `02` (cable or dock): BatteryTray says the level byte is frozen there and shows none. For the
codes above Halo reads `02` as charging without taking that byte, so the last on-battery level stays
on screen, as for state `03`. Halo's own codes keep `02` = full (100 %, charging): that is INPHIC
HUB's own decoding (see [Inphic and Attack Shark mice](#inphic-and-attack-shark-mice-1d57-receivers)),
the golden corpus pins it, and no reporter's capture contradicts it (the X3 Max exception stays).
Model `10`: BatteryTray reads its state byte as the DPI stage. Halo keeps state `03` = charging,
because the R1 sent `03 10 40 03 07` while charging at 70 % in a hardware test (#567).

Cables: each cable id has its own icon (`inphic:fa55`, `inphic:2155`, `inphic:fa71`,
`inphic:2015`, `inphic:2126`), named after the mouse BatteryTray lists for it, and accepts the codes
of its receiver. BatteryTray hands a quiet receiver's slot to the cable; Halo does not fold the cable
into the receiver's icon, because no frame says which receiver the mouse was paired with (a wired
mouse next to a sleeping wireless one would take its icon). The receiver keeps being listened to
and keeps its own greyed reading.

### Thunderobot ML903 NearLink

**Connection:** NearLink receiver `369b:0024`, `ffa0:0002`, 64-byte input and
output reports.

Source: `src/drivers/ml903_nearlink.cpp`, captured from Thunderobot's software.
[`thunderobot.json`](../src/HaloBattery.Core/Providers/Definitions/thunderobot.json)
sends the output report `a0 02` (report id `a0`, 64 bytes) and accepts only a
64-byte `a1 02` reply with `02 25` at bytes 20-21; byte 22 is the percentage.
No charging field. Hardware-tested in BatteryHub (three queries returned 73 %).

### Ninjutso Ten and Ten Air

**Connection:** receiver `093a:eb01`, USB cable `093a:e020`, `ff01:0001` with a
16-byte feature report.

Source: `src/drivers/ninjutso.cpp` (from NinjaForce and
DrStopor/ninjutso-battery-tray).
[`ninjutso_ten.json`](../src/HaloBattery.Core/Providers/Definitions/ninjutso_ten.json)
sends feature report `06 <cmd> 00 00 01` and reads `GET_FEATURE 06` until it
echoes the command; byte 8 is the value. Commands `13` (online, 1 = linked), `12`
(percentage) and `11` (charging). It shares the Ninjutso / Sprime Settings
toggle. Hardware-tested in BatteryHub on a Ten Air (receiver and cable).
`093a:ea01`, another Ten / Ten Air mouse id on the same report-6 protocol in
OpenMouse-Project/mouse-protocol `src/ninjutso/index.ts` @fbb6b751 (AGPL-3.0,
facts only; not hardware-verified there), is read the same way as a cable under
its own icon (`ninjutso:ten:ea01`). **Unverified.**

### Sinowealth receiver Redragon M690 Pro and M602-KS

**Connection:** `258a:002f`, interface 1, `ff00:0001` with only an 8-byte
feature report.

Source: `src/drivers/sinowealth_receiver.cpp` (OpenMouse-Project mouse-protocol
notes for the M690 Pro). [`sinowealth.json`](../src/HaloBattery.Core/Providers/Definitions/sinowealth.json)
sends `05 80` and reads `GET_FEATURE 05` about 100 ms later (byte 2 = 1 while
linked), then `05 90`, answered by `05 90 11 <percent>`. The product id is shared
by other Sinowealth receivers, so only that exact collection layout and reply shape
count. No charging field. BatteryHub verified it on an M602-KS.

### FNATIC BOLT

**Connection:** receiver `2f0e:0203`, interface 1, `00ff:0001`, 65-byte input and
output reports.

Source: `src/drivers/fnatic_eweadn_x23.cpp` (from USBPcap captures).
[`fnatic.json`](../src/HaloBattery.Core/Providers/Definitions/fnatic.json) sends
`00 0c` and reads the 64-byte reply `0c <percent>`. The USB cable `2f0e:0204` is
never asked (BatteryHub notes its reply can say 100 % all along). BatteryHub infers
charging from the cable's presence; Halo does not, so charging stays unknown.
Not listed as hardware-tested in BatteryHub.

### Fantech Raigor dongles

**Connection:** `1ea7:0066` / `1ea7:0064`, `ffb5:0001`, 8-byte input and output
reports (report id `b5`).

Source: `src/drivers/raigor.cpp` (from tuttizpro218/t20-battery).
[`fantech_raigor.json`](../src/HaloBattery.Core/Providers/Definitions/fantech_raigor.json)
sends `b5 05 00 00 00 00 00 00`; the dongle streams its status page as
`b5 05 <addr> 04 <4 bytes>` frames and the chunk at address `94` carries the
percentage at byte 6 (BatteryHub's Raigor III: `35 09 40 38` = 64 %). A
`b5 67 ... <percent>` wake/heartbeat push (level at byte 7) also counts. The name
comes from the dongle's product string. The firmware reports no charging state.
Hardware-tested in BatteryHub on a Raigor III (`0066`); `0064` (Raigor II WG10
and other "2.4G Mouse" devices) is untested. BatteryHub also asks `32c2:0064` (an
untested device request) and, from its opt-in auto-detect pass, `32c2:0018`; those
are not ported. Shares the Fantech Settings toggle.

### EWEADN S9 RK M3 and MACHENIKE L9 X1 BeiYing protocol

**Connection:** VID `372e`, `ff00:0001` with a 64-byte feature report 3.
EWEADN receivers `1026`, `1033`, `103d`, `1055`; S9 Ultra / Pro / Max / Ultra+
cables `1027`, `1029`, `105e`, `108d`; RK M3 dongle `1019` and cable `102a`;
MACHENIKE L9 X1 receiver `101f` and cables `1020` / `104f`.

Source: `src/drivers/eweadn.cpp` (EWEADN's web driver, RK's web driver and
BrimDeck for the L9 X1).
[`eweadn_beiying.json`](../src/HaloBattery.Core/Providers/Definitions/eweadn_beiying.json)
sends `03 <sum> 50 00 <sn> <cmd> <sub>` (sum = low byte of bytes 1-63) and reads
`GET_FEATURE 03` up to three times, 100 ms apart (RK waits 200 ms first). The reply
`03 50 00 <len> <sn> ...` carries data from byte 6. EWEADN receivers first ask
`47 00` (byte 6 = 1 while linked), then `4f 81` (byte 6: charging in bit 7, the
percentage in bits 0-6); EWEADN cables skip the link check. RK and MACHENIKE use
sequence number 2 and accept the reply only when byte 5 is 1. This is a different
receiver family from the EWEADN hub receiver `089d:062f` above. BatteryHub
hardware-tested the S9 Pro 8K receiver `1026` (`4f 81` returned `5d`, 93 %) and
the RK M3 dongle `1019`; the other ids are untested there. Shares the EWEADN
Settings toggle.

### ROCCAT Kone Pro Air

**Connection:** dongle `1e7d:2c8e` (vendor page `ff00`), USB cable `1e7d:2c92`
(`ff13`, interface 1), 64-byte unnumbered reports.

Source: `src/drivers/roccat.cpp` (from eruption and OpenMouse-Project's Kone Pro Air
notes). [`roccat_kone.json`](../src/HaloBattery.Core/Providers/Definitions/roccat_kone.json)
sends `00 90 0a`; `90 0a 04 00 00 <percent>` is a reading, `90 0a 03` means
asleep. Not confirmed on hardware in BatteryHub. The
Kone XP Air uses a different protocol: see [ROCCAT Kone XP Air](#roccat-kone-xp-air).
Shares the ROCCAT Settings toggle.

Exact percent and charging flag: OpenMouse-Project/mouse-protocol
`src/roccat/index.ts` and `docs/roccat-kone-pro-air-testing.md` @fbb6b751 (AGPL-3.0,
facts only), written from konectl's protocol notes and checked on hardware on the
dongle and the cable, read the same answer further: byte 4 is `01` while the mouse is
powered over the cable, byte 6 is `01` while it charges, and byte 10 is the exact
percent (above 100 = unknown). Byte 5, which Halo read before, is the percent rounded
down to 10 % steps: `90 0a 04 00 00 32 00 00 e4 0a 36` is 54 % (byte 5 says 50), and
OpenMouse's own dongle capture `90 0a 04 00 00 14 01 00 44 0b 1c` is 28 % (byte 5 says
20) with the charging byte set and no cable power. Halo now reads byte 10 with byte 6
as the charging flag; when byte 10 is not 1-100 it shows byte 5 instead, still with
byte 6. A cable reply with byte 6 = `00` (`90 0a 04 00 01 64 00 ...`, full) is not
charging. Only a reply too short to carry byte 6 still counts the cable as charging.
Not tested on hardware in Halo.

### ROCCAT Kone XP Air

**Connection:** 2.4 GHz dongle `1e7d:2cb6` or the mouse's USB cable `1e7d:2cb2`,
vendor collection `ff03:ff00` on interface 2 with a 30-byte feature report on
both. Added for [#856](https://github.com/HeyOkay/HaloBattery/issues/856), whose
Diagnostics list that collection on the dongle and later on the cable. **The
dongle reading is confirmed on hardware** by that reporter: the level matched
Swarm II's, and charging showed with the mouse on its docking station. The cable
reader was added after their second file, which had only the cable plugged in
and no ROCCAT lines. **The cable reading is confirmed on hardware** too, with test
build 2 (`57821165`) in
[this comment](https://github.com/HeyOkay/HaloBattery/issues/856#issuecomment-8040255273):
the wired icon showed charging with a level close to Swarm II's. With the dongle
plugged in at the same time both icons showed, both charging. Raw replies from that
Diagnostics file: link check op `04` `06 00 00 08 00 ..` (no data) and op `05`
`06 00 00 08 09 (serial hidden) 01 00 00`, then dongle `06 01 44 08 11 01 00 3c ..`
and cable `06 00 44 08 11 01 00 3c ..`, each read as 60 %, charging (byte 6 `00`).
Their declared data lengths (`00`, `09`, `11`) cover every field the reader takes,
so the declared-length check added after review still reads them the same way (a
test replays them). That check and the 0 % rule below came after test build 2 and
were not run on hardware; no near-empty reading has been seen yet.

[`RoccatKoneXpAirProvider`](../src/HaloBattery.Core/Providers/Vendors/RoccatKoneXpAirProvider.cs)
uses one feature report, id `06`, both to send (SET) and to read (GET):

- request (30 bytes): `06 <target> <cmd> 07 00`, where `07` is a read and `00`
  the data length. Target `01` is the mouse behind the dongle, target `00` the
  dongle itself;
- reply: `06 <target> <cmd> <status> <length> <data from byte 5>`. Status `00` is
  busy, `08` is an answer, anything else is an error. Like Swarm, Halo waits 90 ms
  before the SET and 90 ms before the GET.
- the frame is always 30 bytes, and the dongle leaves older bytes behind the data
  a reply declares. Halo reads a field only when it lies inside the declared
  length (byte 4) and that length fits in the bytes that came back.

**Link check.** Before the mouse answers through the dongle, Swarm reads the
dongle's link state: target `00`, command `00`, op `04` and then op `05`. Halo
asks each again while the status is `00` (busy), 50 ms apart, at most 20 times
and for at most 3 s. An op-05 answer with status `08`, at least 9 declared data
bytes and byte 13 = `01` means the mouse is linked; bytes 5-12 of that answer are
the mouse's serial number. What Diagnostics print depends on the reply, not on
the request: only a reply shaped as a battery answer (report id `06`, byte 2 =
`44`) shows its data, and only inside its declared length (`(rest hidden)` after
it, where leftovers of an earlier op-05 answer can sit). Every other reply has
bytes 5-12 printed as `(serial hidden)`, whatever was asked, so a stale or
unexpected op-05 answer to op `04` or to the battery read can't print the serial.
An op-`04` answer that declares more data than came back stops the check before op
`05`. Without the link check the dongle answered status `0c` with no data to every
request for the mouse. A mouse that is not linked gets nothing sent.

**Battery.** Command `44`, read, target `01`. With status `08` and at least 3
declared data bytes, byte 6 is `00` on the cable / charging and `01` over the
2.4 GHz link, and byte 7 is the level in percent, which the firmware rounds to
10 % steps. Byte 6 above 1, a level above 100, another command, another target or
fewer than 3 declared data bytes (or a declared length longer than the reply) is
not a reading. A level of 0 is shown as 0 %: konexp's reading of the mouse firmware
(probable) maps everything under 3100 mV to 0 % before the rounding, so 0 is the
near-empty step, not a missing value. konexp also names bytes 13-14 as a raw ADC
value (probable); Halo does not use them.

**Never sent.** After the link check Swarm also writes command `4e`
(`01 00 00 ff`, "software active") and `00 00 00 ff` when it closes. Halo does not
send it: it is a write, not a read, and konexp leaves open which of Swarm's steps
the dongle needs. Halo sends only the two link-check reads and the `44` read;
never `49` (factory reset among other system functions), `01` (pairing), `12`
(bootloader), `31`-`34` (firmware) or any write to `4b`. The docking station
`1e7d:2cb8` (its own protocol) and the bootloader `2cb7` are never opened.

**Cable.** On `2cb2` the same `44` read goes to target `00` (the mouse itself) with
no link check, and the reply echoes target `00`; byte 6 is `00` there, so the icon
shows charging. It is the only request sent to the cable. The cable has its own
icon, "ROCCAT Kone XP Air (wired)" (`roccat:kone-xp-air:cable`): the op-05 serial
would tie a dongle to its mouse, but Halo does not read the cable's serial, so the
two are never merged. A cable that gives no level shows no icon; nothing is held.

**No fresh level** on the dongle (mouse off, asleep or not linked, status `0c`, no or a bad
reply): the last level stays greyed (asleep) for at most 300 s, then the icon
goes away. It is only kept for the same dongle (HID path); unplugging the dongle
drops it at once, and a dongle that never gave a level shows nothing.

Sources (protocol facts only, clean-room, no code copied):
cakebomb999/konexp `docs/PROTOCOL-XP-AIR.md`
@e95fbc4a08688f1eb54383448b9f2bef1d7272ab (GPL-3.0), from an analysis of Swarm's
"Kone XP Air" plugin, with reading confirmed on hardware over the cable and the
dongle (dongle firmware 1.07); and krisgfx9/Wireless-Device-Battery-Monitor
`src/drivers/roccat.cpp` and `roccat_xp_air_protocol.h`
@2c90c5c0b35dce82df7c3b0258453d1f63767e13 (GPL-3.0), not hardware-tested there.

### Motospeed X6

**Connection:** Realtek receivers `0bda:ffe0` / `0bda:fff2`, interface 4.

Source: `src/drivers/misc_mice.cpp` (from Jacobz888/LGSTrayBattery-MotospeedX6).
[`motospeed.json`](../src/HaloBattery.Core/Providers/Definitions/motospeed.json)
sends the output report `b5 06` (padded to the collection's output length) and
reads input report `b4`; byte 20 is the percentage, plus 128 while charging. The
cable `0bda:fff1` reports no battery and is not read. Not listed as
hardware-tested in BatteryHub.

### DAREU EM901X USB cable

**Connection:** `260d:1090`, `ff02:0002` command and `ff01:0000` reply collections.

Source: `src/drivers/dareu.cpp`. The cable takes the same feature `08 04` / input
`09 04` exchange as the receiver the
[DareuProvider](../src/HaloBattery.Core/Providers/Vendors/DareuProvider.cs)
already reads, so the id joins its table under its own key. BatteryHub
hardware-tested the battery reading on the cable.

### KLIM Blaze

**Connection:** 2.4 GHz CompX receiver `260d:1026` (named "Compx" / "2.4G Wireless
Receiver"); the owner's Diagnostics list `ff02:0002` and `ff01:0000` on interface 1,
next to `ff03:0000` and `ff04:0002`.

The [DareuProvider](../src/HaloBattery.Core/Providers/Vendors/DareuProvider.cs)
sends the same feature `08 04` / input `09 04` exchange as for the DAREU A950, under
its own key `dareu:260d1026`. Only the level byte differs: on this receiver it counts
0..10, so Halo multiplies it by 10 and refuses anything above 10. The scale comes from
the owner, whose own local patch of the 1.17 Python reader read a raw `9` as 90 %; the
owner also found that KLIM's own driver (`OemDrv.exe`) shows the byte times 10 (80 %
for `08`). KLIM's driver lists the same id and a wired `260d:1016`, which isn't read.

Confirmed in Halo by the owner with a test build of this reader: the icon's level was
right at 90 % and through a normal drain from 50 % to 20 %; a raw reply
`09 04 00 00 00 02 04 00 .. 42` read 40 %, matching their direct HID read; and with the
cable in, the icon showed charging while the history recorded the charge in 10 % steps.

### Perixx PERIBOARD-835 II

**Connection:** 2.4 GHz receiver `04F2:2219` (Chicony, product string `Perixx PB-735`: the
receiver is shared with the PERIBOARD-735). Over Bluetooth the keyboard is `04F2:2217` ("PB-835")
and Windows reports its level, which Halo already shows; that id is never opened.

The keyboard sends its level by itself: input report `07` with one data byte, the percentage,
on the receiver's interface 1 vendor collection `FF01:0001` (IN endpoint `0x82`). It is sent when
the keyboard is switched on and when the level changes, with no regular interval. The
[reader](../src/HaloBattery.Core/Providers/Vendors/PerixxProvider.cs) keeps one read-only handle on
that collection for as long as the receiver is plugged in and the type is on, and reads it
continuously on a background thread, so no report is missed between polls. It sends nothing to
the receiver: no output report and no feature report on any of its collections. A report `07`
with at least one data byte of 0-100 is the level; other reports are ignored, and the first few
distinct ones are written to Diagnostics. The receiver's reports carry no charging flag.
Only a receiver whose product string contains `Perixx` is opened.

The last report is the current level for as long as the receiver stays plugged in. Before the
first report after Halo starts, the last level from an earlier run is shown as a held reading:
drawn like a live one (`Online=true`, `PollingPaused=true`, as the Lofree Hyzen's waiting level),
but never a new reading, so it adds no history sample and raises no alert. With no saved level
there is no icon until the keyboard reports (switching it off and on makes it report). The level
and the UTC time it was heard (nothing else) are kept in `perixx-last-level.json` in Halo's data
folder (the portable folder in portable mode), written through a temporary file and only when
the level changes, and read once per start. Unplugging the receiver removes the icon and closes
the handle; the file stays. Turning the type off, sleep and exit close the handle too; a read or
open error closes it and it is reopened after a pause that grows from 5 s to 60 s. The `[perixx]`
Diagnostics lines show the listener (opened, reopened, closed), each report taken
(`push 07 37 -> 55%`), ignored reports, and the saved level loaded and written.

**On its USB cable from the PC.** While a Perixx `04F2:2218` device (the keyboard itself on its
cable; product string naming `Perixx` or `PB-835`, or none) is listed next to the receiver, the
receiver's row shows charging, on the same key and icon: the receiver is silent while the cable
is in, so this is the observed handoff. A charging 100 % is shown as full. Halo also sends Perixx
Console's battery request, the exact frame test builds 1-3 sent to the receiver (report id 0, then
`0A 89 93`, zero-padded to 65 bytes), to the cable's interface 2 collection on vendor page `FF05`,
once when the cable is seen and then at most once a minute, and reads its answers for about one
second. An answer `09 89 ..` with byte 6 (counted without the report id; a leading `00` is
skipped) at most 100 is the level: it replaces the row's level and is saved like a report from the
receiver. Byte 5 is not read. When the cable goes, charging ends at once, the row keeps the last
level, and the receiver's reports update it again. Nothing is ever written to the receiver, and
nothing is shown or sent for a cable without the receiver. The cable's HID list isn't known yet,
so Diagnostics list every `04F2:2218` collection (interface, usage page and usage, product
string) and the last few exchanges (`[perixx] cable 04F2:2218 interface 2 FF05:0001: sent 00 0a
89 93 (65 bytes) -> 65; reply 09 89 00 00 3f c0 3f 00 -> 63%`), with the report lengths of the
collection asked. Charging from a wall charger can't be seen: nothing changes on the receiver but
the level, which rises by single reports, and Halo doesn't treat a rising level as charging.

Added for [#866](https://github.com/HeyOkay/HaloBattery/issues/866). The report, its collection
and when it is sent are from the reporter's USB capture of the receiver
([comment](https://github.com/HeyOkay/HaloBattery/issues/866#issuecomment-8095078927)): after
switching the keyboard off and on, `07 37` (55 %) four times within about 20 ms, and Windows then
showed 55 % over Bluetooth too; later, in normal use, `07 36` (54 %) once, the only battery report
in a 30-minute capture; nothing was sent when typing resumed after about 14 minutes idle. The
same capture shows that `FF00:0001` has no input reports (only feature report 3, which times out)
and that `FF05:0001` (interface 2) never answers.

Perixx Console (`configure.perixx.com`, read 2026-12-18; facts only) reads the battery with an
output report `0A 89 93` on `FF05:0001`, answered `09 89 ..` with the level in byte 6, but it only
offers the USB cable (`04F2:2218`). Halo's test builds 1-3 sent that request to the receiver and
it never answered, so nothing is sent to the receiver.

**Test build 4 on hardware**
([comment](https://github.com/HeyOkay/HaloBattery/issues/866#issuecomment-8187175924)): the live
level works. After switching the keyboard off and on the icon showed 63 % (`push 07 3f -> 63%`
four times in the reporter's Diagnostics), and it followed a 1 % change; earlier, the receiver's
`07 37` matched the 55 % Windows showed over Bluetooth. After restarting Halo there was no icon at
all until the keyboard reported, although the saved 63 % was loaded: build 4 returned the saved
level as a plain offline row, which Halo treats as a disconnected device, and the taskbar widget's
One Ring mode (the default display) never draws one ("Hide disconnected devices" drops it from the
tray too). Test build 5 shows it as the held reading described above.

The same comment has the reporter's capture with the keyboard on its cable: with the cable from the
PC the keyboard appears as its own USB device `04F2:2218` and the receiver sends nothing; on the
cable, `0A 89 93` on interface 2 was answered 20 times out of 20 with `09 89 00 00 3f c0 3f 00 ..`
(report id 0 omitted; byte 6 `3f` = 63 %, the receiver's level; byte 5 was `c0` every time); when
the cable is unplugged the receiver sends `07 3f` four times, as at power-on. Charging from a wall
charger showed no flag at all: the level rose by single reports (`07 41` to `07 44`, about every
2 min 15 s) while the keyboard kept working through the receiver.

**Confirmed on hardware** with test build 5 (`34128ccb`), by the owner
([comment](https://github.com/HeyOkay/HaloBattery/issues/866#issuecomment-8225335864)): after
quitting and restarting Halo, with the keyboard on and the receiver plugged in, the icon came back
at the last level; with the keyboard on its cable from the PC the icon showed charging at once,
with a level close to the one before, and charging cleared at once when the cable was unplugged.
Their Diagnostics, taken on the cable, show the exchange:
`[perixx] cable 04F2:2218 interface 2 FF05:0001: sent 00 0a 89 93 (65 bytes) -> 65; reply 09 89 00 00 4b b4 4b 00 -> 75%`
(byte 5 was `b4` here and `c0` in the 63 % capture; it is still not read). With test build 4 the
level from the receiver matched what Windows showed over Bluetooth (63 %) and followed a 1 % drop.
Not tested: the level near or at 100 %, a charging 100 % shown as full, and the cable level
compared with Perixx Console. Charging from a wall charger is not shown, by design.

## Ported BatteryHub 2.4 GHz OEM headsets

Clean-room ports of BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at commit
`1f964ae12d515db57d58ed150707927ab30bf7b9` (v1.1.4). BatteryHub is a protocol reference only:
no code or comments were copied; the ids, collections, request and reply bytes and quirks below
were re-implemented from its drivers, docs and tests. Every request is a single read-only battery
or status query. Halo has not tested any of these devices on hardware.

### XIBERIA K03S Wireless 7.1

**Connection:** 2.4 GHz receiver `36F9:C001`, interface 0, product string exactly
`XIBERIA K03S Wireless 7.1`, vendor collection `ff90:0001` with 64-byte input and output reports.

Halo writes the BLK battery query `55 65 01` (zero-padded to 64 bytes) and reads at most 32 input
reports within one second. A 64-byte `55 65 <level> 02` is the level on battery (BatteryHub's
capture: `55 65 2D 02` = 45 %, matching the earcup display, not charging). `55 65 <level> 00` with a
level above 1 means the headset is on the charger: BatteryHub's capture `55 65 34 00` came with
charging power connected, but the number was never checked against the headset, so Halo shows
"charging" and the last battery level from before the cable went in (or "level not reported while
charging" when none is known), never that number. `55 65 00 00` and `55 65 01 00` are the receiver
echoing a query, not 0 % or 1 %, and every other state (03, 04, 1A, ...) is refused because it was
never seen on this receiver. A receiver that stops answering keeps the last level greyed for five
minutes, then the icon is dropped.

The receiver id is shared by other XIBERIA models (S21, K05S) and the K03S also ships with an
`36F9:F016` receiver; none of those are read. Source: BatteryHub `src/drivers/xiberia.cpp` and
`docs/xiberia-k03s.md`, hardware-tested there on Windows (discharging level and charging detection;
full charge, power-off and reconnect untested there).

Not ported: BatteryHub's `headset_chips.cpp` XIBERIA reader for `36F9:F001` (T10), `F002` (K06S),
`F008` (T7) and `F016` (K03S). BatteryHub uses it only in its off-by-default "Try to read unknown
devices" pass, from third-party sources, with two different query shapes and no hardware test of
its own; its K03S capture also shows the T7-style query being echoed rather than answered. Halo has
no equivalent opt-in pass, so these ids stay unread.

### HECATE G5 Max

**Connection:** USB cable `35BB:A211` or 2.4 GHz receiver `35BB:A00B`, vendor collection
`ff02:0002` with 64-byte input and output reports.

    cable     E0 35 BB 01 00 ...  ->  E0 35 BB 07 00 01 <level> <charging>
    receiver  D0 35 BB 01 00 ...  ->  D0 35 BB 0A 00 01 <level> <charging>

The level must be 1..100; a non-zero charging byte means charging. Both ids are one headset with
one icon. When the cable id is present only the cable is asked, as BatteryHub does. A silent
headset keeps its last level greyed for five minutes. HECATE's mice on other `35BB` ids stay with
the Pulsar/CompX reader, and the G2 Wireless 7.1 dongle (`35BB:A009` / `A209`) is not read (BatteryHub
lists no documented battery query for it). Source: BatteryHub `src/drivers/hecate_mojhon.cpp`
(`PollHecateG5`), whose comment says the protocol was captured from HECATE's software by a user and
verified on the headset over both connections; the file header itself says untested.

### ATK N9 V2 Ultimate / PRO / Ultra

**Connection:** 2.4 GHz dongles `373B:1262` (Ultimate), `373B:12D4` (PRO) and `373B:12D6` (Ultra),
vendor collection `ff90:0001` with 64-byte input and output reports (the dongles also expose
`ff82:0001`, which is never written).

Halo writes `55 65 01` (zero-padded to 64 bytes) and waits up to 1.5 s for `55 65 <level> <state>`:
state 02 on battery, 03 charging, 04 full (a level of 0 or above 100 then reads as 100), 1A headset
gone. `55 0A` means the headset is off. Off or gone shows no icon; a dongle that stops answering
keeps its last level greyed for five minutes. A dongle is listed only after a valid reply. The
readers share the ATK N9 Settings toggle. Source: BatteryHub `src/drivers/hub_5565_headsets.cpp`,
which takes the protocol from BrimDeck (`Brands/AtkHeadsets.cs`, after Voltide's provider, checked
there on an Ultimate dongle) and marks its own port untested.

Not ported from the same file: the VXE V1 (`10D6:0016`) and Havit H2039BG (`10D6:B011`), which
BatteryHub itself calls experimental. They are Actions `10D6` dongles with the same `ff90` / `ff82`
pair, and on that vendor's dongles a write to report `0x55` on `ff90` is a firmware-update trigger
(see [Actions ATS28xx dongles](#actions-ats28xx-dongles)), so Halo never writes to them. The MCHOSE
X9 and V9 Turbo+ from that file were already read by the MCHOSE reader.

### ATK N9 Pro cable and N9 Ultra

**Connection:** USB virtual COM port of the N9 Pro cable (`373B:11CA`), the first-generation N9 Ultra
receiver (`373B:1204`) and its cable (`373B:1203`).

The same serial exchange as the [ATK N9 Pro](#atk-n9-pro) receiver: 9600 baud 8N1, GET `02 00 04`
(link), then GET `02 00 03` (battery, bits 0..6 the level, bit 7 charging) only while linked. These
three ids are read by a second instance of the ATK N9 reader, so the N9 Pro receiver keeps its
recorded behaviour; for them a receiver that says the headset is off shows no icon. The N9 Ultra
reports its level in 10 % steps. Source: BatteryHub `src/drivers/atk_serial.cpp`, which takes the
ids and serial settings from ATK HUB's `n9-pro` model; BatteryHub lists the N9 Ultra receiver as
tested on hardware, the two cables are untested.

**Cable and receiver plugged in together:** both ports answer, and nothing in the exchange identifies
the headset: GETs 4 and 3 return only the link state and the battery byte, and no serial query is
known for these models. The only ids Halo has are the COM port name and the USB serial string of
the port's own device, which belongs to the receiver or the cable, not to the headset. So Halo does
not merge the two readings: the same headset then shows two icons, one per port (the N9 Pro receiver
from its own reader, the cable from the second instance). The keys of the three ported ids include
their product id (`atk_n9:11ca:<USB serial or COM port>`), so a receiver and a cable that report the
same USB serial string still get separate keys instead of sharing one that flips between the two
readings; the N9 Pro receiver keeps its recorded key `atk_n9:<USB serial or COM port>`. BatteryHub
also keeps them apart (it keys by product id). No one has tested the two connections together on
hardware.

### MCHOSE V9 Turbo Headset and V9 Turbo

**Connection:** 2.4 GHz dongles `3837:6009` (V9 Turbo Headset) and `3837:600D` (V9 Turbo), vendor
collections `ff90:0001` and `ff82:0001` (64-byte reports; `ff90` is asked first).

M HUB registers both ids with the V9 Turbo+'s "bare" profile: only the BLK read `55 65 01`, no AA
frame, decoded like the [MCHOSE X9](#mchose-x9) (2 on battery, 3 charging, 4 full, 26 asleep). They
are read by the MCHOSE reader with their own keys and the product string as the name. Source:
BatteryHub `src/drivers/mchose_v9turbo.cpp` (from M HUB's `audio.v9Turbo.readBattery`), where only
the V9 Turbo+ is hardware-tested; these two ids are untested there.

## Ported BatteryTray headsets

These additions take protocol facts (ids, byte layouts, request and answer shapes, timing) from
`qu1ncky/BatteryTray src/providers/<file>.rs @0d0cb99 (MIT)`, mainly `headset.rs`,
`devices/usb_headsets.rs`, `devices/centurion.rs`, `devices/razer_audio.rs` and `barracuda.rs`,
cross-checked against the sources named per device. No code was copied. BatteryTray marks none of these as tested, and none
has been confirmed in Halo: every row is Unverified. All exchanges are read-only.

### Corsair receivers and Virtuoso ids from BatteryTray

More receivers take the existing [`02 09 02 0F` exchange](#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless):
`1b1c:2a0f` (HS80 MAX) and `1b1c:2a03` (Virtuoso MAX, Xbox) on interface 4, and `1b1c:2a0c`
(HS80 MAX, Xbox), `1b1c:2a12` and `1b1c:2a05` (Void MAX Wireless v2, the second one for Xbox) on
interface 3, like the HS80 MAX v2. The interfaces and names are OpenLinkHub's
(`src/devices/devices.go` at `cad8201d`). Each receiver keeps its own key.

The [Virtuoso 64-byte property reads](#corsair-virtuoso-rgb-wireless-se--xt) also cover `1b1c:0a3f`
(Virtuoso SE on its cable: route `08` first, then `09` like `0a3d`), `1b1c:0a41` / `0a43` (Virtuoso RGB
Wireless on its cable: route `08` answers for the headset itself, with the 32-bit value frame of the
XT cable) and `1b1c:0a42` / `0a44` (its receivers: route `09` first). The HS80 RGB Wireless receiver
id `1b1c:0a73` is read like `0a6b` (target `09` on interface 3) but always asked and under its own
key; nothing ties it to the HS80 cable, so charging stays unknown for it.

### SteelSeries Arctis 9 later revision

`1038:12c4` is read like the Arctis 9 (`12c2`): the `00 20` exchange on interface 0. HeadsetControl
lists it as a later hardware revision, "reported, not verified on hardware"
(`lib/devices/steelseries_arctis_9.hpp` at `34831c9a`).

Not added from the same BatteryTray tables: `1038:1280`, which HeadsetControl names the Arctis Pro
GameDAC (a wired DAC; HeadsetControl issue 167 reports the Arctis 7 exchange failing on it), and
the Nova Elite ids `2246`, `2249`, `2270`, which the golden corpus pins as ignored (see
[SteelSeries Arctis Nova Elite](#steelseries-arctis-nova-elite)).

### Jabra Link 390 and Evolve variants

The other Jabra Direct ids of products Halo already reads take the [GN Protocol pass](#jabra-link-390-variant-and-evolve3-75-cable):
Link 390 `0b0e:2e50` (USB-A, UC) and `0b0e:2e56` (USB-C, UC) at the dongle address `04`; Evolve2 65
Flex on its cable `0b0e:2517` / `2518` / `2519` (UC / Data / MS) at the headset address `08`, which
carries GN Protocol on `ff00:0001`; Evolve3 75 on its cable `0b0e:2546` / `2547` (UC / Data) at `08`.
HeadsetControl (`lib/devices/jabra_link_390.hpp`, `jabra_evolve2_65_flex.hpp`, `jabra_evolve3_75.hpp`
at `34831c9a`) lists all ids of each product with one firmware and tests one of them.

### HyperX Cloud Flight and Cloud Alpha Wireless under the other vendor id

- Cloud Flight `0951:1749` is one more group in `Definitions/hyperx_cloud_flight.json`.
- Cloud Flight `03f0:0e90` (HP-era) and Cloud Alpha Wireless `0951:1743` / `0951:1765`
  (Kingston-era) are sibling definitions, `hyperx_cloud_flight_hp.json` and
  `hyperx_alpha_kingston.json`, with the exchanges, parsers and curve copied unchanged. They sit
  under the Settings toggle of their family. BatteryTray and LennardKittner/HyperHeadset
  (`45757661`, MIT) list `1743` / `1765` under HP's `03f0`. The hardware ids of HyperX's Windows
  driver for the Cloud Alpha Wireless, as driver databases list them, put both under Kingston's
  `0951` (next to `03f0:098d`), so Halo reads them there. HeadsetControl has neither id.

### FIFINE HT6

**Connection:** 2.4 GHz dongle `3142:00c3`, vendor collection `ff90:0001` (64-byte reports).

The dongle takes the [MCHOSE X9](#mchose-x9) status request, output report `55 65 01`, and
answers `55 65 <level> <status>`: `02` on battery, `03` charging, `04` full. Status `1a` means the
dongle has lost the headset (asleep or out of range). The last level then stays greyed for up to
300 s, and without an earlier level nothing is shown. Other `55 xx` reports (`55 0a` when the
headset is switched off) and statuses nobody has named are skipped. It sits under the MCHOSE V9
Pro headset toggle. Source: BatteryTray `headset.rs` (spec `fifine-ht6`).

### ASTRO A20 X on its USB cable

`046d:0b2e` is the A20 X itself on its USB cable ("A20 X - USB wired mode"). It speaks the same
`50 23 <len> 00` frames on `ffa0:0001` as the [transmitter](#logitech-g522-lightspeed-and-astro-a20-x),
but without a bridge: Root `getFeature(0104)` directly, then function 0 of the battery feature at
the index it returns (`[level][..][state]`, state 1 or 2 charging, 3 charged). A missing battery
feature or a refusal (`ff <index> 01`) gives no status. Cable and transmitter keep their own icons
and are both asked. Sources: HeadsetControl `lib/devices/logitech_astro_a20x.hpp` at `34831c9a` and
BatteryTray `devices/centurion.rs`.

### Razer Kraken V4 Pro and Kraken Kitty V3 Pro

The [Kraken V4](#razer-kraken-v4) GETs (`21` level, `2a` charging; domain `00` on the cable, `80`
behind the receiver) also read the Kraken V4 Pro (control hub `1532:0568`, headset on its cable
`1532:0567`) and the Kraken Kitty V3 Pro (dongle `1532:0588`, cable `1532:0587`). Their channel is
`ff14:0001`, or `ff00:0001` on the V4 Pro hub. Cable and receiver are both asked, each under its own
key, and a silent one keeps its last level greyed for up to 180 s. When the cable gives no charging
answer, charging stays unknown. The pair readers for `056b` / `056c` and the BlackShark V3 X keep
their recorded exchanges. Source: BatteryTray `devices/razer_audio.rs` (after OpenRazer pull request
2794, razer-kraken-v4-pro-linux and HeadsetControl pull request 587).

### Razer Barracuda X (2022): the headset's own notifications

Besides answering the voltage request, the Barracuda X headset sends RACE notifications through the
`0552` dongle by itself: frames of type `08` (`50 49 08 .. <length LE> <id> 02 01 <value>`) inside the
usual `01 80 <length>` input report. Id `21` carries the headset's own battery percentage and id `2a`,
sent right after it, the charger (`01` charging, `00` unplugged or stopped at full). Id `20` is the
link (`01` connected, `00` lost). The headset sends `21` / `2a` only when its level changes, so they
cannot be asked for.

Halo keeps a second, read-only handle open on the same collection and collects these notifications
in the background. Windows hands each open handle its own copy of an input report, so the poll's own
exchange is not disturbed. Once a percentage has been heard it replaces the voltage estimate, and a
heard charger state replaces the inferred one. A link event (lost or back) forgets both: away from the
dongle the headset may have charged or drained, and once back it stays quiet until its level next
changes, so the voltage estimate shows again until the first new `21`. A poll that gets no answer
keeps the last level Halo showed, greyed, as before. The listener
stops on a read error, when the dongle goes away, or when no poll has come for 15 minutes, and what
it heard goes with it: the next listener starts empty, so the voltage estimate shows until the
headset reports again. Source: BatteryTray `barracuda.rs` (found there by listening while plugging
the cable and switching the headset off and on). Not yet confirmed on hardware in Halo.
