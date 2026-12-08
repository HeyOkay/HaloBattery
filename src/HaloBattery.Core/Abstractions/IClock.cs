namespace HaloBattery.Core.Abstractions;

public interface IClock
{
    double UnixSeconds { get; }
    ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) =>
        new(Task.Delay(delay, cancellationToken));
}

public sealed class SystemClock : IClock
{
    public double UnixSeconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;
}
