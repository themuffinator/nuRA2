#!/bin/sh
set -e
cd "$(dirname "$0")"
mkdir -p "$(pwd)/.home"
exec dotnet bin/OpenRA.dll Engine.EngineDir=".." Engine.LaunchPath="$(pwd)/$(basename "$0")" Engine.SupportDir="$(pwd)/.home" Game.Mod=ra2 "$@"
