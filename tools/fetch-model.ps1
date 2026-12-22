# Downloads the pinned BiRefNet lite, the model that tells a subject from its background and ships with the app, and
# prepares it (tools\Pixelsaurr.Model, docs/DECISIONS.md D-058). Verifies the SHA-256 of what comes and of the result,
# and leaves it in third_party\birefnet (git-ignored; never committed). The same file serves Windows and Linux.
# Usage: tools\fetch-model.ps1 [-Force]
param([switch]$Force)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Revision = 'de15b22ba131738a16dff04aab8bdf8dc32e3ac1'
$Url = "https://huggingface.co/onnx-community/BiRefNet_lite-ONNX/resolve/$Revision/onnx/model_fp16.onnx"
$Sha256 = 'd39b897ceb16ae654c1731f3dba0cf9b368d9cae74b5a57459b455cc8bfec402'
$ResultSha256 = '82ee252f8683612fd6c13a4937a01fa984b3ac7d768562b66e9df9c25e646ca0'

$Root = Split-Path -Parent $PSScriptRoot
$Dest = Join-Path $Root 'third_party\birefnet'
$Model = Join-Path $Dest 'birefnet-lite.onnx'

function Get-Sha256([string]$Path) { (Get-FileHash -Algorithm SHA256 $Path).Hash.ToLowerInvariant() }

function Assert-Sha256([string]$Path, [string]$Expected, [string]$What) {
    $Actual = Get-Sha256 $Path
    if ($Actual -ne $Expected) { throw "Checksum mismatch for $What`n  expected $Expected`n  actual   $Actual" }
}

if (-not $Force -and (Test-Path $Model) -and (Get-Sha256 $Model) -eq $ResultSha256) {
    Write-Host 'BiRefNet lite already present'
    exit 0
}

$Work = Join-Path ([IO.Path]::GetTempPath()) ("pixelsaurr-model-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $Work | Out-Null
try {
    Write-Host 'Downloading BiRefNet lite'
    $Published = Join-Path $Work 'published.onnx'
    $Ready = Join-Path $Work 'birefnet-lite.onnx'
    Invoke-WebRequest -Uri $Url -OutFile $Published
    Assert-Sha256 $Published $Sha256 'the downloaded model'
    dotnet run -c Release --project (Join-Path $Root 'tools\Pixelsaurr.Model') -- $Published $Ready
    if ($LASTEXITCODE -ne 0) { throw 'Could not prepare the model.' }
    Assert-Sha256 $Ready $ResultSha256 'the prepared model'

    New-Item -ItemType Directory -Force -Path $Dest | Out-Null
    Move-Item -Force $Ready $Model
    Write-Host "Installed BiRefNet lite in $Dest"
}
finally {
    Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue
}
