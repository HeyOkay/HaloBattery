using System.Numerics;
using System.Runtime.InteropServices;
using HaloBattery.Core.Presentation;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics;
using VirtualKey = Windows.System.VirtualKey;
using Windows.UI;
using Windows.UI.ViewManagement;
namespace HaloBattery.Settings;

/// <summary>One custom menu level; layout comes from halo/flyout.py, shell from ShellAnimatedSurface.</summary>
internal sealed partial class CustomTrayMenuWindow : Window
{
 private readonly TrayContextMenu controller;private readonly Action<string> log;private readonly UISettings settings=new();
 private readonly MenuPresentationState presentation=new();private readonly string language;
 private readonly Border content=new(){HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Top};private readonly Canvas canvas=new();private readonly ContentControl keyboardRoot=new(){IsTabStop=true,Padding=new(0)};
 private readonly Grid windowRoot=new();private readonly ShellAnimatedSurface surface;private readonly QuickSettingsBackdrop backdrop;private readonly CustomMenuHitTestHook hitTest;
 private readonly List<Row> rows=[];private readonly List<Rectangle> dividers=[];
 private readonly FontFamily font,boldFont,smallFont;private readonly SolidColorBrush foreground=new(),muted=new(),hover=new(),editorSurface=new();
 private readonly Border hint=new(){CornerRadius=new(4),Padding=new(8,5,8,5),IsHitTestVisible=false,Visibility=Visibility.Collapsed};
 private readonly TextBlock hintText=new(){FontSize=11,TextWrapping=TextWrapping.Wrap};
 private readonly Canvas hintLayer=new(){IsHitTestVisible=false};private readonly DispatcherQueueTimer hintDelay;
 private ScalarKeyFrameAnimation? hintAnimation;private Visual? hintVisual;
 private Border? field;private TextBox? editor;private Row? editingRow;private bool closed,retiring,nativeCloseAllowed,geometryBusy;
 private Task? retirement;private double width,height,scale=1,line,titleLine,detailLine;private int column;private RectInt32 targetBounds;
 private TrayShellSnapshot? snapshot;private TaskCompletionSource loaded=new(TaskCreationOptions.RunContinuationsAsynchronously);
 internal readonly nint Hwnd;internal string Id {get;}internal CustomTrayMenuWindow? ParentLevel {get;}internal int ParentRow {get;}
 internal bool ReadyForInput=>presentation.IsVisible&&backdrop.IsRevealed&&!retiring&&!closed;
 internal bool CanReuseRoot(string requestedLanguage)=>ParentLevel is null&&!retiring&&!closed&&language==requestedLanguage;
 internal bool Light {get;private set;}internal bool IsRetiring=>retiring||closed;internal bool IsEditing=>editor is not null;
 internal int? SelectedRow {get;private set;}internal int? ChildRow {get;set;}internal RectInt32 VisibleBounds
 {
  get
  {
   if(content.XamlRoot is not null&&content.ActualWidth>0&&content.ActualHeight>0)
   {
    var p=content.TransformToVisual(windowRoot).TransformPoint(new(0,0));var window=CustomMenuNative.Bounds(Hwnd);double actual=content.XamlRoot.RasterizationScale;
    return new(window.X+(int)Math.Round(p.X*actual),window.Y+(int)Math.Round(p.Y*actual),(int)Math.Round(content.ActualWidth*actual),(int)Math.Round(content.ActualHeight*actual));
   }
   return targetBounds;
  }
 }
 internal CustomMenuLevelDiagnostics DiagnosticSnapshot()=>new(Id,Hwnd,Title,VisibleBounds,SurfaceDiagnostics,AnimationDiagnostics,DividerCount,DividerPhysicalThickness,DividerSharesContour,ContourBrushShared,NativeFrameDisabled,RenameHasFocus);
 internal ShellSurfaceDiagnostics SurfaceDiagnostics=>surface.SurfaceDiagnostics;
 internal DayEntryDiagnostics AnimationDiagnostics=>surface.Diagnostics;
 internal StockMenuTypographySnapshot TypographySnapshot=>new(font.Source,13,titleLine,ShellTypographyPolicy.MenuBinding(true).Weight,font.Source,13,line,400);
 internal bool DividerSharesContour=>dividers.All(line=>ReferenceEquals(line.Fill,surface.BorderBrush));
 internal bool ContourBrushShared=>ReferenceEquals(content.BorderBrush,surface.BorderBrush);
 internal int DividerCount=>dividers.Count;
 internal bool NativeFrameDisabled=>backdrop.NativeFrameDisabled;
 internal double DividerPhysicalThickness=>dividers.Count==0?0:dividers[0].Height*scale;
 internal bool RenameHasFocus=>editor is not null&&editor.XamlRoot is not null&&ReferenceEquals(FocusManager.GetFocusedElement(editor.XamlRoot),editor);
 private sealed class Row(TrayMenuEntry entry,bool divider=false)
 {
  internal TrayMenuEntry Entry=entry;internal readonly bool Divider=divider;internal double Y,Height;internal List<(string Text,bool Detail)> Lines=[];
  internal readonly List<UIElement> NameVisuals=[];internal Border? Highlight;internal Rect NameBox;
  internal bool Selectable=>!Divider&&(!Entry.IsHeader||Entry.Rename is not null);
 }
 internal CustomTrayMenuWindow(TrayContextMenu controller,string id,IReadOnlyList<TrayMenuEntry> entries,CustomTrayMenuWindow? parent,int parentRow,bool light,string language,Action<string> log)
 {
  this.controller=controller;this.log=log;this.language=language;Id=id;ParentLevel=parent;ParentRow=parentRow;Light=light;
  font=new(ShellTypographyPolicy.MenuBinding(false,language).Family);boldFont=new(ShellTypographyPolicy.MenuBinding(true,language).Family);smallFont=new(ShellTypographyPolicy.MenuDetailBinding(language).Family);
  Title="HaloBattery tray menu ["+id+"]";Hwnd=WinRT.Interop.WindowNative.GetWindowHandle(this);AppWindow.IsShownInSwitchers=false;
  if(AppWindow.Presenter is OverlappedPresenter presenter){presenter.SetBorderAndTitleBar(false,false);presenter.IsResizable=presenter.IsMaximizable=presenter.IsMinimizable=false;presenter.IsAlwaysOnTop=true;}
  CustomMenuNative.Configure(Hwnd,parent?.Hwnd??0);hitTest=new(Hwnd,()=>targetBounds);backdrop=new(Hwnd,light);SystemBackdrop=backdrop;
  keyboardRoot.Content=canvas;content.Child=keyboardRoot;surface=new(content,light){FadeOnly=parent is not null};
  windowRoot.Children.Add(surface.Root);windowRoot.Children.Add(hintLayer);Content=windowRoot;
  hint.Child=hintText;hintLayer.Children.Add(hint);hintText.FontFamily=smallFont;
  hintDelay=DispatcherQueue.CreateTimer();hintDelay.IsRepeating=false;hintDelay.Interval=TimeSpan.FromMilliseconds(650);hintDelay.Tick+=OnHintDelay;
  foreach(var entry in entries){rows.Add(new(entry));if(entry.DividerAfter&&!entry.IsHeader)rows.Add(new(entry,true));}
  content.Loaded+=OnLoaded;windowRoot.KeyDown+=OnKeyDown;
  canvas.PointerPressed+=OnCanvasPointerPressed;
  canvas.PointerMoved+=OnPointerMoved;canvas.PointerExited+=OnCanvasPointerExited;
  AppWindow.Closing+=OnNativeClosing;settings.ColorValuesChanged+=OnSystemThemeChanged;
  Closed+=OnClosed;ApplyTheme(light);
 }
 private void OnLoaded(object sender,RoutedEventArgs args)=>loaded.TrySetResult();
 private void OnClosed(object sender,WindowEventArgs args){Closed-=OnClosed;closed=true;}
 private void OnHintDelay(DispatcherQueueTimer sender,object args)=>ShowHint();
 internal TrayMenuEntry Entry(int row)=>rows[row].Entry;
 internal int FindRow(string id)=>rows.FindIndex(row=>!row.Divider&&row.Entry.Id==id);
 internal void ReplaceEntries(IReadOnlyList<TrayMenuEntry> entries,bool light)
 {
  // Reuse only the live root, never a hidden pool or an HWND already retiring.
  presentation.Hide();HideHint();surface.PrepareShow();CancelRename(false);SelectedRow=null;ChildRow=null;ReleaseRowHandlers();rows.Clear();
  foreach(var entry in entries){rows.Add(new(entry));if(entry.DividerAfter&&!entry.IsHeader)rows.Add(new(entry,true));}
  ApplyTheme(light);
 }
 private static bool AnimationsEnabled(UISettings settings){try{return settings.AnimationsEnabled;}catch(COMException){return false;}}
 private TextBlock Text(string text,double size,bool bold=false,string? glyphFamily=null)
 {
  var block=new TextBlock{Text=text,FontSize=size,FontFamily=glyphFamily is null?(size<=12?smallFont:bold?boldFont:font):new(glyphFamily),FontWeight=new Windows.UI.Text.FontWeight{Weight=ShellTypographyPolicy.MenuBinding(bold).Weight},Foreground=foreground,TextLineBounds=TextLineBounds.Full,IsHitTestVisible=false};
  block.UseLayoutRounding=true;block.OpticalMarginAlignment=OpticalMarginAlignment.None;Typography.SetStandardLigatures(block,false);return block;
 }
 private Size Measure(string value,double size,bool bold=false,string? glyphFamily=null)
 {var text=Text(value,size,bold,glyphFamily);text.Measure(new(double.PositiveInfinity,double.PositiveInfinity));return text.DesiredSize;}
 private List<string> Wrap(string value,double available,double size,bool bold)
 {
  List<string> result=[];string current="";
  foreach(string original in value.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
  {
   string word=original,candidate=current.Length==0?word:current+" "+word;if(Measure(candidate,size,bold).Width<=available){current=candidate;continue;}
   if(current.Length>0)result.Add(current);
   while(word.Length>1&&Measure(word,size,bold).Width>available)
   {int n=char.IsSurrogatePair(word,0)?2:1;while(n<word.Length){int next=n+(char.IsSurrogatePair(word,n)?2:1);if(Measure(word[..next],size,bold).Width>available)break;n=next;}result.Add(word[..n]);word=word[n..];}
   current=word;
  }
  if(current.Length>0||result.Count==0)result.Add(current);return result;
 }
 private void LayoutRows()
 {
  if(snapshot is null)return;column=rows.Any(r=>r.Entry.IsRadio)?24:6;line=Measure("Ag",13).Height;titleLine=Measure("Ag",13,true).Height;detailLine=Measure("Ag",11).Height;
  double padding=4*2+8+column+10,body=0;
  foreach(var row in rows.Where(row=>!row.Divider&&!row.Entry.IsHeader))body=Math.Max(body,Measure(row.Entry.Label,13).Width+(row.Entry.Children.Count>0?16+Measure("\ue76c",10,false,"Segoe Fluent Icons, Segoe MDL2 Assets").Width:0));
  foreach(var row in rows.Where(row=>row.Entry.IsHeader))body=Math.Max(body,Math.Min(Math.Max(Measure(row.Entry.Label,13,true).Width,Measure(row.Entry.Detail,11).Width),320-padding));
  width=Math.Min(Math.Max(ParentLevel is null?180:96,padding+body),Math.Max(1,snapshot.WorkArea.Width/scale));
  double y=4,rule=1/scale;
  foreach(var row in rows)
  {
   row.Y=y;
   if(row.Divider)row.Height=8+rule;
   else if(row.Entry.IsHeader)
   {
    row.Lines=Wrap(row.Entry.Label,width-padding,13,true).Select(t=>(t,false)).ToList();
    if(row.Entry.Detail.Length>0)row.Lines.AddRange(Wrap(row.Entry.Detail,width-padding,11,false).Select(t=>(t,true)));
    row.Height=8+row.Lines.Sum(t=>t.Detail?detailLine:titleLine)+(row.Lines.Any(t=>t.Detail)&&row.Lines.Count>1?8:0)+8+8+rule;
   }
   else row.Height=1+6+line+6+1;y+=row.Height;
  }
  height=y+4;width=Math.Ceiling(width*scale)/scale;height=Math.Ceiling(height*scale)/scale;content.Width=width;content.Height=height;canvas.Width=width;canvas.Height=height;keyboardRoot.Margin=new(-1/scale);DrawRows();
 }
 private void Add(UIElement element,double x,double y){Canvas.SetLeft(element,x);Canvas.SetTop(element,y);canvas.Children.Add(element);}
 private void Divider(double y)
 {var divider=new Rectangle{Width=Math.Max(0,width-24),Height=1/scale,Fill=surface.BorderBrush,IsHitTestVisible=false};dividers.Add(divider);Add(divider,12,y);}
 private void DrawRows()
 {
  ReleaseRowHandlers();canvas.Children.Clear();dividers.Clear();double left=4+8+column,right=width-4-10;
  foreach(var row in rows)
  {
   row.NameVisuals.Clear();row.Highlight=null;
   if(row.Divider){Divider(row.Y+4);continue;}
   if(row.Entry.IsHeader)
   {
    double y=row.Y+8;bool detailSeen=false;double titleTop=y,titleBottom=y,maxName=0;
    foreach(var (value,detail) in row.Lines)
    {
     if(detail&&!detailSeen){detailSeen=true;if(y>titleTop)y+=8;}
     var block=Text(value,detail?11:13,!detail);block.Foreground=detail?muted:foreground;Add(block,left,y);
     if(!detail){row.NameVisuals.Add(block);maxName=Math.Max(maxName,Measure(value,13,true).Width);titleBottom=y+titleLine;}
     y+=detail?detailLine:titleLine;
    }
    row.NameBox=new(left-4,titleTop-4,Math.Max(0,Math.Min(right,left+maxName)-left)+8,titleBottom-titleTop+8);
    if(row.Entry.Rename is not null)
    {
     var highlight=new Border{Width=row.NameBox.Width,Height=row.NameBox.Height,CornerRadius=new(4),Background=hover,Opacity=0};row.Highlight=highlight;
     // Canvas children are drawn in order; put the hover under the name text.
     Canvas.SetLeft(highlight,row.NameBox.X);Canvas.SetTop(highlight,row.NameBox.Y);canvas.Children.Insert(0,highlight);
     highlight.PointerEntered+=OnNamePointerEntered;
     highlight.PointerExited+=OnNamePointerExited;
     highlight.DoubleTapped+=OnNameDoubleTapped;AutomationProperties.SetName(highlight,row.Entry.Label);AutomationProperties.SetHelpText(highlight,row.Entry.RenameHint);
    }
    Divider(row.Y+row.Height-4-1/scale);continue;
   }
   int index=rows.IndexOf(row);var hit=new Border{Width=width-8,Height=row.Height-2,CornerRadius=new(4),Background=hover,Opacity=0};row.Highlight=hit;
   Add(hit,4,row.Y+1);hit.Tag=index;hit.PointerEntered+=OnRowPointerEntered;hit.PointerReleased+=OnRowPointerReleased;AutomationProperties.SetName(hit,row.Entry.Label);
   var label=Text(row.Entry.Label,13);Add(label,left,row.Y+(row.Height-line)/2);
   if(row.Entry.IsChecked){var check=Text("\ue73e",12,false,"Segoe Fluent Icons, Segoe MDL2 Assets");var size=Measure(check.Text,12,false,"Segoe Fluent Icons, Segoe MDL2 Assets");Add(check,12+12-size.Width/2,row.Y+(row.Height-size.Height)/2);}
   if(row.Entry.Children.Count>0){var chevron=Text("\ue76c",10,false,"Segoe Fluent Icons, Segoe MDL2 Assets");var size=Measure(chevron.Text,10,false,"Segoe Fluent Icons, Segoe MDL2 Assets");chevron.Foreground=muted;Add(chevron,right-size.Width,row.Y+(row.Height-size.Height)/2);}
  }
  UpdateHighlight();
 }
 private void ReleaseRowHandlers()
 {
  // Revoke native XAML event edges before losing the old row references.
  foreach(var row in rows)
  {
   if(row.Highlight is not {} hit)continue;
   if(row.Entry.IsHeader){hit.PointerEntered-=OnNamePointerEntered;hit.PointerExited-=OnNamePointerExited;hit.DoubleTapped-=OnNameDoubleTapped;}
   else{hit.PointerEntered-=OnRowPointerEntered;hit.PointerReleased-=OnRowPointerReleased;}
   hit.Tag=null;
  }
 }
 private void OnCanvasPointerPressed(object sender,PointerRoutedEventArgs args)
 {if(IsEditing&&field is not null){var point=args.GetCurrentPoint(canvas).Position;var bounds=new Rect(Canvas.GetLeft(field),Canvas.GetTop(field),field.Width,field.Height);if(!bounds.Contains(point))CancelRename();}}
 private void OnCanvasPointerExited(object sender,PointerRoutedEventArgs args)
 {if(!IsEditing&&!retiring&&!closed){controller.PointerActivity();if(!PointerIsOverName())HideHint();}}
 private void OnNamePointerEntered(object sender,PointerRoutedEventArgs args)
 {if(!IsEditing&&!retiring&&!closed){controller.PointerActivity();if(PointerIsOverName())hintDelay.Start();}}
 private void OnNamePointerExited(object sender,PointerRoutedEventArgs args)
 {if(retiring||closed)return;controller.PointerActivity();if(!PointerIsOverName())HideHint();}
 private void OnNameDoubleTapped(object sender,DoubleTappedRoutedEventArgs args){args.Handled=true;BeginRename();}
 private void OnRowPointerEntered(object sender,PointerRoutedEventArgs args){if(!retiring&&!closed)controller.PointerActivity();}
 private void OnRowPointerReleased(object sender,PointerRoutedEventArgs args)
 {args.Handled=true;if(sender is Border {Tag:int index})controller.Activate(this,index,false);}
 private void OnPointerMoved(object sender,PointerRoutedEventArgs args){if(!retiring&&!closed)controller.PointerActivity();}
 private Point ScreenToCanvas(int x,int y)
 {
  if(canvas.XamlRoot is null||canvas.ActualWidth<=0)return new((x-targetBounds.X)/scale,(y-targetBounds.Y)/scale);
  var window=CustomMenuNative.Bounds(Hwnd);double actual=canvas.XamlRoot.RasterizationScale;var origin=canvas.TransformToVisual(windowRoot).TransformPoint(new(0,0));
  return new((x-window.X)/actual-origin.X,(y-window.Y)/actual-origin.Y);
 }
 internal int? HitRowAtScreen(int x,int y)
 {
  var point=ScreenToCanvas(x,y);
  for(int i=0;i<rows.Count;i++)if(rows[i].Selectable&&point.X>=4&&point.X<width-4&&point.Y>=rows[i].Y&&point.Y<rows[i].Y+rows[i].Height)
   return !rows[i].Entry.IsHeader||rows[i].NameBox.Contains(point)?i:null;
  return null;
 }
 private bool PointerIsOverName()
 {
  if(retiring||closed||IsEditing||!CustomMenuNative.GetCursorPos(out var point)||HitRowAtScreen(point.X,point.Y)is not {} index)return false;
  return rows[index].Entry.IsHeader&&rows[index].Entry.Rename is not null&&controller.PointerIsAtRow(this,index);
 }
 internal CustomMenuPointerTarget[] PointerTargets()
 {
  double actual=canvas.XamlRoot?.RasterizationScale??scale;var window=CustomMenuNative.Bounds(Hwnd);
  Point origin=canvas.XamlRoot is not null&&canvas.ActualWidth>0?canvas.TransformToVisual(windowRoot).TransformPoint(new(0,0)):new((targetBounds.X-window.X)/actual,(targetBounds.Y-window.Y)/actual);
  return rows.Where(row=>row.Selectable).Select(row=>
  {
   var bounds=row.Entry.IsHeader?row.NameBox:new Rect(4,row.Y,width-8,row.Height);
   int left=window.X+(int)Math.Round((origin.X+bounds.X)*actual),top=window.Y+(int)Math.Round((origin.Y+bounds.Y)*actual);
   int right=window.X+(int)Math.Round((origin.X+bounds.Right)*actual),bottom=window.Y+(int)Math.Round((origin.Y+bounds.Bottom)*actual);
   return new CustomMenuPointerTarget(Id,row.Entry.Id,Hwnd,new(left,top,right-left,bottom-top),row.Entry.Children.Count>0);
  }).ToArray();
 }
 internal void Select(int? row,bool keyboard)
 {if(SelectedRow!=row)HideHint();SelectedRow=row;UpdateHighlight();if(keyboard)keyboardRoot.Focus(FocusState.Programmatic);}
 internal void MoveSelection(int delta)
 {
  int[] selectable=rows.Select((r,i)=>(r,i)).Where(pair=>pair.r.Selectable).Select(pair=>pair.i).ToArray();if(selectable.Length==0)return;
  int current=Array.IndexOf(selectable,SelectedRow??ChildRow??-1),next=current<0?(delta>0?0:selectable.Length-1):(current+delta+selectable.Length)%selectable.Length;Select(selectable[next],true);
 }
 internal void UpdateHighlight()
 {int? index=SelectedRow??ChildRow;for(int i=0;i<rows.Count;i++)if(rows[i].Highlight is {} highlight)highlight.Opacity=!IsEditing&&index==i?1:0;}
 private void OnKeyDown(object sender,KeyRoutedEventArgs args)
 {
  if(IsEditing)return;
  if(args.Key is VirtualKey.Up or VirtualKey.Down or VirtualKey.Left or VirtualKey.Right or VirtualKey.Enter or VirtualKey.Space or VirtualKey.Escape or VirtualKey.F2){args.Handled=true;controller.Key(this,args.Key);}
 }
 internal async Task ShowLevelAsync(TrayShellSnapshot geometry,CustomTrayMenuWindow? parent,bool activateRoot=true)
 {
  if(retiring||closed)return;long token=presentation.Begin();
  snapshot=geometry;scale=geometry.Scale;surface.SetScale(scale);LayoutRows();surface.MotionOffset=geometry.Edge switch{TrayTaskbarEdge.Left=>new(-36,0,0),TrayTaskbarEdge.Right=>new(36,0,0),TrayTaskbarEdge.Top=>new(0,-36,0),_=>new(0,36,0)};
  surface.PrepareShow();Position(parent);AppWindow.Show(false); // Load under cloak without a temporary activation/deactivation bounce.
  try{await loaded.Task.WaitAsync(TimeSpan.FromSeconds(2));}catch when(!presentation.IsCurrent(token)){return;}
  if(!presentation.IsCurrent(token))return;
  // Wait for the loaded backdrop connection and mask setup on the same dispatcher.
  var ready=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);if(!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,()=>ready.TrySetResult()))throw new InvalidOperationException("Menu dispatcher stopped before presentation.");await ready.Task;
  if(!presentation.IsCurrent(token))return;
  double actual=content.XamlRoot?.RasterizationScale??scale;if(Math.Abs(actual-scale)>.001){scale=actual;surface.SetScale(scale);LayoutRows();Position(parent);}
  backdrop.UpdateTheme(Light);backdrop.Reveal();controller.Restack();
  if(parent is null&&activateRoot){Activate();CustomMenuNative.SetForegroundWindow(Hwnd);keyboardRoot.Focus(FocusState.Programmatic);}
  controller.ActivationObserved();controller.Restack();bool completed=await surface.AnimateAsync(true,AnimationsEnabled(settings));
  if(!completed||!presentation.IsCurrent(token))return;
 }
 private void Position(CustomTrayMenuWindow? parent)
 {
  if(snapshot is null||geometryBusy||closed)return;geometryBusy=true;
  try
  {
   int w=(int)Math.Ceiling(width*scale),h=(int)Math.Ceiling(height*scale);
   if(parent is null)
   {var placement=TrayShellGeometry.Place(snapshot,w,h);targetBounds=new(placement.X,placement.Y,placement.Width,placement.Height);}
   else
   {
    var p=parent.VisibleBounds;int overlap=(int)Math.Round(2*scale),rise=(int)Math.Round(5*scale);int x=p.X+p.Width-overlap;
    if(x+w>snapshot.WorkArea.X+snapshot.WorkArea.Width)x=p.X-w+overlap;
    int y=p.Y+(int)Math.Round((parent.rows[ParentRow].Y+1)*scale)-rise;
    x=Clamp(x,snapshot.WorkArea.X,snapshot.WorkArea.X+snapshot.WorkArea.Width-w);y=Clamp(y,snapshot.WorkArea.Y,snapshot.WorkArea.Y+snapshot.WorkArea.Height-h);targetBounds=new(x,y,w,h);
   }
   var padding=surface.Padding;int left=(int)Math.Round(padding.Left*scale),top=(int)Math.Round(padding.Top*scale),right=(int)Math.Round(padding.Right*scale),bottom=(int)Math.Round(padding.Bottom*scale);
   AppWindow.MoveAndResize(new(targetBounds.X-left,targetBounds.Y-top,targetBounds.Width+left+right,targetBounds.Height+top+bottom));
   surface.SetWorkAreaClip(CustomMenuNative.Bounds(Hwnd),snapshot.WorkArea,scale,Hwnd);
  }
  finally{geometryBusy=false;}
 }
 private static int Clamp(int value,int lo,int hi)=>hi>=lo?Math.Clamp(value,lo,hi):lo;
 internal void ApplyTheme(bool light)
 {
  Light=light;surface.UpdateTheme(light);backdrop.UpdateTheme(light);foreground.Color=light?Color.FromArgb(255,26,26,26):Color.FromArgb(255,242,242,242);
  muted.Color=light?Color.FromArgb(255,102,102,102):Color.FromArgb(255,183,183,183);hover.Color=light?Color.FromArgb(18,0,0,0):Color.FromArgb(26,255,255,255);
  int tint=light?243:32,value=light?0:255,a=light?18:26;byte solid=(byte)Math.Round(value*(a/255d)+tint*(1-a/255d));editorSurface.Color=Color.FromArgb(255,solid,solid,solid);
  hint.Background=Application.Current.Resources.TryGetValue("ToolTipBackgroundBrush",out var bg)?bg as Brush:editorSurface;
  hint.BorderBrush=surface.BorderBrush;hint.BorderThickness=new(1/scale);hintText.Foreground=foreground;
 }
 private void OnSystemThemeChanged(UISettings sender,object args)=>DispatcherQueue.TryEnqueue(()=>
 {if(!retiring&&!closed){var background=settings.GetColorValue(UIColorType.Background);ApplyTheme(background.R*.299+background.G*.587+background.B*.114>=128);}});
 private void ShowHint()
 {
  if(retiring||closed||IsEditing||SelectedRow is not {} index||!rows[index].Entry.IsHeader||rows[index].Entry.RenameHint.Length==0)return;
  hintVisual=ElementCompositionPreview.GetElementVisual(hint);hintVisual.Opacity=0;hint.Visibility=Visibility.Visible;
  hintText.Text=rows[index].Entry.RenameHint;hint.MaxWidth=Math.Min(320,width);hint.Measure(new(Math.Min(320,width),double.PositiveInfinity));
  var box=rows[index].NameBox;double x=surface.Padding.Left+box.X+(box.Width-hint.DesiredSize.Width)/2,y=surface.Padding.Top+box.Y-6-hint.DesiredSize.Height;
  Canvas.SetLeft(hint,Math.Max(0,Math.Min(x,width+surface.Padding.Left+surface.Padding.Right-hint.DesiredSize.Width)));Canvas.SetTop(hint,Math.Max(0,y));hint.Visibility=Visibility.Visible;
  hintVisual=ElementCompositionPreview.GetElementVisual(hint);hintVisual.Opacity=0;hintAnimation?.Dispose();hintAnimation=hintVisual.Compositor.CreateScalarKeyFrameAnimation();hintAnimation.Duration=TimeSpan.FromMilliseconds(120);
  var easing=hintVisual.Compositor.CreateCubicBezierEasingFunction(new(1f/3,0),new(2f/3,1));hintAnimation.InsertKeyFrame(0,0);hintAnimation.InsertKeyFrame(1,1,easing);easing.Dispose();hintVisual.StartAnimation("Opacity",hintAnimation);
 }
 private void HideHint(){hintDelay.Stop();hintVisual?.StopAnimation("Opacity");hintAnimation?.Dispose();hintAnimation=null;hint.Visibility=Visibility.Collapsed;}
 internal void BeginRename()
 {
  if(IsEditing||retiring||closed)return;var row=rows.FirstOrDefault(r=>r.Entry.IsHeader&&r.Entry.Rename is not null);if(row is null)return;
  controller.BeforeRename(this);HideHint();var box=row.NameBox;double fieldWidth=Math.Max(20,width-box.X-10);editingRow=row;
  field=new Border{Width=fieldWidth,Height=titleLine+8,CornerRadius=new(6),BorderBrush=surface.BorderBrush,BorderThickness=new(1/scale),Background=editorSurface};
  var inner=new Canvas();field.Child=inner;editor=new TextBox{Width=Math.Max(1,fieldWidth-8),Height=titleLine,MinWidth=0,MinHeight=0,Padding=new(0),BorderThickness=new(0),FontFamily=boldFont,FontSize=13,FontWeight=new Windows.UI.Text.FontWeight{Weight=ShellTypographyPolicy.MenuBinding(true).Weight},Foreground=foreground,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent),TextWrapping=TextWrapping.NoWrap,VerticalContentAlignment=VerticalAlignment.Center,Text=row.Entry.Label};
  Canvas.SetLeft(editor,4-1/scale);Canvas.SetTop(editor,4-1/scale);inner.Children.Add(editor);Add(field,box.X,box.Y);
  foreach(var name in row.NameVisuals)name.Visibility=Visibility.Collapsed;editor.KeyDown+=OnEditorKey;
  UpdateHighlight();editor.Focus(FocusState.Programmatic);editor.SelectAll();
 }
 private void OnEditorKey(object sender,KeyRoutedEventArgs args)
 {if(args.Key==VirtualKey.Enter){args.Handled=true;CommitRename(editor?.Text??"");}else if(args.Key==VirtualKey.Escape){args.Handled=true;CancelRename();}}
 internal void CommitRename(string value)
 {
  if(editor is null||editingRow is null)return;var row=editingRow;
  if(!TrayMenuModel.TryNormalizeName(value,out string normalized)||!controller.Rename(row.Entry,normalized)){editor.Focus(FocusState.Programmatic);return;}
  row.Entry=row.Entry with{Label=normalized};CancelRename();LayoutRows();Position(ParentLevel);controller.Restack();
 }
 internal void CancelRename(bool focus=true)
 {
  if(editor is null)return;editor.KeyDown-=OnEditorKey;editor=null;if(field is not null)canvas.Children.Remove(field);field=null;
  if(editingRow is {} row)foreach(var name in row.NameVisuals)name.Visibility=Visibility.Visible;editingRow=null;UpdateHighlight();if(focus)keyboardRoot.Focus(FocusState.Programmatic);
 }
 internal async Task WaitForRenameFocusAsync()
 {
  var watch=System.Diagnostics.Stopwatch.StartNew();while(watch.Elapsed<TimeSpan.FromSeconds(1)){if(RenameHasFocus)return;await Task.Delay(10);}throw new InvalidOperationException("Inline rename TextBox did not receive focus.");
 }
 internal void HideImmediately()
 {
  if(closed)return;presentation.Hide();HideHint();surface.ResetHidden();_ = surface.AnimateAsync(false,false);HideWithoutActivation();
 }
 private void HideWithoutActivation()
 {
  // Hide only this transient HWND. AppWindow.Hide can restore an older foreground window.
  if(!SetWindowPos(Hwnd,0,0,0,0,0,0x0297)&&CustomMenuNative.IsWindowVisible(Hwnd))
   throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),"Could not hide tray menu without activation.");
 }
 [DllImport("user32.dll",SetLastError=true)]
 [return:MarshalAs(UnmanagedType.Bool)]
 private static extern bool SetWindowPos(nint hwnd,nint insertAfter,int x,int y,int width,int height,uint flags);
 internal Task RetireAsync(bool animate)
 {
  if(retirement is not null)return retirement;if(closed)return Task.CompletedTask;log($"Menu retire level={Id} animate={animate}");retiring=true;presentation.Retire();
  // Stop alone leaves the native timer retaining this managed Window delegate.
  // Break that COM/event cycle before detaching its XAML tree.
  hintDelay.Stop();hintDelay.Tick-=OnHintDelay;CancelRename(false);HideHint();
  // Retire logically now, but retain the whole material/outline/shadow graph
  // until its shared close animation finishes. Repeated retirement only joins.
  var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);retirement=done.Task;
  Task closing=Task.CompletedTask;
  try
  {
   if(animate&&backdrop.IsRevealed)closing=surface.AnimateAsync(false,AnimationsEnabled(settings));
   if(!animate)HideImmediately();
  }
  catch(Exception error){log("menu close animation start error "+error);}
  async void Finish()
  {
   try
   {
    try{await closing;}catch(Exception error){log("menu close animation completion error "+error);}
    if(closed){done.TrySetResult();return;}
    // Native owner hide must not truncate a child's slightly later exit.
    await controller.DescendantsRetiredAsync(this);HideImmediately();
    controller.RecordRetirement(DiagnosticSnapshot()); // After the close batch, before any owned visual/backdrop release.
    settings.ColorValuesChanged-=OnSystemThemeChanged;
    content.Loaded-=OnLoaded;windowRoot.KeyDown-=OnKeyDown;ReleaseRowHandlers();
    canvas.PointerPressed-=OnCanvasPointerPressed;canvas.PointerMoved-=OnPointerMoved;canvas.PointerExited-=OnCanvasPointerExited;
    // Retire owned ContentExternalBackdropLink on its UI thread before native Close.
    surface.Dispose();SystemBackdrop=null;windowRoot.Children.Clear();Content=null;
    // Owned native HWNDs are destroyed by their owner: every descendant must
    // retire its UI-thread backdrop and close before this native owner closes.
    hitTest.Dispose();AppWindow.Closing-=OnNativeClosing;nativeCloseAllowed=true;base.Close();
    canvas.Children.Clear();rows.Clear();dividers.Clear();keyboardRoot.Content=null;content.Child=null;done.TrySetResult();
   }
   catch(Exception error){log("custom menu retirement error "+error);done.TrySetException(error);}
  }
  if(!DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low,Finish))done.TrySetException(new InvalidOperationException("Menu dispatcher stopped before retirement."));return retirement;
 }
 private void OnNativeClosing(AppWindow sender,AppWindowClosingEventArgs args)
 {if(nativeCloseAllowed||closed)return;args.Cancel=true;controller.RequestDismiss();}
}
