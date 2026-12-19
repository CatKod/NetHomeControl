# NetHomeControl

Hệ thống quản lý, tự động phát hiện, giám sát và điều khiển thiết bị điện gia dụng qua mạng LAN cho bài tập lớn môn **Lập trình mạng**.

## Kiến trúc tổng thể

```text
[ User Client(s) ]  <--- TCP (port 50003, NDJSON) --->  [ Central Server ]
                                                          |           ^
                                          UDP Broadcast   |           | TCP (port 50001, NDJSON)
                                           (port 50000)   v           | Heartbeat / State / Control
                                       +-------------------------------------+
                                       |         Device Nodes (LAN)          |
                                       | - AC    : ESP32-P4 + 2.8" MIPI-DSI  |
                                       | - Fan   : ESP32-S3 + MX1508 + DC130 |
                                       | - Light : ESP32-CAM + WS2812B (12)  |
                                       | - (Optional) PC Simulator Nodes     |
                                       +-------------------------------------+
```

## Chức năng chính
- **Quản lý nhà, phòng, thiết bị:** Tạo/xem/sửa thông tin căn nhà, phòng và danh sách thiết bị theo từng phòng.
- **Tự động quét thiết bị có xác thực:** Server gửi gói tin UDP broadcast kèm mật khẩu; chỉ các thiết bị khớp mật khẩu mới phản hồi thông tin. Server lọc các thiết bị chưa có trong hệ thống để người dùng thêm vào phòng.
- **Điều khiển thiết bị từ xa (không dùng điện 220V):**
  - **Bóng đèn (LED WS2812B):** Bật/tắt, chỉnh độ sáng (0–100%), đổi màu RGB.
  - **Quạt điện (Motor DC 130 + MX1508):** Bật/tắt, chỉnh tốc độ gió (0–3).
  - **Điều hòa (Guition ESP32-P4 + ST7701S 2.8"):** Bật/tắt, chế độ `COOL` / `HEAT` / `DRY`, chỉnh nhiệt độ 18–30°C.
- **Thống kê & giám sát:** Xem chi tiết trạng thái, công suất tiêu thụ ước tính (W) và tổng số giờ hoạt động theo **ngày, tháng, năm**.

## Kỹ thuật lập trình mạng áp dụng
- **UDP Broadcast & xác thực mật khẩu** cho cơ chế khám phá thiết bị (Discovery).
- **TCP Stream Framing (NDJSON)** xử lý dính gói / tách gói (partial read & buffer framing).
- **I/O Multiplexing** (`select` / `poll` / `epoll`) kết hợp **multi-threading / worker** trên Server để phục vụ đồng thời nhiều Client và nhiều Device Node.
- **Heartbeat & phát hiện mất kết nối (timeout / online-offline status)**.

## Cấu trúc thư mục
```text
NetHomeControl/
├── docs/                           # Tài liệu thiết kế giao thức, phần cứng & đấu nối
│   ├── PROTOCOL.md
│   ├── HARDWARE.md
│   └── WIRING.md
├── src/                            # Mã nguồn .NET (C#)
│   ├── NetHomeControl.Shared/      # Model chung, NDJSON framing, công thức công suất
│   ├── NetHomeControl.Server/      # Server trung tâm (UDP Discovery + TCP Socket.Select)
│   ├── NetHomeControl.Client/      # Ứng dụng người dùng
│   └── NetHomeControl.DeviceSim/   # Trình mô phỏng thiết bị (LIGHT / FAN / AC) trên PC
├── firmware/                       # Firmware cho 3 node phần cứng thật (5V DC)
│   ├── common/                     # Cấu hình Wi-Fi, cổng, mật khẩu & parser chung
│   ├── node-ac-esp32p4/            # Điều hòa: Guition ESP32-P4 + màn 2.8" ST7701S
│   ├── node-fan-esp32s3/           # Quạt: ESP32-S3 + MX1508 + Motor DC 130
│   └── node-light-esp32cam/        # Đèn: ESP32-CAM + vòng LED WS2812B (12 bóng)
├── tests/                          # Kiểm thử giao thức & tích hợp
└── scripts/                        # Script khởi chạy nhanh môi trường demo
```

## Hướng dẫn chạy & kiểm thử nhanh (.NET 8)

### 1. Chạy toàn bộ bộ kiểm thử tự động (21 test tích hợp end-to-end)
```powershell
dotnet build NetHomeControl.sln
dotnet run --project tests\NetHomeControl.Tests
```

### 2. Khởi chạy bản Demo 1-click (Server + 4 thiết bị mô phỏng + Client GUI)
```powershell
.\scripts\start-demo.ps1
```
*(Nếu chỉ chạy với **3 mạch ESP32 thật** mà không cần thiết bị mô phỏng trên PC, chạy `.\scripts\start-demo.ps1 -NoSim`.)*

### 3. Nạp firmware cho 3 board phần cứng thật
1. Mở `firmware/common/nethome_config.h`, cập nhật `WIFI_SSID`, `WIFI_PASS` (Hotspot/Router chung LAN với Laptop) và `SERVER_DEFAULT_IP` (IP hiển thị khi khởi động Server).
2. Nạp từng sketch tương ứng:
   - `firmware/node-light-esp32cam/node_light_esp32cam.ino` (cần thư viện `ArduinoJson`, `Adafruit NeoPixel`)
   - `firmware/node-fan-esp32s3/node_fan_esp32s3.ino` (cần `ArduinoJson`)
   - `firmware/node-ac-esp32p4/node_ac_esp32p4.ino` (cần `ArduinoJson`; gắn hàm `renderAcScreen()` vào UI LVGL ST7701S)

## Tài liệu chi tiết
- [Đặc tả giao thức mạng (`docs/PROTOCOL.md`)](docs/PROTOCOL.md)
- [Thiết kế phần cứng, sơ đồ khối & kiến trúc (`docs/HARDWARE.md`)](docs/HARDWARE.md)
- [Sơ đồ đấu nối lắp mạch (`docs/WIRING.md`)](docs/WIRING.md)
