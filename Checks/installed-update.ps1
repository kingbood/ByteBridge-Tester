# Run only on an isolated Windows runner. The installed client verifies
# the signed manifest and each object before switching the active slot.
param(
  [Parameter(Mandatory)][string]$FromVersion,
  [Parameter(Mandatory)][string]$ExpectedVersion
)
$ErrorActionPreference='Stop'
$v=$FromVersion
$expected=$ExpectedVersion
foreach($version in @($v,$expected)){
  if ($version -notmatch '^\d+\.\d+\.\d+$') {throw 'Invalid installer version'}
}
if ([version]$v -gt [version]$expected) {throw 'Unexpected downgrade'}
$repo='kingbood/ByteBridge-Tester'
$release=Invoke-RestMethod "https://api.github.com/repos/$repo/releases/tags/v$v" -Headers @{Authorization="Bearer $env:GH_TOKEN"} -TimeoutSec 30
Remove-Item Env:GH_TOKEN
if ($release.tag_name -cne "v$v" -or $release.draft -or $release.prerelease) {throw 'Expected a stable public release'}
$package=@($release.assets | Where-Object name -eq 'ByteBridge-Setup.exe')
if ($package.Count -ne 1 -or $package[0].digest -notmatch '^sha256:[0-9a-f]{64}$') {throw 'Missing installer digest'}
$setup=Join-Path $env:RUNNER_TEMP 'ByteBridge-Setup.exe'
$baseUrl="https://github.com/$repo/releases/download/v$v"
Invoke-WebRequest "$baseUrl/ByteBridge-Setup.exe" -OutFile $setup -TimeoutSec 120
$info=Invoke-RestMethod "$baseUrl/tester-release.json" -TimeoutSec 30
$hash=(Get-FileHash $setup -Algorithm SHA256).Hash
if ($package[0].digest -ne "sha256:$hash" -or $hash -ne $info.sha256 -or $info.version -cne $v) {throw 'Installer hash mismatch'}
$setupProc=Start-Process $setup -Wait -PassThru -ArgumentList '/S'
if ($setupProc.ExitCode -ne 0) {throw 'Installer failed'}
$base=Join-Path $env:LOCALAPPDATA 'Programs/ByteBridgeTester'
$slots=Join-Path $base 'bb-versions'
$exe=Join-Path $base 'ByteBridge.exe'
if ([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne "$v.0") {throw 'Initial version mismatch'}
$command='HKCU:\Software\Classes\bytebridge\shell\open\command'
if ((Get-Item $command).GetValue('') -ne ('"'+$exe+'" "%1"')) { throw 'Protocol not installed' }
$url='https://raw.githubusercontent.com/kingbood/ByteBridge-Tester/updates/stable.json'
foreach($wait in 1..30){
  $envelope=Invoke-RestMethod $url -Headers @{'Cache-Control'='no-cache'} -TimeoutSec 15
  $published=([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.payload))|ConvertFrom-Json).version
  if ($published -eq $expected) { break }
  Write-Host "CDN still returns $published"
  Start-Sleep 10
}
if ($published -ne $expected) { throw 'Stale feed' }
function Confirm-Job($job,$secret,$role) {
  $port=40000+([Convert]::ToInt32($job.Substring(0,4),16)%8000)
  $proof=[Convert]::ToHexString([Security.Cryptography.HMACSHA256]::HashData([Convert]::FromHexString($secret),[Text.Encoding]::ASCII.GetBytes("bb-tab-v1/$job"))).ToLowerInvariant()
  $ok=$false
  for ($n=0; $n -lt 60; $n++) {
    Start-Sleep 1
    try {
      $reply=Invoke-WebRequest "http://127.0.0.1:$port/bytebridge/result" -Headers @{Origin='https://kingbood.github.io';'X-ByteBridge-Job'=$proof} -TimeoutSec 3 -NoProxy
      if ($reply.Content -eq '#bb-connect') { $ok=$true; break }
    } catch {}
  }
  if (!$ok) { throw "$role handshake failed" }
}
# Cold start through the registered OS handler. No prior shortcut launch.
$draft=[Guid]::NewGuid().ToString('N')
$draftSecret='c'*64
$start=[Diagnostics.ProcessStartInfo]::new("bytebridge://pages/gpu/$draft/$draftSecret")
$start.UseShellExecute=$true
$parent=[Diagnostics.Process]::Start($start)
if (!$parent) { throw 'Seller link did not start the installed tester' }
try {
  $updated=$exe
  if ($v -ne $expected) {
    for ($n=0; $n -lt 65; $n++) {
      if (Test-Path "$slots/active") { break }
      if ($n % 5 -eq 0) {
        $count = (Get-ChildItem $slots -Recurse -File -ErrorAction SilentlyContinue).Count
        Write-Host "Staged files: $count"
        Get-Process ByteBridge -ErrorAction SilentlyContinue | Select-Object ProcessName,MainWindowTitle,Responding
      }
      Start-Sleep 2
    }
    if (!(Test-Path "$slots/active")) { throw 'No activated slot' }
    $id = (Get-Content "$slots/active" -Raw).Trim()
    if ($id -notmatch '^[0-9a-f]{32}$') { throw 'Invalid slot' }
    $updated = Join-Path "$slots/$id" ByteBridge.exe
  }
  $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($updated).FileVersion
  if ($version -ne "$expected.0") { throw "Unexpected version $version" }
  Start-Sleep 5
  if (!(Get-Process ByteBridge -ErrorAction SilentlyContinue | Where-Object Path -eq $updated)) { throw 'New process did not stay open' }
  Write-Host "Verified running application: $version"
  Confirm-Job $draft $draftSecret 'Seller'
  Write-Host "Verified seller draft handoff across update from $v"
  if ([version]$expected -ge [version]'1.6.53') {
    $hardware=Get-CimInstance Win32_Service -Filter "Name='ByteBridgeHardware'"
    $driver=Get-CimInstance Win32_SystemDriver -Filter "Name='PawnIO'"
    Write-Host "Automatic hardware setup from $v to $expected. Service=$($hardware.State) PawnIO=$($driver.State)"
    if ($hardware.State -ne 'Running' -or $hardware.StartMode -ne 'Auto') {throw 'Automatic ByteBridge Hardware setup failed'}
    if ($driver.State -ne 'Running') {throw 'Automatic PawnIO setup failed'}
  }
  $app=Get-Process ByteBridge | Where-Object Path -eq $updated
  if ($app.MainWindowTitle -cne "ByteBridge Tester 1.0") {throw 'Native title not updated'}
  $registered=(Get-Item $command).GetValue('')
  if ($registered -ne ('"'+$exe+'" "%1"')) { throw 'Installer is no longer the protocol handler' }
  if (!$app.CloseMainWindow() -or !$app.WaitForExit(15000)) { throw 'Closing Windows form failed' }
  $settings=Join-Path $env:LOCALAPPDATA 'ByteBridge/Hardware Tester/window.json'
  $saved=Get-Content $settings -Raw | ConvertFrom-Json
  if ($saved.Width -lt 1 -or $saved.Height -lt 1 -or $saved.Dpi -lt 48) {throw 'Placement not saved'}
  Write-Host "Verified saving placement: $($saved.Width) x $($saved.Height), DPI $($saved.Dpi)"
  Start-Sleep 2
  $job=[Guid]::NewGuid().ToString('N')
  $secret='a'*64
  $uri="bytebridge://order/gpu/$job/$secret/2700/1/1280/2"
  $info=[Diagnostics.ProcessStartInfo]::new($uri)
  $info.UseShellExecute=$true
  [Diagnostics.Process]::Start($info) | Out-Null
  Confirm-Job $job $secret 'Buyer'
  if (!(Get-Process ByteBridge | Where-Object Path -eq $updated)) {throw 'Buyer did not run in updated app'}
  Write-Host "Verified Standard GPU buyer handoff from $v without reinstall"
} catch {
  Get-Process ByteBridge -ErrorAction SilentlyContinue | Select-Object ProcessName,MainWindowTitle,Responding | Format-List
  Get-WinEvent -FilterHashtable @{LogName='Application';ProviderName='.NET Runtime';StartTime=(Get-Date).AddMinutes(-5)} -ErrorAction SilentlyContinue | ForEach-Object { if ($_.Message -match 'ByteBridge') { $_.Message.Substring(0,[Math]::Min(800,$_.Message.Length)) } }
  throw
} finally {
  Get-Process ByteBridge -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$base*" } | Stop-Process
}
