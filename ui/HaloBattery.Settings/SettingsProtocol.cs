using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using HaloBattery.Core.Iconify;
using Microsoft.UI.Xaml;

namespace HaloBattery.Settings;

public sealed class UiState
{
    public string Type { get; set; } = "state";
    public int Protocol { get; set; } = 1;
    public long Revision { get; set; }
    public string SessionId { get; set; } = "";
    public string Version { get; set; } = "";
    public string Language { get; set; } = "en";
    public string DataDir { get; set; } = "";
    public string StatusPath { get; set; } = "";
    public string? SelectedDeviceKey { get; set; }
    public string Page { get; set; } = "general";
    public Dictionary<string,string> Labels { get; set; } = new();
    public Dictionary<string,JsonElement> Settings { get; set; } = new();
    public bool Autostart { get; set; }
    public bool IconLightTaskbar { get; set; }
    // The ring colour the tray resolved for the Settings previews; an accent change alters only this (#590 review).
    public HaloBattery.Core.Rendering.RingColor Ring { get; set; }
    public List<DeviceState> Devices { get; set; } = new();
    public List<ProviderState> Providers { get; set; } = new();
    public UiOptions Options { get; set; } = new();
    public UpdateState Update { get; set; } = new();
    // Keep the persisted "icons" page ID and deep links stable.
    internal static string PageLabel(string id) => id == "icons" ? "settings.appearance" : "settings." + id;
    public IReadOnlyList<UiPage> Pages => PageIds.Select(id => new UiPage(id,
        Labels.GetValueOrDefault(PageLabel(id), id))).ToArray();
    public static readonly string[] PageIds = { "general", "devices", "icons", "notifications", "advanced", "about" };
    public static UiState Empty => new();
}

public sealed record UiPage(string Id,string Title);
public sealed class DeviceState
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Kind { get; set; } = "bluetooth";
    public string Pictogram { get; set; } = "";
    public string CustomIconId { get; set; } = "";
    public string CustomIconName { get; set; } = "";
    public bool CustomIconUnavailable { get; set; }
    public bool Controller { get; set; }
    public string Brand { get; set; } = "default";
    public bool BrandColor { get; set; }
    public int? LowOverride { get; set; }
    public bool Hidden { get; set; }
    public bool LowOnly { get; set; }
    public int? Level { get; set; }
    public bool? Charging { get; set; }
    public bool Online { get; set; }
    public bool Paused { get; set; }
}
public sealed class ProviderState
{
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";
    public bool Enabled { get; set; }
}
public sealed class UiOption
{
    public JsonElement Value { get; set; }
    public string Label { get; set; } = "";
    public static UiOption Create(object? value,string label) => new() { Value=SettingsJson.Element(value), Label=label };
}
public sealed class UiOptions
{
    public List<UiOption> Languages { get; set; } = new();
    public List<UiOption> Intervals { get; set; } = new();
    public List<UiOption> Thresholds { get; set; } = new();
    public List<UiOption> Pictograms { get; set; } = new();
    public List<UiOption> Brands { get; set; } = new();
    public List<UiOption> IconThemes { get; set; } = new();
    public List<UiOption> RingColors { get; set; } = new();
}
public sealed class UpdateState
{
    public string Version { get; set; } = "";
    public int? Progress { get; set; }
    public bool InstallOk { get; set; }
    public string Status { get; set; } = "";
    public string Message { get; set; } = "";
}

/// <summary>Asynchronous private child-process protocol; never block the XAML thread.</summary>
public sealed partial class SettingsBridge : IDisposable
{
#if HALO_BATTERY_VERIFICATION
    // The existing nonshipping QA reports contain anonymous diagnostic shapes.
    // Keep their JIT-only serializer until that separate harness is migrated.
    public static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive=true,
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, MaxDepth=32 };
#else
    public static readonly JsonSerializerOptions Json = SettingsJson.Options;
#endif
#if HALO_BATTERY_VERIFICATION
    internal Func<string?,bool,HaloBattery.Core.Rendering.SettingsPreviewFrame>? PreviewVerificationProvider { get; set; }
#endif
    // Select the managed route before touching a WinUI queue property on a worker.
    // Rejection is terminal: a stopped unified owner must never fall back to USER32.
    private static bool TryEnqueueOnUi(MainWindow owner, Action callback)
    {
        if (UnifiedProgram.UiDispatcher is { } routed) return routed.TryEnqueue(callback);
        return owner.DispatcherQueue.TryEnqueue(() => callback()); // Fixture/legacy mode only.
    }
    private readonly Func<CatalogRequest,CancellationToken,Task<JsonObject>>? directCatalog;
    private readonly IDisposable? catalogLifetime;
    private readonly Action<bool>? directVisibility;
    private readonly Func<Task>? directFlush;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long,(string? Key,string Action,CancellationTokenSource Cancel)> catalogOperations = new();
    private readonly Func<UiState>? directState;
    private readonly Action<string,JsonObject>? directCommand;
    private readonly Func<string?,bool,HaloBattery.Core.Rendering.SettingsPreviewFrame>? directPreview;
    public SettingsBridge() { }
    internal SettingsBridge(Func<UiState> state,Action<string,JsonObject> command,Func<string?,bool,HaloBattery.Core.Rendering.SettingsPreviewFrame>? preview=null, Func<CatalogRequest,CancellationToken,Task<JsonObject>>? catalog=null, IDisposable? catalogOwner=null, Action<bool>? visibility=null,Func<Task>? flush=null) { directFlush=flush;directVisibility=visibility;directState=state;directCommand=command;directPreview=preview;directCatalog=catalog;catalogLifetime=catalogOwner; }
    private readonly bool recordRefreshMetrics=FeatureVerificationGuard.Allowed;
    private long refreshRequests,hiddenRefreshSuppressed,stateMaterialized,stateApplied,forcedRefreshes;
    internal void RefreshDirectState()=>RefreshDirectState(false);
    internal void RefreshDirectStateForShow()=>RefreshDirectState(true);
    private void RefreshDirectState(bool forShow)
    {
        if(disposed || directState is null || window is null || window.IsClosingSettings)return;
        if(recordRefreshMetrics)refreshRequests++;
        // Do not build labels/options/config JSON or touch retained XAML while hidden.
        // Reopening explicitly catches up before navigation and window activation.
        if(!forShow && window.IsSettingsWindowHidden)
        {
            if(recordRefreshMetrics)hiddenRefreshSuppressed++;
            return;
        }
        try
        {
            var state=directState();if(recordRefreshMetrics)stateMaterialized++;
            window.ApplyState(state);
            if(recordRefreshMetrics){stateApplied++;if(forShow)forcedRefreshes++;}
        }
        catch(Exception error) { ReportDirectError("settings state refresh failed",error); }
    }
    internal JsonObject DirectStateRefreshMetrics()
    {
        if(!recordRefreshMetrics)throw new InvalidOperationException("Refresh metrics require isolated verification.");
        return new(){["Requests"]=refreshRequests,["HiddenSuppressed"]=hiddenRefreshSuppressed,
            ["Materialized"]=stateMaterialized,["Applied"]=stateApplied,["ForcedForShow"]=forcedRefreshes};
    }
    private readonly Channel<object> outgoing = Channel.CreateBounded<object>(new BoundedChannelOptions(128) {
        SingleReader=true, SingleWriter=false, FullMode=BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource cancel = new();
    private MainWindow? window;
    private StreamReader? input;
    private StreamWriter? output;
    private long nextId;
    private long lastRevision=-1;
    private long pendingPreview;
    private string session="";
    private bool disposed;
    private bool fixture;
    internal bool FixtureMode=>fixture;
    public List<string> FixtureCommands { get; } = new();

    private string? fixturePath;
    private bool initialized;
    private sealed record FlushBarrier(TaskCompletionSource<bool> Completion);

    // The splash can be shown while the real model arrives over this handshake.
    public async Task<UiState> InitializeAsync()
    {
        if(initialized) throw new InvalidOperationException("Settings bridge already initialized.");
        if(directState is not null) { initialized=true;return directState(); }
        var args=Environment.GetCommandLineArgs();
        var at=Array.IndexOf(args,"--fixture-state");
        if(at>=0 && at+1<args.Length)
        {
            fixture=true;
            fixturePath=Path.GetFullPath(args[at+1]);
            var state=await Task.Run(()=>
            {
                if(new FileInfo(fixturePath).Length>1024*1024) throw new InvalidDataException("Fixture exceeds protocol limit");
                return JsonSerializer.Deserialize(File.ReadAllText(fixturePath,Encoding.UTF8),SettingsJson.Context.UiState)
                    ?? throw new InvalidDataException("Invalid fixture state");
            });
            initialized=true;
            return state;
        }
        input=new StreamReader(Console.OpenStandardInput(),new UTF8Encoding(false,true));
        output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)) { AutoFlush=false };
        _=Task.Run(WriteLoop);
        Enqueue(SettingsJson.Object(("type", "hello"), ("protocol", 1), ("uiVersion", "1")));
        using var startup=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        startup.CancelAfter(TimeSpan.FromSeconds(12));
        while(true)
        {
            var line=await input.ReadLineAsync(startup.Token);
            if(line is null) throw new EndOfStreamException("Settings backend closed before initial state.");
            if(Encoding.UTF8.GetByteCount(line)>4*1024*1024) throw new InvalidDataException("Oversized settings message");
            using var document=JsonDocument.Parse(line,new JsonDocumentOptions {MaxDepth=32});
            var message=document.RootElement;
            switch(message.GetProperty("type").GetString())
            {
                case "welcome":
                    if(message.GetProperty("protocol").GetInt32()!=1) throw new InvalidDataException("Incompatible settings protocol");
                    session=message.GetProperty("sessionId").GetString()??"";
                    break;
                case "state":
                    var state=message.Deserialize(SettingsJson.Context.UiState)??throw new InvalidDataException("Missing initial state");
                    if(state.Protocol!=1 || session.Length==0 || state.SessionId!=session) throw new InvalidDataException("Settings session mismatch");
                    lastRevision=state.Revision;
                    initialized=true;
                    return state;
                case "shutdown": throw new EndOfStreamException("Settings backend shut down during initialization.");
                default: throw new InvalidDataException("Unexpected initial settings message");
            }
        }
    }

    public void Attach(MainWindow owner)
    {
        if(!initialized || window is not null) throw new InvalidOperationException("Invalid settings bridge attachment.");
        window=owner;
        void OwnerClosed(object sender,Microsoft.UI.Xaml.WindowEventArgs args) {owner.Closed-=OwnerClosed;Dispose();}
        owner.Closed+=OwnerClosed;
        if(fixture)
        {
#if HALO_BATTERY_VERIFICATION
            owner.StartFixtureVerification(fixturePath!);
#endif
            return;
        }
        if(directState is null)_=Task.Run(ReadLoop);
    }

    internal void SendVisibility(bool visible,long? requestId=null)
    {
        if(directState is not null){directVisibility?.Invoke(visible);return;}
        if(!fixture && directState is null)
        {
            if(requestId is {} id)Enqueue(SettingsJson.Object(("type", "visibility"), ("visible", visible), ("requestId", id)));
            else Enqueue(SettingsJson.Object(("type", "visibility"), ("visible", visible)));
        }
    }

    internal void SendClosing()
    {
        if(!fixture && directState is null)Enqueue(SettingsJson.Object(("type", "closing")));
    }

    internal async Task FlushAsync()
    {
        if(directFlush is not null){await directFlush();return;}
        if(fixture || disposed || directState is not null)return;
        var drained=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            // A barrier in the same queue proves every earlier edit reached the
            // pipe before Dispose cancels the writer on native Window.Closed.
            await outgoing.Writer.WriteAsync(new FlushBarrier(drained),deadline.Token);
            await drained.Task.WaitAsync(deadline.Token);
        }
        catch(Exception error) when(error is OperationCanceledException or ChannelClosedException)
        { System.Diagnostics.Debug.WriteLine(error); }
    }

    private void ReportDirectError(string stage,Exception error)
    {
        UiEventLog.Write(stage,error);
        try { if(window is {IsClosingSettings:false})window.ShowError(error.Message); }
        catch(Exception displayError) { UiEventLog.Write("settings error presentation failed",displayError); }
    }

    public long SendCommand(string name,JsonObject args)
    {
        if(disposed)return 0;
        var id=Interlocked.Increment(ref nextId);
        var message=SettingsJson.Object(("type", "command"), ("protocol", 1), ("id", id), ("name", name), ("args", args));
        if(directCommand is not null)
        {
            try
            {
                directCommand(name,args);
                // A remote mutation completes asynchronously. Applying its old
                // cached state here would undo the user's control value for a
                // frame. Its saved/acknowledged snapshot refreshes the window.
                // UI-local selection/navigation still updates immediately.
                if(directFlush is null || name is not ("setGlobal" or "setDevice" or "setProvider" or "setIconContent" or "refresh" or "checkUpdate" or "startUpdate"))
                    RefreshDirectState();
            }
            catch(Exception error) { ReportDirectError("settings command " + name + " failed",error); }
            return id;
        }
        if(fixture)
        {
            FixtureCommands.Add(message.ToJsonString(Json));
            return id;
        }
        if(!Enqueue(message))
            window?.ShowError("The settings connection is busy. Please try again.");
        return id;
    }

    private readonly HashSet<Task> durableCatalogWork = new();
    private bool acceptingCatalog=true;
    private Task? catalogDrain;
    internal Task CompleteCatalogWritesAsync()
    {
        if(disposed)return Task.CompletedTask;
        acceptingCatalog=false;
        foreach(var operation in catalogOperations.Values.Where(value=>value.Action is not ("apply" or "restore")))operation.Cancel.Cancel();
        return catalogDrain??=DrainCatalogWritesAsync(durableCatalogWork.ToArray());
    }
    private static async Task DrainCatalogWritesAsync(Task[] acceptedWrites)
    {
        try {await Task.WhenAll(acceptedWrites);}
        catch(Exception error){UiEventLog.Write("catalog shutdown drain failed",error);}
    }
    internal void ResumeCatalogRequests()
    {
        if(disposed)return;
        acceptingCatalog=true;catalogDrain=null;
    }
    public long RequestCatalog(string action, string? deviceKey, string query = "", int start = 0, int size = 40, string? iconId = null)
    {
        if (disposed || !acceptingCatalog) return 0;
        var id = Interlocked.Increment(ref nextId);
        var message = SettingsJson.Object(("type", "catalog"), ("protocol", 1), ("id", id), ("action", action), ("deviceKey", deviceKey), ("query", query), ("start", start), ("size", size), ("iconId", iconId));
        if (directCatalog is not null)
        {
            if (action == "cancel")
            {
                foreach (var operation in catalogOperations.Values.Where(value => value.Key == deviceKey && value.Action is not ("apply" or "restore"))) operation.Cancel.Cancel();
                return id;
            }
            bool durable=action is "apply" or "restore";
            var operationCancel = durable?new CancellationTokenSource():CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            catalogOperations[id] = (deviceKey, action, operationCancel);
            var owner = window;
            try
            {
                // Invoke on UI only to capture immutable device/config context.
                // Never deliver here: the view registers this ID after RequestCatalog returns.
                var pending = directCatalog(new(id,action,deviceKey,query,start,size,iconId),operationCancel.Token);
                var delivery=DeliverCatalogAsync(message,owner,pending,operationCancel);
                if(durable){durableCatalogWork.RemoveWhere(task=>task.IsCompleted);durableCatalogWork.Add(delivery);}
            }
            catch (Exception error) { _ = DeliverCatalogAsync(message,owner,Task.FromException<JsonObject>(error),operationCancel); }
            return id;
        }
        if (directState is not null) return 0;
        if (fixture) { FixtureCommands.Add(message.ToJsonString(Json)); return id; }
        return Enqueue(message) ? id : 0;
    }

    private async Task DeliverCatalogAsync(JsonObject request, MainWindow? owner, Task<JsonObject> pending, CancellationTokenSource operationCancel)
    {
        await Task.Yield();
        try
        {
            var response = await pending.ConfigureAwait(false);
            operationCancel.Token.ThrowIfCancellationRequested();
            using var document = JsonDocument.Parse(response.ToJsonString(SettingsJson.Options));
            var message = document.RootElement.Clone();
            if(owner is not null)TryEnqueueOnUi(owner,() =>
            {
                if (!disposed && !operationCancel.IsCancellationRequested && ReferenceEquals(window,owner) && !owner.IsClosingSettings)
                    owner.ApplyIconCatalogResponse(message);
            });
        }
        catch (OperationCanceledException) when (operationCancel.IsCancellationRequested) { }
        catch (Exception error)
        {
            UiEventLog.Write("catalog request failed",error);
            var failure=(JsonObject)request.DeepClone();failure["errorCode"]="cache_error";
            using var document=JsonDocument.Parse(failure.ToJsonString(SettingsJson.Options));
            var message=document.RootElement.Clone();
            if(owner is not null)TryEnqueueOnUi(owner,() =>
            {
                if(!disposed && !operationCancel.IsCancellationRequested && ReferenceEquals(window,owner) && !owner.IsClosingSettings)
                    owner.ApplyIconCatalogResponse(message);
            });
        }
        finally
        {
            catalogOperations.TryRemove(request["id"]!.GetValue<long>(),out _);
            // A queued UI delivery may still inspect cancellation; disposal does not
            // change its IsCancellationRequested value.
            operationCancel.Dispose();
        }
    }

    public bool RequestPreview(string? deviceKey, bool transition = false)
    {
        if(disposed)return false;
        var renderPreview = directPreview;
#if HALO_BATTERY_VERIFICATION
        renderPreview ??= PreviewVerificationProvider;
#endif
        if(renderPreview is not null)
        {
            try
            {
                if (window is null || window.IsClosingSettings) return false;
                var frame = renderPreview(deviceKey, transition);
                window.ApplyPreview(deviceKey, frame.Png, frame.Transition);
                return true;
            }
            catch(Exception error) {UiEventLog.Write("settings preview failed",error);return false;}
        }
        if(fixture || directState is not null || Interlocked.Read(ref pendingPreview)!=0) return false;
        var id=Interlocked.Increment(ref nextId);
        if(Interlocked.CompareExchange(ref pendingPreview,id,0)!=0) return false;
        var message=SettingsJson.Object(("type", "preview"), ("id", id), ("deviceKey", deviceKey));
        if(transition) message["transition"]=true;
        if(Enqueue(message)) return true;
        Interlocked.Exchange(ref pendingPreview,0);
        return false;
    }

    private bool Enqueue(JsonObject message) => !disposed && outgoing.Writer.TryWrite(message);

    private async Task WriteLoop()
    {
        try
        {
            await foreach(var message in outgoing.Reader.ReadAllAsync(cancel.Token))
            {
                if(message is FlushBarrier barrier)
                {
                    await output!.FlushAsync(cancel.Token);
                    barrier.Completion.TrySetResult(true);
                    continue;
                }
                await output!.WriteLineAsync(((JsonObject)message).ToJsonString(Json));
                await output.FlushAsync(cancel.Token);
            }
        }
        catch(Exception error) when(error is IOException or OperationCanceledException or ObjectDisposedException)
        { Disconnect(); }
    }

    private async Task ReadLoop()
    {
        try
        {
            while(!cancel.IsCancellationRequested)
            {
                var line=await input!.ReadLineAsync(cancel.Token);
                if(line is null) break;
                if(Encoding.UTF8.GetByteCount(line)>4*1024*1024) throw new InvalidDataException("Oversized settings message");
                using var document=JsonDocument.Parse(line,new JsonDocumentOptions { MaxDepth=32 });
                var message=document.RootElement.Clone();
                if(window is null || !TryEnqueueOnUi(window,()=>Handle(message))) break;
            }
        }
        catch(Exception error) when(error is IOException or OperationCanceledException or JsonException or ObjectDisposedException)
        { if(!disposed) Console.Error.WriteLine(error.Message); }
        finally { Disconnect(); }
    }

    private void Handle(JsonElement message)
    {
        if(disposed || window is null) return;
        try
        {
            var type=message.GetProperty("type").GetString();
            switch(type)
            {
                case "welcome":
                    if(message.GetProperty("protocol").GetInt32()!=1) throw new InvalidDataException("Incompatible settings protocol");
                    session=message.GetProperty("sessionId").GetString() ?? "";
                    break;
                case "state":
                    var state=message.Deserialize(SettingsJson.Context.UiState) ?? throw new InvalidDataException("Missing state");
                    if(state.Protocol!=1 || session.Length==0 || state.SessionId!=session) throw new InvalidDataException("Settings session mismatch");
                    if(state.Revision<lastRevision) return;
                    lastRevision=state.Revision;
                    window.ApplyState(state);
                    break;
                case "show":
                    var restore=message.TryGetProperty("restoreView",out var restoreView) && restoreView.ValueKind==JsonValueKind.True;
                    window.ShowSettingsWindow(restore?null:message.GetProperty("page").GetString(),
                        !restore && message.TryGetProperty("deviceKey",out var showKey) && showKey.ValueKind==JsonValueKind.String?showKey.GetString():null,
                        message.TryGetProperty("requestId",out var requestId) && requestId.ValueKind==JsonValueKind.Number && requestId.TryGetInt64(out var showId)?showId:null);
                    break;
                case "navigate":
                    window.NavigateFromBackend(message.GetProperty("page").GetString() ?? "general",
                        message.TryGetProperty("deviceKey",out var key) && key.ValueKind==JsonValueKind.String?key.GetString():null);
                    break;
                case "preview":
                    var id=message.GetProperty("id").GetInt64();
                    if(id!=Interlocked.Read(ref pendingPreview)) return;
                    Interlocked.Exchange(ref pendingPreview,0);
                    if(message.GetProperty("size").GetInt32()!=80) throw new InvalidDataException("Preview must be 80 physical pixels");
                    var deviceKey=message.TryGetProperty("deviceKey",out var dk) && dk.ValueKind==JsonValueKind.String?dk.GetString():null;
                    window.ApplyPreview(deviceKey,message.GetProperty("png").GetString() ?? "",
                        message.TryGetProperty("transition",out var previewTransition) ? previewTransition.Clone() : null);
                    break;
                case "catalog":
                    window.ApplyIconCatalogResponse(message);
                    break;
                case "result":
                    if(!message.GetProperty("ok").GetBoolean())
                        window.ShowError(message.TryGetProperty("message",out var error)?error.GetString() ?? "": "Could not apply settings");
                    break;
                case "shutdown": _=window.ShutdownSettingsWindowAsync(); break;
                default: throw new InvalidDataException("Unknown settings message");
            }
        }
        catch(Exception error) when(error is JsonException or InvalidOperationException or KeyNotFoundException or InvalidDataException)
        { Console.Error.WriteLine(error); Disconnect(); }
    }

    private void Disconnect()
    {
        if(disposed) return;
        if(window is { } owner)TryEnqueueOnUi(owner,()=> { if(!disposed) _=owner.ShutdownSettingsWindowAsync(); });
    }

    private async Task RetireCatalogOwnerAsync(Task[] acceptedWrites)
    {
        try {await Task.WhenAll(acceptedWrites).ConfigureAwait(false);}
        catch(Exception error) {UiEventLog.Write("catalog retirement failed",error);}
        finally {catalogLifetime?.Dispose();}
    }

    public void Dispose()
    {
        if(disposed) return;
        disposed=true;
        outgoing.Writer.TryComplete();
        cancel.Cancel();
        _=RetireCatalogOwnerAsync(durableCatalogWork.ToArray());
        window=null;
        input?.Dispose();
        output?.Dispose();
    }
}
