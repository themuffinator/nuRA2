#!/bin/sh
set -e
cd "$(dirname "$0")"
ENGINE_DIR=.. exec dotnet bin/OpenRA.Utility.dll "$@"
