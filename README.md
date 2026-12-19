# NetHomeControl

NetHomeControl là đồ án lập trình mạng mô phỏng hệ thống điều khiển thiết bị điện trong nhà. Hệ thống gồm các node thiết bị kết nối Wi-Fi, một máy chủ quản lý kết nối và một ứng dụng client cho người dùng.

## Chức năng

- Quản lý nhà, phòng và thiết bị.
- Quét thiết bị trong mạng LAN, xem thiết bị mới và thêm thiết bị vào phòng.
- Điều khiển đèn, quạt nhiều tốc độ và điều hòa với các chế độ COOL, HEAT, DRY.
- Xem trạng thái, trạng thái kết nối, công suất ước tính và giờ hoạt động theo ngày, tháng, năm.
- Chạy node mô phỏng trên máy tính hoặc các node phần cứng được mô tả trong tài liệu.

## Thành phần

| Thành phần | Vai trò |
| :--- | :--- |
| **Device** | Mô phỏng hoặc điều khiển phần cứng; nhận lệnh, cập nhật trạng thái và gửi heartbeat. |
| **Server** | Quét thiết bị, duy trì kết nối, quản lý nhà/phòng/thiết bị, chuyển lệnh và tổng hợp trạng thái. |
| **Client** | Gửi yêu cầu đến server để quản lý và điều khiển hệ thống. |

## Giao tiếp mạng

Các bản tin dùng JSON UTF-8. TCP dùng NDJSON: mỗi bản tin kết thúc bằng `\n`.

| Kênh | Giao thức | Cổng mặc định | Mục đích |
| :--- | :--- | :---: | :--- |
| Discovery | UDP | `50000` | Server broadcast để tìm thiết bị trong LAN. |
| Device–Server | TCP | `50001` | Đăng ký, heartbeat, trạng thái và lệnh điều khiển. |
| Client–Server | TCP | `50003` | Quản lý và điều khiển từ ứng dụng người dùng. |

## Chạy client

Client là ứng dụng dòng lệnh C# nhắm .NET 8, không dùng thư viện ngoài. Cần cài .NET 8 SDK để chạy.

Chạy với server giả lập cục bộ:

```powershell
dotnet run --project client/NetHomeControl.Client -- --mock
```

Kết nối đến server thật:

```powershell
dotnet run --project client/NetHomeControl.Client -- --host 192.168.1.10 --port 50003
```

Đổi `192.168.1.10` thành địa chỉ IP của máy server. Chi tiết tùy chọn và luồng sử dụng nằm trong [hướng dẫn client](client/README.md).

## Chạy demo toàn hệ thống

1. Kết nối server, client và các node thiết bị vào cùng mạng LAN; cho phép broadcast UDP và các cổng TCP `50001`, `50003`.
2. Khởi động các node thiết bị rồi khởi động server và client.
3. Tạo nhà và phòng, quét thiết bị, thêm thiết bị tìm được vào phòng.
4. Thử điều khiển thiết bị và kiểm tra trạng thái, kết nối, công suất và giờ hoạt động.

## Tài liệu

- [Đặc tả giao thức](docs/PROTOCOL.md)
- [Thiết kế kiến trúc](docs/ARCHITECTURE.md)
- [Thiết kế phần cứng](docs/HARDWARE.md)
- [Kế hoạch chia việc](docs/WORK_PLAN.md)

## Phạm vi demo

Mật khẩu dùng chung hiện là bước xác thực đơn giản cho mạng LAN của đồ án; giao thức chưa mã hóa lưu lượng. Công suất là giá trị mô phỏng/ước tính, không phải phép đo điện năng thực tế.
