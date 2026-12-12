#Requires -Version 7.2
# README statistics only; never activates signing attribution without verified
# production payload/internal/installer signing and final verification jobs.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputDirectory, [string]$Repository = 'HeyOkay/HaloBattery')
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'Invalid repository name.' }
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($OutputDirectory)|Out-Null
function Read-GithubJson([string]$Path) {
    $headers=@{Accept='application/vnd.github+json';'User-Agent'='HaloBattery-README'}
    if($env:GH_TOKEN){$headers.Authorization='Bearer '+$env:GH_TOKEN}
    Invoke-RestMethod -Uri "https://api.github.com/repos/$Repository/$Path" -Headers $headers -TimeoutSec 30
}
function Find-VerifiedProductionRun {
    for($page=1;;$page++) {
        $response=Read-GithubJson "actions/workflows/release.yml/runs?status=success&per_page=100&page=$page"
        foreach($run in $response.workflow_runs) {
            if(($run.head_branch -cne 'main' -and $run.head_branch -cnotmatch '^v[0-9]+\.[0-9]+\.[0-9]+$') -or
                $run.head_repository.full_name -cne $Repository -or $run.status -cne 'completed' -or $run.conclusion -cne 'success'){continue}
            $jobs=Read-GithubJson "actions/runs/$($run.id)/jobs?per_page=100"
            $conclusions=@{};foreach($job in $jobs.jobs){$conclusions[$job.name]=$job.conclusion}
            if(@('release_sign_payload','release_sign_internal','release_sign_installer','signing_verify'|Where-Object {$conclusions[$_] -cne 'success'}).Count -eq 0) {
                return [ordered]@{run_id=$run.id;source_sha=$run.head_sha;url=$run.html_url}
            }
        }
        if(@($response.workflow_runs).Count -lt 100){return $null}
    }
}
[long]$total=0
for($page=1;;$page++) {
    $releases=@(Read-GithubJson "releases?per_page=100&page=$page")
    foreach($release in $releases){foreach($asset in $release.assets){$total+=[long]$asset.download_count}}
    if($releases.Count -lt 100){break}
}
$evidencePath=Join-Path $OutputDirectory 'signing-active.json'
$evidence=if(Test-Path -LiteralPath $evidencePath){[IO.File]::ReadAllText($evidencePath)|ConvertFrom-Json}else{$null}
if(-not $evidence){$evidence=Find-VerifiedProductionRun}
foreach($source in Get-ChildItem -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'docs/readme') -Filter 'signpath*.svg' -File) {
    $badge=if($evidence){[IO.File]::ReadAllText($source.FullName)}else{'<svg xmlns="http://www.w3.org/2000/svg" width="1" height="1"/>'}
    [IO.File]::WriteAllText((Join-Path $OutputDirectory $source.Name),$badge,[Text.UTF8Encoding]::new($false))
}
[IO.File]::WriteAllText($evidencePath,($evidence|ConvertTo-Json -Depth 4)+"`n",[Text.UTF8Encoding]::new($false))
$culture=[Globalization.CultureInfo]::InvariantCulture
$labels=@(
    @{Locale='en';Label='Downloads';Title='Total release asset downloads';Divider=91},
    @{Locale='ru';Label='Скачивания';Title='Всего скачиваний файлов выпусков';Divider=100},
    @{Locale='zh';Label='下载量';Title='发布文件的总下载量';Divider=64},
    @{Locale='compact';Label='';Title='Total release asset downloads';Divider=25}
)
foreach($label in $labels){foreach($theme in @('light','dark')){
    $value=if($total -ge 1000){($total/1000d).ToString('F1',$culture)+'k'}else{$total.ToString($culture)}
    $divider=$label.Divider;$width=$divider+46
    $foreground=if($theme -ceq 'dark'){'#D8F1DE'}else{'#234C30'}
    $labelElement=if($label.Label){'<text x="22" y="16">'+[Security.SecurityElement]::Escape($label.Label)+'</text>'}else{''}
    $displayWidth=($width/1.2d).ToString('0.######',$culture)
    $title=[Security.SecurityElement]::Escape($label.Title)
    $totalText=$total.ToString('N0',$culture)
    $badge=@"
<svg xmlns="http://www.w3.org/2000/svg" width="$displayWidth" height="24" viewBox="0 0 $width 28.8" preserveAspectRatio="xMidYMin meet" role="img" aria-labelledby="title">
  <title id="title">$title - $totalText</title>
  <rect x=".5" y=".5" width="$($width-1)" height="23" rx="7" fill="#A1E6B5" fill-opacity=".16" stroke="#75B88C"/>
  <g transform="translate(-2 -1)" fill="none" stroke="$foreground" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round">
    <path d="M14 6v9m-3-3 3 3 3-3M9 17v3h10v-3"/>
  </g>
  <path d="M$divider 5v14" stroke="#75B88C"/>
  <g font-family="Segoe UI, Microsoft YaHei, Arial, sans-serif" fill="$foreground" font-size="12">
    $labelElement
    <text x="$($divider+6)" y="16" font-weight="700">$value</text>
  </g>
</svg>
"@
    [IO.File]::WriteAllText((Join-Path $OutputDirectory "downloads-$($label.Locale)-$theme.svg"),$badge+"`n",[Text.UTF8Encoding]::new($false))
}}
Write-Host "Rendered download badges for $($total.ToString('N0',$culture)) release asset downloads"
