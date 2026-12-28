namespace PeripheralBattery.Core;

public enum TransportKind { Hid, BluetoothGatt, Unknown }

public enum ConnectionMode { Receiver2_4GHz, BluetoothLE, BluetoothClassic, Wired, Unknown }

public enum DeviceCategory { Mouse, Keyboard, Headset, Controller, Receiver, Other, Unknown }

public enum ChargeState { Charging, Discharging, Full, Unknown, NotApplicable }

public enum ConnectionState { Online, Offline, Unknown }

public enum ReadingQuality { Fresh, Stale, Unavailable, Unsupported, Error }

/// <summary>Distinguishes an exact percentage from values derived from coarse levels or voltage curves.</summary>
public enum PercentageAccuracy { None, Exact, Approximate }

[Flags]
public enum DeviceCapabilities
{
    None = 0,
    BatteryPercentage = 1 << 0,
    BatteryLevelCoarse = 1 << 1,
    BatteryVoltage = 1 << 2,
    ChargeStatus = 1 << 3,
}
