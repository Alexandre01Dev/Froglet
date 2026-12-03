// frog-tracy-export — a Tracy capture as the black box's trace.json.
//
//   frog-tracy-export <capture.tracy> [<trace.json>] [--from <µs>] [--to <µs>] [--min-dur <µs>]
//                     [--max-events <n>] [--max-bytes <n>] [--max-memory <n>] [--reason <text>]
//
// Without an output file (or with "-") the JSON goes to standard output, which is how Scalpel runs it
// (SCALPEL_TRACY_EXPORT). The output is the format FrogEngine's black box writes (engine_trace.cpp): Chrome trace
// events, which Perfetto opens and Scalpel reads, with the additions Docs/froglet/tracy.md describes ("The
// trace.json of a diagnosis"): a zone's source in its args, lock waits and holds, memory events with a call stack
// (the format's own stackFrames table), the places that still hold memory at the end ("memory"), and a "summary".
// It is bounded in events and in bytes, the longest zones kept, so that a reader with limits takes it whole; --from
// and --to ask for a window of the capture. Nothing here needs a screen: the capture file is all it reads.
//
// Tracy (https://github.com/wolfpld/tracy) is BSD 3-clause; this file only uses its server library.

#include <algorithm>
#include <cinttypes>
#include <climits>
#include <functional>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <memory>
#include <string>
#include <unordered_map>
#include <vector>

#include "server/TracyFileRead.hpp"
#include "server/TracyWorker.hpp"
#include "public/common/TracyVersion.hpp"

namespace {

// A JSON string: quotes and control characters escaped, bytes that are not well-formed UTF-8 as U+FFFD.
void appendJson(std::string& out, const char* text) {
    out += '"';
    const unsigned char* p = reinterpret_cast<const unsigned char*>(text ? text : "");
    while (*p) {
        unsigned char c = *p;
        if (c == '"') { out += "\\\""; ++p; }
        else if (c == '\\') { out += "\\\\"; ++p; }
        else if (c == '\n') { out += "\\n"; ++p; }
        else if (c == '\r') { out += "\\r"; ++p; }
        else if (c == '\t') { out += "\\t"; ++p; }
        else if (c < 0x20 || c == 0x7F) { char b[8]; snprintf(b, sizeof b, "\\u%04x", c); out += b; ++p; }
        else if (c < 0x80) { out += static_cast<char>(c); ++p; }
        else {
            int need = (c & 0xE0) == 0xC0 ? 1 : (c & 0xF0) == 0xE0 ? 2 : (c & 0xF8) == 0xF0 ? 3 : -1;
            bool good = need > 0 && c != 0xC0 && c != 0xC1 && c < 0xF5;
            for (int i = 1; good && i <= need; ++i) good = (p[i] & 0xC0) == 0x80;
            if (good) { out.append(reinterpret_cast<const char*>(p), need + 1); p += need + 1; }
            else { out += "\xEF\xBF\xBD"; ++p; }
        }
    }
    out += '"';
}

std::string json(const char* text) { std::string s; appendJson(s, text); return s; }
std::string json(const std::string& text) { return json(text.c_str()); }

// A message as an event's name: its first line, 80 bytes at most (cut on a code point).
std::string oneLine(const char* text, size_t limit) {
    std::string s;
    for (const char* p = text; *p && *p != '\n' && *p != '\r'; ++p) s += *p;
    if (s.size() > limit) {
        size_t cut = limit;
        while (cut > 0 && (static_cast<unsigned char>(s[cut]) & 0xC0) == 0x80) --cut;
        s.resize(cut);
    }
    return s;
}

bool endsWith(const char* text, const char* suffix) {
    size_t a = strlen(text), b = strlen(suffix);
    return a >= b && memcmp(text + a - b, suffix, b) == 0;
}

// What a zone is, from its source location: a Froglet function, a trace.measure, Froglet's runtime, anything else.
const char* categoryOf(const char* function, const char* sourceFile) {
    return strcmp(function, "trace.measure") == 0 ? "measure"
        : endsWith(sourceFile, ".flet") ? "froglet"
        : endsWith(sourceFile, "froglet-rt.c") ? "runtime" : "zone";
}

struct Options {
    const char* capture = nullptr;
    const char* output = nullptr;
    const char* reason = "diagnosis";
    size_t maxEvents = 150000;            // Scalpel's reader takes 200,000 events and 32 MiB of one file
    size_t maxBytes = 24u * 1024 * 1024;
    size_t maxMemory = static_cast<size_t>(-1);   // by default a tenth of maxEvents
    double from = -1, to = -1;            // a window, in µs from the capture's start; -1: none
    double minDur = 0;                    // zones shorter than this many µs are left out
};

bool parse(int argc, char** argv, Options& o) {
    for (int i = 1; i < argc; ++i) {
        std::string a = argv[i];
        auto count = [&](size_t& into) {
            if (i + 1 >= argc) return false;
            char* end = nullptr;
            unsigned long long v = strtoull(argv[++i], &end, 10);
            if (end == argv[i] || *end) return false;
            into = static_cast<size_t>(v);
            return true;
        };
        auto time = [&](double& into) {
            if (i + 1 >= argc) return false;
            char* end = nullptr;
            double v = strtod(argv[++i], &end);
            if (end == argv[i] || *end || !(v >= 0)) return false;
            into = v;
            return true;
        };
        if (a == "--reason") { if (i + 1 >= argc) return false; o.reason = argv[++i]; }
        else if (a == "--max-events") { if (!count(o.maxEvents)) return false; }
        else if (a == "--max-bytes") { if (!count(o.maxBytes)) return false; }
        else if (a == "--max-memory") { if (!count(o.maxMemory)) return false; }
        else if (a == "--from") { if (!time(o.from)) return false; }
        else if (a == "--to") { if (!time(o.to)) return false; }
        else if (a == "--min-dur") { if (!time(o.minDur)) return false; }
        else if (a.size() > 1 && a[0] == '-') return false;
        else if (!o.capture) o.capture = argv[i];
        else if (!o.output) o.output = argv[i];
        else return false;
    }
    if (o.maxMemory == static_cast<size_t>(-1)) o.maxMemory = o.maxEvents / 10;
    return o.capture != nullptr;
}

// The call stacks of the memory events, as the Chrome format's stackFrames tree: one node per (parent, frame).
struct StackTable {
    struct Node { uint32_t parent; std::string name; std::string where; };
    std::vector<Node> nodes{Node{0, "", ""}};   // id 0: no stack
    std::map<std::pair<uint32_t, std::string>, uint32_t> index;
    std::unordered_map<uint32_t, uint32_t> byCallstack;

    uint32_t add(uint32_t parent, const std::string& name, const std::string& where) {
        auto key = std::make_pair(parent, name + '\n' + where);
        auto it = index.find(key);
        if (it != index.end()) return it->second;
        nodes.push_back(Node{parent, name, where});
        return index[key] = static_cast<uint32_t>(nodes.size() - 1);
    }

    // The leaf node of a Tracy call stack (0 without one). Frames go from the outermost to the innermost.
    uint32_t of(const tracy::Worker& worker, uint32_t callstack) {
        if (callstack == 0) return 0;
        auto known = byCallstack.find(callstack);
        if (known != byCallstack.end()) return known->second;
        const auto& frames = worker.GetCallstack(callstack);
        uint32_t node = 0;
        for (size_t i = frames.size(); i-- > 0;) {
            const tracy::CallstackFrameData* data = worker.GetCallstackFrame(frames[i]);
            if (!data) { node = add(node, "?", ""); continue; }
            for (int k = data->size - 1; k >= 0; --k) {   // inlined frames: the last is the outermost
                const auto& frame = data->data[k];
                const char* file = worker.GetString(frame.file);
                std::string where = file ? file : "";
                if (frame.line) where += ":" + std::to_string(frame.line);
                node = add(node, worker.GetString(frame.name), where);
            }
        }
        return byCallstack[callstack] = node;
    }
};

// Where an allocation was made, for the table of what still holds memory: the innermost frame of its call stack that
// is Froglet code (a .flet file), else the innermost frame Tracy resolved to a file, else nothing.
struct Place { std::string zone, file; uint32_t line = 0; };

// A Froglet function's name from the C backend's: flet_<name>_<id>.
std::string frogletName(const char* symbol) {
    std::string name = symbol ? symbol : "";
    if (name.rfind("flet_", 0) != 0) return name;
    size_t end = name.size();
    while (end > 0 && name[end - 1] >= '0' && name[end - 1] <= '9') --end;
    if (end == name.size() || end < 7 || name[end - 1] != '_') return name;
    return name.substr(5, end - 1 - 5);
}

Place placeOf(const tracy::Worker& worker, uint32_t callstack) {
    Place fallback;
    if (callstack == 0) return fallback;
    const auto& frames = worker.GetCallstack(callstack);
    for (size_t i = 0; i < frames.size(); ++i) {   // innermost first
        const tracy::CallstackFrameData* data = worker.GetCallstackFrame(frames[i]);
        if (!data) continue;
        for (int k = 0; k < data->size; ++k) {
            const auto& frame = data->data[k];
            const char* file = worker.GetString(frame.file);
            if (!file || !*file || *file == '[') continue;
            if (endsWith(file, ".flet")) return Place{frogletName(worker.GetString(frame.name)), file, frame.line};
            if (fallback.file.empty() && !endsWith(file, "froglet-tracy.h"))
                fallback = Place{worker.GetString(frame.name), file, frame.line};
        }
    }
    return fallback;
}

const char* level(tracy::MessageSeverity severity) {
    switch (severity) {
        case tracy::MessageSeverity::Trace:
        case tracy::MessageSeverity::Debug: return "debug";
        case tracy::MessageSeverity::Warning: return "warn";
        case tracy::MessageSeverity::Error:
        case tracy::MessageSeverity::Fatal: return "error";
        default: return "info";
    }
}

// One event of the output: when it is, how long, and its JSON. The longest are kept when there are too many.
struct Row { int64_t start, length; std::string text; };

// Keeps the `limit` longest rows (all of them when they fit); answers how many were left out.
size_t keepLongest(std::vector<Row>& rows, size_t limit) {
    if (rows.size() <= limit) return 0;
    const size_t dropped = rows.size() - limit;
    std::nth_element(rows.begin(), rows.begin() + limit, rows.end(),
                     [](const Row& a, const Row& b) { return a.length > b.length; });
    rows.resize(limit);
    return dropped;
}

} // namespace

int main(int argc, char** argv) {
    Options options;
    if (!parse(argc, argv, options)) {
        fprintf(stderr, "usage: frog-tracy-export <capture.tracy> [<trace.json>] [--from <us>] [--to <us>] [--min-dur <us>] "
                        "[--max-events <n>] [--max-bytes <n>] [--max-memory <n>] [--reason <text>]\n");
        return 2;
    }
    // A failure says why on the first line of standard error: that line is what a caller shows (Scalpel does).
    std::unique_ptr<tracy::FileRead> file;
    std::unique_ptr<tracy::Worker> owned;
    auto versionText = [](int version) {
        return std::to_string(version >> 16) + "." + std::to_string((version >> 8) & 0xFF) + "." + std::to_string(version & 0xFF);
    };
    const std::string mine = std::to_string(tracy::Version::Major) + "." + std::to_string(tracy::Version::Minor) + "." +
                             std::to_string(tracy::Version::Patch);
    try {
        file.reset(tracy::FileRead::Open(options.capture));
        if (!file) {
            fprintf(stderr, "frog-tracy-export: cannot open %s\n", options.capture);
            return 1;
        }
        owned = std::make_unique<tracy::Worker>(*file);
    } catch (const tracy::UnsupportedVersion& e) {
        fprintf(stderr, "frog-tracy-export: the capture is of Tracy %s, newer than the Tracy %s this converter is built on\n",
                versionText(e.version).c_str(), mine.c_str());
        return 1;
    } catch (const tracy::LegacyVersion& e) {
        fprintf(stderr, "frog-tracy-export: the capture is of Tracy %s, too old for Tracy %s (update it with Tracy's own tracy-update)\n",
                versionText(e.version).c_str(), mine.c_str());
        return 1;
    } catch (const tracy::LoadFailure& e) {
        fprintf(stderr, "frog-tracy-export: the capture is damaged: %s\n", e.msg.c_str());
        return 1;
    } catch (const std::exception&) {
        fprintf(stderr, "frog-tracy-export: %s is not a Tracy capture (Tracy %s)\n", options.capture, mine.c_str());
        return 1;
    }
    tracy::Worker& worker = *owned;

    const bool toStdout = !options.output || strcmp(options.output, "-") == 0;
    FILE* out = toStdout ? stdout : fopen(options.output, "wb");
    if (!out) {
        fprintf(stderr, "frog-tracy-export: cannot write %s\n", options.output);
        return 1;
    }

    const int64_t t0 = worker.GetFirstTime();
    auto us = [&](int64_t ns) { return (ns > t0 ? ns - t0 : 0) / 1000.0; };
    // The window asked for, in the capture's own nanoseconds; everything when none was.
    const bool windowed = options.to > options.from && options.to >= 0;
    const int64_t wFrom = windowed ? t0 + static_cast<int64_t>(std::max(0.0, options.from) * 1000.0) : INT64_MIN;
    const int64_t wTo = windowed ? t0 + static_cast<int64_t>(options.to * 1000.0) : INT64_MAX;
    auto inWindow = [&](int64_t start, int64_t end) { return end >= wFrom && start <= wTo; };
    const int64_t minDur = static_cast<int64_t>(options.minDur * 1000.0);
    std::string s;
    char number[160];

    // ── zones, and what the summary says of each source location (over the whole capture) ──────────────────────
    std::vector<Row> zones;
    struct Site { int16_t srcloc = 0; size_t count = 0; int64_t total = 0, self = 0, max = 0; };
    std::vector<Site> sites;
    size_t zoneCount = 0, zonesInWindow = 0;
    // Every thread's time line is walked, a zone then the zones inside it: Tracy's own statistics by source location
    // leave out the zones too short for its timer to measure, and a count must be the count.
    std::unordered_map<int16_t, Site> bySite;
    struct Cached { const char* category; const char* function; std::string tail; };
    std::unordered_map<int16_t, Cached> cache;
    struct Level { const tracy::Vector<tracy::short_ptr<tracy::ZoneEvent>>* zones; size_t next; const tracy::ZoneEvent* parent; int64_t inside; };
    auto finish = [&](const tracy::ZoneEvent& zone, int64_t inside) {
        const int64_t length = worker.GetZoneEnd(zone) - zone.Start();
        Site& site = bySite[zone.SrcLoc()];
        site.srcloc = zone.SrcLoc();
        ++site.count;
        site.total += length;
        site.self += std::max<int64_t>(0, length - inside);
        site.max = std::max(site.max, length);
    };
    for (const tracy::ThreadData* thread : worker.GetThreadData()) {
        std::vector<Level> levels{Level{&thread->timeline, 0, nullptr, 0}};
        while (!levels.empty()) {
            Level& level = levels.back();
            if (level.next == level.zones->size()) {
                const tracy::ZoneEvent* parent = level.parent;
                const int64_t inside = level.inside;
                levels.pop_back();
                if (parent) finish(*parent, inside);
                continue;
            }
            const size_t at = level.next++;
            // A vector of zones stored in place ("magic") or of pointers to them: Tracy keeps both.
            const tracy::ZoneEvent& zone = level.zones->is_magic()
                ? (*reinterpret_cast<const tracy::Vector<tracy::ZoneEvent>*>(level.zones))[at]
                : *(*level.zones)[at];
            const int64_t start = zone.Start();
            const int64_t end = worker.GetZoneEnd(zone);
            level.inside += end - start;
            ++zoneCount;
            if (inWindow(start, end)) {
                ++zonesInWindow;
                if (end - start >= minDur) {
                    const tracy::SourceLocation& location = worker.GetSourceLocation(zone.SrcLoc());
                    auto known = cache.find(zone.SrcLoc());
                    if (known == cache.end()) {
                        const char* sourceFile = worker.GetString(location.file);
                        const char* function = worker.GetString(location.function);
                        // What every zone of this location ends with.
                        known = cache.emplace(zone.SrcLoc(), Cached{categoryOf(function, sourceFile), function,
                            ",\"args\":{\"file\":" + json(sourceFile) + ",\"line\":" + std::to_string(location.line)}).first;
                    }
                    const char* name = worker.GetZoneName(zone, location);
                    snprintf(number, sizeof number, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"%s\",\"name\":",
                             thread->id, us(start), (end - start) / 1000.0, known->second.category);
                    std::string text = number + json(name) + known->second.tail;
                    // The function, when the zone goes by another name (a trace.measure, a zone a native library named).
                    if (strcmp(name, known->second.function) != 0) text += ",\"function\":" + json(known->second.function);
                    if (worker.HasZoneExtra(zone)) {
                        const auto& extra = worker.GetZoneExtra(zone);
                        if (extra.text.Active()) text += ",\"text\":" + json(worker.GetString(extra.text));
                    }
                    text += "}}";
                    zones.push_back(Row{start, end - start, std::move(text)});
                }
            }
            if (zone.HasChildren()) levels.push_back(Level{&worker.GetZoneChildren(zone.Child()), 0, &zone, 0});
            else finish(zone, 0);
        }
    }
    for (const auto& entry : bySite) sites.push_back(entry.second);

    // ── frames: the main set as "frame", a named set under its own name; tid 0, a frame belongs to no thread ───
    struct FrameStats { std::string name; std::vector<int64_t> durations; };
    std::vector<FrameStats> frameStats;
    std::vector<Row> frames;
    for (const tracy::FrameData* set : worker.GetFrames()) {
        const bool base = set == worker.GetFramesBase();
        // Tracy opens the main set by itself: a program that marked no frame has one frame, the whole run.
        if (base && set->frames.size() <= 2) continue;
        FrameStats stats{base ? "frame" : worker.GetString(set->name), {}};
        const std::string name = json(stats.name);
        for (size_t i = 0; i < set->frames.size(); ++i) {
            // The main set's first frame is Tracy's own start, before the program ran, and its last is what follows
            // the last mark: neither is a frame of the program.
            if (base && (i == 0 || i + 1 == set->frames.size())) continue;
            const int64_t begin = worker.GetFrameBegin(*set, i);
            const int64_t end = worker.GetFrameEnd(*set, i);
            if (end < begin) continue;
            stats.durations.push_back(end - begin);
            if (!inWindow(begin, end)) continue;
            snprintf(number, sizeof number, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":0,\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"frame\",\"name\":",
                     us(begin), (end - begin) / 1000.0);
            frames.push_back(Row{begin, end - begin, number + name + "}"});
        }
        frameStats.push_back(std::move(stats));
    }

    // ── plots: the program's own (Tracy's memory and CPU plots are derived, not the program's) ────────────────
    std::vector<Row> plots;
    size_t plotPoints = 0;
    for (const tracy::PlotData* plot : worker.GetPlots()) {
        if (plot->type != tracy::PlotType::User) continue;
        for (const auto& item : plot->data) plotPoints += inWindow(item.time.Val(), item.time.Val()) ? 1 : 0;
    }
    // Too many points: every k-th of each plot, so that each keeps its shape.
    const size_t plotBudget = std::max<size_t>(1, options.maxEvents / 5);
    const size_t plotStep = plotPoints > plotBudget ? (plotPoints + plotBudget - 1) / plotBudget : 1;
    for (const tracy::PlotData* plot : worker.GetPlots()) {
        if (plot->type != tracy::PlotType::User) continue;
        const std::string name = json(worker.GetString(plot->name));
        size_t seen = 0;
        for (const auto& item : plot->data) {
            if (!inWindow(item.time.Val(), item.time.Val())) continue;
            if (seen++ % plotStep != 0) continue;
            double value = item.val;
            if (!(value == value) || value > 1e300 || value < -1e300) value = 0;   // NaN, inf: not JSON
            char head[96], tail[64];
            snprintf(head, sizeof head, ",\n{\"ph\":\"C\",\"pid\":1,\"tid\":0,\"ts\":%.3f,\"name\":", us(item.time.Val()));
            snprintf(tail, sizeof tail, ",\"args\":{\"value\":%.6g}}", value);
            plots.push_back(Row{item.time.Val(), 0, head + name + tail});
        }
    }
    const size_t plotsDropped = plotPoints - plots.size();

    // ── messages: the black box's log lines; the first ones when there are too many ───────────────────────────
    std::vector<Row> messages;
    size_t messageCount = 0, messagesDropped = 0;
    for (const auto& message : worker.GetMessages()) {
        ++messageCount;
        if (!inWindow(message->time, message->time)) continue;
        if (messages.size() >= options.maxEvents / 5) { ++messagesDropped; continue; }
        const char* text = worker.GetString(message->ref);
        snprintf(number, sizeof number, ",\n{\"ph\":\"i\",\"s\":\"t\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"cat\":\"log\",\"name\":",
                 worker.DecompressThread(message->thread), us(message->time));
        messages.push_back(Row{message->time, 0, number + json(oneLine(text, 80)) + ",\"args\":{\"level\":\"" + level(message->severity) +
                                                     "\",\"text\":" + json(text) + "}}"});
    }

    // ── locks: each wait that ended with the lock (on the waiting thread) and each hold (on the holding one) ───
    std::vector<Row> locks;
    size_t lockWaits = 0;
    for (const auto& entry : worker.GetLockMap()) {
        const tracy::LockMap& lock = *entry.second;
        if (!lock.valid) continue;
        const tracy::SourceLocation& location = worker.GetSourceLocation(lock.srcloc);
        std::string name = lock.customName.Active() ? worker.GetString(lock.customName)
                                                    : worker.GetString(location.name.active ? location.name : location.function);
        const std::string tail = json(name) + ",\"args\":{\"file\":" + json(worker.GetString(location.file)) + ",\"line\":" +
                                 std::to_string(location.line) + ",\"lock\":" + std::to_string(entry.first) + "}}";
        std::unordered_map<uint8_t, int64_t> waiting, holding;
        auto span = [&](const char* category, uint8_t thread, int64_t begin, int64_t end) {
            if (thread >= lock.threadList.size() || !inWindow(begin, end)) return;
            snprintf(number, sizeof number, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"%s\",\"name\":",
                     lock.threadList[thread], us(begin), (end - begin) / 1000.0, category);
            locks.push_back(Row{begin, end - begin, number + tail});
        };
        for (const auto& item : lock.timeline) {
            const tracy::LockEvent& ev = *item.ptr;
            switch (ev.type) {
                case tracy::LockEvent::Type::Wait:
                case tracy::LockEvent::Type::WaitShared:
                    waiting[ev.thread] = ev.Time();
                    break;
                case tracy::LockEvent::Type::Obtain:
                case tracy::LockEvent::Type::ObtainShared: {
                    auto since = waiting.find(ev.thread);
                    if (since != waiting.end()) {
                        ++lockWaits;
                        span("lock-wait", ev.thread, since->second, ev.Time());
                        waiting.erase(since);
                    }
                    holding[ev.thread] = ev.Time();
                    break;
                }
                case tracy::LockEvent::Type::Release:
                case tracy::LockEvent::Type::ReleaseShared: {
                    auto since = holding.find(ev.thread);
                    if (since != holding.end()) {
                        span("lock-hold", ev.thread, since->second, ev.Time());
                        holding.erase(since);
                    }
                    break;
                }
            }
        }
    }

    // ── memory: every event for the summary; the largest blocks' events in the file; what holds memory at the end
    struct MemRow { int64_t time; bool isFree; uint64_t ptr, bytes, thread; uint32_t callstack; uint64_t pool; };
    std::vector<MemRow> memory;
    uint64_t allocs = 0, frees = 0, bytesAllocated = 0, leakedBytes = 0, leakedCount = 0, peak = 0;
    // "At the start" and "at the end" are the window's when one is asked for, else the capture's.
    const int64_t heldFrom = windowed ? wFrom : t0;
    const int64_t heldTo = windowed ? wTo : INT64_MAX;
    struct Held { Place place; uint64_t bytes = 0, count = 0, atStart = 0; };
    std::map<std::string, Held> held;
    for (const auto& pool : worker.GetMemNameMap()) {
        const tracy::MemData& data = *pool.second;
        for (const auto& ev : data.data) {
            ++allocs;
            bytesAllocated += ev.Size();
            memory.push_back(MemRow{ev.TimeAlloc(), false, ev.Ptr(), ev.Size(),
                                    worker.DecompressThread(ev.ThreadAlloc()), ev.CsAlloc(), pool.first});
            const bool freed = ev.TimeFree() >= 0;
            if (freed) {
                ++frees;
                memory.push_back(MemRow{ev.TimeFree(), true, ev.Ptr(), ev.Size(),
                                        worker.DecompressThread(ev.ThreadFree()), ev.csFree.Val(), pool.first});
            } else {
                ++leakedCount;
                leakedBytes += ev.Size();
            }
            // What this place holds at the end, and what it held at the start: the difference is what it grew by.
            const bool atEnd = ev.TimeAlloc() <= heldTo && (!freed || ev.TimeFree() > heldTo);
            const bool atStart = ev.TimeAlloc() < heldFrom && (!freed || ev.TimeFree() >= heldFrom);
            if (atEnd || atStart) {
                Place place = placeOf(worker, ev.CsAlloc());
                Held& row = held[place.file + ':' + std::to_string(place.line) + ':' + place.zone];
                row.place = std::move(place);
                if (atEnd) { row.bytes += ev.Size(); ++row.count; }
                if (atStart) row.atStart += ev.Size();
            }
        }
    }
    std::stable_sort(memory.begin(), memory.end(), [](const MemRow& a, const MemRow& b) {
        return a.time != b.time ? a.time < b.time : a.isFree && !b.isFree;
    });
    // The bytes each pool holds over time, as a counter "memory.<pool>" ("memory.default" for the unnamed one): a point
    // at each change, every k-th when there are too many, the last always.
    std::vector<Row> memoryCounters;
    const size_t memoryInWindow = static_cast<size_t>(std::count_if(memory.begin(), memory.end(),
        [&](const MemRow& row) { return inWindow(row.time, row.time); }));
    {
        const size_t budget = std::max<size_t>(1, options.maxEvents / 10);
        const size_t step = memoryInWindow > budget ? (memoryInWindow + budget - 1) / budget : 1;
        std::map<uint64_t, uint64_t> livePerPool;
        std::map<uint64_t, std::pair<int64_t, uint64_t>> last;   // the last value of each pool in the window
        uint64_t live = 0;
        size_t seen = 0;
        auto point = [&](uint64_t pool, int64_t time, uint64_t value) {
            snprintf(number, sizeof number, ",\n{\"ph\":\"C\",\"pid\":1,\"tid\":0,\"ts\":%.3f,\"name\":", us(time));
            std::string name = std::string("memory.") + (pool == 0 ? "default" : worker.GetString(pool));
            memoryCounters.push_back(Row{time, 0, number + json(name) + ",\"args\":{\"value\":" + std::to_string(value) + "}}"});
        };
        for (const MemRow& row : memory) {
            uint64_t& mine = livePerPool[row.pool];
            if (row.isFree) { live -= std::min(live, row.bytes); mine -= std::min(mine, row.bytes); }
            else { live += row.bytes; mine += row.bytes; peak = std::max(peak, live); }
            if (!inWindow(row.time, row.time)) continue;
            if (seen++ % step == 0) { point(row.pool, row.time, mine); last.erase(row.pool); }
            else last[row.pool] = {row.time, mine};
        }
        for (const auto& entry : last) point(entry.first, entry.second.first, entry.second.second);
    }
    memory.erase(std::remove_if(memory.begin(), memory.end(), [&](const MemRow& row) { return !inWindow(row.time, row.time); }),
                 memory.end());
    size_t memoryDropped = 0;
    if (memory.size() > options.maxMemory) {
        // The events of the largest blocks, in time order: an allocation and its free have the same size, so both
        // pass or neither does, as far as the bound allows.
        uint64_t threshold = 0;
        if (options.maxMemory > 0) {
            std::vector<uint64_t> sizes;
            sizes.reserve(memory.size());
            for (const MemRow& row : memory) sizes.push_back(row.bytes);
            std::nth_element(sizes.begin(), sizes.begin() + (options.maxMemory - 1), sizes.end(), std::greater<uint64_t>());
            threshold = sizes[options.maxMemory - 1];
        }
        std::vector<MemRow> kept;
        kept.reserve(options.maxMemory);
        for (const MemRow& row : memory) {
            if (kept.size() < options.maxMemory && row.bytes >= threshold) kept.push_back(row);
        }
        memoryDropped = memory.size() - kept.size();
        memory.swap(kept);
    }
    StackTable stacks;
    std::vector<Row> memoryRows;
    memoryRows.reserve(memory.size());
    for (const MemRow& row : memory) {
        const uint32_t stack = stacks.of(worker, row.callstack);
        char line[256];
        snprintf(line, sizeof line,
                 ",\n{\"ph\":\"i\",\"s\":\"t\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"cat\":\"memory\",\"name\":\"%s\","
                 "\"args\":{\"ptr\":\"0x%" PRIx64 "\",\"bytes\":%" PRIu64,
                 row.thread, us(row.time), row.isFree ? "free" : "alloc", row.ptr, row.bytes);
        s = line;
        if (row.pool != 0) s += ",\"pool\":" + json(worker.GetString(row.pool));
        s += "}";
        if (stack != 0) s += ",\"sf\":" + std::to_string(stack);
        s += "}";
        memoryRows.push_back(Row{row.time, 0, s});
    }

    // ── the bounds: frames and locks keep their longest; zones take what is left of the events and of the bytes ─
    const size_t eventsBefore = zonesInWindow + frames.size() + plotPoints + messages.size() + messagesDropped + locks.size() +
                                memoryInWindow + memoryCounters.size();
    const size_t framesDropped = keepLongest(frames, options.maxEvents / 5);
    const size_t locksDropped = keepLongest(locks, options.maxEvents / 10);
    const size_t fixedEvents = frames.size() + plots.size() + messages.size() + locks.size() + memoryRows.size() +
                               memoryCounters.size();
    size_t fixedBytes = 4096;
    for (const auto* rows : {&frames, &plots, &messages, &locks, &memoryRows, &memoryCounters})
        for (const Row& row : *rows) fixedBytes += row.text.size();
    for (const auto& node : stacks.nodes) fixedBytes += node.name.size() + node.where.size() + 48;
    fixedBytes += std::min<size_t>(held.size(), 500) * 256 + std::min<size_t>(sites.size(), 50) * 320;
    std::stable_sort(zones.begin(), zones.end(), [](const Row& a, const Row& b) { return a.length > b.length; });
    size_t keptZones = 0, zoneBytes = 0;
    while (keptZones < zones.size() && fixedEvents + keptZones < options.maxEvents &&
           fixedBytes + zoneBytes + zones[keptZones].text.size() <= options.maxBytes) {
        zoneBytes += zones[keptZones].text.size();
        ++keptZones;
    }
    const size_t zonesDropped = zonesInWindow - keptZones;   // too short (--min-dur) or over the bounds
    zones.resize(keptZones);
    std::stable_sort(zones.begin(), zones.end(), [](const Row& a, const Row& b) {
        return a.start != b.start ? a.start < b.start : a.length > b.length;
    });
    for (auto* rows : {&frames, &locks})
        std::stable_sort(rows->begin(), rows->end(), [](const Row& a, const Row& b) { return a.start < b.start; });

    // ── otherData: the engine's metas are strings; firstUs, lastUs and events are numbers, as Scalpel reads them ─
    char version[32];
    snprintf(version, sizeof version, "%d.%d.%d", tracy::Version::Major, tracy::Version::Minor, tracy::Version::Patch);
    s = "{\"displayTimeUnit\":\"ms\",\"otherData\":{\"reason\":" + json(options.reason);
    s += ",\"source\":\"tracy\",\"tracyVersion\":" + json(version);
    s += ",\"app\":" + json(worker.GetCaptureProgram());
    s += ",\"captureName\":" + json(worker.GetCaptureName());
    s += ",\"captured\":" + json(std::to_string(worker.GetCaptureTime()));
    s += ",\"host\":" + json(worker.GetHostInfo());
    // What the file covers, in µs from the capture's start, and how many events that span has before the bounds.
    snprintf(number, sizeof number, ",\"firstUs\":%.0f,\"lastUs\":%.0f", windowed ? std::max(0.0, options.from) : 0.0,
             windowed ? std::min(options.to, us(worker.GetLastTime())) : us(worker.GetLastTime()));
    s += number;
    s += ",\"events\":" + std::to_string(eventsBefore);
    s += ",\"zones\":" + json(std::to_string(zoneCount));
    s += ",\"zones.dropped\":" + json(std::to_string(zonesDropped));
    s += ",\"memory.dropped\":" + json(std::to_string(memoryDropped));
    s += ",\"plots.dropped\":" + json(std::to_string(plotsDropped));
    s += ",\"messages.dropped\":" + json(std::to_string(messagesDropped));
    s += ",\"frames.dropped\":" + json(std::to_string(framesDropped));
    s += ",\"locks.dropped\":" + json(std::to_string(locksDropped));
    s += "},\"traceEvents\":[\n";
    s += "{\"ph\":\"M\",\"pid\":1,\"tid\":0,\"name\":\"process_name\",\"args\":{\"name\":" + json(worker.GetCaptureProgram()) + "}}";
    fputs(s.c_str(), out);

    for (const tracy::ThreadData* thread : worker.GetThreadData()) {
        snprintf(number, sizeof number, ",\n{\"ph\":\"M\",\"pid\":1,\"tid\":%" PRIu64 ",\"name\":\"thread_name\",\"args\":{\"name\":", thread->id);
        s = number + json(worker.GetThreadName(thread->id)) + "}}";
        fputs(s.c_str(), out);
    }
    size_t written = 0;
    for (const auto* rows : {&zones, &frames, &plots, &messages, &locks, &memoryCounters, &memoryRows}) {
        for (const Row& row : *rows) {
            fputs(row.text.c_str(), out);
            ++written;
        }
    }
    fputs("\n]", out);

    // ── stackFrames (the Chrome format's own table): what the memory events' "sf" name ─────────────────────────
    fputs(",\"stackFrames\":{", out);
    for (size_t id = 1; id < stacks.nodes.size(); ++id) {
        const auto& node = stacks.nodes[id];
        s = id > 1 ? ",\n" : "\n";
        s += "\"" + std::to_string(id) + "\":{\"name\":" + json(node.name) + ",\"category\":" + json(node.where);
        if (node.parent != 0) s += ",\"parent\":\"" + std::to_string(node.parent) + "\"";
        s += "}";
        fputs(s.c_str(), out);
    }
    fputs("\n}", out);

    // ── memory: the places that still hold memory at the end, the largest first (500 at most) ─────────────────
    {
        std::vector<const Held*> rows;
        for (const auto& entry : held)
            if (entry.second.count > 0) rows.push_back(&entry.second);
        std::stable_sort(rows.begin(), rows.end(), [](const Held* a, const Held* b) { return a->bytes > b->bytes; });
        if (rows.size() > 500) rows.resize(500);
        s = ",\"memory\":[";
        for (size_t i = 0; i < rows.size(); ++i) {
            const Held& row = *rows[i];
            if (i) s += ",";
            s += "\n{\"zone\":" + json(row.place.zone.empty() ? std::string("(no call stack)") : row.place.zone) +
                 ",\"file\":" + json(row.place.file) + ",\"line\":" + std::to_string(row.place.line) +
                 ",\"bytes\":" + std::to_string(row.bytes) + ",\"count\":" + std::to_string(row.count) +
                 ",\"grew\":" + std::to_string(static_cast<int64_t>(row.bytes) - static_cast<int64_t>(row.atStart)) + "}";
        }
        s += "\n]";
        fputs(s.c_str(), out);
    }

    // ── summary: over every zone and memory event of the capture, whatever the window and the bounds ──────────
    std::stable_sort(sites.begin(), sites.end(), [](const Site& a, const Site& b) { return a.self != b.self ? a.self > b.self : a.srcloc < b.srcloc; });
    s = ",\"summary\":{\"duration_us\":";
    snprintf(number, sizeof number, "%.3f", us(worker.GetLastTime()));
    s += number;
    s += ",\"zone_count\":" + std::to_string(zoneCount) + ",\"message_count\":" + std::to_string(messageCount) +
         ",\"lock_wait_count\":" + std::to_string(lockWaits) + ",\"zones\":[";
    for (size_t i = 0; i < sites.size() && i < 50; ++i) {
        const tracy::SourceLocation& location = worker.GetSourceLocation(sites[i].srcloc);
        const char* name = worker.GetString(location.name.active ? location.name : location.function);
        if (i) s += ",";
        s += "\n{\"cat\":\"" + std::string(categoryOf(worker.GetString(location.function), worker.GetString(location.file))) +
             "\",\"name\":" + json(name) + ",\"file\":" + json(worker.GetString(location.file)) +
             ",\"line\":" + std::to_string(location.line) + ",\"count\":" + std::to_string(sites[i].count);
        snprintf(number, sizeof number, ",\"total_us\":%.3f,\"self_us\":%.3f,\"max_us\":%.3f}",
                 sites[i].total / 1000.0, sites[i].self / 1000.0, sites[i].max / 1000.0);
        s += number;
    }
    s += "\n],\"memory\":{\"allocs\":" + std::to_string(allocs) + ",\"frees\":" + std::to_string(frees) +
         ",\"bytes_allocated\":" + std::to_string(bytesAllocated) + ",\"peak_bytes\":" + std::to_string(peak) +
         ",\"not_freed_count\":" + std::to_string(leakedCount) + ",\"not_freed_bytes\":" + std::to_string(leakedBytes) + "}";
    s += ",\"frames\":[";
    for (size_t i = 0; i < frameStats.size(); ++i) {
        auto& d = frameStats[i].durations;
        std::sort(d.begin(), d.end());
        auto at = [&](double q) { return d.empty() ? 0.0 : d[static_cast<size_t>(q * (d.size() - 1))] / 1000.0; };
        if (i) s += ",";
        s += "\n{\"name\":" + json(frameStats[i].name) + ",\"count\":" + std::to_string(d.size());
        snprintf(number, sizeof number, ",\"median_us\":%.3f,\"p95_us\":%.3f,\"max_us\":%.3f}", at(0.5), at(0.95), at(1.0));
        s += number;
    }
    s += "\n],\"sources\":[";
    {
        // The source files the capture carries (Tracy fetched them while it captured): Froglet code, readable later.
        std::vector<const char*> files;
        for (const auto& entry : worker.GetSourceFileCache()) files.push_back(entry.first);
        std::sort(files.begin(), files.end(), [](const char* a, const char* b) { return strcmp(a, b) < 0; });
        for (size_t i = 0; i < files.size(); ++i) s += (i ? "," : "") + json(files[i]);
    }
    s += "]}}\n";
    fputs(s.c_str(), out);

    const bool failed = ferror(out) != 0;
    if ((toStdout ? fflush(out) : fclose(out)) != 0 || failed) {
        fprintf(stderr, "frog-tracy-export: writing %s failed\n", toStdout ? "the output" : options.output);
        return 1;
    }
    // On standard error: standard output may be the JSON itself.
    fprintf(stderr, "%zu events (%zu zones of %zu, %zu memory events, %zu messages) -> %s\n", written, zones.size(),
            windowed ? zonesInWindow : zoneCount, memoryRows.size(), messages.size(), toStdout ? "standard output" : options.output);
    return 0;
}
