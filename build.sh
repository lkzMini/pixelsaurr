#!/usr/bin/env bash
# Usage: ./build.sh [build|test|run|publish|package|clean] [Debug|Release]
# "package" makes the files to install on another computer, in dist/: a tar.gz, and an AppImage if appimagetool is there.
set -euo pipefail
cd "$(dirname "$0")"

command="${1:-build}"
configuration="${2:-Debug}"
solution="Pixelsaurr.sln"
app="src/Pixelsaurr.App/Pixelsaurr.App.csproj"

publish_to() {
  # Files of an earlier version must not end up in the new one.
  rm -rf "$1"
  dotnet publish "$app" -c Release -r linux-x64 --self-contained true -p:NativePlatform=linux-x64 -o "$1"
}

package() {
  if [[ ! -f third_party/ffmpeg/linux-x64/ffmpeg ]]; then
    echo "The bundled FFmpeg is missing: run tools/fetch-ffmpeg.sh (see docs/SETUP.md)." >&2
    exit 1
  fi
  if [[ ! -f third_party/birefnet/birefnet-lite.onnx ]]; then
    echo "The model that finds the subject of a photo is missing: run tools/fetch-model.sh (see docs/SETUP.md)." >&2
    exit 1
  fi

  local version name folder
  version="$(sed -n 's|.*<Version>\(.*\)</Version>.*|\1|p' Directory.Build.props)"
  name="Pixelsaurr-$version-linux-x64"
  folder="dist/linux-x64/$name"
  publish_to "$folder/app"
  cp packaging/linux/{install.sh,README.txt,pixelsaurr.desktop,pixelsaurr.xml,pixelsaurr.svg,pixelsaurr.png} "$folder/"
  chmod +x "$folder/install.sh" "$folder/app/pixelsaurr" "$folder/app/ffmpeg/ffmpeg"
  # What the package brings, so that updating and removing touch nothing else.
  (cd "$folder/app" && find . -type f ! -name files.txt -printf '%P\n' | LC_ALL=C sort > files.txt && echo files.txt >> files.txt)
  tar -czf "dist/$name.tar.gz" -C dist/linux-x64 --owner=0 --group=0 "$name"
  echo "Package ready: dist/$name.tar.gz"

  if ! command -v appimagetool >/dev/null; then
    echo "No AppImage was made: appimagetool is not installed (docs/SETUP.md)."
    return
  fi

  local image="dist/linux-x64/Pixelsaurr.AppDir"
  rm -rf "$image"
  mkdir -p "$image/usr"
  cp -R "$folder/app" "$image/usr/pixelsaurr"
  cp packaging/linux/{pixelsaurr.desktop,pixelsaurr.svg} "$image/"
  ln -s usr/pixelsaurr/pixelsaurr "$image/AppRun"
  ARCH=x86_64 appimagetool "$image" "dist/$name.AppImage"
  echo "Package ready: dist/$name.AppImage"
}

case "$command" in
  build)   dotnet build "$solution" -c "$configuration" ;;
  test)    dotnet test --solution "$solution" -c "$configuration" ;;
  run)     dotnet run --project "$app" -c "$configuration" ;;
  publish) publish_to publish/linux-x64 ;;
  package) package ;;
  clean)   dotnet clean "$solution" -c "$configuration" ;;
  *)
    echo "Unknown command: $command" >&2
    echo "Usage: ./build.sh [build|test|run|publish|package|clean] [Debug|Release]" >&2
    exit 1
    ;;
esac
