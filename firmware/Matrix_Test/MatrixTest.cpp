#include "MatrixTest.h"

#include <Adafruit_NeoPixel.h>
#include <Arduino.h>

#include "PanelGeometry.h"

namespace {
using namespace PanelGeometry;
constexpr uint8_t kRounds = 2;

constexpr uint32_t kRed = 0xFF0000;
constexpr uint32_t kGreen = 0x00FF00;
constexpr uint32_t kBlue = 0x0000FF;
constexpr uint32_t kWhite = 0xFFFFFF;

enum class Pattern : uint8_t { Solid, Even, Odd, ChainEnds, Columns, Scan };

struct Stage {
    const char* label;
    Pattern pattern;
    uint16_t duration;
    uint32_t color;
    uint8_t brightness;
};

constexpr uint16_t kScanStepMs = 100;
constexpr Stage kStages[] = {
    {"MATRIX OFF", Pattern::Solid, 2000, 0, 8},
    {"MATRIX FULL RED", Pattern::Solid, 4500, kRed, 12},
    {"MATRIX FULL GREEN", Pattern::Solid, 4500, kGreen, 12},
    {"MATRIX FULL BLUE", Pattern::Solid, 4500, kBlue, 12},
    {"MATRIX WHITE LOW", Pattern::Solid, 3500, kWhite, 6},
    {"MATRIX WHITE LOAD", Pattern::Solid, 6500, kWhite, 12},
    {"MATRIX CHECKER A", Pattern::Even, 4000, kWhite, 12},
    {"MATRIX CHECKER B", Pattern::Odd, 4000, kWhite, 12},
    {"MATRIX CHAIN CORNERS", Pattern::ChainEnds, 7500, 0, 24},
    {"MATRIX EIGHT STRIPES", Pattern::Columns, 6500, 0, 12},
    {"MATRIX SCAN 0-63", Pattern::Scan, kPixels * kScanStepMs, kWhite, 24},
    {"MATRIX OFF CHECK", Pattern::Solid, 2500, 0, 8},
};

constexpr uint8_t kStageCount = sizeof(kStages) / sizeof(kStages[0]);
Adafruit_NeoPixel pixels(kPixels, kDataPin, NEO_GRB + NEO_KHZ800);
uint8_t stageIndex = 0;
uint8_t roundNumber = 1;
uint8_t scanIndex = 0;
uint32_t startedAt = 0;
uint32_t scanChangedAt = 0;

void startStage(uint32_t now) {
    const Stage& stage = kStages[stageIndex];
    startedAt = now;
    scanIndex = 0;
    scanChangedAt = now;
    pixels.clear();
    pixels.setBrightness(stage.brightness);

    switch (stage.pattern) {
        case Pattern::Solid:
            pixels.fill(stage.color);
            break;
        case Pattern::Even:
        case Pattern::Odd:
            for (uint8_t x = 0; x < kSide; ++x) {
                for (uint8_t y = 0; y < kSide; ++y) {
                    if ((x + y) % 2 == (stage.pattern == Pattern::Odd)) {
                        pixels.setPixelColor(indexAt(x, y), stage.color);
                    }
                }
            }
            break;
        case Pattern::ChainEnds:
            pixels.setPixelColor(0, kRed);
            pixels.setPixelColor(7, kGreen);
            pixels.setPixelColor(56, kBlue);
            pixels.setPixelColor(63, kWhite);
            break;
        case Pattern::Columns:
            for (uint8_t x = 0; x < kSide; ++x) {
                constexpr uint32_t stripeColors[] = {kRed, kGreen, kBlue, kWhite};
                pixels.fill(stripeColors[x % 4], x * kSide, kSide);
            }
            break;
        case Pattern::Scan:
            pixels.setPixelColor(0, stage.color);
            break;
    }
    pixels.show();
    Serial.printf("RACERIG %s ROUND=%u\n", stage.label, static_cast<unsigned>(roundNumber));
}
}  // namespace

void MatrixTest::begin(uint32_t now) {
    pixels.begin();
    Serial.printf("RACERIG MATRIX START GPIO=%d PIXELS=%u\n", kDataPin, static_cast<unsigned>(kPixels));
    startStage(now);
}

void MatrixTest::update(uint32_t now) {
    if (stageIndex == kStageCount) return;

    const Stage& stage = kStages[stageIndex];
    const uint32_t elapsed = now - startedAt;
    if (stage.pattern == Pattern::Scan) {
        // Advance only one pixel per update so a busy TFT cannot skip addresses.
        if (now - scanChangedAt < kScanStepMs) return;
        if (scanIndex < kPixels - 1) {
            scanChangedAt = now;
            pixels.setPixelColor(scanIndex, 0);
            pixels.setPixelColor(++scanIndex, stage.color);
            pixels.show();
            return;
        }
    }
    if (elapsed < stage.duration) return;

    ++stageIndex;
    if (stageIndex == kStageCount) {
        if (roundNumber == kRounds) {
            Serial.println("RACERIG MATRIX COMPLETE");
            return;
        }
        ++roundNumber;
        stageIndex = 0;
    }
    startStage(now);
}

const char* MatrixTest::caption() {
    return stageIndex == kStageCount ? "MATRIX TEST COMPLETE" : kStages[stageIndex].label;
}
