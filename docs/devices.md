# Supported devices

[Back to the README](../README.md). How a device is read, and the source of each protocol, is in [protocols.md](protocols.md).

**`yes`** means the level has actually been seen on the device - here, from a report, or from a user who tried it. **`no`** means the support was written from another tool's code and nobody has tried it on real hardware yet. **`likely`** means other models of the same family share the code, so they should work too - they just haven't been tried one at a time. Each device links to [notes on how its level is read](protocols.md).

| Device | Connection | Verified on hardware |
|---|---|---|
| [Endgame Gear XM2we](protocols.md#endgame-gear-xm2we) | Original 2.4 GHz receiver (3367:1961) | yes (battery and charging) |
| [8BitDo Pro 2, Pro 3, SN30 Pro, SF30 Pro in D-input mode](protocols.md#8bitdo-pro-2-pro-3-sn30-pro-sf30-pro-in-d-input-mode) | Bluetooth or USB | Pro 3 over Bluetooth |
| [8BitDo Ultimate 2 Wireless (XInput)](protocols.md#8bitdo-ultimate-2-wireless-xinput) | Bluetooth (level); 2.4 GHz receiver (`2dc8:310b`): level asked from the dongle; USB: gamepad only | Bluetooth: 60 % (reporter, #461); dongle level confirmed (#461, #520); XInput publishes no charging state, on the dongle or the cable |
| [8BitDo Ultimate 3C+ (XInput)](protocols.md#8bitdo-ultimate-3c-xinput) | 2.4 GHz receiver (`2dc8:2069`): level asked from the dongle; Bluetooth: Windows only | level confirmed on the reporter's unit (#553, 98 % and 89 % against Bluetooth 98 % and 90 %); XInput publishes no charging state |
| [8BitDo Ultimate 2 Wireless (DInput)](protocols.md#8bitdo-ultimate-2-wireless-dinput) | 2.4 GHz receiver or Bluetooth after B+Home (a USB cable forces XInput) | Level confirmed over the dongle (#520); the charging bit stayed clear with a charger connected, so charging is not shown |
| [Akko Verge S9 Ultra](protocols.md#akko-verge-s9-ultra) | 2.4 GHz dongle (36EB:1087); USB cable (36EB:0087) for charging | yes (battery and cable charging confirmed by reporter, #505) |
| [AM Infinity 8K (Angry Miao)](protocols.md#am-infinity-8k-angry-miao) | 2.4 GHz receiver | no |
| [AJAZZ AJ159 PRO](protocols.md#ajazz-aj159-pro) | 8K receiver (3151:402d) | yes (level only; no charging flag) |
| [Kysona Uranus / HP Professor 1](protocols.md#ajazz-aj159-pro) | 2.4 GHz receiver (3151:5031) | yes (level only; no charging flag; #615) |
| [Astro A50 Gen 5 (Logitech 046D:0B1C)](protocols.md#astro-a50-gen-5-logitech-046d0b1c) | Base station | no |
| [ASUS ROG Gladius III Aimpoint and other ROG / TUF wireless mice (list in `providers/asus.py`)](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz / 8K receiver or USB cable | yes on 8K; 1K/wired untried |
| [ASUS ROG Harpe II Ace / Harpe II Extreme](protocols.md#asus-rog-harpe-ii-ace--harpe-ii-extreme) | 2.4 GHz receiver or USB cable | Harpe II Ace on its receiver |
| [ASUS ROG Azoth 96 HE](hid-target-safety.md#asus-shared-speednova-receiver) | Shared SPEEDNOVA receiver, paired `1C12` | Level and charging confirmed in #238 test build; no new hardware retest |
| [ASUS ROG Azoth X](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver (0B05:1ACE) | yes (level confirmed by reporter) |
| [ASUS ROG Pelta](protocols.md#asus-rog-pelta) | 2.4 GHz receiver (`0B05:1B84`) | yes: level (53 %) and charging on the dongle (#678) |
| [ASUS TUF Gaming H3 Wireless](protocols.md#asus-tuf-gaming-h3-wireless) | 2.4 GHz dongle (0B05:1963) | yes (level and charging) |
| [ASUS ROG Strix Scope RX TKL Wireless (Deluxe)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | 2.4 GHz dongle (0B05:1A07) | yes (level and charging confirmed by reporter on a Deluxe, #693) |
| [ASUS ROG Raikiri II](protocols.md#asus-rog-raikiri-ii) | 2.4 GHz receiver, vendor collection (0B05:1C92) | yes (level and charging confirmed by reporter) |
| [ATK N9 Pro](protocols.md#atk-n9-pro) | 2.4 GHz receiver (`373B:11CB`), serial port | yes: level matches ATK's app, and charging is shown over the dongle while the headset is plugged in (#621) |
| [ATK V75X](protocols.md#atk-v75x) | 2.4 GHz receiver and USB cable | author-confirmed battery and charging on both |
| [Redragon K1NG M999, AJAZZ AK992, Akko V9 Dash Pro / Dash V9 Ultra](protocols.md#evision-family-receivers) | 2.4 GHz receiver (`320f:226f`, `320f:50c3`, `38ee:000c`, `38ee:000f`) | no |
| [Audeze Maxwell](protocols.md#audeze-maxwell) | 2.4 GHz dongle or USB-C cable | yes |
| [Bluetooth devices, tested on the 1MORE SonoFlow headset (users also report Audio-Technica and JBL Tune 760NC headphones working)](protocols.md#bluetooth-devices-tested-on-the-1more-sonoflow-headset) | Bluetooth (on by default, can be turned off in the menu) | yes (level); charging state from Windows: no |
| [AirPods, AirPods Pro (experimental, off by default)](protocols.md#airpods-experimental) | Bluetooth LE advertisement, listen only | no (layout checked against a live AirPods 3 advertisement; the app reading itself untested) |
| [Google Fast Pair earbuds, e.g. Pixel Buds (experimental, off by default)](protocols.md#google-fast-pair-earbuds-experimental) | Bluetooth LE advertisement, listen only | no (written from Google's specification) |
| [IO Graphite 2 Pro Wireless](protocols.md#bluetooth-devices-tested-on-the-1more-sonoflow-headset) | Bluetooth | yes (level reported by an owner, [#490](https://github.com/HeyOkay/HaloBattery/issues/490)); charging: no |
| [Arbiter Studio Akitsu / 3950 / Medium](protocols.md#arbiter-studio-akitsu) | 8K receiver or USB cable | unverified |
| [Areson/Redragon M915RGB-WL, M913, Xtrfy M4 RGB Wireless](protocols.md#areson-redragon-m915-m913) | 2.4 GHz receiver | unverified |
| [Sharkoon Skiller SGM50W, Zenith Pro](protocols.md#compx-sharkoon-and-zenith) | 2.4 GHz receiver (`260d:1125`, `260d:1114`) or Zenith USB cable (`1143`) | no |
| [CHERRY MX 3.0S Wireless](protocols.md#cherry-mx-30s-wireless) | 2.4 GHz receiver or USB cable | unverified |
| [Machenike L7 Arctic / L7 Mix](protocols.md#machenike-l7) | 2.4 GHz receiver or USB cable | unverified |
| [MOONDROP GM01 Pro](protocols.md#moondrop-gm01-pro) | 2.4 GHz dongle or USB cable | unverified |
| [MSI VERSA PRO WIRELESS / STRIKE PRO WIRELESS](protocols.md#msi-versa-pro-wireless-and-strike-pro-wireless) | 2.4 GHz receiver or USB cable | yes (level and external power state, contributor hardware) |
| [MSI VERSA 300 ELITE, Clutch GM31 / GM41](protocols.md#msi-versa-300-elite-clutch-gm31-gm41) | 2.4 GHz receiver or USB cable | unverified |
| [Ninjutso Sora V2; Sprime PM1](protocols.md#ninjutso-sora-v2-sprime-pm1) | 2.4 GHz receiver or USB cable | unverified |
| [Corsair Dark Core RGB Pro SE](protocols.md#corsair-dark-core-rgb-pro-se) | 2.4 GHz dongle | yes |
| [Corsair M65 RGB Ultra Wireless](protocols.md#corsair-m65-rgb-ultra-wireless) | Slipstream receiver or USB cable | yes (battery and charging) |
| [Corsair SABRE v3 PRO Ultralight](protocols.md#corsair-sabre-v3-pro-ultralight) | 2.4 GHz Slipstream receiver (`1B1C:2B42`) or USB cable (`1B1C:2B43`) | yes (level and charging; receiver and cable, tested by @ahyuk44-gif) |
| [Corsair Virtuoso RGB Wireless SE / XT](protocols.md#corsair-virtuoso-rgb-wireless-se--xt) | Slipstream receiver or USB cable | yes for the SE on the Multi-Device receiver; XT untried |
| [Corsair Void Elite Wireless](protocols.md#corsair-void-elite-wireless) | 2.4 GHz receiver | likely |
| [Corsair HS80 RGB Wireless (original)](protocols.md#corsair-hs80-rgb-wireless-original) | Direct USB cable or 2.4 GHz receiver | yes (charging inferred when connected by USB) |
| [Corsair Void v2 Wireless, Virtuoso Max Wireless, HS80 Max Wireless](protocols.md#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless) | Wireless receiver | no |
| [Cooler Master MM712 / MM731](protocols.md#cooler-master-mm712-mm731) | 2.4 GHz receiver or USB cable | unverified |
| [Darmoshark N5](protocols.md#darmoshark-n5) | 2.4 GHz receiver (1915:0723) or USB cable | yes (level confirmed by reporter; charging unknown) |
| [Darmoshark N3 / M3 / M3S](protocols.md#darmoshark-n3-m3-m3s-telink) | 2.4 GHz receiver (248a:ff30, ff31) or USB cable (248a:ff10, ff12, ff18) | unverified (public protocol, waiting for a hardware report) |
| [Waizowl OGM Pro V2](protocols.md#waizowl-ogm-pro-v2) | OGM 8K 2.4 GHz receiver (`1915:0728`) or USB cable (`1915:07A2`) | yes (level on the receiver; charging unknown on the receiver, shown as charging on the cable) |
| [Endgame Gear XM2w 4K, OP1w 4K (4K dongle)](protocols.md#endgame-gear-xm2w-4k-op1w-4k-4k-dongle) | 4K dongle; disabled in 1.17.0 | no; correction pending |
| [DJI Mic Mini 2](protocols.md#dji-mic-mini-2) | USB receiver, interface 6 with WinUSB | yes |
| [G-Wolves HSK Pro ACE and the other models with a receiver of their own](protocols.md#g-wolves-hsk-pro-ace-and-the-other-models-with-a-receiver-of-their-own) | The model's own receiver or USB cable | no |
| [G-Wolves WARG, HTS Plus (Pro), HTXU, Lycan, Fenrir Pro / Asym, HTX Mini](protocols.md#g-wolves-warg-hts-plus-pro-htxu-lycan-fenrir-pro--asym-htx-mini) | 8K receiver or USB cable | no |
| [Fantech Helios Go XD5; Redragon Invader Pro; VGN F1 (1K receiver)](protocols.md#fantech-helios-go-xd5-redragon-invader-pro) | 2.4 GHz receiver (`25A7:FA7C`) or USB cable (`25A7:FA7B`) | VGN F1: yes (level and charging, #672); Fantech and Redragon unverified |
| [Fractal Design Scape](protocols.md#fractal-design-scape) | 2.4 GHz dongle or USB-C cable | unverified |
| [GANSS GS3075T](protocols.md#ganss-gs3075t) | 2.4 GHz receiver (0C45:FEFE) | yes (level and charging) |
| [FlyDigi Vader 5 Pro](protocols.md#flydigi-vader-5-pro) | Vendor HID `37D7:2401`, `FFA0:0001`; no connected XInput slots | yes (100% and 80% readings, 20% steps; cable/dock charging) |
| [GameSir G7 Pro; FlyDigi Vader Pro (tested by users)](protocols.md#gamesir-g7-pro-flydigi-vader-pro) | 2.4 GHz receiver (shows up as an Xbox controller) | yes |
| [GameSir G7 Pro 8K (Aimlabs and other editions)](protocols.md#gamesir-g7-pro-8k) | 2.4 GHz dongle, USB cable or charging dock (shows up as an Xbox 360 controller); one controller in both XInput and Windows.Gaming.Input | yes (Aimlabs edition) |
| [GameSir Cyclone 2](protocols.md#gamesir-g7-pro-8k) | 2.4 GHz receiver (`3537:100b`) or charging identity (`3537:0575`); both show up as an Xbox 360 controller | receiver and charging confirmed by reporter (86 %, matching GameSir Connect) |
| [Glorious Model O / O- / D / D- Wireless](protocols.md#glorious-model-o-o--d-and-d--wireless) | 2.4 GHz receiver | Model O: level and charging (reporter, #281); O-: confirmed by its owner; D/D- untried |
| [BEITONG KP40D](protocols.md#beitong-kp40d) | 2.4 GHz receiver (`20bc:515c`); one controller in both XInput and Windows.Gaming.Input, one matching receiver | yes |
| [Hitscan Hyperlight](protocols.md#hitscan-hyperlight) | 2.4 GHz receiver or USB cable | no |
| [Inphic In9 Pro and IN6, Attack Shark X11 / R1 / X3 Max](protocols.md#inphic-and-attack-shark-mice-1d57-receivers) | 2.4 GHz receiver (`1d57:fa65`, `1d57:fa60`); the IN6 also on its charging cable (`1d57:fa41`) | yes, including R1 charging; IN6 level and charging on the cable (#691) |
| [HyperX Cloud Alpha 2](protocols.md#hyperx-cloud-alpha-2) | 2.4 GHz station | yes |
| [HyperX Cloud Core Wireless](protocols.md#hyperx-cloud-core-wireless) | 2.4 GHz dongle or USB-C | likely |
| [HyperX Cloud II Core Wireless](protocols.md#hyperx-cloud-ii-core-wireless) | 2.4 GHz dongle or USB cable | yes |
| [HyperX Cloud II Wireless](protocols.md#hyperx-cloud-ii-wireless) | 2.4 GHz dongle | no |
| [HyperX Cloud II Wireless (Kingston revision)](protocols.md#hyperx-cloud-ii-wireless) | 2.4 GHz dongle (`0951:1718`) | yes |
| [HyperX Cloud III S Wireless](protocols.md#hyperx-cloud-iii-s-wireless) | 2.4 GHz dongle | yes |
| [HyperX Cloud III Wireless](protocols.md#hyperx-cloud-iii-wireless) (03F0:0FCC receiver) | 2.4 GHz dongle | yes (level and charging confirmed by reporter) |
| [HyperX Cloud III Wireless](protocols.md#hyperx-cloud-iii-wireless) | 2.4 GHz dongle | no |
| [HyperX Pulsefire Haste Wireless (original)](protocols.md#hyperx-pulsefire-haste-wireless-original) | 2.4 GHz receiver (`03f0:028e`) or USB cable (`048e`) | no |
| [JBL Quantum 910 Wireless](protocols.md#jbl-quantum-910-wireless) | 2.4 GHz dongle | yes |
| [JBL Quantum 520 / 650 / 850 / 950 Wireless (and X variants)](protocols.md#jbl-quantum-hidv3-520-650-850-950) | 2.4 GHz receiver or USB cable | unverified in the app (WDBM tested a 650) |
| [JBL Quantum 350 Wireless](protocols.md#jbl-quantum-350-wireless) | 2.4 GHz receiver (`0ecb:206b`) | level only; charging not exposed |
| [JBL Quantum 360 / 610 / 810 Wireless](protocols.md#jbl-quantum-350-wireless) | 2.4 GHz receiver (`0ecb:2115` / `205c` / `2069`) | no |
| [Keychron Ultra-Link 8K, Keychron M5](protocols.md#keychron-ultra-link-8k-keychron-m5) | 2.4 GHz receiver and USB cable | level confirmed on hardware (M6 8K and G4); charging confirmed in the app on the G4, not yet on the M6 8K (#373) |
| [IO Aurora](protocols.md#io-aurora) | 2.4 GHz receiver (`3554:fb08`), cable (`3554:fb09`) | yes (level and charging) |
| [LAMZU Maya X](protocols.md#lamzu-maya-x) | 8K dongle or USB cable | yes |
| [LAMZU Atlantis V2](protocols.md#lamzu-atlantis-v2) | 2.4 GHz receiver (3554:F50D) or USB cable (3554:F50F) | yes (level and charging) |
| [Lofree Hyzen](protocols.md#lofree-hyzen) | 2.4 GHz dongle | no |
| [Lofree Flow Lite84](protocols.md#lofree-flow-lite84) | 2.4 GHz dongle | yes (level and charging confirmed on test build 1 by reporter, #557) |
| [ROYUAN 2.4 GHz keyboards and Epomaker G84 HE](protocols.md#royuan-24-ghz-keyboards-31514011) | 2.4 GHz receiver (3151:4011, reported on an Epomaker TH80 ISO; 3151:5038, tested on one Epomaker G84 HE); USB cable for charging (3151:4015, 3151:5030) | yes (level and wired-mode charging confirmed by reporter, #560; 3151:5038 level and wired-mode detection on one unit; on 3151:5038 the level is the receiver's cached byte: stale while the keyboard sleeps and inflated by about 17 points while a charger is connected, so charging from a charger without a PC is not detected and the level is not shown on the PC cable); receiver charging remains unknown |
| [Logitech (more HID++ 2.0 devices, older HID++ 1.0 keyboards and mice, G-series headsets)](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | Lightspeed, Unifying or Bolt receiver | likely |
| [Logitech G PRO X 2 LIGHTSPEED](protocols.md#logitech-g-pro-x-2-lightspeed) | 2.4 GHz receiver | yes |
| [Logitech G321 LIGHTSPEED](protocols.md#logitech-g321-lightspeed) | 2.4 GHz receiver (046D:0B39) | yes: level on the dongle, also with the cable in (#654); no charging flag on this receiver; Bluetooth level works through Windows |
| [Logitech PRO X 3 LIGHTSPEED](protocols.md#logitech-g-pro-x-2-lightspeed) | 2.4 GHz receiver; disabled in 1.17.0 | no; protocol investigation pending |
| [Logitech G502 LIGHTSPEED, G502 X PLUS](protocols.md#logitech-g502-lightspeed-g502-x-plus) | Lightspeed receiver | yes |
| [Logitech G PRO X3 SUPERSTRIKE (mouse)](protocols.md#logitech-g-pro-x3-superstrike) | LIGHTSPEED receiver (`046d:c54f`); USB cable (`046d:c0a9`) | author-confirmed: wireless battery, charging, power-off/reconnect; wired battery and charging, on the previous build and again on the merged one (#504 follow-up); low-battery alert untested |
| [Logitech G435 LIGHTSPEED (046D:0ACB, Realtek receiver)](protocols.md#logitech-g435-lightspeed-046d0acb-realtek-receiver) | LIGHTSPEED receiver | yes (approximate level; charging unknown) |
| [Logitech MX Revolution](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | 2.4 GHz receiver (`046D:C525`) | yes (reporter confirmed) |
| [MCHOSE A5 Pro / Pro Max](protocols.md#mchose-a5-pro-max) | 2.4 GHz receiver or USB cable | yes (Pro Max); the A5 Pro ids are untested |
| [MCHOSE A7 V2 Ultra](protocols.md#mchose-a7-v2-ultra) | 2.4 GHz receiver | no |
| [MCHOSE A7 V2 Pro](protocols.md#mchose-a7-v2-pro) | 2.4 GHz receiver (`3837:100A`) or USB cable (`3837:4018`) | level and charging confirmed on one unit |
| [MCHOSE G7](protocols.md#mchose-g7) | USB (chip 'YJX-CHIP') | yes |
| [Attack Shark R5 Ultra](protocols.md#attack-shark-r5-ultra) | 2.4 GHz receiver (373E:0047) | yes (level confirmed; charging unverified) |
| [Attack Shark X820 Ultra](protocols.md#attack-shark-r5-ultra) | 2.4 GHz receiver (3151:5006) | yes (level confirmed; charging unknown) |
| [MCHOSE M7 Ultra](protocols.md#mchose-m7-ultra) | 2.4 GHz receiver | yes |
| [MCHOSE K99 V3](protocols.md#mchose-k99-v3-24-ghz) | 2.4 GHz receiver (`3837:3033`) | yes (tested by @Kolomhon) |
| [MCHOSE K87 V3](protocols.md#mchose-k87-v3-24-ghz-receiver) | 2.4 GHz receiver (`3837:1015`) | level and charging confirmed on the reporter's hardware (#618) |
| [MCHOSE R9](protocols.md#mchose-r9) | 2.4 GHz dongle (`3837:6013`) | level and charging confirmed on the reporter's hardware (#618) |
| [MCHOSE G75 Pro, AULA F99 Pro](protocols.md#mchose-g75-pro-or-aula-f99-pro) | Compx 2.4 GHz receiver (`3554:FA09`), shown as "Compx 2.4 GHz keyboard" | yes (level on a G75 Pro and an AULA F99 Pro; charging not observed) |
| [MCHOSE X9](protocols.md#mchose-x9) | 2.4 GHz dongle | yes (level, also on Windows: #458); charging unobserved |
| [Nintendo Switch Pro Controller, Joy-Con (L) / (R)](protocols.md#nintendo-switch-pro-controller-joy-con-l--r) | Bluetooth | no |
| [Ninjutso Sora V3](protocols.md#ninjutso-sora-v3-093aeb02) | 2.4 GHz receiver (`093a:eb02`) or USB cable (`093a:e010`) | yes (battery and charging; wireless and cable, tested by @Cynersi) |
| [NZXT Lift Elite Wireless](protocols.md#nzxt-lift-elite-wireless-1e712101) | 2.4 GHz receiver and USB cable | yes |
| [Pulsar X2N CrazyLight and the other mice on the 8K Dongle Gen.2](protocols.md#pulsar-mice-on-the-8k-dongle-gen2-model-names) | 8K dongle (3710:5406) or USB cable (3710:3510) | yes (X2N CrazyLight Mini, dongle and cable) |
| [Pulsar X2 CrazyLight Medium and the other mice on the LED 8K Dongle Gen.2](protocols.md#pulsar-mice-on-the-8k-dongle-gen2-model-names) | LED 8K dongle (3710:5502), USB cable (3710:3524) | yes: level within 1-2 points of Pulsar's software and charging on the cable (#660) |
| [Pulsar X2 V2 Mini, Pulsar X2 CrazyLight Mini, ATK VXE R1 SE+, VXE R1 Pro Max, Taidu TSG808](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz dongle and USB cable | yes |
| [Dark Project ME5 Pro](protocols.md#dark-project-me5-pro) | 2.4 GHz 8K receiver (`3554:F5BC`) and USB cable (`3554:FB2D`) | 8K receiver level confirmed. USB charging level estimated from the last reading and the manufacturer's charging rates. |
| [Zaopin Z2 4K](protocols.md#zaopin-z2-4k) | 2.4 GHz 4K receiver, USB-C, and Bluetooth LE | yes |
| [Pulsar, ATK / VXE, Redragon M916/M913, HECATE](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver and USB cable | mixed (some confirmed) |
| [Redragon M916 Pro 4K](protocols.md#redragon-m916-pro-4k) | 1K/4K receivers (`3554:F54C/F54F/F55F`), cable (`3554:F54E`) | F54F receiver level: yes (70%); charging: no; F54C/F55F receivers and F54E cable: no |
| [Plantronics Voyager 8200 UC (BT600 adapter)](protocols.md#plantronics-voyager-8200-uc-bt600-adapter) | Bluetooth headset through the BT600 USB adapter | confirmed |
| [Royal Kludge MG6 Pro](protocols.md#royal-kludge-mg6-pro) | 2.4 GHz receiver or USB cable | unverified |
| [Razer Barracuda Pro (2.4 GHz)](protocols.md#razer-barracuda-pro-24-ghz) | 2.4 GHz dongle | yes |
| [Razer Basilisk V3 Pro, Razer Basilisk Ultimate (tested by users)](protocols.md#razer-basilisk-v3-pro-razer-basilisk-ultimate) | 2.4 GHz receiver | yes |
| [Razer Basilisk V4 Pro](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver (`1532:00E3`) or USB cable (`1532:00E2`) | yes (level and charging, reporter hardware; wireless 53 % matched Synapse) |
| [Razer BlackShark V2 HyperSpeed](protocols.md#razer-blackshark-v2-hyperspeed-mediatek) | 2.4 GHz receiver (`1532:0565`) or USB-C cable (`1532:056E`) | yes (level and charging confirmed by reporter) |
| [Razer BlackShark V2 Pro (2020)](protocols.md#razer-blackshark-v2-pro-2020) | 2.4 GHz receiver | yes |
| [Razer BlackShark V2 Pro (2023)](protocols.md#razer-blackshark-v2-pro-2023) | 2.4 GHz receiver | yes |
| [Razer BlackShark V3](protocols.md#razer-blackshark-v3-blackshark-v3-pro) | 2.4 GHz receiver (1532:057A) | unverified |
| [Razer BlackShark V3 Pro](protocols.md#razer-blackshark-v3-blackshark-v3-pro) | 2.4 GHz receiver (1532:0577) | tray icon and charging animation confirmed by reporter in #519 |
| [Razer BlackShark V3 X HyperSpeed](protocols.md#razer-blackshark-v3-x-hyperspeed) | 2.4 GHz receiver (1532:057D) or USB cable (1532:057C) | yes (battery and charging) |
| [Razer BlackShark V3 X Xbox](protocols.md#razer-blackshark-v3-x-hyperspeed) | 2.4 GHz receiver (1532:0A5B) | battery and charging confirmed on one unit on the 2.4 GHz link; in USB mode on a PC (1532:0A54, no ff82 collection) nothing is read |
| [Razer BlackWidow V3 Pro](protocols.md#razer-blackwidow-v3-pro) | 2.4 GHz receiver or USB cable | no |
| [Razer DeathAdder V4 Pro](protocols.md#razer-deathadder-v4-pro) | 2.4 GHz receiver | yes |
| [Razer DeathStalker V2 Pro TKL](protocols.md#razer-deathstalker-v2-pro-tkl) | HyperSpeed receiver or USB cable | yes |
| [Razer DeathStalker V2 Pro, BlackWidow V3 Mini, V4 Mini and V4 Tenkeyless HyperSpeed](protocols.md#razer-deathstalker-v2-pro-blackwidow-v3-mini-v4-mini-and-v4-tenkeyless-hyperspeed) | HyperSpeed receiver or USB cable | no |
| [Razer BlackWidow V4 Low-profile HyperSpeed](protocols.md#razer-deathstalker-v2-pro-blackwidow-v3-mini-v4-mini-and-v4-tenkeyless-hyperspeed) | HyperSpeed receiver (1532:02C9) or USB cable (1532:02CC) | level on the receiver confirmed (#703); charging and the cable not yet |
| [Razer Hammerhead V3 X HyperSpeed](protocols.md#razer-hammerhead-v3-x-hyperspeed) | 2.4 GHz charging-case receiver (`1532:0A64`) | yes (earbud battery level); charging and docked-in-case behaviour: no |
| [Razer Kraken V4](protocols.md#razer-kraken-v4) | 2.4 GHz receiver (1532:056C) or USB-C cable (1532:056B) | yes (reporter confirmed) |
| [Razer Pro Click V2 Vertical Edition](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver or USB cable | yes |
| [ZOWIE EC-CW, DW series and U2](protocols.md#zowie-ec-cw-dw-series-and-u2) | 2.4 GHz receiver or USB cable | unverified |
| [Razer wireless mice (other OpenRazer models)](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver or USB cable | likely |
| [Red Square Alumix TKL (RSQ-20055)](protocols.md#red-square-alumix-tkl-rsq-20055) | 2.4 GHz receiver (342D:E411) | no |
| [Sony DualSense (PS5)](protocols.md#sony-dualsense-ps5) | USB or Bluetooth | yes |
| [Sony DualShock 4 (PS4)](protocols.md#sony-dualshock-4-ps4) | USB cable and Bluetooth | yes |
| [Rapoo VT9 Pro, original `24AE:185A`](protocols.md#passive-inphic--attack-shark-and-rapoo-readers) | 2.4 GHz receiver or USB cable (`24AE:418A`) | level and cable charging confirmed by the reporter (#109) |
| [Steam Controller (2025) with its puck](protocols.md#steam-controller-2025-with-its-puck) | 2.4 GHz puck | yes |
| [Steam Controller (2025), wired `28DE:1302`](protocols.md#steam-controller-2025-with-its-puck) | USB | no — recovered path needs hardware confirmation |
| [SteelSeries Aerox 3 Wireless](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz dongle | no |
| [Sony INZONE H9 II](protocols.md#sony-inzone-h9-ii) | 2.4 GHz receiver (`054c:0fa8`), interface 5 `FF04:0001` | level confirmed in an earlier test build (#387); new bounded reader and charging transitions await hardware confirmation |
| [SteelSeries Arctis and GameBuds (other models)](protocols.md#steelseries-arctis-and-gamebuds-other-models) | wireless base station or dongle | likely |
| [SteelSeries Arctis Nova 7](protocols.md#steelseries-arctis-nova-7) | 2.4 GHz dongle | yes |
| [SteelSeries Arctis Nova Elite](protocols.md#steelseries-arctis-nova-elite) | Wireless base station | yes |
| [SteelSeries Arctis Nova Pro Wireless (`1038:12E0`, `1038:12E5` X)](protocols.md#steelseries-arctis-nova-pro-wireless-103812e0-103812e5-x) | Wireless base station, interface 3 or 4 | no |
| [SteelSeries Rival 3 Wireless](protocols.md#steelseries-rival-3-wireless) | 2.4 GHz dongle | no |
| [VAXEE E1 Wireless (and other 3057 models)](protocols.md#vaxee-wireless-mice-3057) | 4K dongle or USB cable | yes (E1 Wireless; other models untested) |
| [VGN Dragonfly 4K (receiver and cable)](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 4K dongle or USB cable | confirmed (receiver and cable) |
| [WLmouse Beast X, Beast X V2 and Beast X Mini Pro](protocols.md#wlmouse-beast-x-and-beast-x-mini-pro) | 8K or 1K receiver, or USB cable | likely |
| [WLmouse Beast X Max](protocols.md#wlmouse-beast-x-max) | 8K receiver or USB cable (`36A7:A881`) | yes (receiver, cable charging and unplug recovery) |
| [WLmouse Beast G](protocols.md#wlmouse-beast-x-and-beast-x-mini-pro) | 8K receiver (`36A7:A860`) or USB cable (`A861`) | no |
| [WLmouse Sword X 8K](protocols.md#wlmouse-sword-x-8k) | 8K receiver (`36A7:A878`) | yes (level; charging not observed) |
| [Wraith W1 / W1 Freestyle](protocols.md#wraith-w1) | 2.4 GHz receiver or USB cable | unverified |
| [Xbox-compatible controllers (other models)](protocols.md#xbox-compatible-controllers-other-models) | 2.4 GHz receiver, USB or the Xbox wireless adapter | likely; a third-party `2c16:a2b3` pad's real level from Windows was confirmed on hardware (#596) |

**PlayStation controllers over Bluetooth:** a DualShock 4 or DualSense sends its battery level over Bluetooth only in its "full report" mode. Switching a controller into that mode makes it invisible to games that use DirectInput until it is turned off and on again (#96), so the app does not switch it: the level shows while Steam or a game has already put the controller in that mode, and otherwise the icon shows the controller without a level. If you do not play such games, turn on **Preferences > PlayStation full mode (Bluetooth)** to always see the level. Over USB the level is always shown.

Sony USB models `054c:05c4`, `09cc`, `0ce6` and `0df2` can supply their own pairing
address on the gamepad collection. A valid unique address keeps their settings
across port moves and combines their USB/Bluetooth views. The new identity reads
have offline tests, not new hardware confirmation. Unsupported/anonymous clones,
failed identity reads and duplicated addresses stay separate; their USB identity
is port-dependent. Historical plain or non-MAC keys cannot safely be assigned to
the current pad automatically, so those customizations may need to be selected again.

**8BitDo controllers in D-input mode:** the battery level is only in the controller's enhanced report. Switching the controller into that mode makes it invisible to DirectInput games until it is turned off and on (tested by the reporter of #101), so the app never switches it: the level shows while Steam or a game has already put the controller in that mode, and otherwise the icon shows the controller without a level. The Pro 3 needs no switch: it always sends its level. In XInput mode the level is always shown.

The devices marked `likely` are the same code paths with other models: the rest of the Razer list
OpenRazer reads, the other WLmouse models, more Logitech HID++ 2.0 devices and G-series headsets,
the other Arctis Nova and older Arctis models, and other Xbox-compatible controllers.

Is your device not in the table, or does it show a wrong level? See [Add your device](../README.md#add-your-device).

## Ported BatteryHub single-model readers

Unverified in Halo: these readers come from BatteryHub's protocol notes and
captures. Check charging transitions before calling any of them confirmed.

| Device | Connection | Verified on hardware |
|---|---|---|
| [AKG N9 Hybrid](protocols.md#akg) | USB-C dongle (0ecb:20d9) | no |
| [ENDORFY Viro Wireless](protocols.md#endorfy-viro-wireless) | 2.4 GHz dongle (3738:0072) | no |
| [Alienware AW920H](protocols.md#alienware-aw920h) | 2.4 GHz dongle (413c:a515) | no |
| [AULA A7Pro](protocols.md#aula-a7pro) | 2.4 GHz receiver (38a6:0001) | no |
| [PULSE Elite](protocols.md#pulse-elite) | PlayStation Link adapter (054c:0ecc) | yes |
| [PULSE Explore](protocols.md#pulse-explore) | PlayStation Link adapter (054c:0ecc) | no |

## Ported BatteryHub headset readers

captures. Check charging transitions before calling either confirmed.

| [MCHOSE V9 Pro 2](protocols.md#mchose-v9-pro-2) | 2.4 GHz dongle (3837:6011) | no |
| [VGN OMNISOUND](protocols.md#vgn-omnisound) | 2.4 GHz dongle (372e:10bb) | no |
## Ported BatteryHub batch 6


| [ROCCAT Syn Max Air](protocols.md#roccat-syn-max-air) | 2.4 GHz receiver (1e7d:3a3f) | no |
| [MAONO PD200W](protocols.md#maono-pd200w) | 2.4 GHz receiver (352f:040e) | no |
## Ported from BatteryHub 1.1.1

Every row is unverified in Halo: the reader comes from BatteryHub's documented
protocol, not from a Halo capture. Check charging transitions before calling any
of them confirmed.

| Device | Connection | Verified on hardware |
|---|---|---|
| [NuPhy WH80](protocols.md#nuphy) | USB cable (19f5:a011) | no |
| [NuPhy Halo96 V2](protocols.md#nuphy) | 2.4 GHz receiver (19f5:3247) with custom QMK firmware | no |
| [DARKRIM SHADOW](protocols.md#darkrim-shadow) | USB cable (3654:6901) | no |
| [Pulsar X2 V3 / X2 V3 eS / Feinmann FO1; Xlite V4 (1K Dongle)](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 1K/8K receiver or USB cable (3710:5402/5404/3406) | 1K Dongle: yes (Xlite V4, level and charging, #668); the others no |
| [Pulsar PRO Dongle / ZYWOO The Chosen X](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 2.4 GHz receiver or USB cable (3710:5405/7401) | no |
| [ATK Zero](protocols.md#atk-zero-8k-nano-mercury-and-z87) | USB cable or receiver (373b:1154/124f/1155) | no |
| [ATK 8K Nano / Mercury I / Z87](protocols.md#atk-zero-8k-nano-mercury-and-z87) | Receiver or cable (373b:1178/107c/1012) | no |
| [ATK NK 8K NANO dongle (A9 Pro Max 3.0 NK)](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 8K receiver (373b:11dc) | yes (level and charging, #671) |
| [Keychron 4K Link mice](protocols.md#keychron-additions) | 4K receiver (3434:d038) | no |
| [Keychron 1K Link mice](protocols.md#keychron-additions) | 1K receiver (3434:d030/d031) | no |
| [Keychron Link-KM mouse](protocols.md#keychron-additions) | 2.4 GHz receiver (3434:d029) | no |
| [Keychron K5 Max and Q6 Ultra 8K](protocols.md#keychron-additions) | Receiver or USB cable (3434:0a50/1260) | no |

## Ported BatteryHub families (second batch)

Every row is unverified in Halo: the reader comes from BatteryHub's documented
protocol, not a Halo capture. Check charging transitions before calling any of
them confirmed.

| Device | Connection | Verified on hardware |
|---|---|---|
| [Zebronics wireless mouse](protocols.md#zebronics) | 2.4 GHz receiver (3554:fc0a) | no |
| [Attack Shark X98](protocols.md#semico) | 2.4 GHz receiver or USB cable (1a2c:8fff/a034) | no |
| [AJAZZ AK820 Max Plus](protocols.md#semico) | 2.4 GHz receiver or USB cable (1a2c:8fff/a036) | no |
| [CROCIRIS X7 / X7 Ultra Max](protocols.md#crociris) | 8K receiver (36f9:aa20) | no |
| [Scyrox V12M](protocols.md#scyrox) | 2.4 GHz receiver (395a:0006) | no |

## Ported BatteryHub families (third batch)

Every row is unverified in Halo: the reader comes from BatteryHub's documented
protocol, not a Halo capture. Check charging transitions before calling any of
them confirmed.

| Device | Connection | Verified on hardware |
|---|---|---|
| [Niceboy MW400](protocols.md#niceboy) | 2.4 GHz receiver (248a:fa02) | no |
| [Press Play ICARUS V2](protocols.md#press-play) | 2.4 GHz receiver (7768:6434) | no |
| [EVGA X20](protocols.md#evga) | 2.4 GHz receiver or USB cable (3842:2402/2420) | no |
| [IPI PIAO](protocols.md#piao) | 2.4 GHz receiver or USB cable (372e:1014/1015/1028/1056) | no |

## Headsets with no battery over USB

Some 2.4 GHz headsets carry only audio and media keys on their dongle, and report the level over
Bluetooth. Their dongle has no battery field, so nothing is read and no icon is shown while they
are on it.

| Device | Dongle | What it exposes |
| --- | --- | --- |
| Dark Project HS6 PRO | `10d6:4801` (Actions ATS28xx) | audio, consumer and telephony collections; two 64-byte vendor collections with no battery field. Level over Bluetooth only ([#632](https://github.com/HeyOkay/HaloBattery/issues/632)). |
| ONIKUMA B2 ("GAMING HEADSET B2") | `3634:4155` (Jieli) | media keys and a 64-byte vendor collection (`ff02:0002`). A read-only test build got no answer to the published Jieli battery requests, and no unsolicited reports were observed during 164 seconds of listening, including a power cycle and charging. Over its USB cable the headset is `4c4a:4155` with media keys only. Level over Bluetooth only ([#657](https://github.com/HeyOkay/HaloBattery/issues/657)). |

Nothing is sent to these dongles. On the Actions chip the vendor collections double as
firmware-update triggers, as noted in [protocols.md](protocols.md#actions-ats28xx-dongles).

## Excluded from 1.17.0

The current Endgame 4K reader (`3367:1970`),
Turtle Beach Stealth 600X Gen 3 (`10f5:2232`),
Lamzu Tachi (`37b0:000c`) and Logitech PRO X 3 (`046d:0b45`)
are disabled pending the [release holds](maintenance.md#open-investigations-and-release-holds).
Their protocol code and simulated tests remain for follow-up development; the app
will not open these targets. The confirmed XM2we, AJ179 V2 MAX, Turtle Beach Atlas Air,
Stealth Pro II and Stealth 700 Gen 3 paths remain enabled.

## Added from open pull requests

Devices added by integrating the open upstream pull requests; details and authors are in the
[changelog](../CHANGELOG.md) and the protocols in [protocols.md](protocols.md) / each provider module.

| Family | Devices |
|---|---|
| Headsets | Logitech G535, Logitech G325, Turtle Beach Stealth Pro II (incl. Xbox 10f5:2285) / Stealth 700 Gen 3 (incl. PC transmitter 10f5:2262) / Atlas Air (confirmed), HyperX Cloud II Wireless (Kingston), Cloud Alpha Wireless, Cloud Flight Wireless, Skullcandy PLYR, MCHOSE V9 Pro, Sony INZONE H9 / H5 / H9 II (earlier H9 II level test confirmed), ASUS ROG Strix Go 2.4, Jabra (Link 380 / 390), Razer BlackShark V3, Barracuda Pro receiver and Barracuda X (2022), SteelSeries Arctis Nova 3P Wireless (confirmed) |
| Keyboards | ATTACKSHARK X66, Lofree Flow Lite84, ASUS ROG OMNI keyboards, ATK V75X / VGN N75 PRO, AULA F108 Pro, AULA F87 Pro V2C, AULA F75 / LEOBOG Hi75C Pro (Compx receiver), MCHOSE K87, MonsGeek FUN60 Pro, Corsair K65 PLUS Wireless, URX Core75, Alienware Pro Wireless |
| Keyboards | Lofree Flow Lite84, ASUS ROG OMNI keyboards, ATK V75X, AULA F87 Pro V2C, AULA F75 / LEOBOG Hi75C Pro (Compx receiver), Teevolution Terra Pro, MCHOSE K87 / G98 Pro, MCHOSE K99 V3, MonsGeek FUN60 Pro, Corsair K65 PLUS Wireless, URX Core75, Alienware Pro Wireless |
| Mice | Hitscan Hyperlight 8K, HyperX Pulsefire Haste 2 Wireless, i-Rocks M31R, Scyrox 8K, ASUS ROG OMNI receiver and TX Gaming Mini Miku, Redragon M991, DAREU A950, Pulsar X2 V3 Mini 8K, Lamzu Atlantis V2 (2.4 GHz), Rapoo VT7 Gen 2 / V700DIY-98 / VT9 Pro V2, AJAZZ AJ179 V2 MAX, MCHOSE K7 V2 Ultra+, Delux M900 Pro, EWEADN X23 Pro, ATK X1 Ultimate / X1 Pro / A9 Ultimate / A9 SE / NK NANO Nearlink / Fire X 8K / F1 V3 Ultimate+, Finalmouse UltralightX, Inphic In9 Pro and Attack Shark X11 / R1 / X3 Max, Razer Pro Type Ultra receiver and Viper V3 Pro SE / V4 Pro, G-Wolves 8K, AULA V9 Max+, LAMZU Thorn, EWEADN S9, Cougar Revenger Pro 4K, Corsair M75 Wireless / Sabre v2 Pro Ultralight, Keychron Nape Pro, Glorious Model O / O- / D / D- Wireless, Logitech MX Revolution, Teevolution Terra Pro (F520/F523), Ninjutso Sora V3, Attack Shark R11 Ultra |
| Controllers | NVIDIA SHIELD (2017), FlyDigi Vader 5 Pro |

## Phone Link selected mobile device

The selected phone or tablet can appear in the tray and Devices with a phone
pictogram using the [Phone Link companion cache](protocols.md#phone-link-selected-cache).
HaloBattery does not require Bluetooth for this source: Phone Link may already
be receiving the phone's status over Wi-Fi. It does not connect to the phone or
enable Bluetooth itself.

Only the selected companion device has a battery value in this cache. A previously
accepted value remains visible as **last reported** if the file stops changing,
with connectivity and charging unconfirmed. A cold-start cache older than three
hours cannot seed a percentage. Unknown layouts/languages, ambiguous identity or
missing files are unavailable; the initial parser recognizes the observed English
format only.

An earlier local Desktop build with this reader was checked on an S24+ over Wi-Fi
with phone Bluetooth disabled: the percentage and phone glyph were confirmed in
the tray and Settings. Phone Link must continue synchronizing in the background.
Its cache can omit charging even while the phone is charging; HaloBattery keeps
that state unknown, matching the available source. iPhone cache behavior has not
been field-verified. No direct phone request was made.

If Windows Bluetooth also reports that phone, the two independent sources may
appear separately. HaloBattery does not merge devices by their names or assign
a Phone Link percentage to a guessed Bluetooth address.
### Local guarded device integrations

These changes are not in the published 1.17.0. Owner confirmations below apply
to previous test builds; the current hardened native integration was not tested
on these devices by us.

| Device | Connection | Evidence |
|---|---|---|
| [AULA F108 Pro](protocols.md#aula-f108-pro) | `05ac:024f`, exact F108Pro receiver | Owner level confirmed in #402; charging unknown |
| [MCHOSE K7 V2 Ultra+](protocols.md#mchose-k7-v2-ultra) | `3837:1018`, receiver | Owner 85% and charging flags in #403 |
| [EWEADN X23 Pro](protocols.md#eweadn-x23-pro) | `04f3:026f`, YDX receiver | Vendor source and PR #406; no new hardware test |
| [Delux M900 Pro](protocols.md#delux-m900-pro-and-vgn-n75-pro) | `1d57:fa65`, passive receiver | Owner 74% report in #407; charging not newly verified |
| [VGN N75 PRO](protocols.md#delux-m900-pro-and-vgn-n75-pro) | `320f:5088`, exact VGN product | Owner level in #407; charging not newly verified |

ATK V75X / VGN N75 PRO polling selects one active keyboard at a time: an ATK
cable first, otherwise the first eligible receiver. Their saved settings/history
keys are separate; ATK cable and receiver retain the same existing ATK key.

### Explicit local diagnostics

[Device diagnostics](device-diagnostics.md) can collect a single acknowledged
reading for AJ159 PRO, INZONE H9 II, PRO X 3, XM2w 4K/v2 and LAMZU Tachi.
This does not extend normal support: PRO X 3, Endgame 4K and Tachi remain held.
Maya X, XM2we and other enabled siblings keep their existing normal providers.
