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

## Releases

**Søg efter opdateringer** compares the local plugin and USB firmware versions with the latest stable GitHub release. Public plugin and firmware builds will share a version such as `v1.2.1`. Build and validate both on Windows and the rig before marking a release stable. Use immutable releases and keep plugin binaries and firmware assets together under the same tag. The preview checks releases from the menu and leaves installation to the user.

Do not copy personal rig media, network configuration, or ESP32 flash backups into this repository.
