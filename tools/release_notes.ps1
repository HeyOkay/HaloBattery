#Requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v?[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [string]$OutputPath,
    [string]$Changelog=(Join-Path (Split-Path $PSScriptRoot -Parent) 'CHANGELOG.md')
)
$ErrorActionPreference='Stop'
$Version=$Version.TrimStart('v')
& (Join-Path $PSScriptRoot 'changelog.ps1') -CheckRelease
$null = & (Join-Path (Split-Path $PSScriptRoot -Parent) 'scripts/verify_whats_new.ps1') -Version $Version -ChangelogPath $Changelog
$text=[IO.File]::ReadAllText($Changelog).Replace("`r`n","`n")
$head=[regex]::Match($text,'(?m)^## \['+[regex]::Escape($Version)+'\][^\n]*\n')
if(!$head.Success){throw "CHANGELOG.md has no '## [$Version]' section; prepare release notes before tagging."}
$rest=$text.Substring($head.Index+$head.Length)
$end=[regex]::Match($rest,'(?m)^## \[|^\[[^\]]+\]:')
$notes=$(if($end.Success){$rest.Substring(0,$end.Index)}else{$rest}).Trim()+"`n"
if($OutputPath){[IO.File]::WriteAllText([IO.Path]::GetFullPath($OutputPath),$notes,[Text.UTF8Encoding]::new($false))}else{$notes}
