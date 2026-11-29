# Priexo Video Cropper

Windows desktop application (WPF, .NET Framework 4.8) powered by FFmpeg for **black-bar video cropping**, **visually lossless & mathematical lossless compression**, and **lossless trimming** at **8K, 4K, and any resolution**, bundled with a standalone Windows Setup installer (`PriexoVideoCropperSetup.exe`) and uninstaller.

## Key Features

- **10-bit HDR & 8-bit Overlay-Resistant Black Bar Removal (`Crop`)**
  - Samples 11 timeline positions with normalized pixel-format detection (`format=yuv420p,cropdetect=20:2:0`), selects the consensus picture box while filtering temporary overlays/banners inside black bars, and verifies edge rows via `signalstats`.
  - **Manual Video Selection & Interactive Preview Cropping:** Type/paste paths directly with the **Load** button, drag-and-drop video files, browse with the file picker, switch between **Auto-Detect** and **Manual Video Selection**, drag crop borders/boxes directly on the preview frame, or adjust live Top/Bottom sliders.
- **Auto Output Resolution Matching (`Auto` Default)**
  - **Crop**, **Compress**, and **Trim** all provide an **Output Resolution** setting defaulting to **`Auto`**, automatically matching your uploaded or cropped video resolution without unwanted downscaling (with optional `8K`, `4K`, `1440p`, `1080p`, and `720p` scaling tiers).
- **Source-Aware Bitrate Control (No 23 GB Size Bloat) + True Lossless Mode**
  - **Visually Lossless Auto (Default):** Computes smart source-aware VBR targets via `AV1 NVENC` / `HEVC NVENC` multipass + spatial AQ while preserving 10-bit pixel formats (`p010le`) and copying audio/subtitles (`-c:a copy -c:s copy`), preventing file-size inflation (for example, keeping a cropped 515 MiB 4K 10-bit video around ~400 MiB rather than expanding to 23 GB).
  - **True Mathematical Lossless (`PSNR: ∞`):** Optional bit-exact `constqp -qp 0` / `lossless=1` / `FFV1` archival encoding verified with aligned-frame `psnr` / `ssim` checks.
- **Post-Crop Compression Workflow & Lossless Trimming**
  - Prompts after cropping to continue directly to **Compress** or adjust bitrate/preset settings.
  - **Trim** defaults to instant **Fast Lossless Stream Copy** alongside **Frame-Exact Visually Lossless** and **Frame-Exact Mathematical Lossless** modes, plus inline single-pass trimming during cropping.

## Build from Source

Requires Windows with .NET Framework 4.x (`csc.exe` under `C:\Windows\Microsoft.NET\Framework64\v4.0.30319`) and FFmpeg binaries (auto-discovered from `vendor\ffmpeg`, Filee's engine folder, or `PATH`, or passed via `-FfmpegBinDir`):

```powershell
.\build.ps1
```

Outputs:
- `dist\PriexoVideoCropperSetup.exe` — Standalone Windows Setup installer (attaches to GitHub Releases)
- `dist\PriexoVideoCropper.exe` — Compiled WPF desktop executable
- `build\PriexoVideoCropper.Tests.exe` — Automated unit and FFmpeg integration test suite
