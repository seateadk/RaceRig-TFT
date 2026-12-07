#include "IntroMedia.h"

#include <Arduino.h>
#include <mbedtls/base64.h>
#include <new>
#include <string.h>

namespace {
uint32_t crc32(uint32_t crc, const uint8_t* data, size_t count) {
    for (size_t i = 0; i < count; ++i) {
        crc ^= data[i];
        for (int bit = 0; bit < 8; ++bit) {
            crc = (crc >> 1) ^ ((crc & 1) ? 0xEDB88320UL : 0);
        }
    }
    return crc;
}
}

bool IntroMedia::receive(const char* command) {
    if (strncmp(command, "MEDIA ", 6) != 0) return false;
    bool success = false;
    if (strcmp(command, "MEDIA CLEAR") == 0) {
        abort();
        for (auto& logo : logos_) logo = Logo{};
        Serial.println("MEDIA OK 0");
        return true;
    }
    if (strncmp(command, "MEDIA BEGIN ", 12) == 0) success = begin(command + 12);
    else if (strncmp(command, "MEDIA DATA ", 11) == 0) success = append(command + 11);
    else if (strcmp(command, "MEDIA END") == 0) success = finish();
    if (!success) {
        abort();
        Serial.println("MEDIA ERROR");
    }
    return true;
}

void IntroMedia::abort() {
    if (active_) logos_[active_ - 1] = Logo{};
    active_ = 0;
}

bool IntroMedia::begin(const char* arguments) {
    unsigned slot, width, height;
    unsigned long checksum;
    int consumed = 0;
    if (sscanf(arguments, "%u %u %u %8lx%n", &slot, &width, &height, &checksum, &consumed) != 4 ||
        arguments[consumed] != '\0' || slot < 1 || slot > 2 || width < 1 || width > 320 || height < 1 || height > 240) return false;

    abort();
    const size_t size = static_cast<size_t>(width) * height * 2;
    if (size + logos_[2 - slot].size() > kTotalLimit) return false;
    Logo& next = logos_[slot - 1];
    next = Logo{};
    next.pixels.reset(new (std::nothrow) uint8_t[size]);
    if (!next.pixels) return false;
    next.width = width;
    next.height = height;
    active_ = slot;
    written_ = 0;
    expectedCrc_ = checksum;
    crc_ = 0xFFFFFFFFUL;
    Serial.println("MEDIA OK 0");
    return true;
}

bool IntroMedia::append(const char* encoded) {
    if (!active_) return false;
    Logo& next = logos_[active_ - 1];
    uint8_t decoded[216];
    size_t count;
    if (mbedtls_base64_decode(decoded, sizeof(decoded), &count,
                              reinterpret_cast<const uint8_t*>(encoded), strlen(encoded)) != 0 ||
        count == 0 || count > next.size() - written_) return false;
    memcpy(next.pixels.get() + written_, decoded, count);
    crc_ = crc32(crc_, decoded, count);
    written_ += count;
    Serial.printf("MEDIA OK %u\n", static_cast<unsigned>(written_));
    return true;
}

bool IntroMedia::finish() {
    if (!active_) return false;
    Logo& next = logos_[active_ - 1];
    if (written_ != next.size() || (crc_ ^ 0xFFFFFFFFUL) != expectedCrc_) return false;
    next.ready = true;
    Serial.printf("MEDIA STORED %u\n", static_cast<unsigned>(active_));
    active_ = 0;
    return true;
}
