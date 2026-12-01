# Báo Cáo Kiểm Thử — FrameForge Smart Cut & Split

> **Ngày kiểm thử:** `2026-12-02`  
> **Nhánh & Baseline:** `main` (sau commit `33eac1d41813993c0066d7e9f1289b1a2d6771e5`)  
> **SDK & Multimedia Engine:** `.NET 10.0.404` (`net10.0` / `net10.0-windows`) • **FFmpeg `9.1-full_build-www.gyan.dev`** • **FFprobe `9.1`**

---

## 1. Kết quả Build, Test & Bảo mật (Cấu hình Release)

| Kiểm tra | Lệnh thực thi | Kết quả | Thời gian |
|---|---|---|---|
| Restore khóa cứng | `dotnet restore FrameForge.slnx --locked-mode` | Thành công | — |
| Build Release toàn Solution | `dotnet build FrameForge.slnx -c Release --no-restore` | **0 Warning(s), 0 Error(s)** | `3.27 s` |
| Unit Tests (`FrameForge.UnitTests`) | `dotnet test FrameForge.slnx -c Release --no-build` | **23/23 PASS** (10 cũ + 13 mới) | `2.54 s` |
| Integration Tests (`FrameForge.IntegrationTests`) | `dotnet test FrameForge.slnx -c Release --no-build` | **14/14 PASS** (7 cũ + 7 mới) | `35.07 s` |
| Kiểm tra lỗ hổng NuGet | `dotnet list FrameForge.slnx package --vulnerable --include-transitive` | **0 lỗ hổng** (7/7 projects) | — |
| Kiểm tra tiến trình FFmpeg/FFprobe mồ côi | `Get-Process -Name ffmpeg,ffprobe` | **0 tiến trình** | — |

---

## 2. Chi tiết kịch bản Integration Tests mới với FFmpeg 9.1

| Kịch bản | Mục tiêu xác minh | Kết quả & Thời gian đo |
|---|---|---|
| `SplitByCount_Lossless_CreatesThreeValidParts_PreservesSourceHash_AndWritesManifest` | Chia Lossless 3 phần trên tên tệp tiếng Việt, giữ nguyên SHA-256 video nguồn, tạo `manifest.json` | **PASS** (`3 s`) |
| `SmartSplitByFileSize_EnforcesStrictCap_AndLosslessFailsClearlyWhenGopExceedsCap` | Lossless `FailIfExceeds` báo lỗi rõ ràng khi GOP lớn vượt ngưỡng `1.5 MB`; Smart Split tự chia nhỏ/nén đoạn để mọi phần `< 1.500.000 bytes` | **PASS** (`8 s`) |
| `ManualTrimAndInvert_CompressAndSplit_WorkEndToEnd` | Cắt thủ công + đảo vùng chọn loại bỏ đoạn giữa `[3s..7s]`, xuất 2 đoạn `[0..3s]` & `[7..10s]` bằng `CompressAndSplit` | **PASS** (`5 s`) |
| `ConcatExecution_CompatibleStreamCopy_AndIncompatibleNormalize_WorkWithQuotesInPath` | Ghép Stream Copy với tên tệp có dấu nháy đơn & tiếng Việt; preflight từ chối khi khác độ phân giải nếu chưa bật normalize; ghép thành công khi bật normalize | **PASS** (`7 s`) |
| `DetectionService_DetectsBlackFramesAndSilence_FromGroundTruthFixture` | Dò chính xác khoảng màn hình đen `[2s..4s]` và đoạn im lặng `[2s..4s]` trên fixture `lavfi` có ground truth | **PASS** (`227 ms`) |
| `HybridSmartCutExperimental_CutsNonKeyframeStart_AndPassesStrictDecode` | Hybrid Smart Cut cắt tại mốc không phải keyframe (`1.5s..7.5s`), re-encode GOP đầu + copy phần còn lại + hậu kiểm giải mã `ffmpeg -v error -xerror` | **PASS** (`3 s`) |
| `QueueManager_TypedSplitJob_ExecutesAndCleansUpOnCancel` | Thực thi job `JobType.Split` qua hàng đợi chung `QueueManager` | **PASS** (`4 s`) |

---

## 3. Kiểm tra hồi quy (Regression)

Toàn bộ **10/10 Unit Tests** và **7/7 Integration Tests** của các chức năng nén mục tiêu (`Antigravity — Under 20 MB`, `h264_nvenc`, `Portrait MKV->MP4 Remux`, hủy giữa chừng, hàng đợi trùng tên) tiếp tục **PASS 100%** sau khi tích hợp Smart Cut & Split.

---

## 4. Hạng mục chưa nghiệm thu UI thủ công trong phiên tự động

- Giao diện WPF tab **Cắt & Chia** đã biên dịch sạch ở cấu hình Release và kết nối đầy đủ ViewModel/DI/Localization VI+EN. Việc thao tác chuột/phím trực tiếp trên cửa sổ Desktop (kéo thả, phát preview `MediaElement`, đổi DPI `100%/150%/200%`) chưa thực hiện tương tác GUI trong phiên headless này và sẵn sàng để người dùng nghiệm thu trực tiếp trên bản build `publish/FrameForge-win-x64/FrameForge.exe`.
