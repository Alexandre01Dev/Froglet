// Loaded only in the instrumented child. No Tracy symbols are needed in frog.
#include <tracy/TracyC.h>
#include <arpa/inet.h>
#include <cerrno>
#include <chrono>
#include <csignal>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fcntl.h>
#include <fstream>
#include <spawn.h>
#include <string>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <thread>
#include <unordered_map>
#include <unistd.h>
#include <vector>
#if defined(__APPLE__)
#include <crt_externs.h>
#endif

#define PROVIDER extern "C" __attribute__((visibility("default")))

namespace {
using namespace std::chrono_literals;
using Clock = std::chrono::steady_clock;

struct Location {
    std::string name;
    ___tracy_source_location_data source;
    explicit Location(const char* label) : name(label, strnlen(label, 65534)),
        source{nullptr, name.c_str(), "Froglet", 0, 0} {}
};
struct Frame { uint32_t id; TracyCZoneCtx zone; };

// The viewer requests source locations asynchronously. Nodes and strings must
// stay at the same address until the last request has been answered.
std::unordered_map<uint32_t, Location> locations;
std::vector<Frame> stack;
std::string report, tools;
pid_t collector = -1;
int callDepth;
bool failed = false, windowClosed = false;

int error(const char* reason) {
    std::fprintf(stderr, "canon.tracy-profiler: %s\n", reason);
    return 1;
}

// Ask the kernel for an unused ephemeral port on the loopback interface.
int localPort() {
    int fd = socket(AF_INET, SOCK_STREAM, 0);
    if (fd < 0) return 0;
    sockaddr_in local{};
    local.sin_family = AF_INET;
    local.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    socklen_t len = sizeof local;
    int port = 0;
    if (bind(fd, reinterpret_cast<sockaddr*>(&local), len) == 0 &&
        getsockname(fd, reinterpret_cast<sockaddr*>(&local), &len) == 0)
        port = ntohs(local.sin_port);
    close(fd);
    return port;
}

struct Setting {
    const char* key;
    bool present;
    std::string saved;
    explicit Setting(const char* var) : key(var), present(false) {
        if (const char* value = std::getenv(key)) { saved = value; present = true; }
    }
    ~Setting() {
        if (present) setenv(key, saved.c_str(), 1);
        else unsetenv(key);
    }
};

pid_t launch(const std::string& log, std::vector<std::string> arguments) {
    std::vector<char*> argv;
    for (auto& arg : arguments) argv.push_back(arg.data());
    argv.push_back(nullptr);
    posix_spawn_file_actions_t actions;
    if (posix_spawn_file_actions_init(&actions)) return -1;
    pid_t pid = -1;
#if defined(__APPLE__)
    char** env = *_NSGetEnviron();
#else
    char** env = environ;
#endif
    if (posix_spawn_file_actions_addopen(&actions, STDIN_FILENO, "/dev/null", O_RDONLY, 0) ||
        posix_spawn_file_actions_addopen(&actions, STDOUT_FILENO, log.c_str(), O_WRONLY | O_CREAT | O_EXCL, 0600) ||
        posix_spawn_file_actions_adddup2(&actions, STDOUT_FILENO, STDERR_FILENO) ||
        posix_spawn(&pid, argv[0], &actions, nullptr, argv.data(), env)) pid = -1;
    posix_spawn_file_actions_destroy(&actions);
    return pid;
}

bool waitFor(pid_t pid, std::chrono::seconds limit) {
    if (pid <= 0) return false;
    auto end = Clock::now() + limit;
    int status;
    do {
        auto result = waitpid(pid, &status, WNOHANG);
        if (result == pid) return WIFEXITED(status) && WEXITSTATUS(status) == 0;
        if (result < 0 && errno != EINTR) return false;
        std::this_thread::sleep_for(10ms);
    } while (Clock::now() < end);
    kill(pid, SIGKILL);
    while (waitpid(pid, &status, 0) < 0 && errno == EINTR) {}
    return false;
}

bool nonempty(const std::string& file) {
    struct stat s{};
    return lstat(file.c_str(), &s) == 0 && S_ISREG(s.st_mode) && s.st_size > 0;
}

bool capturedZones() {
    std::ifstream log(report + "/capture.log");
    std::string line;
    while (std::getline(log, line)) {
        if (line.starts_with("Zones: ") && line.size() > 7 && line[7] >= '1' && line[7] <= '9')
            return true;
    }
    return false;
}
}

PROVIDER int frog_profiler_start_v1(const char* bin_dir, const char* output_dir, int seconds, int depth) {
    if (TracyCIsStarted || !bin_dir || !output_dir || *bin_dir != '/' || *output_dir != '/' ||
        seconds < 1 || depth < 0 || depth > 62) return error("Invalid profiler settings.");
    report = output_dir;
    tools = bin_dir;
    callDepth = depth;
    failed = false;
    windowClosed = false;
    struct stat s{};
    for (const char* name : {"/capture.tracy", "/trace.json", "/capture.log", "/convert.log"}) {
        if (lstat((report + name).c_str(), &s) == 0 || errno != ENOENT)
            return error("Choose a fresh report directory.");
    }
    if (access((tools + "/tracy-capture").c_str(), X_OK) ||
        access((tools + "/frog-tracy-export").c_str(), X_OK))
        return error("Install tracy-capture and frog-tracy-export next to this library.");
    int port = localPort();
    if (!port) return error("Cannot reserve a loopback port.");
    auto address = std::to_string(port);
    {
        Setting preservePort("TRACY_PORT"), preserveExit("TRACY_NO_EXIT");
        if (setenv("TRACY_PORT", address.c_str(), 1) || setenv("TRACY_NO_EXIT", "0", 1))
            return error("Cannot configure the local Tracy client.");
        ___tracy_startup_profiler();
    }
    collector = launch(report + "/capture.log", {tools + "/tracy-capture", "-a", "127.0.0.1",
                       "-p", address, "-o", report + "/capture.tracy", "-s", std::to_string(seconds)});
    auto end = Clock::now() + 8s;
    while (collector > 0 && Clock::now() < end) {
        if (TracyCIsConnected) return 0;
        int status;
        auto r = waitpid(collector, &status, WNOHANG);
        if (r == collector || (r < 0 && errno != EINTR)) { collector = -1; break; }
        std::this_thread::sleep_for(10ms);
    }
    waitFor(collector, 0s);
    collector = -1;
    ___tracy_shutdown_profiler();
    return error("Capture could not connect. Check capture.log.");
}

PROVIDER void frog_profiler_enter_v1(uint32_t id, const char* name, uint64_t) {
    if (failed || windowClosed) return;
    if (!TracyCIsConnected) { windowClosed = true; return; }
    auto& site = locations.try_emplace(id, name ? name : "<unnamed>").first->second;
    auto zone = callDepth == 0 ? ___tracy_emit_zone_begin(&site.source, 1)
        : ___tracy_emit_zone_begin_callstack(&site.source, callDepth, 1);
    stack.push_back({id, zone});
}

PROVIDER void frog_profiler_leave_v1(uint32_t id, const char*, uint64_t) {
    if (failed || windowClosed) return;
    if (!TracyCIsConnected) { windowClosed = true; return; }
    if (stack.empty() || stack.back().id != id) { failed = true; return; }
    TracyCZoneEnd(stack.back().zone);
    stack.pop_back();
}

PROVIDER int frog_profiler_stop_v1(int) {
    if (!TracyCIsStarted || collector <= 0) return error("No active capture.");
    if (windowClosed || !TracyCIsConnected) {
        std::fputs("canon.tracy-profiler: Capture ended before the program. Open zones may be truncated. Increase --seconds to include the whole run.\n", stderr);
    } else {
        failed |= !stack.empty();
        TracyCFrameMark;
    }
    // Shutdown drains pending events and serves final symbol requests. Bound
    // the collector even if it stops responding during that handshake.
    bool saved = false;
    std::thread watcher([&] { saved = waitFor(collector, 15s); });
    ___tracy_shutdown_profiler();
    watcher.join();
    collector = -1;
    locations.clear();
    stack.clear();
    if (failed) return error("Unbalanced profiler events.");
    if (!saved || !nonempty(report + "/capture.tracy") || !capturedZones())
        return error("No valid capture with function zones. Check capture.log.");
    auto convert = launch(report + "/convert.log", {tools + "/frog-tracy-export",
                          report + "/capture.tracy", report + "/trace.json"});
    if (!waitFor(convert, 30s) || !nonempty(report + "/trace.json"))
        return error("Cannot write trace.json. Check convert.log.");
    return 0;
}
