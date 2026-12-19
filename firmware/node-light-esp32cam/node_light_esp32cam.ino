#include <WiFi.h>
#include <WiFiUdp.h>
#include <ArduinoJson.h>
#include <Adafruit_NeoPixel.h>
#include "../common/nethome_config.h"

// Node 3: Bong den (ESP32-CAM + Vong LED WS2812B 12 bong)
// Dau noi: 5V -> 5V, GND -> GND, DIN -> GPIO 13 (xem docs/WIRING.md)

static const char* DEVICE_ID = "DEV-LIGHT-01";
static const char* DEVICE_TYPE = "LIGHT";
static const char* DEVICE_NAME = "Den LED WS2812B (HW)";
static const float POWER_MAX_W = 12.0f;

static const int LED_PIN = 13;
static const int LED_COUNT = 12;
// Gioi han do sang phan cung toi da 60% de an toan dong USB may tinh
static const float HW_BRIGHTNESS_CAP = 0.60f;

Adafruit_NeoPixel strip(LED_COUNT, LED_PIN, NEO_GRB + NEO_KHZ800);
WiFiUDP udp;
WiFiClient tcp;

String serverIp = SERVER_DEFAULT_IP;
uint16_t serverPort = SERVER_TCP_PORT;

bool stateOn = false;
int stateBrightness = 80;
String stateColor = "#FFD700";

String tcpRxLine;
unsigned long lastHeartbeatMs = 0;
unsigned long lastReconnectMs = 0;

float calcPowerW() {
    if (!stateOn) return 0.0f;
    return POWER_MAX_W * (constrain(stateBrightness, 0, 100) / 100.0f);
}

void applyLightHardware() {
    if (!stateOn || stateBrightness <= 0) {
        strip.clear();
        strip.show();
        return;
    }

    long rgb = strtol(stateColor.c_str() + 1, nullptr, 16);
    uint8_t r = (rgb >> 16) & 0xFF;
    uint8_t g = (rgb >> 8) & 0xFF;
    uint8_t b = rgb & 0xFF;

    uint8_t scaled = (uint8_t)(map(constrain(stateBrightness, 0, 100), 0, 100, 0, 255) * HW_BRIGHTNESS_CAP);
    strip.setBrightness(scaled);
    for (int i = 0; i < LED_COUNT; i++) {
        strip.setPixelColor(i, strip.Color(r, g, b));
    }
    strip.show();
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
    st["brightness"] = stateBrightness;
    st["color"] = stateColor;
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
    st["brightness"] = stateBrightness;
    st["color"] = stateColor;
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
    if (String(req["password"] | "") != DEVICE_PASSWORD) return; // Sai mat khau -> im lang bo qua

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
    st["brightness"] = stateBrightness;
    st["color"] = stateColor;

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
        if (st.containsKey("brightness")) stateBrightness = constrain(st["brightness"].as<int>(), 0, 100);
        if (st.containsKey("color")) stateColor = String(st["color"].as<const char*>());
        applyLightHardware();
    }

    StaticJsonDocument<384> ack;
    ack["cmd"] = "STATE_ACK";
    ack["req_id"] = req["req_id"] | "";
    ack["device_id"] = DEVICE_ID;
    ack["ok"] = true;
    ack["power_w"] = calcPowerW();
    JsonObject ast = ack.createNestedObject("state");
    ast["on"] = stateOn;
    ast["brightness"] = stateBrightness;
    ast["color"] = stateColor;
    sendTcpJson(ack);
}

void setup() {
    Serial.begin(115200);
    strip.begin();
    applyLightHardware();

    WiFi.mode(WIFI_STA);
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    Serial.print("Connecting WiFi");
    while (WiFi.status() != WL_CONNECTED) {
        delay(400);
        Serial.print(".");
    }
    Serial.printf("\n[LIGHT] IP: %s\n", WiFi.localIP().toString().c_str());
    udp.begin(DISCOVERY_UDP_PORT);
}

void loop() {
    handleUdpDiscovery();

    if (!tcp.connected()) {
        if (millis() - lastReconnectMs > 2500) {
            lastReconnectMs = millis();
            if (tcp.connect(serverIp.c_str(), serverPort)) {
                Serial.printf("[LIGHT] Connected Server %s:%d\n", serverIp.c_str(), serverPort);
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
