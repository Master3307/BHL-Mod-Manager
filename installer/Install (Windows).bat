@echo off
rem Installs the mods and their loader into Battleheart Legacy, or removes them again with "remove".
rem BHL_GAME can name the game folder if it isn't found by itself.
setlocal
title Battleheart Legacy Mods
set "FILES=%~dp0Files"
set "GAME=%BHL_GAME%"
if defined GAME goto found

rem Steam writes down all its library folders in one file. Its lines look like: "path"  "D:\\Games"
set "STEAM="
for /f "tokens=2,*" %%a in ('reg query "HKCU\Software\Valve\Steam" /v SteamPath 2^>nul') do set "STEAM=%%b"
if not defined STEAM set "STEAM=%ProgramFiles(x86)%\Steam"
set "STEAM=%STEAM:/=\%"
if exist "%STEAM%\steamapps\common\Battleheart Legacy\BHLegacy.exe" set "GAME=%STEAM%\steamapps\common\Battleheart Legacy"
if defined GAME goto found
if exist "%STEAM%\steamapps\libraryfolders.vdf" for /f "usebackq tokens=1,*" %%a in ("%STEAM%\steamapps\libraryfolders.vdf") do if "%%~a"=="path" call :library %%b

:found
if not exist "%GAME%\BHLegacy.exe" (
    echo Battleheart Legacy wasn't found. Install it in Steam first.
    goto end
)
echo Game: %GAME%
tasklist 2>nul | find /i "BHLegacy.exe" >nul
if not errorlevel 1 (
    echo Please quit the game first.
    goto end
)
if /i "%~1"=="remove" goto remove

if not exist "%FILES%\winhttp.dll" (
    echo The folder "Files" is missing. Unpack the whole zip first.
    goto end
)
rem A loader that is already there keeps its version and settings.
if exist "%GAME%\BepInEx\core\BepInEx.dll" if exist "%GAME%\winhttp.dll" goto mods
xcopy "%FILES%" "%GAME%" /e /i /y /q >nul
if errorlevel 1 goto failed
:mods
if not exist "%GAME%\BepInEx\plugins" mkdir "%GAME%\BepInEx\plugins"
for %%f in ("%FILES%\BepInEx\plugins\*.dll") do call :mod "%%f" "%%~nxf"
if defined FAILED goto failed
echo.
echo The mods are installed. Start the game as usual, and click the puzzle piece on the map to see them.
goto end

:remove
for %%f in ("%FILES%\BepInEx\plugins\*.dll") do (
    del /q "%GAME%\BepInEx\plugins\%%~nxf" 2>nul
    del /q "%GAME%\BepInEx\plugins\%%~nxf.off" 2>nul
)
dir /s /b "%GAME%\BepInEx\plugins\*.dll" "%GAME%\BepInEx\plugins\*.off" "%GAME%\BepInEx\patchers\*.dll" 2>nul | find "." >nul
if not errorlevel 1 (
    echo The mods are removed. The loader stays, because there are other mods.
    goto end
)
rmdir /s /q "%GAME%\BepInEx" 2>nul
for %%f in (winhttp.dll doorstop_config.ini .doorstop_version) do del /q "%GAME%\%%f" 2>nul
echo The mods and their loader are removed.
goto end

:library
set "PLACE=%~1"
set "PLACE=%PLACE:\\=\%"
if exist "%PLACE%\steamapps\common\Battleheart Legacy\BHLegacy.exe" set "GAME=%PLACE%\steamapps\common\Battleheart Legacy"
exit /b

rem Mods that were turned off in the mod manager stay off.
:mod
set "NAME=%~2"
if exist "%GAME%\BepInEx\plugins\%~2.off" set "NAME=%~2.off"
copy /y "%~1" "%GAME%\BepInEx\plugins\%NAME%" >nul || set "FAILED=1"
exit /b

:failed
echo The files couldn't be copied. Is the disk full, or is the game still running?
:end
if not defined BHL_QUIET pause
