@echo off
chcp 65001 >nul
cd /d "%~dp0"
rem 펜 · 필압 시험입니다. 두 번 누르면 MiniMini의 실제 측정 코드(--pentest)로 120초 동안 1초마다 보여 줍니다.
rem   pen-test.cmd 60          : 60초 동안
rem   pen-test.cmd --probe     : PenProbe(장치 목록 · 경로별 보고 수 · probe.log)로 정밀 진단
rem   pen-test.cmd --probe --histlog "로그 경로" : 포토샵 작업 내역 로그까지

if /i "%~1"=="--probe" goto probe

set EXE=..\pc\bin\MiniMini.exe
if not exist "%EXE%" (
  powershell -NoProfile -ExecutionPolicy Bypass -File ..\pc\build.ps1
  if errorlevel 1 ( pause & exit /b 1 )
)
set SEC=%~1
if "%SEC%"=="" set SEC=120
echo.
echo  이 창은 그대로 두고 포토샵으로 가서 펜으로 그려 보십시오.
echo  - 닿음 : 그 1초 동안 펜촉이 닿은 횟수    필압 : 그 1초 동안 가장 센 필압(인튜어스 프로 최대 8191)
echo  - 디지타이저 · 펜서명 : Windows Ink 길    와콤마우스 : Wintab(Ink 끔) 길    인정 : 앱이 그림 시간으로 셀지
echo.
start "" /wait /b "%EXE%" --pentest %SEC%
echo.
pause
exit /b 0

:probe
shift
if not exist PenProbe.exe (
  powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
  if errorlevel 1 ( pause & exit /b 1 )
)
PenProbe.exe --seconds 120 %1 %2 %3 %4
echo.
echo  결과를 probe.log에 저장했습니다: %~dp0probe.log
pause
