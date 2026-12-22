# Windows counterpart of build.sh. Usage: .\build.ps1 [build|test|run|publish|clean] [Debug|Release]
param(
    [ValidateSet('build', 'test', 'run', 'publish', 'clean')]
    [string]$Command = 'build',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'

$solution = 'Lienzo.sln'
$app = 'src/Lienzo.App/Lienzo.App.csproj'

Push-Location $PSScriptRoot
try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue) -or -not (dotnet --list-sdks | Select-String '^10\.')) {
        throw '.NET 10 SDK not found. See docs/SETUP.md: winget install Microsoft.DotNet.SDK.10'
    }
    if ($Command -ne 'clean' -and -not (Test-Path 'third_party\ffmpeg\win-x64\VERSION')) {
        Write-Warning 'Bundled FFmpeg libraries are missing: run tools\fetch-ffmpeg.ps1 (see docs/SETUP.md).'
    }

    switch ($Command) {
        'build'   { dotnet build $solution -c $Configuration }
        'test'    { dotnet test --solution $solution -c $Configuration }
        'run'     { dotnet run --project $app -c $Configuration }
        'publish' { dotnet publish $app -c Release -r win-x64 --self-contained true -o publish/win-x64 }
        'clean'   { dotnet clean $solution -c $Configuration }
    }
}
finally {
    Pop-Location
}

exit $LASTEXITCODE
