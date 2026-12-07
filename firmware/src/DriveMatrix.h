#pragma once

#include <Adafruit_NeoPixel.h>
#include <stdint.h>

class DriveMatrix {
public:
    DriveMatrix();
    void begin();
    void showIntro(uint8_t red);
    void update(uint32_t now, const char* gear, const char* rpm, const char* shiftRpm);
    int8_t gear() const { return gear_; }
    uint8_t rpmSegments() const { return rpmSegments_; }
    bool barVisible() const { return barVisible_; }

private:
    void render();
    void drawGlyph(const uint8_t* rows, uint8_t width, uint8_t x);

    Adafruit_NeoPixel pixels_;
    int8_t gear_ = -2;
    uint8_t rpmSegments_ = 0;
    bool barVisible_ = false;
    bool atShift_ = false;
    uint32_t shiftStartedAt_ = 0;
    bool intro_ = false;
    uint8_t introRed_ = 0;
};
