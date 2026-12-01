# FrameForge

**FrameForge** là ứng dụng Windows Desktop mã nguồn mở chuyên dụng cho nén và chuyển đổi video bằng **FFmpeg / FFprobe**, được thiết kế theo chuẩn phần mềm thương mại: nhanh, ổn định, kiểm soát chính xác dung lượng đầu ra và ưu tiên độ rõ nét của chữ/giao diện trên video quay màn hình.

---

## Tính năng nổi bật

- **Preset mặc định `Antigravity — Under 20 MB`:** Kiểm soát dung lượng đầu ra nghiêm ngặt `< 20.000.000 bytes` (đích ~19 MB) bằng **Two-Pass Encoding**, tối ưu độ sắc nét văn bản/UI/mã nguồn (BT.709, `yuv420p`, 15 FPS, không upscale), hậu kiểm tự động bằng `FFprobe` và tự điều chỉnh bitrate thử lại tối đa 3 lần nếu vượt giới hạn.
- **Nén theo dung lượng mục tiêu:** Chọn nhanh `< 10 MB`, `< 20 MB`, `< 25 MB`, `< 50 MB`, `< 100 MB` hoặc dung lượng tùy chỉnh; cảnh báo sớm khi mục tiêu bất khả thi kèm gợi ý điều chỉnh.
- **7 Preset tích hợp & Preset cá nhân:** Tạo, chỉnh sửa, sao chép, xóa preset tùy chỉnh.
- **Tăng tốc phần cứng có xác minh thực tế:** Tự động chạy probe encode 1-frame thực tế trên máy cho **NVIDIA NVENC**, **Intel Quick Sync (QSV)**, **AMD AMF** và **CPU (`libx264`, `libx265`, `libsvtav1`)**; tự động fallback sang CPU nếu GPU gặp lỗi.
- **Chuyển đổi định dạng & Smart Remux:** Hỗ trợ MP4, MKV, WebM, MOV (H.264, H.265, AV1), tự nhận diện khả năng **Stream Copy (Remux)** không encode lại và kiểm tra tương thích container/codec.
- **Hàng đợi xử lý & Lịch sử cục bộ:** Xử lý nhiều video tuần tự hoặc song song cấu hình được; lưu lịch sử metadata cục bộ (không lưu file video).
- **Cắt, Chia & Ghép Video (Smart Cut & Split):**
  - Cắt thủ công (In/Out, timecode `HH:mm:ss.fff`, giữ hoặc đảo vùng chọn để loại bỏ đoạn không mong muốn).
  - Chia tự động theo **dung lượng (MB thập phân, mặc định `< 20.000.000 bytes`)**, **thời lượng**, **số phần (N)**, **Chapter**, **Keyframe**, hoặc dò **chuyển cảnh / đoạn im lặng / màn hình đen**.
  - Chế độ **Lossless (Stream Copy)**, **Smart** (ưu tiên copy, tự chia tại keyframe hoặc nén riêng đoạn có GOP quá lớn để đạt giới hạn MB), **Compress & Split**, **Exact Re-encode** và **Hybrid Smart Cut (Experimental)**.
  - Ghép nhiều video (**Concat Stream Copy** hoặc tự chuẩn hóa nếu khác codec/độ phân giải) kèm kiểm tra tương thích trước khi chạy, chọn track video/âm thanh/phụ đề, xuất **Manifest JSON** và **EDL JSON/CSV**.
- **An toàn tuyệt đối cho dữ liệu & hệ thống:**
  - Không bao giờ ghi đè hay chỉnh sửa video gốc.
  - Quản lý tiến trình con bằng **Win32 Job Object** (`KILL_ON_JOB_CLOSE`) — không bao giờ để lại tiến trình FFmpeg mồ côi.
  - Xử lý 100% cục bộ, không telemetry, không yêu cầu Internet hay quyền Administrator.
- **Giao diện Windows 11 Fluent hiện đại:** Hỗ trợ **System / Dark / Light Theme**, song ngữ **Tiếng Việt & Tiếng Anh**, DPI Scaling `100%–200%`.

---

## Yêu cầu hệ thống & Môi trường phát triển

- **Người dùng cuối (Bản phát hành Self-Contained):** Windows 10/11 64-bit (không cần cài `.NET SDK`) + **FFmpeg & FFprobe** (có sẵn trong `PATH` hoặc chọn thư mục trong Cài đặt).
- **Nhà phát triển (Build từ mã nguồn):**
  - `.NET 10 SDK` LTS (khóa tại `global.json`, phát triển và kiểm thử trên `10.0.404`).
  - `FFmpeg` & `FFprobe` (phát triển và kiểm thử trên `Gyan.FFmpeg 9.1 Full x64`).

---

## Build, Kiểm thử & Đóng gói

```powershell
# Khôi phục gói theo lock file và build toàn bộ solution
dotnet build FrameForge.slnx

# Chạy toàn bộ Unit Tests và Integration Tests (yêu cầu FFmpeg/FFprobe trên PATH)
dotnet test FrameForge.slnx

# Kiểm tra lỗ hổng bảo mật NuGet
dotnet list FrameForge.slnx package --vulnerable --include-transitive

# Chạy ứng dụng Desktop
dotnet run --project src/FrameForge.Desktop/FrameForge.Desktop.csproj

# Đóng gói bản Release Self-Contained (người dùng cuối không cần cài .NET SDK)
dotnet publish src/FrameForge.Desktop/FrameForge.Desktop.csproj -c Release -r win-x64 --self-contained true -o publish/FrameForge-win-x64
```

---

## Tài liệu chi tiết

- [Kiến trúc phần mềm (ARCHITECTURE.md)](docs/ARCHITECTURE.md)
- [Hệ thống thiết kế UI/UX (DESIGN_SYSTEM.md)](docs/DESIGN_SYSTEM.md)
- [Động cơ FFmpeg & Thuật toán nén (FFMPEG_ENGINE.md)](docs/FFMPEG_ENGINE.md)
- [Hướng dẫn sử dụng (USER_GUIDE.md)](docs/USER_GUIDE.md)
- [Kiến trúc & Thuật toán Cắt/Chia/Ghép (SMART_CUT_SPLIT.md)](docs/SMART_CUT_SPLIT.md)
- [Báo cáo kiểm thử & Đo hiệu năng (TEST_REPORT.md)](docs/TEST_REPORT.md)
- [Báo cáo kiểm thử Smart Cut & Split (SMART_CUT_SPLIT_TEST_REPORT.md)](docs/SMART_CUT_SPLIT_TEST_REPORT.md)

---

## Giấy phép & Tuân thủ FFmpeg

FrameForge không nhúng sẵn file nhị phân FFmpeg trong kho mã nguồn. Khi sử dụng hoặc phân phối kèm bản build `FFmpeg Full` (chứa `libx264`/`libx265`), vui lòng tuân thủ giấy phép **GPL-3.0** của FFmpeg (chi tiết xem trong [docs/FFMPEG_ENGINE.md](docs/FFMPEG_ENGINE.md)).
