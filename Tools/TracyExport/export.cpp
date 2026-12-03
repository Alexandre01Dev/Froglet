// frog-tracy-export — a Tracy capture as the black box's trace.json.
//
//   frog-tracy-export <capture.tracy> <trace.json> [--reason text] [--max-zones n] [--max-memory n]
//
// The output is the format FrogEngine's black box writes (engine_trace.cpp): Chrome trace events, which Perfetto
// opens and Scalpel reads, with the additions Docs/froglet/tracy.md describes ("The trace.json of a diagnosis"): a zone's
// source location in its args, memory events with a call stack (the format's own stackFrames table), lock waits,
// and a "summary" object. Nothing here needs a screen or a running program: the capture file is all it reads.
//
// Tracy (https://github.com/wolfpld/tracy) is BSD 3-clause; this file only uses its server library.

#include <algorithm>
#include <chrono>
#include <cinttypes>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <map>
#include <memory>
#include <string>
#include <thread>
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
    size_t maxZones = 500000;
    size_t maxMemory = 300000;
};

bool parse(int argc, char** argv, Options& o) {
    for (int i = 1; i < argc; ++i) {
        std::string a = argv[i];
        auto value = [&](size_t& into) {
            if (i + 1 >= argc) return false;
            char* end = nullptr;
            unsigned long long v = strtoull(argv[++i], &end, 10);
            if (end == argv[i] || *end) return false;
            into = static_cast<size_t>(v);
            return true;
        };
        if (a == "--reason") { if (i + 1 >= argc) return false; o.reason = argv[++i]; }
        else if (a == "--max-zones") { if (!value(o.maxZones)) return false; }
        else if (a == "--max-memory") { if (!value(o.maxMemory)) return false; }
        else if (!o.capture) o.capture = argv[i];
        else if (!o.output) o.output = argv[i];
        else return false;
    }
    return o.capture && o.output;
}

struct ZoneRow {
    int64_t start, end;
    uint64_t thread;
    int16_t srcloc;
    const tracy::ZoneEvent* zone;
};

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

} // namespace

int main(int argc, char** argv) {
    Options options;
    if (!parse(argc, argv, options)) {
        fprintf(stderr, "usage: frog-tracy-export <capture.tracy> <trace.json> [--reason text] [--max-zones n] [--max-memory n]\n");
        return 2;
    }
    auto file = std::unique_ptr<tracy::FileRead>(tracy::FileRead::Open(options.capture));
    if (!file) {
        fprintf(stderr, "frog-tracy-export: cannot open %s\n", options.capture);
        return 1;
    }
    std::unique_ptr<tracy::Worker> owned;
    try {
        owned = std::make_unique<tracy::Worker>(*file);
    } catch (...) {
        fprintf(stderr, "frog-tracy-export: %s is not a capture this Tracy (%d.%d.%d) reads\n", options.capture,
                tracy::Version::Major, tracy::Version::Minor, tracy::Version::Patch);
        return 1;
    }
    tracy::Worker& worker = *owned;
    while (!worker.AreSourceLocationZonesReady()) std::this_thread::sleep_for(std::chrono::milliseconds(10));

    FILE* out = fopen(options.output, "wb");
    if (!out) {
        fprintf(stderr, "frog-tracy-export: cannot write %s\n", options.output);
        return 1;
    }

    const int64_t t0 = worker.GetFirstTime();
    auto us = [&](int64_t ns) { return (ns > t0 ? ns - t0 : 0) / 1000.0; };
    std::string s;

    // ── zones, and what the summary says of each source location ──────────────────────────────────────────────
    std::vector<ZoneRow> zones;
    struct Site { int16_t srcloc; size_t count; int64_t total, self, max; };
    std::vector<Site> sites;
    size_t zoneCount = 0;
    for (const auto& entry : worker.GetSourceLocationZones()) {
        const auto& site = entry.second;
        if (site.zones.empty()) continue;
        int64_t longest = 0;
        for (const auto& ztd : site.zones) {
            const tracy::ZoneEvent* zone = ztd.Zone();
            const int64_t start = zone->Start();
            const int64_t end = worker.GetZoneEnd(*zone);
            longest = std::max(longest, end - start);
            zones.push_back(ZoneRow{start, end, worker.DecompressThread(ztd.Thread()), entry.first, zone});
        }
        zoneCount += site.zones.size();
        sites.push_back(Site{entry.first, site.zones.size(), site.total, site.selfTotal, longest});
    }
    size_t zonesDropped = 0;
    if (zones.size() > options.maxZones) {
        // Over the budget: the longest zones are kept, since a diagnosis reads those first.
        zonesDropped = zones.size() - options.maxZones;
        std::nth_element(zones.begin(), zones.begin() + options.maxZones, zones.end(),
                         [](const ZoneRow& a, const ZoneRow& b) { return a.end - a.start > b.end - b.start; });
        zones.resize(options.maxZones);
    }
    std::sort(zones.begin(), zones.end(), [](const ZoneRow& a, const ZoneRow& b) {
        return a.start != b.start ? a.start < b.start : a.end > b.end;
    });

    // ── memory ────────────────────────────────────────────────────────────────────────────────────────────────
    struct MemRow { int64_t time; bool isFree; uint64_t ptr, bytes, thread; uint32_t callstack; uint64_t pool; };
    std::vector<MemRow> memory;
    uint64_t allocs = 0, frees = 0, bytesAllocated = 0, leakedBytes = 0, leakedCount = 0, peak = 0;
    for (const auto& pool : worker.GetMemNameMap()) {
        const tracy::MemData& data = *pool.second;
        for (const auto& ev : data.data) {
            ++allocs;
            bytesAllocated += ev.Size();
            memory.push_back(MemRow{ev.TimeAlloc(), false, ev.Ptr(), ev.Size(),
                                    worker.DecompressThread(ev.ThreadAlloc()), ev.CsAlloc(), pool.first});
            if (ev.TimeFree() >= 0) {
                ++frees;
                memory.push_back(MemRow{ev.TimeFree(), true, ev.Ptr(), ev.Size(),
                                        worker.DecompressThread(ev.ThreadFree()), ev.csFree.Val(), pool.first});
            } else {
                ++leakedCount;
                leakedBytes += ev.Size();
            }
        }
    }
    std::stable_sort(memory.begin(), memory.end(), [](const MemRow& a, const MemRow& b) {
        return a.time != b.time ? a.time < b.time : a.isFree && !b.isFree;
    });
    {
        uint64_t live = 0;
        for (const MemRow& row : memory) {
            if (row.isFree) live -= std::min(live, row.bytes);
            else { live += row.bytes; peak = std::max(peak, live); }
        }
    }
    size_t memoryDropped = 0;
    if (memory.size() > options.maxMemory) {
        memoryDropped = memory.size() - options.maxMemory;
        memory.resize(options.maxMemory);   // the first ones in time
    }

    // ── otherData ─────────────────────────────────────────────────────────────────────────────────────────────
    char version[32];
    snprintf(version, sizeof version, "%d.%d.%d", tracy::Version::Major, tracy::Version::Minor, tracy::Version::Patch);
    s = "{\"displayTimeUnit\":\"ms\",\"otherData\":{\"reason\":" + json(options.reason);
    s += ",\"source\":\"tracy\",\"tracy.version\":" + json(version);
    s += ",\"program\":" + json(worker.GetCaptureProgram());
    s += ",\"capture\":" + json(worker.GetCaptureName());
    s += ",\"captured\":" + json(std::to_string(worker.GetCaptureTime()));
    s += ",\"host\":" + json(worker.GetHostInfo());
    s += ",\"zones\":" + json(std::to_string(zoneCount));
    s += ",\"zones.dropped\":" + json(std::to_string(zonesDropped));
    s += ",\"memory.dropped\":" + json(std::to_string(memoryDropped));
    s += "},\"traceEvents\":[\n";
    s += "{\"ph\":\"M\",\"pid\":1,\"tid\":0,\"name\":\"process_name\",\"args\":{\"name\":" + json(worker.GetCaptureProgram()) + "}}";
    fputs(s.c_str(), out);

    for (const tracy::ThreadData* thread : worker.GetThreadData()) {
        char head[96];
        snprintf(head, sizeof head, ",\n{\"ph\":\"M\",\"pid\":1,\"tid\":%" PRIu64 ",\"name\":\"thread_name\",\"args\":{\"name\":", thread->id);
        s = head + json(worker.GetThreadName(thread->id)) + "}}";
        fputs(s.c_str(), out);
    }

    size_t written = 0;
    for (const ZoneRow& row : zones) {
        const tracy::SourceLocation& location = worker.GetSourceLocation(row.srcloc);
        const char* sourceFile = worker.GetString(location.file);
        const char* function = worker.GetString(location.function);
        const char* category = categoryOf(function, sourceFile);
        char head[160];
        snprintf(head, sizeof head, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"%s\",\"name\":",
                 row.thread, us(row.start), (row.end - row.start) / 1000.0, category);
        s = head + json(worker.GetZoneName(*row.zone, location));
        s += ",\"args\":{\"function\":" + json(function) + ",\"file\":" + json(sourceFile) +
             ",\"line\":" + std::to_string(location.line);
        if (worker.HasZoneExtra(*row.zone)) {
            const auto& extra = worker.GetZoneExtra(*row.zone);
            if (extra.text.Active()) s += ",\"text\":" + json(worker.GetString(extra.text));
        }
        s += "}}";
        fputs(s.c_str(), out);
        ++written;
    }

    // ── frames: the main set as "frame", a named set under its own name; tid 0, a frame belongs to no thread ───
    struct FrameStats { std::string name; std::vector<int64_t> durations; };
    std::vector<FrameStats> frameStats;
    for (const tracy::FrameData* set : worker.GetFrames()) {
        const bool base = set == worker.GetFramesBase();
        // Tracy opens the main set by itself: a program that marked no frame has one frame, the whole run.
        if (base && set->frames.size() <= 1) continue;
        FrameStats stats{base ? "frame" : worker.GetString(set->name), {}};
        for (size_t i = 0; i < set->frames.size(); ++i) {
            const int64_t begin = worker.GetFrameBegin(*set, i);
            const int64_t end = worker.GetFrameEnd(*set, i);
            if (end < begin) continue;
            stats.durations.push_back(end - begin);
            char head[128];
            snprintf(head, sizeof head, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":0,\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"frame\",\"name\":",
                     us(begin), (end - begin) / 1000.0);
            s = head + json(stats.name) + "}";
            fputs(s.c_str(), out);
            ++written;
        }
        frameStats.push_back(std::move(stats));
    }

    // ── plots ─────────────────────────────────────────────────────────────────────────────────────────────────
    for (const tracy::PlotData* plot : worker.GetPlots()) {
        if (plot->type != tracy::PlotType::User) continue;   // Tracy's own (memory, CPU): derived, not the program's
        const std::string name = json(worker.GetString(plot->name));
        for (const auto& item : plot->data) {
            double value = item.val;
            if (!(value == value) || value > 1e300 || value < -1e300) value = 0;   // NaN, inf: not JSON
            char head[96], tail[64];
            snprintf(head, sizeof head, ",\n{\"ph\":\"C\",\"pid\":1,\"tid\":0,\"ts\":%.3f,\"name\":", us(item.time.Val()));
            snprintf(tail, sizeof tail, ",\"args\":{\"value\":%.6g}}", value);
            s = head + name + tail;
            fputs(s.c_str(), out);
            ++written;
        }
    }

    // ── messages: the black box's log lines ───────────────────────────────────────────────────────────────────
    size_t messages = 0;
    for (const auto& message : worker.GetMessages()) {
        const char* text = worker.GetString(message->ref);
        char head[128];
        snprintf(head, sizeof head, ",\n{\"ph\":\"i\",\"s\":\"t\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"cat\":\"log\",\"name\":",
                 worker.DecompressThread(message->thread), us(message->time));
        s = head + json(oneLine(text, 80)) + ",\"args\":{\"level\":\"" + level(message->severity) + "\",\"text\":" + json(text) + "}}";
        fputs(s.c_str(), out);
        ++written;
        ++messages;
    }

    // ── memory events ─────────────────────────────────────────────────────────────────────────────────────────
    StackTable stacks;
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
        fputs(s.c_str(), out);
        ++written;
    }

    // ── lock contention: each wait that ended with the lock, as a span on the waiting thread ──────────────────
    size_t lockWaits = 0;
    for (const auto& entry : worker.GetLockMap()) {
        const tracy::LockMap& lock = *entry.second;
        if (!lock.valid) continue;
        std::string name;
        if (lock.customName.Active()) name = worker.GetString(lock.customName);
        else {
            const tracy::SourceLocation& location = worker.GetSourceLocation(lock.srcloc);
            name = worker.GetString(location.name.active ? location.name : location.function);
        }
        std::unordered_map<uint8_t, int64_t> waiting;
        for (const auto& item : lock.timeline) {
            const tracy::LockEvent& ev = *item.ptr;
            if (ev.type == tracy::LockEvent::Type::Wait || ev.type == tracy::LockEvent::Type::WaitShared) {
                waiting[ev.thread] = ev.Time();
            } else if (ev.type == tracy::LockEvent::Type::Obtain || ev.type == tracy::LockEvent::Type::ObtainShared) {
                auto since = waiting.find(ev.thread);
                if (since == waiting.end()) continue;
                const int64_t begin = since->second;
                waiting.erase(since);
                if (ev.thread >= lock.threadList.size()) continue;
                char head[160];
                snprintf(head, sizeof head, ",\n{\"ph\":\"X\",\"pid\":1,\"tid\":%" PRIu64 ",\"ts\":%.3f,\"dur\":%.3f,\"cat\":\"lock\",\"name\":",
                         lock.threadList[ev.thread], us(begin), (ev.Time() - begin) / 1000.0);
                s = head + json("wait " + name) + ",\"args\":{\"lock\":" + std::to_string(entry.first) + "}}";
                fputs(s.c_str(), out);
                ++written;
                ++lockWaits;
            }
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

    // ── summary: over every zone and memory event of the capture, the dropped ones included ───────────────────
    std::sort(sites.begin(), sites.end(), [](const Site& a, const Site& b) { return a.self > b.self; });
    s = ",\"summary\":{\"duration_us\":";
    char number[64];
    snprintf(number, sizeof number, "%.3f", us(worker.GetLastTime()));
    s += number;
    s += ",\"zone_count\":" + std::to_string(zoneCount) + ",\"message_count\":" + std::to_string(messages) +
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
    if (fclose(out) != 0 || failed) {
        fprintf(stderr, "frog-tracy-export: writing %s failed\n", options.output);
        return 1;
    }
    printf("%zu events (%zu zones of %zu, %zu memory events, %zu messages) -> %s\n", written, zones.size(), zoneCount,
           memory.size(), messages, options.output);
    return 0;
}
