# Đặc tả giao thức mạng — NetHomeControl

Mọi bản tin đều dùng định dạng **NDJSON (Newline-Delimited JSON)** — mỗi gói tin là một đối tượng JSON kết thúc bằng ký tự `\n` (mã hóa UTF-8). Cách đóng gói này dễ debug bằng Wireshark/netcat, tương thích cả C/C++ lẫn Python và ESP-IDF/Arduino, đồng thời minh họa rõ bài toán **xử lý tách/dính gói trên TCP**.

## 1. Cổng mặc định (Ports)

| Kênh | Giao thức | Cổng | Hướng kết nối | Mục đích |
| :--- | :--- | :---: | :--- | :--- |
| **Discovery** | UDP | `50000` | Server → `255.255.255.255:50000` → Device unicast về Server | Quét tìm thiết bị trong mạng LAN kèm xác thực mật khẩu |
| **Device Channel** | TCP | `50001` | Device → Server (kết nối duy trì) | Đăng ký, gửi trạng thái, heartbeat và nhận lệnh điều khiển |
| **Client Channel** | TCP | `50003` | Client → Server | Quản lý nhà/phòng/thiết bị, yêu cầu quét, điều khiển, xem thống kê |

---

## 2. Giao thức quét & xác thực thiết bị (UDP `50000`)

### 2.1. Server phát lệnh quét (`SCAN`)
```json
{
  "cmd": "SCAN",
  "req_id": "scan-001",
  "password": "nethome_secret",
  "server_ip": "192.168.1.10",
  "server_tcp_port": 50001
}
```

### 2.2. Device kiểm tra mật khẩu & phản hồi (`SCAN_REPLY`)
- Nếu `password` **không khớp**: thiết bị **im lặng bỏ qua** (không phản hồi để tránh lộ thiết bị).
- Nếu `password` **khớp**: thiết bị gửi UDP unicast trực tiếp về IP:port nguồn của Server:
```json
{
  "cmd": "SCAN_REPLY",
  "req_id": "scan-001",
  "device_id": "DEV-LIGHT-01",
  "type": "LIGHT",
  "name": "Den LED RGB",
  "hw": true,
  "fw_version": "1.0.0",
  "power_max_w": 12.0,
  "ip": "192.168.1.51",
  "state": {
    "on": false,
    "brightness": 80,
    "color": "#FFD700"
  }
}
```
Server đối chiếu `device_id` với danh sách đã lưu. Thiết bị chưa có trong hệ thống sẽ được gắn nhãn `is_new: true` và trả về cho Client để người dùng thêm vào phòng.

---

## 3. Giao thức Device ↔ Server (TCP `50001`)

### 3.1. Device đăng ký (`HELLO`) — gửi ngay khi mở TCP
```json
{
  "cmd": "HELLO",
  "device_id": "DEV-FAN-01",
  "type": "FAN",
  "name": "Quat DC Mini",
  "password": "nethome_secret",
  "power_max_w": 45.0,
  "state": { "on": false, "speed": 0 }
}
```
Server phản hồi:
```json
{ "cmd": "HELLO_ACK", "ok": true, "server_time": 1766148000 }
```

### 3.2. Server gửi lệnh điều khiển (`SET_STATE`)
- **Đèn (`LIGHT`):**
```json
{ "cmd": "SET_STATE", "req_id": "c-101", "state": { "on": true, "brightness": 75, "color": "#00BFFF" } }
```
- **Quạt (`FAN`):**
```json
{ "cmd": "SET_STATE", "req_id": "c-102", "state": { "on": true, "speed": 2 } }
```
- **Điều hòa (`AC`):**
```json
{ "cmd": "SET_STATE", "req_id": "c-103", "state": { "on": true, "mode": "COOL", "temp_c": 24 } }
```

### 3.3. Device xác nhận (`STATE_ACK`) và báo định kỳ (`HEARTBEAT`)
```json
{
  "cmd": "STATE_ACK",
  "req_id": "c-103",
  "ok": true,
  "power_w": 920.0,
  "state": { "on": true, "mode": "COOL", "temp_c": 24 }
}
```
Mỗi **5 giây**, Device gửi `HEARTBEAT` (Server đánh dấu `OFFLINE` nếu quá **15 giây** không nhận được):
```json
{
  "cmd": "HEARTBEAT",
  "device_id": "DEV-AC-01",
  "power_w": 920.0,
  "uptime_sec": 3600,
  "state": { "on": true, "mode": "COOL", "temp_c": 24 }
}
```

---

## 4. Ràng buộc dữ liệu từng loại thiết bị

| Loại (`type`) | Trường trạng thái | Giá trị hợp lệ | Công suất ước tính (W) |
| :--- | :--- | :--- | :--- |
| `LIGHT` | `on`, `brightness`, `color` | `bool`, `0–100`, `#RRGGBB` | `0` khi tắt; `12 * (brightness / 100)` khi bật |
| `FAN` | `on`, `speed` | `bool`, `0 \| 1 \| 2 \| 3` | Tắt/`0`: `0W`; `1`: `15W`; `2`: `30W`; `3`: `45W` |
| `AC` | `on`, `mode`, `temp_c` | `bool`, `COOL \| HEAT \| DRY`, `18–30` | Tắt: `0W`; `DRY`: `650W`; `COOL`: `800 + (30 - temp_c)*30` W; `HEAT`: `900 + (temp_c - 18)*25` W |

---

## 5. Giao thức Client ↔ Server (TCP `50003`)

Tất cả yêu cầu từ Client có trường `cmd` và `req_id`; Server trả về `{"cmd":"..._ACK","req_id":"...","ok":true/false,"data":...,"error":"..."}`:

- `HOUSE_LIST`, `HOUSE_CREATE` (`name`, `address`)
- `ROOM_LIST` (`house_id`), `ROOM_CREATE` (`house_id`, `name`)
- `SCAN_DEVICES` (`password`, `timeout_ms`) — kích hoạt Server quét UDP `50000`, trả danh sách thiết bị mới chưa đăng ký
- `DEVICE_ADD` (`room_id`, `device_id`, `name`) — thêm thiết bị vào phòng và cho phép kết nối điều khiển
- `DEVICE_REMOVE` (`device_id`)
- `DEVICE_LIST` (`room_id` tùy chọn)
- `DEVICE_DETAIL` (`device_id`) — trả trạng thái hiện tại, `online`, `power_w`, và tổng số giờ hoạt động theo **ngày, tháng, năm**
- `DEVICE_CONTROL` (`device_id`, `state`) — chuyển lệnh xuống Device qua kênh TCP `50001`
