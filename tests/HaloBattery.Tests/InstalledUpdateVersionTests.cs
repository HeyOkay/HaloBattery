using HaloBattery.Core.Updates;

namespace HaloBattery.Tests;

public sealed class InstalledUpdateVersionTests
{
    private static UpdateRuntimeContext Context=>new("2.0.0","stable","D:/HaloBattery-metadata-test/app","D:/HaloBattery-metadata-test/app/HaloBattery.exe","D:/HaloBattery-metadata-test/profile","D:/HaloBattery-metadata-test/stage");
    [Fact]
    public void MatchedExistingInstallChangesOnlyVersionAndClosesThePinnedRegistration()
    {
        var registry=new FakeInstalledVersionRegistry(Context.ApplicationDirectory);
        Assert.True(InstalledUpdateVersion.TrySync(Context,registry,Context.ExecutablePath));
        Assert.Equal("2.0.0",registry.Entry.Version);Assert.Equal(1,registry.Entry.Writes);Assert.Equal(1,registry.Entry.Disposals);
        Assert.Equal(Context.ApplicationDirectory,registry.Entry.Location);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("other-install")]
    [InlineData("already-current")]
    [InlineData("read-only")]
    [InlineData("changed-location")]
    [InlineData("write-denied")]
    public void UnownedMissingOrReadOnlyRegistrationIsNeverCreatedOrRetargeted(string scenario)
    {
        var registry=new FakeInstalledVersionRegistry(Context.ApplicationDirectory);
        switch(scenario)
        {
            case "missing":registry.Missing=true;break;
            case "other-install":registry.Entry.Location="D:/some-other-installed-copy";break;
            case "already-current":registry.Entry.Version="2.0.0";break;
            case "read-only":registry.OpenDenied=true;break;
            case "changed-location":registry.Entry.ChangeLocation=true;break;
            case "write-denied":registry.Entry.WriteDenied=true;break;
        }
        Assert.False(InstalledUpdateVersion.TrySync(Context,registry,Context.ExecutablePath));
        Assert.Equal(0,registry.Entry.Writes);
        Assert.Equal(scenario=="already-current"?"2.0.0":"1.18.0",registry.Entry.Version);
    }
    [Theory]
    [InlineData("read-only-launch")]
    [InlineData("different-process")]
    [InlineData("wrong-exe-name")]
    [InlineData("invalid-version")]
    public void NonApplicationContextsDoNotEvenOpenTheRealOrInjectedRegistry(string scenario)
    {
        var context=Context;string process=context.ExecutablePath;
        switch(scenario)
        {
            case "read-only-launch":context=context with{AllowInstall=false};break;
            case "different-process":process="D:/portable/HaloBattery.exe";break;
            case "wrong-exe-name":context=context with{ExecutablePath="D:/HaloBattery-metadata-test/app/testhost.exe"};process=context.ExecutablePath;break;
            case "invalid-version":context=context with{CurrentVersion="2.0.0-preview"};break;
        }
        var registry=new FakeInstalledVersionRegistry(context.ApplicationDirectory);
        Assert.False(InstalledUpdateVersion.TrySync(context,registry,process));
        Assert.Equal(0,registry.Opens);Assert.Equal(0,registry.Entry.Writes);
    }
}

internal sealed class FakeInstalledVersionRegistry(string location) : IInstalledVersionRegistry
{
    public readonly EntryState Entry=new(location);
    public bool Missing,OpenDenied;public int Opens;
    public IInstalledVersionRegistration? OpenExisting()
    {Opens++;if(OpenDenied)throw new UnauthorizedAccessException("fixture registration is read only");return Missing?null:Entry;}
    public sealed class EntryState(string location) : IInstalledVersionRegistration
    {
        public string Location=location,Version="1.18.0";public bool ChangeLocation,WriteDenied;public int Writes,Disposals,Reads;
        public string? InstallLocation=>ChangeLocation&&++Reads>1?"D:/registration-replaced":Location;
        public string? DisplayVersion=>Version;
        public void SetDisplayVersion(string version){if(WriteDenied)throw new UnauthorizedAccessException("fixture write denied");Writes++;Version=version;}
        public void Dispose()=>Disposals++;
    }
}
