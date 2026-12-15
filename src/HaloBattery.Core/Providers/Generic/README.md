# Declarative HID protocols

Only the explicitly named embedded resources in GenericHidDefinitions.Names (twenty-seven) are executable definitions. The loader uses ProtocolJsonContext source generation and validates the whole graph before a provider can enumerate or send. Definitions are repository-reviewed protocol data, not a user-configurable command language.

- Groups define stable keys, source names/kinds, PID bindings, ordering, successful-identity deduplication, collection gates and retention.
- Bindings declare cable identity, exact gates and the exchange. Product identity and page/usage/interface gates precede read-only metadata. A report-length rule (exact/min/max) rejects a candidate whose known length breaks it; an unknown length (neither hidapi nor Windows reports one) rejects it too unless the rule sets allowUnknown, which mirrors Python's hidlist.length_is / length_at_least (unknown is not zero).
- Exchanges declare fixed padded packets/optional zero report ID, typed cable/command patches, send/read API, lengths/report IDs, attempt delays, exact retry/read budgets and source error policy.
- Parsers use ordered structural cases and post-match validation; offsets/signature scans remain bounds checked. Distinct level, connected, charging, chargingKnown and voltage fields preserve unknown states.

Missing policies are context-sensitive by design: omit produces nothing; retain uses only a fresh cached value; offline after read silence uses a fresh value or emits unknown. Offline for a missing collection ignores cache by default (RedSquare); the explicit RetainOnNoCollection flag preserves G325's fresh level/charging when its target PID is present but no vendor collection remains. Null retention is indefinite only for an explicitly retaining policy (RK). Expiry never refreshes from an invalid frame.

Source helpers can use pure selectors without a vendor gate where Python assumes enumeration already happened; live Poll always enforces the declared VID/PID. Arbitrary external definition names/paths are rejected. There is no per-vendor switch, dynamic expression or reflection-based serialization. New batches require explicit resources/admission plus independent tests and source provenance; never infer commands from a convincing product name.

Schema DTOs use setters so generated metadata preserves omitted optional field initializers; explicit invalid nulls remain rejected. No fallback serializer is used. The protocol and transport tests validate those schema and compatibility rules.


Batch 2 adds typed policies for bounded pre-write input draining, command-echo query completion before final parsing, stable weighted endpoint ranking, an overall or per-attempt reply deadline, a monotonic Alpha 2 deadline, source product names and reply-model identity. The Cooler Master merge preserves first insertion order, ORs charging, keeps max level and takes Via from each new charging reading. Output length comes from the existing read-only caps adapter or the source fallback (32), never an opaque native handle. GS3075T deduplicates paths before its case-insensitive product gate; every live query still requires exact VID/PID/page/usage. Attack Shark uses only the status command and explicitly returns to blocking input mode. These are generic typed operations, not per-vendor executable hooks.

The frozen observations under tests/golden are replayed without hardware; replay success does not constitute a real-device verification.


Batch 3 adds bounded conditional sequences with separate send/read/missing/disconnected actions. Numeric fields explicitly select byte order, signedness, mask, scale or a reviewed curve. Curves are contiguous typed linear/table/constant segments, not arbitrary expressions; Cloud Flight's 327-point middle table preserves the exact Python integer-voltage result, with ties-to-even low rounding and no invented header or clamping. Retained charging knowledge, names, expiry/removal and display selection are independent source policies. NZXT's last answered cache can differ from its current first-charging display result.

URX normalizes all Python whitespace and compares the complete case-folded ASCII product identity after exact VID/PID checks, then enforces interface/page/usage before metadata or data I/O. Only its canonical33-byte GET7 reaches IHidDevice; the accepted HIDAPI Windows implementation pads to the actual output cap, returning that full count. Known input/output caps must fit33..32768; otherwise no write is sent. No opaque HIDAPI handle layout is used. Quantum350's absent feature caps may be unknown. JBL HIDV3 follows hidlist.length_at_least (featureLength min 11, allowUnknown): a collection whose feature length is unknown is still tried, and only a known feature length below 11 refuses it.

All24resources are explicitly admitted; the registry has40provider instances. The two JBL module identities deliberately retain source Name=jbl; existing per-instance coordinator ownership separates them without changing scheduler code. No vendor executable hook or reflection-based serialization was added. Wave2is24/24; stop before Corsair/restofWave3 andPhase4.
