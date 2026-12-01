@echo off
title nuRA2 Dedicated Server
cd /d "%~dp0"
if not exist "%~dp0.home" mkdir "%~dp0.home"
"%~dp0bin\OpenRA.Server.exe" Engine.EngineDir=".." Engine.SupportDir="%~dp0.home" Game.Mod=ra2 %*
exit /b %ERRORLEVEL%
