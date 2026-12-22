@echo off
rem Records a game with the CapFrameX overlay and explains its hitches. Windows asks for administrator rights because recording an ETW trace needs them.
if not exist "%~dp0HitchTrace.ps1" (
    echo HitchTrace.ps1 was not found next to this file.
    pause
    exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0HitchTrace.ps1" %*
