#include <WiFi.h>
#include <WiFiUdp.h>
#include <ArduinoJson.h>
#include "../common/nethome_config.h"

// Node 1: Dieu hoa (Guition JC-ESP32P4-M3-DEV + man 2.8" ST7701S MIPI-DSI)
// Wi-Fi chay qua ESP32-C6 tich hop (ESP-Hosted / Arduino-ESP32 v3.x cho ESP32-P4).
// Phan hien thi man hinh duoc tach rieng trong ham renderAcScreen(...) de ban gan thang
// vao template LVGL / ST7701S MIPI-DSI san co cua bo Guition.

static const char* DEVICE_ID = "DEV-AC-01";
static const char* DEVICE_TYPE = "AC";
static const char* DEVICE_NAME = "Dieu hoa Guition 2.8\" (HW)";
static const float POWER_MAX_W = 1200.0f;

WiFiUDP udp;
WiFiClient tcp;

String serverIp = SERVER_DEFAULT_IP;
uint16_t serverPort = SERVER_TCP_PORT;

bool stateOn = false;
String stateMode = "COOL"; // COOL | HEAT | DRY
int stateTempC = 25;       // 18..30

String tcpRxLine;
unsigned long lastHeartbeatMs = 0;
unsigned long lastReconnectMs = 0;

float calcPowerW() {
    if (!stateOn) return 0.0f;
    if (stateMode == "DRY") return 650.0f;
    if (stateMode == "HEAT") return 900.0f + (constrain(stateTempC, 18, 30) - 18) * 25.0f;
    return 800.0f + (30 - constrain(stateTempC, 18, 30)) * 30.0f;
}

// Gan truc tiep vao LVGL label/background tren man hinh 2.8" ST7701S:
//   OFF  -> nen xam (#2B2D30), hien "OFF"
//   COOL -> nen xanh duong (#0077CC), hien "<temp>°C - LAM MAT"
//   HEAT -> nen cam/do (#D94E1F), hien "<temp>°C - LAM NONG"
//   DRY  -> nen vang (#D4A017), hien "<temp>°C - HUT AM"
void renderAcScreen() {
    Serial.printf("[AC-UI] ON=%s | MODE=%s | TEMP=%dC | POWER=%.1fW | IP=%s | TCP=%s\n",
                  stateOn ? "true" : "false",
                  stateMode.c_str(),
                  stateTempC,
                  calcPowerW(),
                  WiFi.localIP().toString().c_str(),
                  tcp.connected() ? "ONLINE" : "OFFLINE");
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
    st["mode"] = stateMode;
    st["temp_c"] = stateTempC;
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
    st["mode"] = stateMode;
    st["temp_c"] = stateTempC;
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
    st["mode"] = stateMode;
    st["temp_c"] = stateTempC;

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
        if (st.containsKey("mode")) {
            String m = String(st["mode"].as<const char*>());
            m.toUpperCase();
            if (m == "COOL" || m == "HEAT" || m == "DRY") stateMode = m;
        }
        if (st.containsKey("temp_c")) {
            stateTempC = constrain(st["temp_c"].as<int>(), 18, 30);
        }
        renderAcScreen();
    }

    StaticJsonDocument<384> ack;
    ack["cmd"] = "STATE_ACK";
    ack["req_id"] = req["req_id"] | "";
    ack["device_id"] = DEVICE_ID;
    ack["ok"] = true;
    ack["power_w"] = calcPowerW();
    JsonObject ast = ack.createNestedObject("state");
    ast["on"] = stateOn;
    ast["mode"] = stateMode;
    ast["temp_c"] = stateTempC;
    sendTcpJson(ack);
}

void setup() {
    Serial.begin(115200);
    WiFi.mode(WIFI_STA);
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    Serial.print("Connecting WiFi");
    while (WiFi.status() != WL_CONNECTED) {
        delay(400);
        Serial.print(".");
    }
    Serial.printf("\n[AC] IP: %s\n", WiFi.localIP().toString().c_str());
    udp.begin(DISCOVERY_UDP_PORT);
    renderAcScreen();
}

void loop() {
    handleUdpDiscovery();

    if (!tcp.connected()) {
        if (millis() - lastReconnectMs > 2500) {
            lastReconnectMs = millis();
            if (tcp.connect(serverIp.c_str(), serverPort)) {
                Serial.printf("[AC] Connected Server %s:%d\n", serverIp.c_str(), serverPort);
                sendHello();
                renderAcScreen();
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
