@echo off
title nuRA2
cd /d "%~dp0"
if not exist "%~dp0.home" mkdir "%~dp0.home"
"%~dp0bin\OpenRA.exe" Engine.EngineDir=".." Engine.LaunchPath="%~dpf0" Engine.SupportDir="%~dp0.home" Game.Mod=ra2 %*
exit /b %ERRORLEVEL%
