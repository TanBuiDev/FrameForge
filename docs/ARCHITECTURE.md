# Kiến Trúc Phần Mềm — FrameForge

## 1. Phân tầng dự án (Clean Architecture)

FrameForge được tổ chức thành 5 project chính và 2 project kiểm thử với chiều phụ thuộc một chiều rõ ràng:

```mermaid
flowchart TD
    Desktop["FrameForge.Desktop (WPF .NET 10 / MVVM)"]
    App["FrameForge.Application (Planner, Queue, Services)"]
    Multi["FrameForge.Multimedia (FFmpeg, FFprobe, Probe, Validator)"]
    Infra["FrameForge.Infrastructure (ProcessRunner, JobObject, Storage)"]
    Domain["FrameForge.Domain (Entities, Enums — Zero Dependencies)"]

    Desktop --> App
    Desktop --> Multi
    Desktop --> Infra
    Desktop --> Domain
    Multi --> App
    Multi --> Domain
    Infra --> App
    Infra --> Domain
    App --> Domain
```

- **`FrameForge.Domain`**: Toàn bộ thực thể (`MediaInfo`, `CompressionPreset`, `EncodingPlan`, `EncodingProgress`, `ValidationResult`, `HistoryEntry`, `AppSettings`, `EncoderCapability`) và enum thuần C#. Không phụ thuộc WPF hay OS.
- **`FrameForge.Application`**: Chứa interfaces (`Abstractions/IServices.cs`), thuật toán tính ngân sách bitrate (`TargetSizeCalculator`), lập kế hoạch nén (`CompressionPlanner`), kiểm tra tương thích container/codec (`CompatibilityChecker`), bộ điều phối thực thi (`JobExecutionService`), quản lý hàng đợi (`QueueManager`) và lưu trữ cấu hình (`PresetService`, `SettingsService`, `HistoryService`).
- **`FrameForge.Multimedia`**: Toàn bộ logic giao tiếp FFmpeg/FFprobe: `FFprobeService`, `ThumbnailService`, `EncoderDetectionService`, `FFmpegCommandBuilder`, `FFmpegService`, `ProgressParser`, `OutputValidator`.
- **`FrameForge.Infrastructure`**: Tích hợp Windows OS: `Win32JobObject`, `ProcessRunner`, `AppPaths`, `JsonFileStore`, `TempFileManager`, `DiskSpaceChecker`, `FFmpegLocator`, `ShellService`, `LoggingService`.
- **`FrameForge.Desktop`**: Tầng giao diện WPF .NET 10 sử dụng `CommunityToolkit.Mvvm` và `Microsoft.Extensions.DependencyInjection` làm Composition Root tại `App.xaml.cs`. Không chứa logic FFmpeg trong View hay code-behind.

## 2. Quản lý vòng đời tiến trình (Zero Orphan Guarantee)

1. Mọi tiến trình con (`ffmpeg.exe`, `ffprobe.exe`) do `ProcessRunner` khởi chạy đều được gắn vào một **Win32 Job Object** (`Win32JobObject.cs`) với cờ `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`.
2. Nếu người dùng hủy tác vụ: `ProcessRunner` gửi `q\n` qua `StandardInput` và chờ tối đa 2 giây để FFmpeg đóng luồng êm dịu; nếu quá hạn sẽ gọi `Kill(entireProcessTree: true)`.
3. Nếu ứng dụng gặp sự cố hoặc bị buộc đóng từ Task Manager: nhân Windows tự động chấm dứt toàn bộ tiến trình con thuộc Job Object.
4. `stdout` và `stderr` được đọc đồng thời trên hai tác vụ bất đồng bộ độc lập bằng UTF-8 để loại bỏ hoàn toàn nguy cơ deadlock bộ đệm.

## 3. Lưu trữ cục bộ & Chế độ Portable

- **Chế độ chuẩn (Installed):** Dữ liệu lưu tại `%LocalAppData%\FrameForge\` (`settings.json`, `presets.json`, `history.json`, `logs/`).
- **Chế độ Portable:** Khi có tệp đánh dấu `portable.mode` nằm cạnh `FrameForge.exe`, `AppPaths` tự động chuyển toàn bộ dữ liệu sang thư mục `data/` cạnh ứng dụng.
- Mọi thao tác ghi JSON (`JsonFileStore`) đều ghi ra tệp tạm rồi đổi tên atomic (`File.Move(..., overwrite: true)`) để tránh hỏng tệp khi mất điện đột ngột.

## 4. Quản trị Dependency & Tái lập Build

- `global.json` khóa SDK tại `.NET 10 LTS` (`10.0.404`, `rollForward: latestPatch`, `allowPrerelease: false`).
- `Directory.Packages.props` quản lý tập trung toàn bộ phiên bản NuGet (không wildcard).
- `Directory.Build.props` bật `RestorePackagesWithLockFile=true` (`packages.lock.json`) và `NuGetAudit=true` (`NuGetAuditMode=all`).
