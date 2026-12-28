/* std.http's server in a native program: Froglet/StandardLibrary/Http/ is what it does, answer by answer, and Serve in
 * Tools/FrogCli/Cli.Run.cs is how a program that listens goes on until it is told to stop. Included by fletllvm-full-rt.c.
 *
 * Everything runs on the program's own thread. `listen` binds at once, so that whoever connects while the program still
 * runs its first statements waits in the system's queue. When those are over, and what they left running with them, `main`
 * calls fletllvm_http_serve: one loop that polls every socket, none of which ever blocks, and between two polls answers the
 * requests that are whole, one after the other, each handler and all that it left running included. A program that makes no HttpServer never gets here.
 * An answer that stays open for events is one more socket of that loop: a handler adds to what waits for it and goes on.
 *
 * What a client sends is counted before it is kept: a head, its fields, a body and the time each may take have the bounds
 * of HttpServerLimits.Default. A request whose end could be read in two ways is refused. */
#if !defined(__wasm__)

#include <signal.h>
#include <time.h>
#if defined(_WIN32)
#include <io.h>
typedef SOCKET FletLlvmHttpSocket;
typedef WSAPOLLFD FletLlvmHttpPoll;
#define FLETLLVM_HTTP_NO_SOCKET INVALID_SOCKET
#else
#include <arpa/inet.h>
#include <net/if.h>
#include <netinet/in.h>
#include <netinet/tcp.h>
#include <poll.h>
#include <sys/resource.h>
#include <sys/socket.h>
typedef int FletLlvmHttpSocket;
typedef struct pollfd FletLlvmHttpPoll;
#define FLETLLVM_HTTP_NO_SOCKET (-1)
#endif

#define FLETLLVM_HTTP_MAX_HEAD 16384u
#define FLETLLVM_HTTP_MAX_FIELDS 100u
#define FLETLLVM_HTTP_MAX_BODY (1024u * 1024u)
/* The hash of a Map is known: names chosen to collide make each one cost as much as all those before it. */
#define FLETLLVM_HTTP_MAX_PAIRS 10000u
#define FLETLLVM_HTTP_MAX_CONNECTIONS 256
#define FLETLLVM_HTTP_MAX_REQUESTS 1000
#define FLETLLVM_HTTP_BACKLOG 512
#define FLETLLVM_HTTP_MAX_DISCARDED (1024u * 1024u)
/* Answers open for events, for one server: they are not among its connections, which those of everybody else are. */
#define FLETLLVM_HTTP_MAX_STREAMS 1024
#define FLETLLVM_HTTP_MAX_EVENT (1024u * 1024u)
/* What may wait for a visitor who takes nothing, besides the event being taken. */
#define FLETLLVM_HTTP_MAX_WAITING (256u * 1024u)
/* Milliseconds. */
#define FLETLLVM_HTTP_HEAD_TIME 10000u
#define FLETLLVM_HTTP_IDLE_TIME 5000u
#define FLETLLVM_HTTP_BODY_TIME 30000u
#define FLETLLVM_HTTP_HANDLER_TIME 30000u
#define FLETLLVM_HTTP_WRITE_TIME 30000u
#define FLETLLVM_HTTP_REFUSAL_TIME 5000u
#define FLETLLVM_HTTP_LINGER_TIME 2000u
/* An open answer on which nothing was sent for so long gets a comment, which tells the ways between that it is alive, and
 * this side when it is not. */
#define FLETLLVM_HTTP_PULSE_TIME 15000u
/* Nanoseconds: what the handlers of one turn of the loop may take, but for the one that passes it. */
#define FLETLLVM_HTTP_TURN 5000000u

#define FLETLLVM_HTTP_INVALID "FLET3002"
#define FLETLLVM_HTTP_REFUSED "FLET3006"
#define FLETLLVM_HTTP_NOT_LISTENING "FLET3201"
#define FLETLLVM_HTTP_FINISHED "FLET3202"

/* ── Texts ───────────────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmHttpSlice {
    const uint8_t *at;
    size_t length;
} FletLlvmHttpSlice;

static bool fletllvm_http_is_token(FletLlvmHttpSlice text) {
    for (size_t i = 0; i < text.length; i++) {
        uint8_t c = text.at[i];
        bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        if (!letter && !(c >= '0' && c <= '9') && (c == 0 || strchr("!#$%&'*+-.^_`|~", c) == NULL))
            return false;
    }
    return text.length > 0;
}

static uint8_t fletllvm_http_lower(uint8_t c) { return c >= 'A' && c <= 'Z' ? (uint8_t)(c + 32) : c; }

/* Whether two texts are the same but for the case of their ASCII letters. */
static bool fletllvm_http_alike(FletLlvmHttpSlice a, FletLlvmHttpSlice b) {
    if (a.length != b.length)
        return false;
    for (size_t i = 0; i < a.length; i++)
        if (fletllvm_http_lower(a.at[i]) != fletllvm_http_lower(b.at[i]))
            return false;
    return true;
}

static bool fletllvm_http_is(FletLlvmHttpSlice text, const char *wanted) {
    return fletllvm_http_alike(text, (FletLlvmHttpSlice){ (const uint8_t *)wanted, strlen(wanted) });
}

static bool fletllvm_http_same(FletLlvmHttpSlice a, FletLlvmHttpSlice b) {
    return a.length == b.length && (a.length == 0 || memcmp(a.at, b.at, a.length) == 0);
}

/* As string.Trim takes the blanks of a Latin-1 text. */
static FletLlvmHttpSlice fletllvm_http_trimmed(FletLlvmHttpSlice text) {
#define FLETLLVM_HTTP_BLANK(C) (((C) >= 0x09 && (C) <= 0x0D) || (C) == 0x20 || (C) == 0x85 || (C) == 0xA0)
    while (text.length > 0 && FLETLLVM_HTTP_BLANK(text.at[0])) {
        text.at++;
        text.length--;
    }
    while (text.length > 0 && FLETLLVM_HTTP_BLANK(text.at[text.length - 1]))
        text.length--;
#undef FLETLLVM_HTTP_BLANK
    return text;
}

/* What comes before the next `separator`, which goes too; all of it when there is none. */
static FletLlvmHttpSlice fletllvm_http_cut(FletLlvmHttpSlice *rest, uint8_t separator) {
    FletLlvmHttpSlice first = *rest;
    const uint8_t *found = rest->length > 0 ? (const uint8_t *)memchr(rest->at, separator, rest->length) : NULL;
    if (found != NULL)
        first.length = (size_t)(found - rest->at);
    size_t gone = first.length + (found != NULL);
    rest->at += gone;
    rest->length -= gone;
    return first;
}

static int fletllvm_http_hex(uint8_t c) {
    return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
}

static bool fletllvm_http_is_utf8(const uint8_t *bytes, size_t length) {
    for (size_t at = 0; at < length;) {
        size_t from = at;
        /* U+FFFD stands for what cannot be read, unless it is what is written there. */
        if (froglet_utf8_next(bytes, length, &at) == 0xFFFDu && (at - from != 3 || memcmp(bytes + from, "\xEF\xBF\xBD", 3) != 0))
            return false;
    }
    return true;
}

/* Decodes the percent escapes of `text` into `to`, which has room for as many bytes; `plus`: a '+' is a space, as in a
 * form. False for a malformed escape, or bytes that are not UTF-8. */
static bool fletllvm_http_decode(FletLlvmHttpSlice text, bool plus, uint8_t *to, size_t *length) {
    size_t made = 0;
    for (size_t i = 0; i < text.length; i++) {
        uint8_t c = text.at[i];
        if (c == '%') {
            int high = text.length - i > 2 ? fletllvm_http_hex(text.at[i + 1]) : -1;
            int low = high >= 0 ? fletllvm_http_hex(text.at[i + 2]) : -1;
            if (low < 0)
                return false;
            c = (uint8_t)(high << 4 | low);
            i += 2;
        } else if (c == '+' && plus) {
            c = ' ';
        }
        to[made++] = c;
    }
    *length = made;
    return fletllvm_http_is_utf8(to, made);
}

/* The next pair of a form, or of a query, not decoded; false after the last one. */
static bool fletllvm_http_next_pair(FletLlvmHttpSlice *rest, FletLlvmHttpSlice *name, FletLlvmHttpSlice *value) {
    while (rest->length > 0) {
        *value = fletllvm_http_cut(rest, '&');
        if (value->length > 0) {
            *name = fletllvm_http_cut(value, '=');
            return true;
        }
    }
    return false;
}

/* ── A request ───────────────────────────────────────────────────────────────────────────────────────────── */

typedef struct FletLlvmHttpHeader {
    FletLlvmHttpSlice name;
    FletLlvmHttpSlice value;
} FletLlvmHttpHeader;

/* One block, with its head and all that is read out of it after it; the body is another. */
typedef struct FletLlvmHttpRequest {
    FletLlvmHttpSlice method;
    FletLlvmHttpSlice target;
    /* What follows the '?' of the target, not decoded; what is before it, decoded. */
    FletLlvmHttpSlice query;
    FletLlvmHttpSlice path;
    /* The segments of the path, each decoded by itself, one after the other, and where each ends. */
    const uint8_t *segments;
    uint32_t *segment_ends;
    uint32_t segment_count;
    uint32_t header_count;
    FletLlvmHttpHeader *headers;
    size_t body_length;
    uint8_t *body;
    size_t body_read;
    size_t body_capacity;
    bool expects_continue;
    bool keeps_alive;
} FletLlvmHttpRequest;

static void fletllvm_http_request_free(FletLlvmHttpRequest *request) {
    if (request != NULL)
        free(request->body);
    free(request);
}

/* How a repeated header reads: its values one after the other; NULL after the last one. */
static const FletLlvmHttpHeader *fletllvm_http_next_header(const FletLlvmHttpRequest *request, const char *name, uint32_t *at) {
    while (*at < request->header_count) {
        const FletLlvmHttpHeader *header = &request->headers[(*at)++];
        if (fletllvm_http_is(header->name, name))
            return header;
    }
    return NULL;
}

/* The request line: 0, or the status that refuses it. */
static int fletllvm_http_parse_line(FletLlvmHttpSlice line, FletLlvmHttpRequest *request, int *minor) {
    size_t spaces = 0;
    for (size_t i = 0; i < line.length; i++)
        spaces += line.at[i] == ' ';
    if (spaces != 2 || line.at[0] == ' ')
        return 400;
    request->method = fletllvm_http_cut(&line, ' ');
    request->target = fletllvm_http_cut(&line, ' ');
    if (!fletllvm_http_is_token(request->method))
        return 400;
    if (line.length != 8 || memcmp(line.at, "HTTP/", 5) != 0 || line.at[5] < '0' || line.at[5] > '9' || line.at[6] != '.' ||
            line.at[7] < '0' || line.at[7] > '9')
        return 400;
    if (line.at[5] != '1' || line.at[7] > '1')
        return 505;
    *minor = line.at[7] - '0';
    if (request->target.length == 0 || request->target.at[0] != '/')
        return 400;
    for (size_t i = 0; i < request->target.length; i++) {
        uint8_t c = request->target.at[i];
        if (c <= 0x20 || c >= 0x7F || c == '#')
            return 400;
    }
    return 0;
}

static int fletllvm_http_parse_header(FletLlvmHttpSlice line, FletLlvmHttpRequest *request) {
    if (line.length == 0 || line.at[0] == ' ' || line.at[0] == '\t')
        return 400;
    if (request->header_count == FLETLLVM_HTTP_MAX_FIELDS)
        return 431;
    if (memchr(line.at, ':', line.length) == NULL)
        return 400;
    FletLlvmHttpHeader header = { fletllvm_http_cut(&line, ':'), line };
    if (!fletllvm_http_is_token(header.name))
        return 400;
    while (header.value.length > 0 && (header.value.at[0] == ' ' || header.value.at[0] == '\t')) {
        header.value.at++;
        header.value.length--;
    }
    while (header.value.length > 0 && (header.value.at[header.value.length - 1] == ' ' || header.value.at[header.value.length - 1] == '\t'))
        header.value.length--;
    for (size_t i = 0; i < header.value.length; i++) {
        uint8_t c = header.value.at[i];
        if ((c < 0x20 && c != '\t') || c == 0x7F)
            return 400;
    }
    request->headers[request->header_count++] = header;
    return 0;
}

/* The headers that say how the request ends, and whether another may follow it. */
static int fletllvm_http_parse_framing(FletLlvmHttpRequest *request, int minor) {
    const FletLlvmHttpHeader *header, *declared = NULL;
    uint32_t at = 0, hosts = 0;
    while (fletllvm_http_next_header(request, "host", &at) != NULL)
        hosts++;
    if (hosts > 1 || (minor == 1 && hosts == 0))
        return 400;
    at = 0;
    if (fletllvm_http_next_header(request, "transfer-encoding", &at) != NULL)
        return 501;
    for (at = 0; (header = fletllvm_http_next_header(request, "content-length", &at)) != NULL; declared = header)
        if (declared != NULL && !fletllvm_http_same(declared->value, header->value))
            return 400;
    if (declared != NULL) {
        if (declared->value.length == 0)
            return 400;
        for (size_t i = 0; i < declared->value.length; i++)
            if (declared->value.at[i] < '0' || declared->value.at[i] > '9')
                return 400;
        for (size_t i = 0; i < declared->value.length; i++) {
            request->body_length = request->body_length * 10 + (size_t)(declared->value.at[i] - '0');
            if (request->body_length > FLETLLVM_HTTP_MAX_BODY)
                return 413;
        }
    }
    at = 0;
    if ((header = fletllvm_http_next_header(request, "expect", &at)) != NULL) {
        if (!fletllvm_http_is(header->value, "100-continue") || fletllvm_http_next_header(request, "expect", &at) != NULL)
            return 417;
        request->expects_continue = minor == 1;
    }
    bool closes = false, stays = minor == 1;
    for (at = 0; (header = fletllvm_http_next_header(request, "connection", &at)) != NULL;) {
        FletLlvmHttpSlice rest = header->value;
        while (rest.length > 0) {
            FletLlvmHttpSlice option = fletllvm_http_trimmed(fletllvm_http_cut(&rest, ','));
            closes |= fletllvm_http_is(option, "close");
            stays |= fletllvm_http_is(option, "keep-alive");
        }
    }
    request->keeps_alive = stays && !closes;
    return 0;
}

/* The path and its segments, decoded into `to`, which has room for the target twice, and whether the query can be. */
static int fletllvm_http_parse_target(FletLlvmHttpRequest *request, uint8_t *to) {
    FletLlvmHttpSlice rest = request->target, path = fletllvm_http_cut(&rest, '?');
    request->query = rest;
    size_t length = 0;
    if (!fletllvm_http_decode(path, false, to, &length))
        return 400;
    request->path = (FletLlvmHttpSlice){ to, length };
    to += length;
    request->segments = to;
    /* The '/' it starts with has nothing before it; one at the end, nothing after it. */
    fletllvm_http_cut(&path, '/');
    while (path.length > 0) {
        FletLlvmHttpSlice segment = fletllvm_http_cut(&path, '/');
        if (!fletllvm_http_decode(segment, false, to, &length))
            return 400;
        to += length;
        request->segment_ends[request->segment_count++] = (uint32_t)(to - request->segments);
    }
    FletLlvmHttpSlice name, value;
    while (fletllvm_http_next_pair(&rest, &name, &value))
        if (!fletllvm_http_decode(name, true, to, &length) || !fletllvm_http_decode(value, true, to, &length))
            return 400;
    return 0;
}

/* Reads a head, without the empty line that ends it: 0 and the request, the status that refuses it, or -1 when there is
 * no memory. A head is never longer than FLETLLVM_HTTP_MAX_HEAD. */
static int fletllvm_http_parse(const uint8_t *head, size_t length, FletLlvmHttpRequest **made) {
    size_t lines = 0, slashes = 0;
    for (size_t i = 0; i < length; i++) {
        lines += head[i] == '\n';
        slashes += head[i] == '/';
    }
    if (lines > FLETLLVM_HTTP_MAX_FIELDS)
        lines = FLETLLVM_HTTP_MAX_FIELDS;
    /* The path twice, and one name or value of the query, are never longer than the target twice. */
    FletLlvmHttpRequest *request = (FletLlvmHttpRequest *)calloc(1, sizeof *request + lines * sizeof *request->headers +
        slashes * sizeof *request->segment_ends + 3 * length + 1);
    if (request == NULL)
        return -1;
    request->headers = (FletLlvmHttpHeader *)(void *)(request + 1);
    request->segment_ends = (uint32_t *)(void *)(request->headers + lines);
    uint8_t *text = (uint8_t *)(request->segment_ends + slashes);
    memcpy(text, head, length);
    int refused = 0, minor = 0;
    for (size_t from = 0; refused == 0 && from <= length;) {
        size_t to = from;
        while (to < length && !(text[to] == '\r' && to + 1 < length && text[to + 1] == '\n'))
            to++;
        FletLlvmHttpSlice line = { text + from, to - from };
        refused = from == 0 ? fletllvm_http_parse_line(line, request, &minor) : fletllvm_http_parse_header(line, request);
        from = to < length ? to + 2 : length + 1;
    }
    if (refused == 0)
        refused = fletllvm_http_parse_framing(request, minor);
    if (refused == 0)
        refused = fletllvm_http_parse_target(request, text + length);
    if (refused != 0) {
        free(request);
        return refused;
    }
    *made = request;
    return 0;
}

/* ── What the program holds: a server, and the request and the response of a handler's call ──────────────── */

typedef struct FletLlvmHttpServer {
    FrogletObject header;
    /* A List with three Strings and Functions for each route: its method, its path in UTF-8 without a '/' at its end, one
     * byte to a unit, and its handler. */
    FrogletValue routes;
    FrogletValue not_found;
    int64_t identity;
    /* While it listens it is in the list of those that do, which holds a count of it. */
    bool listening;
    struct FletLlvmHttpServer *next;
    FletLlvmHttpSocket socket;
    int32_t port;
    /* The connections it accepted since it listens, and those of them that became open answers, counted apart. */
    int32_t connections;
    int32_t streams;
    /* When to accept again, after the system had no room for one more. */
    uint64_t resumes;
    char address[80];
} FletLlvmHttpServer;

/* A header of a response as it is sent, "Name: value\r\n". */
typedef struct FletLlvmHttpField {
    const char *line;
    size_t name_length;
    size_t length;
} FletLlvmHttpField;

/* The call of one handler. */
typedef struct FletLlvmHttpExchange {
    const FletLlvmHttpRequest *request;
    struct FletLlvmHttpConnection *connection;
    /* The path of the route, as the server keeps it; null for the handler of what no route matches. */
    FrogletValue route;
    int status;
    int32_t field_count;
    int32_t field_capacity;
    FletLlvmHttpField *fields;
    FletLlvmForyBytes body;
    /* Each made once, when the handler first asks for it. */
    FrogletValue query;
    FrogletValue headers;
    FrogletValue params;
    FrogletValue form;
    /* What response.events() gave: nothing else is said of this response after it. */
    FrogletValue events;
} FletLlvmHttpExchange;

/* An HttpRequest or an HttpResponse: `exchange` is NULL once the request is answered. */
typedef struct FletLlvmHttpHandle {
    FrogletObject header;
    FletLlvmHttpExchange *exchange;
    int64_t identity;
} FletLlvmHttpHandle;

/* An HttpEvents, laid out as a handle: `connection` is NULL once nothing can be sent on it. */
typedef struct FletLlvmHttpEvents {
    FrogletObject header;
    struct FletLlvmHttpConnection *connection;
    int64_t identity;
} FletLlvmHttpEvents;

/* How many servers and calls were numbered; the servers that listen, the last one first. */
static FROGLET_RT_TLS int64_t fletllvm_http_made = 0;
static FROGLET_RT_TLS FletLlvmHttpServer *fletllvm_http_listening = NULL;

static FrogletValue fletllvm_http_display(FrogletValue self, FrogletStatus *status) {
    const FrogletObject *object = froglet_as_object(self);
    bool server = froglet_class_of(object)->reference_count > 0;
    char shown[64];
    snprintf(shown, sizeof shown, "<%s #%lld>", froglet_class_of(object)->name, (long long)(server ? ((const FletLlvmHttpServer *)object)->identity
        : ((const FletLlvmHttpHandle *)object)->identity));
    return froglet_text_from_cstr(shown, status);
}

static const uint16_t fletllvm_http_server_references[2] = {
    (uint16_t)offsetof(FletLlvmHttpServer, routes), (uint16_t)offsetof(FletLlvmHttpServer, not_found)
};
/* A handler often names its server: a cycle. */
static const FrogletClassDef fletllvm_http_server_class = {
    "HttpServer", (uint16_t)sizeof(FletLlvmHttpServer), 2, true, fletllvm_http_server_references,
    NULL, NULL, fletllvm_http_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(HTTP_SERVER)
};
static const FrogletClassDef fletllvm_http_request_class = {
    "HttpRequest", (uint16_t)sizeof(FletLlvmHttpHandle), 0, false, NULL,
    NULL, NULL, fletllvm_http_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(HTTP_REQUEST)
};
static const FrogletClassDef fletllvm_http_response_class = {
    "HttpResponse", (uint16_t)sizeof(FletLlvmHttpHandle), 0, false, NULL,
    NULL, NULL, fletllvm_http_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(HTTP_RESPONSE)
};
static const FrogletClassDef fletllvm_http_events_class = {
    "HttpEvents", (uint16_t)sizeof(FletLlvmHttpEvents), 0, false, NULL,
    NULL, NULL, fletllvm_http_display, 0, 0, NULL, NULL, 0, FROGLET_CLASS_OF_HOST, FROGLET_NUMBERED(HTTP_EVENTS)
};

static bool fletllvm_http_invalid(FrogletStatus *status, const char *what) {
    fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "%s", what);
    return false;
}

/* A String of bytes that are Latin-1. */
static FrogletValue fletllvm_http_text(FletLlvmHttpSlice from, FrogletStatus *status) {
    FrogletString *text = froglet_text_allocate((int64_t)from.length, 0, status);
    if (text == NULL)
        return froglet_null();
    if (from.length > 0)
        memcpy(froglet_text_bytes(text), from.at, from.length);
    text->length = (int64_t)from.length;
    return froglet_from_text(text);
}

static FletLlvmHttpSlice fletllvm_http_units(FrogletValue text) {
    return (FletLlvmHttpSlice){ froglet_text_bytes(froglet_as_text(text)), (size_t)froglet_as_text(text)->length };
}

/* A String as such a C string as fletllvm-fory.h has, on the heap. */
static char *fletllvm_http_cstr(FrogletValue text, FrogletStatus *status) {
    FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    return fletllvm_fory_cstr(&call, text);
}

/* ── The maps of a request ───────────────────────────────────────────────────────────────────────────────── */

/* Adds a pair whose Strings it takes, unless the name is there: the first value wins. */
static void fletllvm_http_put(FrogletValue map, FrogletValue name, FrogletValue value, FrogletStatus *status) {
    if (!froglet_failed(status)) {
        int64_t before = froglet_as_map(map)->count;
        int64_t slot = fletllvm_map_store(froglet_as_map(map), name, status);
        if (!froglet_failed(status) && froglet_as_map(map)->count > before)
            fletllvm_map_write(froglet_as_map(map), slot, value, status);
    }
    froglet_release(&name);
    froglet_release(&value);
}

/* The fields of a form, or of a query; none when one of them cannot be decoded, or when there are too many. */
static void fletllvm_http_put_pairs(FrogletValue map, FletLlvmHttpSlice pairs, FrogletStatus *status) {
    uint8_t *decoded = (uint8_t *)malloc(pairs.length + 1);
    if (decoded == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading a request.");
        return;
    }
    FletLlvmHttpSlice rest = pairs, name, value;
    size_t length = 0, count = 0;
    bool fine = true;
    while (fine && fletllvm_http_next_pair(&rest, &name, &value))
        fine = ++count <= FLETLLVM_HTTP_MAX_PAIRS && fletllvm_http_decode(name, true, decoded, &length) && fletllvm_http_decode(value, true, decoded, &length);
    for (rest = pairs; fine && !froglet_failed(status) && fletllvm_http_next_pair(&rest, &name, &value);) {
        fletllvm_http_decode(name, true, decoded, &length);
        FrogletValue first = froglet_text_from_utf8(decoded, length, status);
        fletllvm_http_decode(value, true, decoded, &length);
        FrogletValue second = froglet_failed(status) ? froglet_null() : froglet_text_from_utf8(decoded, length, status);
        fletllvm_http_put(map, first, second, status);
    }
    free(decoded);
}

/* The values of a header, joined as one list; `at` is where its first one is. */
static FrogletValue fletllvm_http_joined(const FletLlvmHttpRequest *request, uint32_t at, FrogletStatus *status) {
    FletLlvmHttpSlice name = request->headers[at].name;
    size_t length = 0;
    for (uint32_t i = at; i < request->header_count; i++)
        if (fletllvm_http_alike(request->headers[i].name, name))
            length += (i != at ? 2 : 0) + request->headers[i].value.length;
    FrogletString *text = froglet_text_allocate((int64_t)length, 0, status);
    if (text == NULL)
        return froglet_null();
    uint8_t *to = froglet_text_bytes(text);
    for (uint32_t i = at; i < request->header_count; i++) {
        FletLlvmHttpSlice value = request->headers[i].value;
        if (!fletllvm_http_alike(request->headers[i].name, name))
            continue;
        if (i != at) {
            memcpy(to, ", ", 2);
            to += 2;
        }
        if (value.length > 0)
            memcpy(to, value.at, value.length);
        to += value.length;
    }
    text->length = (int64_t)length;
    return froglet_from_text(text);
}

/* Every header by its name in lower case, in the order they came. */
static void fletllvm_http_put_headers(FrogletValue map, const FletLlvmHttpRequest *request, FrogletStatus *status) {
    for (uint32_t i = 0; i < request->header_count && !froglet_failed(status); i++) {
        FletLlvmHttpSlice name = request->headers[i].name;
        uint32_t first = 0;
        while (!fletllvm_http_alike(request->headers[first].name, name))
            first++;
        if (first != i)
            continue;
        FrogletValue lower = fletllvm_http_text(name, status);
        if (froglet_failed(status))
            return;
        uint8_t *units = froglet_text_bytes(froglet_as_text(lower));
        for (size_t at = 0; at < name.length; at++)
            units[at] = fletllvm_http_lower(units[at]);
        fletllvm_http_put(map, lower, fletllvm_http_joined(request, i, status), status);
    }
}

/* What the segments of the path are for a route's `{name}`. */
static void fletllvm_http_put_params(FrogletValue map, const FletLlvmHttpRequest *request, FletLlvmHttpSlice route, FrogletStatus *status) {
    fletllvm_http_cut(&route, '/');
    for (uint32_t i = 0; route.length > 0 && !froglet_failed(status); i++) {
        FletLlvmHttpSlice piece = fletllvm_http_cut(&route, '/');
        uint32_t from = i > 0 ? request->segment_ends[i - 1] : 0;
        if (piece.at[0] != '{')
            continue;
        FrogletValue name = fletllvm_http_text((FletLlvmHttpSlice){ piece.at + 1, piece.length - 2 }, status);
        FrogletValue value = froglet_failed(status) ? froglet_null()
            : froglet_text_from_utf8(request->segments + from, request->segment_ends[i] - from, status);
        fletllvm_http_put(map, name, value, status);
    }
}

/* The fields of a posted form; none for any other body. */
static void fletllvm_http_put_form(FrogletValue map, const FletLlvmHttpRequest *request, FrogletStatus *status) {
    uint32_t at = 0;
    const FletLlvmHttpHeader *header = fletllvm_http_next_header(request, "content-type", &at);
    if (header == NULL)
        return;
    FletLlvmHttpSlice rest = header->value, type = fletllvm_http_cut(&rest, ';');
    /* Without a ';', a second Content-Type would make the type longer. */
    if (!fletllvm_http_is(fletllvm_http_trimmed(type), "application/x-www-form-urlencoded") ||
            (type.length == header->value.length && fletllvm_http_next_header(request, "content-type", &at) != NULL))
        return;
    FletLlvmHttpSlice body = { request->body, request->body_length };
    uint8_t *mended = NULL;
    if (!fletllvm_http_is_utf8(body.at, body.length)) {
        /* What is not UTF-8 reads U+FFFD, three bytes for one at most. */
        mended = (uint8_t *)malloc(body.length * 3);
        if (mended == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory reading a request.");
            return;
        }
        size_t length = 0;
        for (size_t from = 0; from < body.length;) {
            uint32_t point = froglet_utf8_next(body.at, body.length, &from);
            if (point == 0)
                mended[length++] = 0;
            else
                length += (size_t)fletllvm_fory_point(point, (char *)mended + length);
        }
        body = (FletLlvmHttpSlice){ mended, length };
    }
    fletllvm_http_put_pairs(map, body, status);
    free(mended);
}

/* ── The routes ──────────────────────────────────────────────────────────────────────────────────────────── */

/* Whether the path of a route has only what a route may have; `route` ends with no '/', and is "" for "/". */
static bool fletllvm_http_route_is_right(const char *route, FrogletStatus *status) {
    for (const char *piece = route; *piece != '\0';) {
        piece++;
        size_t length = strcspn(piece, "/");
        if (length == 0)
            return fletllvm_http_invalid(status, "A route path cannot contain an empty segment ('//').");
        if (piece[0] == '{') {
            bool named = length > 2 && piece[length - 1] == '}' && !(piece[1] >= '0' && piece[1] <= '9');
            for (size_t i = 1; named && i < length - 1; i++) {
                uint8_t c = fletllvm_http_lower((uint8_t)piece[i]);
                named = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
            }
            if (!named) {
                fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "Route parameter '%.*s' must look like '{name}'.", (int)length, piece);
                return false;
            }
            for (const char *before = route; before < piece - 1;) {
                size_t size = strcspn(++before, "/");
                if (size == length && memcmp(before, piece, length) == 0) {
                    fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "Route parameter '%.*s' appears twice.", (int)length - 2, piece + 1);
                    return false;
                }
                before += size;
            }
        } else if (strcspn(piece, "{}?#") < length) {
            fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "Route segment '%.*s' mixes text and parameter syntax.", (int)length, piece);
            return false;
        }
        piece += length;
    }
    return true;
}

/* Whether a function takes a request and its response. */
static bool fletllvm_http_is_handler(FrogletValue value, FrogletStatus *status) {
    return (value.kind == FROGLET_FUNCTION && froglet_as_closure(value)->definition->parameter_count == 2) ||
        fletllvm_http_invalid(status, "A route handler must be a function taking (request: HttpRequest, response: HttpResponse).");
}

static void fletllvm_http_add_route(FletLlvmHttpServer *server, const char *method, FrogletValue path, FrogletValue handler, FrogletStatus *status) {
    if (path.kind != FROGLET_STRING) {
        fletllvm_http_invalid(status, "A route path must be a String.");
        return;
    }
    char *route = fletllvm_http_cstr(path, status);
    if (route == NULL)
        return;
    size_t length = strlen(route);
    if (route[0] != '/') {
        fletllvm_http_invalid(status, "A route path starts with '/'.");
    } else {
        while (length > 1 && route[length - 1] == '/')
            length--;
        /* "//" is an empty segment, and "/" none. */
        if (length == 1 && route[1] == '\0')
            length = 0;
        route[length] = '\0';
    }
    if (!froglet_failed(status) && fletllvm_http_route_is_right(route, status) && fletllvm_http_is_handler(handler, status)) {
        length = fletllvm_fory_as_utf8(route, length);
        FrogletValue added[3] = { froglet_text_from_cstr(method, status), froglet_null(), handler };
        if (!froglet_failed(status))
            added[1] = fletllvm_http_text((FletLlvmHttpSlice){ (const uint8_t *)route, length }, status);
        FrogletList *routes = froglet_as_list(server->routes);
        int64_t before = routes->count;
        for (int i = 0; i < 3 && !froglet_failed(status); i++)
            fletllvm_list_append_val(routes, added[i], status);
        /* A route is all there or not at all. */
        while (froglet_failed(status) && routes->count > before)
            froglet_release(&((FrogletValue *)routes->items)[--routes->count]);
        froglet_release(&added[0]);
        froglet_release(&added[1]);
    }
    free(route);
}

/* Whether the path of a request is that of a route. */
static bool fletllvm_http_matches(FletLlvmHttpSlice route, const FletLlvmHttpRequest *request) {
    fletllvm_http_cut(&route, '/');
    uint32_t index = 0, from = 0;
    for (; route.length > 0; index++) {
        if (index == request->segment_count)
            return false;
        FletLlvmHttpSlice piece = fletllvm_http_cut(&route, '/');
        FletLlvmHttpSlice segment = { request->segments + from, request->segment_ends[index] - from };
        if (piece.at[0] == '{' ? segment.length == 0 : !fletllvm_http_same(piece, segment))
            return false;
        from = request->segment_ends[index];
    }
    return index == request->segment_count;
}

/* ── The members of a request and of a response ──────────────────────────────────────────────────────────── */

/* A header of the response takes the place of one of the same name; a Set-Cookie is added. The texts have been checked. */
static void fletllvm_http_set_field(FletLlvmHttpExchange *exchange, FletLlvmHttpSlice name, FletLlvmHttpSlice value, FrogletStatus *status) {
    char *line = (char *)malloc(name.length + value.length + 5);
    if (line != NULL && exchange->field_count == exchange->field_capacity) {
        int32_t capacity = exchange->field_capacity * 2 + 8;
        FletLlvmHttpField *grown = (FletLlvmHttpField *)realloc(exchange->fields, (size_t)capacity * sizeof *grown);
        if (grown != NULL) {
            exchange->fields = grown;
            exchange->field_capacity = capacity;
        }
    }
    if (line == NULL || exchange->field_count == exchange->field_capacity) {
        free(line);
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory writing a response.");
        return;
    }
    memcpy(line, name.at, name.length);
    memcpy(line + name.length, ": ", 2);
    if (value.length > 0)
        memcpy(line + name.length + 2, value.at, value.length);
    memcpy(line + name.length + 2 + value.length, "\r\n", 3);
    int32_t kept = 0;
    for (int32_t i = 0; i < exchange->field_count; i++) {
        FletLlvmHttpField *field = &exchange->fields[i];
        if (!fletllvm_http_is(name, "set-cookie") && fletllvm_http_alike((FletLlvmHttpSlice){ (const uint8_t *)field->line, field->name_length }, name))
            free((char *)(uintptr_t)field->line);
        else
            exchange->fields[kept++] = *field;
    }
    exchange->fields[kept] = (FletLlvmHttpField){ line, name.length, name.length + value.length + 4 };
    exchange->field_count = kept + 1;
}

/* Whether a String can be a header's value, which `to` gets: no line break gets into a header, so that a value never starts a
 * header, or a response, of its own. */
static bool fletllvm_http_is_visible(FrogletValue value, FletLlvmHttpSlice *to) {
    bool safe = value.kind == FROGLET_STRING && !froglet_as_text(value)->wide;
    if (safe)
        *to = fletllvm_http_units(value);
    for (size_t i = 0; safe && i < to->length; i++)
        safe = to->at[i] == '\t' || (to->at[i] >= 0x20 && to->at[i] <= 0x7E);
    return safe;
}

/* response.header, its arguments not checked yet. */
static void fletllvm_http_set_header(FletLlvmHttpExchange *exchange, FrogletValue name, FrogletValue value, FrogletStatus *status) {
    static const char *const framing[] = { "content-length", "transfer-encoding", "connection", "keep-alive", "upgrade", "te", "trailer" };
    if (name.kind != FROGLET_STRING || froglet_as_text(name)->wide || !fletllvm_http_is_token(fletllvm_http_units(name))) {
        fletllvm_http_invalid(status, "header name must be an HTTP token such as Cache-Control.");
        return;
    }
    FletLlvmHttpSlice of = fletllvm_http_units(name), to;
    if (!fletllvm_http_is_visible(value, &to)) {
        fletllvm_http_invalid(status, "header value must be a String of visible ASCII characters, without line breaks.");
        return;
    }
    for (size_t i = 0; i < sizeof framing / sizeof *framing; i++) {
        if (fletllvm_http_is(of, framing[i])) {
            fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "The server sets '%.*s' itself; a handler cannot override message framing.",
                (int)of.length, (const char *)of.at);
            return;
        }
    }
    fletllvm_http_set_field(exchange, of, to, status);
}

/* response.text, .html (`type` says which) and .json (NULL). */
static void fletllvm_http_set_body(FletLlvmHttpExchange *exchange, FrogletValue value, const char *type, FrogletStatus *status) {
    FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    FletLlvmForyBytes made;
    fletllvm_fory_bytes_start(&made);
    bool fine = false;
    if (type == NULL) {
        type = "application/json; charset=utf-8";
        fine = fletllvm_fory_json_write(&call, &made, value, 0);
        if (!fine && !froglet_failed(status))
            fletllvm_http_invalid(status, call.said.text != NULL ? call.said.text : "");
        free(call.said.text);
    } else if (value.kind != FROGLET_STRING) {
        fletllvm_http_invalid(status, "The response body must be a String.");
    } else {
        const FrogletString *text = froglet_as_text(value);
        fine = fletllvm_fory_put_text(&call, &made, text, fletllvm_utf8_length(text, 0, text->length, NULL));
    }
    if (fine)
        fletllvm_http_set_field(exchange, (FletLlvmHttpSlice){ (const uint8_t *)"Content-Type", 12 },
            (FletLlvmHttpSlice){ (const uint8_t *)type, strlen(type) }, status);
    if (fine && !froglet_failed(status)) {
        exchange->body.length = 0;
        fine = fletllvm_fory_put_all(&call, &exchange->body, made.bytes, made.length);
    }
    fletllvm_fory_bytes_end(&made);
}

/* response.bytes: the body as it is, under the type it is given. */
static void fletllvm_http_set_bytes(FletLlvmHttpExchange *exchange, FrogletValue value, FrogletValue type, FrogletStatus *status) {
    FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    FletLlvmHttpSlice named = { NULL, 0 };
    if (value.kind != FROGLET_LIST) {
        fletllvm_http_invalid(status, "The response's bytes must be a List<UInt8>.");
        return;
    }
    if (!fletllvm_http_is_visible(type, &named) || named.length == 0) {
        fletllvm_http_invalid(status, "The type of the response's bytes must be visible ASCII characters, such as image/png.");
        return;
    }
    const FrogletList *list = froglet_as_list(value);
    bool packed = list->definition->element_kind == FROGLET_SLOT_UINT8;
    for (int64_t i = 0; !packed && i < list->count; i++) {
        FrogletValue one = froglet_element_boxed(list->definition, (const char *)list->items + (size_t)i * list->definition->element_size);
        if (one.kind != FROGLET_INTEGER || froglet_as_i64(one) < 0 || froglet_as_i64(one) > 255) {
            fletllvm_http_invalid(status, "The response's bytes must be from 0 to 255.");
            return;
        }
    }
    fletllvm_http_set_field(exchange, (FletLlvmHttpSlice){ (const uint8_t *)"Content-Type", 12 }, named, status);
    exchange->body.length = 0;
    uint8_t *to = froglet_failed(status) ? NULL : fletllvm_fory_room(&call, &exchange->body, (size_t)list->count);
    if (to == NULL)
        return;
    if (packed && list->count > 0)
        memcpy(to, list->items, (size_t)list->count);
    for (int64_t i = 0; !packed && i < list->count; i++)
        to[i] = (uint8_t)froglet_as_i64(froglet_element_boxed(list->definition,
            (const char *)list->items + (size_t)i * list->definition->element_size));
    exchange->body.length = (size_t)list->count;
}

enum {
    FLETLLVM_HTTP_GET, FLETLLVM_HTTP_POST, FLETLLVM_HTTP_ROUTE, FLETLLVM_HTTP_NOT_FOUND, FLETLLVM_HTTP_LISTEN, FLETLLVM_HTTP_STOP,
    FLETLLVM_HTTP_PORT, FLETLLVM_HTTP_URL, FLETLLVM_HTTP_LISTENING,
    FLETLLVM_HTTP_METHOD, FLETLLVM_HTTP_PATH, FLETLLVM_HTTP_QUERY, FLETLLVM_HTTP_HEADERS, FLETLLVM_HTTP_PARAMS, FLETLLVM_HTTP_BODY,
    FLETLLVM_HTTP_FORM, FLETLLVM_HTTP_HEADER,
    FLETLLVM_HTTP_STATUS, FLETLLVM_HTTP_SET_HEADER, FLETLLVM_HTTP_TEXT, FLETLLVM_HTTP_HTML, FLETLLVM_HTTP_JSON,
    FLETLLVM_HTTP_BYTES, FLETLLVM_HTTP_EVENTS, FLETLLVM_HTTP_SEND, FLETLLVM_HTTP_CLOSE_EVENTS, FLETLLVM_HTTP_OPEN
};

/* A property of a request that is a Map, always the same one. */
static FrogletValue fletllvm_http_map_of(FletLlvmHttpExchange *exchange, int member, FrogletStatus *status) {
    const FletLlvmHttpRequest *request = exchange->request;
    FrogletValue *kept = member == FLETLLVM_HTTP_QUERY ? &exchange->query : member == FLETLLVM_HTTP_HEADERS ? &exchange->headers
        : member == FLETLLVM_HTTP_PARAMS ? &exchange->params : &exchange->form;
    if (kept->kind == FROGLET_NULL) {
        FrogletValue map = fletllvm_new_map(&fletllvm_tables[0], status);
        if (froglet_failed(status))
            return froglet_null();
        if (member == FLETLLVM_HTTP_QUERY)
            fletllvm_http_put_pairs(map, request->query, status);
        else if (member == FLETLLVM_HTTP_HEADERS)
            fletllvm_http_put_headers(map, request, status);
        else if (member == FLETLLVM_HTTP_FORM)
            fletllvm_http_put_form(map, request, status);
        else if (exchange->route.kind == FROGLET_STRING)
            fletllvm_http_put_params(map, request, fletllvm_http_units(exchange->route), status);
        froglet_move(kept, map);
    }
    return froglet_failed(status) ? froglet_null() : froglet_retain(*kept);
}

/* request.header(name): null when the request has none of that name. */
static FrogletValue fletllvm_http_header_of(const FletLlvmHttpRequest *request, FrogletValue name, FrogletStatus *status) {
    if (name.kind != FROGLET_STRING) {
        fletllvm_http_invalid(status, "header expects a String name.");
        return froglet_null();
    }
    FrogletValue lower = froglet_text_change_case(name, false, &flet_case_lower, NULL, status), found = froglet_null();
    if (!froglet_failed(status) && !froglet_as_text(lower)->wide) {
        for (uint32_t i = 0; i < request->header_count; i++) {
            if (fletllvm_http_alike(request->headers[i].name, fletllvm_http_units(lower))) {
                found = fletllvm_http_joined(request, i, status);
                break;
            }
        }
    }
    froglet_release(&lower);
    return found;
}

static FrogletValue fletllvm_http_request_member(FletLlvmHttpExchange *exchange, int member, const FrogletValue *args, FrogletStatus *status) {
    const FletLlvmHttpRequest *request = exchange->request;
    switch (member) {
        case FLETLLVM_HTTP_METHOD:
            return fletllvm_http_text(request->method, status);
        case FLETLLVM_HTTP_PATH:
            return froglet_text_from_utf8(request->path.at, request->path.length, status);
        case FLETLLVM_HTTP_BODY:
            return froglet_text_from_utf8(request->body, request->body_length, status);
        case FLETLLVM_HTTP_HEADER:
            return fletllvm_http_header_of(request, args[0], status);
        default:
            return fletllvm_http_map_of(exchange, member, status);
    }
}

/* Whether the call gives the response back. */
static bool fletllvm_http_response_member(FletLlvmHttpExchange *exchange, int member, const FrogletValue *args, FrogletStatus *status) {
    if (exchange->events.kind != FROGLET_NULL)
        return fletllvm_http_invalid(status, "This response is open for events: its status and its headers have gone, and it has no other body.");
    switch (member) {
        case FLETLLVM_HTTP_STATUS:
            if (args[0].kind != FROGLET_INTEGER || froglet_as_i64(args[0]) < 200 || froglet_as_i64(args[0]) > 599)
                return fletllvm_http_invalid(status, "status expects an Int between 200 and 599.");
            exchange->status = (int)froglet_as_i64(args[0]);
            return true;
        case FLETLLVM_HTTP_SET_HEADER:
            fletllvm_http_set_header(exchange, args[0], args[1], status);
            return !froglet_failed(status);
        case FLETLLVM_HTTP_BYTES:
            fletllvm_http_set_bytes(exchange, args[0], args[1], status);
            return false;
        default:
            fletllvm_http_set_body(exchange, args[0], member == FLETLLVM_HTTP_TEXT ? "text/plain; charset=utf-8"
                : member == FLETLLVM_HTTP_HTML ? "text/html; charset=utf-8" : NULL, status);
            return false;
    }
}

/* ── The system's sockets ────────────────────────────────────────────────────────────────────────────────── */

#if defined(_WIN32)
/* Found when a program first listens: a program links kernel32.dll and ucrtbase.dll only (fletobj.c), and one that serves
 * nothing loads nothing. */
#define FLETLLVM_HTTP_WINSOCK(X) X(WSAStartup) X(WSAGetLastError) X(WSAPoll) X(socket) X(bind) X(listen) X(accept) X(recv) X(send) \
    X(shutdown) X(closesocket) X(ioctlsocket) X(setsockopt) X(getsockname) X(inet_pton) X(inet_ntop)
static struct {
#define X(NAME) __typeof__(&NAME) NAME;
    FLETLLVM_HTTP_WINSOCK(X)
#undef X
} fletllvm_http_winsock;
#define FLETLLVM_HTTP_OS(NAME) fletllvm_http_winsock.NAME
#define FLETLLVM_HTTP_CLOSE FLETLLVM_HTTP_OS(closesocket)
#define FLETLLVM_HTTP_POLL FLETLLVM_HTTP_OS(WSAPoll)
#define FLETLLVM_HTTP_ERROR(NAME) WSA##NAME
#define FLETLLVM_HTTP_SEND_FLAGS 0
static int fletllvm_http_error(void) { return FLETLLVM_HTTP_OS(WSAGetLastError)(); }
#else
#define FLETLLVM_HTTP_OS(NAME) NAME
#define FLETLLVM_HTTP_CLOSE close
#define FLETLLVM_HTTP_POLL poll
#define FLETLLVM_HTTP_ERROR(NAME) NAME
/* A client that is gone is an error of the call, never a SIGPIPE; macOS says so on the socket. */
#ifdef MSG_NOSIGNAL
#define FLETLLVM_HTTP_SEND_FLAGS MSG_NOSIGNAL
#else
#define FLETLLVM_HTTP_SEND_FLAGS 0
#endif
static int fletllvm_http_error(void) { return errno; }
#endif

/* Whether sockets can be used at all. */
static bool fletllvm_http_has_sockets(void) {
#if defined(_WIN32)
    static bool ready = false;
    if (ready)
        return true;
    HMODULE library = LoadLibraryExW(L"ws2_32.dll", NULL, LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (library == NULL)
        return false;
#define X(NAME) \
    fletllvm_http_winsock.NAME = (__typeof__(&NAME))(void *)GetProcAddress(library, #NAME); \
    if (fletllvm_http_winsock.NAME == NULL) \
        return false;
    FLETLLVM_HTTP_WINSOCK(X)
#undef X
    WSADATA about;
    ready = fletllvm_http_winsock.WSAStartup(MAKEWORD(2, 2), &about) == 0;
    return ready;
#else
    return true;
#endif
}

static bool fletllvm_http_would_block(int error) {
#if defined(_WIN32)
    return error == WSAEWOULDBLOCK;
#else
    return error == EAGAIN || error == EWOULDBLOCK;
#endif
}

static bool fletllvm_http_set(FletLlvmHttpSocket socket, int level, int option, int value) {
    return FLETLLVM_HTTP_OS(setsockopt)(socket, level, option, (const char *)&value, sizeof value) == 0;
}

/* No call on the socket blocks from now on, and no program this one starts holds it. */
static bool fletllvm_http_own(FletLlvmHttpSocket socket) {
#if defined(_WIN32)
    u_long on = 1;
    SetHandleInformation((HANDLE)socket, HANDLE_FLAG_INHERIT, 0);
    return fletllvm_http_winsock.ioctlsocket(socket, (long)FIONBIO, &on) == 0;
#else
#ifdef SO_NOSIGPIPE
    fletllvm_http_set(socket, SOL_SOCKET, SO_NOSIGPIPE, 1);
#endif
    int flags = fcntl(socket, F_GETFL);
    return fcntl(socket, F_SETFD, FD_CLOEXEC) == 0 && flags >= 0 && fcntl(socket, F_SETFL, flags | O_NONBLOCK) == 0;
#endif
}

static uint64_t fletllvm_http_nanoseconds(void) {
#if defined(_WIN32)
    LARGE_INTEGER count, second;
    QueryPerformanceCounter(&count);
    QueryPerformanceFrequency(&second);
    return (uint64_t)((double)count.QuadPart * 1e9 / (double)second.QuadPart);
#else
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC, &now);
    return (uint64_t)now.tv_sec * 1000000000u + (uint64_t)now.tv_nsec;
#endif
}

static uint64_t fletllvm_http_now(void) { return fletllvm_http_nanoseconds() / 1000000u; }

/* What a failed bind or listen says, as the exception of .NET does: the system's own words. */
static char *fletllvm_http_reason(int error) {
#if defined(_WIN32)
    wchar_t wide[512];
    DWORD length = FormatMessageW(FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, NULL, (DWORD)error, 0, wide, 512, NULL);
    while (length > 0 && (wide[length - 1] == L'\r' || wide[length - 1] == L'\n' || wide[length - 1] == L' '))
        length--;
    int size = length > 0 ? WideCharToMultiByte(CP_UTF8, 0, wide, (int)length, NULL, 0, NULL, NULL) : 0;
    char *text = (char *)malloc((size_t)size + 32);
    if (text != NULL && size > 0) {
        WideCharToMultiByte(CP_UTF8, 0, wide, (int)length, text, size, NULL, NULL);
        text[size] = '\0';
    } else if (text != NULL) {
        snprintf(text, 32, "error %d", error);
    }
    return text;
#else
    return fletllvm_copied(strerror(error));
#endif
}

/* ── Addresses ───────────────────────────────────────────────────────────────────────────────────────────── */

typedef union FletLlvmHttpAddress {
    struct sockaddr any;
    struct sockaddr_in v4;
    struct sockaddr_in6 v6;
} FletLlvmHttpAddress;

/* htons, which is its own inverse: Windows has it in a library a program does not link. */
static uint16_t fletllvm_http_network(uint16_t number) {
    uint8_t bytes[2] = { (uint8_t)(number >> 8), (uint8_t)number };
    memcpy(&number, bytes, 2);
    return number;
}

/* IPAddress.TryParse of an IPv4 address: one to four numbers, decimal, octal after a 0 or hexadecimal after 0x, the last
 * one standing for all the bytes left. */
static bool fletllvm_http_read_v4(const char *text, uint32_t *address) {
    uint32_t made = 0;
    for (int part = 0; part < 4; part++) {
        uint64_t value = 0;
        unsigned base = 10;
        bool digits = false;
        if (*text == '0') {
            base = 8;
            digits = true;
            text++;
            if (*text == 'x' || *text == 'X') {
                base = 16;
                digits = false;
                text++;
            }
        }
        for (int digit; (digit = fletllvm_http_hex((uint8_t)*text)) >= 0 && (unsigned)digit < base; text++) {
            value = value * base + (unsigned)digit;
            digits = true;
            if (value > UINT32_MAX)
                return false;
        }
        if (!digits)
            return false;
        if (*text == '\0') {
            *address = made | (uint32_t)value;
            return part == 0 || value < (uint64_t)1 << (32 - 8 * part);
        }
        if (*text++ != '.' || part == 3 || value > 0xFF)
            return false;
        made |= (uint32_t)value << (24 - 8 * part);
    }
    return false;
}

/* The same of an IPv6 address: in brackets or not, a port after them passed over, and an interface after a '%'. */
static bool fletllvm_http_read_v6(const char *text, struct sockaddr_in6 *address) {
    char bare[128];
    size_t length = strlen(text);
    if (text[0] == '[') {
        const char *close = strchr(++text, ']');
        if (close == NULL || (close[1] != '\0' && close[1] != ':'))
            return false;
        if (close[1] == ':') {
            const char *port = close + 2;
            bool hexadecimal = port[0] == '0' && (port[1] == 'x' || port[1] == 'X');
            for (port += hexadecimal ? 2 : 0; *port != '\0'; port++)
                if (fletllvm_http_hex((uint8_t)*port) < 0 || (!hexadecimal && (*port < '0' || *port > '9')))
                    return false;
        }
        length = (size_t)(close - text);
    }
    if (length >= sizeof bare)
        return false;
    memcpy(bare, text, length);
    bare[length] = '\0';
    char *zone = strchr(bare, '%');
    if (zone != NULL) {
        *zone++ = '\0';
        if (*zone == '\0')
            return false;
        char *rest = NULL;
        unsigned long number = strtoul(zone, &rest, 10);
        if (*zone >= '0' && *zone <= '9' && *rest == '\0')
            address->sin6_scope_id = (uint32_t)number;
#if !defined(_WIN32)
        else
            address->sin6_scope_id = if_nametoindex(zone);
#endif
    }
    return FLETLLVM_HTTP_OS(inet_pton)(AF_INET6, bare, &address->sin6_addr) == 1;
}

static bool fletllvm_http_read_address(const char *text, FletLlvmHttpAddress *address) {
    memset(address, 0, sizeof *address);
    if (strchr(text, ':') != NULL) {
        address->v6.sin6_family = AF_INET6;
        return fletllvm_http_read_v6(text, &address->v6);
    }
    uint32_t number = 0;
    if (fletllvm_http_is((FletLlvmHttpSlice){ (const uint8_t *)text, strlen(text) }, "localhost"))
        number = 0x7F000001u;
    else if (!fletllvm_http_read_v4(text, &number))
        return false;
    uint8_t bytes[4] = { (uint8_t)(number >> 24), (uint8_t)(number >> 16), (uint8_t)(number >> 8), (uint8_t)number };
    address->v4.sin_family = AF_INET;
    memcpy(&address->v4.sin_addr, bytes, 4);
    return true;
}

/* ── What the project grants ─────────────────────────────────────────────────────────────────────────────── */

static bool fletllvm_http_is_loopback(FletLlvmHttpSlice host) {
    return fletllvm_http_is(host, "localhost") || fletllvm_http_is(host, "127.0.0.1") || fletllvm_http_is(host, "::1");
}

/* Whether an endpoint of a `capability net` line, as fletllvm_program_grants keeps it, covers an address on a port. */
static bool fletllvm_http_covers(const char *endpoint, const char *address, int port) {
    bool bracketed = endpoint[0] == '[';
    const char *host = endpoint + bracketed;
    size_t length = strcspn(host, bracketed ? "]" : ":");
    const char *after = host + length + (bracketed && host[length] == ']');
    if (*after == ':' && port >= 0 && atoi(after + 1) != port)
        return false;
    while (*address == '[')
        address++;
    size_t wanted_length = strlen(address);
    while (wanted_length > 0 && address[wanted_length - 1] == ']')
        wanted_length--;
    if (length == 1 && host[0] == '*')
        return true;
    FletLlvmHttpSlice granted = { (const uint8_t *)host, length }, wanted = { (const uint8_t *)address, wanted_length };
    if (length > 1 && host[0] == '*' && host[1] == '.') {
        if (wanted_length <= length - 1)
            return false;
        wanted.at += wanted_length - (length - 1);
        wanted.length = granted.length = length - 1;
        granted.at++;
    }
    return fletllvm_http_alike(granted, wanted) ||
        (fletllvm_http_is_loopback(granted) && fletllvm_http_is_loopback(wanted));
}

/* Fails when the project does not let its program listen there; `port` is -1 when frog chose it. */
static bool fletllvm_http_is_granted(const char *address, int port, FrogletStatus *status) {
    if (!fletllvm_net_grants.held)
        return true;
    bool covered = fletllvm_net_grants.granted && fletllvm_net_grants.count == 0;
    for (size_t i = 0; !covered && i < fletllvm_net_grants.count; i++)
        covered = fletllvm_http_covers(fletllvm_net_grants.endpoints[i], address, port);
    if (covered)
        return true;
    char at[16] = "";
    if (port >= 0)
        snprintf(at, sizeof at, ":%d", port);
    const char *manifest = fletllvm_net_grants.manifest;
    FletLlvmText said = { NULL, 0 };
    if (!fletllvm_net_grants.granted) {
        const char *quote = strcmp(manifest, "froglet.fletproj") == 0 ? "" : "\"";
        fletllvm_say(&said, "listen refused: the network (%s%s) is not granted: add 'capability net %s%s%s%s' to %s.", address, at,
            quote, address, at, quote, manifest);
    } else {
        fletllvm_say(&said, "listen refused: %s%s is not among the endpoints granted (", address, at);
        for (size_t i = 0; i < fletllvm_net_grants.count; i++)
            fletllvm_say(&said, "%s%s", i > 0 ? ", " : "", fletllvm_net_grants.endpoints[i]);
        fletllvm_say(&said, "): add it to the 'capability net' line of %s.", manifest);
    }
    fletllvm_fail_with(status, FLETLLVM_HTTP_REFUSED, said.text);
    return false;
}

/* ── Listening ───────────────────────────────────────────────────────────────────────────────────────────── */

/* The port `frog run --port <n>` imposes on every server, 0 for a free one; -1 when it does not. */
static int fletllvm_http_imposed_port = -1;

/* Reads it, and takes the variable away: a program this one starts is not concerned. */
static void fletllvm_http_take_port(void) {
    const char *text = getenv("FROGLET_HTTP_PORT");
    if (text == NULL)
        return;
    char *rest = NULL;
    long port = strtol(text, &rest, 10);
    if (rest != text && *rest == '\0' && port >= 0 && port <= 65535)
        fletllvm_http_imposed_port = (int)port;
#if defined(_WIN32)
    _putenv("FROGLET_HTTP_PORT=");
#else
    unsetenv("FROGLET_HTTP_PORT");
#endif
}

static FrogletValue fletllvm_http_url(const FletLlvmHttpServer *server, FrogletStatus *status) {
    char url[128] = "";
    if (server->listening)
        snprintf(url, sizeof url, strchr(server->address, ':') != NULL ? "http://[%s]:%d" : "http://%s:%d", server->address, (int)server->port);
    return froglet_text_from_cstr(url, status);
}

/* Takes the address and the port: 0, or the system's error. */
static int fletllvm_http_open(FletLlvmHttpServer *server, FletLlvmHttpAddress *address) {
    bool v6 = address->any.sa_family == AF_INET6;
    server->socket = FLETLLVM_HTTP_OS(socket)(address->any.sa_family, SOCK_STREAM, IPPROTO_TCP);
    if (server->socket == FLETLLVM_HTTP_NO_SOCKET)
        return fletllvm_http_error();
#if !defined(_WIN32)
    /* As .NET: a port whose last connections are still closing can be taken again. Windows would let it be shared. */
    fletllvm_http_set(server->socket, SOL_SOCKET, SO_REUSEADDR, 1);
#endif
    /* `::` takes IPv4 connections too. */
    static const uint8_t any[16] = { 0 };
    if (v6)
        fletllvm_http_set(server->socket, IPPROTO_IPV6, IPV6_V6ONLY, memcmp(&address->v6.sin6_addr, any, 16) != 0);
    socklen_t length = v6 ? (socklen_t)sizeof address->v6 : (socklen_t)sizeof address->v4;
    if (!fletllvm_http_own(server->socket) || FLETLLVM_HTTP_OS(bind)(server->socket, &address->any, length) != 0 ||
            FLETLLVM_HTTP_OS(listen)(server->socket, FLETLLVM_HTTP_BACKLOG) != 0 ||
            FLETLLVM_HTTP_OS(getsockname)(server->socket, &address->any, &length) != 0) {
        int error = fletllvm_http_error();
        FLETLLVM_HTTP_CLOSE(server->socket);
        return error;
    }
    server->port = fletllvm_http_network(v6 ? address->v6.sin6_port : address->v4.sin_port);
    server->address[0] = '\0';
    FLETLLVM_HTTP_OS(inet_ntop)(address->any.sa_family, v6 ? (const void *)&address->v6.sin6_addr : (const void *)&address->v4.sin_addr,
        server->address, 64);
    if (v6 && address->v6.sin6_scope_id != 0) {
        size_t used = strlen(server->address);
        snprintf(server->address + used, sizeof server->address - used, "%%%lu", (unsigned long)address->v6.sin6_scope_id);
    }
    return 0;
}

static void fletllvm_http_listen(FrogletValue self, FrogletValue port, FrogletValue where, FrogletStatus *status) {
    FletLlvmHttpServer *server = (FletLlvmHttpServer *)self.payload.reference;
    if (port.kind != FROGLET_INTEGER || froglet_as_i64(port) < 0 || froglet_as_i64(port) > 65535) {
        fletllvm_http_invalid(status, "listen port must be an Int between 0 and 65535.");
        return;
    }
    if (where.kind != FROGLET_STRING) {
        fletllvm_http_invalid(status, "listen address must be a String.");
        return;
    }
    char *text = fletllvm_http_cstr(where, status);
    if (text == NULL)
        return;
    FletLlvmHttpAddress address;
    int number = fletllvm_http_imposed_port >= 0 ? fletllvm_http_imposed_port : (int)froglet_as_i64(port);
    bool sockets = fletllvm_http_has_sockets();
    if (!sockets) {
        fletllvm_fail_saying(status, FLETLLVM_HTTP_NOT_LISTENING, "Cannot listen on %s:%d: this system has no sockets", text, number);
    } else if (!fletllvm_http_read_address(text, &address)) {
        fletllvm_fail_saying(status, FLETLLVM_HTTP_INVALID, "listen address '%s' is not an IP address such as 127.0.0.1 or 0.0.0.0.", text);
    } else if (fletllvm_http_is_granted(text, fletllvm_http_imposed_port >= 0 ? -1 : number, status)) {
        if (server->listening) {
            FrogletValue url = fletllvm_http_url(server, status);
            if (!froglet_failed(status))
                fletllvm_fail_saying(status, FLETLLVM_HTTP_NOT_LISTENING, "This HttpServer already listens on %.*s.",
                    (int)fletllvm_http_units(url).length, (const char *)fletllvm_http_units(url).at);
            froglet_release(&url);
        } else {
            if (address.any.sa_family == AF_INET6)
                address.v6.sin6_port = fletllvm_http_network((uint16_t)number);
            else
                address.v4.sin_port = fletllvm_http_network((uint16_t)number);
#if defined(FLETLLVM_NO_MAIN) && !defined(FLETLLVM_HTTP_SERVES)
            char *reason = fletllvm_copied("a library has no loop of its own that would answer");
#else
            int error = fletllvm_http_open(server, &address);
            char *reason = error != 0 ? fletllvm_http_reason(error) : NULL;
            if (error == 0) {
                froglet_retain(self);
                server->listening = true;
                server->connections = 0;
                server->streams = 0;
                server->resumes = 0;
                server->next = fletllvm_http_listening;
                fletllvm_http_listening = server;
            } else
#endif
            fletllvm_fail_saying(status, FLETLLVM_HTTP_NOT_LISTENING, "Cannot listen on %s:%d: %s", text, number, reason != NULL ? reason : "?");
            free(reason);
        }
    }
    free(text);
}

/* ── Connections ─────────────────────────────────────────────────────────────────────────────────────────── */

enum {
    FLETLLVM_HTTP_AT_HEAD,      /* a head is read, or waited for */
    FLETLLVM_HTTP_AT_BODY,
    FLETLLVM_HTTP_AT_HANDLER,   /* a whole request waits for the program's thread */
    FLETLLVM_HTTP_AT_ANSWER,    /* something is written, and `after` it comes AT_HEAD, AT_BODY or AT_END */
    FLETLLVM_HTTP_AT_EVENTS,    /* an answer that stays open: what waits is written, and more may come */
    FLETLLVM_HTTP_AT_END,       /* all is said: what the client still sends is read and dropped until it closes too */
    FLETLLVM_HTTP_CLOSED
};

typedef struct FletLlvmHttpConnection {
    struct FletLlvmHttpConnection *next;
    /* The next one at AT_HANDLER. */
    struct FletLlvmHttpConnection *behind;
    /* The server it reached, which it holds, and whether that one was stopped since. */
    FletLlvmHttpServer *server;
    bool stopped;
    uint8_t at;
    uint8_t after;
    FletLlvmHttpSocket socket;
    int32_t served;
    /* When it waited too long. */
    uint64_t deadline;
    /* Bytes read and not used yet, [from, to) of `input`; no head ends before `scanned`. */
    uint8_t *input;
    size_t from, to, capacity, scanned;
    FletLlvmHttpRequest *request;
    uint64_t arrived;
    FletLlvmForyBytes output;
    size_t sent;
    size_t dropped;
    /* It is counted among its server's streams, and the HttpEvents it holds while events can be sent on it. */
    bool streams;
    FrogletValue events;
} FletLlvmHttpConnection;

/* Every connection, in the order they were accepted, and those that wait for the program's thread. */
static FROGLET_RT_TLS FletLlvmHttpConnection *fletllvm_http_connections = NULL;
static FROGLET_RT_TLS FletLlvmHttpConnection *fletllvm_http_first = NULL;
static FROGLET_RT_TLS FletLlvmHttpConnection *fletllvm_http_last = NULL;

static FrogletValue fletllvm_http_value(FletLlvmHttpServer *server) {
    FrogletValue value = froglet_null();
    value.payload.reference = server;
    value.kind = FROGLET_OBJECT;
    value.auxiliary = FROGLET_AUX_CYCLIC;
    return value;
}

/* No event can be sent on it any more: the program's HttpEvents says so. */
static void fletllvm_http_leave_events(FletLlvmHttpConnection *connection) {
    FrogletValue events = connection->events;
    connection->events = froglet_null();
    if (events.kind == FROGLET_OBJECT)
        ((FletLlvmHttpEvents *)events.payload.reference)->connection = NULL;
    froglet_release(&events);
}

/* Its cell goes with the next turn of the loop. */
static void fletllvm_http_close(FletLlvmHttpConnection *connection) {
    if (connection->at == FLETLLVM_HTTP_CLOSED)
        return;
    FLETLLVM_HTTP_CLOSE(connection->socket);
    connection->at = FLETLLVM_HTTP_CLOSED;
    if (!connection->stopped)
        (*(connection->streams ? &connection->server->streams : &connection->server->connections))--;
    fletllvm_http_leave_events(connection);
}

static void fletllvm_http_connection_free(FletLlvmHttpConnection *connection) {
    fletllvm_http_close(connection);
    FrogletValue server = fletllvm_http_value(connection->server);
    froglet_release(&server);
    fletllvm_http_request_free(connection->request);
    fletllvm_fory_bytes_end(&connection->output);
    free(connection->input);
    free(connection);
}

static void fletllvm_http_accept(FletLlvmHttpServer *server);
static void fletllvm_http_receive(FletLlvmHttpConnection *connection);
static void fletllvm_http_end_events(FletLlvmHttpConnection *connection);

/* Accepts no more. Its connections close once they are answered, and those that wait for a request at once; an answer that is
 * open ends once what waits has gone out. */
static void fletllvm_http_stop(FletLlvmHttpServer *server) {
    if (!server->listening)
        return;
    /* What came while the program was busy is read first: a socket closed before that resets its client. */
    fletllvm_http_accept(server);
    for (FletLlvmHttpConnection *connection = fletllvm_http_connections; connection != NULL; connection = connection->next)
        if (connection->server == server && !connection->stopped && connection->at <= FLETLLVM_HTTP_AT_BODY)
            fletllvm_http_receive(connection);
    server->listening = false;
    FLETLLVM_HTTP_CLOSE(server->socket);
    for (FletLlvmHttpServer **at = &fletllvm_http_listening; *at != NULL; at = &(*at)->next) {
        if (*at == server) {
            *at = server->next;
            break;
        }
    }
    for (FletLlvmHttpConnection *connection = fletllvm_http_connections; connection != NULL; connection = connection->next) {
        connection->stopped |= connection->server == server;
        if (connection->stopped)
            fletllvm_http_end_events(connection);
    }
    FrogletValue held = fletllvm_http_value(server);
    froglet_release(&held);
}

static void fletllvm_http_advance(FletLlvmHttpConnection *connection);

/* Waits for the next request. A client that has begun one, or never sent any, has longer. */
static void fletllvm_http_await_head(FletLlvmHttpConnection *connection) {
    connection->at = FLETLLVM_HTTP_AT_HEAD;
    connection->scanned = connection->from;
    connection->deadline = fletllvm_http_now() + (connection->served == 0 || connection->to > connection->from ? FLETLLVM_HTTP_HEAD_TIME
        : FLETLLVM_HTTP_IDLE_TIME);
    fletllvm_http_advance(connection);
}

/* Closing at once a socket that has bytes nobody read makes the system send a reset, which can take the answer away from
 * a client that has not read it yet: only this side closes, and the other one has a moment. */
static void fletllvm_http_end(FletLlvmHttpConnection *connection) {
    connection->at = FLETLLVM_HTTP_AT_END;
    connection->dropped = 0;
    connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_LINGER_TIME;
#if defined(_WIN32)
    fletllvm_http_winsock.shutdown(connection->socket, SD_SEND);
#else
    shutdown(connection->socket, SHUT_WR);
#endif
}

/* Sends what the client takes of what is written. */
static void fletllvm_http_send(FletLlvmHttpConnection *connection) {
    while (connection->sent < connection->output.length) {
        size_t left = connection->output.length - connection->sent;
        long sent = (long)FLETLLVM_HTTP_OS(send)(connection->socket, (const char *)connection->output.bytes + connection->sent,
            left > 1u << 20 ? 1u << 20 : left, FLETLLVM_HTTP_SEND_FLAGS);
        if (sent > 0) {
            connection->sent += (size_t)sent;
            /* An answer that never ends has its time from the last bytes that were taken. */
            if (connection->at == FLETLLVM_HTTP_AT_EVENTS)
                connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_WRITE_TIME;
            continue;
        }
        int error = fletllvm_http_error();
        if (sent < 0 && error == FLETLLVM_HTTP_ERROR(EINTR))
            continue;
        if (sent == 0 || !fletllvm_http_would_block(error))
            fletllvm_http_close(connection);
        return;
    }
    fletllvm_fory_bytes_end(&connection->output);
    fletllvm_fory_bytes_start(&connection->output);
    connection->sent = 0;
    if (connection->at == FLETLLVM_HTTP_AT_EVENTS) {
        connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_PULSE_TIME;
    } else if (connection->after == FLETLLVM_HTTP_AT_END) {
        fletllvm_http_end(connection);
    } else if (connection->after == FLETLLVM_HTTP_AT_BODY) {
        connection->at = FLETLLVM_HTTP_AT_BODY;
        connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_BODY_TIME;
        fletllvm_http_advance(connection);
    } else if (connection->stopped) {
        fletllvm_http_close(connection);
    } else {
        connection->served++;
        fletllvm_http_await_head(connection);
    }
}

static const char *fletllvm_http_phrase(int status) {
    switch (status) {
        case 200: return "OK";
        case 201: return "Created";
        case 202: return "Accepted";
        case 204: return "No Content";
        case 301: return "Moved Permanently";
        case 302: return "Found";
        case 303: return "See Other";
        case 304: return "Not Modified";
        case 307: return "Temporary Redirect";
        case 308: return "Permanent Redirect";
        case 400: return "Bad Request";
        case 401: return "Unauthorized";
        case 403: return "Forbidden";
        case 404: return "Not Found";
        case 405: return "Method Not Allowed";
        case 408: return "Request Timeout";
        case 409: return "Conflict";
        case 410: return "Gone";
        case 411: return "Length Required";
        case 413: return "Content Too Large";
        case 414: return "URI Too Long";
        case 415: return "Unsupported Media Type";
        case 417: return "Expectation Failed";
        case 422: return "Unprocessable Content";
        case 429: return "Too Many Requests";
        case 431: return "Request Header Fields Too Large";
        case 500: return "Internal Server Error";
        case 501: return "Not Implemented";
        case 502: return "Bad Gateway";
        case 503: return "Service Unavailable";
        case 505: return "HTTP Version Not Supported";
        default:
            return status < 300 ? "Success" : status < 400 ? "Redirection" : status < 500 ? "Client Error" : "Server Error";
    }
}

/* An answer: the headers it is given, then those every answer has. */
typedef struct FletLlvmHttpAnswer {
    int status;
    int32_t field_count;
    const FletLlvmHttpField *fields;
    const uint8_t *body;
    size_t length;
    /* Its end is not known: the connection's end is its own (RFC 9112, 6.3). */
    bool open;
} FletLlvmHttpAnswer;

/* Writes an answer and starts to send it: the connection stays open after it when `stays`. */
static void fletllvm_http_answer(FletLlvmHttpConnection *connection, const FletLlvmHttpAnswer *answer, bool stays, bool with_body,
    uint64_t limit) {
    static const char days[] = "SunMonTueWedThuFriSat", months[] = "JanFebMarAprMayJunJulAugSepOctNovDec";
    static const char *const own[] = { "date", "server", "x-content-type-options" };
    FrogletStatus status = FROGLET_OK;
    FletLlvmFory call = { fletllvm_active_mod, &status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    FletLlvmForyBytes *to = &connection->output;
    char line[128];
    bool given[3] = { false, false, false };
#define FLETLLVM_HTTP_PUT(...) fletllvm_fory_put_all(&call, to, line, (size_t)snprintf(line, sizeof line, __VA_ARGS__))
    bool fine = FLETLLVM_HTTP_PUT("HTTP/1.1 %d %s\r\n", answer->status, fletllvm_http_phrase(answer->status));
    for (int32_t i = 0; fine && i < answer->field_count; i++) {
        const FletLlvmHttpField *field = &answer->fields[i];
        for (int name = 0; name < 3; name++)
            given[name] |= fletllvm_http_is((FletLlvmHttpSlice){ (const uint8_t *)field->line, field->name_length }, own[name]);
        fine = fletllvm_fory_put_all(&call, to, field->line, field->length);
    }
    if (fine && !given[0]) {
        time_t seconds = time(NULL);
        struct tm now;
#if defined(_WIN32)
        gmtime_s(&now, &seconds);
#else
        gmtime_r(&seconds, &now);
#endif
        fine = FLETLLVM_HTTP_PUT("Date: %.3s, %02d %.3s %04d %02d:%02d:%02d GMT\r\n", days + now.tm_wday * 3, now.tm_mday,
            months + now.tm_mon * 3, now.tm_year + 1900, now.tm_hour, now.tm_min, now.tm_sec);
    }
    if (fine && !given[1])
        fine = FLETLLVM_HTTP_PUT("Server: Froglet\r\n");
    if (fine && !given[2])
        fine = FLETLLVM_HTTP_PUT("X-Content-Type-Options: nosniff\r\n");
    bool has_body = answer->status != 204 && answer->status != 304;
    if (fine && has_body && !answer->open)
        fine = FLETLLVM_HTTP_PUT("Content-Length: %llu\r\n", (unsigned long long)answer->length);
    fine = fine && FLETLLVM_HTTP_PUT("Connection: %s\r\n\r\n", stays ? "keep-alive" : "close");
#undef FLETLLVM_HTTP_PUT
    if (fine && has_body && with_body)
        fine = fletllvm_fory_put_all(&call, to, answer->body, answer->length);
    if (!fine) {
        fletllvm_http_close(connection);
        return;
    }
    connection->at = answer->open && with_body ? FLETLLVM_HTTP_AT_EVENTS : FLETLLVM_HTTP_AT_ANSWER;
    connection->after = stays ? FLETLLVM_HTTP_AT_HEAD : FLETLLVM_HTTP_AT_END;
    connection->sent = 0;
    connection->deadline = fletllvm_http_now() + limit;
    fletllvm_http_send(connection);
}

static const FletLlvmHttpField fletllvm_http_plain = { "Content-Type: text/plain; charset=utf-8\r\n", 12, 41 };

static FletLlvmHttpAnswer fletllvm_http_says(int status, const char *text) {
    return (FletLlvmHttpAnswer){ status, 1, &fletllvm_http_plain, (const uint8_t *)text, strlen(text), false };
}

/* What the server answers by itself to a request it does not hand to the program; the connection ends. */
static void fletllvm_http_refuse(FletLlvmHttpConnection *connection, int status, const char *text) {
    if (text == NULL)
        text = status == 413 ? "Request body too large.\n" : status == 417 ? "Unsupported Expect header.\n"
            : status == 431 ? "Request header fields too large.\n"
            : status == 501 ? "Transfer-Encoding is not supported; send Content-Length.\n"
            : status == 505 ? "HTTP version not supported.\n" : "Bad request.\n";
    FletLlvmHttpAnswer answer = fletllvm_http_says(status, text);
    fletllvm_http_answer(connection, &answer, false, true, FLETLLVM_HTTP_REFUSAL_TIME);
}

/* ── Answers that stay open for events ───────────────────────────────────────────────────────────────────── */

/* How many of them a server may have: each is an open file of the system's, whose bound for one program is 256 in a macOS
 * terminal. It is raised as far as they need when the first one is asked for, and they never take the files of the others. */
static int32_t fletllvm_http_streams_allowed(void) {
    static int32_t allowed = 0;
    if (allowed == 0) {
        allowed = FLETLLVM_HTTP_MAX_STREAMS;
#if !defined(_WIN32)
        struct rlimit files;
        rlim_t wanted = FLETLLVM_HTTP_MAX_CONNECTIONS + FLETLLVM_HTTP_MAX_STREAMS + 64;
        if (getrlimit(RLIMIT_NOFILE, &files) == 0 && files.rlim_cur < wanted) {
            rlim_t before = files.rlim_cur;
            files.rlim_cur = files.rlim_max < wanted ? files.rlim_max : wanted;
            if (setrlimit(RLIMIT_NOFILE, &files) != 0)
                files.rlim_cur = before;
            if (files.rlim_cur < wanted)
                allowed = (int32_t)(files.rlim_cur / 2);
        }
#endif
    }
    return allowed;
}

/* Nothing more is sent on it: it ends once what waits has gone out. */
static void fletllvm_http_end_events(FletLlvmHttpConnection *connection) {
    fletllvm_http_leave_events(connection);
    if (connection->at != FLETLLVM_HTTP_AT_EVENTS)
        return;
    connection->at = FLETLLVM_HTTP_AT_ANSWER;
    connection->after = FLETLLVM_HTTP_AT_END;
    connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_WRITE_TIME;
    fletllvm_http_send(connection);
}

/* Adds to what waits for a visitor, and sends what the system takes at once. One who is too far behind is let go: what they
 * have not taken grows no further, and EventSource connects again by itself. */
static void fletllvm_http_put_event(FletLlvmHttpConnection *connection, const uint8_t *bytes, size_t length, FrogletStatus *status) {
    FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    size_t waiting = connection->output.length - connection->sent;
    if (waiting > 0 && waiting + length > FLETLLVM_HTTP_MAX_WAITING) {
        fletllvm_http_close(connection);
        return;
    }
    if (connection->sent > 0) {
        memmove(connection->output.bytes, connection->output.bytes + connection->sent, waiting);
        connection->output.length = waiting;
        connection->sent = 0;
    }
    if (!fletllvm_fory_put_all(&call, &connection->output, bytes, length)) {
        fletllvm_http_close(connection);
        return;
    }
    if (waiting == 0)
        connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_WRITE_TIME;
    fletllvm_http_send(connection);
}

/* response.events(): the head goes at once, and the connection leaves those that wait for an answer. When there are too many,
 * or the server was stopped, what it gives is closed already, and the visitor is told 503. */
static FrogletValue fletllvm_http_open_events(FletLlvmHttpExchange *exchange, FrogletStatus *status) {
    if (exchange->events.kind != FROGLET_NULL)
        return froglet_retain(exchange->events);
    FrogletValue made = froglet_object_new(&fletllvm_http_events_class, status);
    if (froglet_failed(status))
        return froglet_null();
    FletLlvmHttpEvents *events = (FletLlvmHttpEvents *)made.payload.reference;
    events->connection = NULL;
    events->identity = ++fletllvm_http_made;
    FletLlvmHttpConnection *connection = exchange->connection;
    FletLlvmHttpServer *server = connection->server;
    exchange->body.length = 0;
    if (connection->stopped || server->streams >= fletllvm_http_streams_allowed()) {
        const char *why = connection->stopped ? "Server stopped.\n" : "Too many visitors follow this server.\n";
        FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
        exchange->status = 503;
        fletllvm_http_set_field(exchange, (FletLlvmHttpSlice){ (const uint8_t *)"Content-Type", 12 },
            (FletLlvmHttpSlice){ (const uint8_t *)"text/plain; charset=utf-8", 25 }, status);
        fletllvm_fory_put_all(&call, &exchange->body, why, strlen(why));
    } else {
        bool cached = false;
        for (int32_t i = 0; i < exchange->field_count; i++)
            cached |= fletllvm_http_is((FletLlvmHttpSlice){ (const uint8_t *)exchange->fields[i].line, exchange->fields[i].name_length }, "cache-control");
        fletllvm_http_set_field(exchange, (FletLlvmHttpSlice){ (const uint8_t *)"Content-Type", 12 },
            (FletLlvmHttpSlice){ (const uint8_t *)"text/event-stream", 17 }, status);
        if (!cached && !froglet_failed(status))
            fletllvm_http_set_field(exchange, (FletLlvmHttpSlice){ (const uint8_t *)"Cache-Control", 13 },
                (FletLlvmHttpSlice){ (const uint8_t *)"no-cache", 8 }, status);
        bool head = exchange->request->method.length == 4 && memcmp(exchange->request->method.at, "HEAD", 4) == 0;
        if (!froglet_failed(status) && !head) {
            FletLlvmHttpAnswer answer = { exchange->status, exchange->field_count, exchange->fields, NULL, 0, true };
            server->connections--;
            server->streams++;
            connection->streams = true;
            connection->events = froglet_retain(made);
            events->connection = connection;
            fletllvm_http_answer(connection, &answer, false, true, FLETLLVM_HTTP_WRITE_TIME);
        }
    }
    if (froglet_failed(status)) {
        froglet_release(&made);
        return froglet_null();
    }
    exchange->events = froglet_retain(made);
    return made;
}

/* events.send(data, event): an event as text/event-stream writes it, each line of its data behind its own name. */
static bool fletllvm_http_send_event(FletLlvmHttpEvents *events, FrogletValue data, FrogletValue named, FrogletStatus *status) {
    if (data.kind != FROGLET_STRING || (named.kind != FROGLET_STRING && named.kind != FROGLET_NULL))
        return fletllvm_http_invalid(status, "An event's data and its name must be Strings.");
    const FrogletString *text = froglet_as_text(data), *name = named.kind == FROGLET_STRING ? froglet_as_text(named) : NULL;
    for (int64_t i = 0; name != NULL && i < name->length; i++) {
        uint16_t unit = froglet_text_unit(name, i);
        if (unit == '\r' || unit == '\n' || unit == 0)
            return fletllvm_http_invalid(status, "An event's name must be one line.");
    }
    int64_t size = fletllvm_utf8_length(text, 0, text->length, NULL);
    if (size > (int64_t)FLETLLVM_HTTP_MAX_EVENT)
        return fletllvm_http_invalid(status, "An event has 1048576 bytes at most.");
    if (events->connection == NULL)
        return false;
    FletLlvmFory call = { fletllvm_active_mod, status, FLETLLVM_FORY_FINE, { NULL, 0 } };
    FletLlvmForyBytes said, made;
    fletllvm_fory_bytes_start(&said);
    fletllvm_fory_bytes_start(&made);
    bool fine = fletllvm_fory_put_text(&call, &said, text, size);
    if (fine && name != NULL && name->length > 0)
        fine = fletllvm_fory_put_all(&call, &made, "event: ", 7) &&
            fletllvm_fory_put_text(&call, &made, name, fletllvm_utf8_length(name, 0, name->length, NULL)) &&
            fletllvm_fory_put_all(&call, &made, "\n", 1);
    for (size_t from = 0; fine && from <= said.length;) {
        size_t to = from;
        while (to < said.length && said.bytes[to] != '\n' && said.bytes[to] != '\r')
            to++;
        fine = fletllvm_fory_put_all(&call, &made, "data: ", 6) && fletllvm_fory_put_all(&call, &made, said.bytes + from, to - from) &&
            fletllvm_fory_put_all(&call, &made, "\n", 1);
        from = to + 1 + (to + 1 < said.length && said.bytes[to] == '\r' && said.bytes[to + 1] == '\n');
    }
    fine = fine && fletllvm_fory_put_all(&call, &made, "\n", 1);
    if (fine)
        fletllvm_http_put_event(events->connection, made.bytes, made.length, status);
    fletllvm_fory_bytes_end(&said);
    fletllvm_fory_bytes_end(&made);
    return events->connection != NULL;
}

/* Reads a head out of the bytes there are, when it is whole. */
static void fletllvm_http_advance_head(FletLlvmHttpConnection *connection) {
    /* Empty lines before a request are passed over (RFC 9112, 2.2). */
    while (connection->to - connection->from >= 2 && memcmp(connection->input + connection->from, "\r\n", 2) == 0)
        connection->from += 2;
    if (connection->scanned < connection->from)
        connection->scanned = connection->from;
    size_t end = connection->scanned;
    while (end + 4 <= connection->to && memcmp(connection->input + end, "\r\n\r\n", 4) != 0)
        end++;
    connection->scanned = end;
    /* When no end is there, the last three bytes may begin it. */
    if (end - connection->from > FLETLLVM_HTTP_MAX_HEAD) {
        fletllvm_http_refuse(connection, 431, NULL);
        return;
    }
    if (end + 4 > connection->to)
        return;
    FletLlvmHttpRequest *request = NULL;
    int refused = fletllvm_http_parse(connection->input + connection->from, end - connection->from, &request);
    connection->from = end + 4;
    if (refused < 0) {
        fletllvm_http_close(connection);
        return;
    }
    if (refused > 0) {
        fletllvm_http_refuse(connection, refused, NULL);
        return;
    }
    connection->request = request;
    if (request->expects_continue && request->body_length > 0) {
        FrogletStatus status = FROGLET_OK;
        FletLlvmFory call = { fletllvm_active_mod, &status, FLETLLVM_FORY_FINE, { NULL, 0 } };
        fletllvm_fory_put_all(&call, &connection->output, "HTTP/1.1 100 Continue\r\n\r\n", 25);
        connection->at = FLETLLVM_HTTP_AT_ANSWER;
        connection->after = FLETLLVM_HTTP_AT_BODY;
        connection->sent = 0;
        connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_WRITE_TIME;
        fletllvm_http_send(connection);
        return;
    }
    connection->at = FLETLLVM_HTTP_AT_BODY;
    connection->deadline = fletllvm_http_now() + FLETLLVM_HTTP_BODY_TIME;
    fletllvm_http_advance(connection);
}

/* Room for more of a body: it grows with what comes, not with what was announced. */
static bool fletllvm_http_body_room(FletLlvmHttpRequest *request) {
    if (request->body_read < request->body_capacity)
        return true;
    size_t capacity = request->body_capacity == 0 ? 16384 : request->body_capacity * 2;
    if (capacity > request->body_length)
        capacity = request->body_length;
    uint8_t *grown = (uint8_t *)realloc(request->body, capacity);
    if (grown == NULL)
        return false;
    request->body = grown;
    request->body_capacity = capacity;
    return true;
}

/* Goes as far as the bytes that were read allow. */
static void fletllvm_http_advance(FletLlvmHttpConnection *connection) {
    if (connection->at == FLETLLVM_HTTP_AT_HEAD) {
        fletllvm_http_advance_head(connection);
        return;
    }
    FletLlvmHttpRequest *request = connection->request;
    while (request->body_read < request->body_length && connection->from < connection->to) {
        if (!fletllvm_http_body_room(request)) {
            fletllvm_http_close(connection);
            return;
        }
        size_t taken = request->body_capacity - request->body_read, there = connection->to - connection->from;
        if (taken > there)
            taken = there;
        memcpy(request->body + request->body_read, connection->input + connection->from, taken);
        request->body_read += taken;
        connection->from += taken;
    }
    if (request->body_read < request->body_length)
        return;
    connection->at = FLETLLVM_HTTP_AT_HANDLER;
    connection->arrived = fletllvm_http_now();
    connection->behind = NULL;
    if (fletllvm_http_first == NULL)
        fletllvm_http_first = connection;
    else
        fletllvm_http_last->behind = connection;
    fletllvm_http_last = connection;
}

/* Reads what the client sent, once: there may be more. */
static void fletllvm_http_receive(FletLlvmHttpConnection *connection) {
    uint8_t dropped[4096], *to = dropped;
    size_t room = sizeof dropped;
    if (connection->at == FLETLLVM_HTTP_AT_HEAD) {
        if (connection->from > 0) {
            memmove(connection->input, connection->input + connection->from, connection->to - connection->from);
            connection->to -= connection->from;
            connection->scanned -= connection->from;
            connection->from = 0;
        }
        /* A head that has not ended in as many bytes was refused before: there is always room for one more. */
        if (connection->to == connection->capacity) {
            size_t capacity = connection->capacity == 0 ? 4096 : connection->capacity * 2;
            if (capacity > FLETLLVM_HTTP_MAX_HEAD + 5)
                capacity = FLETLLVM_HTTP_MAX_HEAD + 5;
            uint8_t *grown = (uint8_t *)realloc(connection->input, capacity);
            if (grown == NULL) {
                fletllvm_http_close(connection);
                return;
            }
            connection->input = grown;
            connection->capacity = capacity;
        }
        to = connection->input + connection->to;
        room = connection->capacity - connection->to;
    } else if (connection->at == FLETLLVM_HTTP_AT_BODY) {
        if (!fletllvm_http_body_room(connection->request)) {
            fletllvm_http_close(connection);
            return;
        }
        to = connection->request->body + connection->request->body_read;
        room = connection->request->body_capacity - connection->request->body_read;
    }
    long got = (long)FLETLLVM_HTTP_OS(recv)(connection->socket, (char *)to, room, 0);
    if (got < 0) {
        int error = fletllvm_http_error();
        if (error != FLETLLVM_HTTP_ERROR(EINTR) && !fletllvm_http_would_block(error))
            fletllvm_http_close(connection);
        return;
    }
    /* A client says nothing more on an open answer; when it closes its side, it is gone. */
    if (connection->at == FLETLLVM_HTTP_AT_END || connection->at == FLETLLVM_HTTP_AT_EVENTS) {
        connection->dropped += (size_t)got;
        if (got == 0 || connection->dropped >= FLETLLVM_HTTP_MAX_DISCARDED)
            fletllvm_http_close(connection);
    } else if (got == 0) {
        /* The client closed its side: between two requests, that is how a connection ends. */
        if (connection->at == FLETLLVM_HTTP_AT_HEAD && connection->to == connection->from)
            fletllvm_http_close(connection);
        else
            fletllvm_http_refuse(connection, 400, NULL);
    } else {
        *(connection->at == FLETLLVM_HTTP_AT_HEAD ? &connection->to : &connection->request->body_read) += (size_t)got;
        fletllvm_http_advance(connection);
    }
}

/* The time a connection had is over. */
static void fletllvm_http_expire(FletLlvmHttpConnection *connection) {
    if (connection->at == FLETLLVM_HTTP_AT_BODY)
        fletllvm_http_refuse(connection, 408, "Request body timed out.\n");
    else if (connection->at == FLETLLVM_HTTP_AT_HEAD && (connection->served == 0 || connection->to > connection->from))
        fletllvm_http_refuse(connection, 408, "Request timed out.\n");
    else if (connection->at == FLETLLVM_HTTP_AT_EVENTS && connection->sent == connection->output.length) {
        FrogletStatus status = FROGLET_OK;
        fletllvm_http_put_event(connection, (const uint8_t *)":\n\n", 3, &status);
    } else {
        fletllvm_http_close(connection);
    }
}

/* Accepts whoever waits, as far as the server's bound goes: the others stay in the system's queue. */
static void fletllvm_http_accept(FletLlvmHttpServer *server) {
    while (server->connections < FLETLLVM_HTTP_MAX_CONNECTIONS) {
        FletLlvmHttpSocket socket = FLETLLVM_HTTP_OS(accept)(server->socket, NULL, NULL);
        if (socket == FLETLLVM_HTTP_NO_SOCKET) {
            int error = fletllvm_http_error();
            if (error == FLETLLVM_HTTP_ERROR(EINTR) || error == FLETLLVM_HTTP_ERROR(ECONNABORTED))
                continue;
            /* No descriptor left, for one: the client stays in the queue, which would wake the loop again at once. */
            if (!fletllvm_http_would_block(error))
                server->resumes = fletllvm_http_now() + 100;
            return;
        }
        FletLlvmHttpConnection *connection = fletllvm_http_own(socket) ? (FletLlvmHttpConnection *)calloc(1, sizeof *connection) : NULL;
        if (connection == NULL) {
            FLETLLVM_HTTP_CLOSE(socket);
            continue;
        }
        fletllvm_http_set(socket, IPPROTO_TCP, TCP_NODELAY, 1);
        froglet_retain(fletllvm_http_value(server));
        connection->server = server;
        connection->socket = socket;
        connection->events = froglet_null();
        server->connections++;
        fletllvm_fory_bytes_start(&connection->output);
        FletLlvmHttpConnection **end = &fletllvm_http_connections;
        while (*end != NULL)
            end = &(*end)->next;
        *end = connection;
        fletllvm_http_await_head(connection);
    }
}

/* ── The handlers ────────────────────────────────────────────────────────────────────────────────────────── */

/* A path was decoded: what could write over the terminal, or begin a line of its own, is shown as the client sent it. */
static void fletllvm_http_print_path(FletLlvmHttpSlice path) {
    for (size_t at = 0; at < path.length;) {
        size_t from = at;
        uint32_t point = froglet_utf8_next(path.at, path.length, &at);
        if (point >= 0x20u && (point < 0x7Fu || point > 0x9Fu))
            fwrite(path.at + from, 1, at - from, stdout);
        else
            for (; from < at; from++)
                printf("%%%02X", path.at[from]);
    }
}

static FrogletValue fletllvm_http_handle(const FrogletClassDef *klass, FletLlvmHttpExchange *exchange, int64_t identity, FrogletStatus *status) {
    FrogletValue made = froglet_object_new(klass, status);
    if (!froglet_failed(status)) {
        ((FletLlvmHttpHandle *)made.payload.reference)->exchange = exchange;
        ((FletLlvmHttpHandle *)made.payload.reference)->identity = identity;
    }
    return made;
}

/* Calls a handler, then runs all it left running, as the virtual machine's InvokeFunctionValue does: the response is what
 * they made of it together. False when it failed, which is said. */
static bool fletllvm_http_invoke(FletLlvmModule *mod, FletLlvmHttpExchange *exchange, FrogletValue handler) {
    FrogletStatus status = FROGLET_OK;
    int64_t identity = ++fletllvm_http_made;
    FrogletValue request = fletllvm_http_handle(&fletllvm_http_request_class, exchange, identity, &status);
    FrogletValue response = froglet_failed(&status) ? froglet_null()
        : fletllvm_http_handle(&fletllvm_http_response_class, exchange, identity, &status);
    int32_t caught = fletllvm_caught_count;
    if (!froglet_failed(&status)) {
        FrogletValue passed[2] = { froglet_retain(request), froglet_retain(response) }, returned = froglet_null();
        fletllvm_call_value(mod, &handler, passed, 2, &returned, &status);
        froglet_release(&passed[0]);
        froglet_release(&passed[1]);
        froglet_release(&returned);
    }
    if (!froglet_failed(&status))
        froglet_futures_drain(&status);
    /* The program may have kept them: they answer nothing from now on. */
    if (request.kind == FROGLET_OBJECT)
        ((FletLlvmHttpHandle *)request.payload.reference)->exchange = NULL;
    if (response.kind == FROGLET_OBJECT)
        ((FletLlvmHttpHandle *)response.payload.reference)->exchange = NULL;
    froglet_release(&request);
    froglet_release(&response);
    while (fletllvm_caught_count > caught)
        fletllvm_leave_catch();
    if (!froglet_failed(&status))
        return true;
    printf("Handler for %.*s ", (int)exchange->request->method.length, (const char *)exchange->request->method.at);
    fletllvm_http_print_path(exchange->request->path);
    printf(" failed: ");
    fletllvm_print_place(fletllvm_site_of(&status));
    printf("%s: %s\n", status.code, status.message != NULL ? status.message : "");
    froglet_catch(&status);
    return false;
}

static void fletllvm_http_exchange_end(FletLlvmHttpExchange *exchange) {
    for (int32_t i = 0; i < exchange->field_count; i++)
        free((char *)(uintptr_t)exchange->fields[i].line);
    free(exchange->fields);
    fletllvm_fory_bytes_end(&exchange->body);
    froglet_release(&exchange->route);
    froglet_release(&exchange->query);
    froglet_release(&exchange->headers);
    froglet_release(&exchange->params);
    froglet_release(&exchange->form);
    froglet_release(&exchange->events);
}

/* Whether a method is already in a list of them, "GET, POST". */
static bool fletllvm_http_lists(const FletLlvmText *methods, FletLlvmHttpSlice method) {
    FletLlvmHttpSlice rest = { (const uint8_t *)methods->text, methods->length };
    while (rest.length > 0)
        if (fletllvm_http_same(fletllvm_http_trimmed(fletllvm_http_cut(&rest, ',')), method))
            return true;
    return false;
}

/* Answers the request that waited longest for the program's thread. */
static void fletllvm_http_handle_first(FletLlvmModule *mod) {
    FletLlvmHttpConnection *connection = fletllvm_http_first;
    fletllvm_http_first = connection->behind;
    const FletLlvmHttpRequest *request = connection->request;
    const FletLlvmHttpServer *server = connection->server;
    uint64_t started = fletllvm_http_nanoseconds();
    bool head = request->method.length == 4 && memcmp(request->method.at, "HEAD", 4) == 0;
    FletLlvmHttpSlice method = head ? (FletLlvmHttpSlice){ (const uint8_t *)"GET", 3 } : request->method;
    FletLlvmHttpExchange exchange = {
        .request = request, .connection = connection, .route = froglet_null(), .status = 200, .query = froglet_null(),
        .headers = froglet_null(), .params = froglet_null(), .form = froglet_null(), .events = froglet_null()
    };
    fletllvm_fory_bytes_start(&exchange.body);
    FletLlvmText allowed = { NULL, 0 };
    FrogletValue handler = froglet_null();
    const FrogletList *routes = froglet_as_list(server->routes);
    for (int64_t i = 0; i + 2 < routes->count && handler.kind == FROGLET_NULL; i += 3) {
        const FrogletValue *route = (const FrogletValue *)routes->items + i;
        if (!fletllvm_http_matches(fletllvm_http_units(route[1]), request))
            continue;
        FletLlvmHttpSlice answers = fletllvm_http_units(route[0]);
        if (fletllvm_http_same(answers, method)) {
            exchange.route = froglet_retain(route[1]);
            handler = froglet_retain(route[2]);
        } else if (!fletllvm_http_lists(&allowed, answers)) {
            fletllvm_say(&allowed, "%s%.*s", allowed.length > 0 ? ", " : "", (int)answers.length, (const char *)answers.at);
        }
    }
    if (handler.kind == FROGLET_NULL && allowed.length == 0 && server->not_found.kind == FROGLET_FUNCTION) {
        exchange.status = 404;
        handler = froglet_retain(server->not_found);
    }
    FletLlvmHttpAnswer answer;
    FletLlvmHttpField fields[2] = { fletllvm_http_plain, { NULL, 5, 0 } };
    FletLlvmText allow = { NULL, 0 };
    if (handler.kind != FROGLET_NULL) {
        bool fine = fletllvm_http_invoke(mod, &exchange, handler);
        /* Its status has gone: a handler that fails after that ends what it opened. */
        if (!fine && connection->streams)
            fletllvm_http_end_events(connection);
        /* The answer to a HEAD of an address whose GET stays open has no length either. */
        if (fine || connection->streams)
            answer = (FletLlvmHttpAnswer){ exchange.status, exchange.field_count, exchange.fields, exchange.body.bytes, exchange.body.length,
                exchange.events.kind != FROGLET_NULL && exchange.status != 503 };
        else
            answer = fletllvm_http_says(500, "Internal server error.\n");
    } else if (allowed.length > 0) {
        answer = fletllvm_http_says(405, "Method not allowed for this address.\n");
        fletllvm_say(&allow, "Allow: %s%s\r\n", allowed.text, fletllvm_http_lists(&allowed, (FletLlvmHttpSlice){ (const uint8_t *)"GET", 3 }) ? ", HEAD" : "");
        if (allow.text != NULL) {
            fields[1].line = allow.text;
            fields[1].length = allow.length;
            answer.fields = fields;
            answer.field_count = 2;
        }
    } else {
        answer = fletllvm_http_says(404, "Not found.\n");
    }
    froglet_release(&handler);
    printf("%.*s %.*s -> %d (%.1f ms)\n", (int)request->method.length, (const char *)request->method.at, (int)request->target.length,
        (const char *)request->target.at, answer.status, (double)(fletllvm_http_nanoseconds() - started) / 1e6);
    bool late = fletllvm_http_now() - connection->arrived >= FLETLLVM_HTTP_HANDLER_TIME;
    if (late)
        answer = fletllvm_http_says(503, "The server did not answer in time.\n");
    /* Its handler may have stopped the server: the answer still goes out, on a connection that closes. */
    bool stays = request->keeps_alive && !late && !connection->stopped && connection->served + 1 < FLETLLVM_HTTP_MAX_REQUESTS;
    connection->request = NULL;
    if (!connection->streams)
        fletllvm_http_answer(connection, &answer, stays, !head, FLETLLVM_HTTP_WRITE_TIME);
    fletllvm_http_exchange_end(&exchange);
    fletllvm_http_request_free((FletLlvmHttpRequest *)(uintptr_t)request);
    free(allowed.text);
    free(allow.text);
}

/* ── The loop ────────────────────────────────────────────────────────────────────────────────────────────── */

/* Set by a signal, or by the thread Windows calls for a Ctrl+C: the servers have to stop. */
static volatile sig_atomic_t fletllvm_http_told = 0;
static const char *fletllvm_http_stopping = "  Stopping the server\xE2\x80\xA6\n";

#if defined(_WIN32)
static BOOL WINAPI fletllvm_http_on_event(DWORD event) {
    if (event != CTRL_C_EVENT && event != CTRL_SHUTDOWN_EVENT)
        return FALSE;
    DWORD written = 0;
    WriteFile(GetStdHandle(STD_ERROR_HANDLE), fletllvm_http_stopping, (DWORD)strlen(fletllvm_http_stopping), &written, NULL);
    fletllvm_http_told = 1;
    return TRUE;
}
#else
/* A signal writes a byte in it, which ends the poll. */
static int fletllvm_http_pipe[2] = { -1, -1 };

#if defined(__APPLE__)
/* On Darwin a terminal interrupt can have the same siginfo as kill(2).
 * A parent waiting for us can therefore forward the same Ctrl+C. */
static volatile sig_atomic_t fletllvm_http_interrupted;
static void fletllvm_http_on_echo(int number) { (void)number; }
#endif

static void fletllvm_http_on_signal(int number) {
#if defined(__APPLE__)
    if (number == SIGINT && __atomic_fetch_add(&fletllvm_http_interrupted, 1, __ATOMIC_RELAXED) != 0)
        return;
#else
    (void)number;
#endif
    int before = errno;
    ssize_t written = write(2, fletllvm_http_stopping, strlen(fletllvm_http_stopping));
    fletllvm_http_told = 1;
    written = write(fletllvm_http_pipe[1], "", 1);
    (void)written;
    errno = before;
}
#endif

/* Whether the frog's own words are for somebody who looks at a terminal (Terminal.Detect in Tools/FrogCli). */
static bool fletllvm_http_is_watched(void) {
    static const char *const robots[] = { "CI", "GITHUB_ACTIONS", "GITLAB_CI", "TF_BUILD", "BUILDKITE" };
#if defined(_WIN32)
    if (!_isatty(1))
        return false;
#else
    if (!isatty(1))
        return false;
#endif
    const char *text = getenv("NO_COLOR");
    if (text != NULL && text[0] != '\0')
        return false;
    text = getenv("TERM");
    if (text != NULL && strcmp(text, "dumb") == 0)
        return false;
    for (size_t i = 0; i < sizeof robots / sizeof *robots; i++) {
        text = getenv(robots[i]);
        if (text != NULL && text[0] != '\0' && strcmp(text, "0") != 0 && !fletllvm_http_is((FletLlvmHttpSlice){ (const uint8_t *)text, strlen(text) }, "false"))
            return false;
    }
    return true;
}

/* Lets go of the connections that are closed, and closes those of a stopped server that no request is answered on. */
static void fletllvm_http_sweep(void) {
    for (FletLlvmHttpConnection **at = &fletllvm_http_connections; *at != NULL;) {
        FletLlvmHttpConnection *connection = *at;
        if (connection->stopped && connection->at <= FLETLLVM_HTTP_AT_BODY)
            fletllvm_http_close(connection);
        /* The program let go of its HttpEvents: nothing more can come. */
        if (connection->events.kind == FROGLET_OBJECT && froglet_as_object(connection->events)->references == 1)
            fletllvm_http_end_events(connection);
        if (connection->at == FLETLLVM_HTTP_CLOSED) {
            *at = connection->next;
            fletllvm_http_connection_free(connection);
        } else {
            at = &connection->next;
        }
    }
}

/* One look at every socket, until something happens or `until` comes (0: never), then what there is to do with each. */
static bool fletllvm_http_turn(FletLlvmHttpPoll **polls, size_t *capacity, uint64_t until) {
    size_t count = 0, needed = 1;
    uint64_t now = fletllvm_http_now();
    for (const FletLlvmHttpServer *server = fletllvm_http_listening; server != NULL; server = server->next)
        needed++;
    for (const FletLlvmHttpConnection *connection = fletllvm_http_connections; connection != NULL; connection = connection->next)
        needed++;
    if (needed > *capacity) {
        FletLlvmHttpPoll *grown = (FletLlvmHttpPoll *)realloc(*polls, needed * 2 * sizeof *grown);
        if (grown == NULL)
            return false;
        *polls = grown;
        *capacity = needed * 2;
    }
    FletLlvmHttpPoll *poll_of = *polls;
#if !defined(_WIN32)
    poll_of[count++] = (FletLlvmHttpPoll){ .fd = fletllvm_http_pipe[0], .events = POLLIN };
#endif
    /* A socket nothing is asked of has no place there: an error it has would end every wait. */
    for (const FletLlvmHttpServer *server = fletllvm_http_listening; server != NULL; server = server->next) {
        if (server->connections >= FLETLLVM_HTTP_MAX_CONNECTIONS)
            continue;
        if (server->resumes <= now)
            poll_of[count++] = (FletLlvmHttpPoll){ .fd = server->socket, .events = POLLIN };
        else if (until == 0 || server->resumes < until)
            until = server->resumes;
    }
    for (const FletLlvmHttpConnection *connection = fletllvm_http_connections; connection != NULL; connection = connection->next) {
        if (connection->at == FLETLLVM_HTTP_AT_HANDLER)
            continue;
        poll_of[count++] = (FletLlvmHttpPoll){ .fd = connection->socket, .events = connection->at == FLETLLVM_HTTP_AT_ANSWER ? POLLOUT
            : connection->at == FLETLLVM_HTTP_AT_EVENTS && connection->sent < connection->output.length ? POLLIN | POLLOUT : POLLIN };
        if (until == 0 || connection->deadline < until)
            until = connection->deadline;
    }
    uint64_t wait = fletllvm_http_first != NULL ? 0 : until == 0 ? UINT64_MAX : until > now ? until - now : 0;
#if defined(_WIN32)
    /* Nothing ends the wait when Ctrl+C is pressed: it is looked at four times a second. */
    if (wait > 250)
        wait = 250;
    if (count == 0)
        Sleep((DWORD)wait);
    else
#endif
    if (FLETLLVM_HTTP_POLL(poll_of, count, wait > 60000 ? 60000 : (int)wait) < 0)
        for (size_t i = 0; i < count; i++)
            poll_of[i].revents = 0;
    size_t index = 0;
#if !defined(_WIN32)
    char byte[16];
    if (poll_of[index++].revents != 0)
        while (read(fletllvm_http_pipe[0], byte, sizeof byte) > 0) {}
#endif
    /* In the order they were listed; accepting one adds it at the end, and none leaves before the sweep. */
    size_t first_connection = index;
    for (const FletLlvmHttpServer *server = fletllvm_http_listening; server != NULL; server = server->next)
        first_connection += server->connections < FLETLLVM_HTTP_MAX_CONNECTIONS && server->resumes <= now;
    size_t at = first_connection;
    now = fletllvm_http_now();
    for (FletLlvmHttpConnection *connection = fletllvm_http_connections; connection != NULL && at < count; connection = connection->next) {
        if (connection->at == FLETLLVM_HTTP_AT_HANDLER || connection->socket != (FletLlvmHttpSocket)poll_of[at].fd)
            continue;
        uint8_t before = connection->at;
        uint64_t deadline = connection->deadline;
        short came = poll_of[at++].revents;
        if (came != 0) {
            if (before == FLETLLVM_HTTP_AT_ANSWER || (before == FLETLLVM_HTTP_AT_EVENTS && came == POLLOUT))
                fletllvm_http_send(connection);
            else
                fletllvm_http_receive(connection);
        }
        if (connection->at == before && connection->deadline == deadline && now >= deadline)
            fletllvm_http_expire(connection);
    }
    for (FletLlvmHttpServer *server = fletllvm_http_listening; server != NULL && index < first_connection; server = server->next)
        if (server->socket == (FletLlvmHttpSocket)poll_of[index].fd && poll_of[index++].revents != 0)
            fletllvm_http_accept(server);
    return true;
}

/* Answers requests while a server of the program listens. Ctrl+C, and the signal that asks a program to end, stop them all;
 * the program then ends as one that has nothing left to do. */
static void fletllvm_http_serve(FletLlvmModule *mod, FrogletStatus *status) {
    if (fletllvm_http_listening == NULL)
        return;
    bool watched = fletllvm_http_is_watched();
    if (watched) {
        /* The "\r" writes over the "^C" the terminal shows. */
        fletllvm_http_stopping = "\r\x1b[2m  Stopping the server\xE2\x80\xA6\x1b[0m\n";
    }
#if defined(_WIN32)
    SetConsoleCtrlHandler(fletllvm_http_on_event, TRUE);
#else
    static const int asks[2] = { SIGINT, SIGTERM };
    struct sigaction before[2], told;
    bool installed[2] = { false, false };
    if (pipe(fletllvm_http_pipe) != 0 || !fletllvm_http_own(fletllvm_http_pipe[0]) || !fletllvm_http_own(fletllvm_http_pipe[1])) {
        froglet_fail(status, FLETLLVM_HTTP_NOT_LISTENING, "The server could not start to answer.");
        return;
    }
    memset(&told, 0, sizeof told);
    told.sa_handler = fletllvm_http_on_signal;
    told.sa_flags = SA_RESTART;
    sigemptyset(&told.sa_mask);
    /* One that was ignored before the program started, as in the background of a script, stays so. */
    for (int i = 0; i < 2; i++)
        if (sigaction(asks[i], NULL, &before[i]) == 0 && before[i].sa_handler != SIG_IGN)
            installed[i] = sigaction(asks[i], &told, NULL) == 0;
#endif
    fflush(stdout);
    if (watched)
        fputs("\x1b[2m  Serving until Ctrl+C.\x1b[0m\n", stderr);
    FletLlvmHttpPoll *polls = NULL;
    size_t capacity = 0;
    uint64_t until = 0;
    for (;;) {
        if (fletllvm_http_told) {
            fletllvm_http_told = 0;
            while (fletllvm_http_listening != NULL)
                fletllvm_http_stop(fletllvm_http_listening);
        }
        if (fletllvm_http_listening == NULL && until == 0) {
            /* What was answered still has a moment to go out; what was not is told so. */
            until = fletllvm_http_now() + FLETLLVM_HTTP_LINGER_TIME;
            while (fletllvm_http_first != NULL) {
                FletLlvmHttpConnection *connection = fletllvm_http_first;
                fletllvm_http_first = connection->behind;
                fletllvm_http_refuse(connection, 503, "Server stopped.\n");
            }
        }
        fletllvm_http_sweep();
        if (until != 0 && (fletllvm_http_connections == NULL || fletllvm_http_now() >= until))
            break;
        if (!fletllvm_http_turn(&polls, &capacity, until)) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "Out of memory serving requests.");
            break;
        }
        /* Those that were whole at this turn, but not for so long that the sockets of the others wait for them. */
        const FletLlvmHttpConnection *last = fletllvm_http_last;
        uint64_t enough = fletllvm_http_first != NULL ? fletllvm_http_nanoseconds() + FLETLLVM_HTTP_TURN : 0;
        for (bool more = true; more && fletllvm_http_first != NULL && !fletllvm_http_told;) {
            more = fletllvm_http_first != last;
            fletllvm_http_handle_first(mod);
            more = more && fletllvm_http_nanoseconds() < enough;
        }
        /* What was printed meanwhile: whoever reads it sees it before the server waits. */
        fflush(stdout);
    }
    free(polls);
    while (fletllvm_http_connections != NULL) {
        FletLlvmHttpConnection *connection = fletllvm_http_connections;
        fletllvm_http_connections = connection->next;
        fletllvm_http_connection_free(connection);
    }
#if defined(_WIN32)
    SetConsoleCtrlHandler(fletllvm_http_on_event, FALSE);
#else
    for (int i = 0; i < 2; i++) {
        if (!installed[i])
            continue;
#if defined(__APPLE__)
        /* The program is ending. If the second interrupt has not arrived
         * yet, accept it once without touching the closed pipe. Preserve
         * custom handlers, and restore the default for further signals. */
        if (asks[i] == SIGINT && before[i].sa_handler == SIG_DFL &&
                __atomic_load_n(&fletllvm_http_interrupted, __ATOMIC_RELAXED) == 1) {
            told.sa_handler = fletllvm_http_on_echo;
            told.sa_flags = SA_RESTART | SA_RESETHAND;
            sigaction(SIGINT, &told, NULL);
            continue;
        }
#endif
        sigaction(asks[i], &before[i], NULL);
    }
    close(fletllvm_http_pipe[0]);
    close(fletllvm_http_pipe[1]);
#endif
    fflush(stdout);
    fputs(watched ? "\x1b[2m  Server stopped.\x1b[0m\n" : "  Server stopped.\n", stderr);
}

/* ── Calls ───────────────────────────────────────────────────────────────────────────────────────────────── */

/* HttpServer(). */
static FrogletValue fletllvm_http_new_server(FrogletStatus *status) {
    FrogletValue routes = froglet_list_new(&fletllvm_any_list_def, 0, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletValue made = froglet_object_new(&fletllvm_http_server_class, status);
    if (froglet_failed(status)) {
        froglet_release(&routes);
        return froglet_null();
    }
    FletLlvmHttpServer *server = (FletLlvmHttpServer *)made.payload.reference;
    memset((char *)server + sizeof server->header, 0, sizeof *server - sizeof server->header);
    server->routes = routes;
    server->not_found = froglet_null();
    server->identity = ++fletllvm_http_made;
    server->socket = FLETLLVM_HTTP_NO_SOCKET;
    return made;
}

/* escapeHtml: the five characters that let a text change the meaning of the HTML around it. */
static FrogletValue fletllvm_http_escape(FrogletValue value, FrogletStatus *status) {
    static const struct { char character; const char *name; } escapes[] = {
        { '&', "&amp;" }, { '<', "&lt;" }, { '>', "&gt;" }, { '"', "&quot;" }, { '\'', "&#39;" }
    };
    if (value.kind != FROGLET_STRING) {
        fletllvm_http_invalid(status, "escapeHtml expects a String.");
        return froglet_null();
    }
    const FrogletString *text = froglet_as_text(value);
    int64_t length = text->length;
    FrogletString *made = NULL;
    /* Counts, then writes. */
    for (int pass = 0; pass < 2; pass++) {
        int64_t to = 0;
        for (int64_t at = 0; at < text->length; at++) {
            uint16_t unit = froglet_text_unit(text, at);
            const char *name = NULL;
            for (size_t i = 0; i < sizeof escapes / sizeof *escapes && name == NULL; i++)
                name = unit == (uint8_t)escapes[i].character ? escapes[i].name : NULL;
            char one[2] = { 0, 0 };
            for (const char *from = name != NULL ? name : one; from == one || *from != '\0'; from++, to++) {
                uint16_t written = name != NULL ? (uint8_t)*from : unit;
                if (made != NULL && made->wide)
                    froglet_text_wide_units(made)[to] = written;
                else if (made != NULL)
                    froglet_text_bytes(made)[to] = (uint8_t)written;
            }
        }
        if (to == length && made == NULL)
            return froglet_retain(value);
        if (made == NULL) {
            made = froglet_text_allocate(to, text->wide, status);
            if (made == NULL)
                return froglet_null();
        }
        made->length = to;
    }
    return froglet_from_text(made);
}

static void fletllvm_http_member(FrogletValue self, const char *name, const FrogletValue *args, int32_t count, FrogletValue *out,
    FrogletStatus *status);

/* Publish the server operations only when constructing a server. A plain
 * static pointer with just one non-null value lets clang turn these into
 * direct calls that keep the server linked even in unrelated programs. */
typedef struct FletLlvmHttpUse {
    const FrogletClassDef *server, *request, *response, *events;
    void (*member)(FrogletValue self, const char *name, const FrogletValue *args, int32_t count, FrogletValue *out, FrogletStatus *status);
    void (*serve)(FletLlvmModule *mod, FrogletStatus *status);
} FletLlvmHttpUse;
static const FletLlvmHttpUse fletllvm_http_use = {
    &fletllvm_http_server_class, &fletllvm_http_request_class, &fletllvm_http_response_class, &fletllvm_http_events_class,
    fletllvm_http_member, fletllvm_http_serve
};
static const FletLlvmHttpUse *fletllvm_http_used = NULL;

static inline const FletLlvmHttpUse *fletllvm_http_in_use(void) {
    return __atomic_load_n(&fletllvm_http_used, __ATOMIC_ACQUIRE);
}

/* Test the kind before the atomic read, in the caller, so known non-objects
 * need neither the read nor the generic dispatch that follows it. */
static inline FROGLET_ALWAYS_INLINE const FletLlvmHttpUse *fletllvm_http_use_of(const FrogletValue *value) {
    if (value->kind != FROGLET_OBJECT)
        return NULL;
    const FletLlvmHttpUse *http = fletllvm_http_in_use();
    if (http == NULL)
        return NULL;
    const FrogletClassDef *klass = froglet_class_of(froglet_as_object(*value));
    return klass == http->server || klass == http->request || klass == http->response || klass == http->events ? http : NULL;
}

static void fletllvm_http_begin(void) {
    if (fletllvm_http_in_use() != NULL)
        return;
#if defined(FROGLET_SHORT_CELLS)
#if defined(FROGLET_RT_WORKERS)
    /* Only the first constructor writes the shared class slots. No calls
     * or allocations intervene between taking the flag and publishing. */
    static bool started;
    if (__atomic_test_and_set(&started, __ATOMIC_ACQUIRE)) {
        while (fletllvm_http_in_use() == NULL) {}
        return;
    }
#endif
    froglet_definitions[FROGLET_NUMBER_HTTP_SERVER] = &fletllvm_http_server_class;
    froglet_definitions[FROGLET_NUMBER_HTTP_REQUEST] = &fletllvm_http_request_class;
    froglet_definitions[FROGLET_NUMBER_HTTP_RESPONSE] = &fletllvm_http_response_class;
    froglet_definitions[FROGLET_NUMBER_HTTP_EVENTS] = &fletllvm_http_events_class;
#endif
    __atomic_store_n(&fletllvm_http_used, &fletllvm_http_use, __ATOMIC_RELEASE);
}

/* The native entry has a constant id. Keep the server out of programs
 * whose only use of this module is escapeHtml, even at -Oz. */
static inline __attribute__((always_inline)) void fletllvm_http_call(uint8_t id, const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    bool server = id == FLETLLVM_N_std_http_HttpServer;
    if (argc != (server ? 0 : 1)) {
        fletllvm_fail_saying(status, "FLET3001", "Native function '%s' was given %d arguments.", server ? "std.http.HttpServer" : "std.http.escapeHtml", (int)argc);
        return;
    }
    if (server)
        fletllvm_http_begin();
    FrogletValue made = server ? fletllvm_http_new_server(status) : fletllvm_http_escape(args[0], status);
    if (!froglet_failed(status))
        froglet_move(out, made);
}

static FrogletValue fletllvm_http_server_member(FrogletValue self, int member, const FrogletValue *args, int32_t count, FrogletStatus *status) {
    FletLlvmHttpServer *server = (FletLlvmHttpServer *)self.payload.reference;
    switch (member) {
        case FLETLLVM_HTTP_GET:
        case FLETLLVM_HTTP_POST:
            fletllvm_http_add_route(server, member == FLETLLVM_HTTP_GET ? "GET" : "POST", args[0], args[1], status);
            return froglet_null();
        case FLETLLVM_HTTP_ROUTE: {
            if (args[0].kind != FROGLET_STRING || froglet_as_text(args[0])->wide || !fletllvm_http_is_token(fletllvm_http_units(args[0]))) {
                fletllvm_http_invalid(status, "route method must be an HTTP method name such as PUT.");
                return froglet_null();
            }
            char *method = fletllvm_http_cstr(args[0], status);
            for (char *at = method; at != NULL && *at != '\0'; at++)
                *at = *at >= 'a' && *at <= 'z' ? (char)(*at - 32) : *at;
            if (method != NULL)
                fletllvm_http_add_route(server, method, args[1], args[2], status);
            free(method);
            return froglet_null();
        }
        case FLETLLVM_HTTP_NOT_FOUND:
            if (fletllvm_http_is_handler(args[0], status))
                froglet_assign(&server->not_found, args[0]);
            return froglet_null();
        case FLETLLVM_HTTP_LISTEN: {
            FrogletValue loopback = count == 1 ? froglet_text_from_cstr("127.0.0.1", status) : froglet_null();
            if (!froglet_failed(status))
                fletllvm_http_listen(self, args[0], count == 1 ? loopback : args[1], status);
            froglet_release(&loopback);
            return froglet_null();
        }
        case FLETLLVM_HTTP_STOP:
            fletllvm_http_stop(server);
            return froglet_null();
        case FLETLLVM_HTTP_PORT:
            return froglet_from_i64(server->listening ? server->port : 0);
        case FLETLLVM_HTTP_URL:
            return fletllvm_http_url(server, status);
        default:
            return froglet_from_bool(server->listening);
    }
}

/* A member of one of the four, by its name: `count` arguments, or -1 for a property. */
static void fletllvm_http_member(FrogletValue self, const char *name, const FrogletValue *args, int32_t count, FrogletValue *out,
    FrogletStatus *status) {
    static const struct { const FrogletClassDef *of; const char *name; uint8_t member; int8_t least; int8_t most; } members[] = {
#define FLETLLVM_HTTP_OF fletllvm_http_server_class
#define X(NAME, MEMBER, LEAST, MOST) { &FLETLLVM_HTTP_OF, NAME, FLETLLVM_HTTP_##MEMBER, LEAST, MOST }
        X("get", GET, 2, 2), X("post", POST, 2, 2), X("route", ROUTE, 3, 3), X("notFound", NOT_FOUND, 1, 1), X("listen", LISTEN, 1, 2),
        X("stop", STOP, 0, 0), X("port", PORT, -1, -1), X("url", URL, -1, -1), X("listening", LISTENING, -1, -1),
#undef FLETLLVM_HTTP_OF
#define FLETLLVM_HTTP_OF fletllvm_http_request_class
        X("method", METHOD, -1, -1), X("path", PATH, -1, -1), X("query", QUERY, -1, -1), X("headers", HEADERS, -1, -1),
        X("params", PARAMS, -1, -1), X("body", BODY, -1, -1), X("form", FORM, -1, -1), X("header", HEADER, 1, 1),
#undef FLETLLVM_HTTP_OF
#define FLETLLVM_HTTP_OF fletllvm_http_response_class
        X("status", STATUS, 1, 1), X("header", SET_HEADER, 2, 2), X("text", TEXT, 1, 1), X("html", HTML, 1, 1), X("json", JSON, 1, 1),
        X("bytes", BYTES, 2, 2), X("events", EVENTS, 0, 0),
#undef FLETLLVM_HTTP_OF
#define FLETLLVM_HTTP_OF fletllvm_http_events_class
        X("send", SEND, 1, 2), X("close", CLOSE_EVENTS, 0, 0), X("open", OPEN, -1, -1)
#undef X
#undef FLETLLVM_HTTP_OF
    };
    const FrogletClassDef *klass = froglet_class_of(froglet_as_object(self));
    size_t index = 0, known = sizeof members / sizeof *members;
    while (index < known && (members[index].of != klass || (members[index].least < 0) != (count < 0) || strcmp(members[index].name, name) != 0))
        index++;
    if (index == known) {
        fletllvm_fail_saying(status, "FLET3004", "Type '%s' has no %s '%s'.", klass->name, count < 0 ? "property" : "method", name);
        return;
    }
    if (count >= 0 && (count < members[index].least || count > members[index].most)) {
        fletllvm_fail_saying(status, "FLET9015", "Native member 'std.http.%s.%s' received an invalid argument count.", klass->name, name);
        return;
    }
    int member = members[index].member;
    FrogletValue result = froglet_null();
    if (klass == &fletllvm_http_server_class) {
        result = fletllvm_http_server_member(self, member, args, count, status);
    } else if (klass == &fletllvm_http_events_class) {
        FletLlvmHttpEvents *events = (FletLlvmHttpEvents *)self.payload.reference;
        if (member == FLETLLVM_HTTP_SEND)
            result = froglet_from_bool(fletllvm_http_send_event(events, args[0], count > 1 ? args[1] : froglet_null(), status));
        else if (member == FLETLLVM_HTTP_OPEN)
            result = froglet_from_bool(events->connection != NULL);
        else if (events->connection != NULL)
            fletllvm_http_end_events(events->connection);
    } else {
        FletLlvmHttpExchange *exchange = ((FletLlvmHttpHandle *)self.payload.reference)->exchange;
        if (exchange == NULL)
            fletllvm_fail_saying(status, FLETLLVM_HTTP_FINISHED,
                "This %s belongs to a request that has already been answered; use it only inside its handler.", klass->name);
        else if (klass == &fletllvm_http_request_class)
            result = fletllvm_http_request_member(exchange, member, args, status);
        else if (member == FLETLLVM_HTTP_EVENTS)
            result = fletllvm_http_open_events(exchange, status);
        else if (fletllvm_http_response_member(exchange, member, args, status))
            result = froglet_retain(self);
    }
    if (froglet_failed(status))
        froglet_release(&result);
    else
        froglet_move(out, result);
}
#endif
