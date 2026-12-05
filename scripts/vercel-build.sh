#!/usr/bin/env bash
# Vercel build: Vercel's machines have no .NET, so install the SDK for this build, then publish the app.
# Vercel serves out/wwwroot (see vercel.json).
set -euo pipefail

export DOTNET_ROOT="$HOME/.dotnet"
export PATH="$DOTNET_ROOT:$PATH"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1   # the build machine may lack ICU; the app itself is unaffected

if ! command -v dotnet >/dev/null || ! dotnet --list-sdks | grep -q '^10\.'; then
  curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
  bash /tmp/dotnet-install.sh --channel 10.0 --install-dir "$DOTNET_ROOT"
fi

dotnet --version
dotnet publish src/SmallSteps.Web -c Release -o out
