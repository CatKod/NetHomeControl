# Device & Simulator (.NET 8 + ESP32) — Phần việc của Tuệ

Thư mục này chứa toàn bộ mã nguồn độc lập cho **Node thiết bị & Chương trình mô phỏng** theo phân công tại [`docs/WORK_PLAN.md`](../docs/WORK_PLAN.md), tuân thủ hoàn toàn chuẩn giao thức [`docs/PROTOCOL.md`](../docs/PROTOCOL.md), thiết kế phần cứng [`docs/HARDWARE.md`](../docs/HARDWARE.md) và sơ đồ đấu nối [`docs/WIRING.md`](../docs/WIRING.md).

## 1. Cấu trúc thư mục

```text
device/
├── README.md                                  # Tài liệu hướng dẫn cấu hình & chạy
├── NetHomeControl.Device/                     # Trình mô phỏng thiết bị .NET 8 (độc lập)
│   ├── NetHomeControl.Device.csproj
│   ├── DeviceProtocol.cs                      # Model, NdjsonFramer (tách/dính gói), luật & công suất
│   ├── PeripheralRenderer.cs                  # Mô phỏng trạng thái ngoại vi (WS2812B, MX1508, ST7701S)
│   ├── UdpDiscoveryBus.cs                     # Lắng nghe UDP 50000 (Broadcast + Multicast + fallback)
│   ├── DeviceNode.cs                          # Phiên TCP 50001 (HELLO/HELLO_ACK, HEARTBEAT, SET_STATE/STATE_ACK)
│   └── Program.cs                             # CLI chạy 3 thiết bị cùng lúc hoặc từng thiết bị
├── NetHomeControl.Device.Tests/               # Bộ kiểm thử đơn vị & tích hợp với Central Server
│   ├── NetHomeControl.Device.Tests.csproj
│   └── Program.cs
└── firmware/                                  # Firmware hoàn chỉnh cho 3 node ESP32 (5V DC)
    ├── common/
    │   ├── nethome_config.h                   # Cấu hình Wi-Fi, mật khẩu, IP/port Server
    │   └── nethome_protocol.h                 # Lớp giao thức NDJSON dùng chung (UDP SCAN + TCP 50001)
    ├── node_light_esp32cam/
    │   └── node_light_esp32cam.ino            # Node Đèn: ESP32-CAM + WS2812B (GPIO 13)
    ├── node_fan_esp32s3/
    │   └── node_fan_esp32s3.ino               # Node Quạt: ESP32-S3 + MX1508 + DC130 (GPIO 4/5)
    └── node_ac_esp32p4/
        └── node_ac_esp32p4.ino                # Node Điều hòa: Guition ESP32-P4 + ST7701S 2.8"
```

## 2. Chạy trình mô phỏng trên PC (.NET 8)

Yêu cầu .NET 8 SDK, chạy từ thư mục gốc `NetHomeControl/`:

### Chạy cả 3 thiết bị (`LIGHT`, `FAN`, `AC`) kết nối Server nội bộ

```powershell
dotnet run --project device/NetHomeControl.Device -- --all
```

### Tùy chỉnh IP Server, cổng và mật khẩu LAN

```powershell
dotnet run --project device/NetHomeControl.Device -- --all --server 192.168.1.10 --server-port 50001 --udp-port 50000 --password nethome_secret
```

### Chạy riêng từng thiết bị (ví dụ mở 3 cửa sổ khác nhau)

```powershell
dotnet run --project device/NetHomeControl.Device -- --type LIGHT --id SIM-LIGHT-01 --server 192.168.1.10
dotnet run --project device/NetHomeControl.Device -- --type FAN   --id SIM-FAN-01   --server 192.168.1.10
dotnet run --project device/NetHomeControl.Device -- --type AC    --id SIM-AC-01    --server 192.168.1.10
```

### Lệnh tương tác trong console Simulator

Khi chạy trực tiếp trên terminal, bạn có thể gõ:
- `status` — xem trạng thái kết nối TCP/Auth, trạng thái thiết bị, công suất (W) và thông số ngoại vi mô phỏng.
- `set <device_id> <on|off> [arg1] [arg2]` — thay đổi trạng thái cục bộ để kiểm thử đồng bộ:
  - `set SIM-LIGHT-01 on 80 #00BFFF`
  - `set SIM-FAN-01 on 2`
  - `set SIM-AC-01 on COOL 24`
- `reconnect` — mô phỏng ngắt kết nối TCP và tự kết nối lại kèm gửi lại `HELLO`.
- `quit` — dừng chương trình.

*(Nếu chạy ở chế độ nền không đọc bàn phím, thêm cờ `--no-interactive`.)*

## 3. Chạy kiểm thử tự động (Unit + Integration với Central Server)

```powershell
dotnet run --project device/NetHomeControl.Device.Tests
```

Bộ test kiểm tra:
1. `NdjsonFramer`: xử lý tách gói phân mảnh 4 byte/lần và dính gói nhiều bản tin.
2. Luật & công thức công suất (`LIGHT` 0–100% + `#RRGGBB`, `FAN` 0–3, `AC` `COOL`/`HEAT`/`DRY` 18–30°C) và từ chối giá trị ngoài biên.
3. Chu trình giao thức TCP: `HELLO` → `HELLO_ACK`, `HEARTBEAT` định kỳ, `SET_STATE` → `STATE_ACK` khớp `req_id` (cả `ok: true` và `ok: false`), và tự động kết nối lại khi đứt mạng.
4. Tích hợp end-to-end với `src/NetHomeControl.Server`: quét UDP sai/đúng mật khẩu, thêm 3 thiết bị vào phòng và điều khiển từ Client.

## 4. Tích hợp phần cứng ESP32 (`device/firmware/`)

1. Mở `device/firmware/common/nethome_config.h`, cập nhật:
   - `WIFI_SSID`, `WIFI_PASS` (Hotspot điện thoại hoặc Router Wi-Fi LAN chung với laptop chạy Server, **không bật AP/Client Isolation**).
   - `DEVICE_PASSWORD` (mặc định `"nethome_secret"`, khớp với Server).
   - `SERVER_DEFAULT_IP` (IP LAN của laptop chạy Server; thiết bị cũng tự cập nhật IP này khi nhận gói `SCAN` hợp lệ).
2. Cài thư viện trong Arduino IDE: `ArduinoJson` (cho cả 3 board) và `Adafruit NeoPixel` (cho Node Đèn).
3. Đấu nối phần cứng theo [`docs/WIRING.md`](../docs/WIRING.md) và nạp từng file `.ino`:
   - **Đèn (`DEV-LIGHT-01`):** `device/firmware/node_light_esp32cam/node_light_esp32cam.ino`
   - **Quạt (`DEV-FAN-01`):** `device/firmware/node_fan_esp32s3/node_fan_esp32s3.ino`
   - **Điều hòa (`DEV-AC-01`):** `device/firmware/node_ac_esp32p4/node_ac_esp32p4.ino` (bỏ comment `#define USE_LVGL_UI` khi ghép với template LVGL/ST7701S của bo Guition).
