# Sơ đồ đấu nối lắp mạch — NetHomeControl (5V DC, không dùng 220V)

Tài liệu này hướng dẫn chi tiết từng chân cắm trên breadboard cho 3 node phần cứng để bạn lắp và kiểm tra nhanh trước khi nạp code.

## 1. Nguyên tắc an toàn trước khi cắm dây
- Chỉ dùng nguồn **5V DC** (cổng USB hoặc mạch hạ áp Buck 5V). Tuyệt đối không đấu vào điện 220V.
- Nếu cấp nguồn rời cho **MX1508 + động cơ DC 130**, **bắt buộc nối chung `GND`** giữa nguồn rời và `GND` của `ESP32-S3`.
- Rút hết nguồn USB trước khi cắm/đổi dây jumper.

## 2. Node 1 — Điều hòa (`Guition JC-ESP32P4-M3-DEV` + `2.8" ST7701S`)

Node này **không cần câu dây breadboard**.

| Thành phần | Kết nối | Kiểm tra trước khi cấp nguồn |
| :--- | :--- | :--- |
| **Màn hình 2.8" ST7701S** | Cáp FFC `1.0mm 15P` cắm sẵn vào khe DSI trên bo Guition | Đảm bảo cáp FFC lắp thẳng, khóa lẫy chặt, đúng chiều tiếp điểm |
| **Nguồn & nạp code** | Cáp **USB-C** cắm vào cổng USB của bo Guition | Đèn nguồn sáng ổn định, không nhấp nháy |

*(Lưu ý: Wi-Fi chạy qua chip `ESP32-C6` tích hợp sẵn trên bo Guition).*

## 3. Node 2 — Quạt điện (`ESP32-S3 DevKitC-1` + `MX1508` + `DC 130`)

### Sơ đồ nối dây

```mermaid
flowchart LR
    subgraph S3["ESP32-S3 DevKitC-1"]
        S3_G4["GPIO 4 (PWM)"]
        S3_G5["GPIO 5 (LOW)"]
        S3_GND["GND"]
        S3_5V["5V / VBUS"]
    end

    subgraph MX["Module MX1508 (Cầu H)"]
        MX_IN1["IN1"]
        MX_IN2["IN2"]
        MX_GND["GND (-)"]
        MX_VCC["VCC (+)"]
        MX_MA1["MOTOR-A (+)"]
        MX_MA2["MOTOR-A (-)"]
    end

    subgraph MOT["Động cơ DC 130"]
        M1["Dây 1"]
        M2["Dây 2"]
    end

    S3_G4 --> MX_IN1
    S3_G5 --> MX_IN2
    S3_GND --> MX_GND
    S3_5V -.->|"Hoặc nguồn 5V rời (chung GND)"| MX_VCC
    MX_MA1 --> M1
    MX_MA2 --> M2
```

### Bảng đấu chân chi tiết

| Từ `ESP32-S3 DevKitC-1` | Tới `MX1508` | Vai trò | Ghi chú |
| :--- | :--- | :--- | :--- |
| `GPIO 4` | `IN1` | Tín hiệu PWM tốc độ gió | Duty `0%` (tắt), `45%` (cấp 1), `70%` (cấp 2), `100%` (cấp 3) |
| `GPIO 5` | `IN2` | Giữ cố định mức `LOW` | Đảm bảo quạt chỉ quay 1 chiều |
| `GND` | `GND` (`-`) | Mass chung | **Bắt buộc** nối chung dù dùng nguồn USB hay nguồn 5V rời |
| `5V` *(hoặc nguồn 5V rời)* | `VCC` (`+`) | Cấp nguồn cho motor | Không lấy nguồn motor từ chân `3V3` |

| Từ `MX1508` | Tới `Motor DC 130` | Ghi chú |
| :--- | :--- | :--- |
| `MOTOR-A` (2 cọc) | 2 dây động cơ DC 130 | Nếu quay ngược chiều mong muốn, đảo 2 dây này cho nhau |

**Mẹo nguồn khi motor bị sụt áp làm reset ESP32-S3:** Dùng 1 **bo USB-C PD/QC Decoy** + **module Buck DC-DC hạ áp xuống 5V** (đều có sẵn) để cấp riêng vào `VCC`/`GND` của `MX1508`, vẫn giữ 1 dây nối chung `GND` sang `ESP32-S3`.

**Cánh quạt demo:** Gắn miếng bìa cứng hoặc nhựa nhẹ cắt chữ nhật/cánh quạt vào trục motor để dễ quan sát 3 cấp tốc độ.

## 4. Node 3 — Bóng đèn (`ESP32-CAM` + `WS2812B 12 LED`)

### Sơ đồ nối dây

```mermaid
flowchart LR
    subgraph CAM["ESP32-CAM (gắn đế nạp USB)"]
        C_5V["5V"]
        C_GND["GND"]
        C_G13["GPIO 13"]
    end

    subgraph RING["Vòng LED WS2812B (12 bóng)"]
        R_5V["5V / VCC"]
        R_GND["GND"]
        R_DIN["DIN (Data In)"]
    end

    C_5V --> R_5V
    C_GND --> R_GND
    C_G13 --> R_DIN
```

### Bảng đấu chân chi tiết

| Từ `ESP32-CAM` | Tới `Vòng WS2812B` | Ghi chú |
| :--- | :--- | :--- |
| `5V` | `5V` / `VCC` | Nên giới hạn độ sáng phần mềm ở `40–60%` khi cấp qua USB máy tính (12 bóng trắng 100% có thể kéo ~600–700mA) |
| `GND` | `GND` | Mass chung |
| `GPIO 13` | `DIN` (mũi tên đi vào) | **Cắm đúng chân `DIN`, không cắm nhầm `DOUT`**. Tránh `GPIO 0`, `GPIO 1`, `GPIO 3`, `GPIO 12` để không lỗi boot/nạp |

*(Tùy chọn dự phòng: nếu không dùng `GPIO 13`, có thể đổi sang `GPIO 14` và sửa hằng số `LED_PIN` trong firmware).*

## 5. Checklist kiểm tra trước khi cấp điện
- [ ] **Node AC:** Cáp FFC màn hình 2.8" gắn phẳng, không lệch chân.
- [ ] **Node FAN:** `GND` của `ESP32-S3` và `MX1508` đã nối chung; `VCC` của `MX1508` không nối nhầm vào chân `3V3`.
- [ ] **Node FAN:** Đã kẹp chắc `Motor DC 130` xuống bàn/breadboard để khi quay cấp 3 không bị rung tuột dây.
- [ ] **Node LIGHT:** Dây `GPIO 13` cắm đúng vào pad `DIN` (không phải `DOUT`); `5V` và `GND` không chạm chập nhau.
- [ ] **Mạng demo:** Điện thoại đã bật Hotspot / Router Wi-Fi riêng (cùng dải mạng LAN với Laptop chạy Server `.NET`).
