# Downloads the pinned LGPL "shared" FFmpeg build that ships with the app: the libraries for the preview and the
# executable for exporting (docs/DECISIONS.md D-002 and D-044). Verifies the SHA-256 and unpacks what is needed into
# third_party\ffmpeg\<platform> (git-ignored; never committed).
# Usage: tools\fetch-ffmpeg.ps1 [-Platform win-x64|linux-x64] [-Force]
param(
    [ValidateSet('win-x64', 'linux-x64')]
    [string]$Platform = 'win-x64',
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$ReleaseTag = 'autobuild-2026-11-30-12-45'
$Build = 'ffmpeg-n8.1.3-1018-g945159fc5b'
if ($Platform -eq 'win-x64') {
    $Folder = "$Build-win64-lgpl-shared-8.1"
    $Archive = "$Folder.zip"
    $Sha256 = 'ee25bbe9f737686b2184ff119cada3f3db3371e73d9a5839c63feaee84537d4e'
}
else {
    $Folder = "$Build-linux64-lgpl-shared-8.1"
    $Archive = "$Folder.tar.xz"
    $Sha256 = '179ac9ed630bb93420b17fd21a4c790cf32e10e6a171ea40decff096d103f727'
}
$Url = "https://github.com/BtbN/FFmpeg-Builds/releases/download/$ReleaseTag/$Archive"
$Libraries = [ordered]@{ avcodec = 62; avdevice = 62; avfilter = 11; avformat = 62; avutil = 60; swresample = 6; swscale = 9 }

$Root = Split-Path -Parent $PSScriptRoot
$Dest = Join-Path $Root "third_party\ffmpeg\$Platform"
$VersionFile = Join-Path $Dest 'VERSION'
$Version = "$Archive with executable"

if (-not $Force -and (Test-Path $VersionFile) -and ((Get-Content $VersionFile -Raw) -eq $Version)) {
    Write-Host "FFmpeg already present: $Archive"
    exit 0
}

$Work = Join-Path ([IO.Path]::GetTempPath()) ("pixelsaurr-ffmpeg-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $Work | Out-Null
try {
    Write-Host "Downloading $Archive"
    $Download = Join-Path $Work $Archive
    Invoke-WebRequest -Uri $Url -OutFile $Download

    $Actual = (Get-FileHash -Algorithm SHA256 $Download).Hash.ToLowerInvariant()
    if ($Actual -ne $Sha256) {
        throw "Checksum mismatch for $Archive`n  expected $Sha256`n  actual   $Actual"
    }

    # Only the files needed, and not the links between library names, which Windows cannot create without permission.
    $Members = if ($Platform -eq 'win-x64') { "$Folder/bin/*", "$Folder/LICENSE.txt" }
    else { "$Folder/bin/ffmpeg", "$Folder/lib/*.so.*.*.*", "$Folder/LICENSE.txt" }
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $Download -C $Work @Members
    if ($LASTEXITCODE -ne 0) { throw "Could not unpack $Archive" }
    $Source = Join-Path $Work $Folder

    $Ready = Join-Path $Work 'ready'
    New-Item -ItemType Directory -Path $Ready | Out-Null
    foreach ($Library in $Libraries.GetEnumerator()) {
        if ($Platform -eq 'win-x64') {
            Copy-Item (Join-Path $Source "bin\$($Library.Key)-$($Library.Value).dll") $Ready
        }
        else {
            $Name = "lib$($Library.Key).so.$($Library.Value)"
            $File = @(Get-ChildItem (Join-Path $Source 'lib') -Filter "$Name.*")
            if ($File.Count -ne 1) { throw "$Name not found in $Archive" }
            Copy-Item $File[0].FullName (Join-Path $Ready $Name)
        }
    }
    Copy-Item (Join-Path $Source $(if ($Platform -eq 'win-x64') { 'bin\ffmpeg.exe' } else { 'bin\ffmpeg' })) $Ready
    Copy-Item (Join-Path $Source 'LICENSE.txt') $Ready
    [IO.File]::WriteAllText((Join-Path $Ready 'VERSION'), $Version)

    if (Test-Path $Dest) { Remove-Item -Recurse -Force $Dest }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Dest) | Out-Null
    Move-Item $Ready $Dest
    Write-Host "Installed FFmpeg in $Dest"
}
finally {
    Remove-Item -Recurse -Force $Work -ErrorAction SilentlyContinue
}
