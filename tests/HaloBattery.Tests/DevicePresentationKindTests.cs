using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Shell;

namespace HaloBattery.Tests;

public sealed class DevicePresentationKindTests
{
    private static DeviceStatus BlackShark() => new("razer:0555:O001000007", "Razer BlackShark V2 Pro (2023)",
        22, Source: "razer", Kind: "");

    [Fact]
    public void BlackShark0555UsesHeadsetWithoutChangingProviderStatus()
    {
        var status = BlackShark();
        var preferences = new TrayPreferences(new JsonObject());
        Assert.Equal("headset", DevicePresentationKind.Automatic(status));
        Assert.Equal("headset", preferences.Kind(status));
        Assert.Equal("headset", preferences.RenderOptions(status, 20, false, 0).Kind);
        Assert.Equal("", status.Kind);
        Assert.Equal("razer", status.Source);
    }

    [Fact]
    public void RenameDoesNotChangeInferenceFromOriginalDeviceName()
    {
        var status = BlackShark();
        var preferences = new TrayPreferences(new JsonObject
        {
            ["names"] = new JsonObject { [status.Key] = "Work mouse" }
        });
        Assert.Equal("Work mouse", preferences.Name(status));
        Assert.Equal("headset", preferences.Kind(status));
        Assert.Equal("headset", DevicePresentationKind.Automatic(status));
        Assert.Equal("Razer BlackShark V2 Pro (2023)", status.Name);
    }

    [Fact]
    public void CustomPictogramWinsWhileSemanticHeaderKindStaysAutomatic()
    {
        var status = BlackShark();
        var preferences = new TrayPreferences(new JsonObject
        {
            ["icons"] = new JsonObject { [status.Key] = "mouse" }
        });
        Assert.Equal("mouse", preferences.Kind(status));
        Assert.Equal("mouse", preferences.RenderOptions(status, 20, false, 0).Kind);
        Assert.Equal("headset", DevicePresentationKind.Automatic(status));
        Assert.Equal("", status.Kind);
    }

    [Theory]
    [InlineData("headset")]
    [InlineData("mouse")]
    [InlineData("gamepad")]
    [InlineData("keyboard")]
    [InlineData("microphone")]
    [InlineData("speaker")]
    [InlineData("webcam")]
    [InlineData("health")]
    [InlineData("smart_home")]
    [InlineData("watch")]
    [InlineData("display")]
    [InlineData("tracker")]
    [InlineData("phone")]
    public void ExplicitRecognizedKindWinsOverNameAndSource(string kind)
    {
        var status = new DeviceStatus("test", "Microphone BlackShark DualSense", Kind: kind, Source: "xinput");
        Assert.Equal(kind, DevicePresentationKind.Automatic(status));
    }

    [Theory]
    [InlineData("BLACKSHARK")]
    [InlineData("KRAKEN")]
    [InlineData("BARRACUDA")]
    [InlineData("NARI")]
    [InlineData("THRESHER")]
    [InlineData("HEADSET")]
    [InlineData("HEADPHONE")]
    [InlineData("EARBUD")]
    [InlineData("BUDS")]
    [InlineData("HAMMERHEAD")]
    [InlineData("AIRPODS")]
    public void HeadsetWordsMatchPythonCaseInsensitiveSubstrings(string word) =>
        Assert.Equal("headset", DevicePresentationKind.Automatic(new("test", "Prefix " + word + " suffix", Source: "bluetooth")));

    [Theory]
    [InlineData("Microphone BlackShark")]
    [InlineData("DJI Mic Mini 2 TX1 headset")]
    [InlineData("Mic AirPods")]
    public void MicrophoneWordsTakePriorityOverHeadsetWords(string name) =>
        Assert.Equal("microphone", DevicePresentationKind.Automatic(new("test", name, Source: "playstation")));

    [Theory]
    [InlineData("Microscope", "", "mouse")]
    [InlineData("Cosmic", "", "mouse")]
    [InlineData("DualSense Wireless Controller", "playstation", "dualsense")]
    [InlineData("Wireless Controller", "playstation", "dualshock")]
    [InlineData("Unrelated", "xinput", "gamepad")]
    [InlineData("Unrelated", "bluetooth", "bluetooth")]
    [InlineData("Unrelated", "", "mouse")]
    [InlineData("Speaker Webcam Health Smart home Watch Display TV Tag Tracker", "xinput", "gamepad")]
    public void SourceFallbackAndMicrophoneBoundariesMatchPython(string name, string source, string expected) =>
        Assert.Equal(expected, DevicePresentationKind.Automatic(new("test", name, Source: source)));

    [Theory]
    [InlineData("unknown")]
    [InlineData("bluetooth")]
    [InlineData("H")]
    [InlineData("HEADSET")]
    public void UnrecognizedProviderKindsUseNameInference(string kind) =>
        Assert.Equal("headset", DevicePresentationKind.Automatic(BlackShark() with { Kind = kind }));
}
