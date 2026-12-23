using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tray.Notifications;
using Microsoft.Win32;

namespace HaloBattery.Host;

// Render on a private STA in another invocation of the same NativeAOT executable.
// Only this mode loads the compositor. Its only input is the inherited pipe.
internal sealed partial class ToastOverlay : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Data
    {
        public char* Name, Detail, Glyph;
        public byte* Font;
        public int FontSize, Level, Tint, Flags;
        public float Scale;
    }
    private const int Light=1, Charging=2, Full=4, Solid=8, Game=16, Static=32, Left=64, FromTop=128, FromBottom=256;
    [LibraryImport("ToastGlass.dll")]
    private static unsafe partial int ToastPresent(ref nint slot, in Data data,int x,int y,int refresh);
    [LibraryImport("ToastGlass.dll")]
    internal static partial int ToastState(nint slot,out nint handle,out float dx,out float dy);
    [LibraryImport("ToastGlass.dll")] private static partial void ToastShutdown();
    [LibraryImport("ToastGlass.dll")] private static partial void ToastFree(nint slot);
    [LibraryImport("ToastGlass.dll")] private static partial void ToastClose(nint slot);
    [LibraryImport("ToastGlass.dll")] private static partial void ToastMove(nint slot,int x,int y);
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Bounds,Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Contrast { public int Size,Flags; public nint Scheme; }
    [LibraryImport("user32.dll")] internal static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint hwnd,int flags);
    [LibraryImport("user32.dll")] private static partial int GetMonitorInfoW(nint monitor,ref MonitorInfo info);
    [LibraryImport("shcore.dll")] private static partial int GetDpiForMonitor(nint monitor,int type,out uint dpi,out uint vertical);
    [LibraryImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    private static partial int ContrastSetting(uint action,int size,ref Contrast data,int flags);
    [LibraryImport("user32.dll",EntryPoint="SystemParametersInfoW")]
    private static partial int AnimationSetting(uint action,int size,out int value,int flags);

    private sealed class Card(BatteryToastEvent item)
    {
        internal BatteryToastEvent Item=item;
        internal nint Slot;
        internal long Id;
        internal int X,Y,Flags;
        internal float Scale;
    }
    private readonly List<Card> cards=[];
    private string corner="top_right";
    private bool activeMonitor,gameSolid;
    private readonly byte[] font=File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,"Assets","DayFonts","GoogleSans-500.ttf"));
    private readonly StreamWriter replies=new(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
    private readonly NativeDispatcher dispatcher=new();
    private long idleSince=Environment.TickCount64;
    private int environmentFlags;
    private bool dirty=true;
    private readonly bool verify;
    private float scaleOverride;
    private int testFlags;
    private Timer? timer;
    private ToastOverlay(bool verifyOnly) => verify=verifyOnly;

    private static int DesktopStyle()
    {
        var hc=new Contrast {Size=Marshal.SizeOf<Contrast>()};
        ContrastSetting(0x42,hc.Size,ref hc,0);
        AnimationSetting(0x1042,0,out int motion,0);
        using var colors=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        int style=colors?.GetValue("SystemUsesLightTheme") is 1?Light:0;
        if((hc.Flags&1)!=0 || colors?.GetValue("EnableTransparency") is 0) style|=Solid;
        if(motion==0) style|=Static;
        return style;
    }

    private (int X,int Y,float Scale,int Style) Layout(int index)
    {
        if(dirty){environmentFlags=DesktopStyle();dirty=false;}
        var foreground=GetForegroundWindow();
        bool game=verify?(testFlags&Game)!=0:NativeNotificationState.QueryGame();
        nint monitor=MonitorFromWindow(activeMonitor?foreground:0,1);
        MonitorInfo info=new(){Size=Marshal.SizeOf<MonitorInfo>()};
        if(GetMonitorInfoW(monitor,ref info)==0)throw new InvalidOperationException("Monitor unavailable");
        float scale=scaleOverride>0?scaleOverride:GetDpiForMonitor(monitor,0,out var dpi,out _)==0?dpi/96f:1;
        int Px(int dip)=>(int)Math.Round(dip*scale);
        bool bottom=corner.StartsWith("bottom",StringComparison.Ordinal);
        var work=info.Work;
        var (x,direction)=corner switch
        {
            "top_left" or "bottom_left" => (work.Left+Px(20),Left),
            "top_center" or "bottom_center" => (work.Left+(work.Right-work.Left-Px(280))/2,bottom?FromBottom:FromTop),
            _ => (work.Right-Px(300),0)
        };
        int flags=(verify?testFlags:environmentFlags)|direction|(game?Game|(gameSolid?Solid:0):0);
        return (x,
            bottom?work.Bottom-Px(82+70*index):work.Top+Px(20+70*index),scale,flags);
    }

    private unsafe void Draw(Card card,int index,bool refresh)
    {
        var (x,y,scale,style)=Layout(index);
        var item=card.Item;
        bool full=item.IsFull||item.BatteryPercent==100;
        bool charging=item.HasChargingState&&item.IsCharging&&!full;
        int flags=style|(full?Full:charging?Charging:0);
        string glyph=NativeDayLucide.ToastPath(item.GlyphId);
        string detail=string.IsNullOrWhiteSpace(item.EtaText)?item.Status:item.Status+" "+item.EtaText;
        int tint=full?0x4ade80:charging?0x34d399:item.EventKind switch {
            "Critical"=>0xef4444,"Low"=>0xf59e0b,_=>0x60a5fa};
        fixed(char* name=item.DisplayName, status=detail, path=glyph)
        fixed(byte* bytes=font)
        {
            Data data=new(){Name=name,Detail=status,Glyph=path,Font=bytes,FontSize=font.Length,
                Level=item.BatteryPercent??-1,Tint=tint,Flags=flags,Scale=scale};
            int hr=ToastPresent(ref card.Slot,in data,x,y,refresh?1:0);
            if(hr<0)throw new InvalidOperationException($"ToastGlass 0x{hr:X8}");
        }
        card.X=x;card.Y=y;card.Flags=style;card.Scale=scale;
    }

    private void Reply(string kind,Card card,string? error=null)
    {
        var msg=new JsonObject {["action"]=kind,["id"]=card.Id,["key"]=card.Item.DeviceKey,["error"]=error};
        if(verify&&card.Slot!=0)
        {
            msg["state"]=ToastState(card.Slot,out var hwnd,out var dx,out var dy);
            msg["hwnd"]=(long)hwnd;msg["dx"]=dx;msg["dy"]=dy;msg["scale"]=card.Scale;
            msg["x"]=card.X;msg["y"]=card.Y;msg["flags"]=card.Flags;msg["level"]=card.Item.BatteryPercent;
        }
        replies.WriteLine(msg.ToJsonString());
    }
    private void Remove(Card card,string action,string? reason=null)
    {
        cards.Remove(card);
        if(cards.Count==0){idleSince=Environment.TickCount64;dirty=true;timer?.Change(25_000,Timeout.Infinite);}
        try{Reply(action,card,reason);}
        finally{if(card.Slot!=0)ToastFree(card.Slot);}
    }
    private void Receive(string line)
    {
        var msg=JsonNode.Parse(line)!.AsObject();
        var item=BatteryToastEvent.FromJson(msg)??throw new InvalidDataException("Missing toast");
        if(item.BatteryPercent is <0 or >100)throw new InvalidDataException("Invalid charge");
        var card=cards.Find(c=>c.Item.DeviceKey==item.DeviceKey);
        long id=msg["id"]!.GetValue<long>();
        string action=msg["action"]!.GetValue<string>();
        if(action=="close"){if(card!=null){card.Id=id;ToastClose(card.Slot);}return;}
        if(action=="update"&&(card==null||(ToastState(card.Slot,out _,out _,out _)&3)!=1))
        {
            Reply("closed",new Card(item){Id=id});
            return;
        }
        bool preview = action == "preview";
        if (preview)
        {
            // Replay the entrance at the new edge instead of sliding across the
            // desktop. A preview never displaces a full stack of battery alerts.
            if (card != null) Remove(card, "closed");
            if (cards.Count == 3) { Reply("closed", new Card(item) { Id = id }); return; }
            card = new(item);
            cards.Insert(0, card);
        }
        timer?.Change(80,Timeout.Infinite);
        if(verify){
            scaleOverride=Math.Clamp(msg["scale"]!.GetValue<float>(),1,3);
            testFlags=msg["flags"]!.GetValue<int>();
        }
        corner=msg["corner"]!.GetValue<string>();
        activeMonitor=msg["active"]!.GetValue<bool>();
        gameSolid=msg["solid"]!.GetValue<bool>();
        if(card==null)
        {
            if(cards.Count==3)Remove(cards[0],"closed");
            cards.Add(card=new(item));
        }
        card.Id=id;card.Item=item;
        try{Draw(card,cards.IndexOf(card),false);Reply("shown",card);}
        catch(Exception ex){Remove(card,"failed",ex.Message);}
    }
    private void Check()
    {
        if(cards.Count==0){
            int remaining=25000-(int)(Environment.TickCount64-idleSince);
            if(remaining<=0)dispatcher.Stop();else timer?.Change(remaining,Timeout.Infinite);
            return;
        }
        timer?.Change(80,Timeout.Infinite);
        foreach(var card in cards.ToArray())
        {
            int state=ToastState(card.Slot,out _,out _,out _);
            if((state&1)==0){Remove(card,"closed");continue;}
            if((state&2)!=0)continue;
            int index=cards.IndexOf(card);
            bool changed=(state&4)!=0;
            dirty|=changed;
            var (x,y,s,flags)=Layout(index);
            if(changed||s!=card.Scale||flags!=card.Flags){
                try{Draw(card,index,true);}
                catch(Exception ex){Remove(card,"closed",ex.Message);}
            }
            else if(card.X!=x||card.Y!=y){
                card.X=x;card.Y=y;ToastMove(card.Slot,x,y);
            }
        }
    }
    private void Read()
    {
        try{
            using var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8);
            while(input.ReadLine() is {} line){
                if(line.Length>65536||!dispatcher.TryPost(()=>Receive(line)))break;
            }
        }finally{dispatcher.TryPost(dispatcher.Stop);}
    }
    internal static int Run(bool verify)
    {
        using var overlay=new ToastOverlay(verify);
        new Thread(overlay.Read){IsBackground=true,Name="Capsule input"}.Start();
        using var timer=overlay.timer=new Timer(_=>overlay.dispatcher.TryPost(overlay.Check),null,25000,Timeout.Infinite);
        overlay.dispatcher.Run();
        return 0;
    }
    public void Dispose()
    {
        foreach(var card in cards)if(card.Slot!=0)ToastFree(card.Slot);
        try{ToastShutdown();}
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException){}
        dispatcher.Dispose();replies.Dispose();
    }
}
