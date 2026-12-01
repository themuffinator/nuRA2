#!/bin/sh
set -e
cd "$(dirname "$0")"
exec dotnet bin/OpenRA.dll -- Engine.EngineDir=".." Engine.LaunchPath="$0" Engine.SupportDir="$(pwd)/.home" Game.Mod=ra2 "$@"
