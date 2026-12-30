#include <inttypes.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT __attribute__((visibility("default")))
#endif

/* Froglet delivers the events of one session on the program's main thread. */
static FILE *trace;
static int first_event;
static int invalid;
static uint64_t previous_ns;
static uint64_t active_calls;

static void quoted(const char *text) {
    fputc('"', trace);
    for (const unsigned char *p = (const unsigned char *)text; *p; ++p) {
        if (*p < 0x20)
            fprintf(trace, "\\u%04x", (unsigned)*p);
        else {
            if (*p == '"' || *p == '\\') fputc('\\', trace);
            fputc(*p, trace);
        }
    }
    fputc('"', trace);
}

EXPORT int frog_profiler_start_v1(const char *bin_dir, const char *output_dir, int seconds, int depth) {
    (void)bin_dir;
    (void)seconds;
    (void)depth;
    if (trace || !output_dir || !*output_dir) return 1;
    const char suffix[] = "/timeline.json";
    size_t length = strlen(output_dir);
    if (length > SIZE_MAX - sizeof suffix) return 1;
    char *path = malloc(length + sizeof suffix);
    if (!path) return 1;
    memcpy(path, output_dir, length);
    memcpy(path + length, suffix, sizeof suffix);
    trace = fopen(path, "wbx");
    free(path);
    if (!trace) {
        perror("timeline: cannot create timeline.json");
        return 1;
    }
    first_event = 1;
    invalid = 0;
    previous_ns = active_calls = 0;
    if (fputs("{\"traceEvents\":[", trace) == EOF) {
        fclose(trace);
        trace = NULL;
        return 1;
    }
    return 0;
}

static void event(uint32_t id, const char *name, uint64_t ns, char phase) {
    if (!trace || invalid) return;
    if (ns < previous_ns || (phase == 'E' && !active_calls)) {
        invalid = 1;
        return;
    }
    previous_ns = ns;
    if (phase == 'B') ++active_calls;
    else --active_calls;
    if (!first_event) fputc(',', trace);
    first_event = 0;
    /* Chrome uses microseconds. Integer formatting avoids locale-dependent decimal separators. */
    fprintf(trace, "\n{\"cat\":\"froglet\",\"pid\":1,\"tid\":1,\"ph\":\"%c\",\"ts\":%" PRIu64 ".%03" PRIu64
            ",\"args\":{\"functionId\":%" PRIu32 "},\"name\":", phase, ns / 1000, ns % 1000, id);
    quoted(name ? name : "");
    fputc('}', trace);
}

EXPORT void frog_profiler_enter_v1(uint32_t id, const char *name, uint64_t ns) {
    event(id, name, ns, 'B');
}

EXPORT void frog_profiler_leave_v1(uint32_t id, const char *name, uint64_t ns) {
    event(id, name, ns, 'E');
}

EXPORT int frog_profiler_stop_v1(int status) {
    if (!trace) return 1;
    fprintf(trace, "\n],\"otherData\":{\"exitCode\":%d}}\n", status);
    int failed = invalid || active_calls || ferror(trace);
    if (fclose(trace) != 0) failed = 1;
    trace = NULL;
    if (failed) fputs("timeline: invalid or incomplete trace\n", stderr);
    return failed;
}
