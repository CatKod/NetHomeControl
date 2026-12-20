#include <WiFi.h>
#include <WiFiUdp.h>
#include <ArduinoJson.h>
#include "esp_ldo_regulator.h"
#include "esp_lcd_mipi_dsi.h"
#include "esp_lcd_panel_io.h"
#include "esp_lcd_panel_ops.h"
#include "esp_cache.h"
#include "../../common/nethome_config.h"

// Node 1: Dieu hoa (Guition JC-ESP32P4-M3-DEV + man 2.8" ST7701S MIPI-DSI 480x640 RGB888)
// Wi-Fi chay qua ESP32-C6 tich hop (ESP-Hosted SDIO tren Arduino-ESP32 v4.x cho ESP32-P4).

static const char* DEVICE_ID = "DEV-AC-01";
static const char* DEVICE_TYPE = "AC";
static const char* DEVICE_NAME = "Dieu hoa Guition 2.8\" (HW)";
static const float POWER_MAX_W = 1200.0f;

// ST7701S 2.8" MIPI-DSI (WLK2802MIPI-15P-V2: 480x640, 1 lane, 500Mbps, 16MHz DPI, RGB888)
static const int LCD_H_RES = 480;
static const int LCD_V_RES = 640;

struct St7701Cmd {
    uint8_t cmd;
    const uint8_t* data;
    uint8_t len;
    uint16_t delay_ms;
};

static const uint8_t d_bk3[] = {0x77, 0x01, 0x00, 0x00, 0x13};
static const uint8_t d_ef1[] = {0x08};
static const uint8_t d_bk0[] = {0x77, 0x01, 0x00, 0x00, 0x10};
static const uint8_t d_c0[]  = {0x4f, 0x00};
static const uint8_t d_c1[]  = {0x10, 0x0c};
static const uint8_t d_c2[]  = {0x07, 0x14};
static const uint8_t d_cc[]  = {0x10};
static const uint8_t d_b0p[] = {0x0a, 0x18, 0x1e, 0x12, 0x16, 0x0c, 0x0e, 0x0d, 0x0c, 0x29, 0x06, 0x14, 0x13, 0x29, 0x33, 0x1c};
static const uint8_t d_b1n[] = {0x0a, 0x19, 0x21, 0x0a, 0x0c, 0x00, 0x0c, 0x03, 0x03, 0x23, 0x01, 0x0e, 0x0c, 0x27, 0x2b, 0x1c};
static const uint8_t d_bk1[] = {0x77, 0x01, 0x00, 0x00, 0x11};
static const uint8_t d_b0v[] = {0x5d};
static const uint8_t d_b1v[] = {0x61};
static const uint8_t d_b2v[] = {0x84};
static const uint8_t d_b3v[] = {0x80};
static const uint8_t d_b5v[] = {0x4d};
static const uint8_t d_b7v[] = {0x85};
static const uint8_t d_b8v[] = {0x20};
static const uint8_t d_c1v[] = {0x78};
static const uint8_t d_c2v[] = {0x78};
static const uint8_t d_d0v[] = {0x88};
static const uint8_t d_e0[]  = {0x00, 0x00, 0x02};
static const uint8_t d_e1[]  = {0x06, 0xa0, 0x08, 0xa0, 0x05, 0xa0, 0x07, 0xa0, 0x00, 0x44, 0x44};
static const uint8_t d_e2[]  = {0x20, 0x20, 0x44, 0x44, 0x96, 0xa0, 0x00, 0x00, 0x96, 0xa0, 0x00, 0x00};
static const uint8_t d_e3[]  = {0x00, 0x00, 0x22, 0x22};
static const uint8_t d_e4[]  = {0x44, 0x44};
static const uint8_t d_e5[]  = {0x0d, 0x91, 0xa0, 0xa0, 0x0f, 0x93, 0xa0, 0xa0, 0x09, 0x8d, 0xa0, 0xa0, 0x0b, 0x8f, 0xa0, 0xa0};
static const uint8_t d_e6[]  = {0x00, 0x00, 0x22, 0x22};
static const uint8_t d_e7[]  = {0x44, 0x44};
static const uint8_t d_e8[]  = {0x0c, 0x90, 0xa0, 0xa0, 0x0e, 0x92, 0xa0, 0xa0, 0x08, 0x8c, 0xa0, 0xa0, 0x0a, 0x8e, 0xa0, 0xa0};
static const uint8_t d_e9[]  = {0x36, 0x00};
static const uint8_t d_eb[]  = {0x00, 0x01, 0xe4, 0xe4, 0x44, 0x88, 0x40};
static const uint8_t d_ed[]  = {0xff, 0x45, 0x67, 0xfa, 0x01, 0x2b, 0xcf, 0xff, 0xff, 0xfc, 0xb2, 0x10, 0xaf, 0x76, 0x54, 0xff};
static const uint8_t d_ef2[] = {0x10, 0x0d, 0x04, 0x08, 0x3f, 0x1f};
static const uint8_t d_bkd[] = {0x77, 0x01, 0x00, 0x00, 0x00};

static const St7701Cmd ST7701_INIT_CMDS[] = {
    {0xFF, d_bk3, sizeof(d_bk3), 0},
    {0xEF, d_ef1, sizeof(d_ef1), 0},
    {0xFF, d_bk0, sizeof(d_bk0), 0},
    {0xC0, d_c0,  sizeof(d_c0),  0},
    {0xC1, d_c1,  sizeof(d_c1),  0},
    {0xC2, d_c2,  sizeof(d_c2),  0},
    {0xCC, d_cc,  sizeof(d_cc),  0},
    {0xB0, d_b0p, sizeof(d_b0p), 0},
    {0xB1, d_b1n, sizeof(d_b1n), 0},
    {0xFF, d_bk1, sizeof(d_bk1), 0},
    {0xB0, d_b0v, sizeof(d_b0v), 0},
    {0xB1, d_b1v, sizeof(d_b1v), 0},
    {0xB2, d_b2v, sizeof(d_b2v), 0},
    {0xB3, d_b3v, sizeof(d_b3v), 0},
    {0xB5, d_b5v, sizeof(d_b5v), 0},
    {0xB7, d_b7v, sizeof(d_b7v), 0},
    {0xB8, d_b8v, sizeof(d_b8v), 0},
    {0xC1, d_c1v, sizeof(d_c1v), 0},
    {0xC2, d_c2v, sizeof(d_c2v), 0},
    {0xD0, d_d0v, sizeof(d_d0v), 0},
    {0xE0, d_e0,  sizeof(d_e0),  0},
    {0xE1, d_e1,  sizeof(d_e1),  0},
    {0xE2, d_e2,  sizeof(d_e2),  0},
    {0xE3, d_e3,  sizeof(d_e3),  0},
    {0xE4, d_e4,  sizeof(d_e4),  0},
    {0xE5, d_e5,  sizeof(d_e5),  0},
    {0xE6, d_e6,  sizeof(d_e6),  0},
    {0xE7, d_e7,  sizeof(d_e7),  0},
    {0xE8, d_e8,  sizeof(d_e8),  0},
    {0xE9, d_e9,  sizeof(d_e9),  0},
    {0xEB, d_eb,  sizeof(d_eb),  0},
    {0xED, d_ed,  sizeof(d_ed),  0},
    {0xEF, d_ef2, sizeof(d_ef2), 0},
    {0xFF, d_bkd, sizeof(d_bkd), 0},
};

static esp_lcd_panel_handle_t g_dpi_panel = nullptr;
static uint8_t* g_fb = nullptr; // 480 * 640 * 3 bytes (RGB888)

// Compact 5x7 font for ASCII 32..95 (uppercase + digits + punctuation)
static const uint8_t FONT5X7[64][5] = {
    {0x00,0x00,0x00,0x00,0x00}, // ' '
    {0x00,0x00,0x5F,0x00,0x00}, // '!'
    {0x00,0x07,0x00,0x07,0x00}, // '"'
    {0x14,0x7F,0x14,0x7F,0x14}, // '#'
    {0x24,0x2A,0x7F,0x2A,0x12}, // '$'
    {0x23,0x13,0x08,0x64,0x62}, // '%'
    {0x36,0x49,0x55,0x22,0x50}, // '&'
    {0x00,0x05,0x03,0x00,0x00}, // '''
    {0x00,0x1C,0x22,0x41,0x00}, // '('
    {0x00,0x41,0x22,0x1C,0x00}, // ')'
    {0x14,0x08,0x3E,0x08,0x14}, // '*'
    {0x08,0x08,0x3E,0x08,0x08}, // '+'
    {0x00,0x50,0x30,0x00,0x00}, // ','
    {0x08,0x08,0x08,0x08,0x08}, // '-'
    {0x00,0x60,0x60,0x00,0x00}, // '.'
    {0x20,0x10,0x08,0x04,0x02}, // '/'
    {0x3E,0x51,0x49,0x45,0x3E}, // '0'
    {0x00,0x42,0x7F,0x40,0x00}, // '1'
    {0x42,0x61,0x51,0x49,0x46}, // '2'
    {0x21,0x41,0x45,0x4B,0x31}, // '3'
    {0x18,0x14,0x12,0x7F,0x10}, // '4'
    {0x27,0x45,0x45,0x45,0x39}, // '5'
    {0x3C,0x4A,0x49,0x49,0x30}, // '6'
    {0x01,0x71,0x09,0x05,0x03}, // '7'
    {0x36,0x49,0x49,0x49,0x36}, // '8'
    {0x06,0x49,0x49,0x29,0x1E}, // '9'
    {0x00,0x36,0x36,0x00,0x00}, // ':'
    {0x00,0x56,0x36,0x00,0x00}, // ';'
    {0x08,0x14,0x22,0x41,0x00}, // '<'
    {0x14,0x14,0x14,0x14,0x14}, // '='
    {0x00,0x41,0x22,0x14,0x08}, // '>'
    {0x02,0x01,0x51,0x09,0x06}, // '?'
    {0x32,0x49,0x79,0x41,0x3E}, // '@'
    {0x7E,0x11,0x11,0x11,0x7E}, // 'A'
    {0x7F,0x49,0x49,0x49,0x36}, // 'B'
    {0x3E,0x41,0x41,0x41,0x22}, // 'C'
    {0x7F,0x41,0x41,0x22,0x1C}, // 'D'
    {0x7F,0x49,0x49,0x49,0x41}, // 'E'
    {0x7F,0x09,0x09,0x09,0x01}, // 'F'
    {0x3E,0x41,0x49,0x49,0x7A}, // 'G'
    {0x7F,0x08,0x08,0x08,0x7F}, // 'H'
    {0x00,0x41,0x7F,0x41,0x00}, // 'I'
    {0x20,0x40,0x41,0x3F,0x01}, // 'J'
    {0x7F,0x08,0x14,0x22,0x41}, // 'K'
    {0x7F,0x40,0x40,0x40,0x40}, // 'L'
    {0x7F,0x02,0x0C,0x02,0x7F}, // 'M'
    {0x7F,0x04,0x08,0x10,0x7F}, // 'N'
    {0x3E,0x41,0x41,0x41,0x3E}, // 'O'
    {0x7F,0x09,0x09,0x09,0x06}, // 'P'
    {0x3E,0x41,0x51,0x21,0x5E}, // 'Q'
    {0x7F,0x09,0x19,0x29,0x46}, // 'R'
    {0x46,0x49,0x49,0x49,0x31}, // 'S'
    {0x01,0x01,0x7F,0x01,0x01}, // 'T'
    {0x3F,0x40,0x40,0x40,0x3F}, // 'U'
    {0x1F,0x20,0x40,0x20,0x1F}, // 'V'
    {0x3F,0x40,0x38,0x40,0x3F}, // 'W'
    {0x63,0x14,0x08,0x14,0x63}, // 'X'
    {0x07,0x08,0x70,0x08,0x07}, // 'Y'
    {0x61,0x51,0x49,0x45,0x43}, // 'Z'
    {0x00,0x7F,0x41,0x41,0x00}, // '['
    {0x02,0x04,0x08,0x10,0x20}, // '\'
    {0x00,0x41,0x41,0x7F,0x00}, // ']'
    {0x06,0x09,0x09,0x06,0x00}, // '^' -> rendered as degree symbol '°'
    {0x40,0x40,0x40,0x40,0x40}, // '_'
};

void fbFillRect(int x, int y, int w, int h, uint8_t r, uint8_t g, uint8_t b) {
    if (!g_fb) return;
    int x0 = max(0, x);
    int y0 = max(0, y);
    int x1 = min(LCD_H_RES, x + w);
    int y1 = min(LCD_V_RES, y + h);
    for (int py = y0; py < y1; py++) {
        uint8_t* row = g_fb + (py * LCD_H_RES + x0) * 3;
        for (int px = x0; px < x1; px++) {
            row[0] = b; // RGB888 little-endian byte order on ESP32-P4 DPI (BGR in memory -> RGB on wire)
            row[1] = g;
            row[2] = r;
            row += 3;
        }
    }
}

void fbDrawChar(int x, int y, char c, int scale, uint8_t r, uint8_t g, uint8_t b) {
    if (c >= 'a' && c <= 'z') c = (char)(c - 'a' + 'A');
    if (c < 32 || c > 95) c = ' ';
    const uint8_t* glyph = FONT5X7[c - 32];
    for (int col = 0; col < 5; col++) {
        uint8_t bits = glyph[col];
        for (int row = 0; row < 7; row++) {
            if (bits & (1 << row)) {
                fbFillRect(x + col * scale, y + row * scale, scale, scale, r, g, b);
            }
        }
    }
}

void fbDrawTextCentered(int y, const char* text, int scale, uint8_t r, uint8_t g, uint8_t b) {
    int len = (int)strlen(text);
    if (len == 0) return;
    int charW = 6 * scale;
    int totalW = len * charW - scale;
    int startX = (LCD_H_RES - totalW) / 2;
    for (int i = 0; i < len; i++) {
        fbDrawChar(startX + i * charW, y, text[i], scale, r, g, b);
    }
}

void fbDrawText(int x, int y, const char* text, int scale, uint8_t r, uint8_t g, uint8_t b) {
    int len = (int)strlen(text);
    int charW = 6 * scale;
    for (int i = 0; i < len; i++) {
        fbDrawChar(x + i * charW, y, text[i], scale, r, g, b);
    }
}

bool initSt7701Display() {
    // 1. Power MIPI DSI PHY via internal LDO channel 3 (2.5V)
    esp_ldo_channel_handle_t ldo_mipi_phy = nullptr;
    esp_ldo_channel_config_t ldo_cfg = {};
    ldo_cfg.chan_id = 3;
    ldo_cfg.voltage_mv = 2500;
    if (esp_ldo_acquire_channel(&ldo_cfg, &ldo_mipi_phy) != ESP_OK) {
        Serial.println("[LCD] LDO3 power failed");
        return false;
    }

    // 2. Create MIPI DSI bus (1 lane, 500 Mbps)
    esp_lcd_dsi_bus_handle_t dsi_bus = nullptr;
    esp_lcd_dsi_bus_config_t bus_cfg = {};
    bus_cfg.bus_id = 0;
    bus_cfg.num_data_lanes = 1;
    bus_cfg.phy_clk_src = MIPI_DSI_PHY_CLK_SRC_DEFAULT;
    bus_cfg.lane_bit_rate_mbps = 500;
    if (esp_lcd_new_dsi_bus(&bus_cfg, &dsi_bus) != ESP_OK) {
        Serial.println("[LCD] DSI bus init failed");
        return false;
    }

    // 3. Create DBI IO for ST7701S commands
    esp_lcd_panel_io_handle_t dbi_io = nullptr;
    esp_lcd_dbi_io_config_t dbi_cfg = {};
    dbi_cfg.virtual_channel = 0;
    dbi_cfg.lcd_cmd_bits = 8;
    dbi_cfg.lcd_param_bits = 8;
    if (esp_lcd_new_panel_io_dbi(dsi_bus, &dbi_cfg, &dbi_io) != ESP_OK) {
        Serial.println("[LCD] DBI IO init failed");
        return false;
    }

    // 4. Create DPI panel (480x640, 16MHz, RGB888)
    esp_lcd_dpi_panel_config_t dpi_cfg = {};
    dpi_cfg.virtual_channel = 0;
    dpi_cfg.dpi_clk_src = MIPI_DSI_DPI_CLK_SRC_DEFAULT;
    dpi_cfg.dpi_clock_freq_mhz = 16;
    dpi_cfg.in_color_format = LCD_COLOR_FMT_RGB888;
    dpi_cfg.num_fbs = 1;
    dpi_cfg.video_timing.h_size = LCD_H_RES;
    dpi_cfg.video_timing.v_size = LCD_V_RES;
    dpi_cfg.video_timing.hsync_back_porch = 20;
    dpi_cfg.video_timing.hsync_pulse_width = 4;
    dpi_cfg.video_timing.hsync_front_porch = 10;
    dpi_cfg.video_timing.vsync_back_porch = 14;
    dpi_cfg.video_timing.vsync_pulse_width = 4;
    dpi_cfg.video_timing.vsync_front_porch = 8;
    if (esp_lcd_new_panel_dpi(dsi_bus, &dpi_cfg, &g_dpi_panel) != ESP_OK) {
        Serial.println("[LCD] DPI panel init failed");
        return false;
    }

    // 5. ST7701S software reset & register init
    esp_lcd_panel_io_tx_param(dbi_io, 0x01, nullptr, 0); // SWRESET
    delay(25);
    esp_lcd_panel_io_tx_param(dbi_io, 0xFF, d_bkd, sizeof(d_bkd));
    uint8_t madctl = 0x00;
    uint8_t colmod = 0x77; // 24-bit RGB888
    esp_lcd_panel_io_tx_param(dbi_io, 0x36, &madctl, 1);
    esp_lcd_panel_io_tx_param(dbi_io, 0x3A, &colmod, 1);

    for (size_t i = 0; i < sizeof(ST7701_INIT_CMDS) / sizeof(ST7701_INIT_CMDS[0]); i++) {
        esp_lcd_panel_io_tx_param(dbi_io, ST7701_INIT_CMDS[i].cmd, ST7701_INIT_CMDS[i].data, ST7701_INIT_CMDS[i].len);
        if (ST7701_INIT_CMDS[i].delay_ms > 0) delay(ST7701_INIT_CMDS[i].delay_ms);
    }

    if (esp_lcd_panel_init(g_dpi_panel) != ESP_OK) {
        Serial.println("[LCD] panel_init failed");
        return false;
    }

    esp_lcd_panel_io_tx_param(dbi_io, 0x11, nullptr, 0); // SLPOUT
    delay(120);
    esp_lcd_panel_io_tx_param(dbi_io, 0x29, nullptr, 0); // DISPON
    delay(20);

    void* fb0 = nullptr;
    if (esp_lcd_dpi_panel_get_frame_buffer(g_dpi_panel, 1, &fb0) != ESP_OK || !fb0) {
        Serial.println("[LCD] get_frame_buffer failed");
        return false;
    }
    g_fb = (uint8_t*)fb0;
    Serial.printf("[LCD] ST7701S 480x640 RGB888 ready (fb=%p)\n", g_fb);
    return true;
}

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
bool lastTcpConnected = false;

float calcPowerW() {
    if (!stateOn) return 0.0f;
    if (stateMode == "DRY") return 650.0f;
    if (stateMode == "HEAT") return 900.0f + (constrain(stateTempC, 18, 30) - 18) * 25.0f;
    return 800.0f + (30 - constrain(stateTempC, 18, 30)) * 30.0f;
}

void renderAcScreen() {
    float powerW = calcPowerW();
    bool online = tcp.connected();
    String ipStr = (WiFi.status() == WL_CONNECTED) ? WiFi.localIP().toString() : "CONNECTING...";

    Serial.printf("[AC-UI] ON=%s | MODE=%s | TEMP=%dC | POWER=%.1fW | IP=%s | TCP=%s\n",
                  stateOn ? "true" : "false",
                  stateMode.c_str(),
                  stateTempC,
                  powerW,
                  ipStr.c_str(),
                  online ? "ONLINE" : "OFFLINE");

    if (!g_fb) return;

    // Theme colors:
    //   OFF  -> #2B2D30 (43, 45, 48)
    //   COOL -> #0077CC (0, 119, 204)
    //   HEAT -> #D94E1F (217, 78, 31)
    //   DRY  -> #D4A017 (212, 160, 23)
    uint8_t bgR = 43, bgG = 45, bgB = 48;
    uint8_t cardR = 28, cardG = 30, cardB = 34;
    const char* modeLabel = "STANDBY / OFF";

    if (stateOn) {
        if (stateMode == "HEAT") {
            bgR = 217; bgG = 78; bgB = 31;
            cardR = 165; cardG = 52; cardB = 18;
            modeLabel = "HEAT - LAM NONG";
        } else if (stateMode == "DRY") {
            bgR = 200; bgG = 148; bgB = 18;
            cardR = 145; cardG = 104; cardB = 10;
            modeLabel = "DRY - HUT AM";
        } else {
            bgR = 0; bgG = 119; bgB = 204;
            cardR = 0; cardG = 84; cardB = 150;
            modeLabel = "COOL - LAM MAT";
        }
    }

    // Full background
    fbFillRect(0, 0, LCD_H_RES, LCD_V_RES, bgR, bgG, bgB);

    // Top bar
    fbFillRect(0, 0, LCD_H_RES, 76, 20, 24, 30);
    fbDrawText(22, 26, "NETHOME AC", 3, 255, 255, 255);
    if (online) {
        fbFillRect(320, 18, 140, 40, 22, 163, 74);
        fbDrawText(338, 28, "ONLINE", 3, 255, 255, 255);
    } else {
        fbFillRect(306, 18, 154, 40, 185, 28, 28);
        fbDrawText(320, 28, "OFFLINE", 3, 255, 255, 255);
    }

    // Center hero card
    fbFillRect(28, 110, LCD_H_RES - 56, 270, cardR, cardG, cardB);
    if (!stateOn) {
        fbDrawTextCentered(185, "OFF", 14, 235, 235, 240);
    } else {
        char tempBuf[16];
        snprintf(tempBuf, sizeof(tempBuf), "%d^C", stateTempC); // '^' draws degree symbol
        fbDrawTextCentered(165, tempBuf, 14, 255, 255, 255);
    }

    // Mode badge inside hero card
    fbFillRect(56, 310, LCD_H_RES - 112, 48, 18, 22, 28);
    fbDrawTextCentered(324, modeLabel, 3, 255, 255, 255);

    // Info panel (Power + Device ID + IP)
    fbFillRect(28, 412, LCD_H_RES - 56, 196, 20, 24, 30);

    char pwrBuf[32];
    snprintf(pwrBuf, sizeof(pwrBuf), "POWER: %.0f W", powerW);
    fbDrawText(48, 438, pwrBuf, 3, 250, 204, 21);

    char idBuf[32];
    snprintf(idBuf, sizeof(idBuf), "ID: %s", DEVICE_ID);
    fbDrawText(48, 488, idBuf, 3, 203, 213, 225);

    char ipBuf[40];
    snprintf(ipBuf, sizeof(ipBuf), "IP: %s", ipStr.c_str());
    fbDrawText(48, 538, ipBuf, 3, 147, 197, 253);

    // Flush CPU cache to PSRAM so DMA DPI controller sees the new frame immediately
    esp_cache_msync(g_fb, (size_t)LCD_H_RES * LCD_V_RES * 3, ESP_CACHE_MSYNC_FLAG_DIR_C2M);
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
    doc["fw_version"] = "hw-1.1.0-lcd";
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
    reply["fw_version"] = "hw-1.1.0-lcd";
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
    delay(300);

    initSt7701Display();
    renderAcScreen(); // Show boot / CONNECTING state immediately on 2.8" screen

    WiFi.mode(WIFI_STA);
    WiFi.setAutoReconnect(true);
    WiFi.begin(WIFI_SSID, WIFI_PASS);
    Serial.print("[AC] Connecting WiFi");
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

    bool connectedNow = tcp.connected();
    if (connectedNow != lastTcpConnected) {
        lastTcpConnected = connectedNow;
        renderAcScreen();
    }

    if (!connectedNow) {
        if (millis() - lastReconnectMs > 2500) {
            lastReconnectMs = millis();
            if (tcp.connect(serverIp.c_str(), serverPort)) {
                Serial.printf("[AC] Connected Server %s:%d\n", serverIp.c_str(), serverPort);
                lastTcpConnected = true;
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
