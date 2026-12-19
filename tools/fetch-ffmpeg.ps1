# Downloads the pinned LGPL "shared" FFmpeg libraries used for preview/decoding (docs/DECISIONS.md D-002),
# verifies their SHA-256 and unpacks them into third_party\ffmpeg\win-x64 (git-ignored; never committed).
# Usage: tools\fetch-ffmpeg.ps1 [-Force]
param([switch]$Force)
$ErrorActionPreference = 'Stop'

$ReleaseTag = 'autobuild-2026-11-30-12-45'
$Archive = 'ffmpeg-n8.1.3-1018-g945159fc5b-win64-lgpl-shared-8.1.zip'
$Sha256 = 'ee25bbe9f737686b2184ff119cada3f3db3371e73d9a5839c63feaee84537d4e'
$Url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/$ReleaseTag/$Archive"
$Dlls = 'avcodec-62.dll', 'avformat-62.dll', 'avutil-60.dll', 'swscale-9.dll', 'swresample-6.dll'

$Root = Split-Path -Parent $PSScriptRoot
$Dest = Join-Path $Root 'third_party\ffmpeg\win-x64'
$VersionFile = Join-Path $Dest 'VERSION'

if (-not $Force -and (Test-Path $VersionFile) -and ((Get-Content $VersionFile -Raw) -eq $Archive)) {
    Write-Host "FFmpeg libraries already present: $Archive"
    exit 0
}

$Work = Join-Path ([IO.Path]::GetTempPath()) ("lienzo-ffmpeg-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $Work | Out-Null
try {
    Write-Host "Downloading $Archive"
    $Zip = Join-Path $Work $Archive
    Invoke-WebRequest -Uri $Url -OutFile $Zip

    $Actual = (Get-FileHash -Algorithm SHA256 $Zip).Hash.ToLowerInvariant()
    if ($Actual -ne $Sha256) {
        throw "Checksum mismatch for $Archive`n  expected $Sha256`n  actual   $Actual"
    }

    Expand-Archive -Path $Zip -DestinationPath $Work
    $Src = Join-Path $Work ($Archive -replace '\.zip$', '')

    if (Test-Path $Dest) { Remove-Item -Recurse -Force $Dest }
    New-Item -ItemType Directory -Path $Dest | Out-Null
    foreach ($Dll in $Dlls) { Copy-Item (Join-Path $Src "bin\$Dll") $Dest }
    Copy-Item (Join-Path $Src 'LICENSE.txt') $Dest
    [IO.File]::WriteAllText($VersionFile, $Archive)
    Write-Host "Installed $($Dlls.Count) libraries in $Dest"
}
finally {
    Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue
}
