using System.Text.Json;
using System.Text.Json.Serialization;
using NetHomeControl.Shared;

namespace NetHomeControl.Server;

public sealed class PersistedDatabase
{
    [JsonPropertyName("houses")]
    public List<HouseRecord> Houses { get; set; } = new();

    [JsonPropertyName("rooms")]
    public List<RoomRecord> Rooms { get; set; } = new();

    [JsonPropertyName("devices")]
    public List<DeviceRecord> Devices { get; set; } = new();
}

public sealed class ServerStorage
{
    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly Dictionary<string, DiscoveredDeviceInfo> _discoveredCache = new(StringComparer.OrdinalIgnoreCase);
    private PersistedDatabase _db = new();
    private bool _dirty;

    public ServerStorage(string filePath, bool seedDefaultIfEmpty = true)
    {
        _filePath = filePath;
        Load(seedDefaultIfEmpty);
    }

    private void Load(bool seedDefaultIfEmpty)
    {
        lock (_sync)
        {
            if (File.Exists(_filePath))
            {
                try
                {
                    string json = File.ReadAllText(_filePath);
                    var loaded = JsonSerializer.Deserialize<PersistedDatabase>(json, JsonHelper.Options);
                    if (loaded != null)
                    {
                        _db = loaded;
                        foreach (var d in _db.Devices)
                        {
                            d.Online = false;
                            d.PowerW = 0;
                        }
                        return;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Storage] Không đọc được {_filePath}: {ex.Message}. Khởi tạo mới.");
                }
            }

            if (seedDefaultIfEmpty)
            {
                var house = new HouseRecord
                {
                    Id = "H-001",
                    Name = "Nhà của tôi",
                    Address = "Hà Nội",
                    CreatedAtUtc = DateTime.UtcNow
                };
                var room = new RoomRecord
                {
                    Id = "R-001",
                    HouseId = house.Id,
                    Name = "Phòng khách",
                    CreatedAtUtc = DateTime.UtcNow
                };
                _db.Houses.Add(house);
                _db.Rooms.Add(room);
                _dirty = true;
                SaveInternal();
            }
        }
    }

    public void SaveIfDirty()
    {
        lock (_sync)
        {
            if (_dirty)
            {
                SaveInternal();
            }
        }
    }

    public void SaveNow()
    {
        lock (_sync)
        {
            SaveInternal();
        }
    }

    private void SaveInternal()
    {
        string? dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = _filePath + ".tmp";
        string json = JsonSerializer.Serialize(_db, JsonHelper.IndentedOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _filePath, overwrite: true);
        _dirty = false;
    }

    // ---------------- Houses ----------------

    public List<HouseRecord> ListHouses()
    {
        lock (_sync)
        {
            return _db.Houses.Select(h => new HouseRecord
            {
                Id = h.Id,
                Name = h.Name,
                Address = h.Address,
                CreatedAtUtc = h.CreatedAtUtc
            }).ToList();
        }
    }

    public HouseRecord CreateHouse(string name, string address)
    {
        lock (_sync)
        {
            var house = new HouseRecord
            {
                Id = $"H-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                Name = name.Trim(),
                Address = address.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            };
            _db.Houses.Add(house);
            _dirty = true;
            SaveInternal();
            return house;
        }
    }

    public bool UpdateHouse(string id, string name, string address, out HouseRecord? updated)
    {
        lock (_sync)
        {
            var house = _db.Houses.FirstOrDefault(h => h.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (house == null)
            {
                updated = null;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(name)) house.Name = name.Trim();
            house.Address = address.Trim();
            _dirty = true;
            SaveInternal();
            updated = house;
            return true;
        }
    }

    public bool DeleteHouse(string id)
    {
        lock (_sync)
        {
            var house = _db.Houses.FirstOrDefault(h => h.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (house == null) return false;

            var roomIds = _db.Rooms
                .Where(r => r.HouseId.Equals(house.Id, StringComparison.OrdinalIgnoreCase))
                .Select(r => r.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            _db.Devices.RemoveAll(d => roomIds.Contains(d.RoomId));
            _db.Rooms.RemoveAll(r => roomIds.Contains(r.Id));
            _db.Houses.Remove(house);
            _dirty = true;
            SaveInternal();
            return true;
        }
    }

    // ---------------- Rooms ----------------

    public List<RoomRecord> ListRooms(string? houseId = null)
    {
        lock (_sync)
        {
            IEnumerable<RoomRecord> q = _db.Rooms;
            if (!string.IsNullOrWhiteSpace(houseId))
            {
                q = q.Where(r => r.HouseId.Equals(houseId, StringComparison.OrdinalIgnoreCase));
            }

            return q.Select(r => new RoomRecord
            {
                Id = r.Id,
                HouseId = r.HouseId,
                Name = r.Name,
                CreatedAtUtc = r.CreatedAtUtc
            }).ToList();
        }
    }

    public bool CreateRoom(string houseId, string name, out RoomRecord? created, out string error)
    {
        lock (_sync)
        {
            if (!_db.Houses.Any(h => h.Id.Equals(houseId, StringComparison.OrdinalIgnoreCase)))
            {
                created = null;
                error = $"Không tìm thấy căn nhà có mã '{houseId}'.";
                return false;
            }

            created = new RoomRecord
            {
                Id = $"R-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
                HouseId = houseId,
                Name = name.Trim(),
                CreatedAtUtc = DateTime.UtcNow
            };
            _db.Rooms.Add(created);
            _dirty = true;
            SaveInternal();
            error = string.Empty;
            return true;
        }
    }

    public bool UpdateRoom(string roomId, string name, out RoomRecord? updated)
    {
        lock (_sync)
        {
            var room = _db.Rooms.FirstOrDefault(r => r.Id.Equals(roomId, StringComparison.OrdinalIgnoreCase));
            if (room == null)
            {
                updated = null;
                return false;
            }

            if (!string.IsNullOrWhiteSpace(name)) room.Name = name.Trim();
            _dirty = true;
            SaveInternal();
            updated = room;
            return true;
        }
    }

    public bool DeleteRoom(string roomId)
    {
        lock (_sync)
        {
            var room = _db.Rooms.FirstOrDefault(r => r.Id.Equals(roomId, StringComparison.OrdinalIgnoreCase));
            if (room == null) return false;

            _db.Devices.RemoveAll(d => d.RoomId.Equals(room.Id, StringComparison.OrdinalIgnoreCase));
            _db.Rooms.Remove(room);
            _dirty = true;
            SaveInternal();
            return true;
        }
    }

    // ---------------- Discovery & Devices ----------------

    public List<DiscoveredDeviceInfo> RecordScanResults(IEnumerable<DiscoveredDeviceInfo> discovered)
    {
        lock (_sync)
        {
            var results = new List<DiscoveredDeviceInfo>();
            foreach (var item in discovered)
            {
                bool exists = _db.Devices.Any(d => d.DeviceId.Equals(item.DeviceId, StringComparison.OrdinalIgnoreCase));
                item.IsNew = !exists;
                _discoveredCache[item.DeviceId] = item;
                results.Add(item);
            }

            return results;
        }
    }

    public void CacheHelloMetadata(
        string deviceId,
        string? type,
        string? name,
        string? ip,
        DeviceState? state,
        bool? hardware,
        string? fwVersion,
        double? powerMaxW)
    {
        lock (_sync)
        {
            if (!_discoveredCache.TryGetValue(deviceId, out var info))
            {
                string resolvedType = string.IsNullOrWhiteSpace(type) ? ProtocolConstants.TypeLight : type.ToUpperInvariant();
                info = new DiscoveredDeviceInfo
                {
                    DeviceId = deviceId,
                    Type = resolvedType,
                    Name = string.IsNullOrWhiteSpace(name) ? deviceId : name,
                    Hardware = hardware ?? false,
                    FwVersion = fwVersion ?? "1.0.0",
                    PowerMaxW = powerMaxW is > 0 ? powerMaxW.Value : PowerCalculator.GetDefaultMaxPowerW(resolvedType),
                    Ip = ip ?? string.Empty,
                    State = state?.Clone() ?? PowerCalculator.CreateDefaultState(resolvedType),
                    IsNew = !_db.Devices.Any(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
                };
                _discoveredCache[deviceId] = info;
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(type)) info.Type = type.ToUpperInvariant();
                if (!string.IsNullOrWhiteSpace(name)) info.Name = name;
                if (!string.IsNullOrWhiteSpace(ip)) info.Ip = ip;
                if (state != null) info.State = state.Clone();
                if (hardware.HasValue) info.Hardware = hardware.Value;
                if (!string.IsNullOrWhiteSpace(fwVersion)) info.FwVersion = fwVersion;
                if (powerMaxW is > 0) info.PowerMaxW = powerMaxW.Value;
            }
        }
    }

    public bool HasDevice(string deviceId)
    {
        lock (_sync)
        {
            return _db.Devices.Any(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool AddDevice(
        string roomId,
        string deviceId,
        string? customName,
        string? fallbackType,
        out DeviceSummaryDto? added,
        out string error)
    {
        lock (_sync)
        {
            var room = _db.Rooms.FirstOrDefault(r => r.Id.Equals(roomId, StringComparison.OrdinalIgnoreCase));
            if (room == null)
            {
                added = null;
                error = $"Không tìm thấy phòng có mã '{roomId}'.";
                return false;
            }

            if (_db.Devices.Any(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase)))
            {
                added = null;
                error = $"Thiết bị '{deviceId}' đã tồn tại trong hệ thống.";
                return false;
            }

            _discoveredCache.TryGetValue(deviceId, out var cached);
            string type = (cached?.Type ?? fallbackType ?? ProtocolConstants.TypeLight).ToUpperInvariant();
            string name = !string.IsNullOrWhiteSpace(customName)
                ? customName.Trim()
                : (cached?.Name ?? deviceId);
            var state = cached?.State?.Clone() ?? PowerCalculator.CreateDefaultState(type);
            double powerMaxW = cached is { PowerMaxW: > 0 }
                ? cached.PowerMaxW
                : PowerCalculator.GetDefaultMaxPowerW(type);

            var rec = new DeviceRecord
            {
                DeviceId = deviceId,
                RoomId = room.Id,
                Type = type,
                Name = name,
                Hardware = cached?.Hardware ?? false,
                FwVersion = cached?.FwVersion ?? "1.0.0",
                PowerMaxW = powerMaxW,
                Ip = cached?.Ip ?? string.Empty,
                Online = false,
                State = state,
                PowerW = PowerCalculator.CalculatePowerW(type, state, powerMaxW)
            };

            _db.Devices.Add(rec);
            _dirty = true;
            SaveInternal();

            added = ToSummaryInternal(rec);
            error = string.Empty;
            return true;
        }
    }

    public bool UpdateDevice(string deviceId, string? newRoomId, string? newName, out DeviceSummaryDto? updated, out string error)
    {
        lock (_sync)
        {
            var rec = _db.Devices.FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec == null)
            {
                updated = null;
                error = $"Không tìm thấy thiết bị '{deviceId}'.";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(newRoomId))
            {
                if (!_db.Rooms.Any(r => r.Id.Equals(newRoomId, StringComparison.OrdinalIgnoreCase)))
                {
                    updated = null;
                    error = $"Không tìm thấy phòng '{newRoomId}'.";
                    return false;
                }
                rec.RoomId = newRoomId;
            }

            if (!string.IsNullOrWhiteSpace(newName))
            {
                rec.Name = newName.Trim();
            }

            _dirty = true;
            SaveInternal();
            updated = ToSummaryInternal(rec);
            error = string.Empty;
            return true;
        }
    }

    public bool RemoveDevice(string deviceId)
    {
        lock (_sync)
        {
            int removed = _db.Devices.RemoveAll(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                _dirty = true;
                SaveInternal();
                return true;
            }
            return false;
        }
    }

    public List<DeviceSummaryDto> ListDevices(string? roomId = null, string? houseId = null)
    {
        lock (_sync)
        {
            IEnumerable<DeviceRecord> q = _db.Devices;
            if (!string.IsNullOrWhiteSpace(roomId))
            {
                q = q.Where(d => d.RoomId.Equals(roomId, StringComparison.OrdinalIgnoreCase));
            }
            else if (!string.IsNullOrWhiteSpace(houseId))
            {
                var roomIds = _db.Rooms
                    .Where(r => r.HouseId.Equals(houseId, StringComparison.OrdinalIgnoreCase))
                    .Select(r => r.Id)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                q = q.Where(d => roomIds.Contains(d.RoomId));
            }

            return q.Select(ToSummaryInternal).ToList();
        }
    }

    public DeviceDetailDto? GetDeviceDetail(string deviceId, DateTime nowLocal)
    {
        lock (_sync)
        {
            var rec = _db.Devices.FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec == null) return null;

            return new DeviceDetailDto
            {
                Device = ToSummaryInternal(rec),
                LastSeenUtc = rec.LastSeenUtc,
                Usage = PowerCalculator.BuildUsageStats(rec.DailySeconds, rec.DailyEnergyWh, nowLocal)
            };
        }
    }

    public bool TryPrepareControlState(
        string deviceId,
        DeviceState requested,
        out DeviceState normalized,
        out DeviceRecord? snapshot,
        out string error)
    {
        lock (_sync)
        {
            var rec = _db.Devices.FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec == null)
            {
                normalized = new DeviceState();
                snapshot = null;
                error = $"Không tìm thấy thiết bị '{deviceId}' trong danh sách quản lý.";
                return false;
            }

            if (!PowerCalculator.TryValidateAndNormalize(rec.Type, rec.State, requested, out normalized, out error))
            {
                snapshot = null;
                return false;
            }

            snapshot = rec;
            return true;
        }
    }

    public void UpdateDeviceLiveTelemetry(
        string deviceId,
        string? ip,
        DeviceState? state,
        double? powerW,
        bool? hardware = null,
        string? fwVersion = null,
        double? powerMaxW = null)
    {
        lock (_sync)
        {
            var rec = _db.Devices.FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec == null)
            {
                // Keep discovered cache warm if device connects before being added to a room
                if (_discoveredCache.TryGetValue(deviceId, out var cached))
                {
                    if (!string.IsNullOrWhiteSpace(ip)) cached.Ip = ip;
                    if (state != null) cached.State = state.Clone();
                }
                return;
            }

            rec.Online = true;
            rec.LastSeenUtc = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(ip)) rec.Ip = ip;
            if (hardware.HasValue) rec.Hardware = hardware.Value;
            if (!string.IsNullOrWhiteSpace(fwVersion)) rec.FwVersion = fwVersion;
            if (powerMaxW is > 0) rec.PowerMaxW = powerMaxW.Value;
            if (state != null) rec.State = state.Clone();

            rec.PowerW = powerW ?? PowerCalculator.CalculatePowerW(rec.Type, rec.State, rec.PowerMaxW);
            _dirty = true;
        }
    }

    public void MarkDeviceOffline(string deviceId)
    {
        lock (_sync)
        {
            var rec = _db.Devices.FirstOrDefault(d => d.DeviceId.Equals(deviceId, StringComparison.OrdinalIgnoreCase));
            if (rec == null) return;
            rec.Online = false;
            rec.PowerW = 0;
        }
    }

    public void TickUsage(double elapsedSeconds, DateTime nowLocal)
    {
        if (elapsedSeconds <= 0) return;

        lock (_sync)
        {
            string dayKey = nowLocal.ToString("yyyy-MM-dd");
            foreach (var rec in _db.Devices)
            {
                if (!rec.Online || !rec.State.On) continue;

                rec.DailySeconds[dayKey] = rec.DailySeconds.GetValueOrDefault(dayKey) + elapsedSeconds;
                double wh = rec.PowerW * (elapsedSeconds / 3600.0);
                rec.DailyEnergyWh[dayKey] = rec.DailyEnergyWh.GetValueOrDefault(dayKey) + wh;
                _dirty = true;
            }
        }
    }

    public List<string> CheckOfflineTimeouts(DateTime nowUtc, int timeoutSec)
    {
        var timedOut = new List<string>();
        lock (_sync)
        {
            foreach (var rec in _db.Devices)
            {
                if (!rec.Online || !rec.LastSeenUtc.HasValue) continue;
                if ((nowUtc - rec.LastSeenUtc.Value).TotalSeconds > timeoutSec)
                {
                    rec.Online = false;
                    rec.PowerW = 0;
                    timedOut.Add(rec.DeviceId);
                }
            }
        }

        return timedOut;
    }

    private DeviceSummaryDto ToSummaryInternal(DeviceRecord rec)
    {
        var room = _db.Rooms.FirstOrDefault(r => r.Id.Equals(rec.RoomId, StringComparison.OrdinalIgnoreCase));
        var house = room != null
            ? _db.Houses.FirstOrDefault(h => h.Id.Equals(room.HouseId, StringComparison.OrdinalIgnoreCase))
            : null;

        return new DeviceSummaryDto
        {
            DeviceId = rec.DeviceId,
            RoomId = rec.RoomId,
            RoomName = room?.Name ?? "(Chưa gán)",
            HouseId = house?.Id ?? string.Empty,
            HouseName = house?.Name ?? "(Chưa gán)",
            Type = rec.Type,
            Name = rec.Name,
            Hardware = rec.Hardware,
            FwVersion = rec.FwVersion,
            PowerMaxW = rec.PowerMaxW,
            Ip = rec.Ip,
            Online = rec.Online,
            PowerW = rec.Online ? rec.PowerW : 0.0,
            State = rec.State.Clone()
        };
    }
}
