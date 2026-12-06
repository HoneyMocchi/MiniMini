# 진단 도구 빌드 스크립트입니다. Visual Studio(또는 Build Tools)의 Roslyn csc로 PenProbe.exe를 만듭니다.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$csc = $null
if (Test-Path $vswhere) { $csc = & $vswhere -latest -products * -find 'MSBuild\**\Roslyn\csc.exe' | Select-Object -First 1 }
if (-not $csc) { throw 'Roslyn csc.exe를 찾지 못했습니다. Visual Studio 또는 Build Tools가 필요합니다.' }

$ref = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (-not (Test-Path (Join-Path $ref 'mscorlib.dll'))) { $ref = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319' }
$refs = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms' | ForEach-Object { '/r:' + (Join-Path $ref "$_.dll") }

$out = Join-Path $root 'PenProbe.exe'
& $csc /nologo /noconfig /nostdlib+ /target:exe /platform:x64 /optimize+ /langversion:7.3 /codepage:65001 /warn:4 "/out:$out" @refs (Join-Path $root 'PenProbe.cs')
if ($LASTEXITCODE -ne 0) { throw "빌드 실패 (exit $LASTEXITCODE)" }
Write-Host "빌드 완료: $out"
