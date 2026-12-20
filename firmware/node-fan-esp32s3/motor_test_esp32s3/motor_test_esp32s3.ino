// Test nhanh dong co DC 130 + mach cau H MX1508 tren ESP32-S3 DevKitC-1
// Khong can Wi-Fi, khong can thu vien ngoai.
// Dau noi (theo docs/WIRING.md):
//   ESP32-S3 GPIO 4  -> MX1508 IN1 (PWM toc do gio)
//   ESP32-S3 GPIO 5  -> MX1508 IN2 (giu LOW)
//   ESP32-S3 GND     -> MX1508 GND (chung mass voi nguon 5V)
//   MX1508 MOTOR-A   -> 2 day dong co DC 130
//
// Mo Serial Monitor (115200 baud):
//   - Mac dinh tu dong chay vong lap cap 0 -> 1 -> 2 -> 3 (moi cap 3 giay)
//   - Go '0', '1', '2', '3' de chon thu cong tung cap toc do
//   - Go 'a' de bat lai che do tu dong

static const int PIN_IN1_PWM  = 4;
static const int PIN_IN2_DIR  = 5;
static const int PWM_FREQ_HZ  = 2000;
static const int PWM_RES_BITS = 8;

static const int PIN_ONBOARD_RGB_PRIMARY = 48;
static const int PIN_ONBOARD_RGB_ALT     = 38;

bool autoCycle = true;
int currentSpeed = 0;
int lastAppliedDuty = 0;
unsigned long lastStepMs = 0;

void updateFanRgbLed(int speed) {
    switch (speed) {
        case 1:  rgbLedWrite(PIN_ONBOARD_RGB_PRIMARY, 0, 50, 0);  rgbLedWrite(PIN_ONBOARD_RGB_ALT, 0, 50, 0);  break; // Xanh la
        case 2:  rgbLedWrite(PIN_ONBOARD_RGB_PRIMARY, 0, 30, 65); rgbLedWrite(PIN_ONBOARD_RGB_ALT, 0, 30, 65); break; // Xanh duong
        case 3:  rgbLedWrite(PIN_ONBOARD_RGB_PRIMARY, 55, 0, 65); rgbLedWrite(PIN_ONBOARD_RGB_ALT, 55, 0, 65); break; // Tim
        default: rgbLedWrite(PIN_ONBOARD_RGB_PRIMARY, 45, 0, 0);  rgbLedWrite(PIN_ONBOARD_RGB_ALT, 45, 0, 0);  break; // Do
    }
}

void setFanSpeed(int speed) {
    currentSpeed = constrain(speed, 0, 3);
    digitalWrite(PIN_IN2_DIR, LOW);

    int duty = 0;
    const char* label = "TAT (0%) - LED DO";
    if (currentSpeed == 1) { duty = 155; label = "CAP 1 - GIO NHE (~61%) - LED XANH LA"; }
    else if (currentSpeed == 2) { duty = 200; label = "CAP 2 - GIO VUA (~78%) - LED XANH DUONG"; }
    else if (currentSpeed == 3) { duty = 255; label = "CAP 3 - GIO MANH (100%) - LED TIM"; }

    if (lastAppliedDuty == 0 && currentSpeed == 1) {
        ledcWrite(PIN_IN1_PWM, 230);
        delay(120);
    }

    ledcWrite(PIN_IN1_PWM, duty);
    lastAppliedDuty = duty;
    updateFanRgbLed(currentSpeed);
    Serial.printf("[MOTOR TEST] Speed=%d | %s | PWM=%d/255\n", currentSpeed, label, duty);
}

void setup() {
    Serial.begin(115200);
    delay(800);

    pinMode(PIN_IN2_DIR, OUTPUT);
    digitalWrite(PIN_IN2_DIR, LOW);
    ledcAttach(PIN_IN1_PWM, PWM_FREQ_HZ, PWM_RES_BITS);

    Serial.println("============================================");
    Serial.println("  ESP32-S3 + MX1508 + DC 130 Motor Test");
    Serial.println("  Go 0/1/2/3 de chon cap | Go 'a' de auto");
    Serial.println("============================================");
    setFanSpeed(0);
    lastStepMs = millis();
}

void loop() {
    while (Serial.available()) {
        char c = (char)Serial.read();
        if (c >= '0' && c <= '3') {
            autoCycle = false;
            setFanSpeed(c - '0');
        } else if (c == 'a' || c == 'A') {
            autoCycle = true;
            lastStepMs = millis();
            Serial.println("[MOTOR TEST] Da bat lai che do tu dong 0 -> 1 -> 2 -> 3");
        }
    }

    if (autoCycle && millis() - lastStepMs >= 3000) {
        lastStepMs = millis();
        setFanSpeed((currentSpeed + 1) % 4);
    }
}
