#pragma once

#include <stddef.h>
#include <stdint.h>

enum class Page : uint8_t { Race, Practice, Qualifying, Unknown };

enum Field : uint8_t {
    Session, SessionId, Position, Lap, Remaining, Fuel, Ahead, Behind, Flag,
    Current, Best, Last, Delta, Sector1, Sector2, Sector3, LapStatus,
    Gear, EngineRpm, ShiftRpm, FieldCount
};

class Telemetry {
public:
    enum class Event { None, Frame, Status, Command };

    Event receive(char character, uint32_t now);
    bool live(uint32_t now, uint32_t timeoutMs = 2500) const;
    const char* value(Field field) const { return fields_[field]; }
    const char* command() const { return line_; }
    void clear() { received_ = false; }
    Page session() const;

private:
    static constexpr size_t kFieldSize = 17;
    char fields_[FieldCount][kFieldSize]{};
    char line_[4 + FieldCount * kFieldSize]{};
    size_t length_ = 0;
    bool discard_ = false;
    bool received_ = false;
    uint32_t receivedAt_ = 0;
};
