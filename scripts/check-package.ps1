param([string]$Artifacts = 'artifacts')
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
python scripts/check-package.py $Artifacts
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
