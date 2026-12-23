# Startet den vorhandenen Windows-Build ohne Installation.
$ErrorActionPreference = 'Stop'
$executable = Join-Path $PSScriptRoot 'artifacts\release\wStreamAudio\wStreamAudio.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    throw 'Der Windows-Build fehlt. Bitte zuerst .\Build.ps1 ausführen.'
}
Start-Process -FilePath $executable -WorkingDirectory (Split-Path -Parent $executable)
