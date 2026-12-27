#!/bin/bash
# Checks the Windows port from a Mac: runs the core tests, then compiles the app. The app's
# packaging steps need Windows and fail here, so only compiler errors count.
set -uo pipefail
cd "$(dirname "$0")"
export PATH="$PWD/../.build/dotnet:$PATH:$HOME/.dotnet" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1

if [[ "${1:-}" != "app" ]]; then
  dotnet test Snapario.Core.Tests 2>&1 | grep -E "error|Failed |Passed!|Failed!" || exit 1
fi
out=$(dotnet build Snapario/Snapario.csproj -r win-x64 -p:Platform=x64 2>&1)
errors=$(grep -E "(error|warning) CS[0-9]+" <<<"$out" | sed 's/ \[.*//' | sort -u)
if grep -q "error CS" <<<"$errors"; then
  echo "$errors"
  exit 1
fi
[[ -n "$errors" ]] && echo "$errors"
# Up to date when the app's compiled file is newer than its own source files. A change inside the core
# that the app cannot see does not compile it again; one that breaks it gives a compiler error above.
newest=$(ls -t $(find Snapario -name '*.cs' -not -path '*/obj/*' -not -path '*/bin/*') | head -1)
if [[ -z "$(find Snapario/obj -name Snapario.dll -path '*win-x64*' -newer "$newest")" ]]; then
  grep -E " error " <<<"$out" | sed 's/ \[.*//' | sort -u | cut -c1-300
  echo "The app was not compiled."
  exit 1
fi
echo "The app compiles."
