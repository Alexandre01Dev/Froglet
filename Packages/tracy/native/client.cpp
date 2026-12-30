// Optional foreign library. No Tracy symbols are referenced by ordinary builds.
#include <tracy/TracyC.h>
#include <chrono>
#include <cstdint>
#include <cstring>
#include <cstdlib>
#include <thread>

namespace {
thread_local TracyCZoneCtx zones[128];
thread_local unsigned depth = 0;
size_t textLength(const char* label) {
    const auto length = std::strlen(label);
    return length < 65535 ? length : 65534;
}
}
extern "C" int64_t frog_trace_start(const char* label) {
    if (depth == 128) return 0;
    const char* setting = std::getenv("FROG_TRACE_DEPTH");
    const int frames = setting ? std::atoi(setting) : 0;
    TracyCZoneS(zone, (frames >= 0 && frames <= 62 ? frames : 0), true);
    TracyCZoneName(zone, label, textLength(label));
    zones[depth++] = zone;
    return depth;
}
extern "C" bool frog_trace_finish() {
    if (!depth) return false;
    const auto zone = zones[--depth];
    TracyCZoneEnd(zone);
    return true;
}
extern "C" void frog_trace_mark(const char* label) { TracyCMessage(label, textLength(label)); }
extern "C" void frog_trace_frame() { TracyCFrameMark; }
extern "C" bool frog_trace_wait(int64_t ms) {
    auto end = std::chrono::steady_clock::now() + std::chrono::milliseconds(ms);
    while (!TracyCIsConnected && std::chrono::steady_clock::now() < end)
        std::this_thread::sleep_for(std::chrono::milliseconds(10));
    return TracyCIsConnected;
}
// A short-lived command can exit while the local capture process is still reading the event queue.
extern "C" void frog_trace_finish_capture() {
    if (TracyCIsConnected) std::this_thread::sleep_for(std::chrono::milliseconds(400));
}
