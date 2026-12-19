#!/usr/bin/env bash
# Usage: ./build.sh [build|test|run|publish|clean] [Debug|Release]
set -euo pipefail
cd "$(dirname "$0")"

command="${1:-build}"
configuration="${2:-Debug}"
solution="Lienzo.sln"
app="src/Lienzo.App/Lienzo.App.csproj"

case "$command" in
  build)   dotnet build "$solution" -c "$configuration" ;;
  test)    dotnet test --solution "$solution" -c "$configuration" ;;
  run)     dotnet run --project "$app" -c "$configuration" ;;
  publish) dotnet publish "$app" -c Release -r linux-x64 --self-contained true -o publish/linux-x64 ;;
  clean)   dotnet clean "$solution" -c "$configuration" ;;
  *)
    echo "Unknown command: $command" >&2
    echo "Usage: ./build.sh [build|test|run|publish|clean] [Debug|Release]" >&2
    exit 1
    ;;
esac
