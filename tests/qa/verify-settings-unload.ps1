#Requires -Version 7.2
# Opt-in NativeAOT live regression. QA opens without activation; WM_CLOSE targets only the verified child HWND.
# All evidence/profile writes are confined to a fresh D: run; no real devices, input injection, forced GC or Kill.
param([Parameter(Mandatory)][string]$Publish,[Parameter(Mandatory)][string]$Run,[ValidateRange(1,3)][int]$Cycles=2,[ValidateRange(46,90)][int]$DeadlineSeconds=60,[switch]$Licenses,[Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{64}$')][string]$ExpectedExeSHA256)
$ErrorActionPreference='Stop'
$taskRoot=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Run)).TrimEnd('\','/')
$Run=[IO.Path]::GetFullPath($Run)
if($Run -notmatch '^[dD]:\\' -or $Run.StartsWith('D:\Program Files\',[StringComparison]::OrdinalIgnoreCase) -or !$Run.StartsWith($taskRoot+'\',[StringComparison]::OrdinalIgnoreCase) -or (Test-Path -LiteralPath $Run)){throw 'Use a fresh task D evidence directory'}
foreach($path in @($Run,$Publish)){for($cursor=[IO.Path]::GetFullPath($path);$cursor;$cursor=[IO.Path]::GetDirectoryName($cursor)){$entry=Get-Item -LiteralPath $cursor -Force -ErrorAction SilentlyContinue;if($entry -and ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Reparse path refused'}}}
$Publish=[IO.Path]::GetFullPath($Publish)
if($Publish -notmatch '^[dD]:\\' -or $Publish.StartsWith('D:\Program Files\',[StringComparison]::OrdinalIgnoreCase)){throw 'Use an isolated D publication, never the installed application'}
$exe=Join-Path $Publish 'HaloBattery.exe';$sha=(Get-FileHash $exe -Algorithm SHA256).Hash
if($sha -ine $ExpectedExeSHA256){throw 'Candidate SHA-256 differs from the intended exact executable'}
$null=New-Item -ItemType Directory -Path $Run
$profile=Join-Path $Run 'feature-profile-unload';$null=New-Item -ItemType Directory -Path $profile
$nonce='unload_'+[guid]::NewGuid().ToString('N');$app=$null;$pipeName=$null;$outFile=$null;$errFile=$null;$outCopy=$null;$errCopy=$null
$samples=[Collections.Generic.List[object]]::new();$cyclesDone=[Collections.Generic.List[object]]::new();$errors=[Collections.Generic.List[string]]::new()
Add-Type -TypeDefinition 'using System;using System.Runtime.InteropServices;public static class UnloadResourceCounters{[DllImport("user32.dll")]public static extern uint GetGuiResources(IntPtr h,uint flags);[DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();[DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);[DllImport("user32.dll")]public static extern bool PostMessageW(IntPtr hwnd,uint msg,UIntPtr w,IntPtr l);public static uint Owner(IntPtr hwnd){uint p;GetWindowThreadProcessId(hwnd,out p);return p;}public static uint ForegroundPid(){uint p;GetWindowThreadProcessId(GetForegroundWindow(),out p);return p;}}'
function Save([string]$name,$value){[IO.File]::WriteAllText((Join-Path $Run $name),($value|ConvertTo-Json -Depth 20),[Text.UTF8Encoding]::new($false))}
function Q([string]$command,[hashtable]$values=@{}){
 $request=@{nonce=$nonce;command=$command};foreach($e in $values.GetEnumerator()){$request[$e.Key]=$e.Value}
 $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$pipeName,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
 try{$pipe.Connect(15000);$reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false),$false,4096,$true);$writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false),4096,$true);$writer.AutoFlush=$true;$writer.WriteLine(($request|ConvertTo-Json -Compress));$line=$reader.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(25)).GetAwaiter().GetResult();if(!$line){throw 'Empty QA reply'};$reply=$line|ConvertFrom-Json;if(!$reply.ok){throw "QA $command failed: $($reply.error)"};return $reply.result}finally{$pipe.Dispose()}
}
function Sample([string]$stage,[Diagnostics.Process]$process){$process.Refresh();if($process.HasExited){return};$pidValue=$process.Id;$modules=@($process.Modules|ForEach-Object {$_.ModuleName});$r=[pscustomobject]@{Utc=[DateTimeOffset]::UtcNow.ToString('O');Stage=$stage;Pid=$pidValue;PrivateBytes=$process.PrivateMemorySize64;WorkingSetBytes=$process.WorkingSet64;Handles=$process.HandleCount;GDI=[UnloadResourceCounters]::GetGuiResources($process.Handle,0);USER=[UnloadResourceCounters]::GetGuiResources($process.Handle,1);Threads=$process.Threads.Count;Modules=$modules;ForegroundIsTestProcess=([UnloadResourceCounters]::ForegroundPid() -eq $pidValue)};$samples.Add($r);Save 'samples.json' $samples.ToArray();if($r.ForegroundIsTestProcess){throw 'Isolated QA window unexpectedly became foreground'};return $r}
try{
 $start=[Diagnostics.ProcessStartInfo]::new($exe);$start.UseShellExecute=$false;$start.CreateNoWindow=$true;$start.WindowStyle='Hidden';$start.WorkingDirectory=$Publish;$start.RedirectStandardOutput=$true;$start.RedirectStandardError=$true
 foreach($name in @($start.Environment.Keys|Where-Object {$_ -like 'HALOBATTERY_*'})){$null=$start.Environment.Remove($name)}
 $start.Environment['HALOBATTERY_SHELL_QA_TOKEN']=$nonce;$start.Environment['HALOBATTERY_FEATURE_QA_TOKEN']=$nonce;$start.Environment['HALOBATTERY_FEATURE_QA_PROFILE']=$profile;$start.Environment['HALOBATTERY_SHELL_QA_OUTPUT']=$Run
 foreach($arg in @('--demo-tray','--verbose','--profile-dir',$profile,'--run-for','360','--report',(Join-Path $Run 'report.json'))){$start.ArgumentList.Add($arg)}
 $app=[Diagnostics.Process]::Start($start);$pipeName="HaloBattery.ShellQa.$($app.Id).$nonce"
 $outFile=[IO.File]::Open((Join-Path $Run 'stdout.log'),'CreateNew','Write','ReadWrite');$errFile=[IO.File]::Open((Join-Path $Run 'stderr.log'),'CreateNew','Write','ReadWrite');$outCopy=$app.StandardOutput.BaseStream.CopyToAsync($outFile);$errCopy=$app.StandardError.BaseStream.CopyToAsync($errFile)
 $null=Q 'native-child-state';$null=Sample 'parent-baseline' $app
 $previousChild=0
 for($i=1;$i -le $Cycles;$i++){
  $state=Q 'feature-settings' @{page=$(if($Licenses){'about'}else{'general'});key='demo:mouse'};Save "cycle-$i-open.json" $state
  if(!$state.UiPid){throw 'Expected Settings child'};$child=[Diagnostics.Process]::GetProcessById([int]$state.UiPid);$null=$child.Handle
  $childPath=$child.MainModule.FileName;if(![StringComparer]::OrdinalIgnoreCase.Equals($childPath,$exe) -or (Get-FileHash $childPath).Hash -cne $sha){throw 'Child exact EXE mismatch'}
  if($child.Id -eq $previousChild){throw 'Expected a fresh child after prior unload'};$previousChild=$child.Id
  $before=Sample "cycle-$i-open-child" $child;$null=Sample "cycle-$i-open-parent" $app
  if($Licenses){
   $license=Q 'feature-parity-invoke' @{labelKey='settings.iconify_licenses';action='invoke'}
   $ready=[Diagnostics.Stopwatch]::StartNew()
   while(!$license.Settings.LicenseDialogOpen -and $ready.Elapsed.TotalSeconds -lt 7){Start-Sleep -Milliseconds 100;$license=Q 'feature-parity-snapshot'}
   Save "cycle-$i-license-before-close.json" $license
   if(!$license.Settings.LicenseDialogOpen){throw 'Expected real Authors and licenses dialog before native close'}
  }
  $windowHandle=[IntPtr][long]$state.Settings.Hwnd
  if($windowHandle -eq [IntPtr]::Zero -or [UnloadResourceCounters]::Owner($windowHandle) -ne $child.Id){throw 'Settings HWND ownership mismatch'}
  if(![UnloadResourceCounters]::PostMessageW($windowHandle,0x10,[UIntPtr]::Zero,[IntPtr]::Zero)){throw 'Own Settings WM_CLOSE failed'}
  Save "cycle-$i-close.json" @{Method='PostMessageW WM_CLOSE lifecycle control; no input or activation';ChildPid=$child.Id;Hwnd=$windowHandle.ToInt64()}
  $clock=[Diagnostics.Stopwatch]::StartNew();$exited=$false;$hiddenSampled=$false
  while($clock.Elapsed.TotalSeconds -lt $DeadlineSeconds){
   $child.Refresh();if($child.HasExited){$exited=$true;break}
   if(!$hiddenSampled -and $clock.Elapsed.TotalSeconds -ge 15){$null=Sample "cycle-$i-hidden-child-plus15s" $child;$null=Sample "cycle-$i-hidden-parent-plus15s" $app;$hiddenSampled=$true}
   Start-Sleep -Milliseconds 250
  }
  $native=Q 'native-child-state';Save "cycle-$i-native-state.json" $native
  $after=Sample "cycle-$i-after-idle-parent" $app
  $result=[pscustomobject]@{Cycle=$i;ChildPid=$child.Id;ChildPath=$childPath;SHA256=$sha;ElapsedAfterCloseSeconds=$clock.Elapsed.TotalSeconds;Exited=$exited;ExitCode=$(if($exited){$child.ExitCode}else{$null});ParentAlive=!$app.HasExited;ParentReportsNoChild=!$native.UiRunning;UiLaunchCount=$native.UiLaunchCount;ChildBeforeClose=$before;ParentAfterClose=$after}
  $cyclesDone.Add($result);Save 'cycles.json' $cyclesDone.ToArray();Write-Output "Cycle $i child=$($child.Id) exited=$exited seconds=$($clock.Elapsed.TotalSeconds)"
  if(!$exited){$null=Sample "cycle-$i-stuck-child" $child;$child.Dispose();throw 'Settings child did not unload before deadline'}
  if($child.ExitCode -ne 0 -or $native.UiRunning){throw 'Child exit/reference cleanup failed'};$child.Dispose()
 }
 Start-Sleep -Seconds 15;$null=Sample 'parent-after-unload-plus15s' $app
}catch{$errors.Add($_.Exception.ToString())}finally{
 if($app){$app.Refresh();if(!$app.HasExited){try{$null=Q 'quit';$null=$app.WaitForExit(35000)}catch{$errors.Add('Graceful test cleanup: '+$_)}}}
 if($outCopy){try{$null=$outCopy.Wait(5000)}catch{};$outFile.Dispose()};if($errCopy){try{$null=$errCopy.Wait(5000)}catch{};$errFile.Dispose()}
 $done=$app -and $app.HasExited
 $receipt=[ordered]@{Passed=($errors.Count -eq 0 -and $cyclesDone.Count -eq $Cycles -and $done -and $app.ExitCode -eq 0);Candidate=$exe;SHA256=$sha;ParentPid=$(if($app){$app.Id}else{$null});ParentExitCode=$(if($done){$app.ExitCode}else{$null});Cycles=$cyclesDone.ToArray();Samples=$samples.ToArray();Errors=$errors.ToArray();NoKill=$true;NoInputInjection=$true;ProtectedInstalledProcessesNotTouched=$true;LicensesOpenAtClose=[bool]$Licenses;OwnParentStillRunning=($app -and !$done)}
 Save 'receipt.json' $receipt;if($app){$app.Dispose()}
}
if(!$receipt.Passed){exit 1}