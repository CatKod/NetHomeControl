#pragma once

// ============================================================================
// Cau hinh mang & giao thuc cho 3 node phan cung NetHomeControl (5V DC)
// Sua WIFI_SSID, WIFI_PASS va SERVER_DEFAULT_IP truoc khi nap code.
// ============================================================================

#define WIFI_SSID              "YOUR_HOTSPOT_SSID"
#define WIFI_PASS              "YOUR_HOTSPOT_PASSWORD"

// Mat khau xac thuc UDP SCAN & TCP HELLO (phai khop voi Server .NET)
#define DEVICE_PASSWORD        "nethome_secret"

// Cong giao thuc mac dinh theo docs/PROTOCOL.md
#define DISCOVERY_UDP_PORT     50000
#define DISCOVERY_MCAST_IP     IPAddress(239, 255, 50, 50)
#define SERVER_TCP_PORT        50001
#define SERVER_DEFAULT_IP      "192.168.137.1"

#define HEARTBEAT_INTERVAL_MS  5000
#define RECONNECT_INTERVAL_MS  2500
#define MAX_NDJSON_LINE_BYTES  2048
