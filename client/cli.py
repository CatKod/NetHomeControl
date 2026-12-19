"""Interactive command-line client for NetHomeControl."""

from __future__ import annotations

import argparse
import getpass
import json
import socket
import sys
from typing import Any

from client.mock_server import MockServer
from client.protocol import NetHomeConnection, ProtocolError, RemoteError


MENU = """
=== NetHomeControl ===
1. Danh sách nhà
2. Tạo nhà
3. Danh sách phòng
4. Tạo phòng
5. Quét thiết bị mới
6. Thêm thiết bị vào phòng
7. Danh sách thiết bị
8. Chi tiết thiết bị
9. Điều khiển thiết bị
10. Xóa thiết bị khỏi nhà
0. Thoát
"""


def _data_list(response: dict[str, Any], key: str) -> list[dict[str, Any]]:
    data = response.get("data", {})
    if isinstance(data, list):
        return [item for item in data if isinstance(item, dict)]
    if isinstance(data, dict):
        items = data.get(key, [])
        if isinstance(items, list):
            return [item for item in items if isinstance(item, dict)]
    return []


def _show_list(title: str, items: list[dict[str, Any]], id_key: str) -> None:
    print(f"\n{title} ({len(items)})")
    if not items:
        print("  Chưa có dữ liệu.")
        return
    for item in items:
        item_id = item.get(id_key, "?")
        name = item.get("name", "")
        device_type = item.get("type")
        online = item.get("online")
        suffix = f" | {device_type}" if device_type else ""
        if online is not None:
            suffix += " | online" if online else " | offline"
        print(f"  {item_id} | {name}{suffix}")


def _show_data(data: Any) -> None:
    print(json.dumps(data, ensure_ascii=False, indent=2))


def _ask_int(prompt: str, minimum: int, maximum: int, default: int | None = None) -> int:
    while True:
        suffix = f" [{default}]" if default is not None else ""
        raw = input(f"{prompt}{suffix}: ").strip()
        if not raw and default is not None:
            return default
        try:
            value = int(raw)
        except ValueError:
            print("Vui lòng nhập số nguyên.")
            continue
        if minimum <= value <= maximum:
            return value
        print(f"Giá trị phải từ {minimum} đến {maximum}.")


def _ask_on() -> bool:
    while True:
        answer = input("Bật thiết bị? (y/n): ").strip().lower()
        if answer in ("y", "yes", "c", "co"):
            return True
        if answer in ("n", "no", "k", "khong", "không"):
            return False
        print("Nhập y hoặc n.")


def _control_state(connection: NetHomeConnection, device_id: str) -> dict[str, Any] | None:
    detail = connection.request("DEVICE_DETAIL", device_id=device_id).get("data", {})
    if not isinstance(detail, dict):
        print("Server không trả chi tiết thiết bị hợp lệ.")
        return None
    if isinstance(detail.get("device"), dict):
        detail = detail["device"]
    device_type = detail.get("type")
    on = _ask_on()

    if device_type == "LIGHT":
        brightness = _ask_int("Độ sáng (0–100)", 0, 100, 80)
        color = input("Màu #RRGGBB [#FFD700]: ").strip() or "#FFD700"
        return {"on": on, "brightness": brightness, "color": color}
    if device_type == "FAN":
        speed = _ask_int("Tốc độ quạt (0–3)", 0, 3, 2 if on else 0) if on else 0
        return {"on": on, "speed": speed}
    if device_type == "AC":
        mode = input("Chế độ COOL, HEAT hoặc DRY [COOL]: ").strip().upper() or "COOL"
        if mode not in ("COOL", "HEAT", "DRY"):
            print("Chế độ không hợp lệ.")
            return None
        temp = _ask_int("Nhiệt độ (18–30°C)", 18, 30, 24)
        return {"on": on, "mode": mode, "temp_c": temp}

    print(f"Không nhận diện được loại thiết bị: {device_type!r}.")
    return None


def _run_command(connection: NetHomeConnection, choice: str, mock: bool = False) -> None:
    if choice == "1":
        response = connection.request("HOUSE_LIST")
        _show_list("Nhà", _data_list(response, "houses"), "house_id")
    elif choice == "2":
        name = input("Tên nhà: ").strip()
        address = input("Địa chỉ: ").strip()
        response = connection.request("HOUSE_CREATE", name=name, address=address)
        _show_data(response.get("data"))
    elif choice == "3":
        house_id = input("Mã nhà: ").strip()
        response = connection.request("ROOM_LIST", house_id=house_id)
        _show_list("Phòng", _data_list(response, "rooms"), "room_id")
    elif choice == "4":
        house_id = input("Mã nhà: ").strip()
        name = input("Tên phòng: ").strip()
        response = connection.request("ROOM_CREATE", house_id=house_id, name=name)
        _show_data(response.get("data"))
    elif choice == "5":
        password = "nethome_secret" if mock else getpass.getpass("Mật khẩu quét: ")
        timeout_ms = _ask_int("Thời gian chờ quét (ms)", 500, 10000, 3000)
        response = connection.request("SCAN_DEVICES", password=password, timeout_ms=timeout_ms)
        _show_list("Thiết bị mới", _data_list(response, "devices"), "device_id")
    elif choice == "6":
        room_id = input("Mã phòng: ").strip()
        device_id = input("Mã thiết bị: ").strip()
        name = input(f"Tên hiển thị [{device_id}]: ").strip() or device_id
        response = connection.request("DEVICE_ADD", room_id=room_id, device_id=device_id, name=name)
        _show_data(response.get("data"))
    elif choice == "7":
        room_id = input("Mã phòng (Enter để xem tất cả): ").strip()
        fields = {"room_id": room_id} if room_id else {}
        response = connection.request("DEVICE_LIST", **fields)
        _show_list("Thiết bị", _data_list(response, "devices"), "device_id")
    elif choice == "8":
        device_id = input("Mã thiết bị: ").strip()
        response = connection.request("DEVICE_DETAIL", device_id=device_id)
        _show_data(response.get("data"))
    elif choice == "9":
        device_id = input("Mã thiết bị: ").strip()
        state = _control_state(connection, device_id)
        if state is not None:
            response = connection.request("DEVICE_CONTROL", device_id=device_id, state=state)
            _show_data(response.get("data"))
    elif choice == "10":
        device_id = input("Mã thiết bị cần xóa: ").strip()
        response = connection.request("DEVICE_REMOVE", device_id=device_id)
        _show_data(response.get("data"))
    else:
        print("Lựa chọn không hợp lệ.")


def run_client(host: str, port: int, timeout: float, mock: bool = False) -> int:
    print(f"Đang kết nối đến {host}:{port} ...")
    try:
        with NetHomeConnection(host, port, timeout) as connection:
            print("Đã kết nối. Nhập lựa chọn trong menu.")
            while True:
                print(MENU)
                choice = input("Chọn chức năng: ").strip()
                if choice == "0":
                    print("Đã thoát client.")
                    return 0
                try:
                    _run_command(connection, choice, mock=mock)
                except RemoteError as exc:
                    print(f"Lỗi server [{exc.code}]: {exc.message}")
                except (socket.timeout, TimeoutError):
                    print("Hết thời gian chờ phản hồi từ server.")
                except ProtocolError as exc:
                    print(f"Lỗi giao thức: {exc}")
    except (OSError, ConnectionError) as exc:
        print(f"Không thể kết nối hoặc kết nối bị đóng: {exc}", file=sys.stderr)
        return 1
    except (EOFError, KeyboardInterrupt):
        print("\nĐã thoát client.")
        return 0


def main() -> int:
    parser = argparse.ArgumentParser(description="Client dòng lệnh NetHomeControl")
    parser.add_argument("--host", default="127.0.0.1", help="Địa chỉ server (mặc định: 127.0.0.1)")
    parser.add_argument("--port", type=int, default=50003, help="Cổng client-server (mặc định: 50003)")
    parser.add_argument("--timeout", type=float, default=8.0, help="Thời gian chờ phản hồi, giây (mặc định: 8)")
    parser.add_argument("--mock", action="store_true", help="Chạy với server giả lập cục bộ")
    args = parser.parse_args()

    if not 1 <= args.port <= 65535:
        parser.error("--port phải từ 1 đến 65535")
    if args.timeout <= 0:
        parser.error("--timeout phải lớn hơn 0")

    if args.mock:
        with MockServer() as mock_server:
            print(f"Mock server chạy tại 127.0.0.1:{mock_server.port}; mật khẩu quét: nethome_secret")
            return run_client("127.0.0.1", mock_server.port, args.timeout, mock=True)
    return run_client(args.host, args.port, args.timeout)


if __name__ == "__main__":
    raise SystemExit(main())
