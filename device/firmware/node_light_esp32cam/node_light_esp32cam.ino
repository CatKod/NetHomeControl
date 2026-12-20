#include <Adafruit_NeoPixel.h>
#include "../common/nethome_config.h"
#include "../common/nethome_protocol.h"

// ============================================================================
// Node 3: Bong den (ESP32-CAM + Vong LED RGB WS2812B 12 bong)
// Dau noi: 5V -> 5V, GND -> GND, DIN -> GPIO 13 (docs/WIRING.md)
// Thu vien can cai: ArduinoJson, Adafruit NeoPixel
// ============================================================================

static const int LED_PIN = 13;
static const int LED_COUNT = 12;
// Gioi han do sang phan cung toi da 60% de an toan dong USB may tinh
static const float HW_BRIGHTNESS_CAP = 0.60f;
static const float LIGHT_MAX_W = 12.0f;

Adafruit_NeoPixel strip(LED_COUNT, LED_PIN, NEO_GRB + NEO_KHZ800);

bool stateOn = false;
int stateBrightness = 80;
String stateColor = "#FFD700";

static bool isValidHexColor(const String& c) {
    if (c.length() != 7 || c[0] != '#') return false;
    for (int i = 1; i < 7; i++) {
        if (!isxdigit(static_cast<unsigned char>(c[i]))) return false;
    }
    return true;
}

float calcLightPowerW() {
    if (!stateOn) return 0.0f;
    return LIGHT_MAX_W * (constrain(stateBrightness, 0, 100) / 100.0f);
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

    uint8_t scaled = static_cast<uint8_t>(map(stateBrightness, 0, 100, 0, 255) * HW_BRIGHTNESS_CAP);
    strip.setBrightness(scaled);
    for (int i = 0; i < LED_COUNT; i++) {
        strip.setPixelColor(i, strip.Color(r, g, b));
    }
    strip.show();
}

void fillLightState(JsonObject& st) {
    st["on"] = stateOn;
    st["brightness"] = stateBrightness;
    st["color"] = stateColor;
}

bool applyLightState(JsonObjectConst incoming, String& outError) {
    bool nextOn = incoming.containsKey("on") ? incoming["on"].as<bool>() : stateOn;
    int nextBrightness = incoming.containsKey("brightness") ? incoming["brightness"].as<int>() : stateBrightness;
    String nextColor = incoming.containsKey("color")
        ? String(incoming["color"].as<const char*>())
        : stateColor;
    nextColor.trim();
    nextColor.toUpperCase();

    if (nextBrightness < 0 || nextBrightness > 100) {
        outError = "Do sang phai nam trong khoang 0-100%.";
        return false;
    }
    if (!isValidHexColor(nextColor)) {
        outError = "Ma mau phai theo dinh dang #RRGGBB.";
        return false;
    }
    if (nextBrightness == 0) {
        nextOn = false;
    }

    stateOn = nextOn;
    stateBrightness = nextBrightness;
    stateColor = nextColor;
    applyLightHardware();
    return true;
}

NetHomeDeviceAgent node({
    "DEV-LIGHT-01",
    "LIGHT",
    "Den LED WS2812B (HW)",
    "hw-1.0.0",
    LIGHT_MAX_W,
    fillLightState,
    applyLightState,
    calcLightPowerW
});

void setup() {
    Serial.begin(115200);
    strip.begin();
    applyLightHardware();
    node.begin();
}

void loop() {
    node.loop();
}
