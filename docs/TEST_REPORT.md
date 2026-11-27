# Báo Cáo Kiểm Thử & Đo Hiệu Năng — FrameForge

> **Ngày kiểm thử:** `2026-11-27`  
> **Môi trường:** Windows 11 64-bit • Intel Core i7-11800H (8C/16T) • 16 GB RAM • Intel UHD Graphics + NVIDIA GeForce RTX 3050 Ti Laptop GPU  
> **SDK & Engine:** `.NET 10.0.404` (Runtime `10.0.15`) • **FFmpeg `9.1-full_build-www.gyan.dev`** • **FFprobe `9.1`**

---

## 1. Tổng quan kết quả kiểm thử tự động

| Bộ kiểm thử | Số lượng | Kết quả | Thời gian |
|---|---:|---|---:|
| `FrameForge.UnitTests` (xUnit `2.9.3`) | **10** | **10/10 PASS** | `0.80 s` |
| `FrameForge.IntegrationTests` (FFmpeg `9.1` thực tế) | **7** | **7/7 PASS** | `28.99 s` |
| Kiểm tra lỗ hổng NuGet (`dotnet list package --vulnerable --include-transitive`) | **7 projects** | **0 lỗ hổng** | — |
| Kiểm tra tiến trình FFmpeg/FFprobe mồ côi sau test | Toàn hệ thống | **0 tiến trình** | — |

---

## 2. Kết quả xác minh Encoder phần cứng thực tế (`EncoderDetectionService`)

Tất cả các bộ mã hóa đều được kiểm chứng bằng bài **probe encode 1-frame thực tế (`lavfi` → `NUL`)**:

| Encoder | Phần cứng | Trạng thái trên máy kiểm thử | Chẩn đoán |
|---|---|---|---|
| `libx264` | CPU | **Sẵn sàng** | Khởi tạo thành công |
| `libx265` | CPU | **Sẵn sàng** | Khởi tạo thành công |
| `libsvtav1` | CPU | **Sẵn sàng** | Khởi tạo thành công |
| `h264_nvenc` | NVIDIA (RTX 3050 Ti) | **Sẵn sàng** | Khởi tạo thành công |
| `hevc_nvenc` | NVIDIA (RTX 3050 Ti) | **Sẵn sàng** | Khởi tạo thành công |
| `h264_qsv` | Intel (UHD Graphics) | **Sẵn sàng** | Khởi tạo thành công |
| `hevc_qsv` | Intel (UHD Graphics) | **Sẵn sàng** | Khởi tạo thành công |
| `h264_amf` / `hevc_amf` | AMD | Không khả dụng | `DLL amfrt64.dll failed to open` (chính xác vì máy không có GPU AMD) |

---

## 3. Số liệu đo hiệu năng thực tế (Video kiểm thử tổng hợp `lavfi`)

> **Lưu ý phân biệt:** Các số liệu dưới đây được đo thực tế trên **video kiểm thử tổng hợp (`lavfi testsrc2 + sine`)** trong bộ `FrameForge.IntegrationTests`. Nghiệm thu chất lượng chữ/UI trực quan trên **video quay màn hình thực tế** sẽ do người dùng xác nhận trực tiếp trên ứng dụng Desktop đã mở sẵn.

| Kịch bản kiểm thử | Đầu vào | Đầu ra thực tế | Tỷ lệ giảm | Thời gian | Xác minh |
|---|---|---|---|---:|---|
| **Antigravity — Under 20 MB** (Đường dẫn tiếng Việt `Bản ghi màn hình lỗi giao diện tiếng Việt.mp4`) | `53.12 MB` (`53,123,273 bytes`) • 1080p • 30 FPS • 12s • có Audio | **`18.30 MB`** (`< 20,000,000 bytes`) • 1080p • 15 FPS • không Audio (`libx264` 2-pass) | **-65.5%** | `7.40 s` | Đúng thời lượng, đúng tỷ lệ khung hình, gốc nguyên vẹn, tạo thumbnail OK, tiến độ không báo 100% trước khi hậu kiểm |
| **Hardware Acceleration (`h264_nvenc`)** | `7.33 MB` • 720p • 30 FPS • 5s | **`3.35 MB`** (`h264_nvenc`) | **-54.3%** | `0.58 s` | Mã hóa GPU thành công, hậu kiểm FFprobe hợp lệ |
| **Video dọc (Portrait) + Smart Remux MKV → MP4** | `720×1280` MKV (H.264 + AAC) | `720×1280` MP4 (`copy`) | Giữ nguyên | `2.00 s` | Bảo toàn hướng dọc & chất lượng gốc 100% |
| **Tệp hỏng / không hợp lệ** | Tệp text giả `.mp4` | `JobStatus.Failed` | — | `2 s` | Báo lỗi rõ ràng, không crash ứng dụng |
| **Hủy giữa quá trình nén (`CancellationToken`)** | 1080p `maximum-compression` hủy sau `1.2s` | `JobStatus.Cancelled` | — | `7 s` | Dọn sạch tệp tạm `.frameforge_tmp_*`, **0 tiến trình FFmpeg mồ côi** |
| **Hàng đợi đa tệp trùng tên** | 2 tệp `recording.mp4` khác thư mục cùng xuất vào 1 thư mục | `recording_fast.mp4` & `recording_fast (2).mp4` | — | `2 s` | Cả 2 hoàn tất, không ghi đè lẫn nhau |

---

## 4. Hạng mục nghiệm thu trực tiếp của người dùng (Video quay màn hình thực tế)

Khi mở ứng dụng Desktop **FrameForge**, bạn có thể kiểm tra trực tiếp bằng một video quay màn hình thực tế (> 20 MB):
1. Kéo thả video vào màn hình **Nén video** (mặc định preset **`Antigravity — Under 20 MB`**).
2. Bấm **Bắt đầu nén** và xác nhận:
   - Dung lượng tệp đầu ra `< 20.000.000 bytes`.
   - Mở phát video mượt, chữ nhỏ & thành phần UI/code rõ nét, không bị cắt mất đoạn cuối.
   - Đổi Theme (`Dark` / `Light`) và Ngôn ngữ (`Tiếng Việt` / `English`) trong **Cài đặt** hoạt động tức thì.
