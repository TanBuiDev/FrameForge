# FrameForge — Smart Cut & Split
## Đặc tả triển khai và chỉ thị bàn giao cho coding agent

Bản sửa đổi 2 — 02/12/2026. Chính sách triển khai: main-only, reuse-first, Windows local. Ngôn ngữ UI: Việt/Anh. Nền tảng: Windows 10/11 x64, WPF/MVVM, .NET 10, FFmpeg/FFprobe do người dùng cấu hình. Phạm vi: cắt, chia và ghép video; không phát triển các module AI upscale/phụ đề ở nhiệm vụ này.

## 0. Chỉ thị thực thi

Bạn là Senior Software Engineer thực thi nhiệm vụ trên checkout cục bộ của FrameForge. Đây là đặc tả đã nghiên cứu, không phải đề bài brainstorm. Không nghiên cứu lại từ đầu, không chỉ lập kế hoạch. Đọc đúng file/hàm đã chỉ định, tái sử dụng module, triển khai, build, test, sửa lỗi và báo cáo.

### Quy tắc Git bắt buộc (main-only)

- Chỉ làm việc trên nhánh `main`. Không tạo branch, PR, worktree riêng, fork hoặc nhánh thử nghiệm; không tự chuyển sang nhánh khác. Nếu đang ở nhánh khác, chỉ chuyển về main khi working tree an toàn; không stash/reset/xóa thay đổi của người dùng tự động.
- Kiểm tra `git status --short --branch`, `git branch --show-current`, `git remote -v`, `git fetch origin main`; cập nhật bằng `git pull --ff-only origin main` nếu sạch và không diverge. Nếu có xung đột hoặc diverge, bảo toàn mọi thay đổi và báo blocker; không force push, không rewrite history.
- Commit từng giai đoạn đã kiểm thử ngay trên main. Chỉ push bằng `git push origin main` (non-force), sau khi xác minh remote visibility và quyền phân phối các thay đổi. Nếu remote chưa private mà nội dung chỉ được cấp quyền sử dụng riêng, không công khai nội dung đó; vẫn tiếp tục triển khai/test cục bộ trên main, báo rõ lý do chưa push và để chủ dự án xác nhận cài đặt. Không tự đổi visibility.
- Không tạo/chạy GitHub Actions hoặc sửa workflow đang có. Build/test Windows cục bộ. Không thay đổi, di chuyển, xóa hoặc cập nhật sáu Git Subtree. Không commit media/model/runtime/build output phát sinh, không chạy script upstream chưa rà soát.
- Không ghi đè video gốc, không tạo tiến trình mồ côi, không bịa kết quả test. Không thay đổi giấy phép toàn dự án hoặc metadata pháp lý bắt buộc.

Baseline khảo sát: FrameForge main e422cfdcde172c7377f51945808ec9915fdcf977; LosslessCut a30b05393768002f52a14b02fa8da374471c25a0 (package 3.70.2). Đọc AGENTS.md, third_party/upstream-lock.json. Kiểm tra git status, git rev-parse HEAD, git rev-parse HEAD:third_party/lossless-cut (tree mong đợi 2272eb6f3c018638eb4595cac7091671d5cb063a). Không reset checkout hoặc xóa thay đổi người dùng. Nếu HEAD đã mới hơn, áp dụng đặc tả vào trạng thái hiện tại, không checkout lùi. Không cần fetch lại sáu upstream nếu chúng đã tồn tại.

## 1. Chiến lược triển khai reuse-first — bắt buộc

Ưu tiên sử dụng trực tiếp mã nguồn đã được chủ dự án xác nhận có quyền sử dụng cho mục đích cụ thể, bao gồm các thuật toán và bộ kiểm thử có sẵn. Không coi third_party chỉ là tài liệu tham khảo. Giữ nguyên các snapshot và đọc file/hàm trong bản đồ bên dưới. Không tự yêu cầu cung cấp hợp đồng hoặc tài liệu mật; không ghi thông tin trao đổi riêng, điều khoản, giá tiền hay danh tính đối tác vào code, docs, log hoặc commit. Không tự suy diễn quyền đối với contributor, dependency hoặc model của bên khác. Khi quyền sao chép/phân phối chưa rõ cho một thành phần cụ thể, bảo toàn thông báo pháp lý bắt buộc, bỏ riêng phần có rủi ro và tiếp tục những phần được phép. Không coi repository private là miễn nghĩa vụ khi phát hành binary. Không tự thay đổi LICENSE gốc, xóa lịch sử Git, sửa license upstream, hoặc tuyên bố tác phẩm của người khác là do mình sáng tạo.

### Thứ tự tái sử dụng

1. Dùng lại nguyên bản FrameForge: ProcessRunner, Win32JobObject, FFprobeService, FFmpegService, TargetSizeCalculator, CompressionPlanner, encoder detection, progress, settings, temp files, history.
2. Với các module upstream đã được phép: ưu tiên trích xuất hàm thuần, bộ test và các đoạn dựng danh sách tham số FFmpeg nguyên bản; giữ hành vi, điều kiện biên và workaround đã kiểm chứng. Nếu có runtime tương thích thì dùng trực tiếp. Không viết lại chỉ để đổi phong cách, cấu trúc hoặc tên biến.
3. LosslessCut là TypeScript/React/Electron, FrameForge là C#/WPF. Không sao chép nguyên React hook vào project .NET. Port tối thiểu các thuật toán đã được phép sang C#, giữ luồng xử lý và test tương đương. Tách logic thuần khỏi IPC/UI; tái sử dụng IProcessRunner và FFmpeg của FrameForge thay cho Node/execa; không cài Electron/Node chỉ để chạy vài hàm, không xây lại cả upstream. Không giả định upstream có headless API hoàn chỉnh.
4. Chỉ viết code mới cho adapter, WPF/MVVM, strict-size hậu kiểm và fallback, queue nhiều output, staging/manifest, các validation còn thiếu. Không tự sáng tạo lại smart cut/keyframe/concat nếu module đã có và được phép.
5. Kiểm tra thực tế API/dependency, giới hạn codec và hiệu năng. Giữ nguyên tất cả sáu subtree trong repo, không build/bundle toàn bộ subtree. Không tự ý đổi sang stack khác.

### Quy tắc đóng gói

Tách rõ nội dung nội bộ phục vụ phát triển và tài liệu giao cho người dùng cuối. Bản publish chỉ chứa executable, runtime, tài nguyên cần thiết và các thông báo pháp lý bắt buộc. Không đóng gói subtree, tài liệu nghiên cứu, Git metadata, thông tin đối tác, email, hợp đồng hoặc source map có nội dung nội bộ. Giao diện/About/marketing không đưa branding, URL hoặc danh tính upstream không cần thiết nếu quyền được cấp cho phép; không xóa thông báo bản quyền, attribution, giấy phép hoặc nghĩa vụ cung cấp source mà pháp luật/giấy phép còn yêu cầu. Kiểm tra toàn bộ thành phần phân phối, kể cả FFmpeg, codec và native binaries. Không tạo tuyên bố quyền sở hữu sai sự thật. Bản đồ kỹ thuật dưới đây chỉ phục vụ triển khai nội bộ, không đóng gói với sản phẩm.

## 2. Bản đồ mã nguồn LosslessCut đã kiểm tra

Mọi đường dẫn bên dưới bắt đầu từ third_party/lossless-cut/. Link chuẩn: https://github.com/mifi/lossless-cut/tree/a30b05393768002f52a14b02fa8da374471c25a0 . Số dòng là tham chiếu tại SHA này, không phải contract phiên bản mới.

| File | Hàm / dòng | Giá trị triển khai |
|---|---|---|
| src/renderer/src/segments.ts | makeDurationSegments 283; formatSegNum 273; sortSegments 51; combineOverlappingSegments 116; hasAnySegmentOverlap 152; invertSegments 159 | Đoạn thời lượng cố định, thứ tự, đảo phần giữ/bỏ, hợp nhất và tên file |
| src/renderer/src/dialogs/index.tsx | createNumSegments 223; askForSegmentDuration 234; createFixedByteSixedSegments 363 (giữ nguyên chính tả upstream) | Chia N đoạn, xác thực thời lượng, ước tính dung lượng |
| src/renderer/src/hooks/useSegments.tsx | splitCurrentSegment 681; createNumSegments 707; createFixedDurationSegments 715; createFixedByteSizedSegments 724; getSegEstimatedSize 734; alignSegmentTimesToKeyframes 494; detectBlackScenes 307; detectSilentScenes 320; detectSceneChanges 333 | Hành vi chỉnh sửa segment, keyframe và phân tích |
| src/renderer/src/hooks/useFfmpegOperations.ts | concatFiles 132; losslessCutSingle 256; cutEncodeSmartPart 511; cutMultiple 577; concatCutSegments 750 | Luồng lệnh FFmpeg, tránh timestamp âm, xử lý smart cut, ghép đoạn |
| src/renderer/src/ffmpeg.ts | readFrames 67; readKeyframesAroundTime 93; findKeyframeAtExactTime 98; findNextKeyframe 99; findKeyframeNearTime 122; tryMapChaptersToEdl 186; renderThumbnails 404 | Probe packet PTS/keyframe, tìm mốc, chapter, thumbnail |
| src/renderer/src/smartcut.ts | needsSmartCut 13; getCodecParams 49 | Hybrid encode phần đầu đến keyframe kế, copy phần còn lại; tính năng thử nghiệm |
| src/renderer/src/util/streams.ts | getMapStreamsArgs 231; shouldCopyStreamByDefault 259; getEffectiveAvoidNegativeTs 330; getKeyframeCutSeekCompensation 346; getStreamIdsToCopy 421; getVideoTimebase 503 | Stream mapping, cover art, B-frame/MKV, time base và codec |
| src/main/ffmpeg.ts | runFfmpegConcat 166; mapTimesToSegments 284; detectSceneChanges 301; detectIntervals 345; blackDetect 398; silenceDetect 419 | Detection và concat |
| src/main/ffmpegUtil.ts | parseBlackDetectLine 25; parseSilenceDetectLine 31 | Parse stderr các filter |
| src/renderer/src/Timeline.tsx; TimelineSeg.tsx; SegmentList.tsx; components/ConcatDialog.tsx | UI reference | Tận dụng hành vi, giữ WPF; không kéo React vào WPF |
| src/renderer/src/segments.test.ts; src/renderer/src/util/streams.test.ts; src/main/ffmpegUtil.test.ts | Cases | Tái sử dụng test cases trực tiếp nếu được cấp quyền; port tối thiểu sang xUnit |

Lưu ý xác minh: LosslessCut chỉ ước tính kích thước bằng thời lượng video nhân tỷ lệ bytes mục tiêu / bytes gốc (dialogs/index.tsx:363); getSegEstimatedSize cũng dựa vào bitrate trung bình. Không có bảo đảm tuyệt đối từng file nhỏ hơn ngưỡng chỉ bằng công thức này. Smart cut upstream không phải thuật toán bảo đảm mọi codec, chỉ chọn video chính, copy phần sau keyframe; đừng gọi nó chính xác tuyệt đối cho mọi nguồn.

## 3. Phạm vi chức năng và định nghĩa hoàn thành

### P0 — chức năng bắt buộc cho video dài

- Tab mới Cắt & Chia / Cut & Split. Chọn một video, drag-drop, thông tin thời lượng/codec/độ phân giải/audio/dung lượng. Không ghi đè nguồn.
- Manual trim: Start/End, nhập HH:mm:ss.fff, dùng vị trí phát hiện tại đặt In/Out; thêm/sửa/xóa đoạn; danh sách có thứ tự; xem trước đoạn. Giữ hoặc bỏ vùng chọn (complement); xác nhận các khoảng rỗng/chồng lấn.
- Chia theo dung lượng (preset 10/20/25/50/100 MB và custom), thời lượng (giây/phút/HH:mm:ss), số phần N; mặc định 20 MB = 20,000,000 bytes, strict `<`, không lẫn MiB. Chọn tùy ý giữ nguyên chất lượng, hoặc Smart, hoặc nén kết hợp chia. Cắt chính xác bằng re-encode là mode riêng, không gọi là lossless.
- Lossless: stream copy, shared keyframe boundaries, hiển thị mốc dự kiến và mốc thực tế, dung lượng ước tính; ở chế độ chia theo MB vẫn hậu kiểm strict và nếu GOP tối thiểu quá lớn thì báo không khả thi hoặc xin cho phép đổi Smart, không nén âm thầm. Với chia N/time, cảnh báo sai lệch và số đoạn thực tế nếu keyframe không đủ. Không xuất trùng hoặc bỏ đoạn trong split toàn bộ.
- Smart (mặc định cho giới hạn MB): ưu tiên copy; nếu vượt cap, tự chia lại tại keyframe nếu chính sách cho phép; nếu không đủ, chỉ nén đoạn cần thiết từ video gốc khi người dùng chọn Smart và đã được thông báo. Có cap thử lại; báo lý do lỗi thay vì file vượt cap.
- Compress & Split: tái dùng preset, target-size planner, CPU/GPU encoder detection, fallback và retry của FrameForge theo từng khoảng; tùy chọn giữ audio, ưu tiên độ rõ chữ, H.264/H.265/AV1 phù hợp. Không mặc định xóa audio hoặc giảm FPS với tab mới; preset Antigravity vẫn là opt-in khi phù hợp.
- Progress tổng, phần đang xử lý, hủy, retry lỗi, log hữu ích, trạng thái validation, danh sách kết quả, mở file/thư mục, lưu manifest JSON (thứ tự, mốc thời gian dự kiến/thực tế, size bytes, codec, mode thực tế, cảnh báo). Hậu kiểm từng file trước khi publish.
- UI theme System/Light/Dark, VI/EN, DPI, thao tác bàn phím, trạng thái busy, validate trước khi chạy. Preview bằng khả năng phát Windows/WPF hiện có nếu codec hỗ trợ; fallback thumbnail FFmpeg và timecode seek, không giả định MediaElement phát được mọi MKV/HEVC. Nếu cần thư viện phát đa định dạng về sau thì xem LibVLCSharp, nhưng không thêm dependency lớn mặc định.

### P1 — bộ công cụ cắt ghép hoàn chỉnh

- Chia tại playhead, thêm marker, đảo vùng chọn, gộp vùng chồng, reorder, đặt tên từng đoạn, xuất từng đoạn hoặc ghép các vùng đã chọn. Không tự lấp khoảng cố ý bỏ.
- Ghép nhiều file theo thứ tự, chọn tất cả stream tương thích; FFprobe preflight kiểm tra codec, profile/extradata khi khả dụng, resolution, pixfmt, timebase, audio format/sample rate/channels, stream order; không copy nếu không đủ tương thích. Cho phép normalize/re-encode có xác nhận. Tên file Unicode/dấu nháy, bảo vệ concat manifest.
- Chia theo chapter, chuyển cảnh, đoạn im lặng, màn hình đen, phân đoạn tại keyframe. Cho chỉnh ngưỡng và xem danh sách trước khi áp dụng. Dùng FFmpeg filter `select`/scene, `silencedetect`, `blackdetect` và FFprobe `-show_chapters`; không cần model AI. Detection chỉ là gợi ý; không tự xóa đoạn mà chưa xem/confirm.
- Chọn các track audio/subtitle khả dụng; bảo toàn metadata/rotation/color/HDR nếu copy, thông báo stream không tương thích với container; không bỏ stream im lặng. Có thể tách audio/subtitle, xuất chapter/manifest và ghép trở lại. Chỉ hỗ trợ container/codec đã được kiểm thử; MKV fallback hoặc yêu cầu lựa chọn rõ ràng.
- Lịch sử và hàng đợi chung: dùng job có nhiều output. Các tác vụ nén/convert hiện tại không thay đổi hành vi.

### P2 — nâng cao sau khi P0/P1 pass

- Hybrid Smart Cut (re-encode leading GOP, copy phần còn lại, concat) là tùy chọn experimental riêng với Smart Split theo dung lượng. Giới hạn codec/nguồn đã chứng minh tương thích; nếu không chắc chắn, full encode (được người dùng cho phép) hoặc báo unsupported. Kiểm tra seam, audio sync, extradata, B-frames, VFR, keyframe, decoding. Không bật mặc định.
- Thumbnail strip/waveform, preview 2 đầu đoạn, nhập/xuất EDL JSON/CSV, shortcut, undo/redo, batch nhiều nguồn theo từng job độc lập. Không bắt buộc đưa các phần này vào bản P0; báo rõ mức hoàn thành.

## 4. Kiến trúc FrameForge — tái dùng phần có sẵn

Không fork Electron. Không tạo thêm project AI. Không dùng thêm FFmpeg wrapper nếu IProcessRunner/FFmpegService đã đủ. Tạo module riêng theo tầng và giữ dependency direction.

Đã kiểm tra các file hiện tại:
- Application/Abstractions/IServices.cs: IProcessRunner.RunAsync, RunStreamingAsync nhận list arguments, cancellation; IFFprobeService.ProbeAsync; IFFmpegService.ExecutePlanAsync; IOutputValidator.ValidateAsync; ITempFileManager; IDiskSpaceChecker.
- Application/Planning/CompressionPlanner.cs, TargetSizeCalculator.cs, CompatibilityChecker.cs: tận dụng preset, byte budget, container/encoder. Thêm optional source range vào plan hoặc overload có duration/stream policy; không làm biến đổi global mặc định.
- Multimedia/Commands/FFmpegCommandBuilder.cs: BuildPass1Arguments, BuildOutputArguments; hiện single input, map 0:v:0 và 0:a:0?; thêm explicit stream selection/cut range trên cả pass; không mặc định bỏ track trong split.
- Application/Queue/JobExecutionService.cs: existing ExecuteAsync xử lý một CompressionPreset, 1 output, retry bitrate/CPU, post-validation, move; trích core encoding cho segment hoặc overload an toàn, không gọi nguyên service với source duration sai, không ghi history cho mỗi lần retry. Existing compress/convert giữ API.
- Multimedia/Validation/OutputValidator.cs: hiện so duration output với toàn video nguồn, dung sai max(1.5s,2.5% source duration); cần validator đoạn riêng/overload expected range, không bypass bằng fake MediaInfo. Tách kiểm tra chung file size, probe, aspect ratio. Chính xác cut cần tolerance dựa timebase/frame/packet; không dùng 2.5% của video dài cho mọi segment.
- Multimedia/Parsing/FFprobeService.cs: ProbeAsync lấy video/audio đầu tiên, bỏ cover art. MediaInfo hiện thiếu danh sách stream, timebase, chapters, start_time, packet PTS. Bổ sung MediaDetails/StreamInfo hoặc riêng IEditingProbeService; tránh phá serializer cũ. Đọc packet bằng streaming compact/CSV theo stream thực tế để không giữ toàn packet JSON của video dài. Chỉ index keyframe và nhóm byte; có cancellation/timeout phù hợp.
- Infrastructure/Processes/ProcessRunner.cs, Win32JobObject.cs: dùng ProcessStartInfo.ArgumentList, stdout/stderr đồng thời, cancellation, job object; concat dùng file manifest an toàn hoặc extension stdin có test, không build shell string. Với probe nhiều packet cần callback streaming, không giữ buffer lớn; rà soát stderr buffering. Không thêm Process.Start riêng cho FFmpeg.
- Infrastructure/Storage/AppPathsAndStorage.cs: TempFileManager, DiskSpaceChecker, JsonFileStore; tạo job staging dir riêng cùng volume output, tránh collision giữa jobs; cleanup khi cancel/error.
- Domain/Entities/EncodingPlan.cs, MediaInfo.cs, EnvironmentAndSettings.cs; Domain/Enums/DomainEnums.cs: model bổ sung tương thích cũ. JobType hiện Compress/Convert. HistoryEntry hiện một OutputFilePath; thêm danh sách outputs optional và fallback file cũ.
- Application/Queue/QueueManager.cs: QueueJobItem yêu cầu CompressionPreset, result là JobExecutionResult; Enqueue/StartProcessingAsync dispatch hiện chỉ JobExecutionService; mở rộng job discriminator và payload typed; giữ overload cũ, không fake preset. QueueViewModel hiện truy cập j.Preset.Name và ApplyPresetToPending áp preset cho mọi pending; sửa để chỉ áp preset với job compress/convert tương thích; hiển thị nhiều output, retry/hủy không mất cấu hình. Dùng chung giới hạn parallel và cancellation; không mỗi tab tạo unlimited queue.
- Desktop/App.xaml.cs: ConfigureServices; Desktop/App.xaml: DataTemplate; Desktop/ViewModels/MainViewModel.cs: NavigateAsync, HasActiveWork, CancelAllActiveWork, OnEnvironmentRefreshed; Desktop/Views/MainWindow.xaml: nav; Desktop/Localization/Strings.vi.xaml, Strings.en.xaml. Thêm CutSplitVm, nav, template, DI, cập nhật shutdown guard, propagate FFmpeg env. Dùng CommunityToolkit.Mvvm và design tokens hiện tại.

Đề xuất file mới (tên có thể điều chỉnh theo convention, không bắt buộc mọi lớp nếu không cần):
```
src/FrameForge.Domain/Entities/EditingModels.cs
src/FrameForge.Application/Editing/SegmentPlanner.cs
src/FrameForge.Application/Editing/SplitExecutionService.cs
src/FrameForge.Application/Editing/ConcatExecutionService.cs
src/FrameForge.Application/Abstractions/IEditingServices.cs
src/FrameForge.Multimedia/Editing/EditingProbeService.cs
src/FrameForge.Multimedia/Editing/EditingCommandBuilder.cs
src/FrameForge.Multimedia/Editing/SegmentValidationService.cs
src/FrameForge.Multimedia/Editing/DetectionService.cs
src/FrameForge.Desktop/ViewModels/CutSplitViewModel.cs
src/FrameForge.Desktop/Views/CutSplitView.xaml (+ .cs)
tests/FrameForge.UnitTests/EditingTests.cs
tests/FrameForge.IntegrationTests/EditingFFmpegTests.cs
docs/SMART_CUT_SPLIT.md
docs/SMART_CUT_SPLIT_TEST_REPORT.md
```

Contracts đề xuất: SegmentRange(Id, StartTicks, EndTicks, Label, Selected); SplitRequest(SourcePath, Range, SplitMode, RequestedCount/Duration/MaxBytes, ProcessingMode, Preset?, OutputDirectory, StreamSelection, Container, BoundaryPolicy, OverflowPolicy); SegmentPlan(RequestedRange, PlannedRange, ExpectedBytes?, SelectedStreams); SegmentResult(OutputPath, PlannedStart/End, ActualStart/End nếu xác định, ActualDuration, Bytes, Codec, Mode, Warnings, Status); SplitJobResult(Outputs[], ManifestPath, FinalStatus, Error); concat request ordered paths, copy/normalize policy. Dùng TimeSpan/ticks hoặc timestamp rational; không tích lũy double sai số. Validate input finite/positive, min duration hợp lý và số segment tối đa cấu hình, default 1000; từ chối giá trị vô hạn/overflow hoặc cần số phần vượt giới hạn. Không ép 1 frame dựa FPS trung bình VFR.

## 5. Thuật toán và FFmpeg — chỉ dẫn thực thi

Nguồn công khai FFmpeg: https://ffmpeg.org/ffmpeg-formats.html#segment_002c-stream_005fsegment_002c-ssegment ; https://ffmpeg.org/ffmpeg-formats.html#concat ; https://ffmpeg.org/ffmpeg.html ; https://ffmpeg.org/ffmpeg-filters.html . Các lệnh dưới là mẫu tối giản, phải dùng argument list, codec/container/stream map thực tế và kiểm chứng trên binary local. Không coi command mẫu là đã test.

### 5.1. Lập plan

Full split [0, duration); count N dùng boundaries i*duration/N với rounding xác định, biên cuối chính xác duration. Fixed duration dùng integer ticks, min cuối. MB estimate: targetBytes=floor(hardLimitBytes*0.95); estimateDuration=duration*targetBytes/sourceBytes (chỉ dự báo). Có thể dùng packet sizes cho video/audio đã chọn và grouping theo random access/GOP để cải thiện, cộng overhead; không coi sum packet bytes là kích thước container thực. Ưu tiên tránh đọc/decode toàn video nhiều lần. Chia theo MB mục tiêu giảm số phần không cần thiết, không ép chất lượng giảm nếu copy được. Hiển thị dự kiến trước chạy; actual count có thể đổi trong Smart, cảnh báo nếu count fixed thì cần encode/ báo lỗi thay vì tự tăng count không có quyền.

Probe keyframe: FFprobe `-v error -select_streams <video_stream_index> -show_packets -show_entries packet=pts_time,dts_time,size,flags -of compact=p=0:nk=0 INPUT`. Parse invariant culture, flags K, missing/nonfinite PTS, timebase/start offset, sort/dedup theo time; kiểm tra closed/open GOP và decode đầu đoạn, keyframe flag không tuyệt đối bảo đảm độc lập. Có thể chọn probe window bằng -read_intervals, nhưng seek window không chính xác tuyệt đối; với chia toàn bộ ưu tiên một scan. Không coi PTS frame index = CFR cho VFR. Explicit stream indices tránh attached cover image. Cache keyframe index theo path/size/mtime hoặc fingerprint, invalidate nguồn thay đổi.

Lossless plan: dùng một danh sách shared boundaries monotonic cho mọi đoạn kề nhau. Align boundary gần mốc nếu hợp lệ, min duration, không align mỗi đầu/cuối độc lập gây gap/overlap; tránh duplicate boundary, cảnh báo khi keyframe quá thưa. VFR/open GOP, nonzero start, B-frame và edit list có thể gây sai lệch: kiểm tra seam/decodability; không giả vờ chính xác nếu không xác minh được. Tất cả đoạn full split bao phủ range gốc một lần ở mức plan; output có timestamp actual/tolerance được báo, test decode và seam.

### 5.2. Lossless export

Ví dụ lệnh một lượt chia tại shared mốc đã chọn (MP4 tương thích, video 0 và audio tùy chọn):
```
ffmpeg -hide_banner -nostats -progress pipe:1 -i INPUT -map 0:v:0 -map 0:a? -c copy -f segment -segment_times 60,120,180 -reset_timestamps 1 -segment_list parts.csv -segment_list_type csv -segment_format mp4 -segment_format_options movflags=+faststart STAGING/part_%04d.mp4
```
Không bật `break_non_keyframes=1`; FFmpeg segment muxer cắt tại keyframe phù hợp, có thể lệch mốc yêu cầu. Set reference_stream chính xác khi có nhiều video. Không hardcode `-map 0` với container không tương thích; giữ stream người dùng chọn hoặc báo rõ. Segment muxer option hỗ trợ tùy binary, kiểm tra `-h muxer=segment`. Đối với range chọn hoặc cần retry riêng, dùng `-ss START -i INPUT -t LENGTH -map ... -c copy ... STAGING` tại mốc keyframe đã xác minh; tránh dùng `-to` nhầm duration/absolute. Nếu source có B-frame/MKV, nonzero start, rotation, attached pics, validate timestamp, không tự áp mọi workaround của upstream. Dùng `-n` hoặc tạo tên staging độc nhất thay `-y` với user paths.

### 5.3. Strict size/Smart

Sau khi copy mỗi part: đo FileInfo.Length; require 0 < bytes < hardLimitBytes; probe video, selected stream policy, duration/timebase/aspect ratio, đầu/cuối decodable. Không `-fs`: có thể truncate và mất nội dung. Nếu part quá cap: ưu tiên split lại tại keyframe nội bộ theo cumulative estimated bytes, tạo hai khoảng không chồng, re-export từ source; chỉ giữ file hợp lệ trong staging. Nếu không có điểm chia hoặc count/time policy cấm thay đổi, Lossless fail rõ; Smart có quyền nén thì encode part từ nguồn bằng existing compression planner với expected range và target size. Nếu vẫn không đạt: bounded retry (existing setting clamp 1..5, default 3) hoặc bounded subdivision (max parts và min duration; không loop vô hạn); hard fail nếu bất khả thi. Không dùng output đã nén làm input cho lần retry. Không publish file vượt cap dù tất cả file khác hợp lệ. Giữ manifest và trạng thái minh bạch, có thể giữ các file đã verified nếu người dùng chọn chế độ partial, mặc định rollback staging toàn job trước publish. Khi publish nhiều file không có atomic transaction liên file; preflight names và move no-overwrite, ghi manifest cuối; nếu lỗi giữa move, báo partial và chỉ rollback file do job tạo nếu an toàn. Không xóa output của job khác.

### 5.4. Exact/Compress & Split

Sử dụng range `-ss` (accurate seek khi re-encode) và `-t` trên cả pass 1 và pass 2 với cùng input/source mapping và filters. Ví dụ `-ss START -i INPUT -t LEN ... -c:v libx264 ...` và optional audio. Tận dụng TargetSizeCalculator với duration đoạn, audio budget tổng track, overhead, max size retry, GPU fallback theo engine cũ. Không đổi default preset của các tab cũ; chọn preset rõ ràng cho split. Exact mode full encode với CFR/VFR policy rõ, tránh ép frame count sai; seek/trim filter nếu cần. Hybrid P2 chỉ dùng nếu codec params, timebase, extradata, stream compatibility đã được kiểm chứng; nếu concat seam không đạt, fallback full encode từ source hoặc báo lỗi, không gọi output lỗi thành công.

### 5.5. Ghép và detection

Concat demuxer: manifest do ứng dụng tạo, UTF-8 (không BOM nếu cần), escape single quote đúng FFmpeg concat syntax, reject newline/NUL path, allow local files only, no remote protocols, `-f concat -safe 0 -protocol_whitelist file,pipe -i LIST -map ... -c copy ...`; whitelist phải phù hợp binary; không shell echo hoặc nối lệnh. Nếu stream không tương thích, báo chi tiết và offer normalize từ nguồn với target profile và audio. Kiểm tra tổng duration/seam và stream count. Scene/silence/black detection bằng FFmpeg filters, log parsing invariant culture, progress/cancel, clamp/merge interval; FFprobe chapters có start/end, validate, no auto-delete. Với video no audio, disable silence detection và giải thích.

## 6. UI workflow

Left nav thêm "Cắt & Chia". Bố cục: source dropzone/info; video preview hoặc thumbnail + thanh seek; In/Out và timecode; tab/selector phương thức Manual, Size, Duration, Count, Chapter/Scene/Silence (P1); processing radio Lossless, Smart, Compress, Exact; preview list mỗi part gồm #, start/end/duration, estimate, mode, warning, select/remove; output settings (container, tracks, folder, suffix, preset, hard cap); Export/Add queue/Cancel. Nút reset segment plan khi đổi nguồn. Hiển thị tổng count, total output estimated, remaining free space, strict cap. Default size 20 MB, Smart, source-quality preference, audio giữ nếu tương thích. Mọi label/localization keys bổ sung VI+EN, không trộn ngôn ngữ. Existing theme and converters. Preview không được lock input gây fail FFmpeg; release on close. Kết quả hiển thị bytes/MB và badge verified chỉ sau validation. Tên mặc định `original_part_0001.mp4`, không gian tên unique, tránh collision giữa job nguồn trùng tên. Chọn thư mục không mặc định ghi đè.

## 7. Kiểm thử và acceptance criteria

Chạy baseline trước khi sửa, ghi kết quả thật. Sau từng phase chạy tests phù hợp. Windows local:
```
dotnet restore FrameForge.slnx --locked-mode
dotnet build FrameForge.slnx -c Release --no-restore
dotnet test FrameForge.slnx -c Release --no-build --logger "console;verbosity=normal"
dotnet list FrameForge.slnx package --vulnerable --include-transitive
```
Nếu thay dependencies hợp lệ, restore cập nhật lock có chủ đích rồi kiểm tra locked-mode. Kiểm tra ffmpeg/ffprobe versions và feature support. Không chạy Actions. Không assert số baseline test cố định nếu repo đã thay đổi; tài liệu cũ ghi 17/17, phải đo lại.

Unit: zero/negative/NaN/overflow; MB vs MiB; strict cap equality fail; count 1/N; duration chia hết/không hết; last segment; very long video; overlapping/adjacent/complement; keyframes trùng/sparse; VFR/nonzero start; path escaping; selected stream; retry bounded; no silent downgrade; queue dispatch/old history compatibility; collision/publish rollback; cancellation.

Integration: tạo nguồn bằng lavfi testsrc2 + sine; test MP4 H264/AAC, MKV, video dọc rotation, VFR, B-frames/long GOP, audio/no audio/multi-audio, subtitle/chapter, file hỏng, filename tiếng Việt/space/quote, timestamp offset, final remainder, output names trùng, cancel giữa scan/encode, disk space/permission failure, two parallel jobs. Tạo VBR gồm cảnh tĩnh và cảnh chuyển động nhanh để test part vượt cap rồi chia lại; fixture GOP quá lớn test Lossless fail hoặc Smart re-encode; ngưỡng sát exact bytes; test fixed N và strict cap xung đột; concat compatible/incompatible; detection fixture im lặng/màn hình đen/chuyển cảnh có ground truth. Có thể dùng giới hạn nhỏ để test, nhưng thêm case thật 20,000,000 bytes nếu khả thi. Xác minh mọi part strict cap, probe và decode đầu/cuối (`ffmpeg -v error -xerror -i PART -f null NUL` khi fixture nhỏ), seam A/V, duration tổng trong tolerance đã định nghĩa, source hash trước/sau giống nhau, no orphan process, temp cleanup, no overwrite. Với fixture CFR có marker/frame ID kiểm tra không thiếu/trùng nội dung và exact cut; lossless không dùng byte hash toàn file vì container metadata đổi; so decoded frame/packet identity ở khoảng phù hợp. Không gọi result verified nếu chỉ kiểm tra File.Exists. Cảnh báo nếu machine không đủ GPU, CPU fallback test.

Manual smoke UI: drag/drop, preview, keyboard seek, switch VI/EN và theme, 100/150/200% scaling, cap warning, start/cancel, queue, history, open folder, close khi active; nếu GUI không chạy được, ghi chưa nghiệm thu UI. Benchmark trên video dài thực tế nếu chủ dự án cung cấp, không tự truy cập video riêng tư. Không claim tốc độ chưa đo.

## 8. Thứ tự thực hiện và giao nộp

1. Verify main và subtree, đọc AGENTS, baseline build/test, check local FFmpeg. Không thay đổi third_party. Xác định trực tiếp các module có thể trích xuất/port và test có thể tái dùng từ bản đồ mục 2; không khảo sát lại toàn repo.
2. P0 domain/planner + keyframe probe + validation tests. Tái sử dụng existing services.
3. P0 export modes + staging/manifest + cancellation + integration tests.
4. P0 WPF tab + localization + DI + lifecycle; kiểm tra cũ. Thêm queue typed dispatch và history multi-output không phá compress/convert.
5. P1 manual segment tools, concat, chapters/detection, stream selection, tests; nếu một mode không khả thi, thông báo unsupported thay vì placeholder thành công.
6. P2 hybrid optional chỉ khi P0/P1 pass, không đánh đổi độ ổn định. Ưu tiên hoàn thành P0/P1 đầy đủ. Ghi rõ P2 nào chưa làm.
7. Cập nhật README, docs/SMART_CUT_SPLIT.md, docs/SMART_CUT_SPLIT_TEST_REPORT.md. Giữ thông báo pháp lý bắt buộc, cập nhật nếu thêm dependency. Trong báo cáo nội bộ, ghi số module dùng nguyên bản, port/adapt, engine call, glue mới và lý do cần code mới; ghi nguồn/hàm/SHA trong hồ sơ kỹ thuật nội bộ khi cần, không đưa thông tin giao dịch hoặc attribution không bắt buộc vào sản phẩm đóng gói. Không bịa tỷ lệ reuse.
8. Báo cáo commit(s), file thay đổi, chức năng chạy thật, số test pass/fail/skip, commands, FFmpeg version, benchmark thực tế, known limitations, source integrity và git status. Commit các giai đoạn đã kiểm thử trực tiếp trên main; push origin main non-force theo quy tắc Git mục 0. Không tạo nhánh/PR/worktree, không thêm/chạy GitHub Actions.

Acceptance gate: P0 chạy thực tế, mỗi output được ghi nhận thành công nhỏ hơn hard cap nếu mode cap; không mất nội dung ngoài dung sai đã chứng minh; video gốc nguyên vẹn; hủy và xử lý lỗi không để orphan; không regression tính năng hiện có; tái sử dụng trực tiếp tối đa trong phạm vi được cấp quyền; không đánh dấu phase hoàn thành dựa trên mock UI. Nếu một thành phần không đủ quyền hoặc không tương thích, dùng adapter/engine hiện có và ghi rõ lý do, tiếp tục phần khả thi. Kiểm tra bản publish không chứa subtree hoặc tài liệu nội bộ; giữ mọi thông báo pháp lý bắt buộc. Chỉ main, không tạo branch mới, không force push.