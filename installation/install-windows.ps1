param([string]$InstallDirectory, [string]$Assets)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'bootstrap-windows.ps1') @PSBoundParameters
