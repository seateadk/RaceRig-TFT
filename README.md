# RaceRig TFT & SimHub

Firmware for a classic ESP32 RaceRig TFT controller and a Windows SimHub plugin. The plugin sends the intro and live driving data over one USB serial port. A connected 8×8 matrix displays gear and RPM after the intro.

## Hardware profile

- ESP32 Dev Module with 4 MB flash. ST7789 240 × 320 SPI display in Mode 3.
- SCL GPIO18, SDA GPIO23, reset GPIO21, DC GPIO22, and CS GPIO27.
- EC11 A/B on GPIO32/33, press on GPIO26, and K0 on GPIO14.
- WS2812-compatible GRB 8×8 matrix on GPIO25. DIN is at the lower right, and each row runs right to left.

## Preview setup

Build the firmware with `pio run -d firmware -e esp32dev`. Upload to the TFT controller with `pio run -d firmware -e esp32dev -t upload --upload-port PORT`.

On Windows, close SimHub, run `simhub\Install-RaceRig-SimHub.cmd` as administrator, then start SimHub and enable **RaceRig Intro**. Pick the TFT COM port in its menu. Add your own MP3 or WAV if you want intro audio. Enter your own WLED URL and enable lights if your separate WLED controller has intro playlist 208 and return preset 200.

## Flash firmware from SimHub

With the TFT connected by USB, wait for **RIG READY** and a TFT version in the **RaceRig Intro** menu. Click **Flash TFT-firmware**, select a RaceRig firmware ZIP, and select `esptool.exe` from the extracted [Espressif Windows release](https://github.com/espressif/esptool/releases/tag/v5.4.0) when prompted. Confirm the COM port and version and leave SimHub open through the update.

The plugin checks the 4 MB ESP32 flash layout and saves a full backup to `%LOCALAPPDATA%\RaceRig\FirmwareBackups`. It writes the application at `0x10000`, then reconnects to check the TFT version. Use PlatformIO for the initial installation on a blank controller.

A firmware ZIP contains only `firmware.bin` (the ESP32 application image that PlatformIO builds) and `firmware.json` at its root. The JSON uses `Schema` set to `1`, `Board` set to `"racerig-tft-esp32dev-4m"`, `Version` set to the version the TFT reports, and `Sha256` set to the hexadecimal SHA-256 of `firmware.bin`.

When GitHub offers a newer TFT version, **Hent og flash TFT-firmware** downloads and validates the package before showing the same confirmation dialog as the local ZIP workflow. The controller must report its current version over USB.

## Intro packs

Select **Importér intropakke** in SimHub and choose the ZIP. SimHub saves the package locally and sends its logos over USB to TFT firmware 1.3 at connection. Wait until the menu reports that the logos are loaded. The current COM port and WLED settings are used for each imported package.

Place `intro.json` and all referenced files at the root of the ZIP.

```json
{
  "Schema": 1,
  "Name": "My intro",
  "First": { "File": "logo-1.rgb565", "Width": 192, "Height": 120 },
  "Second": { "File": "logo-2.rgb565", "Width": 192, "Height": 120 },
  "Sound": "intro.wav"
}
```

Each logo uses big-endian RGB565 and can be up to 320 × 240 pixels. Together the logos can use at most 120,000 bytes. Sound files use MP3 or WAV with a maximum size of 16 MiB. A package can omit either logo or its sound.

## Releases

**RaceRig Intro** checks GitHub when opened. **Søg efter opdateringer** checks again. The newest version can be a stable release (`v1.3.2`) or a preview (`v1.3.2-preview.1`). The tag tracks the plugin version. Name the firmware asset `RaceRig-TFT-X.Y.Z-firmware.zip` so the checker can compare its version independently. **Åbn plugin-udgivelse** opens the download page for a newer plugin. Install the plugin with SimHub closed.

Build and validate both on Windows and the rig before marking a release stable. Use immutable releases and keep plugin and firmware assets together under the same tag.

Do not copy personal rig media, network configuration, or ESP32 flash backups into this repository.
