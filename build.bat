@echo off
setlocal
cd /d "%~dp0"

echo.
echo  LandMark for Macro Deck - plugin build
echo  --------------------------------------
echo.

where dotnet >nul 2>nul
if errorlevel 1 goto :nosdk
dotnet --list-sdks | findstr /r /c:"^1[0-9]\." >nul
if errorlevel 1 goto :nosdk

rem Maintainer step: EVE's rules (EULA, ToS, Third Party Policies, Botting) must be unchanged since the last
rem review. The check script isn't part of the public repo, so this is skipped when it's missing.
if not exist "%~dp0..\..\tools\check-eula.ps1" goto :eulaskip
echo Checking EVE's EULA and rule pages for changes...
pwsh -NoProfile -File "%~dp0..\..\tools\check-eula.ps1"
if errorlevel 2 (
    echo Couldn't reach the EULA pages to check them. Continuing, but check them before releasing this build.
) else if errorlevel 1 (
    goto :eulachanged
)
echo.
:eulaskip

echo Installing or updating the Macro Deck plugin tools (preview)...
dotnet tool update --global MacroDeck.Plugin.Cli --prerelease >nul 2>nul
if errorlevel 1 dotnet tool install --global MacroDeck.Plugin.Cli --prerelease
if errorlevel 1 goto :failed
set "PATH=%PATH%;%USERPROFILE%\.dotnet\tools"

echo.
echo Building and packing the plugin...
pushd src\LandMark.MacroDeck
macrodeck-plugin build --output ..\..\artifacts --force
if errorlevel 1 (
  popd
  goto :failed
)
popd

echo.
echo Checking the package...
for %%f in (artifacts\*.macroDeckPlugin) do macrodeck-plugin validate --artifact "%%f"

rem Copy the package to this repository's output folder.
for %%o in ("%~dp0output") do set "OUT=%%~fo"
if not exist "%OUT%" mkdir "%OUT%"
copy /y "artifacts\*.macroDeckPlugin" "%OUT%\" >nul
if errorlevel 1 goto :failed

rem Open Explorer with the newest package selected.
set "LATEST="
for /f "delims=" %%f in ('dir /b /o-d "%OUT%\*.macroDeckPlugin"') do if not defined LATEST set "LATEST=%%f"
if defined LATEST start "" explorer.exe /select,"%OUT%\%LATEST%"

echo.
echo Done. The plugin package is in:
echo.
echo     %OUT%\%LATEST%
echo.
pause
exit /b 0

:nosdk
echo The .NET 10 SDK wasn't found. Install it from:
echo.
echo     https://dotnet.microsoft.com/download/dotnet/10.0
echo.
pause
exit /b 1

:failed
echo.
echo The build didn't finish. Copy the messages above and send them over so they can be fixed.
echo.
pause
exit /b 1

:eulachanged
echo.
echo A rule page changed since the last EULA review. Re-check the review and update
echo check-eula.ps1 before building.
echo.
pause
exit /b 1
