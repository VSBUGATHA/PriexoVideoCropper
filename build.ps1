param(
    [string]$FfmpegBinDir = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$netDir = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
$wpfDir = Join-Path $netDir "WPF"

if (-not (Test-Path $csc)) { throw "C# compiler not found at $csc" }

$buildDir = Join-Path $root "build"
$stageDir = Join-Path $buildDir "stage"
$distDir = Join-Path $root "dist"
$assetsDir = Join-Path $root "assets"
New-Item -ItemType Directory -Force -Path $buildDir, $stageDir, $distDir, $assetsDir | Out-Null

# Locate FFmpeg binaries to bundle into Setup
if ([string]::IsNullOrWhiteSpace($FfmpegBinDir)) {
    $fileeBin = Join-Path $env:LOCALAPPDATA "Filee\engines\ffmpeg\bin"
    $vendorBin = Join-Path $root "vendor\ffmpeg"
    if (Test-Path (Join-Path $vendorBin "ffmpeg.exe")) { $FfmpegBinDir = $vendorBin }
    elseif (Test-Path (Join-Path $fileeBin "ffmpeg.exe")) { $FfmpegBinDir = $fileeBin }
    else {
        $onPath = Get-Command ffmpeg.exe -ErrorAction SilentlyContinue
        if ($onPath) { $FfmpegBinDir = Split-Path -Parent $onPath.Source }
    }
}
if ([string]::IsNullOrWhiteSpace($FfmpegBinDir) -or -not (Test-Path (Join-Path $FfmpegBinDir "ffmpeg.exe"))) {
    throw "FFmpeg binaries not found to bundle into setup. Pass -FfmpegBinDir <folder>."
}
Write-Host "Bundling FFmpeg from: $FfmpegBinDir"

# 1. Generate application icon
$iconGenExe = Join-Path $buildDir "IconGenerator.exe"
$icoPath = Join-Path $assetsDir "PriexoVideoCropper.ico"
& $csc /nologo /optimize+ /platform:x64 /out:$iconGenExe `
    /r:System.Drawing.dll `
    "$root\src\Tools\IconGenerator.cs"
if ($LASTEXITCODE -ne 0) { throw "IconGenerator compile failed." }
& $iconGenExe $icoPath
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $icoPath)) { throw "Icon generation failed." }

# 2. Compile PriexoVideoCropper.exe (WPF desktop app)
$appExe = Join-Path $distDir "PriexoVideoCropper.exe"
& $csc /nologo /optimize+ /platform:x64 /target:winexe /win32icon:$icoPath /out:$appExe `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$netDir\System.Xaml.dll" `
    "$root\src\Core\Models.cs" `
    "$root\src\Core\FfmpegLocator.cs" `
    "$root\src\Core\BlackBarDetector.cs" `
    "$root\src\Core\VideoProcessor.cs" `
    "$root\src\App\Theme.cs" `
    "$root\src\App\Dialogs.cs" `
    "$root\src\App\MainWindow.cs" `
    "$root\src\App\Program.cs"
if ($LASTEXITCODE -ne 0) { throw "PriexoVideoCropper.exe compile failed." }
Write-Host "Built: $appExe"

# 3. Compile Uninstall.exe
$uninstallExe = Join-Path $buildDir "Uninstall.exe"
& $csc /nologo /optimize+ /platform:x64 /target:winexe /win32icon:$icoPath /out:$uninstallExe `
    /r:System.dll /r:System.Core.dll `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$netDir\System.Xaml.dll" `
    "$root\src\Setup\ShortcutHelper.cs" `
    "$root\src\Setup\UninstallerApp.cs"
if ($LASTEXITCODE -ne 0) { throw "Uninstall.exe compile failed." }
Write-Host "Built: $uninstallExe"

# 4. Stage payload and create payload.zip
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
$stageFfmpeg = Join-Path $stageDir "ffmpeg"
New-Item -ItemType Directory -Force -Path $stageFfmpeg | Out-Null
Copy-Item $appExe $stageDir
Copy-Item $icoPath $stageDir
Copy-Item $uninstallExe $stageDir
Get-ChildItem $FfmpegBinDir -File | Where-Object { $_.Name -ne "ffplay.exe" } | Copy-Item -Destination $stageFfmpeg

$payloadZip = Join-Path $buildDir "payload.zip"
if (Test-Path $payloadZip) { Remove-Item $payloadZip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host "Packaged payload.zip: $([math]::Round((Get-Item $payloadZip).Length / 1MB, 2)) MB"

# 5. Compile PriexoVideoCropperSetup.exe embedding payload.zip
$setupExe = Join-Path $distDir "PriexoVideoCropperSetup.exe"
& $csc /nologo /optimize+ /platform:x64 /target:winexe /win32icon:$icoPath /out:$setupExe `
    /resource:"$payloadZip,PriexoVideoCropper.Setup.payload.zip" `
    /r:System.dll /r:System.Core.dll /r:System.Windows.Forms.dll `
    /r:"$netDir\System.IO.Compression.dll" `
    /r:"$netDir\System.IO.Compression.FileSystem.dll" `
    /r:"$wpfDir\WindowsBase.dll" `
    /r:"$wpfDir\PresentationCore.dll" `
    /r:"$wpfDir\PresentationFramework.dll" `
    /r:"$netDir\System.Xaml.dll" `
    "$root\src\Setup\ShortcutHelper.cs" `
    "$root\src\Setup\SetupApp.cs"
if ($LASTEXITCODE -ne 0) { throw "PriexoVideoCropperSetup.exe compile failed." }
Write-Host "Built Setup Installer: $setupExe ($([math]::Round((Get-Item $setupExe).Length / 1MB, 2)) MB)"

# 6. Compile Unit Tests
$testsExe = Join-Path $buildDir "PriexoVideoCropper.Tests.exe"
& $csc /nologo /optimize+ /platform:x64 /out:$testsExe `
    /r:System.dll /r:System.Core.dll `
    "$root\src\Core\Models.cs" `
    "$root\src\Core\FfmpegLocator.cs" `
    "$root\src\Core\BlackBarDetector.cs" `
    "$root\src\Core\VideoProcessor.cs" `
    "$root\tests\PriexoTests.cs"
if ($LASTEXITCODE -ne 0) { throw "PriexoVideoCropper.Tests.exe compile failed." }
Write-Host "Built Tests: $testsExe"
