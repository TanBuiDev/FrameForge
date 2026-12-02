# FrameForge

**FrameForge** is an open-source Windows desktop video studio powered by **FFmpeg** and **FFprobe** (.NET 10 / WPF). It is built for fast, reliable, offline video compression, lossless cutting and splitting, format conversion, and batch processing — with strict output size validation and zero modification to source files.

---

## Key Features

### Target-Size Video Compression
- **Strict File-Size Control:** Compress videos to stay strictly under `< 10 MB`, `< 20 MB`, `< 25 MB`, `< 50 MB`, `< 100 MB`, or any custom decimal MB limit using **Two-Pass Encoding** and automatic bitrate budgeting.
- **Screen-Recording & Text Clarity:** Built-in `Compact Share — Under 20 MB` and `Screen Recording — Text Clarity` presets preserve crisp UI, text, and code readability (`BT.709`, `yuv420p`, no upscaling).
- **Post-Encode Validation & Auto-Retry:** Verifies output size, stream integrity, and duration via `FFprobe` before marking a job complete, with bounded bitrate-adjusted retries if an output exceeds the hard limit.
- **Feasibility Gate:** Detects impractical targets upfront and suggests resolution, frame rate, or audio adjustments before encoding starts.
- **Built-In & Custom Presets:** Ships with 7 curated presets plus full create, edit, duplicate, and delete support for user presets.

### Smart Cut, Split & Concat
- **Manual Cutting:** Frame-accurate In/Out selection (`HH:mm:ss.fff`), timeline markers, segment management, and keep/invert-selection workflows for removing unwanted sections.
- **Flexible Splitting:** Automatically split by **target file size (MB)**, **duration**, **equal part count (N)**, **chapters**, **keyframes**, or automated **scene change / silence / black-frame detection**.
- **Multiple Processing Modes:** Supports **Lossless (Stream Copy)**, **Smart Split**, **Compress & Split**, **Exact Re-encode**, and **Hybrid Smart Cut (Experimental)**.
- **Multi-File Concat & Track Selection:** Merge multiple videos via stream copy or automatic normalization when codecs/resolutions differ; select specific video, audio, and subtitle tracks; export **JSON manifests** and **EDL (JSON/CSV)**.

### Format Conversion & Smart Remux
- Convert between **MP4**, **MKV**, **WebM**, and **MOV** (`H.264`, `H.265`, `AV1`).
- Automatically detects container/codec compatibility and offers near-instant **Stream Copy (Remux)** with zero quality loss.

### Hardware Acceleration, Queue & Safety
- **Verified Hardware Encoders:** Runs a real 1-frame startup probe for **NVIDIA NVENC**, **Intel Quick Sync (QSV)**, **AMD AMF**, and **CPU (`libx264`, `libx265`, `libsvtav1`)**, with automatic CPU fallback on encoder failure.
- **Batch Queue & Local History:** Process multiple videos sequentially or with configurable parallelism; view local job history without storing media copies.
- **Source-File & Process Safety:** Never overwrites original files; manages child `ffmpeg` processes with **Win32 Job Objects** (`KILL_ON_JOB_CLOSE`) to prevent orphaned background processes; runs **100% locally offline** with no telemetry or administrator privileges required.

### Phaseframe Studio 2.1 Desktop UI
- Native WPF vector design system with live **System / Light / Dark** theme switching, **English / Vietnamese** localization, **100%–200% DPI scaling**, **High Contrast** support, and **Reduced Motion** awareness.

---

## Requirements

- **End Users (Self-Contained Release):** Windows 10/11 (x64) + `ffmpeg` and `ffprobe` available in `PATH` (or configured in **Settings**).
- **Developers (Building from Source):**
  - [.NET 10 SDK](https://dotnet.microsoft.com/) (pinned via `global.json`)
  - [FFmpeg & FFprobe](https://ffmpeg.org/) on `PATH` (required for integration tests; e.g. `winget install Gyan.FFmpeg`)

---

## Quick Start

```powershell
# Restore and build the solution
dotnet build FrameForge.slnx -c Release

# Run unit and end-to-end FFmpeg integration tests
dotnet test FrameForge.slnx -c Release --no-build

# Launch the desktop application
dotnet run --project src/FrameForge.Desktop/FrameForge.Desktop.csproj

# Publish a self-contained single-file Windows x64 executable
dotnet publish src/FrameForge.Desktop/FrameForge.Desktop.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -o publish/FrameForge-win-x64
```

---

## Architecture

FrameForge follows a clean, layered .NET 10 solution structure:

```text
src/
├── FrameForge.Domain          # Core entities, enums, and domain models
├── FrameForge.Application     # Presets, bitrate calculation, planning, queue, and use cases
├── FrameForge.Multimedia      # FFmpeg/FFprobe engine, encoder probing, smart cut/split, validation
├── FrameForge.Infrastructure  # Local JSON persistence, temp file management, Win32 shell/process helpers
└── FrameForge.Desktop         # WPF MVVM desktop app and Phaseframe Studio 2.1 design system
tests/
├── FrameForge.UnitTests       # Fast domain, bitrate, command-builder, and cut-planning unit tests
└── FrameForge.IntegrationTests # Real FFmpeg/FFprobe end-to-end compression, remux, and split tests
```

---

## Documentation

- [Architecture Overview](docs/ARCHITECTURE.md)
- [Design System](docs/DESIGN_SYSTEM.md)
- [FFmpeg Engine & Compression Pipeline](docs/FFMPEG_ENGINE.md)
- [Smart Cut & Split Guide](docs/SMART_CUT_SPLIT.md)
- [User Guide](docs/USER_GUIDE.md)

---

## Third-Party Notices & FFmpeg Compliance

FrameForge does not bundle FFmpeg binaries in this repository. If you distribute FrameForge alongside a GPL build of FFmpeg (such as builds including `libx264` or `libx265`), ensure compliance with the corresponding FFmpeg license terms. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for upstream component notices.
