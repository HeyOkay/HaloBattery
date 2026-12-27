#Requires -Version 7.2
# Run only against an isolated build. Uses two silent Windows notifications with
# unique synthetic keys. Never list user content or clear an app's entire history.
param([Parameter(Mandatory)][string]$Publish,[Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$Publish=[IO.Path]::GetFullPath($Publish)
$Run=[IO.Path]::GetFullPath($Run)
if(Test-Path -LiteralPath $Run){throw 'Use a fresh output directory'}
$exe=Join-Path $Publish 'HaloBattery.exe'
$profile=Join-Path $Run 'profile'
$null=New-Item -ItemType Directory -Path $profile
$nonce='history_'+[guid]::NewGuid().ToString('N')
$devices=@{ A=[guid]::NewGuid(); B=[guid]::NewGuid() }
$results=[Collections.Generic.List[object]]::new()

function Invoke-HistoryQA([string]$command,[hashtable]$values=@{}){
    $pipe=[IO.Pipes.NamedPipeClientStream]::new('.',$pipeName,[IO.Pipes.PipeDirection]::InOut,[IO.Pipes.PipeOptions]::Asynchronous)
    try{
        $pipe.Connect(15000)
        $reader=[IO.StreamReader]::new($pipe,[Text.UTF8Encoding]::new($false))
        $writer=[IO.StreamWriter]::new($pipe,[Text.UTF8Encoding]::new($false))
        $writer.AutoFlush=$true
        $writer.WriteLine(((@{nonce=$nonce;command=$command}+$values)|ConvertTo-Json -Compress))
        $reply=$reader.ReadLineAsync().WaitAsync([TimeSpan]::FromSeconds(20)).GetAwaiter().GetResult()|ConvertFrom-Json
        if(!$reply.ok){throw "QA $command failed: $($reply.error)"}
        return $reply.result
    }finally{$pipe.Dispose()}
}

function Confirm-Warning([string]$device,[string]$action,[int]$count,[bool]$critical){
    $timer=[Diagnostics.Stopwatch]::StartNew()
    $operation=$action
    do{
        $reply=Invoke-HistoryQA 'toast-history' @{sample=$devices[$device].ToString('N');action=$operation}
        if(!$reply.UiPid -or (Get-Process -Id $reply.UiPid).Path -ine $exe){throw 'Wrong UI executable'}
        if($reply.Count -eq $count -and $reply.Critical -eq $critical){break}
        if($timer.Elapsed.TotalSeconds -ge 5){throw "$device $action returned $($reply.Count) entries, critical=$($reply.Critical)"}
        # Only poll the read side. Never repeat a write to get a passing result.
        $operation='inspect'
        Start-Sleep -Milliseconds 100
    }while($true)
    $results.Add([pscustomobject]@{Device=$device;Action=$action;Count=$reply.Count;Critical=$reply.Critical;ElapsedMs=$timer.ElapsedMilliseconds})
    $results|ConvertTo-Json -AsArray|Set-Content -LiteralPath (Join-Path $Run 'history.json')
}

$start=[Diagnostics.ProcessStartInfo]::new($exe)
$start.UseShellExecute=$false
$start.CreateNoWindow=$true
$start.WindowStyle='Hidden'
$start.WorkingDirectory=$Publish
foreach($name in @($start.Environment.Keys|Where-Object {$_ -like 'HALOBATTERY_*'})){$null=$start.Environment.Remove($name)}
$start.Environment['HALOBATTERY_SHELL_QA_TOKEN']=$nonce
foreach($arg in @('--demo-tray','--profile-dir',$profile,'--run-for','120')){$start.ArgumentList.Add($arg)}
$app=[Diagnostics.Process]::Start($start)
$pipeName="HaloBattery.ShellQa.$($app.Id).$nonce"
$clean=$false
try{
    Confirm-Warning A low 1 $false
    Confirm-Warning B low 1 $false
    Confirm-Warning A critical 1 $true
    Confirm-Warning A critical 1 $true
    Confirm-Warning B inspect 1 $false
    Confirm-Warning A clear 0 $false
    Confirm-Warning A clear 0 $false
    Confirm-Warning B inspect 1 $false
    Confirm-Warning B clear 0 $false
    $clean=$true
    $results
}finally{
    if(!$app.HasExited){
        if(!$clean){
            foreach($id in $devices.Values){
                try{$null=Invoke-HistoryQA 'toast-history' @{sample=$id.ToString('N');action='clear'}}
                catch{Write-Warning "Could not remove test record $id. $_"}
            }
        }
        $null=Invoke-HistoryQA 'quit'
        if(!$app.WaitForExit(15000)){throw 'Demo tray did not exit'}
    }
    if($app.ExitCode){throw "Demo tray exited with code $($app.ExitCode)"}
    $app.Dispose()
}
