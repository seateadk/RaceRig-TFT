#include "Telemetry.h"

#include <string.h>

Telemetry::Event Telemetry::receive(char character, uint32_t now) {
    if (character == '\r') {
        return Event::None;
    }
    if (character != '\n') {
        if (character < ' ' || character > '~' || length_ >= sizeof(line_) - 1) {
            discard_ = true;
        }
        if (!discard_) {
            line_[length_++] = character;
        }
        return Event::None;
    }

    line_[length_] = '\0';
    length_ = 0;
    if (discard_) {
        discard_ = false;
        return Event::None;
    }
    if (strcmp(line_, "STATUS") == 0) {
        return Event::Status;
    }
    size_t fieldCount;
    if (strncmp(line_, "RR2|", 4) == 0) {
        fieldCount = FieldCount;
    } else if (strncmp(line_, "RR1|", 4) == 0) {
        fieldCount = Gear;
    } else {
        return *line_ ? Event::Command : Event::None;
    }

    char next[FieldCount][kFieldSize]{};
    const char* start = line_ + 4;
    for (size_t field = 0; field < fieldCount; ++field) {
        const char* separator = strchr(start, '|');
        const bool last = field == fieldCount - 1;
        if ((separator == nullptr) != last) {
            return Event::None;
        }
        const size_t size = last ? strlen(start) : static_cast<size_t>(separator - start);
        if (size >= kFieldSize) {
            return Event::None;
        }
        memcpy(next[field], start, size);
        if (!last) {
            start = separator + 1;
        }
    }

    memcpy(fields_, next, sizeof(fields_));
    receivedAt_ = now;
    received_ = true;
    return Event::Frame;
}

bool Telemetry::live(uint32_t now, uint32_t timeoutMs) const {
    return received_ && now - receivedAt_ < timeoutMs;
}

Page Telemetry::session() const {
    const char* name = value(Session);
    if (strcmp(name, "race") == 0) return Page::Race;
    if (strcmp(name, "practice") == 0) return Page::Practice;
    if (strcmp(name, "qualifying") == 0) return Page::Qualifying;
    return Page::Unknown;
}
