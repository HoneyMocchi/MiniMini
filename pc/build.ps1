# MiniMini 빌드 스크립트입니다. Visual Studio(또는 Build Tools)의 Roslyn csc로 .NET Framework 4.8용 단일 exe를 만듭니다.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$csc = $null
if (Test-Path $vswhere) { $csc = & $vswhere -latest -products * -find 'MSBuild\**\Roslyn\csc.exe' | Select-Object -First 1 }
if (-not $csc) { throw 'Roslyn csc.exe를 찾지 못했습니다. Visual Studio 또는 Build Tools가 필요합니다.' }

$ref = Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
if (-not (Test-Path (Join-Path $ref 'mscorlib.dll'))) { $ref = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319' }

# 아이콘은 src\Icons.cs가 그립니다(앱 안 트레이 아이콘 · 화면 로고와 같은 그림). 그 파일만 Add-Type으로 읽어 ico를 씁니다.
# Icons.cs를 고친 뒤에는 assets\MiniMini.ico를 지우고 빌드하면 다시 만듭니다.
$icon = Join-Path $root 'assets\MiniMini.ico'
if (-not (Test-Path $icon)) {
    Add-Type -Path (Join-Path $root 'src\Icons.cs') -ReferencedAssemblies System.Drawing
    [MiniMini.Icons]::WriteIco($icon)
    Write-Host "아이콘을 만들었습니다: $icon"
}

$out = Join-Path $root 'bin\MiniMini.exe'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

# 실행 중이면 끄고 덮어쓴 뒤, 빌드가 끝나면 다시 켭니다.
$running = @(Get-Process MiniMini -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $out })
$running | Stop-Process -Force
if ($running.Count -gt 0) { Start-Sleep -Milliseconds 300 }

$refs = 'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions', 'System.IO.Compression', 'System.IO.Compression.FileSystem' |
    ForEach-Object { '/r:' + (Join-Path $ref "$_.dll") }
$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

# 화면(web\app.html과 공용 스크립트)을 exe 안에 넣습니다. 리소스 이름은 "web/<상대 경로>"이고 Server.cs의 Asset()이 읽습니다.
$web = Join-Path (Split-Path $root) 'web'
# 동작마다 전체 프레임을 저장하는 대신 두 조명의 무손실 부품만 포함합니다.
$poses = @('poses/day-parts.webp','poses/night-parts.webp','poses/day-bounce.webp','poses/gold-bounce.webp','poses/night-bounce.webp')
$resources = @($poses) + @('app.html', 'attic.webp', 'midnight.webp', 'poses/field.webp', 'lib\achievements.js', 'lib\stats.js', 'lib\badge.js', 'lib\mock.js', 'lib\qr.js', 'lib\closet.js')
$resources += Get-ChildItem (Join-Path $web 'poses\closet') -Filter *.webp | ForEach-Object { 'poses/closet/' + $_.Name }
$resources = $resources | ForEach-Object {
    $f = Join-Path $web $_
    if (-not (Test-Path $f)) { throw "화면 파일이 없습니다: $f" }
    "/resource:$f,web/$($_ -replace '\\', '/')"
}

& $csc /nologo /noconfig /nostdlib+ /target:winexe /platform:anycpu /optimize+ /langversion:7.3 /codepage:65001 /warn:4 /nowarn:1701 `
    "/out:$out" "/win32manifest:$(Join-Path $root 'app.manifest')" "/win32icon:$icon" @refs @resources @sources
if ($LASTEXITCODE -ne 0) { throw "빌드 실패 (exit $LASTEXITCODE)" }
Write-Host "빌드 완료: $out"
if ($running.Count -gt 0) { Start-Process -FilePath $out; Write-Host '실행 중이던 MiniMini를 다시 켰습니다.' }
