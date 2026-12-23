param([Parameter(Mandatory=$true)][string]$Published)
$ErrorActionPreference='Stop'
$root=(Resolve-Path -LiteralPath $Published).Path
& node (Join-Path $PSScriptRoot 'package.mjs') $root
if ($LASTEXITCODE) {throw 'Cannot package ByteBridgeHardwareSetup'}
