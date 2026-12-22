# Windows x64, PowerShell 7 or later. No downloads or installation.
[CmdletBinding()]
param(
    [string] $Archive,
    [string] $Zig
)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
$priorGlobal = $env:ZIG_GLOBAL_CACHE_DIR
$priorLocal = $env:ZIG_LOCAL_CACHE_DIR
try {
    if ($Archive -and $Zig) { throw 'Specify either -Archive or -Zig.' }
    $tools = Join-Path $PSScriptRoot '.tools'
    if ($Archive) {
        $package = (Resolve-Path -LiteralPath $Archive).Path
        $expected = 'd859994725ef9402381e557c60bb57497215682e355204d754ee3df75ee3c158'
        if ((Get-FileHash -LiteralPath $package -Algorithm SHA256).Hash -ne $expected) {
            throw 'Unexpected archive SHA-256. Expected official Zig 0.13.0 x86_64 Windows.'
        }
        $zip = [IO.Compression.ZipFile]::OpenRead($package)
        try {
            # Freestanding C with no C headers. Extract only the required tools and sentinels.
            foreach ($part in 'zig.exe','LICENSE','lib/std/std.zig','lib/std/zig.zig') {
                $entry = $zip.GetEntry("zig-windows-x86_64-0.13.0/$part")
                if (!$entry) { throw "Archive missing $part" }
                $to = Join-Path $tools $part
                [IO.Directory]::CreateDirectory((Split-Path $to)) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,$to,$true)
            }
        } finally { $zip.Dispose() }
    }
    if (!$Zig) { $Zig = Join-Path $tools 'zig.exe' }
    $Zig = (Resolve-Path -LiteralPath $Zig).Path
    $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $PSScriptRoot '.cache/global'
    $env:ZIG_LOCAL_CACHE_DIR = Join-Path $PSScriptRoot '.cache/local'
    if ((& $Zig version) -ne '0.13.0') { throw 'Use Zig 0.13.0 for this build.' }
    [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '.check')) | Out-Null
    $flags = @('cc','-target','x86_64-windows-gnu','-std=c11','-O2','-Wall','-Wextra','-Werror',
        '-ffreestanding','-fshort-wchar','-fno-builtin','-fno-strict-aliasing','-fno-stack-protector',
        '-fno-asynchronous-unwind-tables','-fno-unwind-tables','-mno-red-zone','-mgeneral-regs-only','-nostdinc')
    $link = @('lld-link','/nodefaultlib','/machine:x64','/fixed:no','/dynamicbase','/nxcompat',
        '/timestamp:0','/opt:ref','/opt:icf')
    & $Zig @flags -c test.c -o .check/test.obj
    if ($LASTEXITCODE) { throw 'Host test compilation failed.' }
    & $Zig @link /entry:SelfTest /subsystem:console /out:.check/simulation.exe .check/test.obj
    if ($LASTEXITCODE) { throw 'Host test link failed.' }
    # This is the ordinary Windows simulation only. Firmware code runs against
    # a sealed set of mock services. The EFI application is never launched.
    & .\.check\simulation.exe
    if ($LASTEXITCODE -ne 7001) { throw "Simulation failed, test.c line, 1000 + report-test.h line, or host status $LASTEXITCODE" }
    Write-Output 'OK - sweep, corruption, interruption, consent and simulated UEFI file tests'
    & $Zig @flags -c boot.c -o .check/boot.obj
    if ($LASTEXITCODE) { throw 'EFI compilation failed.' }
    & $Zig @link /entry:EfiMain /subsystem:efi_application /out:.check/candidate.efi .check/boot.obj
    if ($LASTEXITCODE) { throw 'EFI link failed.' }
    & python -B check_pe.py .check/candidate.efi
    if ($LASTEXITCODE) { throw 'PE structure check failed.' }
    [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'dist')) | Out-Null
    Copy-Item -LiteralPath .check/candidate.efi -Destination dist/ByteBridge-RAM-x64.efi -Force
    Copy-Item -LiteralPath README.md -Destination dist/README.md -Force
    $hash = (Get-FileHash -LiteralPath dist/ByteBridge-RAM-x64.efi -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  ByteBridge-RAM-x64.efi" | Set-Content -LiteralPath dist/SHA256SUMS.txt -Encoding ascii
    Compress-Archive -LiteralPath dist/ByteBridge-RAM-x64.efi,dist/README.md,dist/SHA256SUMS.txt -DestinationPath dist/ByteBridge-RAM-x64.zip -Force
    Write-Output "dist/ByteBridge-RAM-x64.efi SHA256 $hash"
} finally {
    $env:ZIG_GLOBAL_CACHE_DIR = $priorGlobal
    $env:ZIG_LOCAL_CACHE_DIR = $priorLocal
    Pop-Location
}
