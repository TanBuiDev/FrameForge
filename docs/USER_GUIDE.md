# Hướng Dẫn Sử Dụng — FrameForge

## 1. Chuẩn bị nhanh

1. Mở ứng dụng **FrameForge**.
2. Kiểm tra góc dưới bên trái Sidebar:
   - Chấm **xanh lá** (`FFmpeg 9.1...`): Ứng dụng đã sẵn sàng.
   - Chấm **đỏ** (`Chưa tìm thấy FFmpeg`): Vào mục **Cài đặt** → bấm **Tải FFmpeg** (hoặc chạy `winget install Gyan.FFmpeg`), sau đó chọn thư mục chứa `ffmpeg.exe` & `ffprobe.exe` hoặc bấm **Kiểm tra phần cứng**.

## 2. Nén video gửi cho Google Antigravity (Dưới 20 MB)

1. Tại màn hình **Nén video**, kéo thả video quay màn hình vào khung màu xanh (hoặc bấm **Chọn tệp video...**).
2. Ứng dụng sẽ hiển thị ảnh thu nhỏ (thumbnail), dung lượng gốc, thời lượng, độ phân giải, FPS và codec.
3. Preset mặc định là **`Antigravity — Under 20 MB`** với mức chọn **`< 20 MB (Antigravity)`**:
   - Mặc định 15 FPS và bỏ âm thanh để giữ chữ, code và giao diện sắc nét nhất.
   - Nếu video có lời thuyết minh cần giữ lại, chỉ cần tích vào **Giữ âm thanh**.
4. Bấm **Bắt đầu nén** và theo dõi tiến độ thời gian thực (Pass 1/2 → Pass 2/2 → Kiểm tra đầu ra).
5. Khi hoàn tất, thẻ kết quả màu xanh hiển thị dung lượng trước/sau, tỷ lệ giảm (%), thời gian xử lý cùng 2 nút **Mở video** và **Mở thư mục**.
6. Video gốc **không bao giờ bị thay đổi**; video mới mặc định nằm ngay cạnh video gốc với hậu tố `_antigravity.mp4`.

## 3. Chuyển đổi định dạng & Smart Remux

1. Chọn mục **Chuyển đổi định dạng** ở Sidebar và kéo thả video vào.
2. Chọn Container đích (`MP4`, `MKV`, `WebM`, `MOV`).
3. Nếu codec nguồn tương thích, ứng dụng sẽ thông báo hỗ trợ **Remux siêu nhanh (Stream Copy)** và tự chọn `Copy` để đổi container trong vài giây mà không giảm chất lượng.

## 4. Xử lý hàng loạt với Hàng đợi

- Kéo thả nhiều video cùng lúc vào màn hình **Nén video** (video đầu tiên mở để xem trước, các video còn lại tự động vào **Hàng đợi**), hoặc mở mục **Hàng đợi** → **Thêm video...**.
- Có thể áp dụng cùng một Preset cho toàn bộ tác vụ đang chờ, thay đổi thứ tự ưu tiên (`↑` / `↓`), hủy hoặc thử lại từng tác vụ.
- Mặc định chạy tuần tự (1 video/lần) để tránh quá tải máy; có thể chỉnh lên 2–4 luồng trong **Cài đặt**.

## 5. Tùy chỉnh Giao diện, Ngôn ngữ & Thư mục xuất

Mở mục **Cài đặt** để:
- Đổi **Chủ đề (System / Light / Dark)** và **Ngôn ngữ (Tiếng Việt / English)** ngay lập tức.
- Xem bảng xác minh thực tế các bộ mã hóa phần cứng (`NVENC`, `QSV`, `AMF`, `CPU`).
- Đổi thư mục xuất mặc định hoặc giữ nguyên mặc định **cùng thư mục với video gốc**.

## 6. Cắt, Chia & Ghép Video (Tab `Cắt & Chia`)

1. Chọn mục **Cắt & Chia** ở Sidebar và kéo thả video vào vùng nhận tệp (hoặc thả nhiều video để thêm vào danh sách ghép).
2. **Xem trước & Đánh dấu:** Dùng thanh tua, nút **Đặt In (I)** / **Đặt Out (O)**, **Chia tại playhead (S)**, **+ Marker (M)**, **Đảo vùng chọn** (để xóa các đoạn đã chọn), **Undo/Redo (`Ctrl+Z`/`Ctrl+Y`)**, hoặc xuất/nhập **EDL JSON/CSV**.
3. **Chia tự động:** Chọn phương thức (`ByFileSize`, `ByDuration`, `ByCount`, `ByChapters`, `ByKeyframes`, hoặc chạy dò `BySceneChanges` / `BySilence` / `ByBlackFrames`) và chế độ xử lý (`Smart` mặc định cho giới hạn MB, `Lossless`, `CompressAndSplit`, `ExactReencode`).
4. **Chọn Track & Xuất:** Mở rộng **Chọn Track Video / Âm thanh / Phụ đề** nếu muốn giữ/bỏ track cụ thể, sau đó bấm **Xuất các đoạn** hoặc **Thêm vào hàng đợi**. Kết quả kèm **Manifest JSON** chi tiết.
5. **Ghép nhiều video:** Mở rộng **Ghép nhiều video (Concat / Merge)**, sắp xếp thứ tự, bấm **Kiểm tra tương thích** để kiểm tra trước khi ghép bằng Stream Copy hoặc bật tự động chuẩn hóa nếu khác codec/độ phân giải.

Mở mục **Cài đặt** để:
- Đổi **Chủ đề (System / Light / Dark)** và **Ngôn ngữ (Tiếng Việt / English)** ngay lập tức.
- Xem bảng xác minh thực tế các bộ mã hóa phần cứng (`NVENC`, `QSV`, `AMF`, `CPU`).
- Đổi thư mục xuất mặc định hoặc giữ nguyên mặc định **cùng thư mục với video gốc**.
