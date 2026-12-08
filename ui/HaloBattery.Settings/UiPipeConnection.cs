using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using HaloBattery.Core.Interprocess;
using HaloBattery.Tray.Interprocess;

namespace HaloBattery.Settings;

// Transport starts before XAML so the first show has its model immediately.
// Bootstrap never creates a window or grants foreground permission.
internal sealed partial class UiPipeConnection : IAsyncDisposable
{
    private readonly TaskCompletionSource<JsonObject> firstOpen=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<UnifiedTrayHost> hostReady=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource stop=new();
    internal SplitPipePeer Peer {get;}
    internal TrayRuntimeSnapshot InitialSnapshot {get;private set;}=null!;
    internal int ParentPid {get;}
    internal string[] PublicArguments {get;}
    private UiPipeConnection(NamedPipeClientStream pipe,string token,int parentPid,string[] publicArguments)
    {
        ParentPid=parentPid;PublicArguments=publicArguments;
        Peer=new(pipe,token){Request=HandleAsync};
        Peer.Disconnected+=error=>
        {
            firstOpen.TrySetException(error??new EndOfStreamException("The tray parent disconnected."));
            if(hostReady.Task.IsCompletedSuccessfully)hostReady.Task.Result.ParentDisconnected();
            stop.Cancel();
        };
    }
    internal static async Task<UiPipeConnection> ConnectAsync(string[] args)
    {
        string? pipeName=null,token=null;int parentPid=0;var publicArgs=new List<string>();
        for(int index=0;index<args.Length;index++)
        {
            string Value(){if(++index>=args.Length)throw new ArgumentException("Incomplete UI bootstrap.");return args[index];}
            switch(args[index])
            {
                case "--ipc-pipe":if(pipeName is not null)throw new ArgumentException("Duplicate pipe.");pipeName=Value();break;
                case "--ipc-token":if(token is not null)throw new ArgumentException("Duplicate token.");token=Value();break;
                case "--parent-pid":if(parentPid!=0)throw new ArgumentException("Duplicate parent.");parentPid=int.Parse(Value(),System.Globalization.CultureInfo.InvariantCulture);break;
                default:publicArgs.Add(args[index]);break;
            }
        }
        if(pipeName is null || token is not {Length:64} || parentPid<=0)throw new ArgumentException("Launch the UI through HaloBattery.exe.");
        int profileAt=publicArgs.IndexOf("--profile-dir");
        if(profileAt<0 || profileAt+1>=publicArgs.Count)throw new ArgumentException("UI profile is required.");
        string prefix="HaloBattery."+UserPipeEndpoint.ProfileKey(publicArgs[profileAt+1],UserPipeEndpoint.CurrentUserSid)+".";
        if(!pipeName.StartsWith(prefix,StringComparison.Ordinal))throw new UnauthorizedAccessException("IPC profile identity mismatch.");
        var pipe=UserPipeEndpoint.CreateClient(pipeName);
        try
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await pipe.ConnectAsync(timeout.Token).ConfigureAwait(false);
            if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle,out uint actualPid))throw new Win32Exception(Marshal.GetLastPInvokeError());
            if(actualPid!=(uint)parentPid)throw new UnauthorizedAccessException("Unexpected IPC server process.");
            var result=new UiPipeConnection(pipe,token,parentPid,publicArgs.ToArray());
            result.Peer.Start();
            var initial=await result.firstOpen.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            result.InitialSnapshot=RuntimeWire.ReadSnapshot(initial["snapshot"]??throw new InvalidDataException("Missing initial runtime snapshot."));
            if(!string.Equals(Path.GetFullPath(result.InitialSnapshot.Paths.DataDirectory),Path.GetFullPath(publicArgs[profileAt+1]),StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Runtime snapshot belongs to another profile.");
            return result;
        }
        catch {pipe.Dispose();throw;}
    }
    internal void Bind(UnifiedTrayHost host)
    {
        Peer.ResponseWritten+=host.ParentResponseWritten;
        if(!hostReady.TrySetResult(host))throw new InvalidOperationException("UI host already bound.");
        _=SendReadyAsync();
    }
    private async Task SendReadyAsync()
    {
        try {await Peer.CallAsync("ready",new(){["uiPid"]=Environment.ProcessId},stop.Token).ConfigureAwait(false);}
        catch(Exception error){UiEventLog.Write("UI ready handshake failed",error);if(hostReady.Task.IsCompletedSuccessfully)hostReady.Task.Result.ParentDisconnected();}
    }
    private async Task<JsonObject?> HandleAsync(string operation,JsonObject? payload,CancellationToken cancel)
    {
        if(operation=="open" && !firstOpen.Task.IsCompleted)firstOpen.TrySetResult(payload??throw new InvalidDataException("Missing initial open."));
        var host=await hostReady.Task.WaitAsync(cancel).ConfigureAwait(false);
        return await host.HandleRemoteRequestAsync(operation,payload,cancel).ConfigureAwait(false);
    }
    public async ValueTask DisposeAsync(){stop.Cancel();await Peer.DisposeAsync().ConfigureAwait(false);stop.Dispose();}
    [LibraryImport("kernel32.dll",SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint processId);
}
