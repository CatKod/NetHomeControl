"""TCP/NDJSON client transport for the NetHomeControl protocol."""

from __future__ import annotations

import json
import socket
import uuid
from typing import Any


class ProtocolError(Exception):
    """The server reply does not follow the documented protocol."""


class RemoteError(Exception):
    """An error returned by the server."""

    def __init__(self, code: str, message: str) -> None:
        super().__init__(message)
        self.code = code
        self.message = message


class NetHomeConnection:
    """A synchronous connection that sends and receives one JSON line at a time."""

    def __init__(self, host: str, port: int = 50003, timeout: float = 5.0) -> None:
        self.host = host
        self.port = port
        self.timeout = timeout
        self._socket: socket.socket | None = None
        self._reader: Any = None

    def connect(self) -> None:
        if self._socket is not None:
            return
        self._socket = socket.create_connection((self.host, self.port), timeout=self.timeout)
        self._socket.settimeout(self.timeout)
        self._reader = self._socket.makefile("r", encoding="utf-8", newline="\n")

    def close(self) -> None:
        if self._reader is not None:
            self._reader.close()
            self._reader = None
        if self._socket is not None:
            self._socket.close()
            self._socket = None

    def request(self, cmd: str, **fields: Any) -> dict[str, Any]:
        if self._socket is None or self._reader is None:
            raise ConnectionError("Chưa kết nối đến server.")

        req_id = f"client-{uuid.uuid4().hex[:12]}"
        request = {"cmd": cmd, "req_id": req_id, **fields}
        encoded = json.dumps(request, ensure_ascii=False, separators=(",", ":")) + "\n"
        self._socket.sendall(encoded.encode("utf-8"))

        line = self._reader.readline()
        if not line:
            raise ConnectionError("Server đã đóng kết nối.")

        try:
            response = json.loads(line)
        except json.JSONDecodeError as exc:
            raise ProtocolError("Server trả về JSON không hợp lệ.") from exc

        if not isinstance(response, dict):
            raise ProtocolError("Phản hồi phải là một đối tượng JSON.")
        expected_cmd = f"{cmd}_ACK"
        if response.get("cmd") != expected_cmd:
            raise ProtocolError(
                f"cmd phản hồi không khớp (mong đợi {expected_cmd!r}, "
                f"nhận {response.get('cmd')!r})."
            )
        if response.get("req_id") != req_id:
            raise ProtocolError(
                f"req_id phản hồi không khớp (mong đợi {req_id!r}, "
                f"nhận {response.get('req_id')!r})."
            )

        if response.get("ok") is False:
            error = response.get("error", "Yêu cầu thất bại.")
            if isinstance(error, dict):
                code = str(error.get("code", "SERVER_ERROR"))
                message = str(error.get("message", "Yêu cầu thất bại."))
            else:
                code = "SERVER_ERROR"
                message = str(error)
            raise RemoteError(code, message)

        return response

    def __enter__(self) -> "NetHomeConnection":
        self.connect()
        return self

    def __exit__(self, exc_type: Any, exc: Any, traceback: Any) -> None:
        self.close()
