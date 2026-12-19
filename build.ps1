# Usage: .\build.ps1 [build|test|run|publish|clean] [Debug|Release]
param(
    [ValidateSet('build', 'test', 'run', 'publish', 'clean')]
    [string]$Command = 'build',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$solution = 'Lienzo.sln'
$app = 'src/Lienzo.App/Lienzo.App.csproj'

switch ($Command) {
    'build'   { dotnet build $solution -c $Configuration }
    'test'    { dotnet test --solution $solution -c $Configuration }
    'run'     { dotnet run --project $app -c $Configuration }
    'publish' { dotnet publish $app -c Release -r win-x64 --self-contained true -o publish/win-x64 }
    'clean'   { dotnet clean $solution -c $Configuration }
}

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
