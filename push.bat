@echo off
rem Laedt BullBox auf GitHub hoch: vergleichen, nachfragen, Version, Beschreibung, Commit, Push.
rem Beim ersten Start wird Git in diesem Ordner eingerichtet. Ohne Nachfrage passiert nichts.
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul
cd /d "%~dp0"
title BullBox hochladen
set "OWNERREPO=bullworks-at/BullBox"
set "URL=https://github.com/%OWNERREPO%.git"
set "MSG=%TEMP%\bullbox-commit-%RANDOM%.txt"

rem --- Git suchen: PATH, Git fuer Windows, GitHub Desktop
set "GIT="
for /f "delims=" %%G in ('where git 2^>nul') do if not defined GIT set "GIT=%%G"
if not defined GIT if exist "%ProgramFiles%\Git\cmd\git.exe" set "GIT=%ProgramFiles%\Git\cmd\git.exe"
if not defined GIT for /d %%D in ("%LOCALAPPDATA%\GitHubDesktop\app-*") do if exist "%%D\resources\app\git\cmd\git.exe" set "GIT=%%D\resources\app\git\cmd\git.exe"
if not defined GIT goto kein_git
for %%P in ("%GIT%") do set "PATH=%%~dpP;%PATH%"

rem --- Erster Start: Git einrichten
if exist ".git" goto eingerichtet
echo Dieser Ordner ist noch kein Git-Projekt.
choice /c JN /m "Git hier einrichten und mit %OWNERREPO% verbinden"
if errorlevel 2 goto abbruch
git init -b main
if errorlevel 1 goto fehler

:eingerichtet
if exist ".git\index.lock" goto gesperrt
git remote get-url origin >nul 2>nul
if errorlevel 1 git remote add origin "%URL%"
set "BRANCH=main"
for /f "delims=" %%B in ('git symbolic-ref --short HEAD 2^>nul') do set "BRANCH=%%B"

echo.
echo 1. Vergleiche mit GitHub ...
git ls-remote origin >nul
if errorlevel 1 goto anlegen

:vergleichen
git fetch origin --quiet
if errorlevel 1 goto fehler
set "LOCAL="
set "REMOTE="
git rev-parse --verify --quiet HEAD >nul && set "LOCAL=1"
git rev-parse --verify --quiet "refs/remotes/origin/%BRANCH%" >nul && set "REMOTE=1"
if defined REMOTE if not defined LOCAL goto fremder_stand
set "BEHIND=0"
set "AHEAD=0"
if defined REMOTE for /f %%N in ('git rev-list --count "HEAD..origin/%BRANCH%"') do set "BEHIND=%%N"
if defined REMOTE for /f %%N in ('git rev-list --count "origin/%BRANCH%..HEAD"') do set "AHEAD=%%N"
if defined LOCAL if not defined REMOTE set "AHEAD=1"
if not "%BEHIND%"=="0" goto github_neuer

set "CHANGED="
for /f "delims=" %%F in ('git status --porcelain') do set "CHANGED=1"
if defined CHANGED goto geaendert
if "%AHEAD%"=="0" goto nichts
echo.
echo Es gibt gespeicherte Commits, die noch nicht auf GitHub sind.
choice /c JN /m "Jetzt hochladen"
if errorlevel 2 goto abbruch
goto hochladen

:geaendert
echo.
echo Unterschiede (M = geaendert, D = geloescht, ?? = neu):
git -c core.quotepath=false status --short --untracked-files=all
echo.
choice /c JN /m "Diese Dateien hochladen"
if errorlevel 2 goto abbruch
git config user.email >nul
if errorlevel 1 goto kein_name

echo.
echo 2. Version
set "VER="
for /f "delims=" %%V in ('powershell -NoProfile -Command "[regex]::Match([IO.File]::ReadAllText('BullBox.csproj'), '<Version>([0-9.]+)</Version>').Groups[1].Value"') do set "VER=%%V"
if not defined VER goto beschreibung
echo Aktuelle Version: %VER%
set "PART="
choice /c NKMG /m "Erhoehen? N = nein, K = kleine Korrektur, M = neue Funktionen, G = grosse Version"
if errorlevel 4 set "PART=0"
if not defined PART if errorlevel 3 set "PART=1"
if not defined PART if errorlevel 2 set "PART=2"
if not defined PART goto beschreibung
powershell -NoProfile -Command "$f=(Resolve-Path 'BullBox.csproj').Path; $i=[int]$env:PART; $n=[int[]]($env:VER.Split('.')); $n[$i]++; for($k=$i+1; $k -lt $n.Length; $k++){$n[$k]=0}; $v=$n -join '.'; $t=[IO.File]::ReadAllText($f).Replace('<Version>'+$env:VER+'</Version>','<Version>'+$v+'</Version>'); [IO.File]::WriteAllText($f,$t); Write-Host ('Neue Version: '+$v)"
if errorlevel 1 goto fehler

:beschreibung
echo.
echo 3. Beschreibung
powershell -NoProfile -Command "$t=Read-Host 'Was ist neu? (leer = Datum und Uhrzeit)'; if(-not $t.Trim()){$t='Stand '+(Get-Date -Format 'dd.MM.yyyy HH:mm')}; [IO.File]::WriteAllText($env:MSG,$t)"
if errorlevel 1 goto fehler
git add -A
if errorlevel 1 goto fehler
git commit --quiet -F "%MSG%"
if errorlevel 1 goto fehler

:hochladen
echo.
echo 4. Lade hoch ...
git push -u origin "%BRANCH%"
if errorlevel 1 goto fehler
echo.
echo Fertig: https://github.com/%OWNERREPO%
goto ende

rem --- Repository auf GitHub fehlt oder ist nicht erreichbar
:anlegen
echo.
echo %OWNERREPO% ist nicht erreichbar (Grund siehe oben).
echo Entweder gibt es das Repository noch nicht, oder Internet bzw. Anmeldung fehlen.
where gh >nul 2>nul
if errorlevel 1 goto von_hand
echo.
choice /c POA /m "Neu anlegen? P = privat, O = oeffentlich, A = abbrechen"
if errorlevel 3 goto abbruch
if errorlevel 2 goto oeffentlich
gh repo create "%OWNERREPO%" --private
if errorlevel 1 goto fehler
goto vergleichen
:oeffentlich
gh repo create "%OWNERREPO%" --public
if errorlevel 1 goto fehler
goto vergleichen

:von_hand
echo.
echo Falls es noch fehlt: auf https://github.com/new anlegen, Name "BullBox",
echo ohne README, .gitignore und Lizenz. Danach push.bat noch einmal starten.
goto ende

:kein_git
echo Git wurde nicht gefunden. Installiere GitHub Desktop oder Git fuer Windows.
goto ende
:kein_name
echo Git kennt deinen Namen noch nicht. In GitHub Desktop unter File - Options - Git eintragen.
goto ende
:gesperrt
echo Git ist gesperrt (.git\index.lock). Schliesse GitHub Desktop und versuche es noch einmal.
echo Bleibt die Meldung, laeuft kein Git mehr und du kannst die Datei loeschen:
echo   del "%~dp0.git\index.lock"
goto ende
:fremder_stand
echo.
echo Auf GitHub liegt schon ein erster Stand mit diesen Dateien:
git -c core.quotepath=false ls-tree -r --name-only "origin/%BRANCH%"
echo.
echo Beim Uebernehmen bleiben deine Dateien hier unveraendert, nur fehlende kommen dazu.
choice /c JN /m "Diesen Stand als Grundlage uebernehmen"
if errorlevel 2 goto abbruch
git reset --quiet "origin/%BRANCH%"
if errorlevel 1 goto fehler
git checkout-index --all --quiet
goto vergleichen
:github_neuer
echo GitHub hat %BEHIND% Aenderung(en), die hier fehlen. Bitte zuerst in GitHub Desktop "Pull origin" ausfuehren.
goto ende
:nichts
echo Keine Unterschiede, alles ist schon auf GitHub.
goto ende
:abbruch
echo Abgebrochen, es wurde nichts hochgeladen.
goto ende
:fehler
echo.
echo Das hat nicht geklappt, siehe Meldung oben.

:ende
if exist "%MSG%" del "%MSG%"
echo.
pause
