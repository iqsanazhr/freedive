$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc  = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "x64 C# compiler not found at $csc"
}

$binDir = Join-Path $root "bin"
if (-not (Test-Path $binDir)) {
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
}

Get-Process -Name "Freedive", "electron" -ErrorAction SilentlyContinue | Where-Object {
    try { $_.Path -like "$root*" } catch { $false }
} | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 300

$outExe = Join-Path $binDir "Freedive.exe"
$ico    = Join-Path $root "assets\freedive.ico"
$src    = Join-Path $root "src\Launcher.cs"

Write-Host "Compiling Freedive.exe x64 GPU Launcher (120Hz Chromium/Skia + Win32 DWM Acrylic)..."
& $csc /nologo /target:winexe /platform:x64 /optimize+ `
    "/win32icon:$ico" `
    "/out:$outExe" `
    /r:System.dll `
    /r:System.Windows.Forms.dll `
    $src

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}

$size = (Get-Item $outExe).Length
Write-Host "Build succeeded: $outExe ($size bytes)"

$voiceOutExe = Join-Path $binDir "FreediveVoiceSync.exe"
$voiceSrc    = Join-Path $root "src\VoiceSyncDaemon.cs"
$wpfDir      = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"

Get-Process -Name "FreediveVoiceSync" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 150

Write-Host "Compiling FreediveVoiceSync.exe x64 (Native Windows UIA Voice Mode Reader + Per-Process WASAPI 3-Band Sensor)..."
& $csc /nologo /target:exe /platform:x64 /optimize+ `
    "/out:$voiceOutExe" `
    /r:System.dll `
    /r:System.Core.dll `
    "/r:$wpfDir\UIAutomationClient.dll" `
    "/r:$wpfDir\UIAutomationTypes.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    $voiceSrc

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for FreediveVoiceSync.exe with exit code $LASTEXITCODE"
}

$vSize = (Get-Item $voiceOutExe).Length
Write-Host "Build succeeded: $voiceOutExe ($vSize bytes)"

$uiaOutExe = Join-Path $binDir "FreediveUia.exe"
$uiaSrc    = Join-Path $root "src\FreediveUiaServer.cs"

Get-Process -Name "FreediveUia" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 150

Write-Host "Compiling FreediveUia.exe x64 (Native Windows UIA + Silent Background Act + App Switcher + Clipboard Daemon)..."
& $csc /nologo /target:exe /platform:x64 /optimize+ `
    "/out:$uiaOutExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Drawing.dll `
    /r:System.Windows.Forms.dll `
    "/r:$wpfDir\UIAutomationClient.dll" `
    "/r:$wpfDir\UIAutomationTypes.dll" `
    "/r:$wpfDir\WindowsBase.dll" `
    $uiaSrc

if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed for FreediveUia.exe with exit code $LASTEXITCODE"
}

$uSize = (Get-Item $uiaOutExe).Length
Write-Host "Build succeeded: $uiaOutExe ($uSize bytes)"
