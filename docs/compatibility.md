# Compatibility

Results apply only to the hardware that was tested; they are not a guarantee for other models or firmware.
Legend: ✅ verified · ⚠️ works with a limitation · ⏳ not yet tested

## Supported receivers / protocols

| Receiver family | IDs | Provider | Battery read | Vendor software closed | Notes |
| --- | --- | --- | --- | --- | --- |
| Logitech Bolt | `046D:C548`, interface 2 | `logitech-hidpp` | ✅ exact % via UnifiedBattery (0x1004) | ✅ | Value matched Logi Options+ |
| Logitech Unifying / Lightspeed | VID `046D`, HID++ long-report collection | `logitech-hidpp` | ⏳ | ⏳ | Same HID++ 2.0 code path; not tested yet |
| Compx 2.4 GHz receiver | `25A7:FA7C`, interface 1 | `compx` | ⚠️ exact %; matched the vendor app (which refreshes less often, so it can briefly show an older value) | ✅ | The receiver keeps answering with the last level after the mouse is switched off, so "offline" cannot be detected yet |

The Compx receiver `25A7:FA7C` ships with mice from several brands (for example LOGA and Fantech models). Other Compx
receivers (different PIDs) use different layouts and are deliberately **not** contacted until verified.

## Unknown devices

Every other HID device is discovery-only: it is listed by `scan` but never sent a command.

## Reporting a device

1. Run `dotnet run --project src/Cli -- scan` and note the VID:PID and vendor collections (usage pages `FFxx`).
2. Run `dotnet run --project src/Cli -- read` with the mouse on, and again with it switched off.
3. [Open an issue](https://github.com/best-chanathip/wireless-mouse-battery-inspector/issues) with the output, the
   mouse model and what the vendor software shows. Remove serial numbers or paths if any appear.
