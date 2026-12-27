@echo off
rem Baut BullBox.exe in den Ordner "publish" und startet sie.
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 (
    echo Das .NET 10 SDK fehlt. Download: https://dotnet.microsoft.com/download
    pause
    exit /b 1
)

rem Laufende BullBox schliessen, sonst kann die EXE nicht ersetzt werden
taskkill /IM BullBox.exe >nul 2>nul
:warten
tasklist /FI "IMAGENAME eq BullBox.exe" 2>nul | find /I "BullBox.exe" >nul
if not errorlevel 1 (
    echo BullBox ist noch offen. Bitte dort speichern und schliessen ...
    ping -n 3 127.0.0.1 >nul
    goto warten
)

rem Neueste Version der Designvorlage holen (siehe bullworks-design.json); ohne sie wird mit der vorhandenen gebaut
if exist "%~dp0bullworks-design.json" (
  powershell -NoProfile -ExecutionPolicy Bypass -Command "$p='%~dp0'.TrimEnd('\'); $d=$p; while ($d -and -not (Test-Path (Join-Path $d 'bullworks-design\design-update.ps1'))) { $d = Split-Path $d -Parent }; if ($d) { & (Join-Path $d 'bullworks-design\design-update.ps1') -Project $p; exit $LASTEXITCODE } else { Write-Host 'Designvorlage: Ordner bullworks-design nicht gefunden - bitte das Repo bullworks-design neben deine Projekte klonen.'; exit 1 }"
)

dotnet publish BullBox.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 (
    echo.
    echo Der Build ist fehlgeschlagen. Bitte die Meldungen oben kopieren.
    pause
    exit /b 1
)

start "" "publish\BullBox.exe"
