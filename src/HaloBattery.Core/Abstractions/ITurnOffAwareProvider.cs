namespace HaloBattery.Core.Abstractions;

/// <summary>An ordinarily polled provider that keeps something open or remembered between polls (the Lofree
/// Hyzen's Raw Input activity listener). Background providers use <see cref="IBackgroundDeviceProvider.ForgetReadings"/>
/// instead; their lease already ends when the type is turned off.</summary>
public interface ITurnOffAwareProvider : IDeviceProvider
{
    // The type was turned off. Ordinary polls stop and a poll in flight is cancelled separately; this closes
    // what the provider keeps open between polls and drops what it remembered, so turning the type on again
    // starts from nothing. Called outside the coordinator's lock. Must not perform I/O or wait for a poll.
    void TurnedOff();
}
