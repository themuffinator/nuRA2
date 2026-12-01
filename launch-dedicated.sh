#!/bin/sh
set -e
cd "$(dirname "$0")"
exec dotnet bin/OpenRA.Server.dll -- Engine.EngineDir=".." Engine.SupportDir="$(pwd)/.home" Game.Mod=ra2 "$@"
