# 릴리스 묶음을 만듭니다: 빌드 → 셀프테스트 → dist\MiniMini-<버전>.zip(MiniMini.exe + README.md) + .sha256
# 앱 안 업데이트는 이 두 파일 이름 규칙에 기댑니다.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
& (Join-Path $root 'build.ps1')

$exe = Join-Path $root 'bin\MiniMini.exe'
$log = Join-Path $env:TEMP ('minimini-selftest-' + [guid]::NewGuid().ToString('N') + '.txt')
$p = Start-Process -FilePath $exe -ArgumentList '--selftest' -Wait -PassThru -NoNewWindow -RedirectStandardOutput $log
Get-Content $log -Encoding UTF8 | Write-Host
Remove-Item $log -ErrorAction SilentlyContinue
if ($p.ExitCode -ne 0) { throw "셀프테스트 실패 $($p.ExitCode)개" }

$ver = (Get-Item $exe).VersionInfo.ProductVersion
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$stage = Join-Path $dist "stage-$ver"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory $stage | Out-Null
Copy-Item $exe $stage
Copy-Item (Join-Path (Split-Path $root) 'README.md') $stage

$zip = Join-Path $dist "MiniMini-$ver.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
Remove-Item $stage -Recurse -Force
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[System.IO.File]::WriteAllText("$zip.sha256", "$hash  MiniMini-$ver.zip`n")
Write-Host "묶음 완료: $zip"
Write-Host "SHA-256: $hash"
