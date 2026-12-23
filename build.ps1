param([string]$BridgeOrigin='http://127.0.0.1:39141/',[string]$CertificateThumbprint='',[string]$SubscriptionPublicKey='')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
function Invoke-CheckedProgram($Program,[string[]]$Arguments){
  & $Program @Arguments
  if ($LASTEXITCODE -ne 0) {throw "$Program failed ($LASTEXITCODE)"}
}
function Add-ReleaseSignature([string]$Path) {
  if ($CertificateThumbprint) {
    Invoke-CheckedProgram 'signtool.exe' @('sign','/sha1',$CertificateThumbprint,'/tr','http://timestamp.digicert.com','/td','sha256','/fd','sha256',$Path)
  }
}
if ($BridgeOrigin -ne 'http://127.0.0.1:39141/' -and $BridgeOrigin -notmatch '^https://[a-zA-Z0-9.-]+(:[0-9]{1,5})?/$') { throw 'Use an HTTPS origin with trailing slash' }
if ($SubscriptionPublicKey -and $SubscriptionPublicKey -notmatch '^[A-Za-z0-9+/]{64,254}={0,2}$') { throw 'Expected a Base64 SPKI public key' }
if (Test-Path 'out/app') {Move-Item 'out/app' ('out/previous-'+[guid]::NewGuid().ToString())}
Invoke-CheckedProgram 'dotnet' @('restore','Tester','--locked-mode')
Invoke-CheckedProgram 'dotnet' @('run','--project','Checks','-c','Release')
Invoke-CheckedProgram 'dotnet' @('run','--project','GraphicsChecks','-c','Release')
Invoke-CheckedProgram 'node' @('--test','Adapter/test.mjs')
Invoke-CheckedProgram 'dotnet' @('publish','Tester','-c','Release','--no-restore','-o','out/app','-p:DebugType=None',("-p:BridgeOrigin="+$BridgeOrigin),("-p:SubscriptionPublicKey="+$SubscriptionPublicKey))
Copy-Item 'Licenses' 'out/app/Licenses' -Recurse
Add-ReleaseSignature 'out/app/ByteBridge.exe'
Invoke-CheckedProgram 'node' @('Installer/manifest.mjs')
Add-ReleaseSignature 'out/app/ByteBridgeHardwareSetup.exe'
Invoke-CheckedProgram 'node' @('Installer/demo.mjs')
Invoke-CheckedProgram 'makensis.exe' @('/INPUTCHARSET','UTF8','/DBB_WINDOWS_BUILD','Installer/setup.nsi')
Add-ReleaseSignature 'out/ByteBridge-Setup.exe'
Invoke-CheckedProgram 'node' @('Installer/release.mjs',$BridgeOrigin)
Get-FileHash 'out/ByteBridge-Setup.exe'
