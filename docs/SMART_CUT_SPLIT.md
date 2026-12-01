# FrameForge — Smart Cut, Split & Concat

## 1. Tổng quan kiến trúc

Module **Cắt & Chia** mở rộng FrameForge theo đúng kiến trúc phân tầng hiện có (`Domain`, `Application`, `Multimedia`, `Infrastructure`, `Desktop`) mà không làm thay đổi hành vi của các tab **Nén video** và **Chuyển đổi định dạng**:

- **`FrameForge.Domain/Entities/EditingModels.cs`**: Định nghĩa `SegmentRange` (dùng `long Ticks` nguyên để loại bỏ sai số dấu phẩy động), `DetailedMediaInfo`, `StreamDetail`, `MediaChapter`, `KeyframeIndex`, `SplitRequest`, `SplitManifest`, `ConcatRequest`, `DetectionInterval`.
- **`FrameForge.Application/Editing/SegmentPlanner.cs`**: Thuật toán lập kế hoạch đoạn cắt (chia theo số phần N, thời lượng cố định, dung lượng MB thập phân `20 MB = 20.000.000 bytes`, căn chỉnh keyframe đồng nhất không tạo khoảng trống hay chồng lấn, đảo vùng chọn, gộp đoạn chồng lấn, định dạng số phần).
- **`FrameForge.Multimedia/Editing/EditingProbeService.cs`**: Đọc chi tiết stream/chapter bằng `FFprobe` và lập chỉ mục keyframe + ước tính byte theo GOP bằng streaming compact (`-of compact=p=0:nk=0`), có cache theo đường dẫn, kích thước và thời gian sửa đổi tệp.
- **`FrameForge.Multimedia/Editing/EditingCommandBuilder.cs`**: Xây dựng `ArgumentList` an toàn cho `Lossless Cut`, `Segment Muxer`, `Concat Demuxer` (pipe `stdin` UTF-8 không BOM, escape dấu nháy đơn chuẩn FFmpeg, chặn ký tự điều khiển), và `Hybrid Smart Cut` (kèm xử lý bù seek Matroska B-frame và `avoid_negative_ts` khi có cover art).
- **`FrameForge.Multimedia/Editing/DetectionService.cs`**: Dò chuyển cảnh (`select='gt(scene,...)'`), màn hình đen (`blackdetect`), và đoạn im lặng (`silencedetect`).
- **`FrameForge.Multimedia/Editing/SegmentValidationService.cs`**: Hậu kiểm từng đoạn đầu ra (kích thước nghiêm ngặt `< hardLimitBytes`, đọc lại bằng `FFprobe`, kiểm tra thời lượng, tỷ lệ khung hình, và tùy chọn giải mã `ffmpeg -v error -xerror`).
- **`FrameForge.Application/Editing/SplitExecutionService.cs` & `ConcatExecutionService.cs`**: Điều phối staging cô lập cùng ổ đĩa, hậu kiểm trước khi xuất, ghi `manifest.json`, và tích hợp với `QueueManager` + `HistoryService`.

## 2. Chế độ xử lý trong Cắt & Chia

| Chế độ | Nguyên lý hoạt động | Khi nào nên dùng |
|---|---|---|
| **Lossless** | Stream copy (`-c copy`) tại các mốc keyframe chia sẻ | Muốn cắt/chia siêu nhanh, giữ 100% chất lượng gốc |
| **Smart** *(Mặc định cho giới hạn MB)* | Ưu tiên copy; nếu đoạn vượt giới hạn MB, tự động chia nhỏ thêm tại keyframe nội bộ hoặc chỉ nén lại đúng đoạn có GOP quá lớn từ video gốc | Chia video dài thành các phần `< 20 MB` nhanh nhất có thể |
| **Compress & Split** | Nén lại từng đoạn từ nguồn gốc qua `CompressionPlanner` & `TargetSizeCalculator` | Muốn kiểm soát chất lượng/dung lượng từng đoạn theo preset |
| **Exact Re-encode** | Cắt chính xác từng khung hình bằng re-encode | Cần cắt chính xác tuyệt đối không phụ thuộc keyframe |
| **Hybrid Smart Cut** *(Experimental)* | Mã hóa lại GOP đầu tiên tới keyframe kế tiếp, copy phần còn lại và ghép lại | Thử nghiệm cắt nhanh chính xác đầu đoạn trên H.264/H.265 |
