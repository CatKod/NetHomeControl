using NetHomeControl.Shared;

namespace NetHomeControl.Client;

public sealed class MainForm : Form
{
    private readonly NetHomeTcpClient _client = new();
    private readonly System.Windows.Forms.Timer _refreshTimer = new() { Interval = 3000 };

    // Top bar
    private readonly TextBox _txtHost = new() { Text = "127.0.0.1", Width = 130 };
    private readonly NumericUpDown _numPort = new() { Minimum = 1, Maximum = 65535, Value = ProtocolConstants.DefaultClientTcpPort, Width = 75 };
    private readonly Button _btnConnect = new() { Text = "Kết nối", Width = 95 };
    private readonly Button _btnRefresh = new() { Text = "Làm mới", Width = 85, Enabled = false };
    private readonly Label _lblStatus = new() { Text = "Chưa kết nối", AutoSize = true, ForeColor = Color.DarkRed };

    // Left: Houses & Rooms
    private readonly ComboBox _cboHouses = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top };
    private readonly ListBox _lstRooms = new() { Dock = DockStyle.Fill, DisplayMember = nameof(RoomRecord.Name) };
    private readonly Button _btnAddHouse = new() { Text = "+ Nhà", Width = 68 };
    private readonly Button _btnEditHouse = new() { Text = "Sửa", Width = 54 };
    private readonly Button _btnDelHouse = new() { Text = "Xóa", Width = 54 };
    private readonly Button _btnAddRoom = new() { Text = "+ Phòng", Width = 72 };
    private readonly Button _btnDelRoom = new() { Text = "Xóa", Width = 54 };
    private readonly Button _btnAllDevices = new() { Text = "Tất cả", Width = 62 };

    // Center: Devices & Scan
    private readonly DataGridView _dgvDevices = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false
    };

    private readonly TextBox _txtScanPass = new() { Text = ProtocolConstants.DefaultDevicePassword, Width = 140 };
    private readonly Button _btnScan = new() { Text = "Quét thiết bị (UDP)", Width = 140, Enabled = false };
    private readonly Button _btnAddDiscovered = new() { Text = "Thêm vào phòng đang chọn", Width = 185, Enabled = false };
    private readonly DataGridView _dgvDiscovered = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect,
        MultiSelect = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        RowHeadersVisible = false
    };

    // Right: Control & Detail
    private readonly Label _lblDevTitle = new() { Text = "Chọn một thiết bị để xem & điều khiển", Font = new Font("Segoe UI", 10.5f, FontStyle.Bold), AutoSize = true };
    private readonly CheckBox _chkPower = new() { Text = "Bật thiết bị (ON)", AutoSize = true, Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };

    // Light controls
    private readonly Panel _pnlLight = new() { Dock = DockStyle.Top, Height = 86, Visible = false };
    private readonly TrackBar _trkBrightness = new() { Minimum = 0, Maximum = 100, Value = 80, TickFrequency = 10, Width = 180 };
    private readonly Label _lblBrightness = new() { Text = "80%", AutoSize = true };
    private readonly Button _btnPickColor = new() { Text = "Chọn màu", Width = 95 };
    private readonly Panel _pnlColorPreview = new() { Width = 36, Height = 24, BackColor = Color.Gold, BorderStyle = BorderStyle.FixedSingle };
    private string _selectedColorHex = "#FFD700";

    // Fan controls
    private readonly Panel _pnlFan = new() { Dock = DockStyle.Top, Height = 58, Visible = false };
    private readonly ComboBox _cboFanSpeed = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };

    // AC controls
    private readonly Panel _pnlAc = new() { Dock = DockStyle.Top, Height = 88, Visible = false };
    private readonly ComboBox _cboAcMode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180 };
    private readonly NumericUpDown _numAcTemp = new() { Minimum = ProtocolConstants.AcMinTempC, Maximum = ProtocolConstants.AcMaxTempC, Value = 25, Width = 80 };

    // Outlet controls
    private readonly Panel _pnlOutlet = new() { Dock = DockStyle.Top, Height = 56, Visible = false };
    private readonly NumericUpDown _numOutletLoad = new() { Minimum = 0, Maximum = 3500, Value = 100, Width = 100 };

    private readonly Button _btnApplyControl = new() { Text = "Gửi lệnh điều khiển", Width = 160, Height = 32, Enabled = false };
    private readonly Button _btnRemoveDevice = new() { Text = "Xóa thiết bị", Width = 100, Height = 32, Enabled = false };
    private readonly TextBox _txtDetailInfo = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9.5f),
        BackColor = Color.WhiteSmoke
    };

    private List<HouseRecord> _houses = new();
    private List<RoomRecord> _rooms = new();
    private List<DeviceSummaryDto> _devices = new();
    private List<DiscoveredDeviceInfo> _discoveredNew = new();
    private DeviceSummaryDto? _selectedDevice;
    private bool _filterByRoom;
    private bool _suppressSelectionEvents;

    public MainForm()
    {
        Text = "NetHomeControl — Quản lý & Điều khiển Thiết bị Nhà thông minh";
        Width = 1280;
        Height = 760;
        MinimumSize = new Size(1080, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9.5f);

        BuildLayout();
        WireEvents();
    }

    private void BuildLayout()
    {
        // Top connection bar
        var topBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(8, 7, 8, 5),
            BackColor = Color.FromArgb(240, 244, 248)
        };
        topBar.Controls.Add(new Label { Text = "Server IP:", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        topBar.Controls.Add(_txtHost);
        topBar.Controls.Add(new Label { Text = "Port:", AutoSize = true, Margin = new Padding(8, 6, 3, 0) });
        topBar.Controls.Add(_numPort);
        topBar.Controls.Add(_btnConnect);
        topBar.Controls.Add(_btnRefresh);
        _lblStatus.Margin = new Padding(14, 6, 3, 0);
        topBar.Controls.Add(_lblStatus);

        // Main 3-column table
        var mainGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 1,
            Padding = new Padding(8)
        };
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 250));
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        mainGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));

        // Left: House & Room panel
        var grpLeft = new GroupBox { Text = "Nhà & Phòng", Dock = DockStyle.Fill, Padding = new Padding(8) };
        var leftLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        leftLayout.Controls.Add(new Label { Text = "Căn nhà:", AutoSize = true }, 0, 0);
        leftLayout.Controls.Add(_cboHouses, 0, 1);

        var houseBtns = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 4, 0, 8) };
        houseBtns.Controls.AddRange(new Control[] { _btnAddHouse, _btnEditHouse, _btnDelHouse });
        leftLayout.Controls.Add(houseBtns, 0, 2);

        var roomHeader = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Margin = new Padding(0, 4, 0, 4) };
        roomHeader.Controls.AddRange(new Control[] { _btnAddRoom, _btnDelRoom, _btnAllDevices });
        leftLayout.Controls.Add(roomHeader, 0, 3);
        leftLayout.Controls.Add(_lstRooms, 0, 4);
        grpLeft.Controls.Add(leftLayout);

        // Center: Split Devices (top) & Discovery (bottom)
        var centerSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 370
        };

        var grpDevices = new GroupBox { Text = "Danh sách thiết bị", Dock = DockStyle.Fill, Padding = new Padding(6) };
        ConfigureDeviceGrid();
        grpDevices.Controls.Add(_dgvDevices);

        var grpScan = new GroupBox { Text = "Quét thiết bị mới trên mạng LAN (UDP Broadcast)", Dock = DockStyle.Fill, Padding = new Padding(6) };
        var scanBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36 };
        scanBar.Controls.Add(new Label { Text = "Mật khẩu:", AutoSize = true, Margin = new Padding(2, 6, 3, 0) });
        scanBar.Controls.Add(_txtScanPass);
        scanBar.Controls.Add(_btnScan);
        scanBar.Controls.Add(_btnAddDiscovered);
        ConfigureDiscoveredGrid();
        grpScan.Controls.Add(_dgvDiscovered);
        grpScan.Controls.Add(scanBar);

        centerSplit.Panel1.Controls.Add(grpDevices);
        centerSplit.Panel2.Controls.Add(grpScan);

        // Right: Control & Detail
        var grpRight = new GroupBox { Text = "Điều khiển & Thông tin chi tiết", Dock = DockStyle.Fill, Padding = new Padding(10) };
        var rightLayout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 5, ColumnCount = 1 };
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        rightLayout.Controls.Add(_lblDevTitle, 0, 0);
        _chkPower.Margin = new Padding(3, 8, 3, 6);
        rightLayout.Controls.Add(_chkPower, 0, 1);

        var dynamicContainer = new Panel { Dock = DockStyle.Top, AutoSize = true };
        BuildDeviceSpecificPanels();
        dynamicContainer.Controls.AddRange(new Control[] { _pnlOutlet, _pnlAc, _pnlFan, _pnlLight });
        rightLayout.Controls.Add(dynamicContainer, 0, 2);

        var actionBtns = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 6, 0, 8) };
        actionBtns.Controls.AddRange(new Control[] { _btnApplyControl, _btnRemoveDevice });
        rightLayout.Controls.Add(actionBtns, 0, 3);

        rightLayout.Controls.Add(_txtDetailInfo, 0, 4);
        grpRight.Controls.Add(rightLayout);

        mainGrid.Controls.Add(grpLeft, 0, 0);
        mainGrid.Controls.Add(centerSplit, 1, 0);
        mainGrid.Controls.Add(grpRight, 2, 0);

        Controls.Add(mainGrid);
        Controls.Add(topBar);
    }

    private void BuildDeviceSpecificPanels()
    {
        // Light
        var lFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        lFlow.Controls.Add(new Label { Text = "Độ sáng:", AutoSize = true, Margin = new Padding(3, 10, 3, 0) });
        lFlow.Controls.Add(_trkBrightness);
        _lblBrightness.Margin = new Padding(3, 10, 12, 0);
        lFlow.Controls.Add(_lblBrightness);
        lFlow.Controls.Add(_btnPickColor);
        _pnlColorPreview.Margin = new Padding(6, 4, 3, 0);
        lFlow.Controls.Add(_pnlColorPreview);
        _pnlLight.Controls.Add(lFlow);

        // Fan
        _cboFanSpeed.Items.AddRange(new object[] { "0 - Tắt", "1 - Gió nhẹ (15W)", "2 - Gió vừa (30W)", "3 - Gió mạnh (45W)" });
        _cboFanSpeed.SelectedIndex = 1;
        var fFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        fFlow.Controls.Add(new Label { Text = "Tốc độ gió:", AutoSize = true, Margin = new Padding(3, 8, 6, 0) });
        fFlow.Controls.Add(_cboFanSpeed);
        _pnlFan.Controls.Add(fFlow);

        // AC
        _cboAcMode.Items.AddRange(new object[] { "COOL (Làm mát)", "HEAT (Làm nóng)", "DRY (Hút ẩm)" });
        _cboAcMode.SelectedIndex = 0;
        var aFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        aFlow.Controls.Add(new Label { Text = "Chế độ:", AutoSize = true, Margin = new Padding(3, 8, 6, 0) });
        aFlow.Controls.Add(_cboAcMode);
        aFlow.Controls.Add(new Label { Text = "Nhiệt độ (18–30°C):", AutoSize = true, Margin = new Padding(3, 8, 6, 0) });
        aFlow.Controls.Add(_numAcTemp);
        _pnlAc.Controls.Add(aFlow);

        // Outlet
        var oFlow = new FlowLayoutPanel { Dock = DockStyle.Fill };
        oFlow.Controls.Add(new Label { Text = "Tải ước tính (W):", AutoSize = true, Margin = new Padding(3, 8, 6, 0) });
        oFlow.Controls.Add(_numOutletLoad);
        _pnlOutlet.Controls.Add(oFlow);
    }

    private void ConfigureDeviceGrid()
    {
        _dgvDevices.Columns.Add("DeviceId", "Mã TB");
        _dgvDevices.Columns.Add("Name", "Tên thiết bị");
        _dgvDevices.Columns.Add("Type", "Loại");
        _dgvDevices.Columns.Add("Room", "Phòng");
        _dgvDevices.Columns.Add("Online", "Kết nối");
        _dgvDevices.Columns.Add("State", "Trạng thái");
        _dgvDevices.Columns.Add("Power", "Công suất");
    }

    private void ConfigureDiscoveredGrid()
    {
        _dgvDiscovered.Columns.Add("DeviceId", "Mã thiết bị mới");
        _dgvDiscovered.Columns.Add("Type", "Loại");
        _dgvDiscovered.Columns.Add("Name", "Tên mặc định");
        _dgvDiscovered.Columns.Add("Hw", "Nguồn");
        _dgvDiscovered.Columns.Add("Ip", "Địa chỉ IP");
    }

    private void WireEvents()
    {
        _btnConnect.Click += async (_, _) => await ToggleConnectAsync();
        _btnRefresh.Click += async (_, _) => await RefreshAllAsync();

        _cboHouses.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressSelectionEvents || !_client.IsConnected) return;
            _filterByRoom = false;
            await LoadRoomsAndDevicesAsync();
        };

        _lstRooms.SelectedIndexChanged += async (_, _) =>
        {
            if (_suppressSelectionEvents || !_client.IsConnected) return;
            _filterByRoom = _lstRooms.SelectedItem is RoomRecord;
            await LoadDevicesAsync();
        };

        _btnAllDevices.Click += async (_, _) =>
        {
            _filterByRoom = false;
            _suppressSelectionEvents = true;
            _lstRooms.ClearSelected();
            _suppressSelectionEvents = false;
            await LoadDevicesAsync();
        };

        _btnAddHouse.Click += async (_, _) => await CreateHouseFlowAsync();
        _btnEditHouse.Click += async (_, _) => await EditHouseFlowAsync();
        _btnDelHouse.Click += async (_, _) => await DeleteHouseFlowAsync();
        _btnAddRoom.Click += async (_, _) => await CreateRoomFlowAsync();
        _btnDelRoom.Click += async (_, _) => await DeleteRoomFlowAsync();

        _btnScan.Click += async (_, _) => await ScanDevicesFlowAsync();
        _btnAddDiscovered.Click += async (_, _) => await AddDiscoveredFlowAsync();

        _dgvDevices.SelectionChanged += async (_, _) =>
        {
            if (_suppressSelectionEvents || !_client.IsConnected) return;
            await LoadSelectedDeviceDetailAsync();
        };

        _trkBrightness.ValueChanged += (_, _) => _lblBrightness.Text = $"{_trkBrightness.Value}%";
        _btnPickColor.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = _pnlColorPreview.BackColor };
            if (dlg.ShowDialog(this) == DialogResult.OK)
            {
                _pnlColorPreview.BackColor = dlg.Color;
                _selectedColorHex = $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
            }
        };

        _btnApplyControl.Click += async (_, _) => await ApplyControlFlowAsync();
        _btnRemoveDevice.Click += async (_, _) => await RemoveDeviceFlowAsync();

        _refreshTimer.Tick += async (_, _) =>
        {
            if (_client.IsConnected)
            {
                await LoadDevicesAsync(silent: true);
                if (_selectedDevice != null)
                {
                    await RefreshSelectedDetailTextOnlyAsync();
                }
            }
        };

        FormClosing += (_, _) =>
        {
            _refreshTimer.Stop();
            _client.Dispose();
        };
    }

    private async Task ToggleConnectAsync()
    {
        if (_client.IsConnected)
        {
            _refreshTimer.Stop();
            _client.Disconnect();
            SetConnectedUi(false);
            return;
        }

        try
        {
            _btnConnect.Enabled = false;
            await _client.ConnectAsync(_txtHost.Text.Trim(), (int)_numPort.Value);
            SetConnectedUi(true);
            await RefreshAllAsync();
            _refreshTimer.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Không thể kết nối Server: {ex.Message}", "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
            SetConnectedUi(false);
        }
        finally
        {
            _btnConnect.Enabled = true;
        }
    }

    private void SetConnectedUi(bool connected)
    {
        _btnConnect.Text = connected ? "Ngắt kết nối" : "Kết nối";
        _lblStatus.Text = connected ? $"Đã kết nối {_txtHost.Text}:{_numPort.Value}" : "Chưa kết nối";
        _lblStatus.ForeColor = connected ? Color.DarkGreen : Color.DarkRed;
        _btnRefresh.Enabled = connected;
        _btnScan.Enabled = connected;
        _btnAddDiscovered.Enabled = connected && _discoveredNew.Count > 0;
    }

    private async Task RefreshAllAsync()
    {
        if (!_client.IsConnected) return;
        try
        {
            string? prevHouseId = (_cboHouses.SelectedItem as HouseRecord)?.Id;
            _houses = await _client.ListHousesAsync();

            _suppressSelectionEvents = true;
            _cboHouses.DataSource = null;
            _cboHouses.DisplayMember = nameof(HouseRecord.Name);
            _cboHouses.DataSource = _houses;
            if (prevHouseId != null)
            {
                int idx = _houses.FindIndex(h => h.Id == prevHouseId);
                if (idx >= 0) _cboHouses.SelectedIndex = idx;
            }
            _suppressSelectionEvents = false;

            await LoadRoomsAndDevicesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async Task LoadRoomsAndDevicesAsync()
    {
        if (!_client.IsConnected) return;
        var house = _cboHouses.SelectedItem as HouseRecord;
        string? prevRoomId = (_lstRooms.SelectedItem as RoomRecord)?.Id;

        _rooms = house != null ? await _client.ListRoomsAsync(house.Id) : new();

        _suppressSelectionEvents = true;
        _lstRooms.DataSource = null;
        _lstRooms.DisplayMember = nameof(RoomRecord.Name);
        _lstRooms.DataSource = _rooms;
        if (_filterByRoom && prevRoomId != null)
        {
            int idx = _rooms.FindIndex(r => r.Id == prevRoomId);
            if (idx >= 0) _lstRooms.SelectedIndex = idx;
            else _lstRooms.ClearSelected();
        }
        else if (!_filterByRoom)
        {
            _lstRooms.ClearSelected();
        }
        _suppressSelectionEvents = false;

        await LoadDevicesAsync();
    }

    private async Task LoadDevicesAsync(bool silent = false)
    {
        if (!_client.IsConnected) return;
        try
        {
            string? selectedId = _selectedDevice?.DeviceId;
            string? roomId = _filterByRoom ? (_lstRooms.SelectedItem as RoomRecord)?.Id : null;
            string? houseId = (_cboHouses.SelectedItem as HouseRecord)?.Id;

            _devices = await _client.ListDevicesAsync(roomId, roomId == null ? houseId : null);

            _suppressSelectionEvents = true;
            _dgvDevices.Rows.Clear();
            int restoreRow = -1;
            for (int i = 0; i < _devices.Count; i++)
            {
                var d = _devices[i];
                _dgvDevices.Rows.Add(
                    d.DeviceId,
                    d.Name,
                    d.Type,
                    d.RoomName,
                    d.Online ? "ONLINE" : "OFFLINE",
                    FormatShortState(d),
                    $"{d.PowerW:F1} W");
                if (d.DeviceId == selectedId) restoreRow = i;
            }
            if (restoreRow >= 0 && restoreRow < _dgvDevices.Rows.Count)
            {
                _dgvDevices.Rows[restoreRow].Selected = true;
            }
            _suppressSelectionEvents = false;

            if (restoreRow < 0 && _devices.Count > 0 && _selectedDevice == null)
            {
                _dgvDevices.Rows[0].Selected = true;
                await LoadSelectedDeviceDetailAsync();
            }
        }
        catch (Exception ex)
        {
            if (!silent) ShowError(ex);
        }
    }

    private async Task LoadSelectedDeviceDetailAsync()
    {
        if (_dgvDevices.SelectedRows.Count == 0)
        {
            _selectedDevice = null;
            _btnApplyControl.Enabled = false;
            _btnRemoveDevice.Enabled = false;
            return;
        }

        string id = _dgvDevices.SelectedRows[0].Cells[0].Value?.ToString() ?? string.Empty;
        _selectedDevice = _devices.FirstOrDefault(d => d.DeviceId == id);
        if (_selectedDevice == null) return;

        PopulateControlPanel(_selectedDevice);
        await RefreshSelectedDetailTextOnlyAsync();
    }

    private void PopulateControlPanel(DeviceSummaryDto d)
    {
        _lblDevTitle.Text = $"{d.Name} ({d.DeviceId}) — {d.Type}";
        _chkPower.Checked = d.State.On;

        _pnlLight.Visible = d.Type == ProtocolConstants.TypeLight;
        _pnlFan.Visible = d.Type == ProtocolConstants.TypeFan;
        _pnlAc.Visible = d.Type == ProtocolConstants.TypeAc;
        _pnlOutlet.Visible = d.Type == ProtocolConstants.TypeOutlet;

        if (d.Type == ProtocolConstants.TypeLight)
        {
            _trkBrightness.Value = Math.Clamp(d.State.Brightness ?? 80, 0, 100);
            _selectedColorHex = d.State.Color ?? "#FFD700";
            try { _pnlColorPreview.BackColor = ColorTranslator.FromHtml(_selectedColorHex); } catch { }
        }
        else if (d.Type == ProtocolConstants.TypeFan)
        {
            _cboFanSpeed.SelectedIndex = Math.Clamp(d.State.Speed ?? 0, 0, 3);
        }
        else if (d.Type == ProtocolConstants.TypeAc)
        {
            _cboAcMode.SelectedIndex = (d.State.Mode?.ToUpperInvariant()) switch
            {
                ProtocolConstants.AcModeHeat => 1,
                ProtocolConstants.AcModeDry => 2,
                _ => 0
            };
            _numAcTemp.Value = Math.Clamp(d.State.TempC ?? 25, ProtocolConstants.AcMinTempC, ProtocolConstants.AcMaxTempC);
        }
        else if (d.Type == ProtocolConstants.TypeOutlet)
        {
            _numOutletLoad.Value = (decimal)Math.Clamp(d.State.LoadW ?? 100, 0, 3500);
        }

        _btnApplyControl.Enabled = _client.IsConnected;
        _btnRemoveDevice.Enabled = _client.IsConnected;
    }

    private async Task RefreshSelectedDetailTextOnlyAsync()
    {
        if (_selectedDevice == null || !_client.IsConnected) return;
        try
        {
            var detail = await _client.GetDeviceDetailAsync(_selectedDevice.DeviceId);
            var d = detail.Device;
            var u = detail.Usage;

            _txtDetailInfo.Text =
                $"Mã thiết bị   : {d.DeviceId}\r\n" +
                $"Tên thiết bị  : {d.Name}\r\n" +
                $"Loại / Nguồn  : {d.Type} ({(d.Hardware ? "Phần cứng thật" : "Mô phỏng PC")})\r\n" +
                $"Vị trí        : {d.HouseName} -> {d.RoomName}\r\n" +
                $"Địa chỉ IP    : {(string.IsNullOrEmpty(d.Ip) ? "(chưa rõ)" : d.Ip)}\r\n" +
                $"Kết nối       : {(d.Online ? "ONLINE" : "OFFLINE")}\r\n" +
                $"Trạng thái    : {FormatShortState(d)}\r\n" +
                $"Công suất     : {d.PowerW:F1} W (Tối đa: {d.PowerMaxW:F1} W)\r\n" +
                $"----------------------------------------\r\n" +
                $"THỐNG KÊ GIỜ HOẠT ĐỘNG:\r\n" +
                $"  • Hôm nay   : {u.TodayHours:F4} giờ ({u.TodayKwh:F5} kWh)\r\n" +
                $"  • Tháng này : {u.MonthHours:F4} giờ ({u.MonthKwh:F5} kWh)\r\n" +
                $"  • Năm nay   : {u.YearHours:F4} giờ ({u.YearKwh:F5} kWh)\r\n" +
                $"  • Tổng cộng : {u.TotalHours:F4} giờ";
        }
        catch
        {
            // Ignore transient refresh error
        }
    }

    private async Task ApplyControlFlowAsync()
    {
        if (_selectedDevice == null || !_client.IsConnected) return;

        var state = new DeviceState { On = _chkPower.Checked };
        switch (_selectedDevice.Type)
        {
            case ProtocolConstants.TypeLight:
                state.Brightness = _trkBrightness.Value;
                state.Color = _selectedColorHex;
                break;
            case ProtocolConstants.TypeFan:
                state.Speed = _cboFanSpeed.SelectedIndex;
                if (state.Speed > 0) state.On = true;
                break;
            case ProtocolConstants.TypeAc:
                state.Mode = _cboAcMode.SelectedIndex switch
                {
                    1 => ProtocolConstants.AcModeHeat,
                    2 => ProtocolConstants.AcModeDry,
                    _ => ProtocolConstants.AcModeCool
                };
                state.TempC = (int)_numAcTemp.Value;
                break;
            case ProtocolConstants.TypeOutlet:
                state.LoadW = (double)_numOutletLoad.Value;
                break;
        }

        try
        {
            var updated = await _client.ControlDeviceAsync(_selectedDevice.DeviceId, state);
            _selectedDevice = updated.Device;
            await LoadDevicesAsync();
            await RefreshSelectedDetailTextOnlyAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async Task ScanDevicesFlowAsync()
    {
        if (!_client.IsConnected) return;
        try
        {
            _btnScan.Enabled = false;
            _btnScan.Text = "Đang quét...";
            var res = await _client.ScanDevicesAsync(_txtScanPass.Text.Trim(), 1500);
            _discoveredNew = res.NewDevices;

            _dgvDiscovered.Rows.Clear();
            foreach (var d in _discoveredNew)
            {
                _dgvDiscovered.Rows.Add(
                    d.DeviceId,
                    d.Type,
                    d.Name,
                    d.Hardware ? "Phần cứng" : "Mô phỏng",
                    d.Ip);
            }

            _btnAddDiscovered.Enabled = _discoveredNew.Count > 0;
            MessageBox.Show(
                this,
                $"Quét xong: tìm thấy {res.AllDiscovered.Count} thiết bị khớp mật khẩu, trong đó có {res.NewDevices.Count} thiết bị MỚI chưa có trong danh sách.",
                "Kết quả quét UDP",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            _btnScan.Text = "Quét thiết bị (UDP)";
            _btnScan.Enabled = _client.IsConnected;
        }
    }

    private async Task AddDiscoveredFlowAsync()
    {
        if (_dgvDiscovered.SelectedRows.Count == 0)
        {
            MessageBox.Show(this, "Vui lòng chọn một thiết bị mới trong bảng quét.", "Thông báo");
            return;
        }

        var room = _lstRooms.SelectedItem as RoomRecord ?? _rooms.FirstOrDefault();
        if (room == null)
        {
            MessageBox.Show(this, "Vui lòng tạo hoặc chọn một phòng trước khi thêm thiết bị.", "Thông báo");
            return;
        }

        string devId = _dgvDiscovered.SelectedRows[0].Cells[0].Value?.ToString() ?? string.Empty;
        string defaultName = _dgvDiscovered.SelectedRows[0].Cells[2].Value?.ToString() ?? devId;
        string? customName = PromptText("Thêm thiết bị vào phòng " + room.Name, "Tên hiển thị của thiết bị:", defaultName);
        if (customName == null) return;

        try
        {
            await _client.AddDeviceAsync(room.Id, devId, customName);
            _discoveredNew.RemoveAll(x => x.DeviceId == devId);
            _dgvDiscovered.Rows.RemoveAt(_dgvDiscovered.SelectedRows[0].Index);
            _btnAddDiscovered.Enabled = _discoveredNew.Count > 0;
            await LoadDevicesAsync();
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
    }

    private async Task CreateHouseFlowAsync()
    {
        if (!_client.IsConnected) return;
        string? name = PromptText("Thêm căn nhà mới", "Tên căn nhà:", "Nhà mới");
        if (string.IsNullOrWhiteSpace(name)) return;
        string? addr = PromptText("Thêm căn nhà mới", "Địa chỉ:", "Hà Nội") ?? string.Empty;
        try
        {
            await _client.CreateHouseAsync(name, addr);
            await RefreshAllAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task EditHouseFlowAsync()
    {
        if (!_client.IsConnected || _cboHouses.SelectedItem is not HouseRecord house) return;
        string? name = PromptText("Sửa thông tin căn nhà", "Tên căn nhà:", house.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        string? addr = PromptText("Sửa thông tin căn nhà", "Địa chỉ:", house.Address) ?? house.Address;
        try
        {
            await _client.UpdateHouseAsync(house.Id, name, addr);
            await RefreshAllAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task DeleteHouseFlowAsync()
    {
        if (!_client.IsConnected || _cboHouses.SelectedItem is not HouseRecord house) return;
        if (MessageBox.Show(this, $"Xóa căn nhà '{house.Name}' cùng toàn bộ phòng và thiết bị bên trong?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        try
        {
            await _client.DeleteHouseAsync(house.Id);
            await RefreshAllAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task CreateRoomFlowAsync()
    {
        if (!_client.IsConnected || _cboHouses.SelectedItem is not HouseRecord house) return;
        string? name = PromptText($"Thêm phòng vào {house.Name}", "Tên phòng:", "Phòng ngủ");
        if (string.IsNullOrWhiteSpace(name)) return;
        try
        {
            await _client.CreateRoomAsync(house.Id, name);
            await LoadRoomsAndDevicesAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task DeleteRoomFlowAsync()
    {
        if (!_client.IsConnected || _lstRooms.SelectedItem is not RoomRecord room) return;
        if (MessageBox.Show(this, $"Xóa phòng '{room.Name}' và các thiết bị trong phòng?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        try
        {
            await _client.DeleteRoomAsync(room.Id);
            _filterByRoom = false;
            await LoadRoomsAndDevicesAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private async Task RemoveDeviceFlowAsync()
    {
        if (!_client.IsConnected || _selectedDevice == null) return;
        if (MessageBox.Show(this, $"Xóa thiết bị '{_selectedDevice.Name}' ({_selectedDevice.DeviceId}) khỏi phòng?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        try
        {
            await _client.RemoveDeviceAsync(_selectedDevice.DeviceId);
            _selectedDevice = null;
            _txtDetailInfo.Clear();
            await LoadDevicesAsync();
        }
        catch (Exception ex) { ShowError(ex); }
    }

    private static string FormatShortState(DeviceSummaryDto d)
    {
        if (!d.State.On) return "TẮT";
        return d.Type switch
        {
            ProtocolConstants.TypeLight => $"BẬT ({d.State.Brightness}%, {d.State.Color})",
            ProtocolConstants.TypeFan => $"BẬT (Mức {d.State.Speed})",
            ProtocolConstants.TypeAc => $"BẬT ({d.State.Mode}, {d.State.TempC}°C)",
            ProtocolConstants.TypeOutlet => $"BẬT ({d.State.LoadW}W)",
            _ => "BẬT"
        };
    }

    private static string? PromptText(string title, string label, string defaultValue)
    {
        using var form = new Form
        {
            Text = title,
            Width = 380,
            Height = 155,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false,
            MaximizeBox = false
        };
        var lbl = new Label { Left = 14, Top = 14, Width = 335, Text = label };
        var txt = new TextBox { Left = 14, Top = 38, Width = 335, Text = defaultValue };
        var ok = new Button { Text = "OK", Left = 190, Top = 74, Width = 75, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Hủy", Left = 274, Top = 74, Width = 75, DialogResult = DialogResult.Cancel };
        form.Controls.AddRange(new Control[] { lbl, txt, ok, cancel });
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog() == DialogResult.OK ? txt.Text.Trim() : null;
    }

    private void ShowError(Exception ex)
    {
        MessageBox.Show(this, ex.Message, "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
