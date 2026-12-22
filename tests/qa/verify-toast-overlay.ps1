#Requires -Version 7.2
# Run only against an isolated build. No profiles, real devices, mouse or keyboard.
param([Parameter(Mandatory)][string]$Publish,[Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$t=[IO.Path]::GetFullPath($Run)
if(Test-Path -LiteralPath $t){throw 'Use a fresh output directory'}
$null=New-Item -ItemType Directory -Path $t
$exe=Join-Path ([IO.Path]::GetFullPath($Publish)) 'HaloBattery.exe'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class ToastProbe {
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr wnd,int key);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Rect r);
 [StructLayout(LayoutKind.Sequential)] struct Rect { public int x,y,r,b; }
 [StructLayout(LayoutKind.Sequential)] struct Monitor { public int size; public Rect bounds,work; public int flags; }
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd,int flags);
 [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr screen,ref Monitor data);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
 [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp,int flags,int ms,out IntPtr result);
 [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
 [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(long pt);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex,string cls,string text,uint style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr instance,IntPtr param);
 [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr hwnd,int key,byte alpha,int flags);
 [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd,IntPtr order,int x,int y,int w,int h,int flags);
 [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr hwnd);
 public static int Top(IntPtr hwnd){GetWindowRect(hwnd,out var r);return r.y;}

 static Rect Owned(IntPtr hwnd,int pid){
   if(hwnd==IntPtr.Zero || GetWindowThreadProcessId(hwnd,out var owner)==0 || owner!=pid ||
      !GetWindowRect(hwnd,out var r) || !IsWindowVisible(hwnd))throw new Exception("Expected a visible test HWND owned by the renderer");
   GetWindowThreadProcessId(GetForegroundWindow(),out var foreground);
   if(foreground==pid)throw new Exception("Test renderer took focus");
   return r;
 }
 public static void CheckLayout(IntPtr hwnd,int pid,double s,int x,int y,int index,string position){
   Rect r=Owned(hwnd,pid);
   var m=new Monitor{size=Marshal.SizeOf<Monitor>()};
   if(!GetMonitorInfoW(MonitorFromWindow(IntPtr.Zero,1),ref m))throw new Exception("No primary work area");
   bool bottom=position.StartsWith("bottom_",StringComparison.Ordinal);
   double expectedY=bottom?m.work.b-Math.Round((82+70*index)*s):m.work.y+Math.Round((20+70*index)*s);
   bool aligned=position.EndsWith("_center",StringComparison.Ordinal)
      ? Math.Abs(x+140*s-(m.work.x+m.work.r)/2.0)<=.5
      : position.EndsWith("_left",StringComparison.Ordinal)
          ? x==m.work.x+Math.Round(20*s)
          : x==m.work.r-Math.Round(300*s);
   if(!aligned || y!=expectedY)
      throw new Exception($"Unexpected {position} capsule {index} at {x},{y}, scale {s}");
   if(r.x!=x-60*s || r.y!=y-52*s || r.r!=x+340*s || r.b!=y+Math.Ceiling(62*s)+76*s)
      throw new Exception($"Unexpected physical HWND {r.x},{r.y}..{r.r},{r.b} for capsule at {x},{y}, scale {s}");
 }
 static int Send(IntPtr hwnd,int pid,uint msg,int x,int y){
   Owned(hwnd,pid);
   var coords=(IntPtr)((y<<16)|(x&0xffff));
   if(SendMessageTimeoutW(hwnd,msg,IntPtr.Zero,coords,3,1500,out var result)==IntPtr.Zero)
      throw new Exception("Timeout in test renderer");
   return unchecked((int)result.ToInt64());
 }
 static IntPtr At(int x,int y)=>WindowFromPoint(((long)y<<32)|(uint)x);
 // The marker is a nonactivating 8x8 window in this QA process, below the topmost
 // stack. Require Windows to find it rather than trusting HTTRANSPARENT across threads.
 static IntPtr[] stack;
 public static void SetStack(IntPtr[] handles,int pid){
   if(handles.Length!=3)throw new Exception("Expected three toasts");
   foreach(var h in handles)Owned(h,pid);
   stack=handles;
 }
 // Only position the QA marker. It must be immediately below the entire
 // stack, even when another application has a topmost window on this monitor.
 static IntPtr BottomOfStack(IntPtr marker=default){
   int remaining=stack.Length;
   var h=GetWindow(stack[0],0); // GW_HWNDFIRST
   for(int i=0;h!=IntPtr.Zero && i<4096;i++,h=GetWindow(h,2)){ // GW_HWNDNEXT
     if(h==marker)throw new Exception("QA marker above a toast");
     if(Array.IndexOf(stack,h)>=0 && --remaining==0)return h;
   }
   throw new Exception("Missing toast in desktop z-order");
 }
 static void Underlay(int x,int y){
   IntPtr z=IntPtr.Zero;
   var marker=CreateWindowExW(0x08080088,"BUTTON","",0x80000000u,x-4,y-4,8,8,z,z,z,z);
   if(marker==z)throw new Exception("Cannot create hit-test marker");
   try{
     if(!SetLayeredWindowAttributes(marker,0,1,2)||!SetWindowPos(marker,BottomOfStack(),x-4,y-4,8,8,0x50))
        throw new Exception("Cannot position hit-test marker");
     for(int i=0;i<8;i++){
       if(At(x,y)==marker){BottomOfStack(marker);return;}
       System.Threading.Thread.Sleep(10);
     }
     throw new Exception($"WindowFromPoint returned HWND {At(x,y)} instead of QA window {marker} under ({x},{y})");
   }finally{DestroyWindow(marker);}
 }
 public static void CheckInput(IntPtr hwnd,int pid,double s,int x,int y,bool game){
   var rect=Owned(hwnd,pid);
   int cx=x+(int)(140*s),cy=y+(int)Math.Floor(31*s-(62*s%1));
   void Check(int px,int py,bool body){
     int expected=body&&!game?1:-1; // HTCLIENT / HTTRANSPARENT
     int hit=Send(hwnd,pid,0x84,px,py);
     if(hit!=expected)throw new Exception($"WM_NCHITTEST at ({px},{py}) returned {hit}, expected {expected}");
     if(expected==1 && At(px,py)!=hwnd)throw new Exception($"Wrong toast at ({px},{py}) under adjacent shadow");
   }
   Check(cx,cy,true);
   if(game){Underlay(cx,cy);return;}
   int right=x+(int)(280*s),bottom=y+(int)(62*s);
   foreach(int px in new[]{x+2,right-3})foreach(int py in new[]{y+2,bottom-3})Check(px,py,false);
   Check(x,cy,true); Check(right-1,cy,true);
   Check(cx,y,true); Check(cx,bottom-1,true);
   Check(x-1,cy,false); Check(right,cy,false);
   Check(cx,y-2,false); Check(cx,bottom,false);
   // A shadow move / button-up directed only at our test HWND must not close it.
   Send(hwnd,pid,0x200,x-4-rect.x,cy-rect.y);
   Send(hwnd,pid,0x202,x-4-rect.x,cy-rect.y);
   Check(cx,cy,true);
   Underlay(x-4,cy);
   Underlay(x+2,y+2);
 }
 public static void CheckGap(IntPtr upper,IntPtr lower,int pid,int center,int y){
   if(Send(upper,pid,0x84,center,y)!=-1 || Send(lower,pid,0x84,center,y)!=-1)
      throw new Exception("A toast captured the gap between adjacent capsules");
   Underlay(center,y);
 }
}
'@
$psi=[Diagnostics.ProcessStartInfo]::new($exe,'--toast-verify')
$psi.WorkingDirectory=Split-Path $exe
$psi.UseShellExecute=$false
$psi.CreateNoWindow=$true
$psi.RedirectStandardInput=$psi.RedirectStandardOutput=$psi.RedirectStandardError=$true
$psi.StandardInputEncoding=[Text.UTF8Encoding]::new($false)
$proc=[Diagnostics.Process]::Start($psi)
$seq=0
function Send-Sample([int]$level,[string]$kind="Low",[int]$bits=0,[float]$scale=1.75,[string]$key="one",[string]$action="show",[string]$position="top_right"){
$script:seq++
$charging=$kind -eq "ChargingStarted"
$label=switch($kind){ "ChargingStarted" {"Зарядка"} "Critical" {"Критический"} "Full" {"Заряжено"} default {"Низкий заряд"} }
$toast=@{deviceKey=$key;eventKind=$kind;displayName="Logitech G604";glyphId="mouse";batteryPercent=$level;hasChargingState=$true;isCharging=$charging;isFull=($level -eq 100);etaText=$(if(!$charging -and $level -lt 100){"~ 1h left"});timestamp=1;status=$label}
$proc.StandardInput.WriteLine((@{toast=$toast;action=$action;id=$script:seq;flags=$bits;scale=$scale;corner=$position;solid=$false;active=$false}|ConvertTo-Json -Compress))
do{
$r=$proc.StandardOutput.ReadLineAsync()
if(!$r.Wait(6000)){throw "timeout"}
if(!$r.Result){throw "Renderer exited before reply"}
Add-Content -LiteralPath "$t\frames.jsonl" -Value $r.Result
$reply=$r.Result|ConvertFrom-Json
if($reply.action -eq 'failed'){throw $reply.error}
}while(!($reply.id -eq $script:seq -or ($action -eq 'close' -and $reply.action -eq 'closed' -and $reply.key -eq $key)))
if($action -eq 'show' -and ([Math]::Abs($reply.dx) -gt .25 -or [Math]::Abs($reply.dy) -gt .25)){throw 'digit centering failed'}
return $reply
}
function Save-Sample($r,$id){
[ToastProbe]::CheckLayout($r.hwnd,$proc.Id,$r.scale,$r.x,$r.y,0,"top_right")
Add-Type -AssemblyName System.Drawing
$w=[int](280*$r.scale);$h=[int](62*$r.scale)
$b=[Drawing.Bitmap]::new($w,$h)
$g=[Drawing.Graphics]::FromImage($b)
$g.CopyFromScreen([int]$r.x,[int]$r.y,0,0,$b.Size)
$b.Save("$t\$id.png")
$g.Dispose();$b.Dispose()
}

try{
    $originalDpi=[ToastProbe]::SetThreadDpiAwarenessContext([IntPtr](-4))
    $focus=[ToastProbe]::GetForegroundWindow()
    foreach($dpi in 100,125,175){
        foreach($bits in 0,1){
            $scale=$dpi/100
            $prefix="$dpi-$bits"
            $r=Send-Sample 14 Low $bits $scale
            $target=$r.hwnd
            Start-Sleep -Milliseconds 900
            Save-Sample $r "$prefix-low"
            $r=Send-Sample 14 ChargingStarted $bits $scale
            Start-Sleep -Milliseconds 90
            Save-Sample $r "$prefix-middle"
            Start-Sleep -Milliseconds 200
            Save-Sample $r "$prefix-on"
            $r=Send-Sample 14 Low $bits $scale
            Start-Sleep -Milliseconds 290
            $r=Send-Sample 42 ChargingStarted $bits $scale
            Start-Sleep -Milliseconds 80
            $r=Send-Sample 5 Critical $bits $scale
            Start-Sleep -Milliseconds 65
            $r=Send-Sample 100 Full $bits $scale
            Start-Sleep -Milliseconds 350
            if($target -ne $r.hwnd -or $r.level -ne 100){throw "Window or final state changed"}
            Save-Sample $r "$prefix-full"
        }
    }
    if($proc.Path -ine $exe){throw 'Unexpected renderer executable'}
    $modules=@($proc.Modules|Where-Object ModuleName -eq 'ToastGlass.dll'|ForEach-Object FileName)
    if($modules.Count -ne 1 -or $modules[0] -ine (Join-Path $psi.WorkingDirectory 'ToastGlass.dll')){throw 'Wrong ToastGlass module'}
    "ToastGlass SHA256: $((Get-FileHash -LiteralPath $modules[0]).Hash)"
    foreach($position in 'top_right','top_center','bottom_center'){
      foreach($scale in 1.0,1.25,1.75){
        $cards=foreach($key in 'one','two','three'){Send-Sample 14 Low 0 $scale $key show $position}
        Start-Sleep -Milliseconds 750
        [ToastProbe]::SetStack([IntPtr[]]$cards.hwnd,$proc.Id)
        for($index=0;$index -lt $cards.Count;$index++){
            $card=$cards[$index]
            [ToastProbe]::CheckLayout($card.hwnd,$proc.Id,$scale,$card.x,$card.y,$index,$position)
            [ToastProbe]::CheckInput($card.hwnd,$proc.Id,$scale,$card.x,$card.y,$false)
            if($index -gt 0){
                $upper,$lower=@($cards[$index-1],$card) | Sort-Object y
                [ToastProbe]::CheckGap($upper.hwnd,$lower.hwnd,$proc.Id,($lower.x+140*$scale),($lower.y-4*$scale))
            }
        }
        $null=Send-Sample 14 Low 0 $scale one close
        Start-Sleep -Milliseconds 450
        [ToastProbe]::CheckLayout($cards[1].hwnd,$proc.Id,$scale,$cards[0].x,$cards[0].y,0,$position)
        foreach($key in 'three','two'){$null=Send-Sample 14 Low 0 $scale $key close}
        "$position at $scale OK: rcWork, padding, adjacent bodies, corners, shadow, 8 DIP gaps and reflow"
      }
    }
    # A position selection replaces the previous sample and replays its entrance.
    # A full stack of battery alerts takes priority over Settings previews.
    $last=$null
    foreach($position in 'top_left','bottom_center','top_right','bottom_left','top_center','bottom_right'){
        $sample=Send-Sample 76 Preview 0 1.25 sample preview $position
        if($sample.action -ne 'shown'){throw 'Missing position preview'}
        [ToastProbe]::CheckLayout($sample.hwnd,$proc.Id,1.25,$sample.x,$sample.y,0,$position)
        if($last -and $last.hwnd -ne $sample.hwnd -and [ToastProbe]::IsWindowVisible($last.hwnd)){
            throw 'Previous position preview was left on screen'
        }
        $last=$sample
    }
    $null=Send-Sample 76 Preview 0 1.25 sample close
    $a=Send-Sample 14 Low 16 1.25 one
    $b=Send-Sample 14 Low 16 1.25 two
    $c=Send-Sample 14 Low 16 1.25 three
    $blocked=Send-Sample 76 Preview 0 1.25 sample preview bottom_left
    if($blocked.action -ne 'closed'){throw 'Preview displaced a battery warning'}
    "Position previews replaced each other in all six locations and respected the full stack"
    [ToastProbe]::SetStack([IntPtr[]]@($a.hwnd,$b.hwnd,$c.hwnd),$proc.Id)
    $ex=[ToastProbe]::GetWindowLongW($a.hwnd,-20)
    if(($ex -band 0x080000A8) -ne 0x080000A8){throw "Game window style $ex"}
    [ToastProbe]::CheckInput($a.hwnd,$proc.Id,1.25,$a.x,$a.y,$true)
    Write-Output "WindowFromPoint reached the QA window under the game overlay"
    $y=[ToastProbe]::Top($b.hwnd)
    if([Math]::Abs($y-[ToastProbe]::Top($a.hwnd)-87.5) -gt 1){throw "Stack spacing"}
    $closed=Send-Sample 14 Low 16 1.25 one close
    if(($closed.state -band 49) -ne 0){throw "Exit left visible or TOPMOST"}
    Start-Sleep -Milliseconds 450
    if([ToastProbe]::Top($b.hwnd) -ge $y){throw 'Missing reflow'}
    $same=$focus -eq [ToastProbe]::GetForegroundWindow()
    "Transitions, digit bounds, stack, hide and topmost OK. Foreground unchanged: $same"
}finally{
    if($originalDpi){$null=[ToastProbe]::SetThreadDpiAwarenessContext($originalDpi)}
    $proc.StandardInput.Close()
    if(!$proc.WaitForExit(5000)){throw "Renderer failed to exit"}
    if($proc.ExitCode){throw "Renderer exit $($proc.ExitCode) $($proc.StandardError.ReadToEnd())"}
}
