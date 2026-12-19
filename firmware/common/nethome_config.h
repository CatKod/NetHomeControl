#pragma once

// ============================================================
// Cau hinh dung chung cho 3 node phan cung NetHomeControl
// Chi can sua WIFI_SSID, WIFI_PASS va SERVER_DEFAULT_IP truoc khi nap
// ============================================================

#define WIFI_SSID            "YOUR_HOTSPOT_SSID"
#define WIFI_PASS            "YOUR_HOTSPOT_PASSWORD"

// Mat khau xac thuc goi tin quet UDP SCAN va TCP HELLO (khop voi Server .NET)
#define DEVICE_PASSWORD      "nethome_secret"

// Cong giao thuc (khop docs/PROTOCOL.md)
#define DISCOVERY_UDP_PORT   50000
#define SERVER_TCP_PORT      50001

// IP mac dinh cua Laptop chay NetHomeControl.Server (se tu cap nhat khi nhan goi SCAN)
#define SERVER_DEFAULT_IP    "192.168.137.1"

#define HEARTBEAT_INTERVAL_MS 5000
