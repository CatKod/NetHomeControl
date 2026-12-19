# Thiết kế phần cứng — NetHomeControl (100% điện áp thấp, không dùng 220V)

Phân bổ từ danh sách linh kiện sẵn có để mỗi thiết bị là **1 node Wi-Fi độc lập** (có IP riêng khi quét mạng LAN). Hướng dẫn cắm dây chi tiết xem tại [Sơ đồ đấu nối lắp mạch (`docs/WIRING.md`)](WIRING.md).

## 1. Phân bổ 3 node phần cứng

| Thiết bị | `device_id` mặc định | Board MCU | Ngoại vi |
| :--- | :--- | :--- | :--- |
| **Điều hòa (`AC`)** | `DEV-AC-01` | **Guition JC-ESP32P4-M3-DEV** (Wi-Fi qua ESP32-C6) | Màn hình cảm ứng **2.8" ST7701S MIPI-DSI** (đã nối cáp FFC) |
| **Quạt điện (`FAN`)** | `DEV-FAN-01` | **ESP32-S3 DevKitC-1 N16R8** | Mạch cầu H **MX1508** + **Động cơ DC mini 130** |
| **Bóng đèn (`LIGHT`)** | `DEV-LIGHT-01` | **ESP32-CAM** (kèm đế nạp USB) | **Vòng LED RGB WS2812B (12 bóng)** |

## 2. Sơ đồ kiến trúc hệ thống (System Architecture)

```mermaid
flowchart TB
    subgraph PC["Máy tính / Laptop (LAN)"]
        Client["User Client (.NET)"]
        Server["Central Server (.NET - Socket.Select / Thread)"]
        Store["Lưu trữ JSON/DB (Nhà, Phòng, Thiết bị, Giờ chạy)"]
        Sim["PC Device Simulator (Tùy chọn)"]
        Client <-->|"TCP 50003 (NDJSON)"| Server
        Server <--> Store
    end

    Router["Hotspot / Router Wi-Fi LAN (không bật Client Isolation)"]
    Server <-->|"UDP 50000 (SCAN / SCAN_REPLY)"| Router
    Server <-->|"TCP 50001 (HELLO / SET_STATE / HEARTBEAT)"| Router
    Sim <-->|"UDP 50000 & TCP 50001"| Server

    subgraph Nodes["3 Node Phần Cứng Độc Lập (5V DC)"]
        AC["Node AC: Guition ESP32-P4 + C6\n(Màn 2.8'' ST7701S)"]
        FAN["Node FAN: ESP32-S3\n(MX1508 + Motor DC 130)"]
        LIGHT["Node LIGHT: ESP32-CAM\n(Vòng WS2812B 12 LED)"]
    end

    Router <-->|"Wi-Fi"| AC
    Router <-->|"Wi-Fi"| FAN
    Router <-->|"Wi-Fi"| LIGHT
```

## 3. Sơ đồ khối phần cứng từng node (Block Diagrams)

### 3.1. Node 1 — Điều hòa (`DEV-AC-01`)

```mermaid
flowchart LR
    PWR["Nguồn 5V (USB-C)"] --> P4["Guition JC-ESP32P4-M3-DEV"]
    P4 <-->|"SDIO / SPI nội bộ"| C6["ESP32-C6 (Wi-Fi 6)"]
    C6 <-->|"Wi-Fi LAN"| NET["Server (.NET)"]
    P4 -->|"MIPI-DSI 1-Lane (FFC 15P)"| LCD["Màn hình 2.8'' ST7701S\n(COOL / HEAT / DRY, 18-30°C)"]
    P4 <-->|"I2C (tùy chọn)"| CTP["Cảm ứng điện dung CST826"]
```

- Giao diện hiển thị tối giản: **OFF** (nền xám tối), **COOL** (nền xanh dương), **HEAT** (nền đỏ/cam), **DRY** (nền vàng hổ phách), kèm nhiệt độ đặt `18–30°C`, IP hiện tại, trạng thái kết nối Server và công suất ước tính (W).

### 3.2. Node 2 — Quạt điện (`DEV-FAN-01`)

```mermaid
flowchart LR
    PWR_MCU["Nguồn 5V (USB-C)"] --> S3["ESP32-S3 DevKitC-1 N16R8\n(Wi-Fi tích hợp)"]
    S3 <-->|"Wi-Fi LAN"| NET["Server (.NET)"]
    S3 -->|"GPIO 4 (PWM LEDC) + GPIO 5 (LOW)"| DRV["Mạch cầu H MX1508"]
    PWR_MOT["Nguồn 5V rời / 5V USB\n(chung GND với ESP32-S3)"] --> DRV
    DRV -->|"MOTOR-A (0 / 45% / 70% / 100%)"| MOT["Động cơ DC mini 130\n(gắn cánh nhỏ)"]
```

### 3.3. Node 3 — Bóng đèn (`DEV-LIGHT-01`)

```mermaid
flowchart LR
    PWR["Nguồn 5V (Đế nạp Micro-USB)"] --> CAM["ESP32-CAM\n(Wi-Fi tích hợp)"]
    CAM <-->|"Wi-Fi LAN"| NET["Server (.NET)"]
    CAM -->|"GPIO 13 (1-Wire Data)"| LED["Vòng LED RGB WS2812B\n(12 bóng - On/Off, Brightness, Color)"]
    PWR -->|"5V & GND"| LED
```

## 4. Lưu ý mạng LAN & cấp nguồn khi demo
- **Dùng Hotspot điện thoại hoặc router Wi-Fi riêng** khi lên lớp báo cáo, tránh Wi-Fi trường bật *AP/Client Isolation* chặn gói UDP broadcast `255.255.255.255:50000`.
- **Cáp nguồn:** Chuẩn bị thêm **1 cáp USB** (tổng 3 cáp) để cắm đồng thời cả 3 node khi demo.
- **Công suất tiêu thụ:** Do không dùng module đo dòng/áp AC 220V, cả 3 node và Server tính công suất ước lượng theo công thức thống nhất trong `docs/PROTOCOL.md`.
- **Kiểm thử song song:** Có thể chạy thêm node mô phỏng trên PC cùng với 3 node thật vì cả hai đều dùng chung chuẩn `docs/PROTOCOL.md`.
