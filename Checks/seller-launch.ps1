# Isolated Windows release runner only. No user registry or physical GPU tests.
param([Parameter(Mandatory=$true)][string]$Exe)
$ErrorActionPreference='Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Expected an isolated hosted runner' }
$key='HKCU:\Software\Classes\bytebridge'
if (Test-Path $key) { throw 'Expected an unused protocol' }
$cmd="$key\shell\open\command"
$root=Join-Path (Split-Path $Exe) 'bb-versions'
$orphan=Join-Path $root ([guid]::NewGuid().ToString('N')+'\ByteBridge.exe')
$stale='"'+$orphan+'" "%1"'
$expected='"'+$Exe+'" "%1"'
try {
  New-Item $cmd -Force | Out-Null
  Set-ItemProperty $key -Name 'URL Protocol' -Value ''
  Set-Item $cmd -Value $stale
  $shortcut=Start-Process $Exe -PassThru
  for ($i=0;$i -lt 60;$i++){
    if ((Get-Item $cmd).GetValue('') -eq $expected) { break }
    if ($shortcut.HasExited) { throw 'Startup failed during repair' }
    Start-Sleep 1
  }
  if ((Get-Item $cmd).GetValue('') -ne $expected) { throw 'Stale slot was not repaired' }
  Write-Host 'Repaired seller URL after a deleted update slot'
  # A reinstall may leave an older or unusable slot. Only the installed
  # executable may recover the draft, without activating this directory.
  $broken=[guid]::NewGuid().ToString('N')
  $folder=Join-Path $root $broken
  New-Item -ItemType Directory -Force $folder | Out-Null
  Set-Content "$folder/release.json" '{}'
  Set-Content "$folder/ByteBridge.exe" 'not executable'
  Set-Content "$root/active" $broken
  # Leave the first tester open, as when returning to the site from the app.
  $job=[Guid]::NewGuid().ToString('N')
  $secret='b'*64
  $info=[Diagnostics.ProcessStartInfo]::new("bytebridge://pages/gpu/$job/$secret")
  $info.UseShellExecute=$true
  [Diagnostics.Process]::Start($info) | Out-Null
  $port=40000+([Convert]::ToInt32($job.Substring(0,4),16)%8000)
  $proof=[Convert]::ToHexString([Security.Cryptography.HMACSHA256]::HashData([Convert]::FromHexString($secret),[Text.Encoding]::ASCII.GetBytes("bb-tab-v1/$job"))).ToLowerInvariant()
  $connected=$false
  for ($i=0;$i -lt 45;$i++){
    Start-Sleep 1
    try {
      $reply=Invoke-WebRequest "http://127.0.0.1:$port/bytebridge/result" -Headers @{Origin='https://kingbood.github.io';'X-ByteBridge-Job'=$proof} -TimeoutSec 3 -NoProxy
      if ($reply.Content -eq '#bb-connect') { $connected=$true;break }
    }catch{}
  }
  if (!$connected) { throw 'Windows seller handoff did not reach the draft listener' }
  if ((Get-Content "$root/active" -Raw).Trim() -ne $broken) { throw 'Protocol changed active slot' }
  Write-Host 'Verified installer recovery from a broken slot'
  Write-Host 'Verified GPU seller handoff while the desktop tester was open'
}finally{
  Get-Process ByteBridge -ErrorAction SilentlyContinue | Where-Object Path -eq $Exe | Stop-Process -Force
  if (Test-Path $key) { Remove-Item -Recurse -Force $key }
}
