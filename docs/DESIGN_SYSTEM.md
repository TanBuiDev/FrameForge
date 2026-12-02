# Hệ Thống Thiết Kế UI/UX — FrameForge

> **Hướng thiết kế kế tiếp (đã chọn): Phaseframe Studio 2.1.** Xem [đặc tả triển khai](FrameForge_Phaseframe_UI_Implementation.md) và tài nguyên XAML/SVG tại `src/FrameForge.Desktop/DesignSystem/Phaseframe/`. Các mục bên dưới mô tả hệ thống hiện hành trước khi tích hợp; mọi UI mới tuân thủ Phaseframe Studio. Mục 8 của đặc tả là quy chuẩn tài nguyên 2.1: nền vector, halo/veil theo theme, control states, timeline và motion tùy chọn.

## 1. Triết lý thiết kế

FrameForge áp dụng phong cách **Windows 11 Fluent Design** tối giản, ưu tiên khả năng đọc và sự rõ ràng cho công việc kỹ thuật hằng ngày:
- Nền trung tính phân tầng rõ ràng (`CanvasBgBrush` → `SidebarBgBrush` → `SurfaceBgBrush` → `SurfaceSecondaryBgBrush`).
- Bộ nhận diện **Phaseframe v1.0**:
  - **Light Mode:** Nền ấm `#F4F1EA`, chữ `#191923`, Accent `#3E5420` với chữ trên accent `#FFFFFF`, phụ `#5942AA`.
  - **Dark Mode:** Nền `#111118`, bề mặt `#191923`, chữ `#F4F1EA`, Accent `#D0F85D` với chữ trên accent `#111118`, phụ `#A99AF7`.
  - Màu ngữ nghĩa (`Success`, `Warning`, `Danger`) giữ nguyên chuẩn dễ đọc, không dùng citron thay cho màu trạng thái.
  - Biểu tượng vector `FrameForgeBrandMark` (`DesignSystem/Brand/BrandMark.{Light|Dark}.xaml`) và icon ứng dụng `Resources/Brand/FrameForge.ico` (16–256 px).
  - Tagline đa ngôn ngữ: VI `"Định hình từng khung hình."` • EN `"Shape every frame."`.
- Không lạm dụng gradient, bóng đổ nặng hay hiệu ứng kính mờ làm giảm độ tương phản.

## 2. Cấu trúc Design Tokens (`src/FrameForge.Desktop/DesignSystem/`)

- `Tokens/Colors.Light.xaml` — Bảng màu Light Mode.
- `Tokens/Colors.Dark.xaml` — Bảng màu Dark Mode.
- `Tokens/TypographyAndSpacing.xaml` — Font (`Segoe UI Variable`, `Cascadia Mono` cho số liệu kỹ thuật), cỡ chữ, bo góc (`6/10/12px`), chiều cao chuẩn điều khiển (`36px`).
- `Styles/Controls.xaml` — Bộ style tái sử dụng: `PrimaryButtonStyle`, `SecondaryButtonStyle`, `DangerButtonStyle`, `SidebarNavRadioStyle`, `TargetChipRadioStyle`, `CardBorderStyle`, `ModernTextBoxStyle`, `ModernComboBoxStyle`, `ModernProgressBarStyle`.

## 3. Chuyển đổi Theme & Đa ngôn ngữ động

`ThemeAndLocalizationManager.cs` thay thế nóng `ResourceDictionary` trong `Application.Current.Resources.MergedDictionaries`:
- **Theme:** Hỗ trợ `System` (đọc khóa Registry `AppsUseLightTheme` của Windows), `Light`, `Dark`.
- **Ngôn ngữ:** `Localization/Strings.vi.xaml` (Tiếng Việt — mặc định) và `Localization/Strings.en.xaml` (Tiếng Anh).

### Cách thêm ngôn ngữ mới
1. Tạo tệp `src/FrameForge.Desktop/Localization/Strings.<lang>.xaml` sao chép khóa từ `Strings.en.xaml`.
2. Thêm giá trị mới vào enum `LanguagePreference` trong `FrameForge.Domain/Enums/DomainEnums.cs`.
3. Cập nhật ánh xạ URI trong `ThemeAndLocalizationManager.ApplyLanguage`.

## 4. Hỗ trợ DPI & Khả năng truy cập

- `app.manifest` khai báo `PerMonitorV2` DPI Awareness và `longPathAware=true`.
- Mọi màn hình chính đều đặt trong `ScrollViewer` kết hợp Grid co giãn, đảm bảo không cắt mất nội dung ở tỷ lệ phóng đại Windows `100%`, `125%`, `150%`, `175%` và `200%`.
