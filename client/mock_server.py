"""Small in-process TCP server for trying the CLI before the real server is ready."""

from __future__ import annotations

import json
import re
import socket
import threading
from typing import Any


class MockServer:
    """Implements the documented client commands over a local TCP socket."""

    def __init__(self, password: str = "nethome_secret") -> None:
        self.password = password
        self.houses: list[dict[str, Any]] = []
        self.rooms: list[dict[str, Any]] = []
        self.devices: dict[str, dict[str, Any]] = {
            "DEV-LIGHT-01": {
                "device_id": "DEV-LIGHT-01",
                "type": "LIGHT",
                "name": "Den LED RGB",
                "ip": "192.168.1.51",
                "online": True,
                "power_max_w": 12.0,
                "power_w": 0.0,
                "state": {"on": False, "brightness": 80, "color": "#FFD700"},
                "room_id": None,
            },
            "DEV-FAN-01": {
                "device_id": "DEV-FAN-01",
                "type": "FAN",
                "name": "Quat DC Mini",
                "ip": "192.168.1.52",
                "online": True,
                "power_max_w": 45.0,
                "power_w": 0.0,
                "state": {"on": False, "speed": 0},
                "room_id": None,
            },
            "DEV-AC-01": {
                "device_id": "DEV-AC-01",
                "type": "AC",
                "name": "Dieu hoa phong khach",
                "ip": "192.168.1.53",
                "online": True,
                "power_max_w": 1200.0,
                "power_w": 0.0,
                "state": {"on": False, "mode": "COOL", "temp_c": 24},
                "room_id": None,
            },
        }
        self._listener: socket.socket | None = None
        self._thread: threading.Thread | None = None
        self._stopping = threading.Event()
        self.port = 0

    def start(self) -> int:
        self._listener = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
        self._listener.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        self._listener.bind(("127.0.0.1", 0))
        self._listener.listen()
        self._listener.settimeout(0.5)
        self.port = self._listener.getsockname()[1]
        self._thread = threading.Thread(target=self._serve, name="nethome-mock", daemon=True)
        self._thread.start()
        return self.port

    def close(self) -> None:
        self._stopping.set()
        if self._listener is not None:
            self._listener.close()
            self._listener = None
        if self._thread is not None:
            self._thread.join(timeout=1.0)

    def _serve(self) -> None:
        assert self._listener is not None
        while not self._stopping.is_set():
            try:
                connection, _ = self._listener.accept()
            except socket.timeout:
                continue
            except OSError:
                return
            with connection:
                reader = connection.makefile("rb")
                try:
                    while not self._stopping.is_set():
                        line = reader.readline()
                        if not line:
                            break
                        response = self._handle_line(line)
                        connection.sendall(
                            (json.dumps(response, ensure_ascii=False, separators=(",", ":")) + "\n").encode("utf-8")
                        )
                finally:
                    reader.close()

    def _handle_line(self, line: bytes) -> dict[str, Any]:
        try:
            request = json.loads(line.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError):
            return {
                "cmd": "ERROR_ACK",
                "req_id": "",
                "ok": False,
                "error": {"code": "INVALID_REQUEST", "message": "JSON khong hop le."},
            }
        if not isinstance(request, dict):
            request = {}

        cmd = str(request.get("cmd", ""))
        req_id = str(request.get("req_id", ""))
        try:
            data = self._dispatch(cmd, request)
            return {"cmd": f"{cmd}_ACK", "req_id": req_id, "ok": True, "data": data}
        except ValueError as exc:
            code, message = str(exc).split("|", 1)
            return {
                "cmd": f"{cmd or 'ERROR'}_ACK",
                "req_id": req_id,
                "ok": False,
                "error": {"code": code, "message": message},
            }

    def _dispatch(self, cmd: str, request: dict[str, Any]) -> Any:
        if cmd == "HOUSE_LIST":
            return {"houses": self.houses}
        if cmd == "HOUSE_CREATE":
            name = str(request.get("name", "")).strip()
            if not name:
                raise ValueError("INVALID_REQUEST|Tên nhà không được để trống.")
            house = {
                "house_id": f"HOUSE-{len(self.houses) + 1:03d}",
                "name": name,
                "address": str(request.get("address", "")).strip(),
            }
            self.houses.append(house)
            return house
        if cmd == "ROOM_LIST":
            house_id = str(request.get("house_id", ""))
            return {"rooms": [room for room in self.rooms if room["house_id"] == house_id]}
        if cmd == "ROOM_CREATE":
            house_id = str(request.get("house_id", ""))
            if not any(house["house_id"] == house_id for house in self.houses):
                raise ValueError("NOT_FOUND|Không tìm thấy nhà.")
            name = str(request.get("name", "")).strip()
            if not name:
                raise ValueError("INVALID_REQUEST|Tên phòng không được để trống.")
            room = {
                "room_id": f"ROOM-{len(self.rooms) + 1:03d}",
                "house_id": house_id,
                "name": name,
            }
            self.rooms.append(room)
            return room
        if cmd == "SCAN_DEVICES":
            if request.get("password") != self.password:
                raise ValueError("INVALID_REQUEST|Mật khẩu quét không đúng.")
            devices = [
                {key: value for key, value in device.items() if key != "room_id"}
                | {"is_new": True}
                for device in self.devices.values()
                if device["room_id"] is None
            ]
            return {"devices": devices}
        if cmd == "DEVICE_ADD":
            room_id = str(request.get("room_id", ""))
            device_id = str(request.get("device_id", ""))
            if not any(room["room_id"] == room_id for room in self.rooms):
                raise ValueError("NOT_FOUND|Không tìm thấy phòng.")
            device = self.devices.get(device_id)
            if device is None:
                raise ValueError("NOT_FOUND|Không tìm thấy thiết bị.")
            device["room_id"] = room_id
            if str(request.get("name", "")).strip():
                device["name"] = str(request["name"]).strip()
            return {key: value for key, value in device.items() if key != "room_id"}
        if cmd == "DEVICE_REMOVE":
            device = self._get_device(str(request.get("device_id", "")))
            device["room_id"] = None
            return {"device_id": device["device_id"], "removed": True}
        if cmd == "DEVICE_LIST":
            room_id = str(request.get("room_id", ""))
            devices = [
                {key: value for key, value in device.items() if key != "room_id"}
                for device in self.devices.values()
                if device["room_id"] is not None and (not room_id or device["room_id"] == room_id)
            ]
            return {"devices": devices}
        if cmd == "DEVICE_DETAIL":
            device = self._get_device(str(request.get("device_id", "")), require_added=True)
            result = {key: value for key, value in device.items() if key != "room_id"}
            result["runtime_hours"] = {"today": 1.2, "this_month": 16.4, "this_year": 82.7}
            return result
        if cmd == "DEVICE_CONTROL":
            device = self._get_device(str(request.get("device_id", "")), require_added=True)
            if not device["online"]:
                raise ValueError("DEVICE_OFFLINE|Thiết bị đang offline.")
            state = request.get("state")
            if not isinstance(state, dict):
                raise ValueError("INVALID_STATE|state phải là một đối tượng JSON.")
            device["state"] = self._validated_state(device["type"], state)
            device["power_w"] = self._power(device["type"], device["state"])
            return {"power_w": device["power_w"], "state": device["state"]}

        raise ValueError("INVALID_REQUEST|Lệnh không được hỗ trợ.")

    def _get_device(self, device_id: str, require_added: bool = False) -> dict[str, Any]:
        device = self.devices.get(device_id)
        if device is None or (require_added and device["room_id"] is None):
            raise ValueError("NOT_FOUND|Không tìm thấy thiết bị đã thêm.")
        return device

    @staticmethod
    def _validated_state(device_type: str, state: dict[str, Any]) -> dict[str, Any]:
        on = state.get("on")
        if not isinstance(on, bool):
            raise ValueError("INVALID_STATE|on phải là true hoặc false.")
        if device_type == "LIGHT":
            brightness = state.get("brightness")
            color = state.get("color")
            if not isinstance(brightness, int) or isinstance(brightness, bool) or not 0 <= brightness <= 100:
                raise ValueError("INVALID_STATE|brightness phải nằm trong khoảng 0–100.")
            if not isinstance(color, str) or re.fullmatch(r"#[0-9A-Fa-f]{6}", color) is None:
                raise ValueError("INVALID_STATE|color phải có dạng #RRGGBB.")
            return {"on": on, "brightness": brightness, "color": color.upper()}
        if device_type == "FAN":
            speed = state.get("speed")
            if not isinstance(speed, int) or isinstance(speed, bool) or speed not in (0, 1, 2, 3):
                raise ValueError("INVALID_STATE|speed phải là 0, 1, 2 hoặc 3.")
            return {"on": on, "speed": speed}
        if device_type == "AC":
            mode = state.get("mode")
            temp = state.get("temp_c")
            if mode not in ("COOL", "HEAT", "DRY"):
                raise ValueError("INVALID_STATE|mode phải là COOL, HEAT hoặc DRY.")
            if not isinstance(temp, int) or isinstance(temp, bool) or not 18 <= temp <= 30:
                raise ValueError("INVALID_STATE|temp_c phải nằm trong khoảng 18–30.")
            return {"on": on, "mode": mode, "temp_c": temp}
        raise ValueError("INVALID_STATE|Loại thiết bị không được hỗ trợ.")

    @staticmethod
    def _power(device_type: str, state: dict[str, Any]) -> float:
        if not state["on"]:
            return 0.0
        if device_type == "LIGHT":
            return round(12.0 * state["brightness"] / 100.0, 2)
        if device_type == "FAN":
            return float((0, 15, 30, 45)[state["speed"]])
        if state["mode"] == "DRY":
            return 650.0
        if state["mode"] == "COOL":
            return float(800 + (30 - state["temp_c"]) * 30)
        return float(900 + (state["temp_c"] - 18) * 25)

    def __enter__(self) -> "MockServer":
        self.start()
        return self

    def __exit__(self, exc_type: Any, exc: Any, traceback: Any) -> None:
        self.close()
