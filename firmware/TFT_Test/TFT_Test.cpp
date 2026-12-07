#include <Adafruit_GFX.h>
#include <Adafruit_ST7789.h>
#include <Arduino.h>
#include <SPI.h>

constexpr int TFT_SCLK = 18, TFT_MOSI = 23, TFT_RST = 21, TFT_DC = 22, TFT_CS = 27;
constexpr int ENC_A = 32, ENC_B = 33, ENC_SW = 26, BUTTON = 14;

Adafruit_ST7789 tft(&SPI, TFT_CS, TFT_DC, TFT_RST);

void setup() {
  Serial.begin(115200);
  pinMode(ENC_A, INPUT_PULLUP);
  pinMode(ENC_B, INPUT_PULLUP);
  pinMode(ENC_SW, INPUT_PULLUP);
  pinMode(BUTTON, INPUT_PULLUP);
  Serial.printf("ST7789 SPI MODE3: SCLK=%d MOSI=%d RES=%d DC=%d CS=%d\n",
                TFT_SCLK, TFT_MOSI, TFT_RST, TFT_DC, TFT_CS);
  SPI.begin(TFT_SCLK, -1, TFT_MOSI, TFT_CS);
  tft.init(240, 320, SPI_MODE3);
  tft.setSPISpeed(10000000);
  tft.setRotation(1);
  Serial.println("ST7789 init commands sent");
}

void loop() {
  const uint16_t colors[] = {ST77XX_RED, ST77XX_GREEN, ST77XX_BLUE, ST77XX_WHITE};
  for (const uint16_t color : colors) {
    tft.fillScreen(color);
    Serial.printf("TFT frame sent: 0x%04X\n", static_cast<unsigned int>(color));
    delay(1500);
  }
  tft.setTextColor(ST77XX_BLACK);
  tft.setTextSize(3);
  tft.setCursor(30, 60);
  tft.println("RaceRig");
  tft.setTextSize(2);
  tft.setCursor(30, 110);
  tft.println("TFT TEST OK");
  delay(3000);
}
