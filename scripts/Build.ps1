param([Parameter(Mandatory=$true)][string]$DalamudLibPath)
$ErrorActionPreference='Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$lib=(Resolve-Path -LiteralPath $DalamudLibPath).Path
$dll=Join-Path $lib 'Dalamud.dll'
if(!(Test-Path $dll)){throw 'Dalamud.dll missing'}
$v=[System.Reflection.AssemblyName]::GetAssemblyName($dll).Version
if($v.Major -ne 13){throw "Expected API13 assembly; got $v"}
dotnet run --project tests/Cloth.Smoke -c Release
if($LASTEXITCODE -ne 0){throw 'Physics smoke tests failed'}
$stage=Join-Path $PWD 'dist/stage'
if(Test-Path $stage){Remove-Item -LiteralPath $stage -Recurse -Force}
dotnet build src/XIVClothPhysics/XIVClothPhysics.csproj -c Release "-p:DalamudLibPath=$lib" -o $stage
if($LASTEXITCODE -ne 0){throw 'Build failed; no package generated'}
$m=Get-Content -LiteralPath (Join-Path $stage 'XIVClothPhysics.json') -Raw -Encoding UTF8 | ConvertFrom-Json
if($m.DalamudApiLevel -ne 13){throw 'Manifest API mismatch'}
$actual=[System.Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'XIVClothPhysics.dll')).Version.ToString()
if($actual -ne $m.AssemblyVersion){throw "Assembly version mismatch: $actual"}
$zip=Join-Path $PWD "dist/XIVClothPhysics-$actual-api13.zip"
Compress-Archive -LiteralPath @((Join-Path $stage 'XIVClothPhysics.dll'),(Join-Path $stage 'XIVClothPhysics.json')) -DestinationPath $zip -Force
Get-FileHash -Algorithm SHA256 -LiteralPath $zip
