namespace NetHomeControl.Shared;

public static class ProtocolConstants
{
    public const int DefaultDiscoveryUdpPort = 50000;
    public const string DiscoveryMulticastGroup = "239.255.50.50";
    public const int DefaultDeviceTcpPort = 50001;
    public const int DefaultClientTcpPort = 50003;

    public const string DefaultDevicePassword = "nethome_secret";

    public const int HeartbeatIntervalMs = 5000;
    public const int DeviceOfflineTimeoutSec = 15;
    public const int DefaultScanTimeoutMs = 1500;
    public const int MaxFrameBytes = 64 * 1024;

    public const string TypeLight = "LIGHT";
    public const string TypeFan = "FAN";
    public const string TypeAc = "AC";
    public const string TypeOutlet = "OUTLET";

    public const string AcModeCool = "COOL";
    public const string AcModeHeat = "HEAT";
    public const string AcModeDry = "DRY";
    public const int AcMinTempC = 18;
    public const int AcMaxTempC = 30;
    public const int FanMinSpeed = 0;
    public const int FanMaxSpeed = 3;
}
