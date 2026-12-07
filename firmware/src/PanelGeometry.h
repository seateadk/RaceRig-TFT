#pragma once

#include <stdint.h>

namespace PanelGeometry {
constexpr int kDataPin = 25;
constexpr uint8_t kSide = 8;
constexpr uint8_t kPixels = kSide * kSide;
constexpr uint8_t kBrightness = 12;

constexpr uint16_t indexAt(uint8_t x, uint8_t y) {
    // With DIN at the lower right, every row runs right to left.
    return (kSide - 1 - y) * kSide + (kSide - 1 - x);
}
}
