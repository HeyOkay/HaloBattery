namespace HaloBattery.Core.Providers.Generic;

/// <summary>Reviewed numeric segments only; no expression parser or vendor callback.</summary>
public static class HidValueCurves
{
    public static int Evaluate(HidValueCurve curve, int input)
    {
        ArgumentNullException.ThrowIfNull(curve);
        foreach (var segment in curve.Segments)
        {
            if (segment.Through is int through && input > through) continue;
            return segment.Kind switch
            {
                HidCurveKind.Constant => segment.Value,
                HidCurveKind.Linear => checked((int)Math.Round(segment.Scale * input + segment.Offset, MidpointRounding.ToEven)),
                HidCurveKind.Table when (long)input - segment.Start >= 0 && (long)input - segment.Start < segment.Values.Length => segment.Values[input - segment.Start],
                _ => throw new InvalidDataException("Invalid or uncovered numeric curve segment.")
            };
        }
        throw new InvalidDataException("The numeric curve does not cover its input.");
    }
}
