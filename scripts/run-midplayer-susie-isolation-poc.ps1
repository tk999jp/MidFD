[CmdletBinding()]
param(
    [string]$OutputRoot,
    [string]$VsDevCmdPath
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$fixtureSourceRoot = Join-Path $repoRoot 'src\MidPlayer\Poc\SusieSpi'
$playerProject = Join-Path $repoRoot 'src\MidPlayer\MidPlayer.csproj'

if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $runName = 'midplayer-susie-isolation-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $OutputRoot = Join-Path $repoRoot (Join-Path 'artifacts\tmp' $runName)
}
if (-not [IO.Path]::IsPathRooted($OutputRoot)) { $OutputRoot = Join-Path $repoRoot $OutputRoot }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
$repoPrefix = $repoRoot.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (-not $OutputRoot.Equals($repoRoot, [StringComparison]::OrdinalIgnoreCase) -and -not $OutputRoot.StartsWith($repoPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "OutputRoot must stay inside ProjectRoot: $OutputRoot"
}
if (Test-Path -LiteralPath $OutputRoot) { throw "Refusing to overwrite an existing PoC output directory: $OutputRoot" }

$playerOutput = Join-Path $OutputRoot 'player'
$pluginsRoot = Join-Path $OutputRoot 'plugins'
$inputRoot = Join-Path $OutputRoot 'input'
$resultsRoot = Join-Path $OutputRoot 'results'
foreach ($path in @($OutputRoot, $playerOutput, $pluginsRoot, $inputRoot, $resultsRoot)) {
    New-Item -ItemType Directory -Path $path -Force | Out-Null
}

if ([string]::IsNullOrWhiteSpace($VsDevCmdPath)) {
    $programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
    $VsDevCmdPath = Join-Path $programFilesX86 'Microsoft Visual Studio\2022\BuildTools\Common7\Tools\VsDevCmd.bat'
}
if (-not (Test-Path -LiteralPath $VsDevCmdPath)) { throw "Visual Studio developer environment script is missing: $VsDevCmdPath" }

function Import-VsEnvironment([string]$architecture) {
    $cmdLine = 'call "{0}" -no_logo -arch={1} -host_arch=x64 >nul && set' -f $VsDevCmdPath, $architecture
    $environmentLines = @(& $env:ComSpec /d /c $cmdLine)
    if ($LASTEXITCODE -ne 0) { throw "VsDevCmd failed for $architecture with exit code $LASTEXITCODE" }
    foreach ($line in $environmentLines) {
        $separator = $line.IndexOf('=')
        if ($separator -gt 0) {
            [Environment]::SetEnvironmentVariable($line.Substring(0, $separator), $line.Substring($separator + 1), [EnvironmentVariableTarget]::Process)
        }
    }
    if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) { throw "The $architecture C compiler is unavailable." }
}

function Build-Fixture([string]$architecture, [string]$name, [string]$definitionFile, [string]$machine) {
    Import-VsEnvironment $architecture
    $outputDirectory = Join-Path $pluginsRoot $name
    $objectDirectory = Join-Path $OutputRoot ("obj\" + $name)
    New-Item -ItemType Directory -Path $outputDirectory, $objectDirectory -Force | Out-Null
    $extension = if ($architecture -eq 'x86') { '.spi' } else { '.sph' }
    $dllPath = Join-Path $outputDirectory ($name + $extension)
    $defPath = Join-Path $fixtureSourceRoot $definitionFile
    $sourcePath = Join-Path $fixtureSourceRoot 'susie_fixture.c'
    $importLibraryPath = Join-Path $outputDirectory ($name + '.lib')
    $compilerArgs = @('/nologo', '/LD', '/W4', '/O2', '/D_CRT_SECURE_NO_WARNINGS', "/Fo$objectDirectory\", $sourcePath,
        '/link', "/DEF:$defPath", "/MACHINE:$machine", 'ws2_32.lib', "/IMPLIB:$importLibraryPath", "/OUT:$dllPath")
    & cl.exe @compilerArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$architecture SPI fixture build failed with exit code $LASTEXITCODE" }
    return $dllPath
}

function Read-PeMachine([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    if ($bytes.Length -lt 64 -or [BitConverter]::ToUInt16($bytes, 0) -ne 0x5a4d) { throw "Invalid PE image: $path" }
    $peOffset = [BitConverter]::ToInt32($bytes, 0x3c)
    if ($peOffset -lt 64 -or $peOffset -gt $bytes.Length - 6) { throw "Invalid PE header offset: $path" }
    return [BitConverter]::ToUInt16($bytes, $peOffset + 4)
}

Write-Host "PoC output: $OutputRoot"
dotnet build $playerProject --no-restore -c Debug -p:PlatformTarget=x64 -p:RuntimeIdentifier=win-x64
if ($LASTEXITCODE -ne 0) { throw "MidPlayer build failed with exit code $LASTEXITCODE" }

$sourcePlayerOutput = Join-Path $repoRoot 'src\MidPlayer\bin\Debug\net10.0-windows\win-x64'
Copy-Item -Path (Join-Path $sourcePlayerOutput '*') -Destination $playerOutput -Recurse -Force
$playerExe = Join-Path $playerOutput 'MidPlayer.exe'
$host32Exe = Join-Path $playerOutput 'SusieHost32\SusieHost32.exe'
$host64Exe = Join-Path $playerOutput 'SusieHost64\SusieHost64.exe'
if ((Read-PeMachine $playerExe) -ne 0x8664) { throw 'MidPlayer apphost is not x64.' }
if ((Read-PeMachine $host32Exe) -ne 0x014c) { throw 'SusieHost32 apphost is not x86.' }
if ((Read-PeMachine $host64Exe) -ne 0x8664) { throw 'SusieHost64 apphost is not x64.' }

$programFilesX86 = [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')
$x86Dotnet = Join-Path $programFilesX86 'dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $x86Dotnet)) { throw "x86 .NET host is missing: $x86Dotnet" }
$x86RuntimeList = @(& $x86Dotnet --list-runtimes)
if ($LASTEXITCODE -ne 0 -or -not ($x86RuntimeList -match '^Microsoft\.WindowsDesktop\.App 10\.')) {
    throw 'The x86 Microsoft.WindowsDesktop.App 10 runtime is not installed.'
}
$x64RuntimeList = @(& dotnet --list-runtimes)
if ($LASTEXITCODE -ne 0 -or -not ($x64RuntimeList -match '^Microsoft\.WindowsDesktop\.App 10\.')) {
    throw 'The x64 Microsoft.WindowsDesktop.App 10 runtime is not installed.'
}

$plugin32 = Build-Fixture 'x86' 'fixture32' 'exports-full-x86.def' 'X86'
$plugin64 = Build-Fixture 'x64' 'fixture64' 'exports-full-x64.def' 'X64'
if ((Read-PeMachine $plugin32) -ne 0x014c) { throw 'The generated .spi fixture is not x86.' }
if ((Read-PeMachine $plugin64) -ne 0x8664) { throw 'The generated .sph fixture is not x64.' }

function New-PocInput([string]$path, [byte]$mode, [int]$width = 2, [int]$height = 2, [byte[]]$extra = @()) {
    $bytes = [Collections.Generic.List[byte]]::new()
    foreach ($value in [byte[]](0x4d, 0x50, 0x4f, 0x43, $mode)) { $bytes.Add($value) }
    if ($mode -eq 0) {
        foreach ($value in [BitConverter]::GetBytes($width)) { $bytes.Add($value) }
        foreach ($value in [BitConverter]::GetBytes($height)) { $bytes.Add($value) }
    }
    foreach ($value in $extra) { $bytes.Add($value) }
    [IO.File]::WriteAllBytes($path, $bytes.ToArray())
    return $path
}

function New-TestBitmap([string]$path) {
    $stream = [IO.File]::Create($path)
    try {
        $writer = [IO.BinaryWriter]::new($stream)
        try {
            $writer.Write([UInt16]0x4d42); $writer.Write([UInt32]70); $writer.Write([UInt16]0); $writer.Write([UInt16]0)
            $writer.Write([UInt32]54); $writer.Write([UInt32]40); $writer.Write([Int32]2); $writer.Write([Int32]2)
            $writer.Write([UInt16]1); $writer.Write([UInt16]24); $writer.Write([UInt32]0); $writer.Write([UInt32]16)
            $writer.Write([Int32]0); $writer.Write([Int32]0); $writer.Write([UInt32]0); $writer.Write([UInt32]0)
            $writer.Write([byte[]](255, 0, 0, 255, 255, 255, 0, 0, 0, 0, 255, 0, 255, 0, 0, 0))
        }
        finally { $writer.Dispose() }
    }
    finally { $stream.Dispose() }
    return $path
}

$unicodeDirectory = Join-Path $inputRoot 'unicode-🧪 folder'
$protectedDirectory = Join-Path $OutputRoot 'protected'
New-Item -ItemType Directory -Path $unicodeDirectory, $protectedDirectory -Force | Out-Null
$unicodeImage32 = New-PocInput (Join-Path $unicodeDirectory 'image space.poc') 0
$image64 = New-PocInput (Join-Path $inputRoot 'image space.p64') 0
$fallbackImage = New-PocInput (Join-Path $inputRoot 'file fallback.fbk') 7
$hangImage = New-PocInput (Join-Path $inputRoot 'host hang.hang') 3
$retryImage = New-PocInput (Join-Path $inputRoot 'retry after host exit.p64') 0
$fourKImage = New-PocInput (Join-Path $inputRoot 'fixture 4k.poc') 0 4096 4096
$eightKImage = New-PocInput (Join-Path $inputRoot 'fixture 8k.p64') 0 8192 8192
$probePath = Join-Path $protectedDirectory 'read-probe.txt'
[IO.File]::WriteAllText($probePath, 'MidFD restricted fixture marker', [Text.UTF8Encoding]::new($false))
$fileProbeImage = New-PocInput (Join-Path $inputRoot 'filesystem probe.fs') 5 2 2 ([Text.Encoding]::ASCII.GetBytes($probePath + [char]0))

$listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
$listener.Start()
$networkPort = [UInt16]$listener.LocalEndpoint.Port
$networkProbeImage = New-PocInput (Join-Path $inputRoot 'network probe.net') 6 2 2 ([BitConverter]::GetBytes($networkPort))
$standardBitmap = New-TestBitmap (Join-Path $inputRoot 'standard decoder.bmp')

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
namespace MidFD.Poc {
    [StructLayout(LayoutKind.Sequential)]
    public struct MemoryStatusEx {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
    public static class NativeMemoryStatus {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
        public static ulong GetAvailablePhysicalMemory() {
            var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
            if (!GlobalMemoryStatusEx(ref status)) throw new Win32Exception(Marshal.GetLastWin32Error());
            return status.AvailablePhysical;
        }
    }
}
'@
$runEightK = $false
try { $runEightK = [MidFD.Poc.NativeMemoryStatus]::GetAvailablePhysicalMemory() -ge 4GB }
catch { $runEightK = $false }

$cases = [Collections.Generic.List[object]]::new()
$cases.Add([ordered]@{ name = 'x86-unicode-mmf'; pluginPath = $plugin32; imagePath = $unicodeImage32 })
$cases.Add([ordered]@{ name = 'x64-sph-mmf'; pluginPath = $plugin64; imagePath = $image64 })
$cases.Add([ordered]@{ name = 'sandbox-file-access-denied'; pluginPath = $plugin32; imagePath = $fileProbeImage })
$cases.Add([ordered]@{ name = 'sandbox-network-access-denied'; pluginPath = $plugin64; imagePath = $networkProbeImage })
$cases.Add([ordered]@{ name = 'memory-to-sandbox-file-fallback'; pluginPath = $plugin32; imagePath = $fallbackImage })
$cases.Add([ordered]@{ name = 'cancel-hung-host-and-restart'; pluginPath = $plugin64; imagePath = $hangImage; cancelAfterMilliseconds = 4000; retryImagePath = $retryImage })
$cases.Add([ordered]@{ name = 'decode-4k-transfer'; pluginPath = $plugin32; imagePath = $fourKImage })
if ($runEightK) { $cases.Add([ordered]@{ name = 'decode-8k-transfer'; pluginPath = $plugin64; imagePath = $eightKImage }) }
$cases.Add([ordered]@{ name = 'standard-decoder'; pluginPath = ''; imagePath = $standardBitmap; forceStandardDecoder = $true; allowStandardFallback = $true })

$manifest = [ordered]@{ plugins = @($plugin32, $plugin64); cases = @($cases.ToArray()) }
$manifestPath = Join-Path $resultsRoot 'manifest.json'
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
$processInfo = [Diagnostics.ProcessStartInfo]::new($playerExe)
$processInfo.WorkingDirectory = $OutputRoot
$processInfo.UseShellExecute = $false
$processInfo.CreateNoWindow = $true
$processInfo.RedirectStandardOutput = $true
$processInfo.RedirectStandardError = $true
$processInfo.Arguments = '--susie-verify "{0}"' -f $manifestPath.Replace('"', '\"')
$process = [Diagnostics.Process]::Start($processInfo)
$stdoutTask = $process.StandardOutput.ReadToEndAsync()
$stderrTask = $process.StandardError.ReadToEndAsync()
if (-not $process.WaitForExit(240000)) {
    $process.Kill()
    $process.WaitForExit()
    throw 'MidPlayer Susie integration verification exceeded the harness-owned 240-second timeout.'
}
$stdout = $stdoutTask.GetAwaiter().GetResult()
$stderr = $stderrTask.GetAwaiter().GetResult()
$listener.Stop()
$runtimeLog = Join-Path $resultsRoot 'integration.json'
[IO.File]::WriteAllText($runtimeLog, ($stdout + [Environment]::NewLine + $stderr), [Text.UTF8Encoding]::new($false))
if ($process.ExitCode -ne 0) { throw "MidPlayer Susie integration verification exited $($process.ExitCode): $stdout $stderr" }
if ([string]::IsNullOrWhiteSpace($stdout)) { throw "MidPlayer Susie integration verification emitted no JSON output. $stderr" }
$observation = $stdout | ConvertFrom-Json -ErrorAction Stop
if ($observation.success -ne $true -or $observation.is64BitProcess -ne $true) { throw "MidPlayer verification failed: $stdout $stderr" }

$metadata = @($observation.results | Where-Object { $_.type -eq 'metadata' })
if ($metadata.Count -ne 2 -or @($metadata | Where-Object { $_.success -ne $true -or $_.extensions -notcontains '.poc' }).Count -ne 0) {
    throw 'One or more architecture-matched Hosts failed to return validated 00IN metadata.'
}
$hostPids = @($observation.hostProcessIds.PSObject.Properties | ForEach-Object { [int]$_.Value } | Sort-Object -Unique)
if ($hostPids.Count -ne 2 -or $hostPids -contains [int]$observation.processId) { throw 'Per-Plugin Host processes were not distinct from the x64 MidPlayer process.' }

function Get-CaseResult([string]$name, [string]$type = 'case') {
    return $observation.results | Where-Object { $_.type -eq $type -and $_.name -eq $name } | Select-Object -First 1
}
function Assert-ImageCase([string]$name, [int]$width, [int]$height, [int]$pixel) {
    $item = Get-CaseResult $name
    if ($null -eq $item -or $item.success -ne $true -or $item.width -ne $width -or $item.height -ne $height -or $item.topLeftArgb -ne $pixel) {
        throw "Case '$name' did not match expected image output."
    }
    return $item
}

$verified = [Collections.Generic.List[object]]::new()
$verified.Add((Assert-ImageCase 'x86-unicode-mmf' 2 2 -65536))
$verified.Add((Assert-ImageCase 'x64-sph-mmf' 2 2 -65536))
$verified.Add((Assert-ImageCase 'memory-to-sandbox-file-fallback' 2 2 -65536))
$verified.Add((Assert-ImageCase 'standard-decoder' 2 2 -65536))
$fileProbe = Get-CaseResult 'sandbox-file-access-denied'
if ($fileProbe.success -ne $true -or $fileProbe.topLeftArgb -ne -65536) { throw 'The AppContainer Host could read the controlled parent-only filesystem marker.' }
$networkProbe = Get-CaseResult 'sandbox-network-access-denied'
if ($networkProbe.success -ne $true -or $networkProbe.topLeftArgb -ne -65536) { throw 'The AppContainer Host connected to the controlled loopback listener.' }
$cancel = Get-CaseResult 'cancel-hung-host-and-restart'
$retry = Get-CaseResult 'cancel-hung-host-and-restart-retry' 'retry'
if ($cancel.cancelled -ne $true -or $retry.success -ne $true -or $retry.width -ne 2) { throw 'The cancelled Host did not remain isolated or could not be recreated.' }
$verified.Add((Assert-ImageCase 'decode-4k-transfer' 4096 4096 -65536))
if ($runEightK) { $verified.Add((Assert-ImageCase 'decode-8k-transfer' 8192 8192 -65536)) }

$summary = [ordered]@{
    midPlayerExe = $playerExe
    midPlayerPeMachine = '0x8664'
    host32PeMachine = '0x014C'
    host64PeMachine = '0x8664'
    x86Runtime = $x86RuntimeList | Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App 10\.' }
    x64Runtime = $x64RuntimeList | Where-Object { $_ -match '^Microsoft\.WindowsDesktop\.App 10\.' }
    fixturePlugins = @($plugin32, $plugin64)
    midPlayerProcessId = $observation.processId
    pluginHostProcessIds = $hostPids
    verifiedCases = @($verified.ToArray())
    fileProbeDenied = $true
    loopbackProbeDenied = $true
    hungHostCancelledAndRecreated = $true
    eightKIncluded = $runEightK
    eightKSkipReason = if ($runEightK) { $null } else { 'Available physical memory below 4 GiB or unavailable.' }
    manifestPath = $manifestPath
    runtimeLogPath = $runtimeLog
}
$summaryPath = Join-Path $resultsRoot 'summary.json'
[IO.File]::WriteAllText($summaryPath, ($summary | ConvertTo-Json -Depth 8), [Text.UTF8Encoding]::new($false))
$summary | ConvertTo-Json -Depth 8 | Write-Output
