# Builds deskface, puts it in %LOCALAPPDATA%\deskface, starts it now and at every sign-in.
#   .\install.ps1            install or update
#   .\install.ps1 -Remove    stop it and take it out again
param([switch]$Remove)
$ErrorActionPreference = 'Stop'
$folder = Join-Path $env:LOCALAPPDATA 'deskface'
$exe = Join-Path $folder 'deskface.exe'
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

if (-not $Remove) {
    dotnet publish $PSScriptRoot -c Release -o "$PSScriptRoot\bin\publish" --nologo -v quiet
    if ($LASTEXITCODE) { throw 'The build failed; the installed version was left alone.' }
}

if (Test-Path $exe) {
    Start-Process $exe '--stop' -Wait
    $mine = { Get-Process deskface -ErrorAction SilentlyContinue | Where-Object Path -eq $exe }
    for ($i = 0; $i -lt 20 -and (& $mine); $i++) { Start-Sleep -Milliseconds 500 }
    if (& $mine) { throw 'deskface did not stop.' }
}

if ($Remove) {
    Remove-ItemProperty $run deskface -ErrorAction SilentlyContinue
    if (Test-Path $exe) { Remove-Item $exe }
    "Removed. The log is still in $folder."
    return
}

New-Item -ItemType Directory -Force $folder | Out-Null
Copy-Item "$PSScriptRoot\bin\publish\deskface.exe" $exe -Force
Set-ItemProperty $run deskface "`"$exe`""
explorer.exe $exe # so that it belongs to the desktop, not to this terminal
"Installed and running: $exe"
