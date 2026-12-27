using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HaloBattery.Core.Providers.Generic;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    NumberHandling = JsonNumberHandling.Strict, AllowDuplicateProperties = false,
    RespectNullableAnnotations = true, MaxDepth = 32,
    GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(HidProtocolDefinition))]
public partial class ProtocolJsonContext : JsonSerializerContext;

public static partial class ProtocolJson
{
    private const int MaximumDefinitionBytes = 1_048_576;
    private const int MaximumReportLength = 4096;

    public static HidProtocolDefinition Deserialize(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        Require(json.Length <= MaximumDefinitionBytes, "Definition exceeds its size limit.");
        var model = JsonSerializer.Deserialize(json, ProtocolJsonContext.Default.HidProtocolDefinition)
            ?? throw new JsonException("A HID definition cannot be null.");
        Validate(model);
        return model;
    }

    // Does not take ownership of an embedded-resource or caller-owned stream.
    public static HidProtocolDefinition Deserialize(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        Span<byte> block = stackalloc byte[4096];
        int count;
        while ((count = stream.Read(block)) != 0)
        {
            Require(buffer.Length + count <= MaximumDefinitionBytes, "Definition exceeds its size limit.");
            buffer.Write(block[..count]);
        }
        var bytes = buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length));
        if (bytes.StartsWith(new byte[] { 0xef, 0xbb, 0xbf })) bytes = bytes[3..];
        try { return Deserialize(new UTF8Encoding(false, true).GetString(bytes)); }
        catch (DecoderFallbackException error) { throw new JsonException("Definition must be UTF-8.", error); }
    }

    public static void Validate(HidProtocolDefinition model)
    {
        ArgumentNullException.ThrowIfNull(model);
        Require(model.SchemaVersion == 1, "Unsupported HID schema version.");
        Text(model.Name, "name");
        ValidateBatchThree(model);
        foreach (var source in ArrayOf(model.Sources, 1, 32, "sources")) Text(source, "source", 4096);
        var vendorIds = ArrayOf(model.VendorIds, 1, 32, "vendorIds");
        Require(vendorIds.All(value => value is > 0 and <= 65535) && vendorIds.Distinct().Count() == vendorIds.Length,
            "vendorIds must be unique USB vendor IDs.");
        var parsers = ArrayOf(model.Parsers, 1, 64, "parsers");
        var parserIds = UniqueIds(parsers.Select(parser => parser.Id), "parser");
        foreach (var parser in parsers) ValidateParser(parser);
        var exchanges = ArrayOf(model.Exchanges, 1, 64, "exchanges");
        var exchangeIds = UniqueIds(exchanges.Select(exchange => exchange.Id), "exchange");
        foreach (var exchange in exchanges)
        {
            Require(parserIds.Contains(exchange.Parser), "Exchange references an unknown parser.");
            ValidateExchange(exchange);
            var parser = parsers.Single(value => value.Id == exchange.Parser);
            bool requiresCommand = parser.Cases.Any(rule => rule.Checks.Concat(rule.ValidationChecks).Any(check => check.EchoCommand));
            Require(!requiresCommand || exchange.Command.HasValue, "Command-echo parser requires an exchange command.");
        }
        var groups = ArrayOf(model.Groups, 1, 128, "groups");
        UniqueIds(groups.Select(group => group.Key), "group key");
        foreach (var group in groups)
        {
            Text(group.Name, "group name"); Text(group.Kind, "group kind");
            Require(group.CableVia is not null && group.ReceiverVia is not null, "Via labels cannot be null.");
            Require(group.Order is HidGroupOrder.Definition or HidGroupOrder.Enumeration or HidGroupOrder.PidEnumerationCableFirst or HidGroupOrder.CableFirst or HidGroupOrder.Ranked or HidGroupOrder.PidEnumeration,
                "Invalid group order.");
            Require(group.Selection is HidGroupSelection.All or HidGroupSelection.FirstPerPid or HidGroupSelection.First,
                "Invalid group selection.");
            foreach (var policy in new[] { group.OnSilence, group.OnNoIdentity, group.OnNoEligible, group.OnNoCollection })
                Require(policy is HidMissingPolicy.Omit or HidMissingPolicy.Retain or HidMissingPolicy.Offline, "Invalid missing policy.");
            Require(group.RetentionSeconds is null || double.IsFinite(group.RetentionSeconds.Value) && group.RetentionSeconds.Value is > 0 and <= 86400,
                "Invalid retentionSeconds.");
            Require(!(group.MarkRetainedAsleep && group.MarkRetainedStale), "A kept reading is either asleep or stale, not both.");
            if (group.OptionalChargingExchange is not null)
                Require(exchangeIds.Contains(group.OptionalChargingExchange), "Unknown charging exchange.");
            if (group.StatusProvider is not null) Text(group.StatusProvider, "statusProvider");
            if (group.Ranking is { } ranking)
            {
                if (ranking.Page is int page) Range(page, 0, 65535, "rank page");
                if (ranking.Usage is int usage) Range(usage, 0, 65535, "rank usage");
                Range(ranking.PageWeight, 0, 1024, "rank page weight");
                Range(ranking.UsageWeight, 0, 1024, "rank usage weight");
                Require(ranking.Page.HasValue || ranking.PageWeight == 0, "Page weight needs a page.");
                Require(ranking.Usage.HasValue || ranking.UsageWeight == 0, "Usage weight needs a usage.");
                if (ranking.InterfaceCeiling is int ceiling) Range(ceiling, 0, 255, "rank interface ceiling");
                if (ranking.PreferredInterface is int preferred) Range(preferred, 0, 255, "preferred interface");
            }
            Require(group.Order != HidGroupOrder.Ranked || group.Ranking is not null, "Ranked order needs ranking rules.");
            if (group.RequireSibling is { } sibling)
            {
                Range(sibling.Page, 0, 65535, "sibling page"); Range(sibling.Usage, 0, 65535, "sibling usage");
                if (sibling.Interface is int number) Range(number, 0, 255, "sibling interface");
            }
            Require(!group.ProductAfterDedup || group.DeduplicatePaths, "Deferred product gate needs path deduplication.");
            var replyIdentities = ArrayOf(group.ReplyIdentities, 0, 256, "replyIdentities");
            var replyKeys = new HashSet<(int, int?)>();
            foreach (var reply in replyIdentities)
            {
                Range(reply.Pid, 0, 65535, "reply identity pid");
                if (reply.Model is int modelByte) Range(modelByte, 0, 255, "reply identity model");
                Text(reply.Key, "reply identity key"); Text(reply.Name, "reply identity name");
                Require(replyKeys.Add((reply.Pid, reply.Model)), "Duplicate reply identity.");
            }
            Require(!group.MergeByReplyIdentity || group.EmitAll && replyIdentities.Length != 0,
                "Reply identity merge needs all candidate results and explicit identities.");
            var bindings = ArrayOf(group.Bindings, 1, 256, "bindings");
            Require(replyIdentities.All(reply => bindings.Any(binding => binding.Pid == reply.Pid)), "Reply identity PID is not bound.");
            foreach (var pid in replyIdentities.Select(reply => reply.Pid).Distinct())
                Require(replyIdentities.Count(reply => reply.Pid == pid && reply.Model is null) == 1,
                    "Reply identity needs one fallback for each PID.");
            var identities = new HashSet<(int?, int)>();
            foreach (var binding in bindings)
            {
                Require(binding.Pid is >= 0 and <= 65535, "Invalid product ID.");
                Require(binding.Vid is null || vendorIds.Contains(binding.Vid.Value), "Binding vendor must be declared in vendorIds.");
                Require(identities.Add((binding.Vid, binding.Pid)), "Duplicate identity within a group.");
                Require(exchangeIds.Contains(binding.Exchange), "Binding references an unknown exchange.");
                if (binding.Name is not null) Text(binding.Name, "binding name");
                Require(binding.Filter is not null, "A binding filter cannot be null.");
                ValidateFilter(binding.Filter);
            }
        }
    }

    public static byte[] DecodeHex(string hex)
    {
        ArgumentNullException.ThrowIfNull(hex);
        Require(hex.Length <= MaximumReportLength * 3, "Packet prefix is too long.");
        try { return Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)); }
        catch (FormatException error) { throw new JsonException("Packet prefix must contain complete hexadecimal bytes.", error); }
    }

    private static void ValidateExchange(HidExchangeDefinition exchange)
    {
        Require(exchange.SendKind is HidSendKind.SetFeature or HidSendKind.Output or HidSendKind.None, "Invalid send kind.");
        Require(exchange.ReadKind is HidReadKind.GetFeature or HidReadKind.Input, "Invalid read kind.");
        Range(exchange.ReportId, 0, 255, "reportId");
        Range(exchange.ReadLength, 1, MaximumReportLength, "readLength");
        Range(exchange.ReadTimeoutMs, 0, 60000, "readTimeoutMs");
        Range(exchange.DrainMax, 0, 1024, "drainMax");
        Range(exchange.DrainTimeoutMs, 0, 60000, "drainTimeoutMs");
        Require(exchange.DrainMax == 0 || exchange.ReadKind == HidReadKind.Input && exchange.DrainTimeoutMs > 0,
            "Draining requires bounded input reads.");
        Require(exchange.DeadlineScope is HidDeadlineScope.Attempt or HidDeadlineScope.Exchange, "Invalid deadline scope.");
        Require(exchange.DeadlineScope != HidDeadlineScope.Exchange || exchange.DeadlineMs.HasValue, "Exchange deadline needs a duration.");
        Require(!exchange.MonotonicDeadline || exchange.DeadlineMs.HasValue, "Monotonic deadline needs a duration.");
        if (exchange.StopAfterReplyChecks is { } stop)
        {
            Range(stop.MinLength, 1, MaximumReportLength, "reply stop length");
            ValidateChecks(ArrayOf(stop.Checks, 1, 128, "reply stop checks"));
            Require(!stop.Checks.Any(check => check.EchoCommand) || exchange.Command.HasValue,
                "Reply stop echo needs a command.");
        }
        Range(exchange.Attempts, 1, 64, "attempts");
        Range(exchange.ReadsPerAttempt, 1, 1024, "readsPerAttempt");
        Range(exchange.RetryDelayMs, 0, 60000, "retryDelayMs");
        Range(exchange.ReadDelayMs, 0, 60000, "readDelayMs");
        if (exchange.DeadlineMs is int deadline) Range(deadline, 1, 60000, "deadlineMs");
        if (exchange.Command is int command) Range(command, 0, 255, "command");
        if (exchange.AcceptMin is int min) Range(min, 0, 65535, "acceptMin");
        if (exchange.AcceptMax is int max) Range(max, 0, 65535, "acceptMax");
        Require(exchange.AcceptMin is null || exchange.AcceptMax is null || exchange.AcceptMin <= exchange.AcceptMax,
            "acceptMin exceeds acceptMax.");
        Require(exchange.SendErrorPolicy is HidSendErrorPolicy.Abort or HidSendErrorPolicy.NextAttempt, "Invalid send-error policy.");
        Require(exchange.ReadErrorPolicy is HidReadErrorPolicy.Abort or HidReadErrorPolicy.Continue, "Invalid read-error policy.");
        foreach (int delay in ArrayOf(exchange.AttemptReadDelaysMs, 0, 64, "attemptReadDelaysMs")) Range(delay, 0, 60000, "attempt read delay");
        Require(exchange.Packet is not null, "Packet cannot be null.");
        var packet = exchange.Packet;
        int prefixLength = DecodeHex(packet.Prefix).Length + (packet.LeadingZero ? 1 : 0);
        Range(packet.Length, exchange.SendKind == HidSendKind.None ? 0 : 1, MaximumReportLength, "packet length");
        Require(prefixLength <= packet.Length, "Packet prefix does not fit its wire length.");
        Range(packet.FallbackLength, 1, MaximumReportLength, "fallback length");
        Require(!packet.UseOutputReportLength || exchange.SendKind == HidSendKind.Output &&
            (exchange.AlternativeSendLengths?.Length ?? -1) == 0, "Dynamic output length needs an output exchange without alternative lengths.");
        var lengths = ArrayOf(exchange.AlternativeSendLengths, 0, 64, "alternativeSendLengths");
        foreach (int length in lengths)
        {
            Range(length, 1, MaximumReportLength, "alternative send length");
            Require(length >= prefixLength, "Packet prefix does not fit an alternative wire length.");
        }
        var patches = ArrayOf(packet.Patches, 0, 64, "patches");
        Require(patches.Select(patch => patch.Offset).Distinct().Count() == patches.Length, "Duplicate packet patch offset.");
        foreach (var patch in patches)
        {
            Range(patch.Offset, 0, packet.Length - 1, "patch offset");
            Require(lengths.All(length => patch.Offset < length), "Patch does not fit an alternative wire length.");
            int modes = (patch.Value.HasValue ? 1 : 0) + (patch.EchoCommand ? 1 : 0) +
                (patch.CableValue.HasValue || patch.ReceiverValue.HasValue ? 1 : 0);
            Require(modes == 1, "A patch must select exactly one value source.");
            Require(patch.CableValue.HasValue == patch.ReceiverValue.HasValue, "Cable patches need both branch values.");
            foreach (int? value in new[] { patch.Value, patch.CableValue, patch.ReceiverValue })
                if (value is int number) Range(number, 0, 255, "patch byte");
            Require(!patch.EchoCommand || exchange.Command.HasValue, "Command patch requires an exchange command.");
        }
    }

    private static void ValidateParser(HidReplyParserDefinition parser)
    {
        foreach (var rule in ArrayOf(parser.Cases, 1, 64, "parser cases"))
        {
            Range(rule.MinLength, 0, MaximumReportLength, "minLength");
            if (rule.ExactLength is int exact)
            {
                Range(exact, 0, MaximumReportLength, "exactLength");
                Require(exact >= rule.MinLength, "Exact length is less than minimum length.");
            }
            var offsets = ArrayOf(rule.Offsets, 0, 64, "offsets");
            foreach (int offset in offsets) Range(offset, 0, MaximumReportLength, "case offset");
            if (rule.ScanFrom is int from) Range(from, 0, MaximumReportLength, "scanFrom");
            else Require(offsets.Length != 0, "A non-scanning case needs offsets.");
            Range(rule.ScanTail, 0, MaximumReportLength, "scanTail");
            Require(rule.Outcome is HidReplyOutcome.Parsed or HidReplyOutcome.Asleep, "Invalid reply outcome.");
            ValidateChecks(ArrayOf(rule.Checks, 0, 128, "checks").Concat(ArrayOf(rule.ValidationChecks, 0, 128, "validationChecks")));
            Number(rule.Level); Number(rule.Voltage); Number(rule.Model); Number(rule.Transport);
            Boolean(rule.Charging); Boolean(rule.Connected); Boolean(rule.Full);
        }
        if (parser.StripPrefix is { } strip)
        {
            Bytes(ArrayOf(strip.Prefix, 1, 64, "strip prefix"), "strip prefix");
            Range(strip.MinLength, 1, MaximumReportLength, "strip minimum length");
            Range(strip.Remove, 1, strip.Prefix.Length, "strip count");
            Require(strip.MinLength >= strip.Prefix.Length, "Strip prefix exceeds its minimum length.");
        }
    }

    private static void ValidateChecks(IEnumerable<HidByteCheck> checks)
    {
        foreach (var check in checks)
        {
            Range(check.Offset, -MaximumReportLength, MaximumReportLength, "check offset");
            Range(check.Mask, 0, 255, "check mask");
            Bytes(ArrayOf(check.AllowedValues, 0, 256, "allowedValues"), "allowed values");
            if (check.CableValues is not null) Bytes(ArrayOf(check.CableValues, 0, 256, "cableValues"), "cable values");
            Require(!check.EchoCommand || check.AllowedValues.Length == 0 && check.CableValues is null,
                "A command check cannot also select constant values.");
        }
    }

    private static void ValidateFilter(HidCollectionFilter filter)
    {
        if (filter.ProductContains is not null) Text(filter.ProductContains, "productContains", 512);
        if (filter.ProductEquals is not null) Text(filter.ProductEquals, "productEquals", 512);
        if (filter.Page is int page) Range(page, 0, 65535, "usage page");
        if (filter.Usage is int usage) Range(usage, 0, 65535, "usage");
        if (filter.Interface is int number) Range(number, 0, 255, "interface");
        foreach (var constraint in new[] { filter.InputLength, filter.OutputLength, filter.FeatureLength })
        {
            if (constraint is null) continue;
            Require(constraint.Exact.HasValue || constraint.Min.HasValue || constraint.Max.HasValue, "Empty report-length constraint.");
            foreach (int? length in new[] { constraint.Exact, constraint.Min, constraint.Max })
                if (length is int value) Range(value, 0, MaximumReportLength, "report length");
            Require(constraint.Min is null || constraint.Max is null || constraint.Min <= constraint.Max,
                "Inconsistent report-length range.");
            Require(constraint.Exact is null || (constraint.Min is null || constraint.Exact >= constraint.Min) &&
                (constraint.Max is null || constraint.Exact <= constraint.Max), "Exact report length is outside its range.");
        }
    }

    private static void Number(HidNumericField? field)
    {
        if (field is null) return;
        Range(field.Offset, -MaximumReportLength, MaximumReportLength, "numeric offset");
        Require(field.Size is 1 or 2, "Only byte and little-endian ushort fields are supported.");
        int maximum = field.Signed ? field.Size == 1 ? 127 : 32767 : field.Size == 1 ? 255 : 65535;
        int minimum = field.Signed ? field.Size == 1 ? -128 : -32768 : 0;
        Range(field.Min, minimum, maximum, "numeric minimum"); Range(field.Max, minimum, maximum, "numeric maximum");
        Range(field.Mask, 0, 65535, "numeric mask"); Range(field.Scale, 1, 100, "numeric scale");
        Require(!field.Signed || field.Mask == 65535, "Signed fields cannot mask their sign bit.");
        Require(field.Curve is null || field.Scale == 1, "A curve cannot also scale a field.");
        Require(field.Min <= field.Max, "Numeric minimum exceeds maximum.");
        Require(!field.ZeroAs100 || field.Min == 0 && field.Max >= 100, "Zero-as-100 needs a 0..100 source range.");
    }

    private static void Boolean(HidBooleanField? field)
    {
        if (field is null) return;
        Require(!(field.Constant.HasValue && field.Offset.HasValue), "A boolean field has conflicting sources.");
        Require(field.Constant.HasValue || field.Offset.HasValue || field.OrCable, "A boolean field needs a source.");
        if (field.Offset is int offset) Range(offset, -MaximumReportLength, MaximumReportLength, "boolean offset");
        Range(field.Mask, 0, 255, "boolean mask");
        if (field.Values is not null) Bytes(ArrayOf(field.Values, 0, 256, "boolean values"), "boolean values");
        Require(field.Values is null || field.Offset.HasValue, "Boolean byte values require a byte source.");
    }

    private static HashSet<string> UniqueIds(IEnumerable<string> values, string role)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values) { Text(value, role); Require(seen.Add(value), "Duplicate " + role + "."); }
        return seen;
    }
    private static T[] ArrayOf<T>(T[]? values, int min, int max, string role)
    {
        Require(values is not null, role + " cannot be null.");
        var result = values!;
        Require(result.Length >= min && result.Length <= max, "Invalid " + role + " count.");
        Require(result.All(value => value is not null), role + " cannot contain null entries.");
        return result;
    }
    private static void Bytes(int[] values, string role) => Require(values.All(value => value is >= 0 and <= 255), "Invalid " + role + " byte.");
    private static void Text(string? value, string role, int max = 256) =>
        Require(!string.IsNullOrWhiteSpace(value) && value.Length <= max, "Invalid " + role + ".");
    private static void Range(int value, int min, int max, string role) => Require(value >= min && value <= max, "Invalid " + role + ".");
    private static void Require([DoesNotReturnIf(false)] bool condition, string message) { if (!condition) throw new JsonException(message); }
}
