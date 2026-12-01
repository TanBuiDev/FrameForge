[CmdletBinding()]
param([switch]$Push)
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Sync-Upstreams.ps1') -Mode Update -Push:$Push
