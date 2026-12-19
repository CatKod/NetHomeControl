# Client dòng lệnh

Client dùng Python 3.9+ và thư viện chuẩn. Chạy lệnh từ thư mục gốc repo.

## Dùng server giả lập

```powershell
python -m client.cli --mock
```

Chế độ mock mở một TCP server tạm trên `127.0.0.1` với dữ liệu nhà, phòng và ba thiết bị mẫu. Mật khẩu quét là `nethome_secret`. Dữ liệu mock chỉ nằm trong bộ nhớ và mất khi thoát.

## Kết nối server thật

```powershell
python -m client.cli --host 192.168.1.10 --port 50003
```

Thay địa chỉ IP bằng IP của server. Các tùy chọn:

- `--host`: địa chỉ server; mặc định `127.0.0.1`.
- `--port`: cổng TCP client-server; mặc định `50003`.
- `--timeout`: thời gian chờ mỗi phản hồi tính bằng giây; mặc định `8`.
- `--mock`: dùng server giả lập cục bộ thay cho server thật.

## Chức năng trong menu

Client hỗ trợ liệt kê/tạo nhà và phòng, quét thiết bị, thêm/xóa thiết bị, liệt kê thiết bị, xem chi tiết và điều khiển `LIGHT`, `FAN`, `AC`. Với server thật, cấu trúc ACK và lỗi cần theo `docs/PROTOCOL.md`; yêu cầu và phản hồi phải giữ cùng `req_id`.
