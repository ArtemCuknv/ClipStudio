@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0"
if not exist bin\ClipStudio.exe call build.cmd
if not exist bin\ClipStudio.exe (
    pause
    exit /b 1
)
start "" "%~dp0bin\ClipStudio.exe"
