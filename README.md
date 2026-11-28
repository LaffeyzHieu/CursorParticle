# Cursor Particle

App nhỏ chạy dưới khay hệ thống (Windows). Khi rê chuột, con trỏ sẽ để lại một vệt particle bằng emoji: 🔥 lửa, ✨ lấp lánh, ⭐ ngôi sao, ☄️ sao chổi, hoặc trộn tất cả.

![Các kiểu particle](docs/trails.png)

- 🔥 bay lên, lắc lư rồi nhỏ dần và tắt
- ✨ bắn ra tứ phía và nhấp nháy
- ⭐ nảy lên một chút, xoay rồi rơi theo trọng lực
- ☄️ văng ngược hướng rê chuột, đầu luôn chỉ theo hướng bay

## Dùng

- **Chuột phải** vào icon dưới khay để chọn kiểu particle, bật/tắt nhanh chế độ tự ẩn, chạy cùng Windows, tạm tắt hoặc thoát
- **Chuột trái** vào icon để tạm tắt hoặc bật lại
- **Double-click** vào icon (hoặc chọn **Cài đặt…**) để mở cửa sổ cài đặt

![Cài đặt](docs/settings.png)

- **Hiệu ứng:** số lượng, thời gian sống, tốc độ rơi, kích thước. Chỉnh đến đâu đổi ngay đến đó.
- **Tự ẩn:** khi có app đang toàn màn hình, khi con trỏ bị ẩn (game xoay camera, xem video), hoặc khi đang dùng các app trong danh sách.

Cài đặt lưu ở `%AppData%\CursorParticles\settings.json` (đổi chỗ bằng biến môi trường `CURSORPARTICLES_DATA`).

## Build

Cần [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=none -o publish
```

Ra một file `publish\CursorParticles.exe` (máy chạy cần .NET 8 Desktop Runtime). Để chạy cùng Windows thì bật **Chạy cùng Windows** trong menu tray, đừng copy file exe vào thư mục Startup.

## Cách hoạt động

Windows không cho vẽ thêm gì vào con trỏ chuột, nên app tạo một cửa sổ **trong suốt, click xuyên qua, luôn nằm trên cùng** (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOPMOST | WS_EX_NOACTIVATE`). Cửa sổ này mỗi frame (~60fps) được thu nhỏ vừa đúng vùng đang có particle, nên rất nhẹ.

- `Particles.cs`: vật lý particle (sinh ra dọc đường chuột đi, trọng lực, mờ dần)
- `Renderer.cs`: vẽ bằng **Direct2D** ([Vortice](https://github.com/amerkoleci/Vortice.Windows)), vì GDI+ của WinForms chỉ vẽ emoji đen trắng. Mỗi emoji được vẽ một lần thành sprite, rồi đẩy lên màn hình bằng `UpdateLayeredWindow`
- `Settings.cs`: lưu cài đặt và logic tự ẩn (`GetCursorInfo` để biết con trỏ có bị ẩn, so kích thước cửa sổ đang focus với màn hình để biết toàn màn hình)
- `Overlay.cs`, `SettingsForm.cs`: cửa sổ overlay, icon khay, cửa sổ cài đặt

Không hiện được trên game chạy fullscreen exclusive, màn hình UAC và màn hình khóa.

## Tham số

- `--selftest`: chạy kiểm tra logic, emoji có màu, click xuyên qua, tự ẩn, tốc độ vẽ
- `--snapshot <file.png>`: vẽ thử vệt particle của cả 5 kiểu ra ảnh
- `--snapshot-settings <file.png>`: vẽ cửa sổ cài đặt ra ảnh
- `--autostart on|off`: bật/tắt chạy cùng Windows
