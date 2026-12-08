using HaloBattery.Settings;
namespace HaloBattery.Tests;

public sealed class LicenseDialogMotionPolicyTests
{
    [Theory]
    [InlineData(1, 1, 1.05, 1.05)]
    [InlineData(1.05, 1, 1.05, 1)]
    [InlineData(1, 1, 0, 0)]
    [InlineData(0, 1, 0, 1)]
    public void InverseUsesTheNativeClosingEndpoints(double value, double first, double last, double expected)
        => Assert.Equal(expected, LicenseDialogMotionPolicy.ReverseValue(value, first, last), 10);

    [Fact]
    public void ReversingTwicePreservesEveryNativeValue()
    {
        foreach (double value in new[] { 1, 1.01, 1.025, 1.04, 1.05 })
            Assert.Equal(value, LicenseDialogMotionPolicy.ReverseValue(LicenseDialogMotionPolicy.ReverseValue(value, 1, 1.05), 1, 1.05), 10);
        Assert.Throws<ArgumentOutOfRangeException>(() => LicenseDialogMotionPolicy.ReverseValue(double.NaN, 0, 1));
    }
}
