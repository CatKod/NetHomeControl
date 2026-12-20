#include "../common/nethome_config.h"
#include "../common/nethome_protocol.h"

// ============================================================================
// Node 1: Dieu hoa (Guition JC-ESP32P4-M3-DEV + man 2.8" ST7701S MIPI-DSI)
// Wi-Fi qua ESP32-C6 tich hop (ESP-Hosted / Arduino-ESP32 v3.x).
// Bo comment #define USE_LVGL_UI khi tich hop voi template LVGL ST7701S san co
// cua bo Guition de hien thi giao dien mau truc tiep len man hinh 2.8".
// ============================================================================

// #define USE_LVGL_UI

#ifdef USE_LVGL_UI
#include <lvgl.h>
static lv_obj_t* uiScreen = nullptr;
static lv_obj_t* lblTitle = nullptr;
static lv_obj_t* lblTemp = nullptr;
static lv_obj_t* lblMode = nullptr;
static lv_obj_t* lblFooter = nullptr;
#endif

static const float AC_MAX_W = 1200.0f;

bool stateOn = false;
String stateMode = "COOL"; // COOL | HEAT | DRY
int stateTempC = 25;       // 18..30

extern NetHomeDeviceAgent node;

float calcAcPowerW() {
    if (!stateOn) return 0.0f;
    if (stateMode == "DRY") return 650.0f;
    if (stateMode == "HEAT") return 900.0f + (constrain(stateTempC, 18, 30) - 18) * 25.0f;
    return 800.0f + (30 - constrain(stateTempC, 18, 30)) * 30.0f;
}

#ifdef USE_LVGL_UI
void initAcLvglUi() {
    uiScreen = lv_scr_act();

    lblTitle = lv_label_create(uiScreen);
    lv_label_set_text(lblTitle, "NETHOME AC (DEV-AC-01)");
    lv_obj_set_style_text_color(lblTitle, lv_color_white(), 0);
    lv_obj_align(lblTitle, LV_ALIGN_TOP_MID, 0, 18);

    lblTemp = lv_label_create(uiScreen);
    lv_obj_set_style_text_color(lblTemp, lv_color_white(), 0);
    lv_obj_set_style_text_font(lblTemp, &lv_font_montserrat_32, 0);
    lv_obj_align(lblTemp, LV_ALIGN_CENTER, 0, -18);

    lblMode = lv_label_create(uiScreen);
    lv_obj_set_style_text_color(lblMode, lv_color_white(), 0);
    lv_obj_align(lblMode, LV_ALIGN_CENTER, 0, 32);

    lblFooter = lv_label_create(uiScreen);
    lv_obj_set_style_text_color(lblFooter, lv_color_white(), 0);
    lv_obj_align(lblFooter, LV_ALIGN_BOTTOM_MID, 0, -16);
}
#endif

void renderAcScreen() {
    float p = calcAcPowerW();
    bool online = node.isOnline();
    String ipStr = WiFi.localIP().toString();

    Serial.printf("[AC-UI] ON=%s | MODE=%s | TEMP=%dC | POWER=%.1fW | IP=%s | LINK=%s\n",
                  stateOn ? "true" : "false",
                  stateMode.c_str(),
                  stateTempC,
                  p,
                  ipStr.c_str(),
                  online ? "ONLINE" : "OFFLINE");

#ifdef USE_LVGL_UI
    if (!uiScreen) return;

    uint32_t bgHex = 0x2B2D30; // OFF
    const char* modeLabel = "OFF";
    if (stateOn) {
        if (stateMode == "COOL") {
            bgHex = 0x0077CC;
            modeLabel = "COOL - LAM MAT";
        } else if (stateMode == "HEAT") {
            bgHex = 0xD94E1F;
            modeLabel = "HEAT - LAM NONG";
        } else {
            bgHex = 0xD4A017;
            modeLabel = "DRY - HUT AM";
        }
    }

    lv_obj_set_style_bg_color(uiScreen, lv_color_hex(bgHex), 0);
    lv_label_set_text_fmt(lblTemp, stateOn ? "%d C" : "OFF", stateTempC);
    lv_label_set_text(lblMode, modeLabel);
    lv_label_set_text_fmt(lblFooter, "%s | %.0fW | %s",
                          ipStr.c_str(), p, online ? "ONLINE" : "OFFLINE");
#endif
}

void fillAcState(JsonObject& st) {
    st["on"] = stateOn;
    st["mode"] = stateMode;
    st["temp_c"] = stateTempC;
}

bool applyAcState(JsonObjectConst incoming, String& outError) {
    bool nextOn = incoming.containsKey("on") ? incoming["on"].as<bool>() : stateOn;
    String nextMode = incoming.containsKey("mode")
        ? String(incoming["mode"].as<const char*>())
        : stateMode;
    nextMode.trim();
    nextMode.toUpperCase();

    int nextTemp = incoming.containsKey("temp_c") ? incoming["temp_c"].as<int>() : stateTempC;

    if (nextMode != "COOL" && nextMode != "HEAT" && nextMode != "DRY") {
        outError = "Che do dieu hoa phai la COOL, HEAT hoac DRY.";
        return false;
    }
    if (nextTemp < 18 || nextTemp > 30) {
        outError = "Nhiet do dieu hoa phai trong khoang 18-30C.";
        return false;
    }

    stateOn = nextOn;
    stateMode = nextMode;
    stateTempC = nextTemp;
    renderAcScreen();
    return true;
}

NetHomeDeviceAgent node({
    "DEV-AC-01",
    "AC",
    "Dieu hoa Guition 2.8\" (HW)",
    "hw-1.0.0",
    AC_MAX_W,
    fillAcState,
    applyAcState,
    calcAcPowerW
});

void setup() {
    Serial.begin(115200);
#ifdef USE_LVGL_UI
    // Khoi tao ST7701S MIPI-DSI + LVGL theo board support package cua Guition truoc dong nay
    initAcLvglUi();
#endif
    renderAcScreen();
    node.begin();
    renderAcScreen();
}

void loop() {
    static bool lastOnline = false;
    node.loop();
#ifdef USE_LVGL_UI
    lv_timer_handler();
#endif
    if (node.isOnline() != lastOnline) {
        lastOnline = node.isOnline();
        renderAcScreen();
    }
}
