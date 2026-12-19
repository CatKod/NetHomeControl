#include <WiFi.h>
#include <WiFiUdp.h>
#include <ArduinoJson.h>
#include "../common/nethome_config.h"

// Node 2: Quat dien (ESP32-S3 DevKitC-1 + MX1508 + Dong co DC mini 130)
// Dau noi: GPIO 4 -> MX1508 IN1 (PWM), GPIO 5 -> MX1508 IN2 (LOW), GND chung (xem docs/WIRING.md)

static const char* DEVICE_ID = "DEV-FAN-01";
static const char* DEVICE_TYPE = "FAN";
static const char* DEVICE_NAME = "Quat DC 3 toc do (HW)";
static const float POWER_MAX_W = 45.0f;

static const int PIN_IN1_PWM = 4;
static const int PIN_IN2_DIR = 5;
static const int PWM_FREQ_HZ = 20000;
static const int PWM_RES_BITS = 8;

WiFiUDP udp;
WiFiClient tcp;

String serverIp = SERVER_DEFAULT_IP;
uint16_t serverPort = SERVER_TCP_PORT;

bool stateOn = false;
int stateSpeed = 0; // 0..3

String tcpRxLine;
unsigned long lastHeartbeatMs = 0;
unsigned long lastReconnectMs = 0;

float calcPowerW() {
    if (!stateOn || stateSpeed <= 0) return 0.0f;
    if (stateSpeed == 1) return 15.0f;
    if (stateSpeed == 2) return 30.0f;
    return 45.0f;
}

void applyFanHardware() {
    digitalWrite(PIN_IN2_DIR, LOW);
    int duty = 0;
    if (stateOn) {
        if (stateSpeed == 1) duty = 115;      // ~45%
        else if (stateSpeed == 2) duty = 180; // ~70%
        else if (stateSpeed >= 3) duty = 255; // 100%
    }
    ledcWrite(PIN_IN1_PWM, duty);
}

void sendTcpJson(JsonDocument& doc) {
    if (!tcp.connected()) return;
    String out;
    serializeJson(doc, out);
    out += "\n";
    tcp.print(out);
}

void sendHello() {
    StaticJsonDocument<512> doc;
    doc["cmd"] = "HELLO";
    doc["device_id"] = DEVICE_ID;
    doc["type"] = DEVICE_TYPE;
    doc["name"] = DEVICE_NAME;
    doc["password"] = DEVICE_PASSWORD;
    doc["hw"] = true;
    doc["fw_version"] = "hw-1.0.0";
    doc["power_max_w"] = POWER_MAX_W;
    doc["power_w"] = calcPowerW();
    JsonObject st = doc.createNestedObject("state");
    st["on"] = stateOn;
    st["speed"] = stateSpeed;
    sendTcpJson(doc);
}

void sendHeartbeat() {
    StaticJsonDocument<384> doc;
    doc["cmd"] = "HEARTBEAT";
    doc["device_id"] = DEVICE_ID;
    doc["power_w"] = calcPowerW();
    doc["uptime_sec"] = millis() / 1000;
    JsonObject st = doc.createNestedObject("state");
    st["on"] = stateOn;
    st["speed"] = stateSpeed;
    sendTcpJson(doc);
}

void handleUdpDiscovery() {
    int pktSize = udp.parsePacket();
    if (pktSize <= 0) return;

    char buf[512];
    int len = udp.read(buf, sizeof(buf) - 1);
    if (len <= 0) return;
    buf[len] = '\0';

    StaticJsonDocument<512> req;
    if (deserializeJson(req, buf)) return;
    if (String(req["cmd"] | "") != "SCAN") return;
    if (String(req["password"] | "") != DEVICE_PASSWORD) return;

    if (req.containsKey("server_ip")) serverIp = String(req["server_ip"].as<const char*>());
    if (req.containsKey("server_tcp_port")) serverPort = req["server_tcp_port"].as<uint16_t>();

    StaticJsonDocument<512> reply;
    reply["cmd"] = "SCAN_REPLY";
    reply["req_id"] = req["req_id"] | "";
    reply["device_id"] = DEVICE_ID;
    reply["type"] = DEVICE_TYPE;
    reply["name"] = DEVICE_NAME;
    reply["hw"] = true;
    reply["fw_version"] = "hw-1.0.0";
    reply["power_max_w"] = POWER_MAX_W;
    reply["ip"] = WiFi.localIP().toString();
    JsonObject st = reply.createNestedObject("state");
    st["on"] = stateOn;
    st["speed"] = stateSpeed;

    String out;
    serializeJson(reply, out);
    out += "\n";
    udp.beginPacket(udp.remoteIP(), udp.remotePort());
    udp.print(out);
    udp.endPacket();
}

void handleServerLine(const String& line) {
    StaticJsonDocument<512> req;
    if (deserializeJson(req, line)) return;
    if (String(req["cmd"] | "") != "SET_STATE") return;

    JsonObject st = req["state"];
    if (!st.isNull()) {
        if (st.containsKey("on")) stateOn = st["on"].as<bool>();
        if (st.containsKey("speed")) stateSpeed = constrain(st["speed"].as<int>(), 0, 3);
        if (!stateOn) stateSpeed = 0;
        else if (stateSpeed == 0) stateSpeed = 1;
        applyFanHardware();
    }

    StaticJsonDocument<384> ack;
    ack["cmd"] = "STATE_ACK";
    ack["req_id"] = req["req_id"] | "";
    ack["device_id"] = DEVICE_ID;
    ack["ok"] = true;
    ack["power_w"] = calcPowerW();
    JsonObject ast = ack.createNestedObject("state");
    ast["on"] = stateOn;
    ast["speed"] = stateSpeed;
    sendTcpJson(ack);
}

void setup() {
    Serial.begin(115200);
    pinMode(PIN_IN2_DIR, OUTPUT);
    digitalWrite(PIN_IN2_DIR, LOW);
    ledcAttach(PIN_IN1_PWM, PWM_FREQ_HZ, PWM_RES_BITS);
    applyFanHardware();

    WiFi.mode(WIFI_STA);
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    Serial.print("Connecting WiFi");
    while (WiFi.status() != WL_CONNECTED) {
        delay(400);
        Serial.print(".");
    }
    Serial.printf("\n[FAN] IP: %s\n", WiFi.localIP().toString().c_str());
    udp.begin(DISCOVERY_UDP_PORT);
}

void loop() {
    handleUdpDiscovery();

    if (!tcp.connected()) {
        if (millis() - lastReconnectMs > 2500) {
            lastReconnectMs = millis();
            if (tcp.connect(serverIp.c_str(), serverPort)) {
                Serial.printf("[FAN] Connected Server %s:%d\n", serverIp.c_str(), serverPort);
                sendHello();
                lastHeartbeatMs = millis();
            }
        }
        return;
    }

    while (tcp.available()) {
        char c = (char)tcp.read();
        if (c == '\n') {
            tcpRxLine.trim();
            if (tcpRxLine.length() > 0) handleServerLine(tcpRxLine);
            tcpRxLine = "";
        } else if (c != '\r') {
            tcpRxLine += c;
        }
    }

    if (millis() - lastHeartbeatMs >= HEARTBEAT_INTERVAL_MS) {
        lastHeartbeatMs = millis();
        sendHeartbeat();
    }
}
