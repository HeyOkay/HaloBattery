# Supported devices

HaloBattery v2.0.0 reads battery levels through Windows Bluetooth, standard HID
battery collections and supported device-specific protocols. This catalog covers
the C# / .NET NativeAOT application. A receiver or model name alone does not
establish compatibility: use the listed connection and check any variant notes.

## Quick navigation

- [Bluetooth (Generic)](#bluetooth-generic)
- [Mice](#mice)
- [Keyboards](#keyboards)
- [Headsets & Audio](#headsets--audio)
- [Controllers](#controllers)
- [Microphones & Other](#microphones--other)
- [Multi-device receivers](#multi-device-receivers)

**Status** describes the available hardware evidence, not a promise that every
connection, firmware revision or charging transition has been tested:

- **Verified**: battery level confirmed on the named model and connection in HaloBattery.
- **Partial**: only some listed variants/connections are confirmed, or the current
  hardened reader still needs a hardware retest.
- **Likely**: additional models share a sourced protocol with confirmed models,
  but have no individual hardware confirmation.
- **Unverified**: a sourced reader is implemented, without a successful HaloBattery
  hardware confirmation for this model.

Earlier hardware confirmations are retained; they do not imply a fresh v2.0.0
hardware test. Grouped families are not counts of individually tested devices.
Click a device name for protocol sources, exact receiver revisions and evidence.

**Charging** is separate from the status: **Reported** means the reader can decode
it, **USB-inferred** means it is inferred from cable presence, **Windows-dependent**
uses Windows' available properties, **Varies** depends on the model/transport, and
**Not reported** means no usable charging indication is read. An implemented
charging flag does not imply a confirmed charging transition.

**Not enabled for normal polling:** Endgame Gear XM2w 4K / XM2w 4K v2 / OP1w 4K,
LAMZU Tachi and one Turtle Beach Stealth 600X
Gen 3 transmitter (the other is read). See [release holds and enabled replacements](protocols.md#release-holds-and-enabled-replacements)
and [explicit device diagnostics](device-diagnostics.md). A diagnostic path does
not enable normal support. Endgame XM2we and the Logitech PRO X3 SUPERSTRIKE
**mouse** are separate, enabled devices.

## Bluetooth (Generic)

Most standard Bluetooth devices need no model-specific reader. Windows must
expose a battery property; unsupported or unavailable properties cannot be
inferred. Charging is shown only when Windows reports it unambiguously.

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [Bluetooth devices reporting battery through Windows](protocols.md#bluetooth-devices-tested-on-the-1more-sonoflow-headset) | Bluetooth | Windows-dependent | Verified | Tested examples include 1MORE SonoFlow, Audio-Technica and JBL Tune 760NC. |

AirPods and Google Fast Pair earbuds give Windows no battery level. Two experimental
readers, off until turned on in Settings > Advanced, take it from the advertisement
the earbuds broadcast instead; see [Headsets & Audio](#headsets--audio). For HUAWEI
FreeBuds, which Windows shows with one level, an experimental reader (also off until
turned on) asks the connected earbuds for each earbud and the case.

## Mice

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [AJAZZ AJ139 V2 MC / K-Snake X11 (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [AJAZZ AJ159 Apex](protocols.md#vortexseries-ignix-f3-pro-valkyrie-vk-m3-and-ajazz-aj159-apex-openmouse) | 8K receiver | Not reported | Unverified |  |
| [AJAZZ AJ159 PRO](protocols.md#ajazz-aj159-pro) | 8K receiver | Not reported | Verified |  |
| [AJAZZ AJ179 (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [AJAZZ AJ179 V2 MAX](protocols.md#ajazz-aj159-pro) | 2.4 GHz receiver | Reported | Verified |  |
| [AJAZZ T520 Max](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified | Shows charging without a level while it reports full on power. |
| [AM Infinity 8K (Angry Miao)](protocols.md#am-infinity-8k-angry-miao) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Arbiter Studio Akitsu / Akitsu 3950 / Akitsu Medium](protocols.md#arbiter-studio-akitsu) | 8K receiver; USB cable | Reported | Unverified |  |
| [ARDOR GAMING Impact PRO](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Verified | Level confirmed on the receiver; charging confirmed on the cable. |
| [ARDOR GAMING Phantom PRO V2](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver | Reported | Unverified | Shown under a neutral receiver name. |
| [ARDOR GAMING Renegade](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver | Reported | Unverified | Level uses 10% steps. |
| [ASUS MD200](protocols.md#asus-rog-mice-on-their-own-receiver) | 2.4 GHz receiver | Reported | Unverified |  |
| [ASUS ProArt Mouse MD301](protocols.md#asus-rog-mice-on-their-own-receiver) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Chakram / Chakram X](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver; USB cable | Reported | Unverified | Chakram uses coarse levels. |
| [ASUS ROG Gladius II Wireless](protocols.md#asus-rog-mice-on-their-own-receiver) | 2.4 GHz receiver | Reported | Unverified | Coarse levels. |
| [ASUS ROG Gladius III Aimpoint / Eva 2 / Wireless](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Harpe Ace Aim Lab Edition](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz or OMNI receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Harpe Ace Extreme](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI or own 2.4 GHz receiver; USB cable | Reported | Unverified | Own receiver and USB cable unverified. |
| [ASUS ROG Harpe Ace Mini](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI or own 2.4 GHz receiver; USB cable | Reported | Verified | Confirmed on the OMNI receiver and on the USB cable. Own receiver unverified. |
| [ASUS ROG Harpe II Ace](protocols.md#asus-rog-harpe-ii-ace--harpe-ii-extreme) | 8K receiver; USB cable | Reported | Partial | Receiver confirmed; cable unverified. |
| [ASUS ROG Harpe II Extreme](protocols.md#asus-rog-harpe-ii-ace--harpe-ii-extreme) | 8K receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Keris II Ace](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI or own 2.4 GHz receiver; USB cable | Reported | Verified | Own receiver and USB cable unverified. |
| [ASUS ROG Keris II Origin / Origin KJP](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI or own 2.4 GHz receiver; USB cable | Reported | Unverified | Own receiver and USB cable unverified. |
| [ASUS ROG Keris Wireless / Keris EVA Edition](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver; USB cable | Reported | Unverified | Coarse levels. |
| [ASUS ROG Keris Wireless Aimpoint](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz or OMNI receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Pugio II / Spatha X / Strix Impact II Wireless](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver; USB cable | Reported | Unverified | Pugio II and Impact II use coarse levels. |
| [ASUS ROG Strix Carry](protocols.md#asus-rog-mice-on-their-own-receiver) | 2.4 GHz receiver | Not reported | Unverified | Runs on AA cells; coarse levels. |
| [ASUS ROG Strix Impact III Wireless](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Unverified |  |
| [ASUS TUF Gaming M4 Wireless](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver | Reported | Unverified |  |
| [ASUS TUF Gaming Mini Miku Edition / TX Gaming Mouse / TX Gaming Mouse Mini / Mini Miku](protocols.md#asus-rog-gladius-iii-aimpoint-and-other-rog--tuf-wireless-mice) | 2.4 GHz receiver; USB cable where supported | Reported | Unverified |  |
| [ATK 8K Nano](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 8K receiver | Reported | Unverified |  |
| [ATK A9 Mini+ / A9 Plus / F1 Ultimate 2.0 / X1 Pro Max (USB cable)](protocols.md#compx-mice-from-batterytray) | USB cable | Reported | Unverified | Each cable has its own icon. |
| [ATK A9 SE](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver | Reported | Unverified |  |
| [ATK A9 Ultimate](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ATK and VXE NearLink mice (USB cable)](protocols.md#atk-and-vxe-nearlink-bitmouse-ids-openmouse) | USB cable | Reported | Unverified | Ported from OpenMouse; model list in the protocols section |
| [ATK and VXE NearLink receivers (8K / NANO / TOWER)](protocols.md#atk-and-vxe-nearlink-bitmouse-ids-openmouse) | 8K or NANO receiver | Reported | Unverified | Ported from OpenMouse; shared by several mice, so the name stays neutral |
| [ATK F1 V3 LEVIATAN+](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receiver; USB cable | Reported | Verified | Receiver and cable confirmed. Charging shown on both. |
| [ATK F1 V3 Ultimate+ / A9 Air+](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receivers; USB cable | Reported | Partial | Both models use dongle-L. Battery level and charging on dongle-M are confirmed for the F1 V3 Ultimate+ only. Cable support is unverified. |
| [ATK Fire X 8K](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receiver | Reported | Unverified |  |
| [ATK HUB catalog mice (CompX channel)](protocols.md#atk-hub-catalog-mice-on-the-compx-frame-openmouse) | USB cable or receiver | Reported | Unverified | Ported from OpenMouse; model list in the protocols section |
| [ATK MAD R+](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receiver; USB cable | Reported | Verified |  |
| [ATK mouse (8K NANO dongle)](protocols.md#compx-mice-from-batterytray) | 8K NANO dongle; USB cable | Reported | Verified | Confirmed with an ATK V1 X2, on the dongle and on a PC cable. The cable shares the dongle's icon only when the dongle goes quiet as it appears. A wall charger shows no charging. |
| [ATK NK 8K NANO (A9 Pro Max 3.0 NK)](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 8K receiver | Reported | Verified |  |
| [ATK NK NANO Nearlink](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 2.4 GHz receiver | Reported | Verified |  |
| [ATK X1 Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 1K receiver | Reported | Verified |  |
| [ATK X1 Ultimate](protocols.md#atk-x1-ultimate) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [ATK Zero](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 2.4 GHz or 8K receiver; USB cable | Reported | Unverified |  |
| [Attack Shark G3 Pro](protocols.md#inphic-and-attack-shark-mice-1d57-receivers) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Attack Shark mouse (USB cable)](protocols.md#xenta-model-codes-and-cables-from-batterytray) | USB cable | Reported | Unverified | Shown as a separate entry. |
| [Attack Shark R1 / X11 / X3 Max](protocols.md#inphic-and-attack-shark-mice-1d57-receivers) | 2.4 GHz receiver | Reported | Verified |  |
| [Attack Shark R11 Ultra](protocols.md#attack-shark-r11-ultra) | 8K receiver | Reported | Verified |  |
| [Attack Shark R11 Ultra (USB cable)](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | USB cable | Reported | Unverified | Ported from BatteryHub; shares the receiver's entry |
| [Attack Shark R5 Ultra](protocols.md#attack-shark-r5-ultra) | 2.4 GHz receiver | Reported | Verified |  |
| [Attack Shark R5 Ultra (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [Attack Shark R6](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified |  |
| [Attack Shark R8](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified |  |
| [Attack Shark V3 / X1 / X3 / X3 Pro / X6 / X8 Plus / X8 SE / X11 Pro](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified | A level shows once two status frames agree. |
| [Attack Shark V3 Pro](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified | A level shows once two status frames agree. |
| [Attack Shark V6](protocols.md#xenta-receivers-inphic-in10-max-family-attack-shark-x8-pro-v6-x6-and-io-nova-se) | 2.4 GHz receiver | Reported | Unverified |  |
| [Attack Shark X11 (USB cable)](protocols.md#xenta-model-codes-and-cables-from-batterytray) | USB cable | Reported | Unverified | Shown as a separate entry. |
| [Attack Shark X6](protocols.md#xenta-receivers-inphic-in10-max-family-attack-shark-x8-pro-v6-x6-and-io-nova-se) | 2.4 GHz receiver | Reported | Unverified | Level in steps of ten. |
| [Attack Shark X8 Pro](protocols.md#xenta-receivers-inphic-in10-max-family-attack-shark-x8-pro-v6-x6-and-io-nova-se) | 8K receiver; USB cable | Reported | Unverified | The USB cable shows as a separate entry. |
| [AULA V9 Max+](protocols.md#aula-v9-max) | 2.4 GHz receiver; USB cable | Reported | Partial |  |
| [CHERRY XTRFY mice](protocols.md#compx-mice-from-batterytray) | 1K receiver | Reported | Unverified |  |
| [Chimera V2](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub |
| [Compx 2.4 GHz mice (unbranded receiver)](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver | Reported | Unverified | Shown under a neutral receiver name. |
| [Cooler Master MM712 / MM731](protocols.md#cooler-master-mm712--mm731) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Corsair Dark Core RGB Pro](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Corsair Dark Core RGB Pro SE](protocols.md#corsair-dark-core-rgb-pro-se) | 2.4 GHz receiver | Not reported | Verified |  |
| [Corsair Darkstar Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Harpoon RGB Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Corsair Harpoon V2 Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Ironclaw RGB Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | 2.4 GHz receiver; USB cable | Reported | Unverified | A flat 100 % on the cable is shown without a level unless the mouse reports a full charge. |
| [Corsair Ironclaw Wireless SE](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Katar Pro Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | 2.4 GHz receiver | Not reported | Unverified | Runs on AA batteries. |
| [Corsair M65 RGB Ultra Wireless](protocols.md#corsair-m65-rgb-ultra-wireless) | Slipstream receiver; USB cable | Reported | Verified |  |
| [Corsair M65 RGB Ultra Wireless (second USB id)](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair M75 Air](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair M75 Wireless](protocols.md#corsair-dark-core-rgb-pro-se) | Slipstream receiver | Not reported | Verified |  |
| [Corsair M75 Wireless (USB cable)](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Nightsabre Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Sabre RGB Pro Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair SABRE v2 PRO MG / CF](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified | Receiver and cable have separate icons. |
| [Corsair SABRE v2 PRO Ultralight](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Unverified | The cable has its own icon. |
| [Corsair SABRE v3 PRO Ultralight](protocols.md#corsair-sabre-v3-pro-ultralight) | Slipstream receiver; USB cable | Reported | Verified |  |
| [Corsair Scimitar Elite Wireless SE](protocols.md#corsair-dark-core-rgb-pro-se) | Slipstream receiver | Reported | Verified | Level and charging read; iCUE shows no percentage to compare. |
| [Corsair Scimitar Elite Wireless SE (USB cable)](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair Scimitar RGB Elite Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Cougar Revenger Pro / Revenger Pro 4K](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; 4K receiver or USB cable for Pro 4K | Reported | Unverified |  |
| [Cougar Revenger Pro 8K](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receiver; USB cable | Reported | Verified | Other brands' mice on the receiver show as "Compx 8K receiver". |
| [CRDRAKO KO-ONE](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified |  |
| [CROCIRIS X7 / X7 Ultra Max](protocols.md#crociris) | 8K receiver | Reported | Unverified |  |
| [DAREU A950](protocols.md#dareu-a950) | 2.4 GHz receiver | Reported | Verified |  |
| [DAREU A950 PRO Mg / A950 Wing](protocols.md#dareu-a950-pro-mg-and-a950-wing-jm) | USB cable; 8K receiver | Reported | Unverified |  |
| [DAREU A980 Pro](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified |  |
| [DAREU CompX mouse (alternate receiver)](protocols.md#dareu-a950) | 2.4 GHz receiver | Reported | Unverified |  |
| [DAREU EM901X (USB cable)](protocols.md#dareu-em901x-usb-cable) | USB cable | Reported | Unverified |  |
| [Dark Project ME5 Pro](protocols.md#dark-project-me5-pro) | 8K receiver; USB cable | Reported | Verified | Charging percentage is estimated. |
| [Darmoshark M3 PRO](protocols.md#darmoshark-m3-pro-batteryhub-114) | 2.4 GHz receiver; USB cable | Reported | Unverified | Ported from BatteryHub |
| [Darmoshark N3 / M3 / M3S](protocols.md#darmoshark-n3--m3--m3s-telink) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Darmoshark N5](protocols.md#darmoshark-n5) | 2.4 GHz receiver; USB cable | Not reported | Partial | Receiver level confirmed; cable unverified. |
| [Delux M600 Pro](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver; USB cable | Reported | Unverified | The USB cable shows as a separate entry. |
| [Delux M800 Pro](protocols.md#delux-m800-pro-ninjutso-sora-and-machenike-m7-pro) | 2.4 GHz receiver; USB cable | Reported | Unverified | Ported from BatteryHub. |
| [Delux M900 Mini](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified |  |
| [Delux M900 Pro](protocols.md#delux-m900-pro-and-vgn-n75-pro) | 2.4 GHz receiver | Reported | Partial | Level and charging confirmed on a unit announcing model `30`; model `50` is unverified. |
| [Endgame Gear XM2we](protocols.md#endgame-gear-xm2we) | Original 2.4 GHz receiver | Reported | Verified |  |
| [Endgame Gear XM2we (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [EVGA X20](protocols.md#evga) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [EWEADN H2 / S9](protocols.md#eweadn-s9-and-h2) | 2.4 GHz receiver | Reported | Unverified | USB cable is not queried. |
| [EWEADN S7 / S9 (Gaming 2.4G receiver)](protocols.md#eweadn-s9-rk-m3-and-machenike-l9-x1-beiying-protocol) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [EWEADN X23 Pro](protocols.md#eweadn-x23-pro) | 2.4 GHz receiver | Reported | Unverified | USB cable is not queried. |
| [Fantech Helios Go XD5](protocols.md#fantech-helios-go-xd5-redragon-invader-pro) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Fantech Raigor III / Raigor II WG10](protocols.md#fantech-raigor-dongles) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Finalmouse Starlight X](protocols.md#finalmouse-starlight-x-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; the mouse on its own cable is not read |
| [Finalmouse UltralightX](protocols.md#finalmouse-ultralightx) | 2.4 GHz receiver | Reported | Verified | Voltage estimate can rise while charging. |
| [FNATIC BOLT](protocols.md#fnatic-bolt) | 2.4 GHz receiver | Not reported | Unverified | USB cable is not queried. |
| [FURYCUBE F1 / F1 Pro / F3 / G3 / G9 / G9 Pro / G11 / G13S](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified |  |
| [G-Wolves 8K models (WARG / HTS Plus / HTS Plus Pro / HTXU / Lycan / Fenrir Pro / Fenrir Asym / HTX Mini)](protocols.md#g-wolves-warg-hts-plus-pro-htxu-lycan-fenrir-pro--asym-htx-mini) | 8K receiver; USB cable where supported | Reported | Partial | WARG confirmed on the 8K receiver; other models and the cable unverified. |
| [G-Wolves dedicated-receiver models (HSK / HTS / HTX / HTR / HTM / Fenrir / VUK)](protocols.md#g-wolves-hsk-pro-ace-and-the-other-models-with-a-receiver-of-their-own) | Model's own receiver; USB cable where supported | Reported | Unverified |  |
| [G-Wolves HT-S ACE](protocols.md#g-wolves-hsk-pro-ace-and-the-other-models-with-a-receiver-of-their-own) | Own receiver; USB cable | Reported | Unverified |  |
| [G-Wolves HTX Mini Asym / Fenrir Max Asym / VUK Mini (USB cable)](protocols.md#g-wolves-htx-mini-asym-fenrir-max-asym-and-vuk-mini-cables-batteryhub-114) | USB cable | Reported | Unverified | Ported from BatteryHub |
| [Glorious Model D / D- Wireless](protocols.md#glorious-model-o-o--d-and-d--wireless) | 2.4 GHz receiver | Reported | Likely |  |
| [Glorious Model D 2 PRO](protocols.md#glorious-model-o-2-wireless-and-model-d-2-pro) | 2.4 GHz receiver | Reported | Unverified |  |
| [Glorious Model I 2 Wireless](protocols.md#glorious-model-i-2-wireless) | 2.4 GHz receiver; USB cable | Reported | Verified | The level updates when the mouse sends it, every 20-40 s while in use; on its cable the last level is shown charging. |
| [Glorious Model O / O- Wireless](protocols.md#glorious-model-o-o--d-and-d--wireless) | 2.4 GHz receiver | Reported | Verified |  |
| [Glorious Model O 2 PRO 4K/8KHz](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver | Reported | Unverified |  |
| [Glorious Model O 2 Wireless](protocols.md#glorious-model-o-2-wireless-and-model-d-2-pro) | 2.4 GHz receiver | Reported | Unverified |  |
| [Glorious Model O PRO Wireless](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver | Reported | Unverified |  |
| [Glorious Series 2 PRO](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver | Reported | Unverified |  |
| [Glorious Series One PRO Wireless](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver | Reported | Unverified |  |
| [GravaStar Mercury M1 Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver | Reported | Verified | Level and charging confirmed on the receiver. Shown as Compx 2.4 GHz mouse. |
| [GravaStar Mercury X Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 4K receiver; USB cable | Reported | Verified | Level and charging confirmed on the receiver. |
| [GravaStar mice (other 2.4 GHz receivers)](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver | Reported | Unverified | Shown under a neutral GravaStar name. |
| [GravaStar mouse (USB cable)](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | USB cable | Reported | Unverified |  |
| [HATOR Quasar 3 PRO / Ultra / Ultima](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub |
| [HECATE CompX mice](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | USB cable | Reported | Unverified |  |
| [HECATE G5M PRO](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub |
| [Hitscan Hyperlight / Hyperlight 8K](protocols.md#hitscan-hyperlight) | 2.4 GHz or 8K receiver; USB cable | Reported | Unverified |  |
| [HP Professor 1](protocols.md#ajazz-aj159-pro) | 2.4 GHz receiver | Not reported | Verified |  |
| [HyperX Pulsefire Dart](protocols.md#hyperx-pulsefire-haste-2-core-mini-saga-pro-and-dart) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Pulsefire Haste 2 Core Wireless](protocols.md#hyperx-pulsefire-haste-2-core-mini-saga-pro-and-dart) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Pulsefire Haste 2 Mini](protocols.md#hyperx-pulsefire-haste-2-core-mini-saga-pro-and-dart) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Pulsefire Haste 2 S](protocols.md#hyperx-pulsefire-haste-2-s-ngenuity-protocol-on-ff90) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [HyperX Pulsefire Haste 2 Wireless](protocols.md#hyperx-pulsefire-haste-2-wireless-ngenuity-protocol) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [HyperX Pulsefire Haste Wireless (original)](protocols.md#hyperx-pulsefire-haste-wireless-original) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [HyperX Pulsefire Saga Pro](protocols.md#hyperx-pulsefire-haste-2-core-mini-saga-pro-and-dart) | 2.4 GHz receiver | Reported | Unverified |  |
| [INCOTT mice (Ghero / G23 / G23V2 / G24 / Zero 29 / Zero 39)](protocols.md#wraith-w1) | 2.4 GHz receiver; USB cable | Reported | Unverified | The level appears while the mouse is in use. |
| [INCOTT mouse (2K receiver)](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2K receiver | Reported | Verified | Level and charging confirmed with an HPC02M PRO 2K. |
| [Inphic IN10 MAX / IN10R MAX](protocols.md#xenta-receivers-inphic-in10-max-family-attack-shark-x8-pro-v6-x6-and-io-nova-se) | 8K receiver | Reported | Unverified | A level shows once two status frames agree. |
| [Inphic IN6](protocols.md#inphic-and-attack-shark-mice-1d57-receivers) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Inphic IN6 SE / IN9](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified |  |
| [Inphic In9 Pro](protocols.md#inphic-and-attack-shark-mice-1d57-receivers) | 2.4 GHz receiver | Reported | Verified |  |
| [IO Aurora](protocols.md#io-aurora) | 2.4 GHz receiver; USB cable | Reported | Partial | PC cable required for charging indication. |
| [IO Aurora Pro / Ergo Pro](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 8K receiver | Reported | Unverified | Ported from BatteryHub; read only on the mouse receiver layout |
| [IO Graphite 2 Pro Wireless](protocols.md#bluetooth-devices-tested-on-the-1more-sonoflow-headset) | Bluetooth | Windows-dependent | Verified |  |
| [IO Nova SE](protocols.md#xenta-receivers-inphic-in10-max-family-attack-shark-x8-pro-v6-x6-and-io-nova-se) | 2.4 GHz receiver; USB cable | Reported | Unverified | The USB cable shows as a separate entry. |
| [IPI PIAO](protocols.md#piao) | 2.4 GHz receiver; USB cable | Reported | Partial | Receiver and cable confirmed with a Float 88 8K; the other two wired variants are unverified. |
| [iRocks M31R](protocols.md#irocks-m31r) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [iRocks M49R](protocols.md#irocks-m31r) | 2.4 GHz receiver | Reported | Verified | Level within 4 % of the iRocks app; charging confirmed. |
| [Keychron 1K Link mice (M1 / M2 / M2 mini / M3 / M3 mini / M6 / M7)](protocols.md#keychron-additions) | 1K receiver | Reported | Unverified |  |
| [Keychron 4K Link mice](protocols.md#keychron-additions) | 4K receiver | Reported | Unverified |  |
| [Keychron 8K mice on USB (M1 / M2 / M2 Mini / M3 / M3 Mini / M4 / M6 / M7)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [Keychron G3 Air / LM7 Air](protocols.md#keychron-additions) | 8K receiver; USB cable | Reported | Unverified |  |
| [Keychron G4 (Ultra-Link 8K)](protocols.md#keychron-ultra-link-8k-keychron-m5) | 8K receiver | Reported | Verified |  |
| [Keychron Link-KM mouse](protocols.md#keychron-additions) | 2.4 GHz receiver | Reported | Unverified |  |
| [Keychron M6 8K (Ultra-Link 8K)](protocols.md#keychron-ultra-link-8k-keychron-m5) | 8K receiver | Reported | Verified |  |
| [Keychron Nape Pro (Link-KM)](protocols.md#keychron-ultra-link-8k-keychron-m5) | 2.4 GHz receiver | Reported | Partial | M6 confirmed on Nape Pro receiver. |
| [Keychron TurboLink 8K / Keychron Receiver / CANDYSIGN Link](protocols.md#keychron-additions) | 8K receiver | Reported | Unverified |  |
| [Keychron Ultra-Link 8K / M5 (other models)](protocols.md#keychron-ultra-link-8k-keychron-m5) | 8K receiver; USB cable for M5 | Reported | Likely |  |
| [KLIM Blaze](protocols.md#klim-blaze) | 2.4 GHz receiver | Reported | Verified | Its receiver reports the level in steps of 10 %. |
| [Kysona M600](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified | Receiver and cable have separate icons. |
| [Kysona Uranus](protocols.md#ajazz-aj159-pro) | 2.4 GHz receiver | Not reported | Verified | Level only. |
| [LAMZU Atlantis Mini / Atlantis OG Champion / Inca / Mini / Orcus / Paro / Tachi Lite / Thorn / Thorn V2](protocols.md#lamzu-aurora-mice-and-shared-receivers-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified | Receiver and cable have separate icons. |
| [LAMZU Atlantis V2](protocols.md#lamzu-atlantis-v2) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [LAMZU LM20 mice (Maya X, Maya M, Maya, Orcus V2, LX11, Inca V2)](protocols.md#lamzu-orbital-8k-dongle-lm20-mice) | 8K receiver; USB cable | Reported | Verified | Confirmed with a Maya X V2 on the receiver and its cable. The receiver is shown under its own name. |
| [LAMZU Maya / Maya M / Maya X / Maya X V2 (other receivers and cables)](protocols.md#lamzu-aurora-mice-and-shared-receivers-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified | Each one has its own icon. |
| [LAMZU Maya X](protocols.md#lamzu-maya-x) | 8K receiver; USB cable | Reported | Verified |  |
| [LAMZU Maya X V2](protocols.md#lamzu-maya-x-v2-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; also the Maya X's other receiver |
| [LAMZU mouse (shared receivers)](protocols.md#lamzu-aurora-mice-and-shared-receivers-batterytray) | 1K or 8K receiver | Reported | Unverified | Named after the paired mouse when the receiver reports it. |
| [LAMZU Thorn](protocols.md#lamzu-thorn) | 4K receiver; USB cable | Reported | Verified |  |
| [Lenovo Legion M410](protocols.md#lenovo-legion-m410) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Logitech G PRO X3 SUPERSTRIKE](protocols.md#logitech-g-pro-x3-superstrike) | LIGHTSPEED receiver; USB cable | Reported | Verified |  |
| [Logitech G502 LIGHTSPEED / G502 X PLUS](protocols.md#logitech-g502-lightspeed-g502-x-plus) | LIGHTSPEED receiver | Reported | Verified |  |
| [Logitech HID++ mice (other models)](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | LIGHTSPEED, Unifying or Bolt receiver | Varies | Likely |  |
| [Logitech MX Ergo](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | Unifying receiver | Reported | Partial | Level confirmed on battery; on its cable only the fully charged state was seen. |
| [Logitech MX Revolution](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | 2.4 GHz receiver | Reported | Verified |  |
| [LunaFury LUNA33 / TYPE33](protocols.md#mice-added-from-batterytray-other-brands) | 2.4 GHz receiver or USB cable | Reported | Unverified |  |
| [Machenike L7 Arctic / L7 Mix](protocols.md#machenike-l7) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [MACHENIKE L9 X1](protocols.md#eweadn-s9-rk-m3-and-machenike-l9-x1-beiying-protocol) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Machenike M7 Pro](protocols.md#delux-m800-pro-ninjutso-sora-and-machenike-m7-pro) | 2.4 GHz receiver | Reported | Verified | Level and charging confirmed; no level while charging, since the mouse reports 100 % then. |
| [MAMBASNAKE M3](protocols.md#xenta-model-codes-and-cables-from-batterytray) | 2.4 GHz or 8K receiver | Reported | Unverified |  |
| [MCHOSE A5 Pro](protocols.md#mchose-a5-pro-max) | 2.4 GHz receiver; USB cable | Reported | Likely |  |
| [MCHOSE A5 Pro Max](protocols.md#mchose-a5-pro-max) | 2.4 GHz receiver; USB cable | Reported | Partial | 1K receiver confirmed; 4K receiver and cable unconfirmed. |
| [MCHOSE A5 V2 Ultra](protocols.md#mchose-a5-v2-ultra-k7-ultra-and-k7-v2-ultra-batteryhub-ids) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE A5 V3 / A7 V3 / G3 V3 / K7 V2 / R7 / V7 (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [MCHOSE A7 V2 Pro](protocols.md#mchose-a7-v2-pro) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [MCHOSE A7 V2 Ultra](protocols.md#mchose-a7-v2-ultra) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE A7 V2 Ultra / Ultra+ / Pro+ and L7 Pro+ (USB cable)](protocols.md#mice-added-from-batterytray-other-brands) | USB cable | Reported | Unverified |  |
| [MCHOSE G3 V2](protocols.md#mchose-g3-v2) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [MCHOSE G7](protocols.md#mchose-g7) | USB | Reported | Verified |  |
| [MCHOSE K7 Ultra](protocols.md#mchose-a5-v2-ultra-k7-ultra-and-k7-v2-ultra-batteryhub-ids) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE K7 V2 Ultra+](protocols.md#mchose-k7-v2-ultra) | 2.4 GHz receiver | Reported | Partial |  |
| [MCHOSE K7 V2 Ultra+ (newer receiver and cable)](protocols.md#mchose-a5-v2-ultra-k7-ultra-and-k7-v2-ultra-batteryhub-ids) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [MCHOSE L7 Ultra / L7 Ultra+](protocols.md#mchose-l7-ultra-and-l7-ultra) | 2.4 GHz receiver; USB cable (L7 Ultra+) | Reported | Unverified | No new level while the receiver says the mouse is not linked. |
| [MCHOSE M7 Ultra](protocols.md#mchose-m7-ultra) | 2.4 GHz receiver | Reported | Verified |  |
| [Motospeed X6](protocols.md#motospeed-x6) | 2.4 GHz receiver | Reported | Unverified | USB cable is not queried. |
| [MSI Clutch GM31 Lightweight Wireless](protocols.md#msi-versa-300-elite-clutch-gm31--gm41) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [MSI Clutch GM41 Lightweight Wireless](protocols.md#msi-versa-300-elite-clutch-gm31--gm41) | 2.4 GHz receiver; USB cable | Not reported | Unverified |  |
| [MSI VERSA 300 ELITE WIRELESS](protocols.md#msi-versa-300-elite-clutch-gm31--gm41) | 2.4 GHz receiver | Reported | Unverified |  |
| [MSI VERSA PRO WIRELESS](protocols.md#msi-versa-pro-wireless-and-strike-pro-wireless) | 2.4 GHz receiver | Reported | Verified | Shows external power. |
| [Niceboy MW400](protocols.md#niceboy) | 2.4 GHz receiver | Reported | Unverified |  |
| [Ninjutso Sora](protocols.md#delux-m800-pro-ninjutso-sora-and-machenike-m7-pro) | 2.4 GHz receiver; USB cable | Reported | Unverified | Ported from BatteryHub. |
| [Ninjutso Sora V2](protocols.md#ninjutso-sora-v2-sprime-pm1) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Ninjutso Sora V3](protocols.md#ninjutso-sora-v3-093aeb02) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Ninjutso Ten / Ten Air](protocols.md#ninjutso-ten-and-ten-air) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [NZXT Lift Elite Wireless](protocols.md#nzxt-lift-elite-wireless-1e712101) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [PowerColor ALPHYN AM10](protocols.md#powercolor-alphyn-am10) | 2.4 GHz receiver | Reported | Verified | Level and charging confirmed on the receiver. |
| [Press Play ICARUS V2 Nearlink](protocols.md#press-play) | 2.4 GHz receiver | Reported | Unverified |  |
| [Pulsar eS X2](protocols.md#pulsar-es-xlite-and-es-x2-es-link-dongle) | eS LINK dongle; USB cable | Reported | Unverified | Same protocol as the VAXEE mice. |
| [Pulsar eS Xlite](protocols.md#pulsar-es-xlite-and-es-x2-es-link-dongle) | eS LINK dongle; USB cable | Reported | Verified | Level matches Pulsar's web driver on the dongle; charging shows on the cable. |
| [Pulsar Feinmann FO1](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 8K receiver | Reported | Unverified |  |
| [Pulsar Gen.2 8K families (X2 / X2H / X2N / X2F / X3 / Xlite and editions)](protocols.md#pulsar-mice-on-the-8k-dongle-gen2-model-names) | 8K or LED 8K receiver; supported USB cable | Reported | Likely |  |
| [Pulsar PRO Dongle / ZYWOO The Chosen X](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Pulsar X2 CrazyLight Medium](protocols.md#pulsar-mice-on-the-8k-dongle-gen2-model-names) | LED 8K receiver; USB cable | Reported | Verified | Charging percentage may be unavailable. |
| [Pulsar X2 CrazyLight Mini](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Pulsar X2 V2 (second receiver)](protocols.md#compx-mice-from-batterytray) | 2.4 GHz receiver | Reported | Unverified |  |
| [Pulsar X2 V2 Mini](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Pulsar X2 V3 / X2 V3 Mini / X2 V3 eS](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 1K or 8K receiver; supported USB cable | Reported | Unverified |  |
| [Pulsar X2A V3 and other wired XS-1 mice](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | USB cable | USB-inferred | Unverified |  |
| [Pulsar X2N CrazyLight Mini](protocols.md#pulsar-mice-on-the-8k-dongle-gen2-model-names) | 8K receiver; USB cable | Reported | Verified |  |
| [Pulsar Xlite V4 (1K receiver)](protocols.md#pulsar-x2-v3-feinmann-and-zywoo) | 1K receiver | Reported | Verified |  |
| [Rapoo VT0 / VT0 Max / VT1 / VT1 Max / VT2 / VT2 Max](protocols.md#rapoo-vt-mice-from-rapoo-hub-manifests) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT0 Air Max / VT0 Max Master](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT1 Pro Max / VT3 Pro / VT3 Pro Max / VT9 Air](protocols.md#rapoo-vt-mice-from-rapoo-hub-manifests) | 2.4 GHz receiver; USB cable | Reported | Unverified | Older status report. |
| [Rapoo VT1S V2 / VT1S Max V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT2 V2 / VT2 Max V2 / VT2 Air Max V2 / VT2 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT2K Max](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT2S V2 / VT2S Max V2 / VT2S Air Max V2 / VT2S Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT3 / VT3 Max Gen 2 / VT3 Max V2 / VT3S / VT3S Max](protocols.md#rapoo-vt-mice-from-rapoo-hub-manifests) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT3 V2 / VT3 Pro V2 / VT3 Air Max V2 / VT3 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT3S V2 / VT3S Max V2 / VT3S Pro V2 / VT3S Air Max V2 / VT3S Max Master V2 / VT3S Air Max / VT3S Max Master](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT4 V2 / VT4 Max V2 / VT4 Air Max V2 / VT4 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT6 / VT6 Max](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT7 Gen 2 / VT9 Pro V2](protocols.md#rapoo-vt7-and-vt9-pro-v2) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT7 Max / VT9 Gen 2 / VT9 Max](protocols.md#rapoo-vt-mice-from-rapoo-hub-manifests) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT7 V2 / VT7 Max V2 / VT7 Pro V2 / VT7 Air Max V2 / VT7 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT7S V2 / VT7S Max V2 / VT7S Pro V2 / VT7S Air Max V2 / VT7S Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT8 V2 / VT8 Max V2 / VT8 Air Max V2 / VT8 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT9 Pro (original)](protocols.md#passive-inphic--attack-shark-and-rapoo-readers) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Rapoo VT9 Pro (second receiver)](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified | Older status report. |
| [Rapoo VT9 V2 / VT9 Max V2 / VT9 Air Max V2 / VT9 Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo VT9S V2 / VT9S Max V2 / VT9S Pro V2 / VT9S Air Max V2 / VT9S Max Master V2](protocols.md#rapoo-vt-mice-from-batterytray) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Rapoo wireless mouse (Rapoo Gaming Device receiver)](protocols.md#rapoo-vt-mice-from-rapoo-hub-manifests) | 2.4 GHz receiver | Reported | Unverified | Named after the paired mouse when its status report says which. |
| [Razer Basilisk Ultimate / Basilisk V3 Pro](protocols.md#razer-basilisk-v3-pro-razer-basilisk-ultimate) | 2.4 GHz receiver | Reported | Verified |  |
| [Razer Basilisk V4 HyperSpeed](protocols.md#razer-newer-mouse-and-keyboard-ids) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Razer Basilisk V4 Pro](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Razer Cobra HyperSpeed](protocols.md#razer-newer-mouse-and-keyboard-ids) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Razer DeathAdder V4 Pro](protocols.md#razer-deathadder-v4-pro) | 2.4 GHz receiver | Reported | Verified |  |
| [Razer DeathAdder V4 Pro (newer USB ids)](protocols.md#razer-newer-mouse-and-keyboard-ids) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Razer Naga V3 Pro](protocols.md#razer-newer-mouse-and-keyboard-ids) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Razer Orochi V2 (newer USB ids)](protocols.md#razer-newer-mouse-and-keyboard-ids) | 2.4 GHz receiver | Not reported | Unverified | Runs on AA or AAA batteries. |
| [Razer Pro Click V2 Vertical Edition](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Razer Viper V3 Pro SE](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver; USB cable | Reported | Likely |  |
| [Razer Viper V4 Pro](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Razer wireless mice (other OpenRazer models)](protocols.md#razer-wireless-mice-other-openrazer-models) | 2.4 GHz receiver; supported USB cable | Reported | Likely |  |
| [Red Square Kiro](protocols.md#compx-mice-from-batterytray) | 1K receiver; USB cable | Reported | Unverified | The cable is shared with other mice and has its own icon under a neutral name. |
| [Redragon Invader Pro](protocols.md#fantech-helios-go-xd5-redragon-invader-pro) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Redragon K1NG M999](protocols.md#evision-family-receivers) | 2.4 GHz receiver | Reported | Unverified |  |
| [Redragon M690 Pro / M602-KS (Sinowealth receiver)](protocols.md#sinowealth-receiver-redragon-m690-pro-and-m602-ks) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Redragon M913 / M915RGB-WL (Areson family)](protocols.md#areson--redragon-m915-m913) | 2.4 GHz receiver | Reported | Unverified | Level uses 10% steps. |
| [Redragon M916 Pro / M913 (CompX family)](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver | Reported | Unverified |  |
| [Redragon M916 Pro 4K](protocols.md#redragon-m916-pro-4k) | 1K or 4K receiver; USB cable | Reported | Partial | The 4K receiver and one USB cable confirmed, including charging; other receivers and the other cable unverified. |
| [Redragon M991 / K1NG Max](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Remotto MadMouse](protocols.md#eweadn-x23-pro) | 2.4 GHz receiver | Reported | Verified | Same receiver as the EWEADN X23 Pro. |
| [RK M3](protocols.md#eweadn-s9-rk-m3-and-machenike-l9-x1-beiying-protocol) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ROCCAT Kone Pro Air](protocols.md#roccat-kone-pro-air) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ROCCAT Kone XP Air](protocols.md#roccat-kone-xp-air) | 2.4 GHz receiver; USB cable | Reported | Verified | Confirmed on the receiver and on the USB cable, where it has its own icon. |
| [Royal Kludge MG6 Pro](protocols.md#royal-kludge-mg6-pro) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Scyrox 8K](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 8K receiver; USB cable | Reported | Unverified |  |
| [Scyrox V12M](protocols.md#scyrox) | 2.4 GHz receiver | Reported | Unverified |  |
| [Sharkoon Skiller SGM50W](protocols.md#compx-sharkoon-and-zenith) | 2.4 GHz receiver | Reported | Unverified |  |
| [Sony INZONE Mouse-A](protocols.md#sony-inzone-mouse-a) | 2.4 GHz receiver or USB cable | Reported | Verified | Four steps (low, medium, good, high), shown as an approximate level. |
| [Sprime PM1](protocols.md#ninjutso-sora-v2-sprime-pm1) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [SteelSeries Aerox 3 Wireless](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [SteelSeries Aerox 3 Wireless (USB cable)](protocols.md#steelseries-aerox-3-wireless) | USB cable | Reported | Unverified | Its own entry next to the receiver's. |
| [SteelSeries Aerox 3 Wireless CS2 Dragon Lore](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver | Reported | Likely |  |
| [SteelSeries Aerox 3 Wireless Gen 2](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver; USB cable | Reported | Unverified | No level for about a minute after the cable goes in or out. |
| [SteelSeries Aerox 5 Wireless (USB cable)](protocols.md#steelseries-aerox-3-wireless) | USB cable | Reported | Unverified | Its own entry next to the receiver's. |
| [SteelSeries Aerox 5 Wireless / Destiny 2 Edition / Diablo IV Edition](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver | Reported | Likely |  |
| [SteelSeries Aerox 9 Wireless](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver | Reported | Verified |  |
| [SteelSeries Aerox 9 Wireless (USB cable)](protocols.md#steelseries-aerox-3-wireless) | USB cable | Reported | Unverified | Its own entry next to the receiver's. |
| [SteelSeries Aerox 9 Wireless WOW Edition](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver | Reported | Likely |  |
| [SteelSeries Prime Mini Wireless](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [SteelSeries Prime Wireless](protocols.md#steelseries-aerox-3-wireless) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [SteelSeries Rival 3 Wireless](protocols.md#steelseries-rival-3-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [SteelSeries Rival 3 Wireless Gen 2](protocols.md#steelseries-rival-3-wireless) | 2.4 GHz receiver | Not reported | Likely |  |
| [SteelSeries Rival 650 Wireless](protocols.md#steelseries-rival-3-wireless) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Taidu TSG808](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver | Reported | Verified |  |
| [Teevolution mouse](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | Receiver or USB cable | Reported | Unverified |  |
| [Teevolution Terra Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 1K or 2.4 GHz receiver | Reported | Partial | 1K receiver level confirmed. |
| [Thunderobot ML903](protocols.md#thunderobot-ml903-nearlink) | NearLink receiver | Not reported | Unverified |  |
| [Valkyrie VK M3 / VK M3 Lite](protocols.md#vortexseries-ignix-f3-pro-valkyrie-vk-m3-and-ajazz-aj159-apex-openmouse) | 2.4 GHz receiver; USB cable | Not reported | Unverified | Named from the mouse's model code on the AJAZZ AJ179 V2 MAX receiver. |
| [VAXEE E1 Wireless](protocols.md#vaxee-wireless-mice-3057) | 4K receiver | Reported | Verified |  |
| [VAXEE wireless mice (other models)](protocols.md#vaxee-wireless-mice-3057) | 4K receiver; USB cable | Reported | Likely |  |
| [VGN Da-family mice (Dragonfly MasterGT / Y2 / UFO / F1 SE / F2 Master)](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; not read over the cable |
| [VGN Dragonfly 4K](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 4K receiver; USB cable | Reported | Verified |  |
| [VGN Dragonfly Turbo (3 Turbo / F1 V5 Turbo / 3 MINI Turbo / 3 RT+)](protocols.md#vgn-dragonfly-turbo-batteryhub-114) | 2.4 GHz receiver | Not reported | Unverified | Ported from BatteryHub |
| [VGN F1 (1K receiver)](protocols.md#fantech-helios-go-xd5-redragon-invader-pro) | 1K receiver | Reported | Verified |  |
| [VortexSeries IGNIX F3 Pro](protocols.md#vortexseries-ignix-f3-pro-valkyrie-vk-m3-and-ajazz-aj159-apex-openmouse) | USB cable | Reported | Unverified | Charging only; the cable shows no level. |
| [VXE Dragonfly R1](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub |
| [VXE MAD R](protocols.md#compx-mice-from-batterytray) | 1K receiver; USB cable | Reported | Unverified | Separate icons, apart from the MAD 8K dongle. |
| [VXE R1 NK (USB cable)](protocols.md#vxe-r1-nk-cable-batteryhub-114) | USB cable | Reported | Unverified | Ported from BatteryHub; shares the dongle's entry |
| [VXE R1 Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver | Reported | Likely |  |
| [VXE R1 Pro (USB cable)](protocols.md#compx-layout-receivers-and-cables-batteryhub-114) | USB cable | Reported | Unverified | Ported from BatteryHub; shares the receiver's entry |
| [VXE R1 Pro Max](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [VXE R1 SE+](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [Waizowl OGM Pro V2](protocols.md#waizowl-ogm-pro-v2) | 8K receiver; USB cable | Varies | Partial | Charging inferred on cable; unknown on receiver. |
| [WLmouse Beast G](protocols.md#wlmouse-beast-x-and-beast-x-mini-pro) | 8K receiver; USB cable | Reported | Unverified |  |
| [WLmouse Beast Miao](protocols.md#wlmouse-beast-miao) | 8K receiver; USB cable | Reported | Verified | Level within 1 % of the WL MOUSE HUB web driver; charging confirmed on the cable. |
| [WLmouse Beast X / Beast X V2 / Beast X Mini Pro](protocols.md#wlmouse-beast-x-and-beast-x-mini-pro) | 8K or 1K receiver; supported USB cable | Reported | Likely |  |
| [WLmouse Beast X 8K / Beast X Mini](protocols.md#wlmouse-beast-x-8k-beast-x-pro-and-beast-x-mini-batteryhub-114) | 8K receiver; USB cable | Reported | Unverified | Ported from BatteryHub; also the Sword X 8K and Beast X Mini Pro cables |
| [WLmouse Beast X Max](protocols.md#wlmouse-beast-x-max) | 8K receiver; USB cable | Reported | Verified | A valid wired reply takes priority over the receiver while the charging flag settles. |
| [WLmouse Beast X Pro](protocols.md#wlmouse-beast-x-pro) | 8K receiver; USB cable | Reported | Partial | Receiver and charging confirmed; cable id unverified. |
| [WLmouse Beast X V2 (USB cable)](protocols.md#wlmouse-huan-strider-ying-and-beast-x-v2-cable-batterytray) | USB cable | Reported | Unverified | Has its own icon, apart from the receiver's. |
| [WLmouse Huan / Huan M / Strider / Ying](protocols.md#wlmouse-huan-strider-ying-and-beast-x-v2-cable-batterytray) | 8K receiver; USB cable | Reported | Unverified | Receiver and cable have separate icons. |
| [WLmouse Sword X 8K](protocols.md#wlmouse-sword-x-8k) | 8K receiver | Reported | Verified |  |
| [Wraith W1 / W1 Freestyle](protocols.md#wraith-w1) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Xtrfy M4 RGB Wireless](protocols.md#areson--redragon-m915-m913) | 2.4 GHz receiver | Reported | Unverified |  |
| [Zaopin Z2 4K](protocols.md#zaopin-z2-4k) | 4K receiver; USB cable; Bluetooth LE | Varies | Verified | Bluetooth charging is not reported. |
| [Zebronics wireless mouse](protocols.md#zebronics) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Zenith Pro](protocols.md#compx-sharkoon-and-zenith) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ZOWIE EC-CW / DW series / U2](protocols.md#zowie-ec-cw-dw-series-and-u2) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |

## Keyboards

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [8BitDo Retro 87 Mechanical Keyboard](protocols.md#8bitdo-retro-87-mechanical-keyboard) | 2.4 GHz receiver or USB | USB-inferred | Unverified |  |
| [AJAZZ AK820 Max Plus](protocols.md#semico) | 2.4 GHz receiver or USB | USB-inferred | Unverified |  |
| [AJAZZ AK820 Pro](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Varies | Unverified | Charging only from the AJAZZ device-info reply. |
| [AJAZZ AK980 PRO](protocols.md#ajazz-ak980-pro) | 2.4 GHz receiver | Not reported | Verified |  |
| [AJAZZ AK992](protocols.md#evision-family-receivers) | 2.4 GHz receiver | Reported | Unverified |  |
| [Alienware Pro Wireless Gaming Keyboard](protocols.md#alienware-pro-wireless-gaming-keyboard) | 2.4 GHz receiver | Reported | Verified |  |
| [ASUS ROG Azoth](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Verified |  |
| [ASUS ROG Azoth (USB cable)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | USB cable | Reported | Unverified | Shares the OMNI receiver's entry. |
| [ASUS ROG Azoth 96 HE](hid-target-safety.md#asus-shared-speednova-receiver) | Shared SPEEDNOVA receiver | Reported | Partial | Earlier hardware confirmation; hardened path awaits retest. |
| [ASUS ROG Azoth Extreme / Extreme SE](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Likely |  |
| [ASUS ROG Azoth Extreme / Extreme SE (USB cable)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | USB cable | Reported | Unverified | Shares the OMNI receiver's entry. |
| [ASUS ROG Azoth X](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Verified |  |
| [ASUS ROG Azoth X (USB cable)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | USB cable | Reported | Unverified | Shares the OMNI receiver's entry. |
| [ASUS ROG Falchion](protocols.md#asus-rog-keyboards-on-their-own-dongle) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [ASUS ROG Falchion RX Low Profile](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Verified |  |
| [ASUS ROG Falchion RX Low Profile (USB cable)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | USB cable | Reported | Unverified | Shares the OMNI receiver's entry. |
| [ASUS ROG Strix Morph 96 Wireless](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Verified |  |
| [ASUS ROG Strix Scope II 96 / RX Wireless](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | OMNI receiver | Reported | Likely |  |
| [ASUS ROG Strix Scope II 96 / RX Wireless (USB cable)](protocols.md#asus-rog-keyboards-on-their-own-dongle) | USB cable | Reported | Unverified | Shares the OMNI receiver's entry. |
| [ASUS ROG Strix Scope RX TKL Wireless / Deluxe](protocols.md#asus-rog-keyboards-on-their-own-dongle) | 2.4 GHz receiver | Reported | Partial | Deluxe confirmed; cable is not a battery connection. |
| [ATK A87 Pro](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [ATK A98 Pro](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 2.4 GHz receiver | Reported | Partial | Level and charging read on hardware on one of its two receiver ids. The other receiver id reads the level only (no charging) and is unconfirmed. |
| [ATK V75X](protocols.md#atk-v75x) | 2.4 GHz receiver or USB | Reported | Verified | One active ATK or VGN keyboard is read at a time. |
| [ATK YOGO 75 PRO](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [ATK Z87](protocols.md#atk-zero-8k-nano-mercury-and-z87) | 2.4 GHz receiver | Reported | Unverified |  |
| [Attack Shark X66](protocols.md#attackshark-x66) | 2.4 GHz receiver | Not reported | Verified |  |
| [Attack Shark X820 Ultra](protocols.md#attack-shark-r5-ultra) | 2.4 GHz receiver | Not reported | Verified |  |
| [Attack Shark X98](protocols.md#semico) | 2.4 GHz receiver or USB | USB-inferred | Unverified |  |
| [AULA F108 Pro](protocols.md#aula-f108-pro) | 2.4 GHz receiver | Not reported | Partial | Earlier level confirmation; hardened path awaits retest. |
| [AULA F75](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | Compatible Compx receiver | Reported | Unverified | Only the compatible receiver variant is read. |
| [AULA F87 Pro](protocols.md#mchose-g75-pro-or-aula-f99-pro) | 2.4 GHz receiver | Reported | Verified | Shown as Compx 2.4 GHz keyboard. |
| [AULA F87 Pro V2C](protocols.md#aula-keyboards) | 2.4 GHz receiver | Reported | Verified | Charging unconfirmed. |
| [AULA F99 Pro](protocols.md#mchose-g75-pro-or-aula-f99-pro) | 2.4 GHz receiver | Reported | Verified | Shown as Compx 2.4 GHz keyboard; charging unconfirmed. |
| [AULA HERO 68 Air](protocols.md#aula-hero-68-air) | 2.4 GHz receiver | Reported | Unverified |  |
| [AULA HERO 68 XS](protocols.md#aula-hero-68-air) | USB cable | Reported | Unverified |  |
| [AULA MINI60HE MAX](protocols.md#aula-keyboards) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [CHERRY MX 2.0S Wireless](protocols.md#cherry-pixiu-75-and-mx-20s-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [CHERRY MX 2.0S WL Pro](protocols.md#cherry-pixiu-75-and-mx-20s-wireless) | 2.4 GHz receiver or USB | Reported | Unverified | Receiver and cable are separate entries. |
| [CHERRY MX 3.0S Wireless](protocols.md#cherry-mx-30s-wireless) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [CHERRY MX-LP 2.1 Compact Wireless](protocols.md#cherry-mx-lp-21-compact-wireless) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [CHERRY PIXIU 75](protocols.md#cherry-pixiu-75-and-mx-20s-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [CIDOO QK104 PRO](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [CIDOO QK61](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [CM81 Zeno](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Compx BY receiver keyboards (second receiver id)](protocols.md#compx-by-keyboard-receiver-3554fb40) | 2.4 GHz receiver | Reported | Unverified |  |
| [Corsair K100 Air Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair K57 RGB Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [Corsair K65 PLUS Wireless](protocols.md#corsair-k65-plus-wireless) | Slipstream receiver | Not reported | Unverified |  |
| [Corsair K65 PLUS Wireless (USB cable)](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair K70 Core TKL Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair K70 Pro Mini Wireless](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair MAKR 75](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | USB cable | Reported | Unverified |  |
| [Corsair VANGUARD 96 Wireless](protocols.md#corsair-slipstream-v2-receiver-1b1c2b1b) | Slipstream v2 receiver or USB | Reported | Verified | Level confirmed on the receiver and the cable, charging on the cable; iCUE shows no percentage to compare. |
| [DAREU A84](protocols.md#dareu-ek75-pro-husky-nomadic-and-a84) | Wired or 2.4 GHz | Not reported | Unverified |  |
| [DAREU EK75 Pro](protocols.md#dareu-ek75-pro-husky-nomadic-and-a84) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [ENDORFY Celeris 1800](protocols.md#endorfy-celeris-1800) | 2.4 GHz receiver | Reported | Unverified |  |
| [Epomaker G84 HE](protocols.md#royuan-24-ghz-keyboards-31514011) | 2.4 GHz receiver | USB-inferred | Partial | Sleeping or charging can distort cached level; USB level withheld. |
| [EPOMAKER Galaxy100](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [EPOMAKER P75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Epomaker TH80 ISO and compatible ROYUAN keyboards](protocols.md#royuan-24-ghz-keyboards-31514011) | 2.4 GHz receiver or USB | USB-inferred | Partial | TH80 ISO level confirmed; receiver charging unknown. |
| [EPOMAKER TIDE 75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Essential75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [EWEADN X87 (2.4G Dongle)](protocols.md#eweadn-x87) | 2.4 GHz receiver | Reported | Partial | Level confirmed; charging unconfirmed. USB cable is not queried. |
| [GANSS GS3075T](protocols.md#ganss-gs3075t) | 2.4 GHz receiver | Reported | Verified |  |
| [GANSS GS3104T-PRO](protocols.md#ganss-gs3104t-pro) | 2.4 GHz receiver | Reported | Partial | Level confirmed; charging unconfirmed. |
| [Husky Nomadic](protocols.md#dareu-ek75-pro-husky-nomadic-and-a84) | 2.4 GHz receiver | Reported | Partial | Level and charging seen on hardware with an earlier test reader; no vendor software shows a level to compare. The current reader still needs a retest. |
| [I-CHIP receiver keyboards (Yunzii B87, MageGee Light87)](protocols.md#i-chip-keyboard-receiver) | 2.4 GHz receiver | Not reported | Unverified | The receiver repeats the level from the last reconnect. |
| [iLovBee B75 (shared receiver)](protocols.md#vgn-and-ilovbee-keyboard-receivers) | 2.4 GHz receiver | Reported | Unverified | Shown under a generic name; other brands use the same receiver. |
| [IO Custom 68](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [iRocks K107R](protocols.md#vgn-and-ilovbee-keyboard-receivers) | 2.4 GHz receiver; Bluetooth | Reported | Verified | Shown under a generic name on its receiver; Bluetooth charging depends on Windows. |
| [JZM5](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Keychron K5 Max](protocols.md#keychron-additions) | Receiver or USB | Reported | Unverified |  |
| [Keychron Q6 Ultra 8K](protocols.md#keychron-additions) | Receiver or USB | Reported | Unverified |  |
| [Lemokey Link receiver keyboards](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [LEOBOG Hi75C Pro](protocols.md#pulsar-x2-v2-mini-pulsar-x2-crazylight-mini-atk-vxe-r1-se-vxe-r1-pro-max) | Compatible Compx receiver | Reported | Unverified | Only the compatible receiver variant is read. |
| [Linky87](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Lofree Flow Lite84](protocols.md#lofree-flow-lite84) | 2.4 GHz receiver | Reported | Verified |  |
| [Lofree Flow2](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Lofree Hyzen](protocols.md#lofree-hyzen) | 2.4 GHz receiver | Not reported | Unverified | Asked once when Halo starts, then only while you type on it, so it can still sleep; the last level stays shown in between and turns grey once the keyboard is asleep. |
| [Logitech MK710 / M710 keyboard](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | Unifying receiver | Reported | Verified | Coarse battery levels. |
| [M1 V5 VIA](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [MAD60](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [MCHOSE G75 Pro](protocols.md#mchose-g75-pro-or-aula-f99-pro) | 2.4 GHz receiver | Reported | Verified | Shown as Compx 2.4 GHz keyboard; charging unconfirmed. |
| [MCHOSE G98 Pro](protocols.md#mchose-k87--g98-pro) | 2.4 GHz receiver | Reported | Verified |  |
| [MCHOSE K87](protocols.md#mchose-k87--g98-pro) | 2.4 GHz receiver | Reported | Verified | Charging transitions unconfirmed on this model. |
| [MCHOSE K87 / K99 (receiver with Apple's id)](protocols.md#mchose-k87--k99-on-the-05ac024f-receiver) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE K87 V3](protocols.md#mchose-k87-v3-24-ghz-receiver) | 2.4 GHz receiver | Reported | Verified | Keyboard must be awake for fresh battery data. |
| [MCHOSE K99 V3](protocols.md#mchose-k99-v3-24-ghz) | 2.4 GHz receiver | Reported | Verified |  |
| [Meletrix Zoom64](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Meletrix Zoom75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [MonsGeek FUN60 Pro](protocols.md#monsgeek-fun60-pro) | 2.4 GHz receiver | Not reported | Verified |  |
| [MSI FORGE GK600 TKL WIRELESS](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [MSI FORGE TKL W FRIEREN EDITION](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [MSI STRIKE PRO WIRELESS](protocols.md#msi-versa-pro-wireless-and-strike-pro-wireless) | 2.4 GHz receiver or USB | Reported | Verified | External power state is reported. |
| [NuPhy Air75 V2](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [NuPhy Halo75 V2](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [NuPhy Halo96 V2](protocols.md#nuphy) | 2.4 GHz receiver | Reported | Unverified | Requires compatible custom QMK firmware. |
| [NuPhy WH80](protocols.md#nuphy) | USB | Reported | Unverified |  |
| [NUT65](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Perixx PERIBOARD-835 II](protocols.md#perixx-periboard-835-ii) | 2.4 GHz receiver; USB cable | USB-inferred | Verified | Level matched Windows over Bluetooth; charging shows only while on its USB cable from the PC, not on a wall charger. |
| [PMO 80](protocols.md#pmo-hub-keyboards-pmo-wave-75-aurora-80-pmo-p75-pmo-80) | 2.4 GHz receiver or USB | Not reported | Unverified |  |
| [PMO Aurora 80](protocols.md#pmo-hub-keyboards-pmo-wave-75-aurora-80-pmo-p75-pmo-80) | 2.4 GHz receiver or USB | Not reported | Unverified |  |
| [PMO P75](protocols.md#pmo-hub-keyboards-pmo-wave-75-aurora-80-pmo-p75-pmo-80) | 2.4 GHz receiver or USB | Not reported | Unverified |  |
| [PMO Wave 75](protocols.md#pmo-hub-keyboards-pmo-wave-75-aurora-80-pmo-p75-pmo-80) | 2.4 GHz receiver or USB | Not reported | Unverified |  |
| [Razer BlackWidow V3 Mini / V4 Mini / V4 Tenkeyless HyperSpeed](protocols.md#razer-deathstalker-v2-pro-blackwidow-v3-mini-v4-mini-and-v4-tenkeyless-hyperspeed) | HyperSpeed receiver or USB | Reported | Unverified |  |
| [Razer BlackWidow V3 Pro](protocols.md#razer-blackwidow-v3-pro) | HyperSpeed receiver or USB | Reported | Unverified |  |
| [Razer BlackWidow V4 Low-profile HyperSpeed](protocols.md#razer-deathstalker-v2-pro-blackwidow-v3-mini-v4-mini-and-v4-tenkeyless-hyperspeed) | HyperSpeed receiver or USB | Reported | Partial | Receiver level confirmed; cable and charging unconfirmed. |
| [Razer BlackWidow V4 Low-profile TKL HyperSpeed](protocols.md#razer-newer-mouse-and-keyboard-ids) | HyperSpeed receiver or USB | Reported | Unverified |  |
| [Razer DeathStalker V2 Pro](protocols.md#razer-deathstalker-v2-pro-blackwidow-v3-mini-v4-mini-and-v4-tenkeyless-hyperspeed) | HyperSpeed receiver or USB | Reported | Unverified |  |
| [Razer DeathStalker V2 Pro TKL](protocols.md#razer-deathstalker-v2-pro-tkl) | HyperSpeed receiver or USB | Reported | Partial | Receiver confirmed; USB battery path unconfirmed. |
| [Razer Joro](protocols.md#razer-newer-mouse-and-keyboard-ids) | HyperSpeed receiver | Reported | Unverified |  |
| [Razer Pro Type Ergo](protocols.md#razer-newer-mouse-and-keyboard-ids) | HyperSpeed receiver or USB | Reported | Unverified |  |
| [Razer Pro Type Ultra](protocols.md#razer-pro-type-ultra) | HyperSpeed receiver | Reported | Unverified |  |
| [Reccazr R66](protocols.md#reccazr-r66) | 2.4 GHz receiver | Reported | Partial | Level confirmed; charging unconfirmed. Shown as "Wireless Gaming Keyboard", the name its receiver reports. One active ATK or VGN keyboard is read at a time. |
| [Red Square Alumix TKL](protocols.md#red-square-alumix-tkl-rsq-20055) | 2.4 GHz receiver | Not reported | Verified |  |
| [Redragon Arlokks K742B](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Redragon Ucal Pro (K673 Pro)](protocols.md#redragon-ucal-pro-k673-pro) | 2.4 GHz receiver | Reported | Partial | Level matched at 100 %; charging seen only when full. |
| [REKT Hiro 60](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Royal Kludge keyboards on the RK 2.4G Dongle](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Royal Kludge R75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [SKN Qinglong](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [SONiX wireless keyboard dongles](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [Spade65](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [SteelSeries Apex Pro TKL Wireless](protocols.md#steelseries-apex-pro-tkl-wireless) | 2.4 GHz receiver; USB cable | Reported | Verified | Level on the receiver and charging on the cable confirmed. |
| [URX Core75](protocols.md#urx-core75-24-ghz) | 2.4 GHz receiver | Not reported | Verified | Battery level only; EVO75 is not supported by this reader. |
| [VGN N75 PRO](protocols.md#delux-m900-pro-and-vgn-n75-pro) | 2.4 GHz receiver | Reported | Partial | Earlier level confirmation; one active ATK or VGN keyboard at a time. |
| [VGN N75 V2 / V108 / V87 V2 / V98 Pro V3](protocols.md#vgn-and-ilovbee-keyboard-receivers) | 2.4 GHz receiver | Reported | Unverified |  |
| [VGN S99 / V98 PRO / V98 PRO V2 / VXE75 / VXE75 V2](protocols.md#delux-m900-pro-and-vgn-n75-pro) | 2.4 GHz receiver | Reported | Unverified | Only one ATK / VGN / VXE receiver of this kind is read at a time, even if its keyboard is idle. |
| [Vortex NS75](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [VXE V87](protocols.md#delux-m900-pro-and-vgn-n75-pro) | 2.4 GHz receiver | Reported | Unverified | Only one ATK / VGN / VXE receiver of this kind is read at a time, even if its keyboard is idle. |
| [W-SOFLE](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [WEIKAV Lucky65 V2](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [WEIKAV MAX102](protocols.md#sonix-keyboard-dongles) | 2.4 GHz receiver | Not reported | Unverified | Battery level only, in 2.4 GHz mode. |
| [WEIKAV NUT75](protocols.md#weikav-nut75) | 2.4 GHz receiver | Reported | Partial | Level confirmed; charging unconfirmed. |

## Headsets & Audio

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [AirPods, AirPods Pro (experimental)](protocols.md#airpods-experimental) | Bluetooth LE advertisement, listen only | Reported | Unverified | Off until turned on in Settings > Advanced. Earbuds and case in 10% steps, shown only while AirPods of that model are connected to this PC; another pair of the same model nearby can still show instead of yours. |
| [AKG N9 Hybrid](protocols.md#akg) | USB-C receiver | Not reported | Unverified |  |
| [Akko Verge S9 Ultra](protocols.md#akko-verge-s9-ultra) | 2.4 GHz receiver; USB cable | USB-inferred | Verified |  |
| [Alienware AW920H](protocols.md#alienware-aw920h) | 2.4 GHz receiver | Reported | Unverified |  |
| [Astro A50 Gen 5](protocols.md#astro-a50-gen-5-logitech-046d0b1c) | Base station | Reported | Unverified |  |
| [ASTRO A50 X](protocols.md#astro-a50-x) | Base station | Reported | Verified | Level and charging on the dock confirmed. |
| [ASUS ROG Delta II](protocols.md#asus-rog-delta-ii) | 2.4 GHz receiver | Reported | Partial | Level and charging confirmed on the standard receiver; the Phantom Blade Zero edition is unverified. |
| [ASUS ROG Pelta](protocols.md#asus-rog-pelta) | 2.4 GHz receiver | Reported | Verified |  |
| [ASUS ROG Strix Go 2.4](protocols.md#asus-rog-strix-go-24) | 2.4 GHz receiver or USB | Varies | Verified | Approximate voltage-derived level. |
| [ASUS TUF Gaming H3 Wireless](protocols.md#asus-tuf-gaming-h3-wireless) | 2.4 GHz receiver | Reported | Verified | Coarse voltage-derived level. |
| [ATK Mercury I / M1](protocols.md#atk-zero-8k-nano-mercury-and-z87) | USB receiver | Not reported | Unverified |  |
| [ATK N9 Pro](protocols.md#atk-n9-pro) | 2.4 GHz receiver | Reported | Verified |  |
| [ATK N9 Pro (USB cable)](protocols.md#atk-n9-pro-cable-and-n9-ultra) | USB cable | Reported | Unverified | With the receiver also plugged in, each shows its own icon. |
| [ATK N9 Ultra](protocols.md#atk-n9-pro-cable-and-n9-ultra) | 2.4 GHz receiver; USB cable | Reported | Unverified | Level in 10% steps. With both plugged in, each shows its own icon. |
| [ATK N9 V2 Ultimate / PRO / Ultra](protocols.md#atk-n9-v2-ultimate--pro--ultra) | 2.4 GHz receiver | Reported | Unverified |  |
| [Audeze Maxwell](protocols.md#audeze-maxwell) | 2.4 GHz receiver or USB-C | USB-inferred | Verified |  |
| [AULA A7Pro](protocols.md#aula-a7pro) | 2.4 GHz receiver or USB | USB-inferred | Unverified |  |
| [Corsair HS80 Max v2 Wireless](protocols.md#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless) | Wireless receiver | Reported | Verified | Level read; iCUE shows no percentage to compare. Charging confirmed. |
| [Corsair HS80 Max Wireless](protocols.md#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless) | Wireless receiver | Reported | Unverified |  |
| [Corsair HS80 RGB Wireless (original)](protocols.md#corsair-hs80-rgb-wireless-original-direct-usb-and-wireless-receiver) | 2.4 GHz receiver or USB | USB-inferred | Verified |  |
| [Corsair HS80 RGB Wireless (original) (other receiver revision)](protocols.md#corsair-receivers-and-virtuoso-ids-from-batterytray) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Corsair Virtuoso Max Wireless](protocols.md#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless) | Wireless receiver | Reported | Unverified |  |
| [Corsair Virtuoso RGB Wireless](protocols.md#corsair-receivers-and-virtuoso-ids-from-batterytray) | Slipstream receiver or USB | Reported | Unverified | With both plugged in, each shows its own icon. |
| [Corsair Virtuoso RGB Wireless SE](protocols.md#corsair-virtuoso-rgb-wireless-se--xt) | Slipstream receiver or USB | Reported | Partial | Multi-device receiver verified; other revisions unconfirmed. |
| [Corsair Virtuoso RGB Wireless XT](protocols.md#corsair-virtuoso-rgb-wireless-se--xt) | Slipstream receiver or USB | Reported | Unverified |  |
| [Corsair Void / Void Pro / Void Elite / HS70 Wireless (other receivers)](protocols.md#corsair-void-wireless-family) | 2.4 GHz receiver | Reported | Unverified |  |
| [Corsair Void Elite Wireless](protocols.md#corsair-void-elite-wireless) | 2.4 GHz receiver | Reported | Verified | Battery level and charging confirmed on both receivers (`0a55`, `0a51`). |
| [Corsair Void Max Wireless v2](protocols.md#corsair-receivers-and-virtuoso-ids-from-batterytray) | Wireless receiver | Reported | Unverified |  |
| [Corsair Void v2 Wireless](protocols.md#corsair-void-v2-wireless-virtuoso-max-wireless-hs80-max-wireless) | Wireless receiver | Reported | Unverified |  |
| [Dark Project HS6 PRO](protocols.md#bluetooth-only-headset-limits) | Bluetooth | Windows-dependent | Partial | Battery via Bluetooth only; USB receiver is unsupported. |
| [DARKRIM SHADOW](protocols.md#darkrim-shadow) | USB receiver | Reported | Unverified | Coarse battery levels. |
| [ENDORFY Viro Wireless](protocols.md#endorfy-viro-wireless) | 2.4 GHz receiver | Not reported | Unverified |  |
| [EPOS GSP 670 (GSA 70 dongle)](protocols.md#epos-gsp-670-gsa-70-dongle) | GSA 70 USB dongle | Not reported | Verified | Level only, in the headset's own 20% steps. EPOS Gaming Suite must be closed. |
| [FIFINE HT6](protocols.md#fifine-ht6) | 2.4 GHz receiver | Reported | Unverified |  |
| [Fractal Design Scape](protocols.md#fractal-design-scape) | 2.4 GHz receiver or USB-C | Reported | Unverified |  |
| [Google Fast Pair earbuds, e.g. Pixel Buds (experimental)](protocols.md#google-fast-pair-earbuds-experimental) | Bluetooth LE advertisement, listen only | Reported | Unverified | Off until turned on in Settings > Advanced. Shown as "Fast Pair earbuds"; other Fast Pair earbuds nearby can show instead of yours. |
| [HECATE G5 Max](protocols.md#hecate-g5-max) | 2.4 GHz receiver; USB cable | Reported | Unverified |  |
| [HUAWEI FreeBuds (experimental)](protocols.md#huawei-freebuds-experimental) | Bluetooth Classic, connected to this PC | Reported | Partial | Off until turned on in Settings > Advanced. Earbuds and case, read from the connected earbuds at most every 5 minutes. Levels confirmed on a FreeBuds Pro 5; charging was not seen with the case on its cable. Other models may show only Windows' own level. |
| [HyperX Cloud Alpha 2](protocols.md#hyperx-cloud-alpha-2) | 2.4 GHz base station | Reported | Verified |  |
| [HyperX Cloud Alpha Wireless](protocols.md#hyperx-cloud-alpha-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Cloud Core Wireless](protocols.md#hyperx-cloud-core-wireless) | 2.4 GHz receiver or USB-C | Reported | Unverified | Approximate voltage-derived level. |
| [HyperX Cloud Flight (PlayStation)](protocols.md#hyperx-ids-on-existing-readers) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Cloud Flight S](protocols.md#hyperx-ids-on-existing-readers) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Cloud Flight Wireless](protocols.md#hyperx-cloud-flight-wireless) | 2.4 GHz receiver | Reported | Unverified | Approximate level; percentage unavailable while charging. |
| [HyperX Cloud II Core Wireless](protocols.md#hyperx-cloud-ii-core-wireless) | 2.4 GHz receiver (both modes) | Reported | Verified |  |
| [HyperX Cloud II Wireless (HP revision)](protocols.md#hyperx-cloud-ii-wireless) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Cloud II Wireless (Kingston revision)](protocols.md#hyperx-cloud-ii-wireless) | 2.4 GHz receiver | Reported | Verified |  |
| [HyperX Cloud III S Wireless](protocols.md#hyperx-cloud-iii-s-wireless) | 2.4 GHz receiver | Reported | Verified |  |
| [HyperX Cloud III Wireless (confirmed receiver revision)](protocols.md#hyperx-cloud-iii-wireless) | 2.4 GHz receiver | Reported | Verified | Receiver revisions differ; see protocol notes to identify yours. |
| [HyperX Cloud III Wireless (other receiver revisions)](protocols.md#hyperx-cloud-iii-wireless) | 2.4 GHz receiver | Reported | Unverified | Receiver revisions differ; see protocol notes to identify yours. |
| [HyperX Cloud Stinger 2 Wireless](protocols.md#hyperx-cloud-stinger-2-wireless) | 2.4 GHz receiver | Reported | Verified | Level and charging confirmed; read at most once a minute. |
| [HyperX Cloud Stinger 3 Wireless](protocols.md#hyperx-ids-on-existing-readers) | 2.4 GHz receiver | Reported | Unverified |  |
| [HyperX Cloud Stinger Core Wireless](protocols.md#hyperx-cloud-stinger-core-wireless) | 2.4 GHz receiver | Reported | Unverified | Approximate voltage-derived level. |
| [Jabra Evolve2 65 Flex (USB cable)](protocols.md#jabra-link-390-and-evolve-variants) | USB cable | Reported | Unverified |  |
| [Jabra Evolve2 65 via Link 380](protocols.md#jabra-link-380--link-390) | Link 380 adapter | Reported | Verified | Level confirmed; charging transitions unconfirmed. |
| [Jabra Evolve3 75 (USB cable)](protocols.md#jabra-link-390-variant-and-evolve3-75-cable) | USB cable | Reported | Unverified |  |
| [Jabra Evolve3 75 via Link 390](protocols.md#jabra-link-390-variant-and-evolve3-75-cable) | Link 390 adapter | Reported | Unverified |  |
| [Jabra headsets via other Link 380 / Link 390 variants](protocols.md#jabra-link-380--link-390) | Link 380 / Link 390 adapter | Reported | Likely | Individual adapter and headset combinations unconfirmed. |
| [JBL Quantum 350 Wireless](protocols.md#jbl-quantum-350-wireless) | 2.4 GHz receiver | Not reported | Unverified |  |
| [JBL Quantum 360 / 610 / 810 Wireless](protocols.md#jbl-quantum-350-wireless) | 2.4 GHz receiver | Reported | Partial | Quantum 810 level and charging from the PC's USB port confirmed; with a wall charger the charging state stays unknown. |
| [JBL Quantum 520 / 650 / 850 / 950 Wireless and X variants](protocols.md#jbl-quantum-hidv3-520--650--850--950) | 2.4 GHz receiver or USB | Reported | Unverified |  |
| [JBL Quantum 910 Wireless](protocols.md#jbl-quantum-910-wireless) | 2.4 GHz receiver | Not reported | Verified | Updates arrive as device events; quiet readings are shown stale. |
| [Logitech ASTRO A20 X](protocols.md#logitech-g522-lightspeed-and-astro-a20-x) | LIGHTSPEED receiver or USB cable | Reported | Unverified | With both plugged in, each shows its own icon. |
| [Logitech G PRO X 2 LIGHTSPEED](protocols.md#logitech-g-pro-x-2-lightspeed) | LIGHTSPEED receiver | Reported | Verified |  |
| [Logitech G-series headsets (other HID++ models)](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | LIGHTSPEED receiver | Reported | Likely |  |
| [Logitech G321 LIGHTSPEED](protocols.md#logitech-g321-lightspeed) | LIGHTSPEED receiver or Bluetooth | Windows-dependent | Verified | Receiver supplies level only; Bluetooth charging depends on Windows. |
| [Logitech G325 LIGHTSPEED](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | LIGHTSPEED receiver | Reported | Verified |  |
| [Logitech G435 LIGHTSPEED](protocols.md#logitech-g435-lightspeed-046d0acb-realtek-receiver) | LIGHTSPEED receiver | Not reported | Verified | Approximate level; updates can be up to 15 minutes apart. |
| [Logitech G522 LIGHTSPEED](protocols.md#logitech-g522-lightspeed-and-astro-a20-x) | LIGHTSPEED receiver | Reported | Verified | Level and charging confirmed. |
| [Logitech G535](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | LIGHTSPEED receiver | Reported | Verified | Approximate voltage-derived level. |
| [Logitech G735](protocols.md#logitech-g735) | LIGHTSPEED receiver | Reported | Unverified |  |
| [Logitech PRO X 3 LIGHTSPEED](protocols.md#logitech-pro-x-3-lightspeed) | LIGHTSPEED receiver | Reported | Verified | Headset, separate from the PRO X3 SUPERSTRIKE mouse. Level and the charging transition confirmed on hardware. |
| [MCHOSE R9](protocols.md#mchose-r9) | 2.4 GHz receiver | Reported | Verified |  |
| [MCHOSE V9 Pro](protocols.md#mchose-v9-pro) | 2.4 GHz receiver; USB cable | Reported | Verified |  |
| [MCHOSE V9 Pro 2](protocols.md#mchose-v9-pro-2) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE V9 Turbo / V9 Turbo Headset](protocols.md#mchose-v9-turbo-headset-and-v9-turbo) | 2.4 GHz receiver | Reported | Unverified |  |
| [MCHOSE X9](protocols.md#mchose-x9) | 2.4 GHz receiver | Reported | Verified | Cable mode retains last reported level; charging unconfirmed. |
| [MOONDROP GM01 Pro](protocols.md#moondrop-gm01-pro) | 2.4 GHz receiver or USB | USB-inferred | Unverified | Cable charging inferred; battery percentage unavailable over USB. |
| [ONIKUMA B2](protocols.md#bluetooth-only-headset-limits) | Bluetooth | Windows-dependent | Partial | Battery via Bluetooth only; USB and receiver are unsupported. |
| [Plantronics Voyager 8200 UC](protocols.md#plantronics-voyager-8200-uc-bt600-adapter) | BT600 adapter | Reported | Verified |  |
| [PULSE Elite](protocols.md#pulse-elite) | PlayStation Link adapter | Not reported | Verified |  |
| [PULSE Explore](protocols.md#pulse-explore) | PlayStation Link adapter | Not reported | Unverified | Shows the lower earbud level. |
| [Razer Barracuda Pro](protocols.md#razer-barracuda-pro-24-ghz) | 2.4 GHz receiver | Reported | Verified |  |
| [Razer Barracuda X (2021)](protocols.md#razer-barracuda-x-2021) | 2.4 GHz receiver | Reported | Partial | Estimated battery level. Charging transitions unverified. |
| [Razer Barracuda X (2022)](protocols.md#razer-barracuda-x-2022-24-ghz) | 2.4 GHz receiver | Varies | Verified | Approximate voltage-derived level and charging estimate until the headset reports its own; that report is unconfirmed. |
| [Razer Barracuda X (2022) (earlier receiver revisions)](protocols.md#razer-barracuda-x-2022-24-ghz) | 2.4 GHz receiver | Reported | Partial | Level confirmed on the `054E` receiver; charging isn't shown yet. Read at most once a minute; see protocol notes to identify your receiver. |
| [Razer Barracuda X Chroma](protocols.md#razer-barracuda-x-chroma) | 2.4 GHz receiver | Reported | Verified | Level matches Razer Synapse; charging shows with the cable in. |
| [Razer BlackShark V2 HyperSpeed](protocols.md#razer-blackshark-v2-hyperspeed-mediatek) | 2.4 GHz receiver or USB-C | Reported | Partial | Battery confirmed; receiver and cable not separately verified. |
| [Razer BlackShark V2 Pro (2020)](protocols.md#razer-blackshark-v2-pro-2020) | 2.4 GHz receiver | Reported | Verified | Charging can make the percentage unreliable. |
| [Razer BlackShark V2 Pro (2023)](protocols.md#razer-blackshark-v2-pro-2023) | 2.4 GHz receiver | Reported | Verified | Charging changes can appear immediately when using the wireless receiver. |
| [Razer BlackShark V2 Pro (Xbox)](protocols.md#razer-blackshark-v3-cables-v2-pro-xbox-and-nari) | 2.4 GHz receiver | Reported | Verified | Only with the receiver switched to USB mode; in Xbox mode it is not read. |
| [Razer BlackShark V3](protocols.md#razer-blackshark-v3-blackshark-v3-pro) | 2.4 GHz receiver | Reported | Unverified |  |
| [Razer BlackShark V3 and V3 Pro (USB cable)](protocols.md#razer-blackshark-v3-cables-v2-pro-xbox-and-nari) | USB cable | Reported | Unverified |  |
| [Razer BlackShark V3 Pro](protocols.md#razer-blackshark-v3-blackshark-v3-pro) | 2.4 GHz receiver | Reported | Verified |  |
| [Razer BlackShark V3 Pro Xbox](protocols.md#razer-blackshark-v3-blackshark-v3-pro) | 2.4 GHz receiver or USB | Reported | Verified | On USB, charging may start only after the headset is switched off, then back on. |
| [Razer BlackShark V3 X HyperSpeed](protocols.md#razer-blackshark-v3-x-hyperspeed) | 2.4 GHz receiver or USB | Reported | Verified |  |
| [Razer BlackShark V3 X Xbox](protocols.md#razer-blackshark-v3-x-hyperspeed) | 2.4 GHz receiver | Reported | Verified | USB mode on a PC does not provide battery data. |
| [Razer Hammerhead V3 X HyperSpeed](protocols.md#razer-hammerhead-v3-x-hyperspeed) | Charging-case receiver | Not reported | Verified | Earbud level confirmed; charging and in-case behavior unconfirmed. |
| [Razer Kraken Kitty V3 Pro](protocols.md#razer-kraken-v4-pro-and-kraken-kitty-v3-pro) | 2.4 GHz receiver or USB cable | Reported | Unverified | With both plugged in, each shows its own icon. |
| [Razer Kraken V4](protocols.md#razer-kraken-v4) | 2.4 GHz receiver or USB-C | Reported | Verified |  |
| [Razer Kraken V4 Pro](protocols.md#razer-kraken-v4-pro-and-kraken-kitty-v3-pro) | Control hub or USB cable | Varies | Unverified | Charging may be unknown on the cable. With both plugged in, each shows its own icon. |
| [Razer Nari](protocols.md#razer-blackshark-v3-cables-v2-pro-xbox-and-nari) | 2.4 GHz receiver | Reported | Unverified | Approximate level. |
| [ROCCAT Syn Max Air](protocols.md#roccat-syn-max-air) | 2.4 GHz receiver | Reported | Unverified | Approximate level; percentage unavailable while charging. |
| [Skullcandy PLYR / Crusher PLYR 720](protocols.md#skullcandy-plyr--crusher-plyr-720) | 2.4 GHz receiver | Reported | Partial | PLYR transport evidence does not verify every variant. |
| [Sony INZONE Buds](protocols.md#sony-inzone-buds) | USB-C dongle | Not reported | Unverified | Shows the lower bud that is out of the case. |
| [Sony INZONE H5](protocols.md#sony-inzone-h5) | 2.4 GHz receiver | Reported | Unverified |  |
| [Sony INZONE H9](protocols.md#sony-inzone-h9) | 2.4 GHz receiver | Reported | Verified |  |
| [Sony INZONE H9 II](protocols.md#sony-inzone-h9-ii) | 2.4 GHz receiver | Reported | Partial | Earlier level confirmation; bounded reader and charging await retest. |
| [SteelSeries Arctis 9 (later hardware revision)](protocols.md#steelseries-arctis-9-later-revision) | 2.4 GHz receiver | Reported | Unverified |  |
| [SteelSeries Arctis and GameBuds (other models)](protocols.md#steelseries-arctis-and-gamebuds-other-models) | Wireless base station or receiver | Varies | Likely | GameBuds shows the lower earbud level. |
| [SteelSeries Arctis Nova 3P Wireless](protocols.md#steelseries-arctis-and-gamebuds-other-models) | 2.4 GHz receiver | Reported | Verified |  |
| [SteelSeries Arctis Nova 7](protocols.md#steelseries-arctis-nova-7) | 2.4 GHz receiver | Reported | Verified |  |
| [SteelSeries Arctis Nova Elite](protocols.md#steelseries-arctis-nova-elite) | Wireless base station | Reported | Verified |  |
| [SteelSeries Arctis Nova Pro Omni](protocols.md#steelseries-arctis-nova-pro-additions) | Wireless base station | Reported | Unverified |  |
| [SteelSeries Arctis Nova Pro Wireless / X](protocols.md#steelseries-arctis-nova-pro-wireless-103812e0-103812e5-x) | Wireless base station | Reported | Unverified |  |
| [Turtle Beach Atlas Air](protocols.md#turtle-beach-enabled-headsets) | 2.4 GHz receiver | Reported | Verified |  |
| [Turtle Beach Stealth 600X Gen 3](protocols.md#turtle-beach-stealth-600x-gen-3-transmitters) | 2.4 GHz transmitter | Reported | Verified | Only one of its two transmitter revisions is read; the protocol notes name which one. Swarm II must be closed. |
| [Turtle Beach Stealth 700 Gen 3](protocols.md#turtle-beach-enabled-headsets) | 2.4 GHz transmitter | Reported | Partial | Several transmitter variants; individual variants have differing evidence. |
| [Turtle Beach Stealth Pro II](protocols.md#turtle-beach-enabled-headsets) | 2.4 GHz transmitter | Reported | Partial | Includes the Xbox variant and the PC charging dock; not every transmitter individually verified. Close Swarm II and similar headset apps: only one program gets the replies. |
| [VGN OMNISOUND](protocols.md#vgn-omnisound) | 2.4 GHz receiver | Not reported | Unverified |  |
| [XIBERIA K03S Wireless 7.1](protocols.md#xiberia-k03s-wireless-71) | 2.4 GHz receiver | Reported | Unverified | Level not shown while charging. |

## Controllers

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [8BitDo Pro 2 / SN30 Pro / SF30 Pro (DInput)](protocols.md#8bitdo-pro-2-pro-3-sn30-pro-sf30-pro-in-d-input-mode) | Bluetooth or USB | Reported | Unverified | Bluetooth level requires enhanced reports already enabled by a game. |
| [8BitDo Pro 3 (DInput)](protocols.md#8bitdo-pro-2-pro-3-sn30-pro-sf30-pro-in-d-input-mode) | Bluetooth or USB | Reported | Partial | Bluetooth level confirmed; no enhanced-report switch needed. |
| [8BitDo Ultimate 2 Wireless (DInput)](protocols.md#8bitdo-ultimate-2-wireless-dinput) | 2.4 GHz receiver or Bluetooth | Not reported | Partial | Receiver level confirmed; enhanced reports required; USB forces XInput. |
| [8BitDo Ultimate 2 Wireless (XInput)](protocols.md#8bitdo-ultimate-2-wireless-xinput) | 2.4 GHz receiver or Bluetooth | Windows-dependent | Verified | Receiver has no charging flag; USB does not provide battery data. |
| [8BitDo Ultimate 2.4G (DInput)](protocols.md#8bitdo-d-input-controllers-from-batteryhub) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; listen only. |
| [8BitDo Ultimate 2C Wireless (DInput)](protocols.md#8bitdo-d-input-controllers-from-batteryhub) | Bluetooth, USB or 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; listen only. |
| [8BitDo Ultimate 2C Wireless (XInput)](protocols.md#8bitdo-ultimate-2c-wireless-xinput) | 2.4 GHz receiver | Not reported | Partial | Shown as connected only: the receiver gives no battery level, and 8BitDo's own software shows none either. |
| [8BitDo Ultimate 3-mode (DInput)](protocols.md#8bitdo-d-input-controllers-from-batteryhub) | Bluetooth, USB or 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; listen only. |
| [8BitDo Ultimate 3C+ (XInput)](protocols.md#8bitdo-ultimate-3c-xinput) | 2.4 GHz receiver or Bluetooth | Windows-dependent | Verified | Receiver has no charging flag; Bluetooth depends on Windows. |
| [8BitDo Ultimate Bluetooth (DInput)](protocols.md#8bitdo-d-input-controllers-from-batteryhub) | Bluetooth | Reported | Unverified | Ported from BatteryHub; listen only. |
| [8BitDo Ultimate Wireless (DInput)](protocols.md#8bitdo-d-input-controllers-from-batteryhub) | USB | Reported | Unverified | Ported from BatteryHub; named by its USB product string. |
| [ASUS ROG Raikiri II](protocols.md#asus-rog-raikiri-ii) | 2.4 GHz receiver | Reported | Verified |  |
| [BEITONG KP20](protocols.md#beitong-kp20-and-kp70) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [BEITONG KP40D](protocols.md#beitong-kp40d) | 2.4 GHz receiver | Reported | Verified | Requires a single unambiguous controller; USB and Bluetooth not covered. |
| [BEITONG KP70](protocols.md#beitong-kp20-and-kp70) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [FlyDigi Apex 5](protocols.md#flydigi-apex-5) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; 20% steps. |
| [FlyDigi Vader 5 Pro](protocols.md#flydigi-vader-5-pro) | Vendor HID receiver or USB | Reported | Verified | 20% steps; standalone HID is used only without connected XInput slots. |
| [FlyDigi Vader Pro](protocols.md#gamesir-g7-pro-flydigi-vader-pro) | 2.4 GHz receiver | Windows-dependent | Verified | Windows battery report or coarse XInput fallback. |
| [GameSir Cyclone 2](protocols.md#gamesir-g7-pro-8k) | 2.4 GHz receiver or charging connection | Reported | Verified | Requires a single unambiguous controller. |
| [GameSir Cyclone 3](protocols.md#gamesir-nova-nova-vision-t3xs-cyclone-3-n3s) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [GameSir G7 Pro](protocols.md#gamesir-g7-pro-flydigi-vader-pro) | 2.4 GHz receiver | Windows-dependent | Partial | Some modes provide a placeholder instead of usable battery data. |
| [GameSir G7 Pro 8K (Aimlabs)](protocols.md#gamesir-g7-pro-8k) | 2.4 GHz receiver, USB or dock | Reported | Verified | Requires a single unambiguous controller. |
| [GameSir G7 Pro 8K (other editions)](protocols.md#gamesir-g7-pro-8k) | 2.4 GHz receiver, USB or dock | Reported | Unverified | Requires a single unambiguous controller. |
| [GameSir N3S](protocols.md#gamesir-nova-nova-vision-t3xs-cyclone-3-n3s) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [GameSir Nova / Nova 2 / Nova 2 Lite](protocols.md#gamesir-nova-nova-vision-t3xs-cyclone-3-n3s) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; no level while charging. |
| [GameSir Nova Vision](protocols.md#gamesir-nova-nova-vision-t3xs-cyclone-3-n3s) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [GameSir NovaPro (Super Nova)](protocols.md#gamesir-novapro-and-tarantula-pro-sapjoy) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; no level while charging. |
| [GameSir T3XS](protocols.md#gamesir-nova-nova-vision-t3xs-cyclone-3-n3s) | 2.4 GHz receiver or USB | Reported | Unverified | Ported from BatteryHub; requires a single unambiguous controller. |
| [GameSir Tarantula Pro](protocols.md#gamesir-novapro-and-tarantula-pro-sapjoy) | 2.4 GHz receiver | Reported | Unverified | Ported from BatteryHub; no level while charging. |
| [LeadJoy controllers (XInput)](protocols.md#leadjoy-controllers-xinput) | 2.4 GHz receiver | Reported | Verified | Requires a single unambiguous controller. The controller's own level jumps up while it charges. |
| [Nintendo Switch Pro Controller / Joy-Con](protocols.md#nintendo-switch-pro-controller-joy-con-l--r) | Bluetooth | Reported | Unverified | Coarse battery levels; USB is not read. |
| [NVIDIA SHIELD Controller (2017)](protocols.md#nvidia-shield-controller-2017) | USB or Bluetooth | Reported | Verified |  |
| [Sony DualSense](protocols.md#sony-dualsense-ps5) | USB or Bluetooth | Reported | Verified | Bluetooth level requires full reports or the optional full-mode setting. |
| [Sony DualSense Edge](protocols.md#sony-dualsense-ps5) | USB or Bluetooth | Reported | Unverified | Bluetooth level requires full reports; this variant is not separately confirmed. |
| [Sony DualShock 4](protocols.md#sony-dualshock-4-ps4) | USB or Bluetooth | Reported | Verified | Bluetooth level requires full reports or the optional full-mode setting. |
| [Steam Controller (2025), USB](protocols.md#steam-controller-2025-with-its-puck) | USB | Reported | Unverified | Recovered wired reader awaits hardware confirmation. |
| [Steam Controller (2025), with puck](protocols.md#steam-controller-2025-with-its-puck) | 2.4 GHz puck | Reported | Partial | Puck level confirmed; recovered multi-controller behavior unconfirmed. |
| [Xbox-compatible controllers (other models)](protocols.md#xbox-compatible-controllers-other-models) | Receiver, USB or Xbox wireless adapter | Windows-dependent | Likely | Uses the Windows product name when identifiable. Hides confirmed keyboard gamepad interfaces. Uses a coarse XInput level when the Windows percentage is ambiguous. |

## Microphones & Other

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [DJI Mic Mini 2](protocols.md#dji-mic-mini-2) | USB receiver | Reported | Verified | Approximate transmitter gauge; requires existing WinUSB binding. |
| [MAONO PD200W](protocols.md#maono-pd200w) | 2.4 GHz receiver | Not reported | Unverified |  |
| [Phone Link selected phone / tablet](protocols.md#phone-link-selected-cache) | Phone Link companion cache | Reported | Partial | Selected Android device verified; stale data marked last reported; iPhone unverified. |
| [Standard HID battery devices](protocols.md#standard-hid-battery) | USB / HID receiver | Varies | Unverified | Only devices exposing standard battery collections; vendor readers take priority. |

## Multi-device receivers

Each supported paired device gets its own reading. Model-specific entries above
describe confirmed combinations. EVision-family keyboards and mice are listed
in their own categories; a shared protocol family does not by itself imply a
shared multi-device receiver.

| Device | Connection | Charging | Status | Notes |
|---|---|---|---|---|
| [ASUS ROG OMNI receiver](protocols.md#asus-rog-omni-receiver-mice-and-keyboards) | Shared 2.4 GHz receiver | Reported | Partial | Mouse and keyboard read separately; only some paired models verified. |
| [Corsair Slipstream receivers (other paired devices)](protocols.md#corsair-bragi-receivers-cables-and-paired-devices) | Shared Slipstream receiver | Reported | Unverified | Each paired device read separately and named by its own model. |
| [Logitech HID++ mice and keyboards](protocols.md#logitech-more-hid-20-devices-and-g-series-headsets) | LIGHTSPEED, Unifying or Bolt receiver | Varies | Likely | Model-dependent percentage or coarse levels; paired devices read separately. |
| [Rongyuan 2.4 GHz receivers (Attack Shark, Akko, MonsGeek and other brands)](protocols.md#rongyuan-24-ghz-receivers-keyboard-and-mouse-slots) | Shared 2.4 GHz receiver | USB-inferred | Unverified | Keyboard and mouse read separately; a mouse moving to its cable shows charging without a level. |

Is your device missing, or does it show an incorrect level? See [Add your device](../README.md#add-your-device). For safe collection selection and limitations, see [HID target safety](hid-target-safety.md).
