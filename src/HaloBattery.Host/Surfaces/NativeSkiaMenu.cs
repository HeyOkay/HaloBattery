using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using HaloBattery.Core.Presentation;
using HaloBattery.Tray.Shell;
using SkiaSharp;

namespace HaloBattery.Host.Surfaces;

/// <summary>Custom software HWND menus. The model callbacks remain the sole
/// command/config authority; no native menu or standard edit control is used.</summary>
internal sealed class NativeSkiaMenu : IDisposable
{
    private readonly Action<Action> post;private readonly Action<string> log;
    private readonly List<Level> levels=[];private readonly HashSet<Level> owned=[];
    private NativeSurfaceDismiss? dismiss;private bool disposed,closing,geometryBusy;private readonly NativeMenuHoverState hover=new();
    private TrayAnchor anchor=new(0,0,1,1);private NativeSurfaceInterop.RECT work;private TrayTaskbarEdge edge;private long showStart;private int shows,reuses;private double layoutMs,layoutShapingMs;
    private NativeSurfaceInterop.POINT? pointerForQa;
    private (string Level,string Entry)? pointerTargetForQa;
    internal string Language {get;set;}="en";
    internal bool NextShowIsNonActivatingResourceProbe {get;set;}
    internal Func<int,int,bool>? ContextAnchor {get;init;}
    public bool IsVisible=>!closing&&levels.Count>0;
    internal bool IsOpen=>IsVisible;public event Action? Changed;public event Action? Hidden;
    internal NativeSkiaMenu(Action<Action> post,Action<string>? log=null){this.post=post;this.log=log??(_=>{});}
    internal void Show(TrayAnchor anchor,IReadOnlyList<TrayMenuEntry> entries,bool light,bool fromWidget=false)
    {
        ObjectDisposedException.ThrowIf(disposed,this);showStart=Stopwatch.GetTimestamp();++shows;bool activate=!NextShowIsNonActivatingResourceProbe;NextShowIsNonActivatingResourceProbe=false;
        this.anchor=anchor;int cx=anchor.Left+(anchor.Right-anchor.Left)/2,cy=anchor.Top+(anchor.Bottom-anchor.Top)/2;
        work=NativeSurfaceInterop.WorkArea(cx,cy);edge=NativeSurfaceInterop.TaskbarEdge(cx,cy);float scale=NativeSurfaceInterop.DpiAt(cx,cy)/96f;
        bool reuse=IsVisible;if(reuse)++reuses;CancelHover();dismiss?.Dispose();dismiss=null;
        if(reuse)CloseDescendants(levels[0],false);else
        {
            // DestroyWindow also destroys owned popups. Detach first so a root
            // finishing/replaced before a child's final timer cannot orphan its
            // managed surface and DIB resources.
            foreach(var old in owned)if(old.Handle!=0)NativeSurfaceInterop.SetWindowLongPtrW(old.Handle,-8,0);
            foreach(var old in owned.ToArray())old.Dispose();owned.Clear();levels.Clear();
        }
        closing=false;Level root;long layoutStart=Stopwatch.GetTimestamp();double layoutShapeStart=NativeSurfaceText.TotalShapeMilliseconds;
        if(reuse){root=levels[0];root.Replace(entries,scale,work.Width/scale);}else {root=Create("root",entries,scale,work.Width/scale);levels.Add(root);}
        layoutMs=Stopwatch.GetElapsedTime(layoutStart).TotalMilliseconds;layoutShapingMs=NativeSurfaceText.TotalShapeMilliseconds-layoutShapeStart;
        root.FromWidget=fromWidget;
        var position=NativeMenuGeometry.Root(anchor,work,root.Width,root.Height,scale,edge);root.SetMotionDirection(edge);root.SetWorkArea(work);root.ShowAt(position.Left,position.Top,position.Width,position.Height,light);
        dismiss=new NativeSurfaceDismiss(post,hwnd=>owned.Any(level=>level.OwnsWindow(hwnd)),(x,y)=>levels.Any(level=>level.ContainsVisualPoint(x,y)),()=>Hide(),ContextAnchor);
        if(activate){NativeSurfaceInterop.SetForegroundWindow(root.Handle);NativeSurfaceInterop.SetFocus(root.Handle);}
        Restack();Changed?.Invoke();
    }
    internal Task ShowAsync(TrayAnchor anchor,IReadOnlyList<TrayMenuEntry> entries,bool light,int[]? taskbar=null){Show(anchor,entries,light);return Task.CompletedTask;}
    internal void Hide(bool animated=true)
    {
        if(closing||levels.Count==0)return;closing=true;CancelHover();dismiss?.Dispose();dismiss=null;
        var outgoing=levels.ToArray();levels.Clear();
        foreach(var level in outgoing)if(level.Handle!=0)NativeSurfaceInterop.SetWindowLongPtrW(level.Handle,-8,0);
        NativeSkiaSurface.RestackLiveSurfaces();
        foreach(var level in outgoing.Reverse())level.Hide(animated);
        Changed?.Invoke();Hidden?.Invoke();
    }
    internal Task HideAsync(){Hide();return Task.CompletedTask;}
    internal void UpdateTheme(bool light){foreach(var level in levels){level.ApplyTheme(light);level.UpdateHintTheme(light);}Changed?.Invoke();}
    private Level Create(string id,IReadOnlyList<TrayMenuEntry> entries,float scale,float maxWidth)
    {
        var level=new Level(this,id,entries,scale,maxWidth,post);owned.Add(level);
        level.Hidden+=()=>{owned.Remove(level);level.Dispose();};return level;
    }
    private void Restack()=>NativeSkiaSurface.RestackLiveSurfaces();
    private void CancelHover(){foreach(var level in owned)level.CancelHoverTimer();hover.Cancel();}
    private void Schedule(Level source,int? row,Action action,NativeMenuHoverKind purpose=NativeMenuHoverKind.Open)
    {
        if(hover.Matches(source,row,purpose))return;CancelHover();hover.Schedule(source,row,action,purpose);source.BeginHoverTimer();
    }
    private void FireHover(Level level)
    {
        if(!hover.IsScheduledFor(level))return;
        if(hover.RemainingMs>0){level.BeginHoverTimer((uint)hover.RemainingMs);return;}
        var action=hover.Take(level);CancelHover();if(IsVisible)action?.Invoke();
    }
    private bool TryReadPointer(out NativeSurfaceInterop.POINT point)
    {
        if(pointerTargetForQa is {} target&&levels.FirstOrDefault(level=>level.Id==target.Level) is {} selected&&selected.TryTargetPoint(target.Entry,false,out point,out _))return true;
        if(pointerForQa is {} logical){point=logical;return true;}return NativeSurfaceInterop.GetCursorPos(out point);
    }
    private Level? PointerWindow(int x,int y)=>levels.LastOrDefault(level=>level.ContainsVisualPoint(x,y));
    private void PointerActivity(){if(TryReadPointer(out var point))TrackPointer(point.X,point.Y);}
    private void TrackPointer(int x,int y)
    {
        if(!IsVisible||levels.Any(candidate=>candidate.Editing))return;
        var level=PointerWindow(x,y);int? depth=level is null?null:levels.IndexOf(level),row=null;
        if(level is not null){var rect=NativeSurfaceInterop.Bounds(level.Handle);row=level.Hit((x-rect.Left)/level.Scale,(y-rect.Top)/level.Scale);}
        var plan=NativeMenuPointerPolicy.Evaluate(levels.Count,depth,row,level?.ChildRow,row is {} index&&level!.Entries[index].Children.Count>0);
        foreach(var other in levels)if(other!=level)other.Select(null);level?.Select(row);
        if(plan.ImmediateCloseDepth is {} immediate)CloseDescendants(levels[immediate],false);
        switch(plan.Delay)
        {
            case NativeMenuHoverKind.Open:
                int openingRow=row!.Value;var opening=level!;
                Schedule(opening,openingRow,()=>{if(PointerAt(opening,openingRow))OpenChild(opening,openingRow,false);});break;
            case NativeMenuHoverKind.Close:
                var closingLevel=level!;
                Schedule(closingLevel,null,()=>{if(PointerAllowsCloseAfter(closingLevel))CloseDescendants(closingLevel,true);},NativeMenuHoverKind.Close);break;
            case NativeMenuHoverKind.DeepClose:
                var source=level!;int opener=row!.Value;var child=levels[plan.DelayedCloseDepth!.Value];
                Schedule(source,opener,()=>{if(levels.Contains(child)&&PointerAt(source,opener))CloseDescendants(child,true);},NativeMenuHoverKind.DeepClose);break;
            case NativeMenuHoverKind.Outside:
                var root=levels[0];
                Schedule(root,null,()=>{if(TryReadPointer(out var latest)&&PointerWindow(latest.X,latest.Y)is null)CloseDescendants(root,true);},NativeMenuHoverKind.Outside);break;
            default:CancelHover();break;
        }
    }
    private bool PointerAt(Level level,int row)
    {if(!TryReadPointer(out var point)||PointerWindow(point.X,point.Y)!=level)return false;var rect=NativeSurfaceInterop.Bounds(level.Handle);return level.Hit((point.X-rect.Left)/level.Scale,(point.Y-rect.Top)/level.Scale)==row;}
    private bool PointerAllowsCloseAfter(Level level)
    {
        if(!IsVisible||!levels.Contains(level)||!TryReadPointer(out var point))return false;var hit=PointerWindow(point.X,point.Y);
        if(hit is null)return true;if(hit!=level)return false;var rect=NativeSurfaceInterop.Bounds(level.Handle);
        return level.ChildRow is null||level.Hit((point.X-rect.Left)/level.Scale,(point.Y-rect.Top)/level.Scale)!=level.ChildRow;
    }
    private void OpenChild(Level parent,int row,bool keyboard)
    {
        CancelHover();int depth=levels.IndexOf(parent);if(depth<0||!IsVisible||depth>=2)return;
        parent.EnsureRowVisible(row);
        if(parent.ChildRow==row&&depth+1<levels.Count)return;
        CloseDescendants(parent,false);var entry=parent.Entries[row];if(entry.Children.Count==0)return;
        var child=Create(entry.Id,entry.Children,parent.Scale,work.Width/parent.Scale);parent.ChildRow=row;parent.Refresh();levels.Add(child);
        var p=NativeSurfaceInterop.Bounds(parent.Handle);var bounds=NativeMenuGeometry.Child(p,work,parent.RowTop(row),child.Width,child.Height,parent.Scale);
        child.SetMotionDirection(edge);child.SetWorkArea(work);child.ShowAt(bounds.Left,bounds.Top,bounds.Width,bounds.Height,parent.Light,true);NativeSurfaceInterop.SetWindowLongPtrW(child.Handle,-8,parent.Handle);
        if(keyboard)child.MoveSelection(1);Restack();Changed?.Invoke();
    }
    private void CloseDescendants(Level parent,bool animate)
    {
        int depth=levels.IndexOf(parent);if(depth<0)return;
        for(int i=levels.Count-1;i>depth;i--){var child=levels[i];levels.RemoveAt(i);NativeSurfaceInterop.SetWindowLongPtrW(child.Handle,-8,0);child.Hide(animate);}
        parent.ChildRow=null;parent.Refresh();Restack();
    }
    private void Activate(Level level,int index,bool keyboard)
    {
        if(!IsVisible||!levels.Contains(level))return;CancelHover();var entry=level.Entries[index];
        if(entry.IsHeader){if(keyboard)level.BeginRename(index);return;}
        if(entry.Children.Count>0){OpenChild(level,index,keyboard);return;}
        Hide();try{entry.Invoke?.Invoke();}catch(Exception error){log("native menu command "+entry.Id+": "+error);}
    }
    private void Key(Level source,uint key)
    {
        if(!IsVisible||source.Editing)return;CancelHover();var level=levels[^1];int depth=levels.Count-1;
        switch(key)
        {
            case 0x28:level.MoveSelection(1);break;case 0x26:level.MoveSelection(-1);break;
            case 0x24:level.SelectBoundary(false);break;case 0x23:level.SelectBoundary(true);break;
            case 0x21:level.MovePage(-1);break;case 0x22:level.MovePage(1);break;
            case 0x27:if(level.Selected is {} row)OpenChild(level,row,true);break;
            case 0x25:case 0x1b:if(depth>0){var parent=levels[depth-1];int? selected=parent.ChildRow;CloseDescendants(parent,true);parent.Select(selected);}else if(key==0x1b)Hide();break;
            case 0x71:if(level.Selected is {} header&&level.Entries[header].IsHeader)level.BeginRename(header);break;
            case 0x0d:case 0x20:if(level.Selected is {} index)Activate(level,index,true);break;
        }
    }
    private void BeforeRename(Level level){CancelHover();CloseDescendants(level,false);foreach(var other in levels)if(other!=level)other.CancelRename();}
    private void Reposition(Level level)
    {
        int depth=levels.IndexOf(level);if(depth<0)return;
        var rect=depth==0?NativeMenuGeometry.Root(anchor,work,level.Width,level.Height,level.LayoutScale,edge):NativeMenuGeometry.Child(NativeSurfaceInterop.Bounds(levels[depth-1].Handle),work,levels[depth-1].RowTop(levels[depth-1].ChildRow??0),level.Width,level.Height,level.LayoutScale);
        level.SetMotionDirection(edge);level.SetWorkArea(work);level.MoveAt(rect);Restack();
    }
    private void RelayoutForDpi()
    {
        if(geometryBusy||!IsVisible)return;geometryBusy=true;
        try
        {
            CancelHover();int x=anchor.Left+(anchor.Right-anchor.Left)/2,y=anchor.Top+(anchor.Bottom-anchor.Top)/2;
            work=NativeSurfaceInterop.WorkArea(x,y);edge=NativeSurfaceInterop.TaskbarEdge(x,y);float scale=NativeSurfaceInterop.DpiAt(x,y)/96f;
            foreach(var level in levels){level.Relayout(scale,work.Width/scale);Reposition(level);}
        }
        finally{geometryBusy=false;}
    }
    // QA calls use the actual menu state machine, without sending OS input.
    internal bool Select(string levelId,string entryId){var level=levels.FirstOrDefault(candidate=>candidate.Id==levelId);int index=level?.Find(entryId)??-1;if(level is null||index<0)return false;level.Select(index,true);return true;}
    internal bool Open(string levelId,string entryId){var level=levels.FirstOrDefault(candidate=>candidate.Id==levelId);int index=level?.Find(entryId)??-1;if(level is null||index<0||level.Entries[index].Children.Count==0)return false;OpenChild(level,index,false);return true;}
    internal bool Invoke(string levelId,string entryId){var level=levels.FirstOrDefault(candidate=>candidate.Id==levelId);int index=level?.Find(entryId)??-1;if(level is null||index<0)return false;Activate(level,index,false);return true;}
    internal bool Rename(string value){var level=levels.FirstOrDefault();var entry=level?.Entries.FirstOrDefault(item=>item.IsHeader&&item.Rename is not null);return entry?.Rename?.Invoke(value)==true;}
    internal bool BeginRename(string levelId="root",string entryId="header")
    {var level=levels.FirstOrDefault(candidate=>candidate.Id==levelId);int index=level?.Find(entryId)??-1;if(level is null||index<0||level.Entries[index].Rename is null)return false;level.BeginRename(index,false);return true;}
    internal bool Key(uint key){if(!IsVisible)return false;levels[^1].HandleKey(key);return true;}
    internal bool Text(string text){var level=levels.FirstOrDefault(candidate=>candidate.Editing);if(level is null)return false;level.HandleText(text);return true;}
    internal void PointerForQa(int? x,int? y)
    {
        if(x.HasValue!=y.HasValue)throw new ArgumentException("Supply both pointer coordinates or clear both.");
        // The authenticated QA endpoint owns admission. This changes only the
        // logical position read by hover; no OS pointer/focus/input operation.
        pointerTargetForQa=null;pointerForQa=x is {} horizontal&&y is {} vertical?new(horizontal,vertical):null;PointerActivity();
    }
    internal void SetPointerForQaCoordinates(int? x,int? y)=>PointerForQa(x,y);
    internal bool PointerForQaTarget(string levelId,string? entryId=null)
    {
        var level=levels.FirstOrDefault(candidate=>candidate.Id==levelId);
        if(level is null||!level.TryTargetPoint(entryId,true,out var point,out string resolved))return false;
        pointerTargetForQa=(levelId,resolved);pointerForQa=point;PointerActivity();return true;
    }
    internal void ReconcilePointerForQa()=>PointerActivity();
    internal void ArmHintForCursorProbe()
    {
        var root=levels.FirstOrDefault();if(root is null)return;
        root.ArmHintForCursorProbe();
    }
    internal JsonArray ProbeCursors()=>new(levels.Select(level=>(JsonNode)new JsonObject{["Level"]=level.Id,["Cursors"]=level.ProbeCursors(),["Hint"]=level.ProbeHintCursor()}).ToArray());
    internal JsonObject Diagnostics()=>new()
    {
        ["implementation"]="software-skia-harfbuzz",["visible"]=IsVisible,["ownedWindows"]=owned.Sum(level=>level.WindowsBottomToTop.Length),["ownedSurfaces"]=owned.Count,["shadowWindows"]=owned.Count(level=>level.ShadowHandle!=0),["backdropWindows"]=owned.Count(level=>level.BackdropHandle!=0),["hoverDelayMs"]=200,
        ["syntheticPointer"]=pointerForQa.HasValue,["syntheticTarget"]=pointerTargetForQa is {} target?target.Level+":"+target.Entry:null,["hoverKind"]=hover.Kind?.ToString(),["hoverRemainingMs"]=hover.Kind.HasValue?hover.RemainingMs:null,
        ["shows"]=shows,["liveReuses"]=reuses,["firstFrameMs"]=levels.FirstOrDefault() is {} root&&root.FirstFrameTicks>=showStart?Stopwatch.GetElapsedTime(showStart,root.FirstFrameTicks).TotalMilliseconds:null,
        ["layoutMs"]=layoutMs,["layoutShapingMs"]=layoutShapingMs,
        ["font"]="Segoe UI Variable Text",["fontSize"]=13,["headerWeight"]=600,["itemWeight"]=400,["detailFont"]="Segoe UI Variable Small",["detailSize"]=11,
        ["levels"]=new JsonArray(levels.Select(level=>(JsonNode?)level.Diagnostics()).ToArray()),
        ["recentTransitions"]=NativeSkiaSurface.RecentTransitionsDiagnostics(),
    };
    public void Dispose(){if(disposed)return;Hide(false);disposed=true;pointerForQa=null;pointerTargetForQa=null;dismiss?.Dispose();foreach(var level in owned.ToArray())level.Dispose();owned.Clear();levels.Clear();}

    private sealed class Level : NativeSkiaSurface
    {
        private readonly NativeSkiaMenu owner;internal string Id {get;}
        private readonly Action<Action> post;private NativeMenuHint? hint;private int? hintRow;private long hintDue;
        internal IReadOnlyList<TrayMenuEntry> Entries {get;private set;}
        private sealed record Row(float Y,float Height,IReadOnlyList<(string Text,bool Detail)> Lines,SKRect NameBounds);
        private readonly List<Row> rows=[];
        private readonly SKTypeface normal=SKTypeface.FromFamilyName("Segoe UI Variable Text",SKFontStyle.Normal);
        private readonly SKTypeface medium=SKTypeface.FromFamilyName("Segoe UI Variable Text",new SKFontStyle(600,5,SKFontStyleSlant.Upright));
        private readonly SKTypeface small=SKTypeface.FromFamilyName("Segoe UI Variable Small",SKFontStyle.Normal);
        private readonly SKTypeface icons=SKTypeface.FromFamilyName("Segoe Fluent Icons",SKFontStyle.Normal);
        private readonly SKPaint paint=new(){IsAntialias=true};
        private float width,height,layoutScale,column,line,titleLine,detailLine,scrollOffset,viewportHeight;private int? editingRow;private NativeInlineEdit? editor;private char pendingHigh;private bool levelDisposed,editorOwnsCaret;
        internal int? Selected {get;private set;}internal int? ChildRow {get;set;}internal bool Editing=>editor is not null;
        internal float LayoutScale=>layoutScale;
        internal int Width=>(int)Math.Ceiling(width*layoutScale);internal int Height=>(int)Math.Ceiling(height*layoutScale);
        internal Level(NativeSkiaMenu owner,string id,IReadOnlyList<TrayMenuEntry> entries,float scale,float maximum,Action<Action> post):base(post){this.owner=owner;this.post=post;Id=id;Entries=entries;Replace(entries,scale,maximum);}
        internal void Replace(IReadOnlyList<TrayMenuEntry> entries,float scale,float maximum)
        {
            CancelRename();Selected=ChildRow=null;scrollOffset=0;Entries=entries;layoutScale=scale;column=entries.Any(entry=>entry.IsRadio)?24:6;
            line=NativeMenuTextLayout.LineHeight(normal,13);titleLine=NativeMenuTextLayout.LineHeight(medium,13);detailLine=NativeMenuTextLayout.LineHeight(small,11);
            float padding=8+8+column+10,body=0;
            foreach(var entry in entries)body=Math.Max(body,entry.IsHeader?Math.Min(Math.Max(Measure(entry.Label,13,true),Measure(entry.Detail,11)),320-padding):Measure(entry.Label,13)+(entry.Children.Count>0?NativeMenuVisualContract.ChildWidthReservation(MeasureGlyph(NativeMenuVisualContract.ChevronGlyph,NativeMenuVisualContract.ChevronSize)):0));
            width=MathF.Ceiling(Math.Min(Math.Max(Id=="root"?180:96,padding+body),Math.Max(1,maximum))*scale)/scale;
            float y=4,rule=1/scale;rows.Clear();
            foreach(var entry in entries)
            {
                List<(string,bool)> lines=[];float h;
                if(entry.IsHeader)
                {
                    lines.AddRange(Wrap(entry.Label,width-padding,13,true).Select(text=>(text,false)));
                    if(entry.Detail.Length>0)lines.AddRange(Wrap(entry.Detail,width-padding,11,false).Select(text=>(text,true)));
                    h=8+lines.Sum(item=>item.Item2?detailLine:titleLine)+(lines.Any(item=>item.Item2)&&lines.Count>1?8:0)+8+8+rule;
                }
                else h=1+6+line+6+1;
                float titleWidth=lines.Where(item=>!item.Item2).Select(item=>Measure(item.Item1,13,true)).DefaultIfEmpty(0).Max();
                rows.Add(new(y,h,lines,NativeMenuVisualContract.NameBounds(12+column,width-14,y+8,lines.Count(item=>!item.Item2)*titleLine,titleWidth)));
                y+=h;if(entry.DividerAfter&&!entry.IsHeader)y+=8+rule;
            }
            height=MathF.Ceiling((y+4)*scale)/scale;
        }
        internal void Relayout(float scale,float maximum)
        {
            var edit=editor;int? index=editingRow,selected=Selected,child=ChildRow;bool ownCaret=editorOwnsCaret;float offset=scrollOffset;
            Replace(Entries,scale,maximum);editor=edit;editingRow=index;Selected=selected;ChildRow=child;scrollOffset=offset;
            if(ownCaret&&editor is not null&&Handle!=0)editorOwnsCaret=NativeSurfaceInterop.CreateCaret(Handle,0,1,(int)Math.Ceiling(titleLine*scale));
        }
        internal void MoveAt(NativeSurfaceInterop.RECT rect)=>RepositionAt(rect.Left,rect.Top,rect.Width,rect.Height,Light);
        private string? FallbackFamily=>owner.Language switch{"zh_CN" or "zh-CN"=>"Microsoft YaHei UI","zh_TW" or "zh-TW"=>"Microsoft JhengHei UI","ja"=>"Yu Gothic UI",_=>null};
        private float Measure(string text,float size,bool bold=false)=>NativeMenuTextLayout.Measure(text,size<=12?small:bold?medium:normal,size,FallbackFamily);
        private float MeasureGlyph(string glyph,float size)=>NativeMenuTextLayout.Measure(glyph,icons,size,"Segoe MDL2 Assets");
        private float MeasureEdit(string text)=>NativeSurfaceText.DesiredWidth(text,medium,13,layoutScale,FallbackFamily);
        private List<string> Wrap(string text,float available,float size,bool bold)
        {
            List<string> result=[];string current="";
            foreach(string word in text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate=current.Length==0?word:current+" "+word;if(Measure(candidate,size,bold)<=available){current=candidate;continue;}
                if(current.Length>0)result.Add(current);current="";
                foreach(var rune in word.EnumerateRunes()){candidate=current+rune;if(current.Length>0&&Measure(candidate,size,bold)>available){result.Add(current);current="";}current+=rune;}
            }
            if(current.Length>0||result.Count==0)result.Add(current);return result;
        }
        protected override void Draw(SKCanvas canvas,SKRect bounds,float scale)
        {
            viewportHeight=bounds.Height;scrollOffset=Math.Clamp(scrollOffset,0,Math.Max(0,height-viewportHeight));
            canvas.Save();if(height>viewportHeight)canvas.ClipRect(new(0,4,bounds.Right,bounds.Bottom-4));canvas.Translate(0,-scrollOffset);
            SKColor foreground=NativeMenuVisualContract.Foreground(Light),muted=NativeMenuVisualContract.Muted(Light),rule=NativeMenuVisualContract.Contour;
            float left=12+column,right=width-14;
            for(int i=0;i<rows.Count;i++)
            {
                var row=rows[i];var entry=Entries[i];
                if(NativeMenuVisualContract.Highlight(i,Selected,ChildRow,editor is not null)){paint.Color=NativeMenuVisualContract.Hover(Light);canvas.DrawRoundRect(entry.IsHeader?row.NameBounds:new SKRect(4,row.Y+1,width-4,row.Y+row.Height-1),4,4,paint);}
                if(entry.IsHeader)
                {
                    float y=row.Y+8;bool details=false;
                    foreach(var (value,detail) in row.Lines)
                    {if(detail&&!details){details=true;if(y>row.Y+8)y+=8;}if(editingRow!=i||detail)Text(canvas,value,detail?11:13,left,y,detail?muted:foreground,!detail);y+=detail?detailLine:titleLine;}
                    Divider(canvas,row.Y+row.Height-4-1/scale,rule,scale);
                }
                else
                {
                    Text(canvas,entry.Label,13,left,row.Y+(row.Height-line)/2,foreground);
                    if(entry.IsChecked)Glyph(canvas,NativeMenuVisualContract.CheckGlyph,NativeMenuVisualContract.CheckSize,24-MeasureGlyph(NativeMenuVisualContract.CheckGlyph,NativeMenuVisualContract.CheckSize)/2,row.Y,row.Height,foreground);
                    if(entry.Children.Count>0)Glyph(canvas,NativeMenuVisualContract.ChevronGlyph,NativeMenuVisualContract.ChevronSize,right-MeasureGlyph(NativeMenuVisualContract.ChevronGlyph,NativeMenuVisualContract.ChevronSize),row.Y,row.Height,muted);
                    if(entry.DividerAfter)Divider(canvas,row.Y+row.Height+4,rule,scale);
                }
            }
            if(editor is not null&&editingRow is {} index)DrawEditor(canvas,rows[index],foreground);
            canvas.Restore();
            if(height>viewportHeight)
            {
                float track=Math.Max(0,viewportHeight-16),thumb=Math.Min(track,Math.Max(18,track*viewportHeight/height));
                float y=8+(track-thumb)*scrollOffset/(height-viewportHeight);paint.Color=Light?new SKColor(0,0,0,90):new SKColor(255,255,255,100);
                canvas.DrawRoundRect(new SKRect(bounds.Right-5,y,bounds.Right-3,y+thumb),1,1,paint);
            }
        }
        private void Text(SKCanvas canvas,string text,float size,float x,float top,SKColor color,bool bold=false)
        {
            var face=size<=12?small:bold?medium:normal;var origin=NativeMenuTextLayout.Origin(face,size,x,top,layoutScale);
            NativeSurfaceText.Draw(canvas,text,face,size,origin.X,origin.Y,color,FallbackFamily);
        }
        private void Glyph(SKCanvas canvas,string glyph,float size,float x,float rowTop,float rowHeight,SKColor color)
        {
            float top=rowTop+(rowHeight-NativeMenuTextLayout.LineHeight(icons,size))/2;var origin=NativeMenuTextLayout.Origin(icons,size,x,top,layoutScale);
            NativeSurfaceText.Draw(canvas,glyph,icons,size,origin.X,origin.Y,color,"Segoe MDL2 Assets");
        }
        private void Divider(SKCanvas canvas,float y,SKColor color,float scale){paint.Color=color;canvas.DrawRect(12,y,width-24,1/scale,paint);}
        private SKRect EditBounds(Row row)=>NativeMenuVisualContract.EditorBounds(width,row.NameBounds,titleLine);
        private void DrawEditor(SKCanvas canvas,Row row,SKColor color)
        {
            var edit=editor!;var field=EditBounds(row);paint.Color=NativeMenuVisualContract.EditorFill(Light);canvas.DrawRoundRect(field,6,6,paint);
            float stroke=1/Scale;var contour=field;contour.Inflate(-stroke/2,-stroke/2);
            paint.Style=SKPaintStyle.Stroke;paint.StrokeWidth=stroke;paint.Color=NativeMenuVisualContract.Contour;canvas.DrawRoundRect(contour,6-stroke/2,6-stroke/2,paint);paint.Style=SKPaintStyle.Fill;
            canvas.Save();canvas.ClipRect(new(field.Left+3,field.Top+2,field.Right-3,field.Bottom-2));float x=field.Left+4,top=row.Y+8;
            float caret=MeasureEdit(edit.Text[..edit.Caret]),scroll=Math.Max(0,caret-(field.Width-10));x-=scroll;
            if(edit.SelectionLength>0){float a=MeasureEdit(edit.Text[..edit.SelectionStart]),b=MeasureEdit(edit.Text[..(edit.SelectionStart+edit.SelectionLength)]);paint.Color=NativeSurfaceInterop.SystemAccent();canvas.DrawRect(x+a,top,b-a,titleLine,paint);}
            Text(canvas,edit.Text,13,x,top,color,true);paint.Color=color;canvas.DrawRect(x+caret,top,1/layoutScale,titleLine,paint);canvas.Restore();
            if(editorOwnsCaret)NativeSurfaceInterop.PositionIme(Handle,(int)Math.Round((x+caret)*Scale),(int)Math.Round((top-scrollOffset)*Scale));
        }
        internal int Find(string id){for(int i=0;i<Entries.Count;i++)if(Entries[i].Id==id)return i;return -1;}
        internal float RowTop(int row)=>rows[row].Y-scrollOffset;
        internal int? Hit(float x,float y){if(y<4||y>=viewportHeight-4)return null;y+=scrollOffset;for(int i=0;i<rows.Count;i++){var row=rows[i];if(Entries[i].IsHeader){if(Entries[i].Rename is not null&&row.NameBounds.Contains(x,y))return i;}else if(x>=4&&x<width-4&&y>=row.Y&&y<row.Y+row.Height)return i;}return null;}
        internal void Select(int? row,bool ensureVisible=false){if(ensureVisible&&row is {} index)EnsureRowVisible(index);if(Selected==row)return;ClearHint();Selected=row;Refresh();}
        internal void MoveSelection(int direction){if(Entries.Count==0)return;int index=Selected??(direction>0?-1:Entries.Count);for(int step=0;step<Entries.Count;step++){index=(index+direction+Entries.Count)%Entries.Count;if(!Entries[index].IsHeader||Entries[index].Rename is not null){Select(index,true);return;}}}
        internal void SelectBoundary(bool last){Selected=null;MoveSelection(last?-1:1);}
        internal void MovePage(int direction){for(int i=0;i<Math.Max(1,(int)(viewportHeight/(line+14))-1);i++)MoveSelection(direction);}
        internal void EnsureRowVisible(int index)
        {
            if(viewportHeight<=0)return;var row=rows[index];float top=Entries[index].IsHeader?row.NameBounds.Top:row.Y,bottom=Entries[index].IsHeader?row.NameBounds.Bottom:row.Y+row.Height;
            float next=NativeMenuScroll.EnsureVisible(scrollOffset,viewportHeight,height,top,bottom);SetScroll(next);
        }
        private void SetScroll(float value)
        {
            value=Math.Clamp(value,0,Math.Max(0,height-viewportHeight));if(Math.Abs(value-scrollOffset)<.01f)return;
            scrollOffset=value;ClearHint();owner.CancelHover();owner.CloseDescendants(this,false);Refresh();
        }
        protected override void OnMouseWheel(int delta){if(editor is null)SetScroll(scrollOffset-delta/120f*(line+14)*3);}
        internal void Refresh()=>Invalidate();internal void BeginHoverTimer(uint milliseconds=200)=>StartTimer(2,Math.Max(1,milliseconds));internal void CancelHoverTimer()=>StopTimer(2);
        protected override void OnTimer(nuint id)
        {
            if(id==2){StopTimer(2);owner.FireHover(this);}
            else if(id==3)
            {
                StopTimer(3);if(Environment.TickCount64<hintDue){StartTimer(3,(uint)Math.Max(1,hintDue-Environment.TickCount64));return;}
                if(editor is null&&hintRow is {} index&&owner.PointerAt(this,index))ShowHint(index);
            }
        }
        protected override int CursorAt(float xDip,float yDip)=>NativeSurfaceCursor.Select(editor is not null,editingRow is {} index&&EditBounds(rows[index]).Contains(xDip,yDip+scrollOffset));
        protected override IEnumerable<(string Name,float X,float Y)> CursorProbePoints()
        {
            yield return ("body",width-5,viewportHeight/2);
            if(editingRow is {} index){var box=EditBounds(rows[index]);yield return ("inline-rename",box.MidX,box.MidY-scrollOffset);}
        }
        protected override void OnMouseMove(float x,float y)
        {
            if(editor is not null){if(NativeSurfaceInterop.GetKeyState(1)<0&&editingRow is {} index){int old=editor.Caret;editor.MoveTo(EditPosition(rows[index],x),true);if(old!=editor.Caret)Refresh();}return;}
            owner.PointerActivity();UpdateHint(Hit(x,y));
        }
        protected override void OnMouseLeave(){ClearHint();if(!Editing)owner.PointerActivity();}
        protected override void OnMouseDown(float x,float y)
        {
            ClearHint();
            if(editor is null)return;if(editingRow is {} index&&EditBounds(rows[index]).Contains(x,y+scrollOffset)){editor.MoveTo(EditPosition(rows[index],x),NativeSurfaceInterop.GetKeyState(0x10)<0);Refresh();}else CancelRename();
        }
        private int EditPosition(Row row,float x)
        {var edit=editor!;float origin=EditBounds(row).Left+4-Math.Max(0,MeasureEdit(edit.Text[..edit.Caret])-(EditBounds(row).Width-10));int previous=0;foreach(int boundary in StringInfo.ParseCombiningCharacters(edit.Text).Append(edit.Text.Length)){float right=MeasureEdit(edit.Text[..boundary]);if(x-origin<right)return x-origin<(MeasureEdit(edit.Text[..previous])+right)/2?previous:boundary;previous=boundary;}return edit.Text.Length;}
        protected override void OnMouseDoubleClick(float x,float y){if(Hit(x,y)is {} row&&Entries[row].IsHeader)BeginRename(row);}
        protected override void OnMouseUp(float x,float y){if(editor is null&&Hit(x,y)is {} row)owner.Activate(this,row,false);}
        internal void BeginRename(int row,bool focus=true){if(Entries[row].Rename is null)return;owner.BeforeRename(this);EnsureRowVisible(row);editingRow=row;editor=new(Entries[row].Label);pendingHigh='\0';if(focus){FocusForInput();editorOwnsCaret=NativeSurfaceInterop.CreateCaret(Handle,0,1,(int)Math.Ceiling(titleLine*Scale));}Refresh();}
        internal void HandleKey(uint key){ClearHint();OnKeyDown(key);}
        internal void HandleText(string text){foreach(char value in text)OnCharacter(value);}
        internal void CancelRename(){ClearHint();if(editorOwnsCaret){NativeSurfaceInterop.DestroyCaret();editorOwnsCaret=false;}editor=null;editingRow=null;pendingHigh='\0';Refresh();}
        private void UpdateHint(int? row)
        {
            if(row is not {} index||!Entries[index].IsHeader||Entries[index].RenameHint.Length==0){ClearHint();return;}
            if(hintRow==row)return;ClearHint();hintRow=row;hintDue=Environment.TickCount64+650;StartTimer(3,650);
        }
        private void ClearHint(){StopTimer(3);hintRow=null;hint?.Dispose();hint=null;}
        internal void UpdateHintTheme(bool light)=>hint?.ApplyTheme(light);
        private void ShowHint(int index)
        {
            hint?.Dispose();hint=new(post,Entries[index].RenameHint,Scale,FallbackFamily,width);var parent=NativeSurfaceInterop.Bounds(Handle);var box=rows[index].NameBounds;
            int x=parent.Left+(int)Math.Round(box.MidX*Scale)-hint.Width/2,y=parent.Top+(int)Math.Round((box.Top-scrollOffset-6)*Scale)-hint.Height;
            int padding=(int)Math.Round(80*Scale);x=Math.Clamp(x,parent.Left-padding,Math.Max(parent.Left-padding,parent.Right+padding-hint.Width));y=Math.Max(parent.Top-padding,y);
            hint.SetWorkArea(owner.work);hint.ShowAt(x,y,hint.Width,hint.Height,Light,true);NativeSurfaceInterop.SetWindowLongPtrW(hint.Handle,-8,Handle);NativeSkiaSurface.RestackLiveSurfaces();
        }
        protected override void OnKeyDown(uint key)
        {
            if(editor is not {} edit){owner.Key(this,key);return;}bool ctrl=NativeSurfaceInterop.GetKeyState(0x11)<0,shift=NativeSurfaceInterop.GetKeyState(0x10)<0;
            switch(key)
            {
                case 0x1b:CancelRename();return;
                case 0x0d:
                    if(editingRow is {} index&&TrayMenuModel.TryNormalizeName(edit.Text,out string normalized)&&Entries[index].Rename?.Invoke(normalized)==true)
                    {var updated=Entries.Select((entry,i)=>i==index?entry with{Label=normalized}:entry).ToArray();Replace(updated,layoutScale,owner.work.Width/layoutScale);owner.Reposition(this);owner.Changed?.Invoke();}return;
                case 0x25:edit.Move(-1,shift);break;case 0x27:edit.Move(1,shift);break;case 0x24:edit.MoveTo(0,shift);break;case 0x23:edit.MoveTo(edit.Text.Length,shift);break;
                case 0x08:edit.Delete(true);break;case 0x2e:edit.Delete(false);break;
                case 0x41 when ctrl:edit.SelectAll();break;
                case 0x43 when ctrl:NativeSurfaceInterop.CopyText(Handle,edit.Selection);break;
                case 0x58 when ctrl:NativeSurfaceInterop.CopyText(Handle,edit.Selection);edit.Insert("");break;
                case 0x56 when ctrl:string text=NativeSurfaceInterop.ClipboardText(Handle);if(!text.Any(char.IsControl))edit.Insert(text);break;
            }
            Refresh();
        }
        protected override void OnCharacter(char value)
        {
            if(editor is null||char.IsControl(value))return;
            if(char.IsHighSurrogate(value)){pendingHigh=value;return;}
            if(char.IsLowSurrogate(value)){if(pendingHigh!='\0')editor.Insert(new string([pendingHigh,value]));pendingHigh='\0';}
            else {pendingHigh='\0';editor.Insert(value.ToString());}Refresh();
        }
        protected override void OnDismissed(){CancelHoverTimer();CancelRename();}
        protected override void OnDpiChanged()=>owner.RelayoutForDpi();
        internal bool TryTargetPoint(string? entryId,bool ensureVisible,out NativeSurfaceInterop.POINT point,out string resolved)
        {
            point=default;resolved="";int index=entryId is null?Enumerable.Range(0,Entries.Count).FirstOrDefault(i=>!Entries[i].IsHeader||Entries[i].Rename is not null,-1):Find(entryId);
            if(index<0||Entries[index].IsHeader&&Entries[index].Rename is null)return false;if(ensureVisible)EnsureRowVisible(index);
            var row=rows[index];var target=Entries[index].IsHeader?row.NameBounds:new SKRect(4,row.Y,width-4,row.Y+row.Height);
            float top=Math.Max(4,target.Top-scrollOffset),bottom=Math.Min(viewportHeight-4,target.Bottom-scrollOffset);if(bottom<=top)return false;
            var window=NativeSurfaceInterop.Bounds(Handle);point=new(window.Left+(int)Math.Round(target.MidX*Scale),window.Top+(int)Math.Round((top+bottom)*.5f*Scale));resolved=Entries[index].Id;return true;
        }
        private JsonArray PointerTargets()
        {
            var result=new JsonArray();var window=NativeSurfaceInterop.Bounds(Handle);
            for(int i=0;i<rows.Count;i++)
            {
                var entry=Entries[i];if(entry.IsHeader&&entry.Rename is null)continue;var row=rows[i];
                var target=entry.IsHeader?row.NameBounds:new SKRect(4,row.Y,width-4,row.Y+row.Height);
                float top=Math.Max(4,target.Top-scrollOffset),bottom=Math.Min(viewportHeight-4,target.Bottom-scrollOffset);
                int left=window.Left+(int)Math.Round(target.Left*Scale),y=window.Top+(int)Math.Round(top*Scale);
                result.Add((JsonNode)new JsonObject{["level"]=Id,["id"]=entry.Id,["row"]=i,["x"]=left,["y"]=y,["width"]=(int)Math.Round(target.Width*Scale),["height"]=Math.Max(0,(int)Math.Round((bottom-top)*Scale)),["visible"]=bottom>top,["hasChildren"]=entry.Children.Count>0});
            }
            return result;
        }
        internal void ArmHintForCursorProbe()
        {
            int row=Entries.ToList().FindIndex(entry=>entry.IsHeader&&entry.RenameHint.Length>0);
            if(row>=0){hintRow=row;ShowHint(row);}
        }
        internal JsonObject? ProbeHintCursor()=>hint?.ProbeCursors();
        internal JsonObject Diagnostics()
        {
            var b=NativeSurfaceInterop.Bounds(Handle);return new(){["id"]=Id,["hwnd"]=Handle.ToInt64(),["x"]=b.Left,["y"]=b.Top,["width"]=b.Width,["height"]=b.Height,["acrylicApiSucceeded"]=AcrylicEnabled,["selected"]=Selected,["childRow"]=ChildRow,["editing"]=Editing,["scrollable"]=height>viewportHeight,["scrollOffsetDip"]=scrollOffset,["contentHeightDip"]=height,["viewportHeightDip"]=viewportHeight,["hintVisible"]=hint?.IsVisible==true,["noiseSource"]=NoiseSource,["phases"]=PhaseDiagnostics(),["surface"]=SurfaceVisualDiagnostics(),["hintSurface"]=hint?.SurfaceVisualDiagnostics(),["TextRasterizer"]=NativeDirectWriteTextRasterizer.Diagnostics(),["layout"]=LayoutSnapshot(),["targets"]=PointerTargets(),["editText"]=editor?.Text,["editCaret"]=editor?.Caret,["editSelectionLength"]=editor?.SelectionLength,["entryMs"]=250,["exitMs"]=167,["entryTranslationDip"]=Id=="root"?36:0,["grainOpacity"]=GrainOpacity,["rasterSupersampling"]=RasterSupersampling,["grainRasterAlpha"]=Math.Round(255*GrainOpacity),["firstFrameMs"]=FirstFrameTicks==0?null:Stopwatch.GetElapsedTime(LastShowTicks,FirstFrameTicks).TotalMilliseconds};
        }
        private JsonObject LayoutSnapshot()=>new()
        {
            ["WidthDip"]=width,["HeightDip"]=height,["Scale"]=layoutScale,["MeasurementScale"]=NativeMenuTextLayout.MeasurementScale,["PreserveFractionalTextX"]=true,["ItemLineDip"]=line,["HeaderLineDip"]=titleLine,["DetailLineDip"]=detailLine,
            ["ColumnDip"]=column,["CheckGlyph"]=NativeMenuVisualContract.CheckGlyph,["ChevronGlyph"]=NativeMenuVisualContract.ChevronGlyph,
            ["Rows"]=new JsonArray(rows.Select((row,i)=>(JsonNode)new JsonObject{["Id"]=Entries[i].Id,["Y"]=row.Y,["Height"]=row.Height,["NameX"]=row.NameBounds.Left,["NameY"]=row.NameBounds.Top,["NameWidth"]=row.NameBounds.Width,["NameHeight"]=row.NameBounds.Height,["TitleLines"]=row.Lines.Count(item=>!item.Detail),["DetailLines"]=row.Lines.Count(item=>item.Detail)}).ToArray())
        };
        public override void Dispose(){if(levelDisposed)return;levelDisposed=true;ClearHint();base.Dispose();normal.Dispose();medium.Dispose();small.Dispose();icons.Dispose();paint.Dispose();}
    }
}

internal static class NativeMenuGeometry
{
    internal static NativeSurfaceInterop.RECT Root(TrayAnchor anchor,NativeSurfaceInterop.RECT work,int width,int height,float scale,TrayTaskbarEdge? authoritativeEdge=null)
    {
        int cx=anchor.Left+(anchor.Right-anchor.Left)/2,cy=anchor.Top+(anchor.Bottom-anchor.Top)/2;
        var distances=new[]{(TrayTaskbarEdge.Left,Math.Abs((long)cx-work.Left)),(TrayTaskbarEdge.Top,Math.Abs((long)cy-work.Top)),(TrayTaskbarEdge.Right,Math.Abs((long)work.Right-cx)),(TrayTaskbarEdge.Bottom,Math.Abs((long)work.Bottom-cy))};
        var edge=authoritativeEdge??distances.MinBy(item=>item.Item2).Item1;var p=TrayPopupPlacement.AtEdge(cx,cy,width,height,new(work.Left,work.Top,work.Width,work.Height),edge,(uint)Math.Round(scale*96));return new(p.X,p.Y,p.X+p.Width,p.Y+p.Height);
    }
    internal static NativeSurfaceInterop.RECT Child(NativeSurfaceInterop.RECT parent,NativeSurfaceInterop.RECT work,float rowTop,int width,int height,float scale)
    {
        // Accepted CustomTrayMenuWindow geometry: 2 DIP overlap, 5 DIP rise,
        // the selected row's +1 DIP highlight inset. Children clamp to WorkArea.
        int overlap=(int)Math.Round(2*scale),rise=(int)Math.Round(5*scale);int x=parent.Right-overlap;
        if(x+width>work.Right)x=parent.Left-width+overlap;
        width=Math.Min(width,Math.Max(1,work.Width));height=Math.Min(height,Math.Max(1,work.Height));
        x=Math.Clamp(x,work.Left,Math.Max(work.Left,work.Right-width));int y=Math.Clamp(parent.Top+(int)Math.Round((rowTop+1)*scale)-rise,work.Top,Math.Max(work.Top,work.Bottom-height));return new(x,y,x+width,y+height);
    }
}
