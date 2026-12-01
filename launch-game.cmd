@echo off
title nuRA2
cd /d "%~dp0"
dotnet bin\OpenRA.dll -- Engine.EngineDir=".." Engine.LaunchPath="%~dpf0" Engine.SupportDir="%~dp0.home" Game.Mod=ra2 %*
exit /b %ERRORLEVEL%
