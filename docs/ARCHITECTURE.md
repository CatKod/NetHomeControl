# Kiến trúc hệ thống — NetHomeControl

Tài liệu mô tả cách các thành phần phối hợp. Chi tiết bản tin và đấu nối nằm trong [PROTOCOL.md](PROTOCOL.md) và [HARDWARE.md](HARDWARE.md).

## 1. Thành phần và kết nối

```mermaid
flowchart LR
    C[Client] -->|TCP 50003| S[Server]
    S -->|UDP broadcast 50000| D[Device hoặc simulator]
    D -->|UDP reply| S
    D -->|TCP 50001, kết nối duy trì| S
    S -->|SET_STATE| D
    S --- DB[(Lưu trữ nhà, phòng, thiết bị, lịch sử hoạt động)]
```

- **Client:** giao diện người dùng; gửi yêu cầu quản lý, quét, xem thông tin và điều khiển.
- **Server:** đầu mối điều phối; xử lý kết nối client và device, xác thực thiết bị, lưu dữ liệu, chuyển lệnh và tổng hợp thông tin.
- **Device:** node phần cứng hoặc chương trình mô phỏng; phản hồi quét, đăng ký với server, áp dụng lệnh và gửi heartbeat mỗi 5 giây.
- **Lưu trữ:** giữ nhà, phòng, thiết bị đã thêm và các khoảng thời gian hoạt động để truy vấn lại sau khi server khởi động. Công nghệ lưu trữ chưa được cố định.

## 2. Luồng chính

### Quét và thêm thiết bị

1. Client gửi `SCAN_DEVICES` cho server.
2. Server broadcast `SCAN` qua UDP `50000`.
3. Device kiểm tra mật khẩu; nếu hợp lệ, trả `SCAN_REPLY`.
4. Server đối chiếu `device_id` với danh sách đã lưu và trả các thiết bị mới cho client.
5. Người dùng chọn phòng và thêm thiết bị bằng `DEVICE_ADD`.

### Kết nối và điều khiển

1. Device kết nối TCP đến server trên cổng `50001`, gửi `HELLO` và nhận `HELLO_ACK`.
2. Device gửi `HEARTBEAT` định kỳ. Server cập nhật trạng thái và đánh dấu `OFFLINE` nếu quá 15 giây không nhận được bản tin.
3. Client gửi `DEVICE_CONTROL` đến server.
4. Server gửi `SET_STATE` đến device, chờ `STATE_ACK`, rồi trả kết quả cho client.

### Xem thông tin

Client dùng `HOUSE_LIST`/`ROOM_LIST`/`DEVICE_LIST` để duyệt danh sách và `DEVICE_DETAIL` để xem trạng thái trực tuyến, công suất ước tính và giờ hoạt động.

## 3. Dữ liệu cần lưu

| Đối tượng | Dữ liệu chính |
| :--- | :--- |
| **House** | `house_id`, tên, địa chỉ. |
| **Room** | `room_id`, `house_id`, tên. |
| **Device** | `device_id`, `room_id` (có thể chưa gán phòng), loại, tên, IP, firmware, trạng thái, công suất ước tính, trạng thái online và thời điểm nhận cuối. |
| **Khoảng hoạt động** | `device_id`, thời điểm bắt đầu, thời điểm kết thúc; dùng để cộng giờ hoạt động theo các kỳ báo cáo. |

Thiết bị phát hiện qua scan chưa thuộc phòng nào. Chỉ sau khi người dùng thêm thiết bị, server mới đưa thiết bị vào danh sách quản lý của nhà.

## 4. Quy ước giờ hoạt động

- Tính thời gian khi trạng thái thiết bị được server ghi nhận là `on: true`; đây là giờ hoạt động ước tính, không phải số liệu đo độc lập từ phần cứng.
- Bắt đầu/kết thúc khoảng hoạt động theo các bản tin trạng thái được xác nhận (`STATE_ACK` hoặc `HEARTBEAT`). Nếu thiết bị mất kết nối, kết thúc tại lần cuối server nhận được bản tin. Khi kết nối lại, bắt đầu khoảng mới theo trạng thái được báo cáo.
- Khi trả kết quả ngày, tháng, năm, cộng phần giao giữa các khoảng hoạt động và kỳ cần xem. Dùng múi giờ cấu hình trên server; kỳ báo cáo tính từ đầu kỳ đến đầu kỳ kế tiếp.
- Lưu các khoảng hoạt động để dữ liệu vẫn dùng được sau khi server khởi động lại. Do mất kết nối có thể làm thiếu thời gian thiết bị vẫn đang chạy, số liệu này là ước tính.

## 5. Quy tắc vận hành

- Server chỉ điều khiển thiết bị đã được thêm vào hệ thống và đang online.
- Device giữ kết nối TCP đến server; nếu kết nối đứt, tự kết nối lại rồi gửi `HELLO` và trạng thái hiện tại.
- Mỗi yêu cầu client có `req_id`; server dùng mã này để trả kết quả đúng yêu cầu và liên hệ lệnh điều khiển với xác nhận từ device.
- Mật khẩu hiện được gửi trong bản tin để xác thực trên LAN; thiết kế demo chưa mã hóa kết nối.
