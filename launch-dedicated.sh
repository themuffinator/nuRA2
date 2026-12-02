#!/bin/sh
set -e
cd "$(dirname "$0")"
mkdir -p "$(pwd)/.home"
exec dotnet bin/OpenRA.Server.dll Engine.EngineDir=".." Engine.SupportDir="$(pwd)/.home" Game.Mod=ra2 "$@"
