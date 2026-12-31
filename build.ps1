# Windows counterpart of build.sh.
# Usage: .\build.ps1 [build|test|run|publish|package|installer|clean] [Debug|Release] [-Platform win-x64|linux-x64]
# "package" makes the file to use on another computer, in dist\. The Linux one can be made here too.
# "installer" puts the last Windows package in a setup.exe: it needs Inno Setup 6, which GitHub Actions has.
param(
    [ValidateSet('build', 'test', 'run', 'publish', 'package', 'installer', 'clean')]
    [string]$Command = 'build',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    [ValidateSet('win-x64', 'linux-x64')]
    [string]$Platform = 'win-x64'
)

$ErrorActionPreference = 'Stop'

$solution = 'Pixelsaurr.sln'
$app = 'src/Pixelsaurr.App/Pixelsaurr.App.csproj'
$tar = Join-Path $env:SystemRoot 'System32\tar.exe'

function Publish-App([string]$Destination) {
    # Files of an earlier version must not end up in the new one.
    if (Test-Path $Destination) { Remove-Item -Recurse -Force $Destination }
    dotnet publish $app -c Release -r $Platform --self-contained true "-p:NativePlatform=$Platform" -o $Destination
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

# OpenAL Soft, ONNX Runtime and whisper.cpp need the Visual C++ runtime, which a clean Windows does not have.
# Microsoft allows shipping these files next to the program, taken from the Redist folder of Visual Studio (D-044).
function Copy-VisualCRuntime([string]$Destination) {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    $folder = if (Test-Path $vswhere) {
        & $vswhere -all -products * -property installationPath |
            ForEach-Object { Get-ChildItem "$_\VC\Redist\MSVC\*\x64\Microsoft.VC*.CRT" -Directory -ErrorAction SilentlyContinue } |
            Sort-Object { [version]$_.Parent.Parent.Name } | Select-Object -Last 1
    }
    if (-not $folder) { throw 'The Visual C++ runtime to ship was not found: it comes with Visual Studio or its Build Tools (see docs/SETUP.md).' }
    foreach ($file in 'msvcp140.dll', 'msvcp140_1.dll', 'vcruntime140.dll', 'vcruntime140_1.dll') { Copy-Item (Join-Path $folder.FullName $file) $Destination }
    # The speech library is built with OpenMP, whose runtime is in a folder of its own next to the other one.
    $openMp = Get-ChildItem $folder.Parent.FullName -Directory -Filter 'Microsoft.VC*.OpenMP' | Select-Object -First 1
    if (-not $openMp) { throw 'The OpenMP runtime to ship (vcomp140.dll) was not found next to the Visual C++ runtime.' }
    Copy-Item (Join-Path $openMp.FullName 'vcomp140.dll') $Destination
}

# What a package brings, so that updating and removing touch nothing else.
function Write-FileList([string]$Folder, [string]$List, [string[]]$Except = @(), [string]$Separator = '\') {
    $root = (Resolve-Path $Folder).Path
    $names = @(Get-ChildItem $Folder -Recurse -File | ForEach-Object { $_.FullName.Substring($root.Length + 1).Replace('\', $Separator) } | Where-Object { $Except -notcontains $_ })
    [IO.File]::WriteAllText((Join-Path $PSScriptRoot $List), (($names + 'files.txt') -join "`n") + "`n")
}

function New-WindowsInstaller([string]$Version) {
    if (-not (Test-Path 'dist/win-x64/Pixelsaurr/pixelsaurr.exe')) { throw 'Make the package first: .\build.ps1 package' }
    $compiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    if (-not (Test-Path $compiler)) { throw 'Inno Setup 6 is not installed (see docs/SETUP.md).' }
    Write-FileList 'dist/win-x64/Pixelsaurr' 'dist/win-x64/files.txt' -Except 'README.txt'
    & $compiler /Qp "/DVersion=$Version" 'packaging/windows/installer.iss'
    if ($LASTEXITCODE -ne 0) { throw 'Could not make the installer.' }
    "dist/Pixelsaurr-$Version-win-x64-setup.exe"
}

function New-WindowsPackage([string]$Name) {
    $folder = 'dist/win-x64/Pixelsaurr'
    Publish-App $folder
    Copy-Item 'packaging/windows/README.txt' $folder
    Copy-VisualCRuntime $folder
    & $tar -a -cf "dist/$Name.zip" -C 'dist/win-x64' 'Pixelsaurr'
    if ($LASTEXITCODE -ne 0) { throw 'Could not make the zip file.' }
    "dist/$Name.zip"
}

function New-LinuxPackage([string]$Name) {
    $folder = "dist/linux-x64/$Name"
    Publish-App "$folder/app"
    Get-ChildItem 'packaging/linux' -File | Where-Object Name -NotLike 'test-*' | Copy-Item -Destination $folder
    Write-FileList "$folder/app" "$folder/app/files.txt" -Separator '/'

    # Windows does not keep which files are programs, so the archive is made from a list that says it.
    $programs = "$Name/install.sh", "$Name/app/pixelsaurr", "$Name/app/ffmpeg/ffmpeg", "$Name/app/createdump"
    $root = (Resolve-Path 'dist/linux-x64').Path
    $lines = @('#mtree') + @(Get-ChildItem $folder -Recurse -File | ForEach-Object {
            $path = $_.FullName.Substring($root.Length + 1).Replace('\', '/')
            $mode = if ($programs -contains $path) { '0755' } else { '0644' }
            "./$($path.Replace(' ', '\040')) type=file uid=0 gid=0 mode=$mode"
        })
    [IO.File]::WriteAllText("$root\files.mtree", ($lines -join "`n") + "`n")
    & $tar -czf "dist/$Name.tar.gz" -C 'dist/linux-x64' '@files.mtree'
    if ($LASTEXITCODE -ne 0) { throw 'Could not make the tar.gz file.' }
    "dist/$Name.tar.gz"
}

Push-Location $PSScriptRoot
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (dotnet --list-sdks | Select-String '^10\.')) {
        throw '.NET 10 SDK not found. See docs/SETUP.md: winget install Microsoft.DotNet.SDK.10'
    }
    if ($Command -ne 'clean' -and -not (Test-Path 'third_party\birefnet\birefnet-lite.onnx')) {
        $missing = 'The model that finds the subject of a photo is missing: run tools\fetch-model.ps1 (see docs/SETUP.md).'
        if ($Command -eq 'package') { throw $missing }
        Write-Warning $missing
    }
    if ($Command -ne 'clean' -and -not (Test-Path "third_party\ffmpeg\$Platform\ffmpeg*")) {
        $missing = "The bundled FFmpeg is missing: run tools\fetch-ffmpeg.ps1 -Platform $Platform (see docs/SETUP.md)."
        if ($Command -eq 'package') { throw $missing }
        Write-Warning $missing
    }

    $version = ([xml](Get-Content 'Directory.Build.props' -Raw)).SelectSingleNode('//Version').InnerText
    switch ($Command) {
        'build'   { dotnet build $solution -c $Configuration }
        'test'    { dotnet test --solution $solution -c $Configuration }
        'run'     { dotnet run --project $app -c $Configuration }
        'publish' { Publish-App "publish/$Platform" }
        'package' {
            $name = "Pixelsaurr-$version-$Platform"
            $file = if ($Platform -eq 'win-x64') { New-WindowsPackage $name } else { New-LinuxPackage $name }
            $file | Select-Object -SkipLast 1
            $file = $file | Select-Object -Last 1
            Write-Host ("Package ready: {0} ({1:0} MB)" -f $file, ((Get-Item $file).Length / 1MB))
        }
        'installer' { Write-Host "Installer ready: $(New-WindowsInstaller $version | Select-Object -Last 1)" }
        'clean'   { dotnet clean $solution -c $Configuration }
    }
}
finally {
    Pop-Location
}

exit $LASTEXITCODE
