#include "DriveMatrix.h"

#include <string.h>

#include "PanelGeometry.h"

namespace {
using namespace PanelGeometry;

constexpr uint8_t kGlyphY = 3;
constexpr uint8_t kGlyphHeight = 5;
constexpr uint8_t kIntroBrightness = 48;
constexpr uint32_t kWhite = 0xFFFFFF;
constexpr uint32_t kBarColors[kSide] = {
    0x00FF00, 0x00FF00, 0x00FF00, 0x00FF00,
    0xFFB800, 0xFFB800, 0xFF0000, 0xFF0000
};
constexpr uint8_t kDigits[10][kGlyphHeight] = {
    {7, 5, 5, 5, 7}, {2, 6, 2, 2, 7}, {7, 1, 7, 4, 7}, {7, 1, 7, 1, 7},
    {5, 5, 7, 1, 1}, {7, 4, 7, 1, 7}, {7, 4, 7, 5, 7}, {7, 1, 1, 2, 2},
    {7, 5, 7, 5, 7}, {7, 5, 7, 1, 7}
};
constexpr uint8_t kNeutral[kGlyphHeight] = {0x11, 0x19, 0x15, 0x13, 0x11};
constexpr uint8_t kReverse[kGlyphHeight] = {0x1E, 0x11, 0x1E, 0x14, 0x12};

uint32_t readNumber(const char* text) {
    uint32_t value = 0;
    for (const char* digit = text; *digit; ++digit) {
        if (*digit < '0' || *digit > '9') return 0;
        value = value * 10 + (*digit - '0');
        if (value > 100000) return 0;
    }
    return value;
}

int8_t readGear(const char* text) {
    if (strcmp(text, "N") == 0) return 0;
    if (strcmp(text, "R") == 0) return -1;
    const uint32_t value = readNumber(text);
    return value > 0 && value <= 99 ? static_cast<int8_t>(value) : -2;
}
}  // namespace

DriveMatrix::DriveMatrix() : pixels_(kPixels, kDataPin, NEO_GRB + NEO_KHZ800) {}

void DriveMatrix::begin() {
    pixels_.begin();
    pixels_.setBrightness(kBrightness);
    pixels_.clear();
    pixels_.show();
}

void DriveMatrix::showIntro(uint8_t red) {
    if (intro_ && introRed_ == red) return;
    intro_ = true;
    introRed_ = red;
    pixels_.clear();
    pixels_.setBrightness(kIntroBrightness);
    for (uint8_t x = 0; x < kSide; ++x) {
        pixels_.setPixelColor(indexAt(x, 0), red, 0, 0);
    }
    for (uint8_t y = 1; y < kSide; ++y) {
        pixels_.setPixelColor(indexAt(0, y), red, 0, 0);
        pixels_.setPixelColor(indexAt(kSide - 1, y), red, 0, 0);
    }
    pixels_.show();
}

void DriveMatrix::update(uint32_t now, const char* gear, const char* rpm, const char* shiftRpm) {
    const int8_t nextGear = readGear(gear);
    const uint32_t speed = readNumber(rpm);
    const uint32_t threshold = readNumber(shiftRpm);
    const bool atShift = threshold != 0 && speed >= threshold;
    uint8_t nextSegments = 0;
    if (threshold != 0) {
        nextSegments = atShift ? kSide : (speed * kSide + threshold - 1) / threshold;
    }
    if (atShift && !atShift_) {
        shiftStartedAt_ = now;
    }
    atShift_ = atShift;
    const bool visible = nextSegments != 0 && (!atShift || ((now - shiftStartedAt_) / 180) % 2 == 0);
    if (intro_ || nextGear != gear_ || nextSegments != rpmSegments_ || visible != barVisible_) {
        intro_ = false;
        gear_ = nextGear;
        rpmSegments_ = nextSegments;
        barVisible_ = visible;
        render();
    }
}

void DriveMatrix::drawGlyph(const uint8_t* rows, uint8_t width, uint8_t x) {
    for (uint8_t y = 0; y < kGlyphHeight; ++y) {
        for (uint8_t col = 0; col < width; ++col) {
            if (rows[y] & (1U << (width - 1 - col))) {
                pixels_.setPixelColor(indexAt(x + col, kGlyphY + y), kWhite);
            }
        }
    }
}

void DriveMatrix::render() {
    pixels_.clear();
    pixels_.setBrightness(kBrightness);
    if (barVisible_) {
        for (uint8_t x = 0; x < rpmSegments_; ++x) {
            pixels_.setPixelColor(indexAt(x, 0), kBarColors[x]);
            pixels_.setPixelColor(indexAt(x, 1), kBarColors[x]);
        }
    }
    if (gear_ == 0) {
        drawGlyph(kNeutral, 5, 1);
    } else if (gear_ == -1) {
        drawGlyph(kReverse, 5, 1);
    } else if (gear_ >= 10) {
        drawGlyph(kDigits[gear_ / 10], 3, 0);
        drawGlyph(kDigits[gear_ % 10], 3, 4);
    } else if (gear_ > 0) {
        drawGlyph(kDigits[gear_], 3, 2);
    }
    pixels_.show();
}
