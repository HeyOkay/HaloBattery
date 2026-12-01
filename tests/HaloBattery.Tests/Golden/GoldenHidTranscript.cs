using System.Text.Json;

namespace HaloBattery.Tests.Golden;

/// <summary>Names are chosen by the scenario author from the original Python fake signature.</summary>
public sealed record GoldenHidBindings(string PathParameter, string PayloadParameter, string LengthParameter, string TimeoutParameter, string ReportIdParameter, string NonBlockingParameter, string DeviceId = "device");
public static class GoldenHidTranscript
{
    public static IReadOnlyList<HidReplayStep> Normalize(JsonElement transcript, GoldenHidBindings bindings) => transcript.EnumerateArray().Select(step => NormalizeStep(step, bindings)).ToArray();
    private static HidReplayStep NormalizeStep(JsonElement recorded, GoldenHidBindings bindings)
    {
        var arguments = recorded.GetProperty("arguments");
        if (!arguments.TryGetProperty("values", out var values) || arguments.GetProperty("unsupported").GetArrayLength() != 0)
        {
            throw new NotSupportedException("This transcript needs an explicit positional/unsupported-argument adapter.");
        }

        var operation = recorded.GetProperty("operation").GetString();
        var failure = recorded.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
        JsonElement Result() => recorded.GetProperty("result");
        int Integer(string name) => values.GetProperty(name).GetInt32();
        byte[] Bytes(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Array && value.GetArrayLength() == 0)
            {
                return[];
            }

            return GoldenValues.DecodeBytes(value).Bytes;
        }

        var step = operation switch
        {
            "open_path" => new HidReplayStep(HidReplayOperation.OpenPath)
            {
                Request = Bytes(values.GetProperty(bindings.PathParameter))
            },
            "write" or "send_feature_report" => new HidReplayStep(operation == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport)
        {
            Request = Bytes(values.GetProperty(bindings.PayloadParameter)),
            Result = failure is not null ? null : Result().ValueKind == JsonValueKind.Number ? Result().GetInt32() : throw new NotSupportedException("A Python fake returning None from write needs an explicit native-result adapter; success is not inferred.")

        },
            "read" or "read_timeout" => new HidReplayStep(HidReplayOperation.Read)
        {
            Length = Integer(bindings.LengthParameter),
            TimeoutMilliseconds = Integer(bindings.TimeoutParameter),
            Response = failure is null ? Bytes(Result()) : null

        },
            "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport)
        {
            Length = Integer(bindings.LengthParameter),
            ReportId = checked((byte)Integer(bindings.ReportIdParameter)),
            Response = failure is null ? Bytes(Result()) : null

        },
            "set_nonblocking" => new HidReplayStep(HidReplayOperation.SetNonBlocking)
            {
                NonBlocking = values.GetProperty(bindings.NonBlockingParameter).GetBoolean()
            },
            "close" => new HidReplayStep(HidReplayOperation.Close),
            _ => throw new NotSupportedException("Not an IHidDevice transcript operation: " + operation)};
        return step with
        {
            DeviceId = bindings.DeviceId,
            Failure = failure
        };
    }
}
