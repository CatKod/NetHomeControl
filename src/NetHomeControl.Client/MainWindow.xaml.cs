using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NetHomeControl.Shared;
using Wpf.Ui.Controls;

namespace NetHomeControl.Client;

public partial class MainWindow : FluentWindow
{
    private readonly NetHomeTcpClient _client = new();
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(3) };

    private List<HouseRecord> _houses = new();
    private List<RoomRecord> _rooms = new();
    private List<DeviceSummaryDto> _allDevicesInHouse = new();
    private List<DeviceSummaryDto> _displayedDevices = new();
    private List<DiscoveredDeviceInfo> _discoveredNew = new();

    private string? _selectedHouseId;
    private string? _selectedRoomId; // null = Tất cả thiết bị
    private string? _selectedDeviceId;

    private bool _suppressEvents;
    private bool _controlsDirty;
    private bool _refreshBusy;

    // Editor state
    private int _editFanSpeed;
    private string _editAcMode = ProtocolConstants.AcModeCool;
    private int _editAcTemp = 25;

    public MainWindow()
    {
        InitializeComponent();
        _refreshTimer.Tick += async (_, _) => await RefreshDataAsync(silent: true);
        Loaded += async (_, _) => await TryAutoConnectAsync();
        Closed += (_, _) =>
        {
            _refreshTimer.Stop();
            _client.Dispose();
        };
    }

    private async Task TryAutoConnectAsync()
    {
        try
        {
            await ConnectCoreAsync(showErrorPopup: false);
        }
        catch
        {
            UpdateConnectionUi(false);
        }
    }

    private void UpdateConnectionUi(bool connected)
    {
        BtnConnect.Content = connected ? "Ngắt kết nối" : "Kết nối";
        BtnConnect.Appearance = connected ? ControlAppearance.Secondary : ControlAppearance.Primary;
        BtnRefresh.IsEnabled = connected;
        BtnScan.IsEnabled = connected;
        BtnAddHouse.IsEnabled = connected;
        BtnEditHouse.IsEnabled = connected;
        BtnDelHouse.IsEnabled = connected;
        BtnAddRoom.IsEnabled = connected;
        BtnDelRoom.IsEnabled = connected;

        if (connected)
        {
            BadgeConn.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7));
            DotConn.Fill = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            TxtConnStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
            TxtConnStatus.Text = "Đã kết nối";
        }
        else
        {
            BadgeConn.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
            DotConn.Fill = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            TxtConnStatus.Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            TxtConnStatus.Text = "Chưa kết nối";
        }
    }

    private async Task ConnectCoreAsync(bool showErrorPopup)
    {
        string host = TxtHost.Text.Trim();
        if (string.IsNullOrWhiteSpace(host)) host = "127.0.0.1";
        if (!int.TryParse(TxtPort.Text.Trim(), out int port) || port < 1 || port > 65535)
        {
            port = ProtocolConstants.DefaultClientTcpPort;
            TxtPort.Text = port.ToString();
        }

        try
        {
            BtnConnect.IsEnabled = false;
            await _client.ConnectAsync(host, port);
            UpdateConnectionUi(true);
            _refreshTimer.Start();
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            UpdateConnectionUi(false);
            if (showErrorPopup)
            {
                System.Windows.MessageBox.Show(this, $"Không kết nối được tới Server ({host}:{port}):\n{ex.Message}",
                    "Lỗi kết nối", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
        finally
        {
            BtnConnect.IsEnabled = true;
        }
    }

    private async void BtnConnect_Click(object sender, RoutedEventArgs e)
    {
        if (_client.IsConnected)
        {
            _refreshTimer.Stop();
            _client.Disconnect();
            UpdateConnectionUi(false);
            return;
        }

        await ConnectCoreAsync(showErrorPopup: true);
    }

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshDataAsync(silent: false);
    }

    private async Task RefreshDataAsync(bool silent)
    {
        if (!_client.IsConnected || _refreshBusy) return;
        _refreshBusy = true;
        try
        {
            _houses = await _client.ListHousesAsync();

            _suppressEvents = true;
            CboHouses.ItemsSource = _houses;
            if (_houses.Count > 0)
            {
                var matchedHouse = _houses.FirstOrDefault(h => h.Id == _selectedHouseId) ?? _houses[0];
                _selectedHouseId = matchedHouse.Id;
                CboHouses.SelectedItem = matchedHouse;
            }
            else
            {
                _selectedHouseId = null;
                CboHouses.SelectedItem = null;
            }
            _suppressEvents = false;

            if (_selectedHouseId != null)
            {
                _rooms = await _client.ListRoomsAsync(_selectedHouseId);
                _allDevicesInHouse = await _client.ListDevicesAsync(houseId: _selectedHouseId);
            }
            else
            {
                _rooms = new();
                _allDevicesInHouse = await _client.ListDevicesAsync();
            }

            if (_selectedRoomId != null && _rooms.All(r => r.Id != _selectedRoomId))
            {
                _selectedRoomId = null;
            }

            BindRoomsSidebar();
            BindDevicesGridAndKpis();

            if (!string.IsNullOrEmpty(_selectedDeviceId))
            {
                await RefreshSelectedDeviceDetailAsync(updateEditor: !_controlsDirty);
            }
            else
            {
                ShowEmptyInspector();
            }
        }
        catch (Exception ex)
        {
            if (!silent)
            {
                System.Windows.MessageBox.Show(this, $"Lỗi tải dữ liệu từ Server:\n{ex.Message}",
                    "Lỗi đồng bộ", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
            }

            if (!_client.IsConnected)
            {
                _refreshTimer.Stop();
                UpdateConnectionUi(false);
            }
        }
        finally
        {
            _refreshBusy = false;
        }
    }

    private void BindRoomsSidebar()
    {
        var navItems = new List<RoomNavItem>
        {
            new() { RoomId = null, Name = "Tất cả thiết bị", DeviceCount = _allDevicesInHouse.Count }
        };

        foreach (var room in _rooms)
        {
            int count = _allDevicesInHouse.Count(d => d.RoomId == room.Id);
            navItems.Add(new RoomNavItem { RoomId = room.Id, Name = room.Name, DeviceCount = count });
        }

        _suppressEvents = true;
        LstRooms.ItemsSource = navItems;
        var selectedNav = navItems.FirstOrDefault(x => x.RoomId == _selectedRoomId) ?? navItems[0];
        _selectedRoomId = selectedNav.RoomId;
        LstRooms.SelectedItem = selectedNav;
        TxtDeviceScope.Text = selectedNav.IsAllItem ? "Tất cả thiết bị" : $"Phòng: {selectedNav.Name}";
        _suppressEvents = false;

        UpdateAddDiscoveredButtonState();
    }

    private void BindDevicesGridAndKpis()
    {
        _displayedDevices = _selectedRoomId == null
            ? _allDevicesInHouse
            : _allDevicesInHouse.Where(d => d.RoomId == _selectedRoomId).ToList();

        // Update 3 real KPI cards (scoped to current view)
        int total = _displayedDevices.Count;
        int online = _displayedDevices.Count(d => d.Online);
        int active = _displayedDevices.Count(d => d.Online && d.State.On);
        double totalPower = _displayedDevices.Where(d => d.Online).Sum(d => d.PowerW);

        TxtKpiOnline.Text = $"{online} / {total}";
        TxtKpiActive.Text = $"{active} thiết bị";
        TxtKpiPower.Text = $"{totalPower:0.0} W";

        var rows = _displayedDevices.Select(d => new DeviceRowItem(d)).ToList();

        _suppressEvents = true;
        DgDevices.ItemsSource = rows;
        if (!string.IsNullOrEmpty(_selectedDeviceId))
        {
            var match = rows.FirstOrDefault(r => r.DeviceId == _selectedDeviceId);
            if (match != null)
            {
                DgDevices.SelectedItem = match;
            }
            else if (rows.Count > 0)
            {
                DgDevices.SelectedItem = rows[0];
                _selectedDeviceId = rows[0].DeviceId;
                _controlsDirty = false;
            }
            else
            {
                _selectedDeviceId = null;
            }
        }
        else if (rows.Count > 0)
        {
            DgDevices.SelectedItem = rows[0];
            _selectedDeviceId = rows[0].DeviceId;
            _controlsDirty = false;
        }
        _suppressEvents = false;
    }

    private async Task RefreshSelectedDeviceDetailAsync(bool updateEditor)
    {
        if (string.IsNullOrEmpty(_selectedDeviceId) || !_client.IsConnected)
        {
            ShowEmptyInspector();
            return;
        }

        try
        {
            var detail = await _client.GetDeviceDetailAsync(_selectedDeviceId);
            RenderInspector(detail, updateEditor);
        }
        catch
        {
            // Keep last rendered inspector state on transient timeout
        }
    }

    private void ShowEmptyInspector()
    {
        CardEmptyInspector.Visibility = Visibility.Visible;
        PnlInspectorContent.Visibility = Visibility.Collapsed;
    }

    private void RenderInspector(DeviceDetailDto detail, bool updateEditor)
    {
        CardEmptyInspector.Visibility = Visibility.Collapsed;
        PnlInspectorContent.Visibility = Visibility.Visible;

        var d = detail.Device;
        TxtInspName.Text = d.Name;
        string sourceLabel = d.Hardware ? "Phần cứng" : "Mô phỏng";
        string ipLabel = string.IsNullOrWhiteSpace(d.Ip) ? "—" : d.Ip;
        TxtInspSubtitle.Text = $"{d.DeviceId} · {d.RoomName} · {ipLabel} · {sourceLabel}";

        if (d.Online)
        {
            BadgeInspOnline.Background = new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7));
            DotInspOnline.Fill = new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A));
            TxtInspOnline.Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D));
            TxtInspOnline.Text = "ONLINE";
        }
        else
        {
            BadgeInspOnline.Background = new SolidColorBrush(Color.FromRgb(0xF1, 0xF5, 0xF9));
            DotInspOnline.Fill = new SolidColorBrush(Color.FromRgb(0x94, 0xA3, 0xB8));
            TxtInspOnline.Foreground = new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B));
            TxtInspOnline.Text = "OFFLINE";
        }

        // Usage & Power Stats (always updated live)
        TxtStatPower.Text = $"{d.PowerW:0.0} W / {d.PowerMaxW:0.#} W";
        double pct = d.PowerMaxW > 0 ? Math.Clamp(d.PowerW / d.PowerMaxW * 100.0, 0, 100) : 0;
        PrgPower.Value = pct;

        var u = detail.Usage;
        TxtTodayHours.Text = $"{u.TodayHours:0.00} giờ";
        TxtTodayKwh.Text = $"{u.TodayKwh:0.000} kWh";
        TxtMonthHours.Text = $"{u.MonthHours:0.00} giờ";
        TxtMonthKwh.Text = $"{u.MonthKwh:0.000} kWh";
        TxtYearHours.Text = $"{u.YearHours:0.00} giờ";
        TxtYearKwh.Text = $"{u.YearKwh:0.000} kWh";
        TxtTotalHours.Text = $"Tổng cộng: {u.TotalHours:0.00} giờ";
        TxtLastSeen.Text = detail.LastSeenUtc.HasValue
            ? $"Cập nhật: {detail.LastSeenUtc.Value.ToLocalTime():HH:mm:ss}"
            : "Cập nhật: —";

        // Per-type panel visibility
        PnlLightControls.Visibility = d.Type == ProtocolConstants.TypeLight ? Visibility.Visible : Visibility.Collapsed;
        PnlFanControls.Visibility = d.Type == ProtocolConstants.TypeFan ? Visibility.Visible : Visibility.Collapsed;
        PnlAcControls.Visibility = d.Type == ProtocolConstants.TypeAc ? Visibility.Visible : Visibility.Collapsed;
        PnlOutletControls.Visibility = d.Type == ProtocolConstants.TypeOutlet ? Visibility.Visible : Visibility.Collapsed;

        if (!updateEditor) return;

        _suppressEvents = true;
        TglPower.IsChecked = d.State.On;
        TxtPowerStateHint.Text = d.State.On ? "Đang bật (ON)" : "Đang tắt (OFF)";

        if (d.Type == ProtocolConstants.TypeLight)
        {
            int br = Math.Clamp(d.State.Brightness ?? 80, 0, 100);
            SldBrightness.Value = br;
            TxtBrightnessVal.Text = $"{br}%";
            string hex = string.IsNullOrWhiteSpace(d.State.Color) ? "#FFD700" : d.State.Color!;
            TxtColorHex.Text = hex;
            UpdateColorPreview(hex);
        }
        else if (d.Type == ProtocolConstants.TypeFan)
        {
            _editFanSpeed = d.State.On ? Math.Clamp(d.State.Speed ?? 1, 0, 3) : 0;
            HighlightFanSpeedButtons();
        }
        else if (d.Type == ProtocolConstants.TypeAc)
        {
            _editAcMode = string.IsNullOrWhiteSpace(d.State.Mode) ? ProtocolConstants.AcModeCool : d.State.Mode!.ToUpperInvariant();
            _editAcTemp = Math.Clamp(d.State.TempC ?? 25, ProtocolConstants.AcMinTempC, ProtocolConstants.AcMaxTempC);
            TxtAcTempDisplay.Text = $"{_editAcTemp}°C";
            HighlightAcModeButtons();
        }
        else if (d.Type == ProtocolConstants.TypeOutlet)
        {
            TxtOutletLoadW.Text = (d.State.LoadW ?? d.PowerW).ToString("0.#", CultureInfo.InvariantCulture);
        }

        _controlsDirty = false;
        _suppressEvents = false;
    }

    private void HighlightFanSpeedButtons()
    {
        var buttons = new[] { (BtnFan0, 0), (BtnFan1, 1), (BtnFan2, 2), (BtnFan3, 3) };
        foreach (var (btn, speed) in buttons)
        {
            bool active = _editFanSpeed == speed;
            btn.Background = active
                ? new SolidColorBrush(Color.FromRgb(0x0F, 0x6C, 0xBD))
                : new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
            btn.Foreground = active
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B));
            btn.BorderBrush = active
                ? new SolidColorBrush(Color.FromRgb(0x0F, 0x6C, 0xBD))
                : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
        }
    }

    private void HighlightAcModeButtons()
    {
        SetAcModeButtonStyle(BtnAcCool, _editAcMode == ProtocolConstants.AcModeCool, Color.FromRgb(0x00, 0x77, 0xCC));
        SetAcModeButtonStyle(BtnAcHeat, _editAcMode == ProtocolConstants.AcModeHeat, Color.FromRgb(0xD9, 0x4E, 0x1F));
        SetAcModeButtonStyle(BtnAcDry, _editAcMode == ProtocolConstants.AcModeDry, Color.FromRgb(0xC8, 0x8A, 0x0A));
    }

    private static void SetAcModeButtonStyle(System.Windows.Controls.Button btn, bool active, Color activeColor)
    {
        btn.Background = active ? new SolidColorBrush(activeColor) : new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC));
        btn.Foreground = active ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B));
        btn.BorderBrush = active ? new SolidColorBrush(activeColor) : new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1));
    }

    private void UpdateColorPreview(string hex)
    {
        try
        {
            if (ColorConverter.ConvertFromString(hex) is Color c)
            {
                SwatchColorPreview.Background = new SolidColorBrush(c);
            }
        }
        catch
        {
            // Ignore partial hex while user is typing
        }
    }

    // --- Sidebar Events ---
    private async void CboHouses_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (CboHouses.SelectedItem is HouseRecord house)
        {
            _selectedHouseId = house.Id;
            _selectedRoomId = null;
            _selectedDeviceId = null;
            _controlsDirty = false;
            await RefreshDataAsync(silent: false);
        }
    }

    private async void LstRooms_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (LstRooms.SelectedItem is RoomNavItem nav)
        {
            _selectedRoomId = nav.RoomId;
            TxtDeviceScope.Text = nav.IsAllItem ? "Tất cả thiết bị" : $"Phòng: {nav.Name}";
            BindDevicesGridAndKpis();
            UpdateAddDiscoveredButtonState();
            _controlsDirty = false;
            await RefreshSelectedDeviceDetailAsync(updateEditor: true);
        }
    }

    private async void BtnAddHouse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog("Thêm căn nhà mới", "Tên căn nhà", "", "Địa chỉ (tùy chọn)", "") { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var created = await _client.CreateHouseAsync(dlg.Value1, dlg.Value2);
            _selectedHouseId = created.Id;
            _selectedRoomId = null;
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi thêm nhà", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async void BtnEditHouse_Click(object sender, RoutedEventArgs e)
    {
        if (CboHouses.SelectedItem is not HouseRecord house) return;
        var dlg = new InputDialog("Sửa thông tin căn nhà", "Tên căn nhà", house.Name, "Địa chỉ", house.Address) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            await _client.UpdateHouseAsync(house.Id, dlg.Value1, dlg.Value2);
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi sửa nhà", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async void BtnDelHouse_Click(object sender, RoutedEventArgs e)
    {
        if (CboHouses.SelectedItem is not HouseRecord house) return;
        var confirm = System.Windows.MessageBox.Show(this, $"Xóa căn nhà \"{house.Name}\" cùng các phòng bên trong?",
            "Xác nhận xóa", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            await _client.DeleteHouseAsync(house.Id);
            _selectedHouseId = null;
            _selectedRoomId = null;
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi xóa nhà", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async void BtnAddRoom_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedHouseId == null)
        {
            System.Windows.MessageBox.Show(this, "Vui lòng tạo hoặc chọn một căn nhà trước.", "Thông báo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }
        var dlg = new InputDialog("Thêm phòng mới", "Tên phòng", "") { Owner = this };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var created = await _client.CreateRoomAsync(_selectedHouseId, dlg.Value1);
            _selectedRoomId = created.Id;
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi thêm phòng", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    private async void BtnDelRoom_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRoomId == null)
        {
            System.Windows.MessageBox.Show(this, "Hãy chọn một phòng cụ thể để xóa.", "Thông báo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }
        var room = _rooms.FirstOrDefault(r => r.Id == _selectedRoomId);
        if (room == null) return;
        var confirm = System.Windows.MessageBox.Show(this, $"Xóa phòng \"{room.Name}\"?",
            "Xác nhận xóa", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            await _client.DeleteRoomAsync(room.Id);
            _selectedRoomId = null;
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Lỗi xóa phòng", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    // --- Device Selection & Discovery ---
    private async void DgDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressEvents) return;
        if (DgDevices.SelectedItem is DeviceRowItem row)
        {
            _selectedDeviceId = row.DeviceId;
            _controlsDirty = false;
            await RefreshSelectedDeviceDetailAsync(updateEditor: true);
        }
    }

    private async void BtnScan_Click(object sender, RoutedEventArgs e)
    {
        if (!_client.IsConnected) return;
        try
        {
            BtnScan.IsEnabled = false;
            RingScanning.Visibility = Visibility.Visible;
            TxtScanHint.Text = "Đang quét UDP Broadcast trên mạng LAN...";

            string pass = TxtScanPass.Text.Trim();
            var result = await _client.ScanDevicesAsync(pass);
            _discoveredNew = result.NewDevices;
            DgDiscovered.ItemsSource = _discoveredNew.Select(d => new DiscoveredRowItem(d)).ToList();

            TxtScanHint.Text = $"Phát hiện {result.AllDiscovered.Count} thiết bị ({result.NewDevices.Count} thiết bị mới)";
            UpdateAddDiscoveredButtonState();
        }
        catch (Exception ex)
        {
            TxtScanHint.Text = "Quét thất bại";
            System.Windows.MessageBox.Show(this, $"Lỗi quét UDP:\n{ex.Message}", "Lỗi quét thiết bị", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            RingScanning.Visibility = Visibility.Collapsed;
            BtnScan.IsEnabled = _client.IsConnected;
        }
    }

    private void DgDiscovered_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateAddDiscoveredButtonState();
    }

    private void UpdateAddDiscoveredButtonState()
    {
        bool hasSelectedNew = DgDiscovered.SelectedItem is DiscoveredRowItem;
        bool hasTargetRoom = _selectedRoomId != null || _rooms.Count > 0;
        BtnAddDiscovered.IsEnabled = _client.IsConnected && hasSelectedNew && hasTargetRoom;
    }

    private async void BtnAddDiscovered_Click(object sender, RoutedEventArgs e)
    {
        if (DgDiscovered.SelectedItem is not DiscoveredRowItem row) return;
        string? targetRoomId = _selectedRoomId ?? _rooms.FirstOrDefault()?.Id;
        if (string.IsNullOrEmpty(targetRoomId))
        {
            System.Windows.MessageBox.Show(this, "Vui lòng tạo ít nhất 1 phòng trước khi thêm thiết bị.", "Thông báo", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            return;
        }

        try
        {
            await _client.AddDeviceAsync(targetRoomId, row.DeviceId, row.Name);
            _discoveredNew.RemoveAll(d => d.DeviceId == row.DeviceId);
            DgDiscovered.ItemsSource = _discoveredNew.Select(d => new DiscoveredRowItem(d)).ToList();
            _selectedDeviceId = row.DeviceId;
            _controlsDirty = false;
            UpdateAddDiscoveredButtonState();
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Không thêm được thiết bị:\n{ex.Message}", "Lỗi thêm thiết bị", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }

    // --- Inspector Control Inputs ---
    private void ControlInputChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressEvents) return;
        _controlsDirty = true;
        bool isOn = TglPower.IsChecked == true;
        TxtPowerStateHint.Text = isOn ? "Đang bật (ON)" : "Đang tắt (OFF)";

        var current = _allDevicesInHouse.FirstOrDefault(d => d.DeviceId == _selectedDeviceId);
        if (current?.Type == ProtocolConstants.TypeFan)
        {
            if (!isOn) _editFanSpeed = 0;
            else if (_editFanSpeed == 0) _editFanSpeed = 1;
            HighlightFanSpeedButtons();
        }
    }

    private void ControlTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEvents) return;
        _controlsDirty = true;
    }

    private void SldBrightness_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (TxtBrightnessVal == null) return;
        int v = (int)Math.Round(e.NewValue);
        TxtBrightnessVal.Text = $"{v}%";
        if (!_suppressEvents) _controlsDirty = true;
    }

    private void BtnColorSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string hex)
        {
            TxtColorHex.Text = hex;
            UpdateColorPreview(hex);
            _controlsDirty = true;
        }
    }

    private void TxtColorHex_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateColorPreview(TxtColorHex.Text.Trim());
        if (!_suppressEvents) _controlsDirty = true;
    }

    private void BtnFanSpeed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && int.TryParse(btn.Tag?.ToString(), out int speed))
        {
            _editFanSpeed = Math.Clamp(speed, 0, 3);
            _suppressEvents = true;
            TglPower.IsChecked = _editFanSpeed > 0;
            TxtPowerStateHint.Text = _editFanSpeed > 0 ? $"Đang bật (Mức {_editFanSpeed})" : "Đang tắt (OFF)";
            _suppressEvents = false;
            HighlightFanSpeedButtons();
            _controlsDirty = true;
        }
    }

    private void BtnAcMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string mode)
        {
            _editAcMode = mode;
            HighlightAcModeButtons();
            _controlsDirty = true;
        }
    }

    private void BtnAcTempDown_Click(object sender, RoutedEventArgs e)
    {
        _editAcTemp = Math.Max(ProtocolConstants.AcMinTempC, _editAcTemp - 1);
        TxtAcTempDisplay.Text = $"{_editAcTemp}°C";
        _controlsDirty = true;
    }

    private void BtnAcTempUp_Click(object sender, RoutedEventArgs e)
    {
        _editAcTemp = Math.Min(ProtocolConstants.AcMaxTempC, _editAcTemp + 1);
        TxtAcTempDisplay.Text = $"{_editAcTemp}°C";
        _controlsDirty = true;
    }

    private async void BtnApplyControl_Click(object sender, RoutedEventArgs e)
    {
        var current = _allDevicesInHouse.FirstOrDefault(d => d.DeviceId == _selectedDeviceId);
        if (current == null || !_client.IsConnected) return;

        var state = new DeviceState { On = TglPower.IsChecked == true };
        switch (current.Type)
        {
            case ProtocolConstants.TypeLight:
                state.Brightness = (int)Math.Round(SldBrightness.Value);
                string hex = TxtColorHex.Text.Trim().ToUpperInvariant();
                if (!hex.StartsWith('#')) hex = "#" + hex;
                state.Color = hex.Length == 7 ? hex : "#FFD700";
                break;

            case ProtocolConstants.TypeFan:
                state.Speed = state.On ? Math.Clamp(_editFanSpeed == 0 ? 1 : _editFanSpeed, 1, 3) : 0;
                break;

            case ProtocolConstants.TypeAc:
                state.Mode = _editAcMode;
                state.TempC = Math.Clamp(_editAcTemp, ProtocolConstants.AcMinTempC, ProtocolConstants.AcMaxTempC);
                break;

            case ProtocolConstants.TypeOutlet:
                double loadW = double.TryParse(TxtOutletLoadW.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                    ? Math.Clamp(parsed, 0, 3500)
                    : 100;
                state.LoadW = loadW;
                break;
        }

        try
        {
            BtnApplyControl.IsEnabled = false;
            var updated = await _client.ControlDeviceAsync(current.DeviceId, state);
            _controlsDirty = false;
            RenderInspector(updated, updateEditor: true);
            await RefreshDataAsync(silent: true);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Gửi lệnh điều khiển thất bại:\n{ex.Message}",
                "Lỗi điều khiển", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            BtnApplyControl.IsEnabled = true;
        }
    }

    private async void BtnRemoveDevice_Click(object sender, RoutedEventArgs e)
    {
        var current = _allDevicesInHouse.FirstOrDefault(d => d.DeviceId == _selectedDeviceId);
        if (current == null || !_client.IsConnected) return;

        var confirm = System.Windows.MessageBox.Show(this, $"Xóa thiết bị \"{current.Name}\" ({current.DeviceId}) khỏi hệ thống?",
            "Xác nhận xóa thiết bị", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            await _client.RemoveDeviceAsync(current.DeviceId);
            _selectedDeviceId = null;
            _controlsDirty = false;
            await RefreshDataAsync(silent: false);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, $"Không xóa được thiết bị:\n{ex.Message}",
                "Lỗi xóa thiết bị", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }
}
