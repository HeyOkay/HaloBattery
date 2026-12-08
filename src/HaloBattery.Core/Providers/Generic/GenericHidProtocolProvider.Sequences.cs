using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Generic;

public sealed partial class GenericHidProtocolProvider
{
    private enum ExchangeFailure { None, Missing, Send, Read }
    private readonly record struct ExchangeResult(ParsedHidStatus? Reading, ExchangeFailure Failure);
    private readonly record struct CandidateResult(ParsedHidStatus? Reading, bool Omit = false);
    private static ExchangeResult Completed(ParsedHidStatus? value) => new(value, value is null ? ExchangeFailure.Missing : ExchangeFailure.None);

    private async Task<CandidateResult> ExecuteSequence(IHidDevice device, HidQuerySequence sequence,
        HidDeviceBinding binding, CancellationToken token)
    {
        bool hasChargingStep = sequence.Steps.Any(step => step.Role == HidQueryRole.Charging);
        for (int attempt = 0; attempt < sequence.Attempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            if (attempt > 0 && sequence.RetryDelayMs != 0) await Delay(sequence.RetryDelayMs, token).ConfigureAwait(false);
            ParsedHidStatus? battery = null, chargingReply = null;
            bool retry = false;
            foreach (var step in sequence.Steps)
            {
                var result = await ExecuteDetailed(device, Exchange(step.Exchange), binding, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                HidQueryAction? action = result.Reading is null ? result.Failure switch
                {
                    ExchangeFailure.Send => step.OnSendFailure ?? step.OnMissing,
                    ExchangeFailure.Read => step.OnReadFailure ?? step.OnMissing,
                    _ => step.OnMissing
                } : step.Role == HidQueryRole.Link && !result.Reading.Online ? step.OnDisconnected : null;
                if (action.HasValue)
                {
                    switch (action.Value)
                    {
                        case HidQueryAction.Omit: return new(null, Omit: true);
                        case HidQueryAction.NoReading: return new(null);
                        case HidQueryAction.Offline: return new(new(null, false, false));
                        case HidQueryAction.Retry: retry = true; break;
                        case HidQueryAction.Continue: continue;
                    }
                    if (retry) break;
                }
                switch (step.Role)
                {
                    case HidQueryRole.Battery: battery = result.Reading; break;
                    case HidQueryRole.Charging: chargingReply = result.Reading; break;
                }
            }
            if (retry) continue;
            bool charging = hasChargingStep ? chargingReply?.Charging ?? false : battery?.Charging ?? false;
            bool known = hasChargingStep ? chargingReply?.ChargingKnown ?? sequence.ChargingKnownOnMissing : battery?.ChargingKnown ?? true;
            if (sequence.Output == HidSequenceOutput.LevelOrCharging)
            {
                bool online = battery?.Level is not null || charging;
                return new(new(battery?.Level, online && charging, online, known));
            }
            if (battery?.Level is not null && (!sequence.RequireCharging || chargingReply is not null))
                return new(battery with { Charging = charging, ChargingKnown = known });
        }
        return new(null);
    }
}
