@echo off
cd /d "%~dp0"
set ENGINE_DIR=..
dotnet bin\OpenRA.Utility.dll %*
exit /b %ERRORLEVEL%
