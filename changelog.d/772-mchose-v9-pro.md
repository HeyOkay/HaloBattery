### Fixed

- MCHOSE V9 Pro: only open the `FF90:0001` control collection on the receiver when present, avoiding write errors on sibling vendor collections.
- MCHOSE V9 Pro: read direct USB cable connections (`0D8C:0343`, restricted to `MCHOSE V9 PRO HEADSET` on `FF90:0001`) under the same tray icon, using stable names (`MCHOSE V9 Pro` on the receiver and `MCHOSE V9 Pro (wired)` on the cable; intentional change from the 1.18 raw USB product string).
- MCHOSE V9 Pro: decode status `0x03` (charging), `0x04` (full), and `0x1A` (asleep, keeping the last live level greyed out for up to 300 s), and treat unknown codes such as `0x01` as unknown charging state (intentional change from 1.18).
