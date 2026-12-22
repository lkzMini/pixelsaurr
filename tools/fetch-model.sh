#!/usr/bin/env bash
# Downloads the pinned BiRefNet lite, the model that tells a subject from its background and ships with the app, and
# prepares it (tools/Pixelsaurr.Model, docs/DECISIONS.md D-058). Verifies the SHA-256 of what comes and of the result,
# and leaves it in third_party/birefnet (git-ignored; never committed).
# Usage: tools/fetch-model.sh [--force]
set -euo pipefail

REVISION="de15b22ba131738a16dff04aab8bdf8dc32e3ac1"
URL="https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/${REVISION}/onnx/model_fp16.onnx"
SHA256="d39b897ceb16ae654c1731f3dba0cf9b368d9cae74b5a57459b455cc8bfec402"
RESULT_SHA256="82ee252f8683612fd6c13a4937a01fa984b3ac7d768562b66e9df9c25e646ca0"

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
dest="$root/third_party/birefnet"
model="$dest/birefnet-lite.onnx"

check() {
    local actual
    actual="$(sha256sum "$1" | cut -d' ' -f1)"
    if [[ "$actual" != "$2" ]]; then
        echo "Checksum mismatch for $3" >&2
        echo "  expected $2" >&2
        echo "  actual   $actual" >&2
        exit 1
    fi
}

if [[ "${1:-}" != "--force" && -f "$model" && "$(sha256sum "$model" | cut -d' ' -f1)" == "$RESULT_SHA256" ]]; then
    echo "BiRefNet lite already present"
    exit 0
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

echo "Downloading BiRefNet lite"
curl --fail --location --silent --show-error -o "$work/published.onnx" "$URL"
check "$work/published.onnx" "$SHA256" "the downloaded model"
dotnet run -c Release --project "$root/tools/Pixelsaurr.Model" -- "$work/published.onnx" "$work/birefnet-lite.onnx"
check "$work/birefnet-lite.onnx" "$RESULT_SHA256" "the prepared model"

mkdir -p "$dest"
mv "$work/birefnet-lite.onnx" "$model"
echo "Installed BiRefNet lite in $dest"
