using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class WLmouseRegistryTests
{
    [Fact]
    public void AdmissionIsLazyAndFollowsRazerBeforeBluetoothInPythonOrder()
    {
        var native = Substitute.For<IHidTransport>();
        var providers = ProviderRegistry.Create(hid: native);
        var names = providers.Select(provider => provider.Name).ToArray();
        Assert.IsType<WLmouseProvider>(Assert.Single(providers, provider => provider.Name == "wlmouse"));
        Assert.Equal(Array.IndexOf(names, "razer") + 1, Array.IndexOf(names, "wlmouse"));
        Assert.Equal(new[] { "wraith", "mchose", "mchose_k99", "mchose_v9" }, names.Skip(Array.IndexOf(names, "wlmouse") + 1).Take(4));
        // Python #582/#583 import mchose_v9pro2, vgn, maono and roccat between mchose_v9 and bluetooth.
        Assert.Equal(new[] { "mchose_v9pro2", "vgn", "maono", "roccat" }, names.Skip(Array.IndexOf(names, "mchose_v9") + 1).Take(4));
        // #856 admits the Kone XP Air reader (also "roccat") right after RoccatProvider.
        Assert.Equal(Array.IndexOf(names, "wlmouse") + 10, Array.IndexOf(names, "bluetooth"));
        Assert.Contains("corsair", names);
        Assert.Contains("mchose", names);
        Assert.Contains("asus", names);
        Assert.Contains("steelseries", names);
        Assert.Contains("steelseries_elite", names);
        Assert.Empty(native.ReceivedCalls());
    }

    [Fact]
    public void PersistedDisableNameExcludesOnlyWLmouse()
    {
        var providers = ProviderRegistry.Create(new() { DisabledProviders = new HashSet<string> { "wlmouse" } },
            Substitute.For<IHidTransport>());
        Assert.Equal(ProviderRegistry.AdmittedNames.Where(name => name != "wlmouse"), providers.Select(provider => provider.Name));
    }

    [Fact]
    public async Task AuthoritativeCfgMgrAbsenceSkipsEveryHidApiOperation()
    {
        var native = Substitute.For<IHidTransport>();
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_1532&pid_0555#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        IDeviceProvider provider = Assert.Single(ProviderRegistry.Create(hid: cache), provider => provider.Name == "wlmouse");
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(native.ReceivedCalls());
        Assert.Equal(1, cache.AbsentSkips);
        Assert.Equal(0, cache.NativeEnumerations);
    }
}
