# 와콤 드라이버의 "Windows Ink 사용"을 켜고 끄는 시험용 스크립트입니다. MiniMini가 두 경우 모두 펜을 알아보는지 확인할 때 씁니다.
#   wacom-ink.ps1            : 지금 상태
#   wacom-ink.ps1 off | on   : 끄기 / 켜기 (관리자 권한으로 와콤 서비스를 잠깐 껐다 켭니다. 펜이 몇 초 멈춥니다)
#   wacom-ink.ps1 restore    : 처음 바꾸기 전 설정 파일로 되돌리기
# 처음 바꿀 때 원래 설정을 Wacom_Tablet.minimini-backup.dat로 한 번만 남깁니다.
param([ValidateSet('status', 'on', 'off', 'restore')][string]$Mode = 'status', [string]$Dir = (Join-Path $env:APPDATA 'WTablet'))
$ErrorActionPreference = 'Stop'
$dat = Join-Path $Dir 'Wacom_Tablet.dat'
$backup = Join-Path $Dir 'Wacom_Tablet.minimini-backup.dat'
$service = 'WTabletServicePro'
$pattern = '<WinUseInk type="bool">(true|false)</WinUseInk>'

function Show-State {
    $text = [IO.File]::ReadAllText($dat, [Text.Encoding]::UTF8)
    $vals = @([regex]::Matches($text, $pattern) | ForEach-Object { $_.Groups[1].Value })
    $state = if ($vals.Count -eq 0) { '설정 항목 없음' } elseif ($vals -notcontains 'false') { '켜짐' } elseif ($vals -notcontains 'true') { '꺼짐' } else { '섞임' }
    Write-Host ("와콤 Windows Ink: {0} ({1}개 항목)" -f $state, $vals.Count)
}

if (-not (Test-Path $dat)) { throw "와콤 설정 파일이 없습니다: $dat" }
if ($Mode -eq 'status') { Show-State; return }

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) {
    # 서비스를 멈추려면 관리자 권한이 필요합니다. 같은 사용자의 설정 폴더를 넘겨서 다시 실행합니다.
    $p = Start-Process powershell -Verb RunAs -Wait -PassThru -WindowStyle Hidden -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", $Mode, '-Dir', "`"$Dir`"")
    if ($p.ExitCode -ne 0) { throw "관리자 실행 실패 (exit $($p.ExitCode))" }
    Show-State
    return
}

# 서비스를 멈추면 드라이버가 지금 설정을 파일에 써 두므로, 반드시 멈춘 뒤에 고칩니다.
Stop-Service $service -Force
for ($i = 0; $i -lt 50 -and (Get-Process Wacom_Tablet, Wacom_TabletUser -ErrorAction SilentlyContinue); $i++) { Start-Sleep -Milliseconds 200 }
try {
    if (-not (Test-Path $backup)) { Copy-Item $dat $backup }
    if ($Mode -eq 'restore') { Copy-Item $backup $dat -Force }
    else {
        $want = if ($Mode -eq 'on') { 'true' } else { 'false' }
        $text = [IO.File]::ReadAllText($dat, [Text.Encoding]::UTF8)
        $text = [regex]::Replace($text, $pattern, "<WinUseInk type=`"bool`">$want</WinUseInk>")
        [IO.File]::WriteAllText($dat, $text, (New-Object Text.UTF8Encoding($false)))
    }
}
finally { Start-Service $service }
