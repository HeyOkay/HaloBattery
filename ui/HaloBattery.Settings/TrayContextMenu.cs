using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Shell;
using Microsoft.UI.Dispatching;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;
namespace HaloBattery.Settings;
internal sealed record StockMenuTypographySnapshot(string NameFontFamily,double NameFontSize,double NameRowHeight,ushort NameWeight,string CommandFontFamily,double CommandFontSize,double CommandRowHeight,ushort SettingsWeight);
internal sealed record StockMenuLevelSnapshot(string Id,nint Hwnd,RectInt32 VisualRect,RectInt32 WindowRect,long ExtendedStyle,int ZOrderIndex);
internal sealed record StockMenuPresentationSnapshot(nint OwnerHwnd,nint ForegroundHwnd,long OwnerExtendedStyle,IReadOnlyList<StockMenuLevelSnapshot> Levels)
{public StockMenuOwnerVisibilitySnapshot OwnerVisibility {get;init;}=null!;public nint InterpreterHwnd {get;init;}public bool HasHiddenOwner=>false;}

/// <summary>Custom WinUI menu levels; every level owns the common animated shell surface.</summary>
internal sealed partial class TrayContextMenu : IDisposable
{
 internal bool NextShowIsNonActivatingResourceProbe {get;set;}
 private readonly Action<string> log;private readonly DispatcherQueue queue;
 private readonly Queue<CustomMenuLevelDiagnostics> retiredDiagnostics=[];
 private readonly List<CustomTrayMenuWindow> levels=[];private readonly HashSet<CustomTrayMenuWindow> owned=[];
 private readonly DispatcherQueueTimer poll,grace;private Action? graceAction;private Func<bool>? graceValid;private CustomTrayMenuWindow? gracePanel;private string graceKey="";
 private (int X,int Y)? lastPointer;
 private readonly record struct SmokePointerPosition(int X,int Y);
 private SmokePointerPosition? pointerForSmoke;
 private IDisposable? dismissObserver;private nint openingForeground;
 private bool disposed,dismissing,wasDown,hadFocus;private long generation;private TrayShellSnapshot? geometry;
 internal string Language {get;set;}="en";public event Action? Hidden;
 public bool IsVisible=>levels.Count>0&&!dismissing;public bool IsOpen=>IsVisible;
 internal int OwnedWindowCount=>owned.Count;internal int RetiringWindowCount=>owned.Count(window=>window.IsRetiring);
 public TrayContextMenu(Action<string> log)
 {
  this.log=log;queue=DispatcherQueue.GetForCurrentThread()??throw new InvalidOperationException("Menu requires the application dispatcher.");
  poll=queue.CreateTimer();poll.Interval=TimeSpan.FromMilliseconds(30);poll.Tick+=(_,_)=>Poll();
  grace=queue.CreateTimer();grace.IsRepeating=false;grace.Interval=TimeSpan.FromMilliseconds(200);grace.Tick+=(_,_)=>{var action=graceAction;var valid=graceValid;CancelGrace();if(valid?.Invoke()==true)action?.Invoke();};
 }
 public void PrepareActivation(TrayAnchor anchor)=>ObjectDisposedException.ThrowIf(disposed,this);
 public async Task ShowAsync(TrayAnchor anchor,IReadOnlyList<TrayMenuEntry> entries,bool light,int[]? taskbar=null)
 {
  bool activateRoot=!NextShowIsNonActivatingResourceProbe;NextShowIsNonActivatingResourceProbe=false;
  ObjectDisposedException.ThrowIf(disposed,this);
  // Latest presentation wins. A live, same-locale root can change device without
  // allocating another HWND. This is a C# lifetime optimization over Python's recreate.
  CustomTrayMenuWindow? reusable=levels.Count>0&&!dismissing&&levels[0].CanReuseRoot(Language)?levels[0]:null;
  long token;
  if(reusable is not null)
  {
   token=++generation;pointerForSmoke=null;CancelGrace();poll.Stop();StopDismissObservation();CloseDescendants(reusable,false);reusable.ReplaceEntries(entries,light);
  }
  else {Observe(HideAsync());token=generation;}
  if(disposed||token!=generation)return;
  dismissing=false;geometry=TrayShellGeometry.Resolve(anchor);
  var root=reusable??Create("root",entries,null,-1,light);if(reusable is null)levels.Add(root);wasDown=CustomMenuNative.ButtonsDown();hadFocus=false;
  lastPointer=TryReadPointer(out var initialPointer)?(initialPointer.X,initialPointer.Y):null;
  openingForeground=CustomMenuNative.GetForegroundWindow();
  dismissObserver=ShellDismissMonitor.Subscribe(OnObservedForeground,OnObservedMouseDown);
  try
  {
   // ShowLevelAsync maps the HWND before its first await. Admit outside input
   // while the whole surface is still entering. Native retirement never
   // gates admission. Drain a burst after admission rather than retain a pool.
   Task opening=root.ShowLevelAsync(geometry,null,activateRoot);poll.Start();
   if(RetiringWindowCount>=16)await DrainRetirementsAsync();
   await opening;
   if(token!=generation||disposed)return;Restack();
  }
  catch {if(token==generation)await HideAsync();throw;}
 }
 private async Task DrainRetirementsAsync()
 {
  try {await Task.WhenAll(owned.Where(window=>window.IsRetiring).Select(window=>window.RetireAsync(false)));}
  catch(Exception error){log("menu retirement drain error "+error);}
 }
 private CustomTrayMenuWindow Create(string id,IReadOnlyList<TrayMenuEntry> entries,CustomTrayMenuWindow? parent,int row,bool light)
 {
  var window=new CustomTrayMenuWindow(this,id,entries,parent,row,light,Language,log);owned.Add(window);
  void OwnerClosed(object sender,Microsoft.UI.Xaml.WindowEventArgs args)
  {window.Closed-=OwnerClosed;owned.Remove(window);levels.Remove(window);}
  window.Closed+=OwnerClosed;return window;
 }
 internal Task DescendantsRetiredAsync(CustomTrayMenuWindow parent)
 {
  // Capture the ownership tree before awaiting. Every edge points child->parent;
  // child retirement never waits on its ancestor, so concurrent fades cannot deadlock.
  var descendants=owned.Where(window=>
  {
   for(var ancestor=window.ParentLevel;ancestor is not null;ancestor=ancestor.ParentLevel)if(ReferenceEquals(ancestor,parent))return true;
   return false;
  }).ToArray();
  return Task.WhenAll(descendants.Select(window=>window.RetireAsync(false)));
 }
 internal void Restack()=>CustomMenuNative.Stack(levels.Where(w=>!w.IsRetiring).Select(w=>w.Hwnd).ToArray());
 private void CancelGrace(){grace.Stop();graceAction=null;graceValid=null;gracePanel=null;graceKey="";}
 private void Schedule(CustomTrayMenuWindow panel,string key,Action action,Func<bool> valid)
 {if(gracePanel==panel&&graceKey==key)return;CancelGrace();gracePanel=panel;graceKey=key;graceAction=action;graceValid=valid;grace.Start();}
 private void ApplyHover(CustomTrayMenuWindow window,int? row)
 {
  if(!IsOpen||levels.Any(w=>w.IsEditing))return;
  foreach(var other in levels)if(other!=window)other.Select(null,false);
  if(gracePanel is not null&&gracePanel!=window)CancelGrace();
  int depth=levels.IndexOf(window);if(depth<0)return;
  if(row is {} index)
  {
   if(window.ChildRow==index&&depth+1<levels.Count)
   {
    window.Select(index,false);
    if(depth+2<levels.Count)
    {
     var child=levels[depth+1];
     Schedule(window,"deep-close",()=>CloseDescendants(child,true),()=>levels.Contains(child)&&PointerIsAtRow(window,index));
    }
    else CancelGrace();return;
   }
   if(window.SelectedRow!=index)window.Select(index,false);
   if(window.Entry(index).Children.Count>0)Schedule(window,"open:"+index,()=>Observe(OpenChildAsync(window,index,false)),()=>PointerIsAtRow(window,index));
   else if(depth+1<levels.Count)Schedule(window,"close",()=>CloseDescendants(window,true),()=>PointerAllowsCloseAfter(window));
   else CancelGrace();
  }
  else {window.Select(null,false);if(depth+1<levels.Count)Schedule(window,"close",()=>CloseDescendants(window,true),()=>PointerAllowsCloseAfter(window));else CancelGrace();}
 }
 internal async Task OpenChildAsync(CustomTrayMenuWindow parent,int row,bool keyboard)
 {
  CancelGrace();int depth=levels.IndexOf(parent);if(depth<0||dismissing)return;long token=generation;
  if(parent.ChildRow==row&&depth+1<levels.Count)return;
  CloseDescendants(parent,false);var entry=parent.Entry(row);if(entry.Children.Count==0)return;
  var snapshot=geometry??throw new InvalidOperationException("Missing menu geometry.");
  var child=Create(entry.Id,entry.Children,parent,row,parent.Light);parent.ChildRow=row;parent.UpdateHighlight();levels.Add(child);
  try
  {
   Task opening=child.ShowLevelAsync(snapshot,parent);
   // Initialize once before waiting for entry; later keys during the fade own
   // the selection and must not be overwritten by its completion callback.
   if(keyboard)child.MoveSelection(1);await opening;
   if(token!=generation||!levels.Contains(child)||dismissing)return;Restack();
  }
  catch {levels.Remove(child);await child.RetireAsync(false);throw;}
 }
 internal void CloseDescendants(CustomTrayMenuWindow parent,bool animate)
 {
  int depth=levels.IndexOf(parent);if(depth<0)return;
  for(int i=levels.Count-1;i>depth;i--){var child=levels[i];levels.RemoveAt(i);Observe(child.RetireAsync(animate));}
  parent.ChildRow=null;parent.UpdateHighlight();Restack();
 }
 internal void Activate(CustomTrayMenuWindow window,int index,bool keyboard)
 {
  if(dismissing||!levels.Contains(window))return;CancelGrace();var entry=window.Entry(index);
  if(entry.IsHeader){if(keyboard)window.BeginRename();return;}
  if(entry.Children.Count>0){Observe(OpenChildAsync(window,index,keyboard));return;}
  // Logical dismissal is synchronous; commands do not await the outgoing animation.
  Task retirement=HideAsync();try{entry.Invoke?.Invoke();}catch(Exception error){log("menu command error "+entry.Id+" "+error);}Observe(retirement);
 }
 internal void Key(CustomTrayMenuWindow source,VirtualKey key)
 {
  if(!IsOpen||!levels.Contains(source)||source.IsRetiring||levels.Any(w=>w.IsEditing))return;CancelGrace();var window=levels[^1];
  switch(key)
  {
   case VirtualKey.Down:window.MoveSelection(1);break;case VirtualKey.Up:window.MoveSelection(-1);break;
   case VirtualKey.Right:if(window.SelectedRow is {} selected&&window.Entry(selected).Children.Count>0)Observe(OpenChildAsync(window,selected,true));break;
   case VirtualKey.Left:if(window.ParentLevel is {} parent){int row=window.ParentRow;CloseDescendants(parent,true);parent.Select(row,true);}break;
   case VirtualKey.Escape:if(window.ParentLevel is {} ancestor){int row=window.ParentRow;CloseDescendants(ancestor,true);ancestor.Select(row,true);}else Observe(DismissAsync());break;
   case VirtualKey.F2:if(window.SelectedRow is {} header&&window.Entry(header).IsHeader)window.BeginRename();break;
   case VirtualKey.Enter:case VirtualKey.Space:if(window.SelectedRow is {} index)Activate(window,index,true);break;
  }
 }
 internal void BeforeRename(CustomTrayMenuWindow window){CancelGrace();CloseDescendants(window,false);foreach(var other in levels)if(other!=window)other.CancelRename();}
 internal bool Rename(TrayMenuEntry entry,string value)=>entry.Rename?.Invoke(value)==true;
 private void StopDismissObservation(){dismissObserver?.Dispose();dismissObserver=null;}
 private void OnObservedForeground(nint foreground)
 {
  if(!IsOpen||foreground==0)return;
  if(owned.Any(w=>w.Hwnd==foreground)){if(owned.Any(w=>w.ReadyForInput&&w.Hwnd==foreground))hadFocus=true;return;}
  // An unchanged initial foreground is not an external interaction. Once our
  // family was active, every actual departure dismisses it, even between polls.
  if(hadFocus||foreground!=openingForeground){log($"Menu dismiss foreground=0x{foreground:x} initial=0x{openingForeground:x} hadFocus={hadFocus}");RequestDismiss();}
 }
 private void OnObservedMouseDown(int x,int y,uint message)
 {if(IsOpen&&PointerWindow(x,y)is null){log($"Menu dismiss outside button=0x{message:x} point={x},{y}");RequestDismiss();}}
 internal void ActivationObserved(){if(owned.Any(w=>w.ReadyForInput&&w.Hwnd==CustomMenuNative.GetForegroundWindow()))hadFocus=true;}
 internal void RequestDismiss()=>Observe(DismissAsync());
 private bool TryReadPointer(out CustomMenuNative.Point point)
 {
  if(pointerForSmoke is {} logical){point=new(){X=logical.X,Y=logical.Y};return true;}
  return CustomMenuNative.GetCursorPos(out point);
 }
 internal void SetPointerForSmoke(int? x,int? y)
 {
  if(!Environment.GetCommandLineArgs().Contains("--demo-tray",StringComparer.Ordinal))
   throw new InvalidOperationException("Synthetic menu pointer is available only in demo-tray mode.");
  if(x.HasValue!=y.HasValue)throw new ArgumentException("Supply both pointer coordinates or clear both.");
  pointerForSmoke=x is {} horizontal&&y is {} vertical?new(horizontal,vertical):null;
  if(TryReadPointer(out var point))TrackPointer(point.X,point.Y);
 }
 internal void PointerActivity()
 {
  // Routed PointerExited may arrive from an ancestor AFTER the pointer entered
  // a child HWND. Only the real screen point determines which level owns hover.
  if(IsOpen&&TryReadPointer(out var point))TrackPointer(point.X,point.Y);
 }
 private CustomTrayMenuWindow? PointerWindow(int x,int y)=>levels.LastOrDefault(window=>!window.IsRetiring&&Contains(window.VisibleBounds,x,y));
 internal bool PointerIsAtRow(CustomTrayMenuWindow window,int row)
 {
  return IsOpen&&TryReadPointer(out var point)&&ReferenceEquals(PointerWindow(point.X,point.Y),window)&&window.HitRowAtScreen(point.X,point.Y)==row;
 }
 private bool PointerAllowsCloseAfter(CustomTrayMenuWindow window)
 {
  if(!IsOpen||!levels.Contains(window)||!TryReadPointer(out var point))return false;
  var hit=PointerWindow(point.X,point.Y);
  return hit is null||ReferenceEquals(hit,window)&&(window.ChildRow is null||window.HitRowAtScreen(point.X,point.Y)!=window.ChildRow);
 }
 private void TrackPointer(int x,int y)
 {
  if(!IsOpen||levels.Any(window=>window.IsEditing)||lastPointer==(x,y))return;lastPointer=(x,y);
  var hit=PointerWindow(x,y);
  if(hit is not null){ApplyHover(hit,hit.HitRowAtScreen(x,y));return;}
  foreach(var window in levels)window.Select(null,false);
  if(levels.Count>1)
  {
   var root=levels[0];Schedule(root,"outside",()=>CloseDescendants(root,true),()=>IsOpen&&TryReadPointer(out var point)&&PointerWindow(point.X,point.Y)is null);
  }
  else CancelGrace();
 }
 private void Poll()
 {
  if(!IsOpen)return;var foreground=CustomMenuNative.GetForegroundWindow();bool ours=owned.Any(w=>w.ReadyForInput&&w.Hwnd==foreground);
  if(ours)hadFocus=true;else if(!owned.Any(w=>w.Hwnd==foreground)&&hadFocus&&foreground!=0){log($"Menu poll dismiss foreground=0x{foreground:x} initial=0x{openingForeground:x}");Observe(DismissAsync());return;}
  if(!TryReadPointer(out var point))return;var hit=PointerWindow(point.X,point.Y);
  bool down=CustomMenuNative.ButtonsDown();if(down&&!wasDown&&hit is null){log($"Menu poll dismiss down point={point.X},{point.Y}");Observe(DismissAsync());return;}wasDown=down;
  TrackPointer(point.X,point.Y);
 }
 private static bool Contains(RectInt32 rect,int x,int y)=>x>=rect.X&&y>=rect.Y&&x<(long)rect.X+rect.Width&&y<(long)rect.Y+rect.Height;
 private Task DismissAsync()=>dismissing||levels.Count==0?Task.CompletedTask:HideAsync();
 public void Hide()=>Observe(HideAsync());
 public Task HideAsync(bool animate=true)
 {
  if(levels.Count>0)log("Menu hide requested");
  ++generation;pointerForSmoke=null;CancelGrace();poll.Stop();StopDismissObservation();bool notify=levels.Count>0;dismissing=true;levels.Clear();
  static int Depth(CustomTrayMenuWindow window){int depth=0;for(var parent=window.ParentLevel;parent is not null;parent=parent.ParentLevel)++depth;return depth;}
  var old=owned.OrderByDescending(Depth).ToArray();
  var task=Task.WhenAll(old.Select(w=>w.RetireAsync(animate)));dismissing=false;if(notify)Hidden?.Invoke();return task;
 }
 private async void Observe(Task task){try{await task;}catch(Exception error){log("custom menu error "+error);}}
 internal CustomMenuPointerTarget[] PointerTargetsForSmoke()=>levels.SelectMany(window=>window.PointerTargets()).ToArray();
 internal CustomMenuPointerState HoverStateForSmoke()
 {
  bool read=TryReadPointer(out var point);var hit=read?PointerWindow(point.X,point.Y):null;int? row=hit?.HitRowAtScreen(point.X,point.Y);
  return new(read,point.X,point.Y,hit?.Id,row is {} index?hit?.Entry(index).Id:null,gracePanel?.Id,graceAction is null?null:graceKey,levels.Select(window=>window.Hwnd).ToArray(),owned.Where(window=>window.IsRetiring).Select(window=>window.Hwnd).ToArray()){SyntheticPointer=pointerForSmoke.HasValue};
 }
 internal void ReconcilePointerForSmoke()=>PointerActivity();
 internal void KeyForSmoke(VirtualKey key)=>Key(levels.Last(),key);
 internal void ExpandForSmoke(string id)
 {var window=levels.LastOrDefault(w=>w.FindRow(id)>=0)??throw new InvalidOperationException("No submenu "+id);Observe(OpenChildAsync(window,window.FindRow(id),false));}
 internal void InvokeForSmoke(string id)
 {var window=levels.LastOrDefault(w=>w.FindRow(id)>=0)??throw new InvalidOperationException("No command "+id);Activate(window,window.FindRow(id),false);}
 internal Task BeginRenameForSmokeAsync(){var root=levels.First();root.BeginRename();return root.WaitForRenameFocusAsync();}
 internal Task CommitRenameForSmokeAsync(string value){levels.First().CommitRename(value);return Task.CompletedTask;}
 internal Task CancelRenameForSmoke(){levels.First().CancelRename();return Task.CompletedTask;}
 internal StockMenuTypographySnapshot TypographyForSmoke()=>levels.First().TypographySnapshot;
 internal StockMenuPresentationSnapshot SnapshotForSmoke()
 {
  if(levels.Count==0)throw new InvalidOperationException("No open menu.");var z=new Dictionary<nint,int>();int index=0;
  for(nint next=CustomMenuNative.GetTopWindow(0);next!=0;next=CustomMenuNative.GetWindow(next,2))z[next]=index++;
  var items=levels.Select(w=>new StockMenuLevelSnapshot(w.Id,w.Hwnd,w.VisibleBounds,CustomMenuNative.Bounds(w.Hwnd),(long)CustomMenuNative.GetWindowLongPtr(w.Hwnd,-20),z.GetValueOrDefault(w.Hwnd,-1))).ToArray();var root=levels[0];
  bool layered=CustomMenuNative.GetLayeredWindowAttributes(root.Hwnd,out _,out byte alpha,out uint flags);
  return new(root.Hwnd,CustomMenuNative.GetForegroundWindow(),(long)CustomMenuNative.GetWindowLongPtr(root.Hwnd,-20),items){OwnerVisibility=new(CustomMenuNative.Bounds(root.Hwnd),(long)CustomMenuNative.GetWindowLongPtr(root.Hwnd,-20),CustomMenuNative.IsWindowVisible(root.Hwnd),layered,alpha,flags)};
 }
 internal ShellSurfaceDiagnostics[] SurfaceDiagnosticsForSmoke()=>levels.Select(w=>w.SurfaceDiagnostics).ToArray();
 internal CustomMenuLevelDiagnostics[] PresentationForSmoke()=>levels.Select(w=>w.DiagnosticSnapshot()).ToArray();
 internal CustomMenuLevelDiagnostics[] LastRetiredForSmoke=>retiredDiagnostics.ToArray();
 internal void RecordRetirement(CustomMenuLevelDiagnostics snapshot)
 {
  // Value records only: no Window, Brush, Visual, controller or backdrop references.
  retiredDiagnostics.Enqueue(snapshot);while(retiredDiagnostics.Count>8)retiredDiagnostics.Dequeue();
 }
 internal void UpdateThemeForSmoke(bool light){foreach(var window in owned)if(!window.IsRetiring)window.ApplyTheme(light);}
 internal async Task CaptureForSmoke(string path){await WindowCapture.CaptureForSyntheticRunAsync(levels.First().Hwnd,path);}
 public void Dispose(){if(disposed)return;disposed=true;Hide();}

}

internal sealed record CustomMenuPointerTarget(string LevelId,string EntryId,nint Hwnd,RectInt32 Bounds,bool OpensSubmenu);
internal sealed record CustomMenuPointerState(bool CursorRead,int X,int Y,string? HitLevel,string? HitEntry,string? PendingLevel,string? PendingAction,nint[] ActiveHwnd,nint[] RetiringHwnd)
{public bool SyntheticPointer {get;init;}}
