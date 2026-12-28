# Compx (VID 25A7) receiver — battery query

Applies to the Compx receiver `25A7:FA7C`, which ships with mice from several brands (for example LOGA and Fantech).

## HID layout (receiver `25A7:FA7C`, interface 1)

| Collection | Usage page / usage | Reports |
| --- | --- | --- |
| col05 | FF01 / 0000 | input, 17 bytes (reply, report id 0x08/0x09) |
| col07 | FF02 / 0002 | feature, 17 bytes (request, report id 0x08) |
| col02 | FF03 / 0000 | input, 8 bytes (not used) |
| col06 | FF04 / 0002 | feature, 8 bytes (not used) |

Interface 0 is the standard mouse (0001/0002) and is never opened.

## Get power (command 0x04) — the only command sent

Request (SetFeature on FF02:0002):

```text
08 04 00 00 00 00 00 00 00 00 00 00 00 00 00 00 49
                                                ^^ checksum = 0x55 - sum(bytes 0..15)
```

Reply (input on FF01:0000):

```text
09 04 00 xx xx xx LL CC ...
                  LL = level 1..100 (%), CC = 1 charging / 0 not charging
```

Decoder rules: report id 0x08 or 0x09, byte 1 == 0x04, `1 <= LL <= 100`, `CC <= 1`. Level 0 or no reply within
1 s is treated as "no data / mouse offline", never 0%.

## Sources (facts only; no code copied)

- BatteryHub (ferloom/Wireless-Device-Battery-Monitor) commit `795866b`, which cites
  TaskbarVitals (GPL-3.0, `src/drivers/fantech.cpp`, confirmed on the FA7C dongle) and xd5-go-web
  (reverse engineered from Fantech's OemDrv.exe).
- Verified on real hardware with this receiver.

The implementation in `src/Providers/Compx` was written independently from these protocol facts.
