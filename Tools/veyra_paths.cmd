@echo off
rem Roadmap E0.1: shared path setup for build_dev.cmd, build_release.cmd and run_autotest.cmd.
rem Call it after setlocal and stop on an error:
rem   call "%~dp0veyra_paths.cmd"         sets PROJECT
rem   call "%~dp0veyra_paths.cmd" unity   also checks the project and Unity, and sets UNITY_VERSION, UNITY and VTEMP
rem Exit code 2, with a message, when a path is wrong. Each default can be overridden by an environment variable
rem (set it once with setx, then open a new terminal), for example: setx VEYRA_UNITY "D:\Unity\Editors\6000.6.8f1\Editor\Unity.exe"
rem   VEYRA_PROJECT  the Unity project folder. Default: the folder that holds this Tools folder (E:\VeyraCity on the original PC).
rem   VEYRA_UNITY    Unity.exe. Default: E:\Unity\Editors\<version>\Editor\Unity.exe, else Unity Hub's default folder
rem                  %ProgramFiles%\Unity\Hub\Editor\<version>\Editor\Unity.exe; <version> is read from ProjectSettings\ProjectVersion.txt.
rem   VEYRA_TEMP     TEMP and TMP for the Unity job. Default: \Temp on the project's drive (E:\Temp on the original PC).
rem No goto labels on purpose: the repo stores .cmd files with LF line endings, and cmd.exe can miss labels in such files.

set "PROJECT=%VEYRA_PROJECT%"
if not defined PROJECT set "PROJECT=%~dp0.."
for %%I in ("%PROJECT%\.") do set "PROJECT=%%~fI"
if /i not "%PROJECT:OneDrive=%"=="%PROJECT%" (echo The project folder "%PROJECT%" is inside OneDrive, which CLAUDE.md forbids. Use a clone outside OneDrive, e.g. D:\VeyraCity, or set VEYRA_PROJECT. & exit /b 2)
if /i not "%~1"=="unity" exit /b 0

if not exist "%PROJECT%\ProjectSettings\ProjectVersion.txt" (echo No Unity project at "%PROJECT%". Set VEYRA_PROJECT to the project folder, e.g. setx VEYRA_PROJECT D:\VeyraCity & exit /b 2)
set "SCENE=%PROJECT%\Assets\_Veyra\Scenes\VeyraCity.unity"
if not exist "%SCENE%" (echo Missing "%SCENE%": this is not a complete Veyra City project. & exit /b 2)
for %%F in ("%SCENE%") do if %%~zF LSS 1024 (echo "%SCENE%" is a %%~zF-byte Git LFS placeholder, not the real scene. Download the LFS files: git -C "%PROJECT%" lfs pull & exit /b 2)

set "UNITY_VERSION="
for /f "tokens=2" %%V in ('findstr /b /c:"m_EditorVersion:" "%PROJECT%\ProjectSettings\ProjectVersion.txt"') do set "UNITY_VERSION=%%V"
if not defined UNITY_VERSION (echo Cannot read m_EditorVersion from "%PROJECT%\ProjectSettings\ProjectVersion.txt". & exit /b 2)

set "UNITY=%VEYRA_UNITY%"
if not defined UNITY if exist "E:\Unity\Editors\%UNITY_VERSION%\Editor\Unity.exe" set "UNITY=E:\Unity\Editors\%UNITY_VERSION%\Editor\Unity.exe"
if not defined UNITY if exist "%ProgramFiles%\Unity\Hub\Editor\%UNITY_VERSION%\Editor\Unity.exe" set "UNITY=%ProgramFiles%\Unity\Hub\Editor\%UNITY_VERSION%\Editor\Unity.exe"
if not defined UNITY (echo Unity %UNITY_VERSION% not found in E:\Unity\Editors or "%ProgramFiles%\Unity\Hub\Editor". Install it with Unity Hub, or set VEYRA_UNITY to its Unity.exe. & exit /b 2)
if not exist "%UNITY%" (echo Unity not found at "%UNITY%": check VEYRA_UNITY. & exit /b 2)

set "VTEMP=%VEYRA_TEMP%"
if not defined VTEMP for %%I in ("%PROJECT%") do set "VTEMP=%%~dI\Temp"
for %%I in ("%VTEMP%\.") do set "VTEMP=%%~fI"
if not exist "%VTEMP%\" mkdir "%VTEMP%" 2>nul
if not exist "%VTEMP%\" (echo Cannot create the temp folder "%VTEMP%": set VEYRA_TEMP to a folder on a drive with free space. & exit /b 2)
exit /b 0
