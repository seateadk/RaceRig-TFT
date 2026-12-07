#pragma once

#include <stddef.h>
#include <stdint.h>
#include <memory>

class IntroMedia {
public:
    struct Logo {
        uint16_t width = 0;
        uint16_t height = 0;
        std::unique_ptr<uint8_t[]> pixels;
        bool ready = false;
        size_t size() const { return static_cast<size_t>(width) * height * 2; }
    };

    bool receive(const char* command);
    const Logo& logo(uint8_t slot) const { return logos_[slot - 1]; }
    void abort();

private:
    static constexpr size_t kTotalLimit = 120000;
    Logo logos_[2];
    uint8_t active_ = 0;
    size_t written_ = 0;
    uint32_t expectedCrc_ = 0;
    uint32_t crc_ = 0xFFFFFFFFUL;
    bool begin(const char* arguments);
    bool append(const char* encoded);
    bool finish();
};
