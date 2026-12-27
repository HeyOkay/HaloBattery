#Requires -Version 7.2
# Opt-in live integration. Only an isolated demo profile is created.
param([Parameter(Mandatory)][string]$Publish,[Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$Publish=[IO.Path]::GetFullPath($Publish)
$Run=[IO.Path]::GetFullPath($Run)
if(Test-Path -LiteralPath $Run){throw 'Use a fresh output directory'}
$exe=Join-Path $Publish 'HaloBattery.exe'
$null=New-Item -ItemType Directory -Path $Run
$profile=Join-Path $Run 'profile'
$nonce='toast_'+[guid]::NewGuid().ToString('N')
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class CapsuleCounters {
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool K32GetProcessMemoryInfo(IntPtr process,[In,Out] ulong[] data,int size);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll")] public static extern IntPtr FindWindowExW(IntPtr parent,IntPtr after,[MarshalAs(UnmanagedType.LPWStr)]string cls,IntPtr name);
 [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
 [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
 [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
 [DllImport("user32.dll")] static extern uint GetDpiForSystem();
 [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
 [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);
 public static uint Probe(){
   var dc=GetDC(IntPtr.Zero);
   try {
     double s=GetDpiForSystem()/96.0;
     return GetPixel(dc,GetSystemMetrics(0)-(int)(140*s),(int)(51*s));
   } finally {ReleaseDC(IntPtr.Zero,dc);}
 }
 public static long PrivateWS(IntPtr handle) {
   var data = new ulong[12]; data[0]=96;
   if(!K32GetProcessMemoryInfo(handle,data,96)) throw new System.ComponentModel.Win32Exception();
   return (long)data[10];
 }
 public static IntPtr Visible(int id){
   IntPtr h=IntPtr.Zero;
   while((h=FindWindowExW(IntPtr.Zero,h,"HaloBattery.ToastGlass",IntPtr.Zero))!=IntPtr.Zero){
     GetWindowThreadProcessId(h,out var owner);
     if(owner==id && IsWindowVisible(h)) return h;
   }
   return IntPtr.Zero;
 }
}
"@
function Invoke-CapsuleQA([string]$command,[hashtable]$values=@{}){
    $request=@{nonce=$nonce;command=$command}+$values
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$pipeName,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
    try{
        $pipe.Connect(15000)
        $reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false),$false,4096,$true)
        $writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),4096,$true)
        $writer.AutoFlush=$true
        $writer.WriteLine(($request|ConvertTo-Json -Compress))
        $line=$reader.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(10)).GetAwaiter().GetResult()
        $reply=$line|ConvertFrom-Json
        if(!$reply.ok){throw "QA $command failed: $($reply.error)"}
        return $reply.result
    }finally{$pipe.Dispose()}
}
function Measure-CapsuleUse([string]$stage,$processes,[int]$ms){
    $cpu=@{}
    $timer=[Diagnostics.Stopwatch]::StartNew()
    foreach($p in $processes){$p.Refresh();$cpu[$p.Id]=$p.TotalProcessorTime.TotalMilliseconds}
    Start-Sleep -Milliseconds $ms
    foreach($p in $processes){
        $p.Refresh()
        $value=[CapsuleCounters]::PrivateWS($p.Handle)
        if($value -le 0){throw 'Private WS is unavailable'}
        [pscustomobject]@{Stage=$stage;Pid=$p.Id;PrivateWS=$value;MiB=[Math]::Round($value/1MB,3)
            PercentOneCore=[Math]::Round(100*($p.TotalProcessorTime.TotalMilliseconds-$cpu[$p.Id])/$timer.Elapsed.TotalMilliseconds,3)}
    }
}
$start=[Diagnostics.ProcessStartInfo]::new($exe)
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
$start.WindowStyle='Hidden'
$start.WorkingDirectory=$Publish
foreach($name in @($start.Environment.Keys|Where-Object {$_ -like 'HALOBATTERY_*'})){$null=$start.Environment.Remove($name)}
$start.Environment['HALOBATTERY_SHELL_QA_TOKEN']=$nonce
foreach($arg in @('--demo-tray','--profile-dir',$profile,'--run-for','130','--report',(Join-Path $Run 'report.json'))){$start.ArgumentList.Add($arg)}
$app=[Diagnostics.Process]::Start($start)
$pipeName="HaloBattery.ShellQa.$($app.Id).$nonce"
try{
    $null=Invoke-CapsuleQA toast-sample
    Start-Sleep -Seconds 16
    $samples=@(Measure-CapsuleUse baseline @($app) 2000)
    $toast=@{deviceKey="qa";eventKind="Low";displayName="Logitech G604";glyphId="mouse";batteryPercent=14;hasChargingState=$true;isCharging=$false;isFull=$false;etaText="~ 1h left";timestamp=1;status="Низкий заряд"}
    $before=[CapsuleCounters]::GetForegroundWindow()
    $pixel=[CapsuleCounters]::Probe()
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $reply=Invoke-CapsuleQA toast-sample @{toast=$toast}
    if(!$reply.rendererPid -or $reply.settingsPid){throw 'Unexpected renderer or settings process'}
    $renderer=Get-Process -Id $reply.rendererPid
    if($renderer.Path -ine $exe){throw 'Unexpected renderer path'}
    do{$hwnd=[CapsuleCounters]::Visible($renderer.Id)}while($hwnd -eq [IntPtr]::Zero -and $timer.ElapsedMilliseconds -lt 5000)
    $mapped=$timer.Elapsed.TotalMilliseconds
    if($hwnd -eq [IntPtr]::Zero){throw 'Capsule not mapped'}
    while([CapsuleCounters]::Probe() -eq $pixel -and $timer.ElapsedMilliseconds -lt 2500){Start-Sleep -Milliseconds 1}
    $optical=$timer.Elapsed.TotalMilliseconds
    $sameFocus=($before -eq [CapsuleCounters]::GetForegroundWindow())
    $samples+=Measure-CapsuleUse active @($app,$renderer) 1500
    $modules=@($app.Modules|ForEach-Object ModuleName)
    $loaded=@($renderer.Modules|Where-Object ModuleName -eq 'ToastGlass.dll'|ForEach-Object FileName)
    if($loaded.Count -ne 1 -or $loaded[0] -ine (Join-Path $Publish 'ToastGlass.dll')){throw 'Wrong ToastGlass module'}
    while([CapsuleCounters]::IsWindowVisible($hwnd) -and $timer.ElapsedMilliseconds -lt 12000){Start-Sleep -Milliseconds 50}
    if([CapsuleCounters]::IsWindowVisible($hwnd)){throw 'Capsule did not close'}
    $closed=$timer.ElapsedMilliseconds
    if(!$renderer.WaitForExit(30000)){throw 'Renderer did not unload'}
    $unload=$timer.ElapsedMilliseconds-$closed
    Start-Sleep -Milliseconds ([Math]::Max(0,60000-$unload))
    $samples+=Measure-CapsuleUse idle60 @($app) 3000
    $result=[pscustomobject]@{ExeSHA256=(Get-FileHash $exe).Hash;ToastSHA256=(Get-FileHash $loaded[0]).Hash
        EventRequestToVisibleHwndMs=$mapped;FirstChangedPixelMs=$optical;SameForeground=$sameFocus;ClosedMs=$closed;UnloadedAfterMs=$unload
        BackgroundGraphics=@($modules|Where-Object {$_ -in 'd3d11.dll','dcomp.dll','ToastGlass.dll','Microsoft.UI.Xaml.dll'})
        Samples=$samples}
    $result|ConvertTo-Json -Depth 6|Tee-Object -FilePath "$Run\measurements.json"
}finally{
    if(!$app.HasExited){$null=Invoke-CapsuleQA quit;$null=$app.WaitForExit(8000)}
}
