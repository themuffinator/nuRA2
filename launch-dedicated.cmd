@echo off
title nuRA2 Dedicated Server
cd /d "%~dp0"
dotnet bin\OpenRA.Server.dll -- Engine.EngineDir=".." Engine.SupportDir="%~dp0.home" Game.Mod=ra2 %*
exit /b %ERRORLEVEL%
