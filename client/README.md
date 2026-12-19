# Client .NET

Client dòng lệnh dùng C# và .NET 8, không cần thư viện ngoài. Chạy các lệnh từ thư mục gốc repo.

## Server giả lập

```powershell
dotnet run --project client/NetHomeControl.Client -- --mock
```

Mock server chạy TCP trên `127.0.0.1` và có ba thiết bị mẫu. Mật khẩu quét là `nethome_secret`. Dữ liệu chỉ lưu trong bộ nhớ và mất khi thoát. Chế độ mock giúp thao tác luồng client; nó không mô phỏng broadcast UDP thật.

## Kết nối server thật

```powershell
dotnet run --project client/NetHomeControl.Client -- --host 192.168.1.10 --port 50003
```

Thay địa chỉ IP bằng IP của server. Có thể dùng thêm `--timeout 8` để đặt thời gian chờ theo giây. Mặc định client kết nối đến `127.0.0.1:50003` và chờ tối đa 8 giây cho mỗi phản hồi.

## Chức năng

Menu hỗ trợ liệt kê/tạo nhà và phòng, quét/thêm/xóa thiết bị, liệt kê thiết bị, xem chi tiết và điều khiển `LIGHT`, `FAN`, `AC`. Khi quét trên server thật, client hỏi mật khẩu không hiển thị trên màn hình.

Client gửi một JSON UTF-8 trên mỗi dòng TCP và yêu cầu server trả ACK có cùng `req_id`. Cấu trúc lệnh, phản hồi và giới hạn trạng thái nằm trong [đặc tả giao thức](../docs/PROTOCOL.md).
