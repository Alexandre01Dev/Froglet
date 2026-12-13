/*
 * froglet-tracy.h — a Froglet program seen by the Tracy profiler (https://github.com/wolfpld/tracy, BSD 3-clause).
 *
 * Only an instrumented build includes this file: `frog run --native --tracy` and `frog diagnose` emit
 * `#include "froglet-tracy.h"` as the first line of the program's unit and build the runtime's own unit with
 * `-include froglet-tracy.h`. A build without the switch never sees it: its unit has no zone, and what std.trace
 * emits for a profiler is under `#ifdef FROGLET_TRACY`, which only this file defines (Docs/froglet/tracy.md, "What it costs").
 *
 * What it gives Tracy:
 *   - one zone per Froglet function, with the Froglet file, line and function name (FROGLET_ZONE_*, written by the
 *     C backend around each function's body);
 *   - std.trace: measure as a named zone, mark as a message, plot as a plot, frame as a frame mark
 *     (froglet_tracy_* below, called by the std.trace natives of FletCDom.cs);
 *   - every allocation and free of the runtime and of the program's unit, with its call stack: malloc, calloc,
 *     realloc and free are routed through the wrappers below for the two units, so nothing in the runtime has to
 *     know about Tracy;
 *   - the cycle collector as a zone, and the count of cells it was asked to look at as a plot;
 *   - each line the program prints as a message (glibc only: standard output is teed, see
 *     froglet_tracy_program_start).
 * The main thread is "Main thread": Tracy names it itself, whatever a program says.
 *
 * A PROFILING BUILD ONLY, NEVER ONE THAT SHIPS: Tracy's protocol has no authentication, and whatever connects to
 * the port can read the process's memory. The client listens on localhost only.
 */
#ifndef FROGLET_TRACY_H
#define FROGLET_TRACY_H

/* Force-included before the runtime: the define froglet-rt.h needs comes before any standard header (froglet-rt.h). */
#if defined(_WIN32) && !defined(_CRT_SECURE_NO_WARNINGS)
#define _CRT_SECURE_NO_WARNINGS
#endif

/* fopencookie, for the tee of standard output; before any system header. */
#if defined(__linux__) && !defined(_GNU_SOURCE)
#define _GNU_SOURCE 1
#endif

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifndef TRACY_ENABLE
#error "froglet-tracy.h is for an instrumented build: compile with -DTRACY_ENABLE and Tracy's public/ on the include path"
#endif
#include <tracy/TracyC.h>

#define FROGLET_TRACY 1

/* How many frames of call stack an allocation and a free carry; 0 sends none (frog diagnose --stack-depth). */
#ifndef FROGLET_TRACY_STACK_DEPTH
#define FROGLET_TRACY_STACK_DEPTH 16
#endif

#if defined(__GNUC__) || defined(__clang__)
#define FROGLET_TRACY_UNUSED __attribute__((unused))
#else
#define FROGLET_TRACY_UNUSED
#endif

/* ---- zones: one per Froglet function ---------------------------------------------------------------------- */

/* At file scope, before the function: where it is in the Froglet source. */
#define FROGLET_ZONE_DECLARE(id, function, file, line) \
    static const struct ___tracy_source_location_data flet_srcloc_##id = { NULL, function, file, line, 0 };
/* After the function's declarations, and at its one way out (the C backend's epilogue). */
#define FROGLET_ZONE_ENTER(id) TracyCZoneCtx flet_zone = ___tracy_emit_zone_begin(&flet_srcloc_##id, 1)
#define FROGLET_ZONE_LEAVE() ___tracy_emit_zone_end(flet_zone)

/* ---- memory: every allocation and free of the two units ----------------------------------------------------- */

FROGLET_TRACY_UNUSED static inline void froglet_tracy_note_alloc(const void *pointer, size_t size) {
#if FROGLET_TRACY_STACK_DEPTH > 0
    ___tracy_emit_memory_alloc_callstack(pointer, size, FROGLET_TRACY_STACK_DEPTH);
#else
    ___tracy_emit_memory_alloc(pointer, size);
#endif
}

FROGLET_TRACY_UNUSED static inline void froglet_tracy_note_free(const void *pointer) {
#if FROGLET_TRACY_STACK_DEPTH > 0
    ___tracy_emit_memory_free_callstack(pointer, FROGLET_TRACY_STACK_DEPTH);
#else
    ___tracy_emit_memory_free(pointer);
#endif
}

FROGLET_TRACY_UNUSED static inline void *froglet_tracy_malloc(size_t size) {
    void *pointer = malloc(size);
    if (pointer != NULL)
        froglet_tracy_note_alloc(pointer, size);
    return pointer;
}

FROGLET_TRACY_UNUSED static inline void *froglet_tracy_calloc(size_t count, size_t size) {
    void *pointer = calloc(count, size);
    if (pointer != NULL)
        froglet_tracy_note_alloc(pointer, count * size);
    return pointer;
}

/* Tracy wants the free before the allocation that takes the same address, so the old block is announced freed
 * first. When realloc fails the old block is still the program's: it is announced again, with a size of 0 since
 * its size is not known here (the program is about to fail with its out-of-memory error anyway). */
FROGLET_TRACY_UNUSED static inline void *froglet_tracy_realloc(void *old, size_t size) {
    if (old != NULL)
        froglet_tracy_note_free(old);
    void *pointer = realloc(old, size);
    if (pointer != NULL)
        froglet_tracy_note_alloc(pointer, size);
    else if (old != NULL && size != 0)
        froglet_tracy_note_alloc(old, 0);
    return pointer;
}

FROGLET_TRACY_UNUSED static inline void froglet_tracy_free(void *pointer) {
    if (pointer != NULL)
        froglet_tracy_note_free(pointer);
    free(pointer);
}

/* From here on, in this unit, the C allocator is the wrappers above. Function-like on purpose: a declaration in a
 * system header included later is left alone only if it was already seen, which <stdlib.h> above guarantees. */
#define malloc(size) froglet_tracy_malloc(size)
#define calloc(count, size) froglet_tracy_calloc(count, size)
#define realloc(pointer, size) froglet_tracy_realloc(pointer, size)
#define free(pointer) froglet_tracy_free(pointer)

/* For an allocator that does not go through malloc (a pool, an arena): the same two events. */
#define FROGLET_TRACY_ALLOC(pointer, size) froglet_tracy_note_alloc(pointer, size)
#define FROGLET_TRACY_FREE(pointer) froglet_tracy_note_free(pointer)

/* ---- the cycle collector (froglet-rt.c) -------------------------------------------------------------------- */

#define FROGLET_TRACE_COLLECTION_BEGIN(roots) \
    static const struct ___tracy_source_location_data froglet_tracy_collect_srcloc = \
        { "collect cycles", "froglet_collect_cycles", "froglet-rt.c", 0, 0x8a5cf5 }; \
    ___tracy_emit_plot_int("froglet cycle roots", (int64_t)(roots)); \
    TracyCZoneCtx froglet_tracy_collect_zone = ___tracy_emit_zone_begin(&froglet_tracy_collect_srcloc, 1)
#define FROGLET_TRACE_COLLECTION_END() ___tracy_emit_zone_end(froglet_tracy_collect_zone)

/* ---- std.trace and the program's start and end ------------------------------------------------------------- */

/* A name Tracy keeps by address (a plot's, a frame's): each distinct text is kept once, for the program's life. */
#define FROGLET_TRACY_MAX_NAMES 256
FROGLET_TRACY_UNUSED static const char *froglet_tracy_intern(const char *text) {
    static char *names[FROGLET_TRACY_MAX_NAMES];
    static int count;
    for (int index = 0; index < count; index++) {
        if (strcmp(names[index], text) == 0)
            return names[index];
    }
    if (count == FROGLET_TRACY_MAX_NAMES)
        return NULL;
    size_t length = strlen(text);
    /* The system allocator itself, not the wrapper: these names are Tracy's, not the program's. */
    char *copy = (char *)(malloc)(length + 1);
    if (copy == NULL)
        return NULL;
    memcpy(copy, text, length + 1);
    names[count++] = copy;
    return copy;
}

/* std.trace's measures: Tracy needs each end given the context of its begin. As many as LilyFrame's host keeps. */
#define FROGLET_TRACY_MAX_MEASURES 64
FROGLET_TRACY_UNUSED static TracyCZoneCtx froglet_tracy_measures[FROGLET_TRACY_MAX_MEASURES];
FROGLET_TRACY_UNUSED static int froglet_tracy_measure_depth;

FROGLET_TRACY_UNUSED static void froglet_tracy_measure_begin(const char *name, const char *file, uint32_t line) {
    int depth = froglet_tracy_measure_depth++;
    if (depth >= FROGLET_TRACY_MAX_MEASURES)
        return;
    static const char function[] = "trace.measure";
    uint64_t location = ___tracy_alloc_srcloc_name(line, file, strlen(file), function, sizeof function - 1,
        name, strlen(name), 0x4caf50);
    froglet_tracy_measures[depth] = ___tracy_emit_zone_begin_alloc(location, 1);
}

FROGLET_TRACY_UNUSED static void froglet_tracy_measure_end(void) {
    if (froglet_tracy_measure_depth <= 0)
        return;
    int depth = --froglet_tracy_measure_depth;
    if (depth < FROGLET_TRACY_MAX_MEASURES)
        ___tracy_emit_zone_end(froglet_tracy_measures[depth]);
}

/* trace.mark(name, detail): one message, "name" or "name: detail". */
FROGLET_TRACY_UNUSED static void froglet_tracy_mark(const char *name, const char *detail) {
    char text[1200];
    int length = detail != NULL && detail[0] != '\0'
        ? snprintf(text, sizeof text, "%s: %s", name, detail)
        : snprintf(text, sizeof text, "%s", name);
    if (length < 0)
        return;
    if ((size_t)length >= sizeof text)
        length = (int)sizeof text - 1;
    ___tracy_emit_logString(TracyMessageSeverityInfo, 0, 0, (size_t)length, text);
}

FROGLET_TRACY_UNUSED static void froglet_tracy_plot(const char *name, double value) {
    const char *kept = froglet_tracy_intern(name);
    if (kept != NULL)
        ___tracy_emit_plot(kept, value);
}

/* trace.frame(): the main frame; trace.frame(name): a frame set of its own. */
FROGLET_TRACY_UNUSED static void froglet_tracy_frame(const char *name) {
    if (name == NULL || name[0] == '\0') {
        ___tracy_emit_frame_mark(NULL);
        return;
    }
    const char *kept = froglet_tracy_intern(name);
    if (kept != NULL)
        ___tracy_emit_frame_mark(kept);
}

/*
 * Each line the program prints, as a Tracy message. glibc only: standard output becomes a stream that writes to the
 * real one and keeps the current line; elsewhere the lines are in the diagnosis report's logs.txt only.
 */
#if defined(__GLIBC__)
FROGLET_TRACY_UNUSED static FILE *froglet_tracy_real_stdout;
FROGLET_TRACY_UNUSED static char froglet_tracy_line[1024];
FROGLET_TRACY_UNUSED static size_t froglet_tracy_line_length;

FROGLET_TRACY_UNUSED static void froglet_tracy_line_flush(void) {
    if (froglet_tracy_line_length > 0)
        ___tracy_emit_logString(TracyMessageSeverityInfo, 0, 0, froglet_tracy_line_length, froglet_tracy_line);
    froglet_tracy_line_length = 0;
}

FROGLET_TRACY_UNUSED static ssize_t froglet_tracy_tee_write(void *cookie, const char *bytes, size_t size) {
    (void)cookie;
    for (size_t index = 0; index < size; index++) {
        if (bytes[index] == '\n')
            froglet_tracy_line_flush();
        else if (froglet_tracy_line_length < sizeof froglet_tracy_line)
            froglet_tracy_line[froglet_tracy_line_length++] = bytes[index];
    }
    size_t written = fwrite(bytes, 1, size, froglet_tracy_real_stdout);
    return written == 0 && size != 0 ? -1 : (ssize_t)written;
}
#endif

FROGLET_TRACY_UNUSED static void froglet_tracy_program_start(void) {
#if defined(__GLIBC__)
    cookie_io_functions_t functions = { NULL, froglet_tracy_tee_write, NULL, NULL };
    FILE *tee = fopencookie(NULL, "w", functions);
    if (tee != NULL) {
        froglet_tracy_real_stdout = stdout;
        setvbuf(tee, NULL, _IOLBF, 0);
        stdout = tee;
    }
#endif
}

FROGLET_TRACY_UNUSED static void froglet_tracy_program_end(void) {
#if defined(__GLIBC__)
    if (froglet_tracy_real_stdout != NULL) {
        fflush(stdout);
        froglet_tracy_line_flush();
        fflush(froglet_tracy_real_stdout);
    }
#endif
}

#endif /* FROGLET_TRACY_H */
