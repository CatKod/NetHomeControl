# Kế hoạch chia việc — NetHomeControl

Chia dự án thành ba phần độc lập theo kiến trúc trong [ARCHITECTURE.md](ARCHITECTURE.md). Mỗi người phụ trách mã nguồn và tài liệu ngắn cho phần của mình; cả nhóm cùng tích hợp theo [PROTOCOL.md](PROTOCOL.md).

## 1. Anh Tuấn — Server

**Phạm vi:** máy chủ điều phối và lưu dữ liệu.

- Mở các kênh UDP `50000`, TCP `50001` và TCP `50003`.
- Quét thiết bị, nhận phản hồi, phân biệt thiết bị mới và đã được thêm.
- Xử lý `HELLO`, heartbeat, trạng thái online/offline và lệnh `SET_STATE`/`STATE_ACK`.
- Cung cấp các lệnh client quản lý nhà, phòng, thiết bị, quét, xem chi tiết và điều khiển.
- Lưu dữ liệu nhà/phòng/thiết bị và tổng hợp giờ hoạt động theo ngày, tháng, năm.

**Bàn giao:** server chạy được, xử lý đúng các bản tin trong `PROTOCOL.md`, có cấu hình địa chỉ/cổng và hướng dẫn khởi động.

## 2. Đức Anh — Ứng dụng Client

**Phạm vi:** ứng dụng dòng lệnh C#/.NET 8 và kết nối client–server.

- Kết nối TCP đến server trên cổng `50003`; gửi NDJSON và ghép phản hồi theo `req_id`.
- Tạo/xem nhà và phòng; hiển thị thiết bị trong phòng.
- Gửi yêu cầu quét, hiển thị thiết bị mới và cho phép thêm vào phòng.
- Có giao diện điều khiển riêng phù hợp với đèn, quạt và điều hòa.
- Hiển thị trạng thái online, trạng thái thiết bị, công suất ước tính và giờ hoạt động.
- Hiển thị lỗi server hoặc trạng thái offline rõ ràng cho người dùng.

**Bàn giao:** client thực hiện được các luồng quản lý, quét, điều khiển và xem chi tiết qua server; có hướng dẫn chạy `dotnet run` và thao tác demo.

## 3. Tuệ — Thiết bị và chương trình mô phỏng

**Phạm vi:** node thiết bị, bắt đầu bằng simulator chạy trên PC; tích hợp phần cứng theo `HARDWARE.md`.

- Tạo simulator cho `LIGHT`, `FAN`, `AC` với trạng thái và giới hạn đúng `PROTOCOL.md`.
- Lắng nghe `SCAN` trên UDP `50000`, xác thực mật khẩu và trả `SCAN_REPLY`.
- Kết nối đến server trên TCP `50001`; gửi `HELLO`, heartbeat và nhận `SET_STATE`.
- Cập nhật trạng thái/công suất, trả `STATE_ACK` cùng `req_id` tương ứng.
- Tích hợp điều khiển ngoại vi theo phần cứng đã phân công: WS2812B, động cơ quạt và màn hình điều hòa.

**Bàn giao:** simulator hoạt động độc lập với cả ba loại thiết bị; cung cấp hướng dẫn cấu hình mạng/mật khẩu và cách chạy. Nếu không đủ thời gian, hoàn tất simulator trước rồi ưu tiên tích hợp phần cứng theo tiến độ nhóm thống nhất.

## 4. Quy ước tích hợp chung

- Dùng `PROTOCOL.md` làm hợp đồng giao tiếp; không tự đổi tên lệnh, trường dữ liệu hoặc cổng nếu chưa thống nhất với cả nhóm.
- TCP dùng một JSON UTF-8 trên mỗi dòng `\n`; luôn phản hồi đúng `req_id`.
- Các cổng mặc định: UDP `50000`, TCP thiết bị `50001`, TCP client `50003`.
- Thống nhất một mật khẩu demo, địa chỉ server và cách cấu hình trước khi chạy tích hợp.
- Mỗi phần tự hoàn thành demo độc lập trước; sau đó ghép theo thứ tự: thiết bị/simulator ↔ server ↔ client.
- Cả ba cùng chạy luồng demo cuối: tạo nhà/phòng → quét → thêm thiết bị → điều khiển → xem trạng thái và giờ hoạt động.
