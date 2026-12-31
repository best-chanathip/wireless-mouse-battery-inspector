# Wireless Mouse Battery Hub

See the battery level of all your wireless mice in the Windows system tray, even when they come from different brands, without
keeping each vendor's software running.

![Main window](docs/images/main-window.png)

| Mouse picture + tooltip | Number only | Short name + picture |
| --- | --- | --- |
| ![Mouse icon with tooltip](docs/images/tray-mouse-tooltip.png) | ![Number-only icons](docs/images/tray-number-only.png) | ![Short name with the mouse](docs/images/tray-short-name.png) |

> **Status: 0.2.0.** Windows only, mice on USB 2.4 GHz receivers. See [CHANGELOG.md](CHANGELOG.md).
>
> Repository: <https://github.com/best-chanathip/wireless-mouse-battery-inspector> · [Issues](https://github.com/best-chanathip/wireless-mouse-battery-inspector/issues) · [Releases](https://github.com/best-chanathip/wireless-mouse-battery-inspector/releases)

## Download & install

1. Download **`WirelessMouseBatteryHub-<version>-setup.exe`** from the
   **[latest release](https://github.com/best-chanathip/wireless-mouse-battery-inspector/releases/latest)**.
2. Run it. If Windows SmartScreen says "Windows protected your PC", click **More info → Run anyway**
   (the installer is not code-signed yet).
3. Keep **"Start automatically when I sign in to Windows"** ticked if you want it running after every restart
   (you can change this later in the app).

That's it. The app is installed for your user account (no admin rights, no .NET needed), appears in the Start menu
and starts with Windows if you chose that. You can delete the setup file afterwards. To update, run the newer setup;
your settings are kept. To remove it: **Settings → Apps → Wireless Mouse Battery Hub → Uninstall**.

`SHA256SUMS.txt` in the release lets you verify the download.

## Features

- **One tray icon per mouse.** For each mouse you choose a picture (mouse or battery), the percentage number, or
  both, plus an optional short name such as "M" or "K" so you can tell the mice apart.
- **Color by level:** green 76–100 %, yellow 51–75 %, orange 26–50 %, red 0–25 %, blue while charging.
  Grey means the value is old (the mouse is asleep or out of range), and the last known value is still shown.
- **Hover for details:** the tooltip shows the mouse name, level and status.
- **Several brands at once:** Logitech (HID++ receivers such as Bolt) and Compx-based receivers.
- **Low-battery notifications:** a Windows notification when a mouse drops to your threshold (default 20 %). It is
  shown once per discharge, only for mice shown in the tray, and not while charging; you get another one only after
  the level has gone back above the threshold. Click it to open the main window.
- **Runs quietly in the background:** refreshes every 60 s by default and notices when a receiver is plugged in or
  removed. It can start with Windows.
- **Local and safe:** no account, no internet, no telemetry. It only sends read-only battery queries to devices it
  knows, and never changes mouse settings.
- **Never fakes a value:** if a battery can't be read you see `--` or `?` with a reason, never 0 %.

## Supported devices

| Receiver | Status |
| --- | --- |
| Logitech Bolt (`046D:C548`) | ✅ Tested; exact percentage, matches Logi Options+ |
| Logitech Unifying / Lightspeed | Should work (same HID++ 2.0 protocol), not tested yet |
| Compx 2.4 GHz receiver (`25A7:FA7C`), used by some LOGA and Fantech mice | ✅ Tested; exact percentage, matches the vendor app, with one limitation (see [Known limitations](#known-limitations)) |

Details: [docs/compatibility.md](docs/compatibility.md). To request a new device,
[open an issue](https://github.com/best-chanathip/wireless-mouse-battery-inspector/issues).
Any other device is only listed, never contacted.

## Getting started

### Requirements

- Windows 10 or 11 (x64)
- To build: [.NET 10 SDK](https://dotnet.microsoft.com/download) (`winget install Microsoft.DotNet.SDK.10`)
- To build the installer: [Inno Setup 6](https://jrsoftware.org/isinfo.php)

### Run from source

```powershell
git clone https://github.com/best-chanathip/wireless-mouse-battery-inspector.git
cd wireless-mouse-battery-inspector
dotnet run --project src/Tray.Windows
```

The main window opens and one icon per mouse appears in the tray. Windows may put new icons in the hidden-icons
area (`^`); drag them onto the taskbar to keep them visible.

### Build a standalone app or installer

```powershell
# Portable exe in artifacts\release, for local testing (no .NET install needed)
powershell -ExecutionPolicy Bypass -File installer\build.ps1 -PublishOnly

# Installer + SHA256SUMS.txt in artifacts\release (requires Inno Setup 6)
powershell -ExecutionPolicy Bypass -File installer\build.ps1
```

The installer installs per user (no admin rights, no drivers), can turn on "start with Windows", and on uninstall
stops the app, removes the startup entry and asks whether to keep your settings.

### Releasing a new version

1. Bump `<Version>` in [Directory.Build.props](Directory.Build.props), the single source of the version number.
2. Add a `## [X.Y.Z] - date` section to [CHANGELOG.md](CHANGELOG.md); it becomes the release notes.
3. Commit, then tag and push:

   ```powershell
   git tag vX.Y.Z
   git push origin main vX.Y.Z
   ```

The [Release workflow](.github/workflows/release.yml) runs the tests, builds the installer, and
publishes a GitHub release. It fails if the tag doesn't match `Directory.Build.props` or the changelog section is
missing. To build the files without publishing, run the workflow manually from the *Actions* tab and download them as
an artifact.

## Using the app

- **Left-click** a tray icon to open the main window; **right-click** for *Open*, *Refresh now* and *Exit*.
- In the device list:
  - **In tray:** show or hide that mouse's icon.
  - **Short name:** up to 2 characters (leave empty to use the first letter of the model).
  - **Number:** Default / Show / Hide the percentage for that mouse only.
- Settings:
  - **Picture on tray icon:** Mouse, Battery or None (number only).
  - **Show percentage number:** shows the number below the picture.
  - **Show short name:** shows the short name with the picture.
  - **Color by level**, **Refresh every (seconds)**, **Start with Windows**.
  - **Windows notification when battery is at or below N %:** low-battery alerts; **Test** shows a sample
    notification (if nothing appears, check Focus assist / Do not disturb and *Settings → System → Notifications*).
- Changes apply immediately and are saved to `%LOCALAPPDATA%\WirelessMouseBatteryHub\config.json`.
- Only one copy runs at a time; starting it again just opens the window.

Command-line switches: `--startup` (start in the tray without opening the window) and `--exit` (close a running copy).

At 100 % display scaling, Windows limits tray icons to 16 px. The number uses a crisp, space-efficient font;
choose *Picture: None* and turn off *Show short name* for the largest number. The tooltip always shows the full details.

## Diagnostic CLI

For troubleshooting and adding new devices:

```powershell
dotnet run --project src/Cli -- scan          # list HID devices and their vendor interfaces (sends nothing)
dotnet run --project src/Cli -- scan --all    # include standard mouse/keyboard interfaces
dotnet run --project src/Cli -- read          # find supported mice and read their battery once
dotnet run --project src/Cli -- read --json   # same, as JSON
dotnet run --project src/Cli -- watch --interval 60
```

Example `read` output:

```text
Endpoints:
  046D:C548 MI=2 USB Receiver - supported by logitech-hidpp
  25A7:FA7C MI=1 <product name> - supported by compx

  Logitech <model> [logitech:xxxxxxxxxxxx]: 100% Discharging Online Fresh level=full
  <vendor> <model> [compx:xxxxxxxxxxxx]: 95% Discharging Online Fresh
```

Device ids are short hashes; serial numbers are never shown.

## Known limitations

- **Compx receivers report the last level after the mouse is switched off.** For now the app cannot tell "off"
  from "on" for these mice, so the value may be stale.
- A Logitech mouse that is asleep when the app starts appears within 5 minutes or as soon as it wakes and a receiver
  event occurs.
- Compx mice are identified by the receiver's USB port; moving the receiver to another port creates a new entry.
- The level can move in steps (for example 100 → 95) instead of 1 % at a time. The app shows the number the mouse
  reports without rounding; the step size comes from the mouse firmware. Charging state and level also change only on
  the next refresh (every 60 s by default).
- The installer script has not been tested end-to-end yet.

## How it works

The app is a small modular monolith (ports and adapters):

| Path | Purpose |
| --- | --- |
| `src/Core` | Platform-neutral models and contracts (`IBatteryProvider`, `IHidTransport`, …) |
| `src/Application` | Discovery, polling, timeouts, backoff, last-known values, hot-plug handling, settings model |
| `src/Infrastructure` | Versioned JSON settings store |
| `src/Providers/Logitech` | Logitech HID++ 2.0 battery reader |
| `src/Providers/Compx` | Compx receiver battery reader |
| `src/Platforms/Windows` | HID access (HidSharp), device-change events, startup registration |
| `src/Tray.Windows` | Tray app and main window; `Assets/` holds the app icon |
| `src/Cli` | Diagnostic CLI |
| `tests/Unit` | Unit tests with simulated devices (`dotnet test`) |
| `installer/` | Publish script and Inno Setup script |
| `docs/` | [Protocol notes](docs/protocols), [compatibility](docs/compatibility.md), screenshots |

To support a new receiver, add a provider that implements `IBatteryProvider`, matches the receiver by VID/PID **and**
its HID interface layout, and sends only verified read-only queries. See [REQUIREMENTS.md](REQUIREMENTS.md) for
the full design.

## Credits & licenses

- [HidSharp](https://www.zer7.com/software/hidsharp), Apache License 2.0.
- App icon based on UXWing's "Computer Mouse Icon" (free for personal and commercial use without attribution).
  Regenerate `app.ico` with `src/Tray.Windows/Assets/make-icon.ps1`.
- Compx protocol facts come from public community research (see [docs/protocols/compx.md](docs/protocols/compx.md));
  no third-party code was copied.
- Project license: not decided yet.
