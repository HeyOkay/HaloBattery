#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$RepositoryRoot = (Split-Path $PSScriptRoot -Parent),
    [string]$Version,
    [string]$Tag,
    [string]$ChangelogPath
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Read-SafeXml([string]$Path) {
    $settings = [Xml.XmlReaderSettings]::new()
    $settings.DtdProcessing = [Xml.DtdProcessing]::Prohibit
    $settings.XmlResolver = $null
    $reader = [Xml.XmlReader]::Create($Path, $settings)
    try {
        $document = [Xml.XmlDocument]::new()
        $document.XmlResolver = $null
        $document.Load($reader)
        return ,$document
    } finally { $reader.Dispose() }
}
function Assert-OnlyChildren($Node, [string[]]$Names) {
    foreach ($child in $Node.ChildNodes) {
        if ($child -is [Xml.XmlElement] -and $child.Name -cnotin $Names) {
            throw "Unexpected element '$($child.Name)' in '$($Node.Name)'."
        }
        if ($child -is [Xml.XmlText] -and ![string]::IsNullOrWhiteSpace($child.Value)) {
            throw "Unexpected text in '$($Node.Name)'."
        }
    }
}
$RepositoryRoot = [IO.Path]::GetFullPath($RepositoryRoot)
$props = Read-SafeXml (Join-Path $RepositoryRoot 'Directory.Build.props')
$versions = @($props.SelectNodes('/Project/PropertyGroup/HaloBatteryReleaseVersion'))
if ($versions.Count -ne 1) { throw 'Expected one canonical HaloBatteryReleaseVersion.' }
$canonical = $versions[0].InnerText.Trim()
if ($canonical -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+$') { throw 'Invalid canonical release version.' }
if ($Version -and $Version -cne $canonical) { throw "Requested version '$Version' differs from canonical '$canonical'." }
if ($Tag) {
    $stable = '^v' + [regex]::Escape($canonical) + '$'
    $preview = '^pre-' + [regex]::Escape($canonical) + '-[0-9a-f]{7}-[0-9]+-[0-9]+$'
    if ($Tag -cnotmatch $stable -and $Tag -cnotmatch $preview) { throw "Tag '$Tag' does not identify canonical version '$canonical'." }
}
$document = Read-SafeXml (Join-Path $RepositoryRoot 'src/HaloBattery.Core/Presentation/WhatsNewRelease.xml')
$root = $document.DocumentElement
if ($root.Name -cne 'WhatsNewRelease' -or $root.GetAttribute('version') -cne $canonical) {
    throw "What's New manifest version must equal canonical '$canonical'."
}
Assert-OnlyChildren $root @('Sections', 'Locales')
if (@($root.SelectNodes('Sections')).Count -ne 1 -or @($root.SelectNodes('Locales')).Count -ne 1) {
    throw 'Expected exactly one Sections and Locales element.'
}
if (!$ChangelogPath) { $ChangelogPath = Join-Path $RepositoryRoot 'CHANGELOG.md' }
$changelog = [IO.File]::ReadAllText($ChangelogPath).Replace("`r`n", "`n")
$heads = [regex]::Matches($changelog, '(?m)^## \[' + [regex]::Escape($canonical) + '\][^\n]*(?:\n|$)')
if ($heads.Count -ne 1) { throw "Expected exactly one CHANGELOG.md section [$canonical]." }
$head = $heads[0]
$rest = $changelog.Substring($head.Index + $head.Length)
$end = [regex]::Match($rest, '(?m)^## \[|^\[[^\]]+\]:')
$notes = $(if ($end.Success) { $rest.Substring(0, $end.Index) } else { $rest }).Trim() + "`n"
if ([string]::IsNullOrWhiteSpace($notes)) { throw 'Canonical changelog section is empty.' }
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($notes))).ToLowerInvariant()
if ($root.GetAttribute('changelogSectionSha256') -cne $hash) { throw "Canonical changelog section SHA256 differs from the reviewed manifest (current section: $hash). Review notes and translations before updating the pin." }

$catalogDirectory = Join-Path $RepositoryRoot 'src/HaloBattery.Core/Localization/Catalogs'
$catalogs = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
foreach ($file in Get-ChildItem -LiteralPath $catalogDirectory -Filter '*.json' -File) {
    $catalog = [IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json -AsHashtable
    $code = [string]$catalog['code']
    if ([string]::IsNullOrWhiteSpace($code) -or !$catalogs.TryAdd($code, $catalog)) { throw 'Missing or duplicate catalog locale code.' }
}
if ($catalogs.Count -eq 0) { throw 'No registered locale catalogs.' }
$sectionIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$headingKeys = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
$itemIds = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
Assert-OnlyChildren $root.Sections @('Section')
foreach ($section in $root.SelectNodes('Sections/Section')) {
    $id = $section.GetAttribute('id')
    $heading = $section.GetAttribute('headingKey')
    if ([string]::IsNullOrWhiteSpace($id) -or !$sectionIds.Add($id) -or !$heading.StartsWith('whatsnew.', [StringComparison]::Ordinal) -or !$headingKeys.Add($heading)) {
        throw 'Section ids and heading keys must be nonempty and unique.'
    }
    foreach ($catalog in $catalogs.Values) {
        if (!$catalog['messages'].Contains($heading) -or $catalog['messages'][$heading] -isnot [string] -or [string]::IsNullOrWhiteSpace([string]$catalog['messages'][$heading])) {
            throw "Section heading '$heading' is missing from locale '$($catalog['code'])'."
        }
    }
    Assert-OnlyChildren $section @('Item')
    $items = @($section.SelectNodes('Item'))
    if ($items.Count -eq 0) { throw "Section '$id' has no items." }
    foreach ($item in $items) {
        $itemId = $item.GetAttribute('id')
        if ([string]::IsNullOrWhiteSpace($itemId) -or !$itemIds.Add($itemId) -or $item.HasChildNodes) { throw 'Section item ids must be nonempty, unique and contain no content.' }
    }
}
if ($sectionIds.Count -eq 0) { throw 'No release sections.' }
$languages = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
Assert-OnlyChildren $root.Locales @('Locale')
$forbidden = '(?i)in\s+one\s+process|HaloBattery-CS|draft|commercial\s+license|в\s+одном\s+процессе|enlarged\s+Settings\s+icon\s+preview|увеличенное\s+превью\s+иконки'
foreach ($locale in $root.SelectNodes('Locales/Locale')) {
    $code = $locale.GetAttribute('code')
    if (!$catalogs.ContainsKey($code) -or !$languages.Add($code)) { throw "Unknown or duplicate manifest locale '$code'." }
    if ($locale.GetAttribute('version') -cne $canonical) { throw "Locale '$code' version must equal '$canonical'." }
    Assert-OnlyChildren $locale @('Item')
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($item in $locale.SelectNodes('Item')) {
        $id = $item.GetAttribute('id')
        if (!$itemIds.Contains($id) -or !$seen.Add($id)) { throw "Unknown or duplicate item '$id' in '$code'." }
        if (@($item.SelectNodes('*')).Count -ne 0 -or [string]::IsNullOrWhiteSpace($item.InnerText)) { throw "Empty or malformed item '$id' in '$code'." }
        if ($item.InnerText -cne $item.InnerText.Trim() -or @($item.InnerText.ToCharArray() | Where-Object { [char]::IsControl($_) }).Count) { throw "Whitespace or control character in item '$code/$id'." }
        if ([regex]::IsMatch($item.InnerText, $forbidden, [Text.RegularExpressions.RegexOptions]::CultureInvariant)) { throw "Stale release marker in '$code/$id'." }
    }
    if (!$seen.SetEquals($itemIds)) { throw "Locale '$code' has an incomplete item set." }
}
if (!$languages.SetEquals($catalogs.Keys)) { throw 'Manifest locales do not exactly match registered catalogs.' }
[pscustomobject]@{
    Version = $canonical
    NotesUrl = "https://github.com/HeyOkay/HaloBattery/releases/tag/v$canonical"
    Languages = @($languages | Sort-Object)
    Sections = @($sectionIds)
    ItemCount = $itemIds.Count
    ChangelogSectionSHA256 = $hash
    Passed = $true
}
