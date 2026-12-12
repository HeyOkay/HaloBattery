namespace HaloBattery.Core.Abstractions;

/// <summary>Optional health details for the latest poll, independent of retained readings.</summary>
public interface IProviderHealth
{
    IReadOnlyList<string> ReadErrors { get; }
}
