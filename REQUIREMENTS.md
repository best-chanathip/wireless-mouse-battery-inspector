# Wireless Mouse Battery Hub

> Software Requirements Specification (SRS) & High-Level Architecture

| Field | Value |
| --- | --- |
| Document version | 0.2 |
| Status | POC complete; Windows MVP in progress |
| Initial platform | Windows |
| Initial transport | USB 2.4 GHz receiver |
| Initial device category | Wireless mouse |
| Product name | Wireless Mouse Battery Hub |

## 1. Problem Statement

Users with several wireless mice from different brands, all connected to one computer through USB 2.4 GHz
receivers, have to open each vendor's software to check battery levels. This is inconvenient and adds background
processes.

## 2. Product Vision

A lightweight desktop utility that shows the battery level of peripherals from multiple brands in one place, with
per-device system tray icons and configurable display, so supported devices no longer require vendor software.

### Goals

- Monitor the battery of several devices at the same time.
- Show one tray icon per device, with an optional percentage number.
- Run in the background and optionally start with the OS.
- Allow new vendors, transports, operating systems and device categories to be added without broad changes to core
  business logic.
- Never change mouse settings or firmware.

### Non-goals

Not a replacement for vendor software: no DPI, RGB, macros, pairing, polling rate or firmware management, and no
guarantee that every device is supported.

## 3. Scope

| Dimension | POC / Initial release | Future |
| --- | --- | --- |
| OS | Windows | Linux; other OSes as appropriate |
| Transport | USB 2.4 GHz receiver | Bluetooth LE, Bluetooth Classic, USB wired |
| Device category | Mouse | Keyboard, headset, controller, others |
| Vendor | Logitech plus at least one non-Logitech vendor | More providers per verified protocol |
| UI | Windows system tray + settings window | Platform-specific desktop integration |
| Distribution | CLI for POC; EXE/installer for MVP | Platform-specific packages |

Bluetooth, wired and Linux are architectural extension points only and are not implemented in the POC/MVP. A wired
device may have no battery or may be charging, so a "not applicable" state must be supported.

## 4. Target Hardware

| Device class | Initial transport | Investigation |
| --- | --- | --- |
| Logitech wireless mice on Unifying / Bolt / Lightspeed receivers | USB 2.4 GHz | Receiver type and HID++ 2.0 battery features |
| Non-Logitech wireless mice with vendor-specific 2.4 GHz receivers | USB 2.4 GHz | VID/PID, HID layout and vendor protocol |

This describes target device classes, not a compatibility guarantee; verified models are tracked in
`docs/compatibility.md`. A receiver may serve several devices and a mouse may expose several HID interfaces, so
VID/PID must never be used as the only device identity.

## 5. Functional Requirements

Priority: P0 = POC, P1 = MVP, P2 = enhancement, F = future.

| ID | Priority | Requirement / acceptance |
| --- | --- | --- |
| FR-01 | P0 | Enumerate USB HID receivers and show VID, PID, interface, usage page, usage and report lengths as exposed by the OS |
| FR-02 | P0 | Verify protocol support before sending any command; unknown devices are discovery-only |
| FR-03 | P0 | Read the real battery level from supported devices without vendor software running |
| FR-04 | P0 | Show multiple devices at once without mixing up devices or duplicating one device across HID interfaces |
| FR-05 | P0 | Distinguish battery unavailable, disconnected, stale and error; never substitute an unreadable value with 0% |
| FR-06 | P1 | Detect hot-plug and reconnect; "receiver present" does not mean "mouse online" |
| FR-07 | P1 | Refresh automatically at a configurable interval, with timeout and backoff |
| FR-08 | P1 | Show a tray icon per selected device with a tooltip containing name and battery status |
| FR-09 | P1 | Toggle the percentage number and per-device icon visibility |
| FR-10 | P1 | Open a status and settings window from the tray menu |
| FR-11 | P1 | Persist configuration across application and OS restarts |
| FR-12 | P1 | Toggle "Start with Windows"; no Windows Service required |
| FR-13 | P1 | Install and uninstall; do not install drivers unless necessary |
| FR-14 | P2 | Per-device alias, icon style, color and low-battery threshold |
| FR-15 | P2 | Low-battery notification without spam; notify again only after rising above and dropping below the threshold |
| FR-16 | P2 | Export a diagnostic log that does not expose serial numbers by default |
| FR-17 | F | Bluetooth LE / Classic and USB wired transports |
| FR-18 | F | Linux platform adapter and desktop integration |
| FR-19 | F | More device categories and protocol providers, keeping existing contracts where possible |

### System Tray Constraints

Windows controls tray icon placement and overflow; the application cannot guarantee that every icon stays visible
or appears in a given order. The percentage on a tray icon is rendered into the icon itself, with the tooltip as a
fallback when DPI or screen size makes it hard to read.

## 6. Non-functional Requirements

| ID | Requirement |
| --- | --- |
| NFR-01 | Local-first: no backend, account or internet connection needed to read batteries |
| NFR-02 | Never change device configuration; only send verified battery/status queries (which may require HID output or feature reports) |
| NFR-03 | Run with standard user privileges where OS and device permissions allow |
| NFR-04 | Never block the UI; support cancellation, bounded timeouts, retries and resource cleanup |
| NFR-05 | Do not poll more often than necessary; measure CPU, memory, input latency and device sleep impact on real hardware |
| NFR-06 | A failing provider must not stop monitoring of other devices |
| NFR-07 | Core must not reference WinForms, Windows HID APIs or Linux-specific APIs directly |
| NFR-08 | Send no hardware data or telemetry off the machine by default |
| NFR-09 | Use versioned configuration and migrate when the schema changes |
| NFR-10 | Check license and attribution before reusing code from open-source projects |

Performance targets are not set as numbers until a POC baseline exists; no claim of "no impact on gaming
performance" may be made without real testing.

## 7. High-Level Architecture

Approach: modular monolith with ports and adapters. OS integration, transport and vendor protocol are separated.
No microservices or dynamic plugin loader in the first phases.

``` mermaid
flowchart TD
    UI[Windows Tray / Settings] --> APP[Application / Monitor Service]
    CLI[Diagnostic CLI] --> APP
    APP --> CORE[Domain Models and Contracts]
    APP --> REG[Provider Registry]
    APP --> STORE[Configuration Port]
    REG --> LOGI[Logitech HID++ Provider]
    REG --> VEND[Vendor-specific Providers]
    LOGI --> HID[HID Transport Port]
    VEND --> HID
    HID --> WIN[Windows HID Adapter]
    HID -. future .-> LINUX[Linux hidraw Adapter]
    REG -. future .-> BT[Bluetooth Battery Provider]
    BT -. future .-> BTP[Bluetooth GATT / OS Adapter]
    STORE --> JSON[Local JSON Store]
```

### Responsibility boundaries

- **Domain:** device identity, battery reading, capabilities, connection state; platform-independent.
- **Application:** discovery orchestration, polling, cache, events, provider selection and lifecycle.
- **Transport:** enumerate/open interfaces, send/receive reports; never interprets vendor-specific battery payloads.
- **Provider:** match supported devices, negotiate protocol, decode battery data; knows nothing about the tray UI.
- **Platform:** OS-specific device enumeration, HID access, startup and notifications.
- **Presentation:** CLI, Windows tray, settings; a Linux UI can be added later on the same application contracts.
- **Infrastructure:** configuration, logging, clock and persistence.

2.4 GHz and wired devices may share the HID transport, but connection mode is a separate dimension from the transport
API. Bluetooth may need GATT or OS battery properties instead of HID, so providers must not be forced to use
`IHidTransport`.

### Contracts (C#)

``` csharp
public interface IDeviceDiscovery
{
    Task<IReadOnlyList<DeviceEndpoint>> DiscoverAsync(CancellationToken ct);
}

public interface IBatteryProvider
{
    string Id { get; }
    bool CanHandle(DeviceEndpoint endpoint);
    Task<IReadOnlyList<PeripheralDevice>> DiscoverDevicesAsync(
        DeviceEndpoint endpoint, CancellationToken ct);
    Task<BatteryReading> ReadBatteryAsync(
        PeripheralDevice device, CancellationToken ct);
}

public interface IHidTransport
{
    Task<IHidSession> OpenAsync(DeviceEndpoint endpoint, HidCollectionInfo collection, CancellationToken ct);
}
```

Provider matching must check interface and capabilities, not brand or VID alone. Requests are serialized per receiver
where the protocol requires it, with session disposal and response correlation handled by the provider.

## 8. Domain Model

| Model | Important fields |
| --- | --- |
| DeviceEndpoint | endpointId, platform, transportKind, VID/PID (nullable), interface metadata |
| PeripheralDevice | deviceId, endpointId, providerId, vendor, model, category, connectionMode, capabilities |
| BatteryReading | deviceId, percentage (nullable), accuracy, chargeState, connectionState, quality, observedAtUtc, errorCode |
| DevicePreferences | deviceId, alias, visible, showPercentageOverride, thresholdOverride, shortName |

Enums:

- ConnectionMode: Receiver2_4GHz, BluetoothLE, BluetoothClassic, Wired, Unknown.
- ChargeState: Charging, Discharging, Full, Unknown, NotApplicable.
- ConnectionState: Online, Offline, Unknown.
- ReadingQuality: Fresh, Stale, Unavailable, Unsupported, Error.

Percentage is 0–100 or null. Coarse battery levels must be flagged as approximate; never invent a precise
percentage. The last successful reading is stored with its timestamp, separately from the current read status.
Identity should stay stable across reconnects as far as the hardware allows, with a fallback when no reliable serial
or device slot exists.

## 9. Configuration

Schema and defaults:

``` json
{
  "schemaVersion": 1,
  "pollIntervalSeconds": 60,
  "startWithOs": false,
  "appearance": {
    "picture": "mouse",
    "showPercentage": true,
    "showShortName": true,
    "colorCoded": true
  },
  "notifications": {
    "enabled": false,
    "lowBatteryThreshold": 20
  },
  "devices": []
}
```

Windows stores the file in the per-user local application data directory; Linux will use a platform-appropriate
config path. The startup setting must reflect the real OS state, not only the JSON value.

## 10. Technology Stack

| Layer | Technology |
| --- | --- |
| Language / runtime | C# / .NET 10 |
| Windows UI | WinForms NotifyIcon + settings form |
| Windows HID | HidSharp |
| Core | Platform-neutral .NET class libraries |
| Configuration | System.Text.Json |
| Tests | xUnit |
| Startup | Per-user Windows startup registration (HKCU Run) |
| Installer | Inno Setup + self-contained publish |
| Linux (future) | hidraw + permissions adapter; tray integration per desktop environment |

Linux tray support differs between desktop environments; StatusNotifierItem/AppIndicator or alternatives must be
evaluated when that phase starts.

## 11. Repository Structure

``` text
├── src/
│   ├── Core/
│   ├── Application/
│   ├── Infrastructure/
│   ├── Providers/
│   │   ├── Logitech/
│   │   ├── Compx/
│   │   └── <Vendor>/        # added after protocol validation
│   ├── Platforms/
│   │   └── Windows/
│   ├── Cli/
│   └── Tray.Windows/
├── tests/
│   └── Unit/
├── installer/
├── docs/
│   ├── protocols/
│   └── compatibility.md
├── CHANGELOG.md
├── README.md
└── REQUIREMENTS.md
```

Linux and Bluetooth modules are added when their implementation starts.

## 12. Implementation Roadmap

### Phase 0 — Hardware discovery

- Confirm Windows version, exact device models, receiver types and firmware versions where possible.
- Build a discovery-only CLI scanner and keep a sanitized device inventory.
- Study protocol documentation and open-source implementations, checking licenses.

Exit: HID interfaces of the target receivers are identified and a compatibility investigation matrix exists.

### Phase 1 — Battery reader POC

- Implement core contracts, the Windows HID adapter and the Logitech provider.
- Investigate non-Logitech protocols (USB capture or vendor WebHID implementations if necessary and appropriate).
- Add a provider for at least one non-Logitech model with a verified protocol.
- Read multiple devices at once, with timeout, offline/stale handling and diagnostic output.

Exit: read real battery levels from mice of at least two brands at the same time over 2.4 GHz on Windows without
vendor software. Otherwise report a partial POC with blockers.

### Phase 2 — Windows MVP

- Tray icons, percentage toggle, device visibility, settings persistence.
- Background polling, hot-plug, startup and installer/uninstaller.
- Test with target hardware and publish the compatibility matrix.

Exit: a user can install, start and check the battery of supported devices without the CLI.

### Phase 3 — Reliability and quality of life

- Low-battery notifications, aliases, icon customization, diagnostics.
- Sleep/resume, reconnect, error isolation, resource profiling.
- More supported models based on test evidence.

### Phase 4 — Expansion (future)

- Bluetooth and wired transports, independent of the Windows UI.
- Linux platform adapter and UI reusing portable domain/application/provider logic.
- More device categories based on the capability model.

## 13. Test & Acceptance Strategy

| Test | Expected result |
| --- | --- |
| Two supported brands connected | Each device shown separately and correctly at the same time |
| Compare with vendor software | Values match within the resolution/tolerance of the protocol, allowing for sampling time |
| Vendor software closed | Supported battery reads still work |
| Mouse sleeps / receiver remains | No fake 0%; show stale/unknown based on evidence |
| Receiver unplug/replug | State changes and monitoring resumes |
| Multiple HID interfaces | No duplicate devices |
| Unknown receiver | No unverified vendor commands are sent |
| Provider timeout | Other devices keep updating |
| Restart application | Preferences persist |
| Windows sign-in | Startup follows the setting |
| DPI / tray overflow | Icons usable within Windows limits; tooltip as fallback |
| Uninstall | Process stopped and startup registration removed; config retention policy communicated |

Unit tests use fake transports and sanitized report fixtures; integration tests must run on Windows with real
hardware. Measure CPU/memory and check input behavior before claiming performance compatibility.

## 14. Risks & Open Questions

| Risk / question | Mitigation / decision needed |
| --- | --- |
| Vendor-specific protocols | Verified per-model support and a compatibility matrix |
| Exact models and receivers of non-Logitech targets unknown | Collect model and receiver identifiers before implementing a provider |
| Device generations differ in protocol support | Capability detection instead of model lists where the protocol allows |
| Windows version / architecture | Confirm OS baseline and x64/ARM64 requirements |
| Receiver firmware differences | Record tested firmware; capability detection |
| Receivers that cache the last level | Detect offline state where the protocol allows; otherwise document as a limitation |
| HID access conflicts | Test with vendor software open and closed; bounded retries |
| Polling wakes a sleeping mouse | Conservative polling; measure real behavior |
| Linux permissions / tray variability | Separate platform adapter; defer implementation |
| Open-source licensing | Decide the project license before reusing code or distributing |

## 15. Definition of Done

**POC:** Phase 1 exit criteria met, with source code, build/run instructions, diagnostic output and documented
limitations.

**MVP:** Phase 2 exit criteria met, with installer, settings persistence, startup toggle, compatibility matrix and
real hardware test results.

**Scalability:** a provider or platform adapter can be added without unnecessary changes to the domain model or
application logic, proven by contract tests and real implementations, not just interfaces.

## 16. Decision Log

| Decision | Status |
| --- | --- |
| Windows + USB 2.4 GHz mice first | Requirement |
| Future Bluetooth, wired and Linux support | Requirement |
| Per-device tray display with configurable percentage | Requirement |
| C# / .NET, WinForms, modular monolith | Adopted |
| CLI-first POC and two-brand acceptance | Adopted; met in 0.1.0 |
| Poll interval 60 s, startup opt-in, alerts opt-in | Adopted defaults |
| Product name "Wireless Mouse Battery Hub" | Adopted |
| Tray picture (mouse / battery / none), number below picture, optional short name | Adopted |
| Level colors: 76–100 green, 51–75 yellow, 26–50 orange, 0–25 red; blue while charging | Adopted |
| Supported OS versions, project license | TBD |

---

This document defines requirements and design. Hardware compatibility and performance are verified only for the
hardware listed in `docs/compatibility.md`.
