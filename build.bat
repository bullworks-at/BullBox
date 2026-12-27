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

rem Pruefen, ob sich die Designvorlage geaendert hat (GitHub und lokaler Ordner bullworks-design)
powershell -NoProfile -ExecutionPolicy Bypass -File "Design\design-pruefen.ps1"

dotnet publish BullBox.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
if errorlevel 1 (
    echo.
    echo Der Build ist fehlgeschlagen. Bitte die Meldungen oben kopieren.
    pause
    exit /b 1
)

start "" "publish\BullBox.exe"
