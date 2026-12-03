param([Parameter(Mandatory=$true)][string]$ReleaseTag,[Parameter(Mandatory=$true)][string]$PackagePath)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$p=(Resolve-Path -LiteralPath $PackagePath).Path
$zip=[IO.Compression.ZipFile]::OpenRead($p)
try {
  $entry=$zip.GetEntry('XIVClothPhysics.json')
  if(!$entry -or !$zip.GetEntry('XIVClothPhysics.dll')){throw 'Package missing plugin files'}
  $reader=[IO.StreamReader]::new($entry.Open())
  try{$m=$reader.ReadToEnd() | ConvertFrom-Json}finally{$reader.Dispose()}
}finally{$zip.Dispose()}
if($m.InternalName -ne 'XIVClothPhysics' -or $m.DalamudApiLevel -ne 13){throw 'Manifest mismatch'}
if($ReleaseTag -ne ('v'+$m.AssemblyVersion)){throw 'Tag/version mismatch'}
$url='https://github.com/Shiang1023/XIVClothPhysics/releases/download/'+$ReleaseTag+'/'+[IO.Path]::GetFileName($p)
$m | Add-Member -NotePropertyName DownloadLinkInstall -NotePropertyValue $url
$m | Add-Member -NotePropertyName DownloadLinkUpdate -NotePropertyValue $url
$m | Add-Member -NotePropertyName DownloadLinkTesting -NotePropertyValue $url
$m | Add-Member -NotePropertyName IsHide -NotePropertyValue $false
$m | Add-Member -NotePropertyName IsTestingExclusive -NotePropertyValue $false
$m | Add-Member -NotePropertyName TestingDalamudApiLevel -NotePropertyValue 13
$m | Add-Member -NotePropertyName TestingAssemblyVersion -NotePropertyValue $m.AssemblyVersion
$m | Add-Member -NotePropertyName LastUpdate -NotePropertyValue ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())
$m | Add-Member -NotePropertyName DownloadCount -NotePropertyValue 0
ConvertTo-Json -InputObject @($m) -Depth 10 | Set-Content -Encoding utf8 (Join-Path (Split-Path $p) 'repo.generated.json')
