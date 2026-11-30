@echo off
rem Card V0: build the Development Mono player -> Builds\DevMono\VeyraCity.exe (also writes Logs\build_<timestamp>.log).
rem Batch mode cannot open a project that is already open in an Editor: close the Unity Editor first,
rem or use the menu Veyra > Build > Dev Mono inside the Editor.
rem Paths come from Tools\veyra_paths.cmd: the project is the folder above Tools; override with VEYRA_PROJECT, VEYRA_UNITY, VEYRA_TEMP.
setlocal
call "%~dp0veyra_paths.cmd" unity
if errorlevel 1 exit /b 2
set "TEMP=%VTEMP%"
set "TMP=%VTEMP%"
if not exist "%PROJECT%\Logs" mkdir "%PROJECT%\Logs"
echo Project: %PROJECT%
echo Unity:   %UNITY% (project version %UNITY_VERSION%)
echo Building Dev Mono player (log: %PROJECT%\Logs\unity_build.log) ...
rem LANES: one heavy process (Unity, build, game) at a time across checkouts; held for this cmd.exe (a caller holding it passes through)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0heavy_slot.ps1" -Action Acquire -Job build_dev -HolderParent
start "" /wait "%UNITY%" -batchmode -quit -projectPath "%PROJECT%" -executeMethod VeyraBuild.BuildDevMono -logFile "%PROJECT%\Logs\unity_build.log"
set RC=%ERRORLEVEL%
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0heavy_slot.ps1" -Action Release -HolderParent
if %RC%==0 (echo BUILD OK: "%PROJECT%\Builds\DevMono\VeyraCity.exe") else (echo BUILD FAILED with exit code %RC%: see "%PROJECT%\Logs\unity_build.log")
exit /b %RC%
