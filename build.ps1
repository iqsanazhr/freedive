$ErrorActionPreference = "Stop"

$root   = Split-Path -Parent $MyInvocation.MyCommand.Path
$fwDir  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$csc    = Join-Path $fwDir "csc.exe"
$wpfDir = Join-Path $fwDir "WPF"
if (-not (Test-Path $csc)) {
    throw "x64 C# compiler not found at $csc"
}

$binDir = Join-Path $root "bin"
if (-not (Test-Path $binDir)) {
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
}

Write-Host "Stopping running Spacedive processes (Launcher, Electron, Bridge, Serve, UIA, VoiceSync, AudioCap)..."

# 1. Stop Spacedive launcher and owned Electron processes first
Get-Process -Name "Spacedive", "electron" -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -like "$root*" } catch { $false }
} | Stop-Process -Force -ErrorAction SilentlyContinue

# 2. Stop Spacedive Python daemons without touching MCP stdio host
Get-CimInstance Win32_Process -Filter "Name = 'python.exe' OR Name = 'pythonw.exe'" -ErrorAction SilentlyContinue | Where-Object {
    $_.CommandLine -match "spacedive_bridge\.py|spacedive_serve\.py|voice_stt_worker\.py"
} | ForEach-Object {
    Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
}

# 3. Stop SpacediveVoiceSync, SpacediveUia, and SpacediveAudioCap native daemons
Get-Process -Name "SpacediveVoiceSync", "SpacediveUia", "SpacediveAudioCap" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue

# Wait briefly for Windows kernel file locks on bin\*.exe to release
for ($attempt = 0; $attempt -lt 10; $attempt++) {
    $stillRunning = @(Get-Process -Name "Spacedive", "SpacediveVoiceSync", "SpacediveUia", "SpacediveAudioCap" -ErrorAction SilentlyContinue | Where-Object {
        try { $_.Path -like "$root*" } catch { $true }
    })
    if ($stillRunning.Count -eq 0) { break }
    Start-Sleep -Milliseconds 150
}
Start-Sleep -Milliseconds 250

$outExe = Join-Path $binDir "Spacedive.exe"
$ico    = Join-Path $root "assets\spacedive.ico"
$src    = Join-Path $root "src\Launcher.cs"

Write-Host "Compiling Spacedive.exe x64 Windowless GPU Launcher (0 MB Idle Exit + Win32 MessageBoxW)..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    "/win32icon:$ico" `
    "/out:$outExe" `
    /r:System.dll `
    $src

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for Spacedive.exe with exit code $LASTEXITCODE"
}

$size = (Get-Item $outExe).Length
Write-Host "Build succeeded: $outExe ($size bytes)"

$voiceOutExe = Join-Path $binDir "SpacediveVoiceSync.exe"
$voiceSrc    = Join-Path $root "src\VoiceSyncDaemon.cs"

Write-Host "Compiling SpacediveVoiceSync.exe x64 (On-Demand WASAPI Mic + Zero-Alloc 3-Band Sensor + MTA UIA Reader)..."
& $csc /nologo /target:exe /platform:x64 /optimize+ `
    "/out:$voiceOutExe" `
    /r:System.dll `
    /r:System.Core.dll `
    "/r:$wpfDir\UIAutomationClient.dll" `
    "/r:$wpfDir\UIAutomationTypes.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    $voiceSrc

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for SpacediveVoiceSync.exe with exit code $LASTEXITCODE"
}

$vSize = (Get-Item $voiceOutExe).Length
Write-Host "Build succeeded: $voiceOutExe ($vSize bytes)"

$uiaOutExe   = Join-Path $binDir "SpacediveUia.exe"
$uiaSrc      = Join-Path $root "src\SpacediveUiaServer.cs"
$osBridgeSrc = Join-Path $root "src\SpacediveOsBridge.cs"

Write-Host "Compiling SpacediveUia.exe x64 (Native COM CUIAutomation8 + SetWinEventHook + All-Window IsPassword + v0.6 Menu/Tooltip Inspector + OS Symbiosis Bridge)..."
& $csc /nologo /target:exe /platform:x64 /optimize+ `
    "/out:$uiaOutExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Data.dll `
    /r:System.Drawing.dll `
    /r:System.Management.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Runtime.dll `
    /r:System.Runtime.InteropServices.WindowsRuntime.dll `
    "/r:$wpfDir\UIAutomationClient.dll" `
    "/r:$wpfDir\UIAutomationTypes.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    "/r:C:\Windows\System32\WinMetadata\Windows.Foundation.winmd" `
    "/r:C:\Windows\System32\WinMetadata\Windows.Media.winmd" `
    "/r:C:\Windows\System32\WinMetadata\Windows.Storage.winmd" `
    "/r:C:\Windows\System32\WinMetadata\Windows.Devices.winmd" `
    $uiaSrc `
    $osBridgeSrc

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for SpacediveUia.exe with exit code $LASTEXITCODE"
}

$uSize = (Get-Item $uiaOutExe).Length
Write-Host "Build succeeded: $uiaOutExe ($uSize bytes)"

$audioCapOutExe = Join-Path $binDir "SpacediveAudioCap.exe"
$audioCapSrc    = Join-Path $root "src\SpacediveAudioCap.cs"

Write-Host "Compiling SpacediveAudioCap.exe x64 (On-Demand Dual WASAPI Shared-Mode Loopback + Mic 48kHz Stereo Named-Pipe Muxer)..."
& $csc /nologo /target:exe /platform:x64 /optimize+ `
    "/out:$audioCapOutExe" `
    /r:System.dll `
    /r:System.Core.dll `
    $audioCapSrc

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for SpacediveAudioCap.exe with exit code $LASTEXITCODE"
}

$aSize = (Get-Item $audioCapOutExe).Length
Write-Host "Build succeeded: $audioCapOutExe ($aSize bytes)"
