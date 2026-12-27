using System.Text.Json.Serialization;

namespace HaloBattery.Core.Providers.Generic;

// Commands and identities live in reviewed definitions, never an expression language.
// Setters let source-generated metadata construct the object first, preserving optional
// property initializers. Required members and explicit nulls remain strictly checked.
public sealed class HidProtocolDefinition
{
    public required int SchemaVersion { get; set; }
    public required string Name { get; set; }
    public required string[] Sources { get; set; }
    public required int[] VendorIds { get; set; }
    public required HidDeviceGroupDefinition[] Groups { get; set; }
    public required HidExchangeDefinition[] Exchanges { get; set; }
    public required HidReplyParserDefinition[] Parsers { get; set; }
    public bool InterleaveGroups { get; set; }
    public string? ProviderName { get; set; }
    public bool GroupOrderByEnumeration { get; set; }
    public HidValueCurve[] Curves { get; set; } = [];
}

public sealed class HidDeviceGroupDefinition
{
    public required string Key { get; set; }
    public required string Name { get; set; }
    public string Kind { get; set; } = "mouse";
    public bool WakeOnInput { get; set; }
    public required HidDeviceBinding[] Bindings { get; set; }
    public HidGroupOrder Order { get; set; } = HidGroupOrder.Definition;
    public HidGroupSelection Selection { get; set; } = HidGroupSelection.FirstPerPid;
    public bool DeduplicatePaths { get; set; }
    public bool CacheSelectedPath { get; set; }
    public bool DeduplicateBeforeOrder { get; set; }
    public bool DeduplicatePerPid { get; set; }
    public HidReadingChoice Choose { get; set; } = HidReadingChoice.First;
    public int? MaxCandidatesPerPid { get; set; }
    public bool FirstSuccessPerPid { get; set; }
    public bool PreferSuccessfulPath { get; set; }
    public bool CacheLastAnswer { get; set; }
    public bool CacheName { get; set; }
    public bool ClearOnNoIdentity { get; set; }
    public bool ClearOnNoCollection { get; set; }
    public bool ClearOnExpiry { get; set; }
    public bool PreserveOfflineChargingKnown { get; set; }
    public bool WakeOnlyOffline { get; set; }
    // A reading kept for a device that stopped answering is marked asleep (#569).
    public bool MarkRetainedAsleep { get; set; }
    // #854 review: a reading kept for a device that stopped answering is shown as the last known
    // level with the battery query unavailable (PollingStale), not as asleep: for a dongle whose
    // vendor app shares the one answer slot, a missing answer doesn't say the headset sleeps.
    // Never together with markRetainedAsleep.
    public bool MarkRetainedStale { get; set; }
    // #854 review: the kept reading belongs to the HID path it was read from. When a poll lists the
    // group's collections but none at that path (the dongle swapped for another one, or moved to
    // another port, between two polls), the kept reading is dropped before anything is asked.
    public bool ClearOnPathChange { get; set; }
    public int[] DonglePids { get; set; } = [];
    public HidNamePolicy? NamePolicy { get; set; }
    public string? ApproxWhenCharging { get; set; }
    public HidQuerySequence? Sequence { get; set; }
    public bool ProbeUntilCharging { get; set; }
    public string? StatusProvider { get; set; }
    public bool NameFromProduct { get; set; }
    public bool TrimProductName { get; set; }
    public bool EmitAll { get; set; }
    public bool WakeOnlyWithLevel { get; set; }
    public bool ProductAfterDedup { get; set; }
    public bool RetainOnNoCollection { get; set; }
    public bool MergeByReplyIdentity { get; set; }
    public HidReplyIdentity[] ReplyIdentities { get; set; } = [];
    public HidEndpointRanking? Ranking { get; set; }
    /// <summary>A collection is a candidate only while the same physical receiver (the same composite
    /// USB device, with the same vendor id, product id and product string) also lists this other
    /// collection. For a receiver id and product string shared by several boards, where a second vendor
    /// collection tells one board layout from another (#816). When the transport can't say which
    /// receiver the candidate or its sibling belongs to, the candidate is not asked.</summary>
    public HidSiblingCollection? RequireSibling { get; set; }
    public bool RememberCableName { get; set; }
    public HidMissingPolicy OnSilence { get; set; } = HidMissingPolicy.Omit;
    public HidMissingPolicy OnNoIdentity { get; set; } = HidMissingPolicy.Omit;
    public HidMissingPolicy OnNoEligible { get; set; } = HidMissingPolicy.Omit;
    public HidMissingPolicy OnNoCollection { get; set; } = HidMissingPolicy.Omit;
    // Null means indefinite only when a policy explicitly retains a last reading.
    public double? RetentionSeconds { get; set; }
    public bool? OfflineChargingKnown { get; set; }
    public bool PreserveOfflineCharging { get; set; }
    public bool PreserveOfflineVia { get; set; }
    public bool ReceiverZeroOffline { get; set; }
    public bool NullLevelOffline { get; set; }
    public string? OptionalChargingExchange { get; set; }
    public string CableVia { get; set; } = "";
    public string ReceiverVia { get; set; } = "";
    // #701: product ids (of the definition's vendors) that a headset shows up as only while it is on
    // the PC's USB cable. While one is listed, a reading from the group is shown as charging. Its
    // absence proves nothing (a wall charger), so the reading's own charging state is kept then.
    // The listed id can't be tied to a receiver, so the rule applies only while exactly one physical
    // receiver of the group is attached (one HID device instance; several collections of it count
    // once). With two or more the reading's own charging state is kept (review on #828).
    public int[] ChargingWhilePresent { get; set; } = [];
}

public sealed class HidReplyIdentity
{
    public required int Pid { get; set; }
    public int? Model { get; set; }
    public required string Key { get; set; }
    public required string Name { get; set; }
}

public sealed class HidSiblingCollection
{
    public required int Page { get; set; }
    public required int Usage { get; set; }
    public int? Interface { get; set; }
}

public sealed class HidEndpointRanking
{
    public int? Page { get; set; }
    public int PageWeight { get; set; }
    public int? Usage { get; set; }
    public int UsageWeight { get; set; }
    public int? InterfaceCeiling { get; set; }
    public int? PreferredInterface { get; set; }
}

public sealed class HidDeviceBinding
{
    public required int Pid { get; set; }
    public bool AnyPid { get; set; }
    public int? Vid { get; set; }
    public bool Cable { get; set; }
    public string? Name { get; set; }
    public required string Exchange { get; set; }
    public bool AllowFull { get; set; }
    public HidCollectionFilter Filter { get; set; } = new();
}

public sealed class HidCollectionFilter
{
    public string? ProductContains { get; set; }
    public string? ProductEquals { get; set; }
    public bool TrimProduct { get; set; }
    public bool ProductIgnoreCase { get; set; }
    public bool CollapseProductWhitespace { get; set; }
    public bool RequireVendorInSelector { get; set; }
    public int[] Pages { get; set; } = [];
    public int? Page { get; set; }
    public int? Usage { get; set; }
    public int? Interface { get; set; }
    public HidLengthConstraint? InputLength { get; set; }
    public HidLengthConstraint? OutputLength { get; set; }
    public HidLengthConstraint? FeatureLength { get; set; }
}

public sealed class HidLengthConstraint
{
    public bool AllowUnknown { get; set; }
    public int? Exact { get; set; }
    public int? Min { get; set; }
    public int? Max { get; set; }
}

public sealed class HidExchangeDefinition
{
    public required string Id { get; set; }
    public HidPacketDefinition Packet { get; set; } = new();
    public HidSendKind SendKind { get; set; } = HidSendKind.SetFeature;
    public HidReadKind ReadKind { get; set; } = HidReadKind.GetFeature;
    public bool SetBlocking { get; set; }
    public int DrainMax { get; set; }
    // #816: write the sent request, each reply's start and the outcome to Diagnostics (a test build
    // for a reader nobody has confirmed yet; JSON readers are otherwise silent unless I/O fails).
    public bool TraceReplies { get; set; }
    // #854 review: write only the outcome to Diagnostics (the accepted level, or that no reply of
    // the expected shape came), never the sent request or raw reply bytes; for a reader confirmed
    // on hardware whose replies can carry other commands' payloads.
    public bool TraceOutcome { get; set; }
    public int DrainTimeoutMs { get; set; }
    public bool MonotonicDeadline { get; set; }
    public HidDeadlineScope DeadlineScope { get; set; } = HidDeadlineScope.Attempt;
    public HidReplyStopChecks? StopAfterReplyChecks { get; set; }
    public int ReportId { get; set; }
    public required int ReadLength { get; set; }
    public int ReadTimeoutMs { get; set; }
    public int Attempts { get; set; } = 1;
    public int[] AlternativeSendLengths { get; set; } = [];
    public int[] AlternativeReadLengths { get; set; } = [];
    public bool RequireExactWrite { get; set; }
    public bool CapsInputOutput { get; set; }
    public int InvalidReplyDelayMs { get; set; }
    public HidReplyStopChecks? IgnoredReplyChecks { get; set; }
    public int RetryDelayMs { get; set; }
    public int[] AttemptReadDelaysMs { get; set; } = [];
    public int ReadsPerAttempt { get; set; } = 1;
    public int ReadDelayMs { get; set; }
    public int? DeadlineMs { get; set; }
    public bool NegativeSendFails { get; set; } = true;
    public HidSendErrorPolicy SendErrorPolicy { get; set; } = HidSendErrorPolicy.Abort;
    public HidReadErrorPolicy ReadErrorPolicy { get; set; } = HidReadErrorPolicy.Abort;
    public required string Parser { get; set; }
    public int? Command { get; set; }
    public int? AcceptMin { get; set; }
    public int? AcceptMax { get; set; }
}

public sealed class HidReplyStopChecks
{
    public int MinLength { get; set; }
    public required HidByteCheck[] Checks { get; set; }
}

public sealed class HidPacketDefinition
{
    public string Prefix { get; set; } = "";
    // Length includes the leading zero ID; patch offsets address the final buffer.
    public int Length { get; set; }
    public bool UseOutputReportLength { get; set; }
    public bool UseFeatureReportLength { get; set; }
    public int FallbackLength { get; set; } = 32;
    public bool LeadingZero { get; set; }
    public HidPacketPatch[] Patches { get; set; } = [];
}

public sealed class HidPacketPatch
{
    public required int Offset { get; set; }
    public int? Value { get; set; }
    public int? CableValue { get; set; }
    public int? ReceiverValue { get; set; }
    public bool EchoCommand { get; set; }
}

public sealed class HidReplyParserDefinition
{
    public required string Id { get; set; }
    public required HidReplyCaseDefinition[] Cases { get; set; }
    public HidPrefixStripDefinition? StripPrefix { get; set; }
}

public sealed class HidPrefixStripDefinition
{
    public required int[] Prefix { get; set; }
    public int MinLength { get; set; } = 2;
    public int Remove { get; set; } = 1;
}

public sealed class HidReplyCaseDefinition
{
    public int MinLength { get; set; }
    public int? ExactLength { get; set; }
    public int[] Offsets { get; set; } = [0];
    public int? ScanFrom { get; set; }
    public int ScanTail { get; set; }
    public HidByteCheck[] Checks { get; set; } = [];
    public HidByteCheck[] ValidationChecks { get; set; } = [];
    public HidNumericCheck[] NumericChecks { get; set; } = [];
    // Structural matches commit an if/elif shape; scans may opt to keep searching.
    public bool StopOnMatch { get; set; } = true;
    public HidNumericField? Level { get; set; }
    public HidBooleanField? Charging { get; set; }
    public HidBooleanField? Connected { get; set; }
    public bool ChargingKnown { get; set; } = true;
    public HidReplyOutcome Outcome { get; set; } = HidReplyOutcome.Parsed;
    public bool EarlyOffline { get; set; }
    public bool NullLevelOffline { get; set; }
    public HidBooleanField? Full { get; set; }
    // Gates only the Full override, never the ordinary parser case.
    public bool OnlyIfAllowFull { get; set; } = true;
    public HidNumericField? Voltage { get; set; }
    public HidNumericField? Model { get; set; }
    public HidNumericField? Transport { get; set; }
    public HidNumericField? Temperature { get; set; }
}

public sealed class HidByteCheck
{
    public required int Offset { get; set; }
    public int Mask { get; set; } = 255;
    public int[] AllowedValues { get; set; } = [];
    public int[]? CableValues { get; set; }
    public bool EchoCommand { get; set; }
    public bool Negate { get; set; }
}

public sealed class HidNumericField
{
    public required int Offset { get; set; }
    public int Size { get; set; } = 1;
    public int Min { get; set; }
    public int Max { get; set; } = 100;
    public bool ZeroAs100 { get; set; }
    public bool BigEndian { get; set; }
    public bool Signed { get; set; }
    public int Mask { get; set; } = 65535;
    public int Scale { get; set; } = 1;
    public string? Curve { get; set; }
}

public sealed class HidBooleanField
{
    public bool? Constant { get; set; }
    public int? Offset { get; set; }
    public int Mask { get; set; } = 255;
    // Null means nonzero; an empty array accepts no byte value.
    public int[]? Values { get; set; }
    public bool Negate { get; set; }
    public bool OrCable { get; set; }
    public bool WhenOfflineFalse { get; set; }
}

public sealed record ParsedHidStatus(int? Level, bool Charging, bool Online,
    bool ChargingKnown = true, int? Voltage = null, HidReplyOutcome Outcome = HidReplyOutcome.Parsed, int? Model = null, int? Transport = null, int? Temperature = null)
{
    public string State => Outcome == HidReplyOutcome.Asleep ? "asleep" : "battery";
}

public sealed class HidNamePolicy
{
    public string Prefix { get; set; } = "";
    public string ContainsIgnoreCase { get; set; } = "";
    public required string DongleFallback { get; set; }
}

public sealed class HidQuerySequence
{
    public int Attempts { get; set; } = 1;
    public int RetryDelayMs { get; set; }
    public bool RequireCharging { get; set; }
    public HidSequenceOutput Output { get; set; } = HidSequenceOutput.RequireBattery;
    public bool ChargingKnownOnMissing { get; set; } = true;
    public required HidQueryStep[] Steps { get; set; }
}

public sealed class HidQueryStep
{
    public required string Exchange { get; set; }
    public required HidQueryRole Role { get; set; }
    public HidQueryAction OnMissing { get; set; } = HidQueryAction.NoReading;
    public HidQueryAction? OnSendFailure { get; set; }
    public HidQueryAction? OnReadFailure { get; set; }
    public HidQueryAction OnDisconnected { get; set; } = HidQueryAction.NoReading;
}

public sealed class HidNumericCheck
{
    public required HidNumericField Field { get; set; }
    public int? Min { get; set; }
    public int? Max { get; set; }
}

public sealed class HidValueCurve
{
    public required string Id { get; set; }
    public required HidCurveSegment[] Segments { get; set; }
}

public sealed class HidCurveSegment
{
    public int? Through { get; set; }
    public required HidCurveKind Kind { get; set; }
    public double Scale { get; set; }
    public double Offset { get; set; }
    public int Start { get; set; }
    public int[] Values { get; set; } = [];
    public int Value { get; set; }
}

[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidReadingChoice>))]
public enum HidReadingChoice { First, FirstCharging, LastUntilCharging, FirstChargingAfterAllPids }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidQueryRole>))]
public enum HidQueryRole { Link, Battery, Charging }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidQueryAction>))]
public enum HidQueryAction { Continue, NoReading, Omit, Offline, Retry }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidSequenceOutput>))]
public enum HidSequenceOutput { RequireBattery, LevelOrCharging }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidCurveKind>))]
public enum HidCurveKind { Linear, Table, Constant }

[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidGroupOrder>))]
public enum HidGroupOrder { Definition, Enumeration, PidEnumerationCableFirst, CableFirst, Ranked, PidEnumeration }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidGroupSelection>))]
public enum HidGroupSelection { All, FirstPerPid, First }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidMissingPolicy>))]
public enum HidMissingPolicy { Omit, Retain, Offline }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidSendKind>))]
public enum HidSendKind { SetFeature, Output, None }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidReadKind>))]
public enum HidReadKind { GetFeature, Input }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidDeadlineScope>))]
public enum HidDeadlineScope { Attempt, Exchange }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidSendErrorPolicy>))]
public enum HidSendErrorPolicy { Abort, NextAttempt }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidReadErrorPolicy>))]
public enum HidReadErrorPolicy { Abort, Continue }
[JsonConverter(typeof(StrictCamelCaseEnumConverter<HidReplyOutcome>))]
public enum HidReplyOutcome { Parsed, Asleep }

public sealed class StrictCamelCaseEnumConverter<T>() : JsonStringEnumConverter<T>(System.Text.Json.JsonNamingPolicy.CamelCase, false)
    where T : struct, Enum;
