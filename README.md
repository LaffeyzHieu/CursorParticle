# Cursor Particle

App nhỏ chạy dưới khay hệ thống (Windows). Khi rê chuột, con trỏ sẽ để lại một vệt particle. Particle là **bất kỳ emoji hay chữ nào bạn gõ vào** (🔥, 💖 🌸, "xin chào"…), và bạn chọn riêng **kiểu chuyển động** cho chúng.

![Các kiểu particle](docs/trails.png)

5 kiểu chuyển động:

- **Bay lên** (như lửa): bay lên, lắc lư rồi nhỏ dần và tắt
- **Lấp lánh**: bắn ra tứ phía và nhấp nháy
- **Rơi và xoay** (như ngôi sao): nảy lên một chút, xoay rồi rơi theo trọng lực
- **Văng ra** (như sao chổi): văng ngược hướng rê chuột. ☄️ và 🚀 tự xoay đầu theo hướng bay, còn lại giữ gần thẳng đứng
- **Đốm sáng** (lập lòe như đom đóm): không dùng emoji mà vẽ các đốm ánh sáng có quầng mờ và lõi trắng nóng. Đốm trôi lững lờ, mỗi đốm tối rồi lóe sáng theo nhịp riêng, chồng lên nhau thì sáng cộng dồn. Chọn màu sáng trong menu hoặc cài đặt

Gõ nhiều emoji/chữ cách nhau bằng dấu cách thì mỗi particle sẽ lấy ngẫu nhiên một cái. Emoji giữ màu riêng, chữ dùng màu bạn chọn.

## Dùng

- **Chuột phải** vào icon dưới khay để chọn kiểu chuyển động, chọn nhanh particle, bật/tắt chế độ tự ẩn, chạy cùng Windows, tạm tắt hoặc thoát
- **Chuột trái** vào icon để tạm tắt hoặc bật lại
- **Double-click** vào icon (hoặc chọn **Cài đặt…**) để mở cửa sổ cài đặt

![Cài đặt](docs/settings.png)

- **Hiệu ứng:** kiểu chuyển động, ô nhập particle (kèm các nút emoji chọn nhanh và màu chữ), số lượng, thời gian sống, tốc độ rơi, kích thước. Chỉnh đến đâu đổi ngay đến đó.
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

- `Particles.cs`: 4 kiểu chuyển động (sinh ra dọc đường chuột đi, trọng lực, mờ dần) và tách nội dung bạn gõ thành từng particle
- `Renderer.cs`: vẽ bằng **Direct2D** ([Vortice](https://github.com/amerkoleci/Vortice.Windows)), vì GDI+ của WinForms chỉ vẽ emoji đen trắng. Mỗi emoji/chữ được vẽ một lần thành sprite, rồi đẩy lên màn hình bằng `UpdateLayeredWindow`
- `Settings.cs`: lưu cài đặt và logic tự ẩn (`GetCursorInfo` để biết con trỏ có bị ẩn, so kích thước cửa sổ đang focus với màn hình để biết toàn màn hình)
- `Overlay.cs`, `SettingsForm.cs`: cửa sổ overlay, icon khay, cửa sổ cài đặt

Không hiện được trên game chạy fullscreen exclusive, màn hình UAC và màn hình khóa.

## Tham số

- `--selftest`: chạy kiểm tra logic, emoji có màu, click xuyên qua, tự ẩn, tốc độ vẽ
- `--snapshot <file.png>`: vẽ thử vệt particle của các kiểu chuyển động ra ảnh
- `--snapshot-settings <file.png>`: vẽ cửa sổ cài đặt ra ảnh
- `--autostart on|off`: bật/tắt chạy cùng Windows
