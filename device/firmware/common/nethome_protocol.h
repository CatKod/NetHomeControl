#pragma once

#include <WiFi.h>
#include <WiFiUdp.h>
#include <ArduinoJson.h>
#include "nethome_config.h"

// ============================================================================
// Thu vien giao thuc NDJSON dung chung cho cac node ESP32 (LIGHT / FAN / AC).
// Dam bao xu ly:
//   1) UDP Discovery (50000) + xac thuc mat khau -> SCAN_REPLY
//   2) TCP Persistent Session (50001) -> HELLO / HELLO_ACK / HEARTBEAT
//   3) Tach dong NDJSON (\n), goi callback SET_STATE va gui STATE_ACK theo req_id
// ============================================================================

typedef void (*FillStateFn)(JsonObject& stateObj);
typedef bool (*ApplyStateFn)(JsonObjectConst incomingState, String& outError);
typedef float (*CalcPowerFn)();

struct NetHomeNodeInfo {
    const char* deviceId;
    const char* deviceType;
    const char* deviceName;
    const char* fwVersion;
    float powerMaxW;
    FillStateFn fillState;
    ApplyStateFn applyState;
    CalcPowerFn calcPower;
};

class NetHomeDeviceAgent {
public:
    explicit NetHomeDeviceAgent(const NetHomeNodeInfo& info)
        : _info(info), _serverIp(SERVER_DEFAULT_IP), _serverPort(SERVER_TCP_PORT) {}

    void begin() {
        WiFi.mode(WIFI_STA);
        WiFi.begin(WIFI_SSID, WIFI_PASS);
        Serial.printf("[%s] Dang ket noi Wi-Fi '%s'", _info.deviceType, WIFI_SSID);
        while (WiFi.status() != WL_CONNECTED) {
            delay(400);
            Serial.print(".");
        }
        Serial.printf("\n[%s] Da co IP LAN: %s\n", _info.deviceType, WiFi.localIP().toString().c_str());

        _udp.begin(DISCOVERY_UDP_PORT);
        // Dang ky multicast 239.255.50.50:50000 neu mang ho tro (du phong cho broadcast)
        _udp.beginMulticast(DISCOVERY_MCAST_IP, DISCOVERY_UDP_PORT);
    }

    void loop() {
        handleUdpDiscovery();

        if (WiFi.status() != WL_CONNECTED) {
            _authenticated = false;
            return;
        }

        if (!_tcp.connected()) {
            _authenticated = false;
            if (millis() - _lastReconnectMs >= RECONNECT_INTERVAL_MS) {
                _lastReconnectMs = millis();
                if (_tcp.connect(_serverIp.c_str(), _serverPort)) {
                    _tcp.setNoDelay(true);
                    _rxLine = "";
                    Serial.printf("[%s] Da mo TCP toi Server %s:%u\n",
                                  _info.deviceType, _serverIp.c_str(), _serverPort);
                    sendHello();
                    _lastHeartbeatMs = millis();
                }
            }
            return;
        }

        while (_tcp.available()) {
            char c = static_cast<char>(_tcp.read());
            if (c == '\n') {
                _rxLine.trim();
                if (_rxLine.length() > 0) {
                    handleServerLine(_rxLine);
                }
                _rxLine = "";
            } else if (c != '\r') {
                if (_rxLine.length() < MAX_NDJSON_LINE_BYTES) {
                    _rxLine += c;
                } else {
                    _rxLine = "";
                }
            }
        }

        if (_authenticated && (millis() - _lastHeartbeatMs >= HEARTBEAT_INTERVAL_MS)) {
            _lastHeartbeatMs = millis();
            sendHeartbeat();
        }
    }

    bool isOnline() const {
        return _tcp.connected() && _authenticated;
    }

private:
    NetHomeNodeInfo _info;
    WiFiUDP _udp;
    WiFiClient _tcp;
    String _serverIp;
    uint16_t _serverPort;
    String _rxLine;
    bool _authenticated = false;
    unsigned long _lastHeartbeatMs = 0;
    unsigned long _lastReconnectMs = 0;

    void sendTcpDoc(JsonDocument& doc) {
        if (!_tcp.connected()) return;
        String out;
        serializeJson(doc, out);
        out += '\n';
        _tcp.print(out);
    }

    void sendHello() {
        StaticJsonDocument<512> doc;
        doc["cmd"] = "HELLO";
        doc["device_id"] = _info.deviceId;
        doc["type"] = _info.deviceType;
        doc["name"] = _info.deviceName;
        doc["password"] = DEVICE_PASSWORD;
        doc["hw"] = true;
        doc["fw_version"] = _info.fwVersion;
        doc["power_max_w"] = _info.powerMaxW;
        doc["power_w"] = _info.calcPower();
        JsonObject st = doc.createNestedObject("state");
        _info.fillState(st);
        sendTcpDoc(doc);
    }

    void sendHeartbeat() {
        StaticJsonDocument<384> doc;
        doc["cmd"] = "HEARTBEAT";
        doc["device_id"] = _info.deviceId;
        doc["power_w"] = _info.calcPower();
        doc["uptime_sec"] = millis() / 1000;
        JsonObject st = doc.createNestedObject("state");
        _info.fillState(st);
        sendTcpDoc(doc);
    }

    void handleUdpDiscovery() {
        int pktSize = _udp.parsePacket();
        if (pktSize <= 0) return;

        char buf[512];
        int len = _udp.read(buf, sizeof(buf) - 1);
        if (len <= 0) return;
        buf[len] = '\0';

        StaticJsonDocument<512> req;
        if (deserializeJson(req, buf)) return;

        String cmd = String(req["cmd"] | "");
        cmd.toUpperCase();
        if (cmd != "SCAN") return;

        // Xac thuc mat khau: sai mat khau -> im lang bo qua
        if (String(req["password"] | "") != DEVICE_PASSWORD) {
            return;
        }

        if (req.containsKey("server_ip")) {
            const char* sip = req["server_ip"];
            if (sip && strlen(sip) > 0 && _serverIp != sip) {
                _serverIp = String(sip);
                if (_tcp.connected()) _tcp.stop();
            }
        }
        if (req.containsKey("server_tcp_port")) {
            uint16_t sp = req["server_tcp_port"].as<uint16_t>();
            if (sp > 0 && _serverPort != sp) {
                _serverPort = sp;
                if (_tcp.connected()) _tcp.stop();
            }
        }

        StaticJsonDocument<512> reply;
        reply["cmd"] = "SCAN_REPLY";
        reply["req_id"] = req["req_id"] | "";
        reply["device_id"] = _info.deviceId;
        reply["type"] = _info.deviceType;
        reply["name"] = _info.deviceName;
        reply["hw"] = true;
        reply["fw_version"] = _info.fwVersion;
        reply["power_max_w"] = _info.powerMaxW;
        reply["ip"] = WiFi.localIP().toString();
        JsonObject st = reply.createNestedObject("state");
        _info.fillState(st);

        String out;
        serializeJson(reply, out);
        out += '\n';
        _udp.beginPacket(_udp.remoteIP(), _udp.remotePort());
        _udp.print(out);
        _udp.endPacket();
    }

    void handleServerLine(const String& line) {
        StaticJsonDocument<512> req;
        if (deserializeJson(req, line)) return;

        String cmd = String(req["cmd"] | "");
        cmd.toUpperCase();

        if (cmd == "HELLO_ACK") {
            bool ok = req["ok"] | false;
            if (ok) {
                _authenticated = true;
                Serial.printf("[%s] HELLO_ACK OK (online)\n", _info.deviceType);
            } else {
                _authenticated = false;
                Serial.printf("[%s] HELLO_ACK bi tu choi: %s\n",
                              _info.deviceType, req["error"] | "Unknown error");
                _tcp.stop();
            }
            return;
        }

        if (cmd == "SET_STATE") {
            String reqId = String(req["req_id"] | "");
            JsonObjectConst incoming = req["state"].as<JsonObjectConst>();
            String errMsg;
            bool ok = false;

            if (incoming.isNull()) {
                errMsg = "Thieu truong state.";
            } else {
                ok = _info.applyState(incoming, errMsg);
            }

            StaticJsonDocument<384> ack;
            ack["cmd"] = "STATE_ACK";
            ack["req_id"] = reqId;
            ack["device_id"] = _info.deviceId;
            ack["ok"] = ok;
            if (!ok) ack["error"] = errMsg;
            ack["power_w"] = _info.calcPower();
            JsonObject ast = ack.createNestedObject("state");
            _info.fillState(ast);
            sendTcpDoc(ack);
        }
    }
};
