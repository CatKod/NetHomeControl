#pragma once

#include <WiFi.h>
#include <Preferences.h>

// ============================================================
// Cau hinh dung chung cho 3 node phan cung NetHomeControl
// Ho tro 2 mang Wi-Fi voi co che uu tien luu ben trong NVS:
//   - Mang 0: "Tang2"
//   - Mang 1: "."
// Neu mang uu tien hien tai khong ket noi duoc va phai chuyen
// sang mang du phong, mach se luu mang thanh cong lam uu tien
// cho lan ket noi/khoi dong tiep theo.
// ============================================================

#define WIFI_SSID_PRIMARY    "Tang2"
#define WIFI_PASS_PRIMARY    "oanhvinh"

#define WIFI_SSID_FALLBACK   "."
#define WIFI_PASS_FALLBACK   "llIlIllIIIlIll1"

// Giu tuong thich nguoc voi cac macro cu
#define WIFI_SSID            WIFI_SSID_PRIMARY
#define WIFI_PASS            WIFI_PASS_PRIMARY

// Mat khau xac thuc goi tin quet UDP SCAN va TCP HELLO (khop voi Server .NET)
#define DEVICE_PASSWORD      "nethome_secret"

// Cong giao thuc (khop docs/PROTOCOL.md)
#define DISCOVERY_UDP_PORT   50000
#define SERVER_TCP_PORT      50001

// IP mac dinh cua Laptop chay NetHomeControl.Server (se tu cap nhat khi nhan goi SCAN)
#define SERVER_DEFAULT_IP    "192.168.1.9"

#define HEARTBEAT_INTERVAL_MS 5000
#define WIFI_TRY_TIMEOUT_MS   10000

struct NetHomeWifiProfile {
    const char* ssid;
    const char* pass;
};

static const NetHomeWifiProfile NETHOME_WIFI_PROFILES[2] = {
    { WIFI_SSID_PRIMARY,  WIFI_PASS_PRIMARY  },
    { WIFI_SSID_FALLBACK, WIFI_PASS_FALLBACK }
};

static inline uint8_t loadPreferredWifiIndex() {
    Preferences prefs;
    uint8_t idx = 0;
    if (prefs.begin("nethome_wifi", true)) {
        idx = prefs.getUChar("idx", 0);
        prefs.end();
    }
    return (idx < 2) ? idx : 0;
}

static inline void savePreferredWifiIndex(uint8_t idx) {
    if (idx >= 2) return;
    Preferences prefs;
    if (prefs.begin("nethome_wifi", false)) {
        if (prefs.getUChar("idx", 255) != idx) {
            prefs.putUChar("idx", idx);
        }
        prefs.end();
    }
}

static inline bool tryConnectWifiProfile(uint8_t idx, const char* nodeTag, unsigned long timeoutMs = WIFI_TRY_TIMEOUT_MS) {
    const auto& prof = NETHOME_WIFI_PROFILES[idx];
    Serial.printf("[%s][WiFi] Thu ket noi mang #%u: \"%s\" ...\n", nodeTag, (unsigned)idx, prof.ssid);
    WiFi.disconnect(true, false);
    delay(150);
    WiFi.begin(prof.ssid, prof.pass);

    unsigned long startMs = millis();
    while (WiFi.status() != WL_CONNECTED && (millis() - startMs) < timeoutMs) {
        delay(350);
        Serial.print(".");
    }
    Serial.println();

    if (WiFi.status() == WL_CONNECTED) {
        savePreferredWifiIndex(idx);
        Serial.printf("[%s][WiFi] Da ket noi \"%s\" | IP: %s (da luu lam mang uu tien)\n",
                      nodeTag, prof.ssid, WiFi.localIP().toString().c_str());
        return true;
    }

    Serial.printf("[%s][WiFi] Khong ket noi duoc \"%s\" sau %lu ms\n", nodeTag, prof.ssid, timeoutMs);
    return false;
}

// Ket noi Wi-Fi theo thu tu uu tien (luu trong NVS). Lap cho den khi vao duoc 1 trong 2 mang.
static inline void connectNetHomeWiFi(const char* nodeTag) {
    WiFi.mode(WIFI_STA);
    WiFi.setAutoReconnect(true);

    uint8_t preferred = loadPreferredWifiIndex();
    while (WiFi.status() != WL_CONNECTED) {
        if (tryConnectWifiProfile(preferred, nodeTag)) return;
        uint8_t other = (preferred == 0) ? 1 : 0;
        if (tryConnectWifiProfile(other, nodeTag)) return;
        delay(1000);
    }
}

// Goi trong loop() de tu dong chuyen sang mang du phong neu mang hien tai mat ket noi lau
static inline void maintainNetHomeWiFi(const char* nodeTag, unsigned long& lastCheckMs) {
    if (WiFi.status() == WL_CONNECTED) return;
    if (millis() - lastCheckMs < 8000) return;
    lastCheckMs = millis();

    uint8_t preferred = loadPreferredWifiIndex();
    if (tryConnectWifiProfile(preferred, nodeTag, 7000)) return;
    uint8_t other = (preferred == 0) ? 1 : 0;
    tryConnectWifiProfile(other, nodeTag, 7000);
}
