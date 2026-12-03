$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
python scripts/check-readme.py
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
