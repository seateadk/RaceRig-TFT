#include <Adafruit_ST7789.h>
#include <Arduino.h>
#include <SPI.h>
#include <stdlib.h>
#include <string.h>

#include "Telemetry.h"

#ifdef RACERIG_MATRIX_TEST
#include "MatrixTest.h"
#else
#include "DriveMatrix.h"
#include "IntroMedia.h"

#endif

namespace {
constexpr int kClock = 18, kMosi = 23, kReset = 21, kDc = 22, kCs = 27;
constexpr int kEncoderA = 32, kEncoderB = 33, kEncoderPress = 26, kBack = 14;
constexpr uint16_t kBackground = 0x0842;
constexpr uint16_t kCard = 0x1926;
constexpr uint16_t kMuted = 0x9CEF;
constexpr uint16_t kAccent = 0x57DE;

Adafruit_ST7789 display(&SPI, kCs, kDc, kReset);
Telemetry telemetry;
#ifndef RACERIG_MATRIX_TEST
DriveMatrix driveMatrix;
IntroMedia introMedia;
enum class CompanionPhase { Off, Ready, Intro, Race };
CompanionPhase companionPhase = CompanionPhase::Off;
uint32_t lastHostPing = 0;
uint32_t haloStartedAt = 0;
bool haloPulsing = false;
void handleCompanion(const char* cue, uint32_t now);

bool companionOverlay() {
    return companionPhase == CompanionPhase::Ready || companionPhase == CompanionPhase::Intro;
}
#endif
Page automaticPage = Page::Race;
Page manualPage = Page::Unknown;
Page renderedPage = Page::Unknown;
char sessionId[17]{};
bool menuOpen = false;
bool menuDrawn = false;
int selected = 0;
int renderedSelection = -1;

constexpr const char* kPages[] = {"RACE", "PRACTICE", "QUALIFYING"};
constexpr const char* kOptions[] = {"Automatic", "Race", "Practice", "Qualifying"};
constexpr int kOptionCount = sizeof(kOptions) / sizeof(kOptions[0]);

struct Button {
    explicit Button(int inputPin) : pin(inputPin) {}

    int pin;
    bool rawPressed = false;
    bool pressed = false;
    bool held = false;
    uint32_t changedAt = 0;
    uint32_t pressedAt = 0;

    enum Event { None, Click, Hold };

    Event read(uint32_t now) {
        const bool raw = digitalRead(pin) == LOW;
        if (raw != rawPressed) {
            rawPressed = raw;
            changedAt = now;
        }
        if (raw != pressed && now - changedAt >= 25) {
            pressed = raw;
            if (pressed) {
                pressedAt = now;
                held = false;
            } else if (!held) {
                return Click;
            }
        }
        if (raw && pressed && !held && now - pressedAt >= 650) {
            held = true;
            return Hold;
        }
        return None;
    }
};

Button encoderPress{kEncoderPress};
Button back{kBack};
uint8_t lastEncoder = 0;
int encoderMovement = 0;

uint8_t encoderState() {
    return (digitalRead(kEncoderA) << 1) | digitalRead(kEncoderB);
}

int readEncoder() {
    constexpr int8_t movement[] = {0, 1, -1, 0, -1, 0, 0, 1, 1, 0, 0, -1, 0, -1, 1, 0};
    const uint8_t state = encoderState();
    if ((state ^ lastEncoder) == 3) {
        encoderMovement = 0;
    }
    encoderMovement += movement[(lastEncoder << 2) | state];
    lastEncoder = state;
    if (abs(encoderMovement) >= 4) {
        const int direction = encoderMovement < 0 ? 1 : -1;
        encoderMovement = 0;
        return direction;
    }
    return 0;
}

Page activePage() {
    return manualPage == Page::Unknown ? automaticPage : manualPage;
}

void applySession() {
    const Page announced = telemetry.session();
    const char* id = telemetry.value(SessionId);
    if ((announced != Page::Unknown && announced != automaticPage) ||
        (*id && *sessionId && strcmp(id, sessionId) != 0)) {
        manualPage = Page::Unknown;
    }
    if (announced != Page::Unknown) {
        automaticPage = announced;
    }
    if (*id) {
        strcpy(sessionId, id);
    }
}

void readSerial(uint32_t now) {
    for (int budget = 384; budget > 0 && Serial.available(); --budget) {
        switch (telemetry.receive(static_cast<char>(Serial.read()), now)) {
            case Telemetry::Event::Frame:
                applySession();
                break;
            case Telemetry::Event::Status:
                Serial.printf("RACERIG TFT 1.3 PAGE=%s MODE=%s LINK=%s",
                              kPages[static_cast<int>(activePage())],
                              manualPage == Page::Unknown ? "AUTO" : "MANUAL",
                              telemetry.live(now) ? "LIVE" : "WAITING");
#ifndef RACERIG_MATRIX_TEST
                Serial.printf(" GEAR=%d RPM_SEGMENTS=%u BAR_ON=%d",
                              driveMatrix.gear(), static_cast<unsigned>(driveMatrix.rpmSegments()),
                              driveMatrix.barVisible());
#endif
                Serial.println();
                break;
            case Telemetry::Event::Command:
#ifndef RACERIG_MATRIX_TEST
                handleCompanion(telemetry.command(), now);
#endif
                break;
            case Telemetry::Event::None:
                break;
        }
    }
}

void readControls(uint32_t now) {
    const int direction = readEncoder();
    const auto press = encoderPress.read(now);
    const auto backPress = back.read(now);
#ifndef RACERIG_MATRIX_TEST
    if (companionOverlay()) {
        if (press == Button::Click && companionPhase == CompanionPhase::Ready) Serial.println("RACE START");
        if (backPress == Button::Click && companionPhase == CompanionPhase::Intro) Serial.println("RACE CANCEL");
        return;
    }
    if (!menuOpen && companionPhase == CompanionPhase::Race && backPress == Button::Click) {
        Serial.println("RACE CANCEL");
        return;
    }
#endif
    if (press == Button::Hold || backPress == Button::Click) {
        menuOpen = !menuOpen;
        selected = manualPage == Page::Unknown ? 0 : static_cast<int>(manualPage) + 1;
    } else if (menuOpen && press == Button::Click) {
        manualPage = selected == 0 ? Page::Unknown : static_cast<Page>(selected - 1);
        menuOpen = false;
    }
    if (menuOpen) {
        selected = (selected + direction + kOptionCount) % kOptionCount;
    }
}

void textAt(int x, int y, const char* text, uint8_t size, uint16_t foreground) {
    display.setCursor(x, y);
    display.setTextColor(foreground);
    display.setTextSize(size);
    display.print(text);
}

#ifndef RACERIG_MATRIX_TEST
void companionText(const char* label, uint16_t color = ST77XX_WHITE) {
    display.fillScreen(ST77XX_BLACK);
    textAt((display.width() - static_cast<int>(strlen(label)) * 18) / 2, 106, label, 3, color);
}

void companionLogo(const uint8_t* pixels, uint16_t width, uint16_t height, uint16_t background) {
    display.fillScreen(background);
    display.startWrite();
    display.setAddrWindow((display.width() - width) / 2, (display.height() - height) / 2, width, height);
    uint16_t row[320];
    const size_t stride = width * sizeof(uint16_t);
    for (uint16_t y = 0; y < height; ++y) {
        memcpy(row, pixels + y * stride, stride);
        display.writePixels(row, width, true, true);
    }
    display.endWrite();
}

void handleCompanion(const char* cue, uint32_t now) {
    if (strcmp(cue, "PING") == 0) {
        if (companionPhase == CompanionPhase::Off) companionPhase = CompanionPhase::Race;
        lastHostPing = now;
        Serial.println("RACERIG READY");
        Serial.println("RACERIG LIVE READY");
        Serial.println("RACERIG MEDIA READY");
        return;
    }
    if (companionPhase == CompanionPhase::Off) return;
    if (companionPhase == CompanionPhase::Ready && introMedia.receive(cue)) return;

    if (strcmp(cue, "RACE") == 0 || strcmp(cue, "IDLE") == 0) {
        const bool idle = strcmp(cue, "IDLE") == 0;
        companionPhase = idle ? CompanionPhase::Ready : CompanionPhase::Race;
        introMedia.abort();
        haloPulsing = false;
        menuOpen = false;
        renderedPage = Page::Unknown;
        telemetry.clear();
        if (idle) companionText("RIG READY");
        return;
    }

    if (strcmp(cue, "PACK1") == 0 || strcmp(cue, "PACK2") == 0) {
        const auto& logo = introMedia.logo(cue[4] - '0');
        if (logo.ready) companionLogo(logo.pixels.get(), logo.width, logo.height, ST77XX_BLACK);
        else companionText("RACE RIG");
    } else if (strcmp(cue, "TITLE") == 0) companionText("RACE RIG");
    else if (strcmp(cue, "CHECK") == 0) companionText("SYSTEM CHECK");
    else if (strcmp(cue, "READY") == 0) companionText("READY TO RACE");
    else if (strcmp(cue, "GREEN") == 0) companionText("START", ST77XX_GREEN);
    else if (strcmp(cue, "PULSE") == 0) {
        haloStartedAt = now;
        haloPulsing = true;
    } else if (strcmp(cue, "INTRO") != 0) return;

    companionPhase = CompanionPhase::Intro;
    menuOpen = false;
    renderedPage = Page::Unknown;
}

void updateCompanion(uint32_t now) {
    if (companionPhase != CompanionPhase::Off && now - lastHostPing >= 4000) {
        companionPhase = CompanionPhase::Off;
        introMedia.abort();
        haloPulsing = false;
        renderedPage = Page::Unknown;
        telemetry.clear();
    }
    if (!companionOverlay()) return;

    constexpr uint16_t duration = 800;
    const uint32_t elapsed = now - haloStartedAt;
    if (haloPulsing && elapsed >= duration) haloPulsing = false;
    const uint8_t red = haloPulsing ? 255 * (duration - elapsed) / duration : 0;
    driveMatrix.showIntro(red);
}
#endif

struct Tile {
    Field field;
    const char* label;
};

constexpr Tile kRaceTiles[] = {
    {Position, "POSITION"}, {Lap, "LAP"}, {Ahead, "GAP AHEAD"}, {Behind, "GAP BEHIND"},
    {Fuel, "FUEL"}, {Remaining, "TIME LEFT"}, {Current, "LAP TIME"}, {Last, "LAST LAP"}
};
constexpr Tile kPracticeTiles[] = {
    {Current, "LAP TIME"}, {Delta, "LIVE DELTA"}, {Best, "BEST LAP"}, {Last, "LAST LAP"},
    {Sector1, "SECTOR 1"}, {Sector2, "SECTOR 2"}, {Sector3, "SECTOR 3"}, {LapStatus, "LAP STATUS"}
};
constexpr Tile kQualifyingTiles[] = {
    {Current, "LAP TIME"}, {Delta, "LIVE DELTA"}, {Best, "BEST LAP"}, {Remaining, "TIME LEFT"},
    {Sector1, "SECTOR 1"}, {Sector2, "SECTOR 2"}, {Sector3, "SECTOR 3"}, {LapStatus, "LAP STATUS"}
};
constexpr int kTileCount = 8;
char shownValues[kTileCount][17]{};
char shownFooter[32]{};
bool shownManual = false;

void drawMenuRow(int row) {
    const int y = 55 + row * 38;
    const bool active = row == selected;
    display.fillRoundRect(12, y, 296, 32, 5, active ? kAccent : kCard);
    textAt(23, y + 8, kOptions[row], 2, active ? kBackground : ST77XX_WHITE);
}

void drawMenu() {
    if (!menuDrawn) {
        display.fillScreen(kBackground);
        textAt(12, 12, "RaceRig", 3, ST77XX_WHITE);
        textAt(12, 41, "DISPLAY MODE", 1, kMuted);
        for (int row = 0; row < kOptionCount; ++row) {
            drawMenuRow(row);
        }
        textAt(12, 218, "TURN: SELECT   PRESS: APPLY   HOLD: BACK", 1, kMuted);
        menuDrawn = true;
        renderedPage = Page::Unknown;
    } else if (renderedSelection != selected) {
        drawMenuRow(renderedSelection);
        drawMenuRow(selected);
    }
    renderedSelection = selected;
}

void drawDashboard(uint32_t now) {
    const Page page = activePage();
    const Tile* tiles = page == Page::Race ? kRaceTiles :
                        page == Page::Practice ? kPracticeTiles : kQualifyingTiles;
    const bool refresh = renderedPage != page;
    const bool live = telemetry.live(now);
    const bool manual = manualPage != Page::Unknown;
    if (refresh) {
        display.fillScreen(kBackground);
        textAt(10, 10, "RaceRig", 2, ST77XX_WHITE);
        textAt(110, 14, kPages[static_cast<int>(page)], 1, kAccent);
        renderedPage = page;
    }
    if (refresh || manual != shownManual) {
        display.fillRect(260, 12, 56, 10, kBackground);
        textAt(269, 14, manual ? "MANUAL" : "AUTO", 1, kMuted);
        shownManual = manual;
    }
    for (int index = 0; index < kTileCount; ++index) {
        const int x = 10 + (index % 2) * 152;
        const int y = 36 + (index / 2) * 45;
        const Tile& tile = tiles[index];
        const char* value = live && *telemetry.value(tile.field) ? telemetry.value(tile.field) : "--";
        if (refresh) {
            display.fillRoundRect(x, y, 146, 41, 5, kCard);
            textAt(x + 6, y + 4, tile.label, 1, kMuted);
        }
        if (refresh || strcmp(shownValues[index], value) != 0) {
            display.fillRect(x + 6, y + 15, 134, 22, kCard);
            uint16_t color = ST77XX_WHITE;
            if (tile.field == Delta && strcmp(value, "--") != 0) {
                const float delta = strtof(value, nullptr);
                color = delta < 0 ? ST77XX_GREEN : delta > 0 ? ST77XX_RED : ST77XX_WHITE;
            }
            const uint8_t size = strlen(value) > 11 ? 1 : 2;
            textAt(x + 6, y + (size == 2 ? 17 : 22), value, size, color);
            strcpy(shownValues[index], value);
        }
    }
    char footer[sizeof(shownFooter)];
#ifdef RACERIG_MATRIX_TEST
    snprintf(footer, sizeof(footer), "%s", MatrixTest::caption());
#else
    if (live) {
        const char* flag = telemetry.value(Flag);
        snprintf(footer, sizeof(footer), "%s", *flag ? flag : "SIMHUB CONNECTED");
    } else {
        snprintf(footer, sizeof(footer), "WAITING FOR SIMHUB");
    }
#endif
    if (refresh || strcmp(footer, shownFooter) != 0) {
        display.fillRect(0, 218, 320, 22, kBackground);
        uint16_t color = live ? kAccent : kMuted;
        if (strcmp(footer, "YELLOW FLAG") == 0) color = ST77XX_YELLOW;
        if (strcmp(footer, "RED FLAG") == 0) color = ST77XX_RED;
        textAt(10, 224, footer, 1, color);
        textAt(232, 224, "HOLD FOR MENU", 1, kMuted);
        strcpy(shownFooter, footer);
    }
}
}  // namespace

void setup() {
    Serial.setRxBufferSize(1024);
    Serial.begin(115200);
    pinMode(kEncoderA, INPUT_PULLUP);
    pinMode(kEncoderB, INPUT_PULLUP);
    pinMode(kEncoderPress, INPUT_PULLUP);
    pinMode(kBack, INPUT_PULLUP);
    lastEncoder = encoderState();

    SPI.begin(kClock, -1, kMosi, kCs);
    display.init(240, 320, SPI_MODE3);
    display.setSPISpeed(10000000);
    display.setRotation(1);
    display.setTextWrap(false);
#ifdef RACERIG_MATRIX_TEST
    MatrixTest::begin(millis());
#else
    driveMatrix.begin();
#endif
    drawDashboard(millis());
    Serial.println("RACERIG TFT 1.3 READY");
}

void loop() {
    const uint32_t now = millis();
    readControls(now);
    readSerial(now);
#ifdef RACERIG_MATRIX_TEST
    MatrixTest::update(now);
#else
    updateCompanion(now);
    if (companionOverlay()) {
        delay(1);
        return;
    }
    if (telemetry.live(now, 1000)) {
        driveMatrix.update(now, telemetry.value(Gear), telemetry.value(EngineRpm), telemetry.value(ShiftRpm));
    } else {
        driveMatrix.update(now, "", "", "");
    }
#endif
    if (menuOpen) {
        drawMenu();
    } else {
        menuDrawn = false;
        drawDashboard(now);
    }
    delay(1);
}
