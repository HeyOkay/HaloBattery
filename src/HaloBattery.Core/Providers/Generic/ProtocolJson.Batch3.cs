namespace HaloBattery.Core.Providers.Generic;

public static partial class ProtocolJson
{
    private static void ValidateBatchThree(HidProtocolDefinition model)
    {
        if (model.ProviderName is not null) Text(model.ProviderName, "providerName", 64);
        var curves = ArrayOf(model.Curves, 0, 16, "curves");
        var ids = UniqueIds(curves.Select(curve => curve.Id), "curve");
        foreach (var curve in curves)
        {
            var segments = ArrayOf(curve.Segments, 1, 32, "curve segments");
            int? previous = null;
            for (int i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                Require(segment.Through.HasValue == (i < segments.Length - 1), "Only the final curve segment must be unbounded.");
                if (segment.Through is int through)
                {
                    Range(through, -65535, 65535, "curve threshold");
                    Require(previous is null || through > previous.Value, "Curve thresholds must increase.");
                }
                Require(double.IsFinite(segment.Scale) && double.IsFinite(segment.Offset), "Curve coefficients must be finite.");
                var values = ArrayOf(segment.Values, 0, 65536, "curve values");
                switch (segment.Kind)
                {
                    case HidCurveKind.Linear:
                        Require(Math.Abs(segment.Scale) <= 100 && Math.Abs(segment.Offset) <= 65535 && values.Length == 0,
                            "Invalid linear curve segment."); break;
                    case HidCurveKind.Table:
                        Require(previous.HasValue && segment.Through.HasValue && segment.Start == previous.Value + 1 &&
                            (long)segment.Through.Value - segment.Start + 1 == values.Length && values.Length > 0,
                            "Curve table must cover its entire contiguous segment.");
                        Require(values.All(value => value is >= -65535 and <= 65535), "Curve table value out of range."); break;
                    case HidCurveKind.Constant:
                        Require(values.Length == 0, "Constant curves cannot contain tables."); Range(segment.Value, -65535, 65535, "curve constant"); break;
                    default: Require(false, "Unknown curve operation."); break;
                }
                previous = segment.Through;
            }
        }
        var exchanges = ArrayOf(model.Exchanges, 1, 64, "exchanges");
        var exchangeIds = exchanges.Select(exchange => exchange.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var exchange in exchanges)
        {
            var lengths = ArrayOf(exchange.AlternativeReadLengths, 0, 64, "alternativeReadLengths");
            foreach (int length in lengths) Range(length, 1, MaximumReportLength, "alternative read length");
            Require(lengths.Length == 0 || exchange.ReadKind == HidReadKind.GetFeature && exchange.DeadlineMs is null,
                "Alternative feature lengths cannot use an input deadline.");
            Range(exchange.InvalidReplyDelayMs, 0, 60000, "invalid reply delay");
            if (exchange.IgnoredReplyChecks is { } ignored)
            {
                Range(ignored.MinLength, 1, MaximumReportLength, "ignored reply length");
                ValidateChecks(ArrayOf(ignored.Checks, 1, 128, "ignored reply checks"));
                Require(!ignored.Checks.Any(check => check.EchoCommand) || exchange.Command.HasValue, "Ignored echo needs a command.");
            }
            Require(exchange.Packet is not null, "Packet cannot be null.");
            Require(!exchange.Packet.UseFeatureReportLength || exchange.SendKind == HidSendKind.SetFeature &&
                !exchange.Packet.UseOutputReportLength && (exchange.AlternativeSendLengths?.Length ?? -1) == 0,
                "Feature metadata length needs an exclusive feature send.");
            Require(!exchange.CapsInputOutput || exchange.SendKind == HidSendKind.Output && exchange.ReadKind == HidReadKind.Input &&
                exchange.RequireExactWrite && !exchange.Packet.UseOutputReportLength && !exchange.Packet.UseFeatureReportLength &&
                lengths.Length == 0, "Input/output caps require a fixed raw output and exact full write.");
        }
        foreach (var parser in ArrayOf(model.Parsers, 1, 64, "parsers"))
        foreach (var rule in ArrayOf(parser.Cases, 1, 64, "cases"))
        {
            foreach (var check in ArrayOf(rule.NumericChecks, 0, 64, "numeric checks"))
            {
                Require(check.Field is not null, "Numeric check needs a field."); Number(check.Field);
                Require(check.Min.HasValue || check.Max.HasValue, "Numeric check needs a bound.");
                Require(check.Min is null || check.Max is null || check.Min <= check.Max, "Invalid numeric check bounds.");
                if (check.Min is int min) Range(min, -65535, 65535, "numeric check minimum");
                if (check.Max is int max) Range(max, -65535, 65535, "numeric check maximum");
            }
            Number(rule.Temperature);
            foreach (var field in new[] { rule.Level, rule.Voltage, rule.Model, rule.Transport, rule.Temperature }
                .Concat(rule.NumericChecks.Select(check => check.Field)))
                if (field?.Curve is string curve) Require(ids.Contains(curve), "Unknown numeric curve.");
        }
        foreach (var group in ArrayOf(model.Groups, 1, 128, "groups"))
        {
            Require(group.Choose is HidReadingChoice.First or HidReadingChoice.FirstCharging or HidReadingChoice.LastUntilCharging or
                HidReadingChoice.FirstChargingAfterAllPids, "Invalid reading choice.");
            if (group.MaxCandidatesPerPid is int count) Range(count, 1, 256, "maximum candidates");
            var pids = ArrayOf(group.DonglePids, 0, 256, "donglePids");
            Require(pids.All(pid => pid is >= 0 and <= 65535) && pids.Distinct().Count() == pids.Length, "Invalid dongle PIDs.");
            Require(!group.DeduplicateBeforeOrder || group.DeduplicatePaths, "Early dedup requires path deduplication.");
            Require(!group.DeduplicatePerPid || group.DeduplicatePaths, "Per-PID dedup requires path deduplication.");
            Require(!group.PreferSuccessfulPath || group.MaxCandidatesPerPid.HasValue, "Successful-path priority needs a candidate cap.");
            Require(!group.CacheLastAnswer || group.Choose == HidReadingChoice.FirstChargingAfterAllPids, "Last-answer cache needs complete PID probing.");
            if (group.ApproxWhenCharging is not null) Text(group.ApproxWhenCharging, "charging approximation");
            if (group.NamePolicy is { } naming)
            {
                Require(naming.Prefix is not null && naming.ContainsIgnoreCase is not null, "Name policy cannot contain null text.");
                Text(naming.DongleFallback, "dongle fallback");
                Require(naming.Prefix.Length <= 256 && naming.ContainsIgnoreCase.Length <= 256, "Name policy text is too long.");
            }
            var bindings = ArrayOf(group.Bindings, 1, 256, "bindings");
            Require(!bindings.Any(binding => binding.AnyPid) || bindings.Length == 1 && bindings[0].AnyPid && pids.Length > 0,
                "Wildcard binding must be exclusive and explicitly classify dongles.");
            Require(!bindings.Any(binding => binding.AnyPid) || bindings[0].Filter is not null &&
                (bindings[0].Filter.Page.HasValue || (bindings[0].Filter.Pages?.Length ?? 0) > 0), "Wildcard PID needs an explicit vendor collection gate.");
            foreach (var binding in bindings)
            {
                Require(binding.Filter is not null, "Binding filter cannot be null.");
                var pages = ArrayOf(binding.Filter.Pages, 0, 256, "pages");
                Require(pages.All(page => page is >= 0 and <= 65535) && pages.Distinct().Count() == pages.Length, "Invalid usage pages.");
                Require(pages.Length == 0 || binding.Filter.Page is null, "Usage page cannot have two selectors.");
                Require(!binding.Filter.CollapseProductWhitespace || binding.Filter.ProductEquals is not null,
                    "Whitespace normalization requires an exact product identity.");
                Require(!binding.Filter.CollapseProductWhitespace || binding.Filter.ProductEquals!.All(ch => ch <= 127),
                    "Normalized exact product identities must use reviewed ASCII text.");
            }
            if (group.Sequence is not { } sequence) continue;
            Range(sequence.Attempts, 1, 64, "sequence attempts"); Range(sequence.RetryDelayMs, 0, 60000, "sequence retry delay");
            Require(sequence.Output is HidSequenceOutput.RequireBattery or HidSequenceOutput.LevelOrCharging, "Invalid sequence output policy.");
            var steps = ArrayOf(sequence.Steps, 1, 16, "sequence steps");
            Require(steps.Count(step => step.Role == HidQueryRole.Battery) == 1 && steps.Count(step => step.Role == HidQueryRole.Charging) <= 1,
                "Sequence needs one battery and at most one charging step.");
            Require(!sequence.RequireCharging || steps.Any(step => step.Role == HidQueryRole.Charging), "Required charging step is missing.");
            foreach (var step in steps)
            {
                Require(exchangeIds.Contains(step.Exchange), "Unknown sequence exchange.");
                Require(step.Role is HidQueryRole.Link or HidQueryRole.Battery or HidQueryRole.Charging, "Invalid query role.");
                foreach (var action in new HidQueryAction?[] { step.OnMissing, step.OnSendFailure, step.OnReadFailure, step.OnDisconnected })
                    Require(action is null or HidQueryAction.Continue or HidQueryAction.NoReading or HidQueryAction.Omit or
                        HidQueryAction.Offline or HidQueryAction.Retry, "Invalid query action.");
            }
        }
    }
}
