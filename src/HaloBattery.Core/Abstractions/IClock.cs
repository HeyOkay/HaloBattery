namespace HaloBattery.Core.Abstractions;

public interface IClock
{
    double UnixSeconds { get; }
}

public sealed class SystemClock : IClock
{
    public double UnixSeconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
}
