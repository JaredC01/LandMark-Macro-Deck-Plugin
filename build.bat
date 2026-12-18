@echo off
setlocal
cd /d "%~dp0" || exit /b 1
echo LandMark for Macro Deck - plugin build
set "PATH=%PATH%;%USERPROFILE%\.dotnet\tools"
set "PS=powershell.exe"
where pwsh.exe >nul 2>nul && set "PS=pwsh.exe"
rem Windows PowerShell blocks unsigned scripts by default; this one runs from the folder you built from.
"%PS%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-plugin.ps1"
if not "%ERRORLEVEL%"=="0" (
    echo Plugin build failed. See the messages above.
    pause
    exit /b 1
)
pause
exit /b 0
