# Logitech HID++ 2.0 — battery query

Receivers: Unifying, Bolt (`046D:C548`), Lightspeed. The provider requires VID 046D and a vendor collection
FF00/0002 (long report, 20 bytes). The short collection FF00/0001 (7 bytes) is opened read-only for error replies.

## Frames

```text
long request/response  11 DD FI FS p0..p15     DD = device index (1..6 on receivers)
short                  10 DD FI FS p0 p1 p2    FI = feature index, FS = (function << 4) | software id
HID++ 1.0 error        10 DD 8F FI FS EE 00    EE 0x04/0x08/0x09 => device not reachable
HID++ 2.0 error        11 DD FF FI FS EE ...
```

Software id `0x0B` is used for correlation; notifications (sw id 0) and replies to other apps are ignored.
Requests to one receiver are serialized.

## Queries sent (read-only)

| Feature | Function | Purpose |
| --- | --- | --- |
| Root 0x0000 | 1 getProtocolVersion (ping) | Slot occupied & online, protocol >= 2.0 |
| Root 0x0000 | 0 getFeature(id) | Feature index lookup |
| 0x0005 DeviceNameType | 0 count, 1 name, 2 type | Model name, category |
| 0x0003 DeviceInformation | 0 getDeviceInfo | unitId + modelId, hashed into a stable device id (no serial exposed) |
| 0x1004 UnifiedBattery | 0 capabilities, 1 getStatus | %, coarse level, charging |
| 0x1000 BatteryStatus | 0 getBatteryLevelStatus | % (fallback) |
| 0x1001 BatteryVoltage | 0 getBatteryInfo | mV → approximate % via generic Li-ion curve (fallback) |

UnifiedBattery: if the "state of charge" capability bit (flags bit 1) is not set, the coarse level
(full/good/low/critical) is mapped to an approximate value (90/50/20/5) and flagged `Approximate`.

## Sources

Logitech HID++ 2.0 public feature specifications and general community knowledge of the protocol.
No code copied from other projects.
