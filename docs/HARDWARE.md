# Thiết kế phần cứng — NetHomeControl (100% điện áp thấp, không dùng 220V)

Phân bổ từ danh sách linh kiện sẵn có để mỗi thiết bị là **1 node Wi-Fi độc lập** (có IP riêng khi quét mạng LAN).

## 1. Phân bổ 3 node phần cứng

| Thiết bị | `device_id` mặc định | Board MCU | Ngoại vi |
| :--- | :--- | :--- | :--- |
| **Điều hòa (`AC`)** | `DEV-AC-01` | **Guition JC-ESP32P4-M3-DEV** (Wi-Fi qua ESP32-C6) | Màn hình cảm ứng **2.8" ST7701S MIPI-DSI** (đã nối cáp FFC) |
| **Quạt điện (`FAN`)** | `DEV-FAN-01` | **ESP32-S3 DevKitC-1 N16R8** | Mạch cầu H **MX1508** + **Động cơ DC mini 130** |
| **Bóng đèn (`LIGHT`)** | `DEV-LIGHT-01` | **ESP32-CAM** (kèm đế nạp USB) | **Vòng LED RGB WS2812B (12 bóng)** |

---

## 2. Sơ đồ đấu nối từng node

### Node 1 — Điều hòa (`Guition JC-ESP32P4-M3-DEV`)
- Không cần câu thêm dây ngoài — màn hình **2.8" ST7701S** đã gắn sẵn qua cáp FFC 15P.
- Giao diện hiển thị tối giản, trực quan:
  - **OFF:** nền xám tối, hiện chữ `OFF`.
  - **COOL:** nền xanh dương, hiện nhiệt độ đặt `18–30°C`.
  - **HEAT:** nền đỏ/cam, hiện nhiệt độ đặt `18–30°C`.
  - **DRY:** nền vàng hổ phách, hiện nhiệt độ đặt `18–30°C`.
  - Góc dưới: IP hiện tại, trạng thái kết nối Server, công suất ước tính (W).

### Node 2 — Quạt điện (`ESP32-S3 DevKitC-1` + `MX1508` + `DC 130`)
| MX1508 | Nối tới | Ghi chú |
| :--- | :--- | :--- |
| `VCC` / `+` | Nguồn **5V rời** (hoặc 5V USB đủ dòng) | Tránh lấy nguồn motor trực tiếp từ chân `3V3` |
| `GND` / `-` | `GND` nguồn rời **VÀ** `GND` ESP32-S3 | Bắt buộc nối chung `GND` |
| `IN1` | `GPIO 4` (PWM LEDC) | Điều khiển tốc độ quay (duty 0% / 45% / 70% / 100%) |
| `IN2` | `GPIO 5` (giữ mức `LOW`) | Cố định chiều quay |
| `MOTOR-A` | 2 dây động cơ DC 130 | Gắn thêm miếng bìa/nhựa làm cánh nhỏ để nhìn rõ tốc độ |

### Node 3 — Bóng đèn (`ESP32-CAM` + `WS2812B 12 LED`)
| WS2812B | Nối tới ESP32-CAM | Ghi chú |
| :--- | :--- | :--- |
| `5V` | `5V` | Nên giới hạn độ sáng phần mềm ở ~40–60% nếu cấp qua cổng USB máy tính |
| `GND` | `GND` | Chung mass |
| `DIN` | `GPIO 13` (hoặc `GPIO 14`) | Tránh `GPIO 0`, `GPIO 1`, `GPIO 3`, `GPIO 12` để không ảnh hưởng boot/nạp |

---

## 3. Lưu ý mạng LAN & cấp nguồn khi demo
- **Dùng Hotspot điện thoại hoặc router Wi-Fi riêng** khi lên lớp báo cáo, tránh Wi-Fi trường bật *AP/Client Isolation* chặn gói UDP broadcast `255.255.255.255:50000`.
- **Cáp nguồn:** Chuẩn bị thêm **1 cáp USB** (tổng 3 cáp) để cắm đồng thời cả 3 node khi demo.
- **Khuyến nghị kiểm thử nhanh:** Có thể chạy song song **node mô phỏng trên PC** cùng với 3 node thật vì cả hai đều dùng chung đặc tả `docs/PROTOCOL.md`.
