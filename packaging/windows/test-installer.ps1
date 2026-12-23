# Installs, updates and removes Pixelsaurr for the current user, and checks that nothing of the user is lost.
# It writes in the real folders and registry of the user: it is for a computer that is thrown away (GitHub Actions).
# Usage: packaging\windows\test-installer.ps1 <setup.exe>
param([Parameter(Mandatory)][string]$Setup)
$ErrorActionPreference = 'Stop'
if (-not $env:GITHUB_ACTIONS) { throw 'This changes the programs and settings of the user: it only runs in GitHub Actions.' }

$app = "$env:LOCALAPPDATA\Programs\Pixelsaurr"
$classes = 'HKCU:\Software\Classes'
$menu = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Pixelsaurr.lnk"
$mine = "$env:APPDATA\Pixelsaurr\settings.json", "$env:LOCALAPPDATA\Pixelsaurr\recordings\voice.wav", "$env:LOCALAPPDATA\Pixelsaurr\state\autosave\a.pixelsaurr",
    "$HOME\Documents\project.pixelsaurr", "$app\saved here.pixelsaurr", "$app\ffmpeg\also here.lienzo"

function Assert([bool]$Condition, [string]$What) { if (-not $Condition) { throw "FAILED: $What" } }
function Invoke-Program([string]$Path, [string[]]$Arguments) {
    $process = Start-Process $Path $Arguments -PassThru -Wait
    Assert ($process.ExitCode -eq 0) "$Path ended with $($process.ExitCode)"
}
function Install([string]$Tasks) { Invoke-Program $Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/TASKS=$Tasks", "/LOG=$env:RUNNER_TEMP\setup.log" }
function Get-Default([string]$Key) { if (Test-Path "$classes\$Key") { (Get-Item "$classes\$Key").GetValue('') } }
function Assert-Mine { foreach ($file in $mine) { Assert ((Test-Path $file) -and (Get-Content $file) -eq 'mine') "$file was lost or changed" } }

Write-Host '== Install'
Install 'associate'
Assert (Test-Path $menu) 'there is no entry in the Start menu'
Assert ((Get-Default '.pixelsaurr') -eq 'Pixelsaurr.Project' -and (Get-Default '.lienzo') -eq 'Pixelsaurr.Project') 'projects do not open with the program'
Assert ((Get-Default 'Pixelsaurr.Project\shell\open\command') -eq "`"$app\pixelsaurr.exe`" `"%1`"") 'projects open with something else'
$entry = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object DisplayName -EQ 'Pixelsaurr'
Assert ($null -ne $entry) 'it is not in the list of installed apps'
& "$app\pixelsaurr.exe" --check | Out-Host
Assert ($LASTEXITCODE -eq 0) 'the installed program does not work'
foreach ($file in $mine) {
    New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
    Set-Content $file 'mine'
}

Write-Host '== Not while it is open'
$mutex = [Threading.Mutex]::new($false, 'Pixelsaurr.Running')
$process = Start-Process $Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -PassThru -Wait
$mutex.Dispose()
Assert ($process.ExitCode -ne 0) 'it was updated while open'

Write-Host '== Update from a version that had one more file, without opening projects'
Set-Content "$app\old.dll" 'old'
Add-Content "$app\files.txt" 'old.dll'
Set-Content "$app\SkiaSharp.dll" 'broken'
Install ''
Assert (-not (Test-Path "$app\old.dll")) 'a file of the old version was left'
Assert ((Get-Item "$app\SkiaSharp.dll").Length -gt 1000) 'a file was not updated'
Assert (-not (Test-Path "$classes\.pixelsaurr") -and -not (Test-Path "$classes\Pixelsaurr.Project")) 'projects still open with the program'
Assert-Mine
Install 'associate'

Write-Host '== Remove'
# The uninstaller goes on in a copy of itself, and only that one knows when it ends.
Invoke-Program "$app\unins000.exe" '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART'
for ($i = 0; $i -lt 60 -and (Test-Path "$app\unins000.exe"); $i++) { Start-Sleep 1 }
$left = @(Get-ChildItem $app -Recurse -File | ForEach-Object FullName)
Assert ($left.Count -eq 2) "files were left: $left"
Assert (-not (Test-Path $menu)) 'the entry of the Start menu was left'
Assert (-not (Test-Path "$classes\.pixelsaurr") -and -not (Test-Path "$classes\.lienzo") -and -not (Test-Path "$classes\Pixelsaurr.Project")) 'the file types were left'
Assert-Mine
Write-Host 'The installer works.'
