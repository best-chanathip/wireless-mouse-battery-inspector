# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.2.0] - 2026-12-31

### Added

- Low-battery Windows notifications with a configurable threshold (main window → *Windows notification when battery
  is at or below N %*) and a **Test** button. One alert per discharge; not shown while charging or for mice hidden
  from the tray.

## [0.1.3] - 2026-12-28

### Changed

- Tray percentages use a sharper, larger pixel font, and short names use the available space more effectively.
- Tray icons have less padding; with the number hidden, the short name appears above a larger battery picture.
- Compatibility: the Compx (`25A7:FA7C`) reading has been compared with the vendor app and matches. The vendor app
  refreshes less often, so it can briefly show an older value.

## [0.1.2] - 2026-12-28

### Changed

- Releases ship a single installer (`WirelessMouseBatteryHub-<version>-setup.exe`) instead of an installer plus a
  portable exe, so every user gets an installed app with a Start menu entry and an uninstaller.
- The installer's "Start automatically when I sign in to Windows" option is now ticked by default (it can still be
  unticked during setup or changed later in the app).
- README and release notes explain installing, updating and uninstalling.

## [0.1.1] - 2026-12-28

### Added

- Automated GitHub release pipeline (`.github/workflows/release.yml`): pushing a `vX.Y.Z` tag runs the tests, builds
  the portable exe and the installer, and publishes them with `SHA256SUMS.txt` as a GitHub release.
- Download section in the README linking to the latest release.

### Changed

- The product version now lives in one place, `Directory.Build.props`. `installer/build.ps1` reads it from there and
  writes versioned release files to `artifacts/release`.

## [0.1.0] - 2026-12-28

First release.

### Added

- **Tray app** (`WirelessMouseBatteryHub.exe`) with one tray icon per mouse:
  - picture: mouse (filled by level), battery or none; optional percentage number below the picture;
  - optional per-device short name (up to 2 characters, defaults to the first letter of the model);
  - colors by level: 76–100 green, 51–75 yellow, 26–50 orange, 0–25 red, blue while charging,
    grey for stale/offline values (last known value kept, never shown as 0 %);
  - tooltip with name, level and status.
- **Main window** with live device list, per-device icon visibility, short name and number override,
  icon previews and settings (picture, number, short name, colors, refresh interval, start with Windows).
- **Background monitoring**: configurable refresh interval, per-device timeout and backoff, hot-plug detection,
  periodic rediscovery, failure isolation between providers.
- **Battery providers**:
  - Logitech HID++ 2.0 receivers (UnifiedBattery 0x1004, BatteryStatus 0x1000, BatteryVoltage 0x1001);
  - Compx 2.4 GHz receiver `25A7:FA7C`.
- **Settings** saved to `%LOCALAPPDATA%\WirelessMouseBatteryHub\config.json` with schema versioning, migration and
  backup of unreadable files.
- **Start with Windows** via a per-user registry entry that follows the Task Manager startup toggle.
- **Single instance**: a second launch opens the existing window; `--startup` and `--exit` switches.
- **Diagnostic CLI** (`scan`, `read`, `read --json`, `watch`, `probe-compx`).
- **Installer script** (Inno Setup, per-user, no admin) and self-contained publish script.
- App icon in all common sizes.
- Unit tests with simulated devices, plus requirements, protocol and compatibility documentation.

### Known issues

- Compx receivers keep reporting the last level after the mouse is switched off, so "offline" is not detected.
- The installer has not been tested end-to-end.

[Unreleased]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/compare/v0.2.0...HEAD
[0.2.0]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/compare/v0.1.3...v0.2.0
[0.1.3]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/compare/v0.1.2...v0.1.3
[0.1.2]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/compare/v0.1.1...v0.1.2
[0.1.1]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/compare/v0.1.0...v0.1.1
[0.1.0]: https://github.com/best-chanathip/wireless-mouse-battery-inspector/releases/tag/v0.1.0
