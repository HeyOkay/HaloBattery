// Console-only surface for compiling the real bridge without WinUI or an HWND.
// Lifecycle tests opt into explicit stub callbacks; no HWND is instantiated.
namespace Microsoft.UI.Xaml { }
namespace HaloBattery.Settings
{
    public sealed class MainWindow
    {
        public bool IsClosingSettings { get; set; }
        public event EventHandler? Closed;
        internal Action<long?>? OnShow { get; set; }
        internal Action<UiState>? OnApply { get; set; }
        internal void CompleteClose()=>Closed?.Invoke(this,EventArgs.Empty);
        public Dispatcher DispatcherQueue { get; } = new();
        public void ShowError(string message) => throw new InvalidOperationException("Unexpected UI: " + message);
        public void ApplyState(UiState state)
        { if(OnApply is {} apply)apply(state);else throw new InvalidOperationException("Unexpected UI"); }
        public void ShowSettingsWindow(string? page, string? key, long? id)
        { if(OnShow is {} show)show(id);else throw new InvalidOperationException("Unexpected UI"); }
        public void NavigateFromBackend(string page, string? key) => throw new InvalidOperationException("Unexpected UI");
        public void ApplyPreview(string? key, string png, System.Text.Json.JsonElement? transition = null) => throw new InvalidOperationException("Unexpected UI");
        public void ApplyIconCatalogResponse(System.Text.Json.JsonElement message) => throw new InvalidOperationException("Unexpected UI");
        public Task ShutdownSettingsWindowAsync() => throw new InvalidOperationException("Unexpected UI");
    }
    public sealed class Dispatcher
    {
        public bool TryEnqueue(Action action) => throw new InvalidOperationException("Unexpected UI dispatcher");
    }
}
