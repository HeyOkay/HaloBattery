using HaloBattery.Settings;

namespace HaloBattery.Tests;

public sealed class MenuPresentationStateTests
{
    [Fact]
    public void ReplacingWhileLoadingInvalidatesEveryPreviousContinuation()
    {
        var state = new MenuPresentationState();
        long loading = state.Begin();
        long material = state.Begin();
        long entering = state.Begin();
        Assert.False(state.IsCurrent(loading));
        Assert.False(state.IsCurrent(material));
        Assert.True(state.IsCurrent(entering));
    }

    [Fact]
    public void HideThenReopenCannotReviveACompletedOldOpening()
    {
        var state = new MenuPresentationState();
        long old = state.Begin();
        state.Hide();
        Assert.False(state.IsVisible);
        Assert.False(state.IsCurrent(old));
        long current = state.Begin();
        Assert.True(state.IsVisible);
        Assert.True(state.IsCurrent(current));
        Assert.False(state.IsCurrent(old));
    }

    [Fact]
    public void NativeRetirementPermanentlyRejectsPresentationReuse()
    {
        var state = new MenuPresentationState();
        long old = state.Begin();
        state.Retire();
        state.Hide();
        Assert.False(state.IsCurrent(old));
        Assert.False(state.IsVisible);
        Assert.Throws<InvalidOperationException>(() => state.Begin());
    }
}
