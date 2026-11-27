# Động Cơ FFmpeg & Thuật Toán Nén — FrameForge

> **Phiên bản Multimedia Engine phát triển & kiểm thử:** **FFmpeg `9.1`** & **FFprobe `9.1`** (`Gyan.FFmpeg` Full x64 static build, phát hành `2026-11-20`).

## 1. Thuật toán kiểm soát dung lượng mục tiêu (`TargetSizeCalculator`)

Để đảm bảo tệp đầu ra tuân thủ nghiêm ngặt giới hạn (ví dụ `< 20.000.000 bytes` cho Antigravity):

1. **Biên an toàn:** Đích tính toán mặc định bằng `95%` giới hạn cứng (`19.000.000 bytes` cho giới hạn `20.000.000 bytes`).
2. **Dự trù overhead container:**
   $$\text{OverheadBytes} = \max(65\,536,\; \text{TargetBytes} \times 0.025)$$
3. **Ngân sách bitrate video:**
   $$R_{\text{video}} = \frac{(\text{TargetBytes} - \text{OverheadBytes}) \times 8}{D_{\text{seconds}}} - R_{\text{audio}}$$
4. **Cổng đánh giá tính khả thi (Feasibility Gate):** Dựa trên chỉ số Bits-Per-Pixel-Frame ($\text{BPPF} = \frac{R_{\text{video}}}{W \times H \times \text{FPS}}$), hệ thống phân loại `Optimal` / `Acceptable` / `Warning` / `Infeasible` và tự động gợi ý giảm độ phân giải, giảm FPS hoặc tắt âm thanh khi mục tiêu quá thấp.

## 2. Two-Pass Encoding, Hậu kiểm & Retry có giới hạn

- **Two-Pass Encoding:** Mặc định kích hoạt cho `libx264` và `libx265` trong chế độ `TargetFileSize`. Pass 1 xuất thống kê ra `NUL` (tiến độ `0–35%`), Pass 2 xuất ra tệp tạm `.frameforge_tmp_<guid>.mp4` (tiến độ `35–95%`).
- **Không dùng `-fs`:** Tuyệt đối không cắt ngang tệp để giữ toàn vẹn 100% thời lượng video.
- **OutputValidator (95–100%):** Chỉ sau khi FFmpeg kết thúc, hệ thống kiểm tra kích thước thực tế (`0 < size < hardLimitBytes`), chạy `FFprobe` xác nhận luồng video hợp lệ, tỷ lệ khung hình không biến dạng và sai lệch thời lượng nằm trong ngưỡng an toàn ($\le \max(1.5\text{s},\; 2.5\% \times D_{\text{in}})$).
- **Vòng lặp Retry:** Nếu tệp vượt giới hạn cứng, ứng dụng xóa tệp tạm, tính lại bitrate theo tỷ lệ thực tế ($k = \frac{\text{TargetBytes}}{\text{ActualBytes}} \times 0.95$) và nén lại (tối đa 3 lần, cấu hình được trong Settings).

## 3. Xác minh Tăng tốc phần cứng (`EncoderDetectionService`)

Thay vì chỉ đọc tên GPU hoặc danh sách `ffmpeg -encoders`, ứng dụng chạy bài kiểm tra encode tổng hợp 1-frame thực tế (`lavfi` 256×256 → `NUL`) cho từng bộ mã hóa (`libx264`, `libx265`, `libsvtav1`, `h264_nvenc`, `hevc_nvenc`, `h264_qsv`, `hevc_qsv`, `h264_amf`, `hevc_amf`). Nếu encoder GPU gặp lỗi khi chạy thực tế hoặc vượt dung lượng mục tiêu, `JobExecutionService` tự động fallback sang CPU Software Encoding và ghi thông báo rõ ràng.

## 4. Thêm Preset mới

- **Qua giao diện:** Điều chỉnh thông số tại màn hình **Nén video** → mở `Cài đặt nâng cao` → nhập tên preset → bấm **Lưu thành preset mới** (lưu tại `presets.json`).
- **Preset tích hợp trong mã nguồn:** Bổ sung bản ghi `CompressionPreset` vào `src/FrameForge.Application/Services/BuiltInPresets.cs`.

## 5. Nghĩa vụ giấy phép FFmpeg khi phân phối

Bản build `Gyan.FFmpeg` Full x64 sử dụng `libx264`/`libx265` nên chịu giấy phép **GPL-3.0**:
- Nếu phân phối FrameForge **không nhúng** tệp nhị phân FFmpeg (người dùng tự cài FFmpeg qua Winget/trang chủ): mã nguồn FrameForge có thể dùng giấy phép tự do (như MIT) mà không xung đột giấy phép.
- Nếu đóng gói bản Portable/Installer **có nhúng sẵn** `ffmpeg.exe`/`ffprobe.exe` Full build: gói phân phối phải tuân thủ **GPL-3.0**, kèm tệp `LICENSE`, thông báo bản quyền FFmpeg và liên kết tới mã nguồn build FFmpeg tương ứng.
