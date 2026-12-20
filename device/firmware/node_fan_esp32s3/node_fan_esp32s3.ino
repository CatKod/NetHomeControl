#include "../common/nethome_config.h"
#include "../common/nethome_protocol.h"

// ============================================================================
// Node 2: Quat dien (ESP32-S3 DevKitC-1 + MX1508 + Dong co DC mini 130)
// Dau noi: GPIO 4 -> MX1508 IN1 (PWM), GPIO 5 -> MX1508 IN2 (LOW), GND chung
// Thu vien can cai: ArduinoJson
// ============================================================================

static const int PIN_IN1_PWM = 4;
static const int PIN_IN2_DIR = 5;
static const int PWM_FREQ_HZ = 20000;
static const int PWM_RES_BITS = 8;
static const float FAN_MAX_W = 45.0f;

bool stateOn = false;
int stateSpeed = 0; // 0..3

float calcFanPowerW() {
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

void fillFanState(JsonObject& st) {
    st["on"] = stateOn;
    st["speed"] = stateSpeed;
}

bool applyFanState(JsonObjectConst incoming, String& outError) {
    bool nextOn = incoming.containsKey("on") ? incoming["on"].as<bool>() : stateOn;
    int nextSpeed = incoming.containsKey("speed")
        ? incoming["speed"].as<int>()
        : (nextOn ? (stateSpeed > 0 ? stateSpeed : 1) : 0);

    if (nextSpeed < 0 || nextSpeed > 3) {
        outError = "Toc do quat phai tu 0 den 3.";
        return false;
    }

    if (!nextOn) {
        nextSpeed = 0;
    } else if (nextSpeed == 0) {
        nextSpeed = 1;
    }

    stateOn = nextSpeed > 0;
    stateSpeed = nextSpeed;
    applyFanHardware();
    return true;
}

NetHomeDeviceAgent node({
    "DEV-FAN-01",
    "FAN",
    "Quat DC 3 toc do (HW)",
    "hw-1.0.0",
    FAN_MAX_W,
    fillFanState,
    applyFanState,
    calcFanPowerW
});

void setup() {
    Serial.begin(115200);
    pinMode(PIN_IN2_DIR, OUTPUT);
    digitalWrite(PIN_IN2_DIR, LOW);
    ledcAttach(PIN_IN1_PWM, PWM_FREQ_HZ, PWM_RES_BITS);
    applyFanHardware();
    node.begin();
}

void loop() {
    node.loop();
}
