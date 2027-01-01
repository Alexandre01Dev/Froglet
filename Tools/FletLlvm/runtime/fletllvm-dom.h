/*
 * fletllvm-dom.h: what a page library asks of its host (Docs/froglet/c-abi.md, "Pages"). A library whose code reaches
 * std.dom is built with FLETLLVM_PAGE=1 (Tools/FrogCliSelfHost/src/Cli/LibEmitter.flet) and only then is this file in its
 * runtime: a program and any other library have none of it.
 *
 * Froglet's own copy of the page part of LilyFrame's page runner (native/lilyframe-host/fletvm/fletvm-dom.c, and the C
 * it takes from Froglet/Compilation/C/FletCDom.cs), without the runner's link channel. std.webgl is in fletllvm-webgl.h. The
 * runner keeps its files: it runs bytecode from the network, and these only run a library built from local sources.
 */
#ifndef FLETLLVM_DOM_H
#define FLETLLVM_DOM_H

/* FrogletDomCall, FrogletDomResult and FrogletDomHostFn. */
#include "fletllvm-lib.h"

#define FROGLET_DOM_MAX_LISTENERS 65536
/* The longest reason of the host's a failure keeps, in bytes. */
#define FLETLLVM_PAGE_REASON 480

static FrogletDomHostFn froglet_dom_host;
static void *froglet_dom_context;
static int64_t froglet_dom_document_id;
static FrogletValue *froglet_dom_listeners;
static int64_t froglet_dom_listener_count;
static int64_t froglet_dom_listener_capacity;
/* The slots holding a function: the others were let go by the host (dom_forget) and are taken again. */
static int64_t froglet_dom_listener_live;
/* No slot below it was let go: where the next function looks for a free one. */
static int64_t froglet_dom_listener_free_from;
/* The table's slots by function (its reference), so that a function is found without walking the table:
 * open addressing in a power of two of entries, each a slot (from 1), 0 for none, -1 for one let go since. A
 * page that builds 6,000 rows with a listener each walked the table twice for each: 90 million steps a render. */
static int64_t *froglet_dom_listener_index;
static int64_t froglet_dom_listener_index_capacity;
/* The entries not 0: the slots held, and those let go since the index was last built. */
static int64_t froglet_dom_listener_index_used;
/* std.trace: how many measures are open, and which of the 64 innermost reached the host (bit d: depth d). */
static int64_t froglet_trace_depth;
static uint64_t froglet_trace_sent;

static FrogletValue froglet_dom_handle(int64_t id, int tag) {
    FrogletValue value = froglet_null();
    value.payload.bits = (uint64_t)id;
    value.kind = FROGLET_HANDLE;
    value.auxiliary = (uint8_t)tag;
    return value;
}

/* A page value of the expected tag (0: any), or null: FLET3304 as a missing element in a browser. */
static bool froglet_dom_node(FrogletValue value, int tag, int64_t *out, FrogletStatus *status) {
    if (value.kind == FROGLET_NULL) {
        froglet_fail(status, "FLET3304", "The receiver of a page call is null (an element that was not found?).");
        return false;
    }
    /* (11, a Node parameter, takes an Element, a Text or a DocumentFragment: 2, 9, 10.) */
    bool fits = tag == 0 || value.auxiliary == tag ||
        (tag == 11 && (value.auxiliary == 2 || value.auxiliary == 9 || value.auxiliary == 10));
    if (value.kind != FROGLET_HANDLE || !fits || value.auxiliary == 8) {
        froglet_fail(status, "FLET2005", "A page call was given a value of another type.");
        return false;
    }
    *out = (int64_t)value.payload.bits;
    return true;
}

static void froglet_dom_free(char **owned) {
    free(owned[0]);
    free(owned[1]);
    owned[0] = owned[1] = NULL;
}

/* A String argument: text, then text2, as UTF-8 the call owns until the host answers. */
static bool froglet_dom_text_argument(FrogletDomCall *call, FrogletValue value, char **owned,
        int *texts, FrogletStatus *status) {
    if (value.kind != FROGLET_STRING) {
        froglet_fail(status, "FLET2005", "A page call expects a String.");
        return false;
    }
    size_t length = 0;
    char *utf8 = froglet_lib_text_to_utf8(value, &length);
    if (utf8 == NULL) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "A page call's text could not be allocated.");
        return false;
    }
    owned[*texts] = utf8;
    if (*texts == 0) {
        call->text = utf8;
        call->text_length = length;
    } else {
        call->text2 = utf8;
        call->text2_length = length;
    }
    (*texts)++;
    return true;
}

/* A handle, a listener or an Int: other, then number (a Bool is always number). */
static void froglet_dom_number_argument(FrogletDomCall *call, int64_t value, int *numbers) {
    if (*numbers == 0)
        call->other = value;
    else
        call->number = value;
    (*numbers)++;
}

/* Whether a listener index names a function the table holds (not one the host let go). */
static bool froglet_dom_listener_held(int64_t listener) {
    return listener >= 1 && listener <= froglet_dom_listener_count
        && froglet_dom_listeners[listener - 1].kind != FROGLET_NULL;
}

/* Where a function's entry starts looking in the index (`froglet_dom_listener_index`). */
static uint64_t froglet_dom_listener_hash(const void *reference) {
    uint64_t h = (uint64_t)(uintptr_t)reference * UINT64_C(0x9E3779B97F4A7C15);
    return h ^ (h >> 29);
}

/* The slot (from 1) that holds the function of this reference, or 0. */
static int64_t froglet_dom_listener_find(const void *reference) {
    if (froglet_dom_listener_index_capacity == 0)
        return 0;
    uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
    for (uint64_t at = froglet_dom_listener_hash(reference) & mask;; at = (at + 1) & mask) {
        int64_t slot = froglet_dom_listener_index[at];
        if (slot == 0)
            return 0;
        if (slot > 0 && froglet_dom_listeners[slot - 1].kind != FROGLET_NULL
                && froglet_dom_listeners[slot - 1].payload.reference == reference)
            return slot;
    }
}

/* The slot (from 1) put in the index under the function it holds: room made first (`_reserve`). */
static void froglet_dom_listener_index_put(int64_t slot) {
    uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
    uint64_t at = froglet_dom_listener_hash(froglet_dom_listeners[slot - 1].payload.reference) & mask;
    while (froglet_dom_listener_index[at] > 0)
        at = (at + 1) & mask;
    if (froglet_dom_listener_index[at] == 0)
        froglet_dom_listener_index_used++;
    froglet_dom_listener_index[at] = slot;
}

/* Room in the index for one more function, at most half of its entries taken: built again from the table,
 * without the slots let go, four times as large as the functions held when it must grow. False when it cannot
 * be allocated. */
static bool froglet_dom_listener_index_reserve(void) {
    if ((froglet_dom_listener_index_used + 1) * 2 <= froglet_dom_listener_index_capacity)
        return true;
    int64_t capacity = 16;
    while (capacity < (froglet_dom_listener_live + 1) * 4)
        capacity *= 2;
    int64_t *index = (int64_t *)froglet_mem_alloc((size_t)capacity * sizeof(int64_t));
    if (index == NULL)
        return false;
    memset(index, 0, (size_t)capacity * sizeof(int64_t));
    froglet_mem_free(froglet_dom_listener_index);
    froglet_dom_listener_index = index;
    froglet_dom_listener_index_capacity = capacity;
    froglet_dom_listener_index_used = 0;
    for (int64_t slot = 1; slot <= froglet_dom_listener_count; slot++)
        if (froglet_dom_listeners[slot - 1].kind != FROGLET_NULL)
            froglet_dom_listener_index_put(slot);
    return true;
}

/* The index of a function in the table of listeners, added when asked (in the first slot let go, else at the
 * end); 0 for one never added. *fresh gets the index when this call added it (the caller lets it go if the
 * host refuses it). */
static int64_t froglet_dom_listener(FrogletValue function, bool add, int64_t *fresh,
        FrogletStatus *status) {
    if (function.kind != FROGLET_FUNCTION || (function.auxiliary & FROGLET_AUX_FRAME)) {
        froglet_fail(status, "FLET2028", "A listener must be a function.");
        return -1;
    }
    int64_t held = froglet_dom_listener_find(function.payload.reference);
    if (held > 0)
        return held;
    if (!add)
        return 0;
    if (froglet_dom_listener_live >= FROGLET_DOM_MAX_LISTENERS) {
        froglet_fail(status, "FLET3306", "A page script may hold 65536 listeners at most.");
        return -1;
    }
    if (!froglet_dom_listener_index_reserve()) {
        froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The index of listeners could not grow.");
        return -1;
    }
    if (froglet_dom_listener_live < froglet_dom_listener_count) {
        for (int64_t index = froglet_dom_listener_free_from; index < froglet_dom_listener_count; index++)
            if (froglet_dom_listeners[index].kind == FROGLET_NULL) {
                froglet_dom_listeners[index] = froglet_retain(function);
                froglet_dom_listener_live++;
                froglet_dom_listener_free_from = index + 1;
                froglet_dom_listener_index_put(index + 1);
                if (fresh != NULL)
                    *fresh = index + 1;
                return index + 1;
            }
    }
    if (froglet_dom_listener_count == froglet_dom_listener_capacity) {
        int64_t grown = froglet_dom_listener_capacity < 16 ? 16 : froglet_dom_listener_capacity * 2;
        FrogletValue *table = (FrogletValue *)froglet_mem_realloc(froglet_dom_listeners, (size_t)grown * sizeof(FrogletValue));
        if (table == NULL) {
            froglet_fail(status, FROGLET_OUT_OF_MEMORY, "The table of listeners could not grow.");
            return -1;
        }
        froglet_dom_listeners = table;
        froglet_dom_listener_capacity = grown;
    }
    froglet_dom_listeners[froglet_dom_listener_count++] = froglet_retain(function);
    froglet_dom_listener_live++;
    froglet_dom_listener_index_put(froglet_dom_listener_count);
    if (fresh != NULL)
        *fresh = froglet_dom_listener_count;
    return froglet_dom_listener_count;
}

/* A listener the host keeps no more (dom_forget): its function released, its slot free for the next one. */
static bool froglet_dom_forget_listener(int64_t listener) {
    if (!froglet_dom_listener_held(listener))
        return false;
    uint64_t mask = (uint64_t)froglet_dom_listener_index_capacity - 1;
    uint64_t at = froglet_dom_listener_hash(froglet_dom_listeners[listener - 1].payload.reference) & mask;
    while (froglet_dom_listener_index[at] != listener)
        at = (at + 1) & mask;
    froglet_dom_listener_index[at] = -1;
    froglet_release(&froglet_dom_listeners[listener - 1]);
    froglet_dom_listener_live--;
    if (listener - 1 < froglet_dom_listener_free_from)
        froglet_dom_listener_free_from = listener - 1;
    return true;
}

/* While the host answers a call of the page: it may not come back into the library before that, but to end its runtime. */
static bool fletllvm_page_asking;

static void fletllvm_page_ask(const FrogletDomCall *call, FrogletDomResult *result) {
    memset(result, 0, sizeof *result);
    if (froglet_dom_host == NULL) {
        /* It ended its runtime while it answered the question before this one. */
        result->status = 1;
        return;
    }
    fletllvm_page_asking = true;
    froglet_dom_host(froglet_dom_context, call, result);
    fletllvm_page_asking = false;
}

/* The host's refusal, with its reason, cut at a character's start, or `otherwise` when it gave none. */
static void fletllvm_page_refused(const FrogletDomResult *result, const char *code, const char *otherwise,
        FrogletStatus *status) {
    const char *said = otherwise;
    size_t length = strlen(otherwise);
    if (result->text != NULL && result->text_length > 0) {
        said = result->text;
        length = result->text_length;
    }
    if (length > FLETLLVM_PAGE_REASON) {
        length = FLETLLVM_PAGE_REASON;
        while (length > 0 && ((unsigned char)said[length] & 0xC0u) == 0x80u)
            length--;
    }
    char *kept = (char *)malloc(length + 1);
    if (kept != NULL) {
        memcpy(kept, said, length);
        kept[length] = '\0';
    }
    fletllvm_fail_with(status, code, kept);
}

/* ── What waits: `await` and sleep() in a page ──
 * A page has its host's loop, not one of its own. After each call of the host's into the page what is ready goes on, and for what waits for
 * a time the host is asked for one timer, setTimeout's, whose listener is no function of the page's: the numbers after those
 * of its functions, one after the other, so that a timer taken for lost is not taken for the one set since. */

#define FLETLLVM_PAGE_WAKES 1024
static bool fletllvm_page_timer_set;
static int64_t fletllvm_page_timer;
static int64_t fletllvm_page_timer_wake = FROGLET_DOM_MAX_LISTENERS;
static double fletllvm_page_timer_due;

static bool fletllvm_page_is_wake(int64_t listener) {
    return listener > FROGLET_DOM_MAX_LISTENERS && listener <= FROGLET_DOM_MAX_LISTENERS + FLETLLVM_PAGE_WAKES;
}

/* The host calls back in `wait` seconds at the latest. One that refuses is asked again at its next call; one that is a second
 * late has lost its timer (another host took the page), and is asked again too. */
static void fletllvm_page_wake_in(double wait) {
    double now = froglet_clock_now(), due = now + wait;
    /* A timer's time is read twice: a millisecond is no earlier one. */
    if (froglet_dom_host == NULL || (fletllvm_page_timer_set && fletllvm_page_timer_due <= due + 0.001 && now < fletllvm_page_timer_due + 1.0))
        return;
    FrogletDomCall call;
    FrogletDomResult result;
    memset(&call, 0, sizeof call);
    call.number = -1;
    if (fletllvm_page_timer_set) {
        call.op = 4u; /* clearTimeout */
        call.other = fletllvm_page_timer;
        fletllvm_page_ask(&call, &result);
        fletllvm_page_timer_set = false;
    }
    call.op = 2u; /* setTimeout: what waits for longer than its number holds is woken, and waits again */
    fletllvm_page_timer_wake = fletllvm_page_is_wake(fletllvm_page_timer_wake + 1) ? fletllvm_page_timer_wake + 1 : FROGLET_DOM_MAX_LISTENERS + 1;
    call.other = fletllvm_page_timer_wake;
    call.number = wait < 2000000.0 ? (int64_t)ceil(wait * 1000.0) : INT64_C(2000000000);
    fletllvm_page_ask(&call, &result);
    fletllvm_page_timer_set = result.status == 0;
    fletllvm_page_timer = result.value;
    fletllvm_page_timer_due = due;
}

/* What is ready goes on, and the host wakes the rest. */
static void fletllvm_page_go_on(uint64_t mark, FrogletStatus *status) {
    double wait = froglet_futures_go_on(mark, status);
    if (wait >= 0.0)
        fletllvm_page_wake_in(wait);
}

/* The host asked: its refusal is FLET3305, a node it does not have FLET3304, a bound FLET3306. */
static bool froglet_dom_invoke(const FrogletDomCall *call, FrogletDomResult *result, FrogletStatus *status) {
    if (froglet_dom_host == NULL) {
        froglet_fail(status, "FLET3301", "std.dom needs a page: the host attaches one with <lib>_dom_attach.");
        return false;
    }
    fletllvm_page_ask(call, result);
    if (result->status == 0)
        return true;
    fletllvm_page_refused(result, result->status == 2 ? "FLET3304" : result->status == 3 ? "FLET3306" : "FLET3305",
        "The page refused the call.", status);
    return false;
}

static FrogletValue froglet_dom_result_text(const FrogletDomResult *result, bool nullable,
        FrogletStatus *status) {
    if (nullable && !result->has_text)
        return froglet_null();
    FrogletValue out = froglet_null();
    size_t length = result->text != NULL ? result->text_length : 0;
    if (froglet_lib_text_from_utf8(length > 0 ? result->text : "", length, &out, status) == 0)
        return out;
    if (status->code == NULL)
        froglet_fail(status, "FLET3305", "The page answered text that is not UTF-8.");
    return froglet_null();
}

/* ── std.dom ── */

/* A parameter: S String, I Int, B Bool, N a node of `tag`, A a node or a String's text (append, prepend), C the
 * console's value, L a listener (added), R a listener (looked for, on removal). A result: V nothing, I Int, B Bool,
 * S String, s String?, E List<Element>, N the node given, W the value assigned, H a handle of `tag`. */
typedef struct FletLlvmPageParameter { char type; uint8_t tag; uint8_t nullable; } FletLlvmPageParameter;
typedef struct FletLlvmPageMember {
    const char *name;
    uint16_t op;
    char result;
    uint8_t result_tag;
    uint8_t result_nullable;
    uint8_t receiver;
    uint8_t count;
    FletLlvmPageParameter parameters[2];
} FletLlvmPageMember;

static const FletLlvmPageMember fletllvm_page_members[] = {
#include "fletllvm-dom-members.h"
};
#define FLETLLVM_PAGE_MEMBERS ((int32_t)(sizeof fletllvm_page_members / sizeof fletllvm_page_members[0]))

/* For each native of the module: its member from 1, 0 when it is not the page's, -1 when it was not looked up yet; from -2
 * down, a function of std.webgl's (fletllvm_gl_functions). */
static int16_t *fletllvm_page_natives;
static int32_t fletllvm_page_native_count;

static int32_t fletllvm_gl_function(const char *name); /* fletllvm-webgl.h */

static int16_t fletllvm_page_member(const FletLlvmModule *mod, int32_t native) {
    if (fletllvm_page_native_count != mod->native_count) {
        int16_t *fresh = (int16_t *)realloc(fletllvm_page_natives, (size_t)mod->native_count * sizeof(int16_t));
        if (fresh == NULL)
            return 0;
        for (int32_t i = 0; i < mod->native_count; i++)
            fresh[i] = -1;
        fletllvm_page_natives = fresh;
        fletllvm_page_native_count = mod->native_count;
    }
    if (fletllvm_page_natives[native] == -1) {
        const char *name = mod->natives[native];
        int16_t found = 0;
        if (name != NULL && strncmp(name, "std.webgl.", 10) == 0) {
            int32_t function = fletllvm_gl_function(name + 10);
            found = function >= 0 ? (int16_t)(-2 - function) : 0;
        }
        if (name != NULL && strncmp(name, "std.dom.", 8) == 0)
            for (int32_t i = 0; i < FLETLLVM_PAGE_MEMBERS && found == 0; i++)
                if (strcmp(name + 8, fletllvm_page_members[i].name) == 0)
                    found = (int16_t)(i + 1);
        fletllvm_page_natives[native] = found;
    }
    return fletllvm_page_natives[native];
}

static bool fletllvm_page_wrong(FrogletStatus *status) {
    froglet_fail(status, "FLET2005", "A page call was given a value of another type.");
    return false;
}

#include "fletllvm-webgl.h"

/* One argument put in the call. False when it is refused (status says why). `*fresh` gets a listener this call added. */
static bool fletllvm_page_argument(const FletLlvmPageMember *member, FletLlvmPageParameter parameter, FrogletValue value,
        FrogletDomCall *call, char **owned, int *texts, int *numbers, int64_t *fresh, FrogletStatus *status) {
    int64_t node = 0;
    switch (parameter.type) {
    case 'S':
        return froglet_dom_text_argument(call, value, owned, texts, status);
    case 'I':
        if (value.kind != FROGLET_INTEGER)
            return fletllvm_page_wrong(status);
        froglet_dom_number_argument(call, froglet_as_i64(value), numbers);
        return true;
    case 'B':
        if (value.kind != FROGLET_BOOL)
            return fletllvm_page_wrong(status);
        call->number = froglet_as_bool(value) ? 1 : 0;
        return true;
    case 'A':
        if (value.kind == FROGLET_STRING) {
            call->op = member->op == 53u ? 161u : 160u;
            return froglet_dom_text_argument(call, value, owned, texts, status);
        }
        if (!froglet_dom_node(value, 11, &node, status))
            return false;
        froglet_dom_number_argument(call, node, numbers);
        return true;
    case 'C': {
        FrogletValue shown = value.kind == FROGLET_STRING ? froglet_retain(value) : froglet_text_display_value(value, status);
        bool ok = !froglet_failed(status) && froglet_dom_text_argument(call, shown, owned, texts, status);
        froglet_release(&shown);
        return ok;
    }
    case 'L':
    case 'R': {
        int64_t listener = froglet_dom_listener(value, parameter.type == 'L', parameter.type == 'L' ? fresh : NULL, status);
        if (listener < 0)
            return false;
        froglet_dom_number_argument(call, listener, numbers);
        return true;
    }
    default:
        if (!(parameter.nullable && value.kind == FROGLET_NULL) && !froglet_dom_node(value, parameter.tag, &node, status))
            return false;
        froglet_dom_number_argument(call, node, numbers);
        return true;
    }
}

/* A node's number as text: what a list of elements tells its rows apart by. */
static FrogletValue fletllvm_page_key(FrogletValue element, FrogletStatus *status) {
    int64_t node = 0;
    char digits[24];
    if (!froglet_dom_node(element, 2, &node, status))
        return froglet_null();
    snprintf(digits, sizeof digits, "%llu", (unsigned long long)node);
    return froglet_text_from_cstr(digits, status);
}

/* The host's elements as a List<Element>. */
static FrogletValue fletllvm_page_elements(const FrogletDomResult *result, FrogletStatus *status) {
    if (result->nodes != NULL && result->node_count > INT32_MAX) {
        froglet_fail(status, "FLET3306", "The page answered more elements than a list holds.");
        return froglet_null();
    }
    int64_t count = result->nodes != NULL ? (int64_t)result->node_count : 0;
    FrogletValue list = froglet_list_new(&fletllvm_any_list_def, count, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletValue *items = (FrogletValue *)froglet_as_list(list)->items;
    for (int64_t i = 0; i < count; i++)
        items[i] = froglet_dom_handle(result->nodes[i], 2);
    froglet_as_list(list)->count = count;
    return list;
}

static FrogletValue fletllvm_page_ask_member(const FletLlvmPageMember *member, const FrogletValue *args, int32_t argc,
        FrogletStatus *status) {
    int32_t first = member->receiver != 0 ? 1 : 0;
    if (argc < first || argc > first + member->count) {
        froglet_fail(status, "FLET2029", "A page call was given a wrong number of arguments.");
        return froglet_null();
    }
    if (strcmp(member->name, "__nodeKey") == 0)
        return argc == 1 ? fletllvm_page_key(args[0], status) : froglet_null();
    int64_t receiver = 0;
    if (first == 1 && !froglet_dom_node(args[0], member->receiver, &receiver, status))
        return froglet_null();
    if (member->op == 0) /* the console, or the same node under another type: no host call */
        return froglet_dom_handle(receiver, member->result_tag);
    bool document = member->receiver == 0 && member->result == 'H' && member->result_tag == 1;
    if (document && froglet_dom_document_id > 0)
        return froglet_dom_handle(froglet_dom_document_id, 1);
    FrogletDomCall call;
    FrogletDomResult result;
    char *owned[2] = { NULL, NULL };
    int texts = 0, numbers = 0;
    int64_t fresh = 0;
    bool ok = true;
    memset(&call, 0, sizeof call);
    call.op = member->op;
    call.node = receiver;
    call.number = -1;
    for (int32_t i = first; ok && i < argc; i++)
        ok = fletllvm_page_argument(member, member->parameters[i - first], args[i], &call, owned, &texts, &numbers, &fresh, status);
    /* A listener that was never added has nothing to remove. */
    if (ok && member->op == 31u && call.other == 0) {
        froglet_dom_free(owned);
        return froglet_null();
    }
    ok = ok && froglet_dom_invoke(&call, &result, status);
    froglet_dom_free(owned);
    if (!ok) {
        if (fresh > 0)
            froglet_dom_forget_listener(fresh);
        return froglet_null();
    }
    switch (member->result) {
    case 'I': return froglet_from_i64(result.value);
    case 'B': return froglet_from_bool(result.value != 0);
    case 'S': return froglet_dom_result_text(&result, false, status);
    case 's': return froglet_dom_result_text(&result, true, status);
    case 'N':
    case 'W': return froglet_retain(args[first]);
    case 'E': return fletllvm_page_elements(&result, status);
    case 'H':
        if (result.value <= 0) {
            if (!member->result_nullable)
                froglet_fail(status, "FLET3304", "The page has no such node.");
            return froglet_null();
        }
        if (document)
            froglet_dom_document_id = result.value;
        return froglet_dom_handle(result.value, member->result_tag);
    default: return froglet_null();
    }
}

/* ── std.trace, std.system, std.project, std.unbound and std.platform ── */

/* One operation whose arguments are texts (null: none). False without a host, or when it refuses. */
static bool fletllvm_page_say(uint32_t op, FrogletValue text, FrogletValue text2, FrogletDomResult *result) {
    memset(result, 0, sizeof *result);
    if (froglet_dom_host == NULL)
        return false;
    FrogletDomCall call;
    char *owned[2] = { NULL, NULL };
    memset(&call, 0, sizeof call);
    call.op = op;
    call.number = -1;
    if (text.kind == FROGLET_STRING && (owned[0] = froglet_lib_text_to_utf8(text, &call.text_length)) == NULL)
        return false;
    if (text2.kind == FROGLET_STRING && (owned[1] = froglet_lib_text_to_utf8(text2, &call.text2_length)) == NULL) {
        free(owned[0]);
        return false;
    }
    call.text = owned[0];
    call.text2 = owned[1];
    fletllvm_page_ask(&call, result);
    froglet_dom_free(owned);
    return result->status == 0;
}

/* Tracing never fails a page: without a host, or with one that refuses, a call does nothing and report is false. Of
 * nested measures the 64 innermost are sent, an end only for a begin that reached the host. */
static FrogletValue fletllvm_page_trace(uint8_t id, const FrogletValue *args, int32_t argc) {
    FrogletDomResult result;
    FrogletValue first = argc >= 1 ? args[0] : froglet_null();
    if (id == FLETLLVM_N_trace_mark) {
        (void)fletllvm_page_say(180u, first, argc >= 2 ? args[1] : froglet_null(), &result);
    } else if (id == FLETLLVM_N_trace_report) {
        return froglet_from_bool(fletllvm_page_say(183u, first, froglet_null(), &result) && result.value != 0);
    } else if (id == FLETLLVM_N_trace_measureBegin) {
        int64_t depth = froglet_trace_depth++;
        if (depth < 64) {
            uint64_t bit = (uint64_t)1 << depth;
            if (fletllvm_page_say(181u, first, froglet_null(), &result))
                froglet_trace_sent |= bit;
            else
                froglet_trace_sent &= ~bit;
        }
    } else if (froglet_trace_depth > 0) {
        int64_t depth = --froglet_trace_depth;
        uint64_t bit = depth < 64 ? (uint64_t)1 << depth : 0;
        if ((froglet_trace_sent & bit) != 0) {
            froglet_trace_sent &= ~bit;
            (void)fletllvm_page_say(182u, froglet_null(), froglet_null(), &result);
        }
    }
    return froglet_null();
}

/* A verb and its argument asked of the host: std.system's operation is 190, std.project's 191, std.unbound's 192. */
static FrogletValue fletllvm_page_question(uint32_t op, const char *module, const FrogletValue *args, int32_t argc,
        FrogletStatus *status) {
    char text[160];
    FrogletDomResult result;
    if (argc != 2 || args[0].kind != FROGLET_STRING || args[1].kind != FROGLET_STRING) {
        snprintf(text, sizeof text, "%s: a verb and its argument are Strings.", module);
        fletllvm_fail_with(status, "FLET2005", fletllvm_copied(text));
        return froglet_null();
    }
    if (froglet_dom_host == NULL) {
        snprintf(text, sizeof text, "%s: this library is attached to no page host.", module);
        fletllvm_fail_with(status, "FLET3006", fletllvm_copied(text));
        return froglet_null();
    }
    if (!fletllvm_page_say(op, args[0], args[1], &result)) {
        snprintf(text, sizeof text, "%s: the page host refused (it is not granted `%s`, or older than %s).", module,
            module + 4, module);
        fletllvm_page_refused(&result, "FLET3006", text, status);
        return froglet_null();
    }
    return froglet_dom_result_text(&result, false, status);
}

/* What the page's root says of the device in `attribute`; null when it says nothing, and the build's value stands. */
static FrogletValue fletllvm_page_device(const char *attribute, FrogletStatus *status) {
    FrogletDomResult result;
    if (!fletllvm_page_say(1u, froglet_null(), froglet_null(), &result) || result.value <= 0) /* document */
        return froglet_null();
    FrogletDomCall call;
    memset(&call, 0, sizeof call);
    call.number = -1;
    call.op = 15u; /* document.documentElement */
    call.node = result.value;
    fletllvm_page_ask(&call, &result);
    if (result.status != 0 || result.value <= 0)
        return froglet_null();
    call.op = 47u; /* getAttribute */
    call.node = result.value;
    call.text = attribute;
    call.text_length = strlen(attribute);
    fletllvm_page_ask(&call, &result);
    if (result.status != 0 || !result.has_text || result.text_length == 0)
        return froglet_null();
    return froglet_dom_result_text(&result, false, status);
}

/* ── What the runtime asks of this file ── */

/* The native `id` answered by the page; false when it is not a page's, and the runtime answers it. */
static bool fletllvm_page_call(FletLlvmModule *mod, int32_t native, uint8_t id, const FrogletValue *args, int32_t argc,
        FrogletValue *out, FrogletStatus *status) {
    FrogletValue value = froglet_null();
    switch (id) {
    case FLETLLVM_N_OTHER: {
        int16_t at = fletllvm_page_member(mod, native);
        if (at < -1) { /* std.webgl's */
            value = fletllvm_gl_call_function(-2 - at, args, argc, status);
            break;
        }
        if (at <= 0)
            return false;
        value = fletllvm_page_ask_member(&fletllvm_page_members[at - 1], args, argc, status);
        break;
    }
    case FLETLLVM_N_trace_mark:
    case FLETLLVM_N_trace_measureBegin:
    case FLETLLVM_N_trace_measureEnd:
    case FLETLLVM_N_trace_report:
        value = fletllvm_page_trace(id, args, argc);
        break;
    case FLETLLVM_N_nativesystem_ask: value = fletllvm_page_question(190u, "std.system", args, argc, status); break;
    case FLETLLVM_N_nativeproject_ask: value = fletllvm_page_question(191u, "std.project", args, argc, status); break;
    case FLETLLVM_N_nativeunbound_ask: value = fletllvm_page_question(192u, "std.unbound", args, argc, status); break;
    case FLETLLVM_N_nativesystem_available:
    case FLETLLVM_N_nativeproject_available:
    case FLETLLVM_N_nativeunbound_available: {
        FrogletDomResult result;
        FrogletValue verb = froglet_text_from_cstr("available", status);
        uint32_t op = id == FLETLLVM_N_nativesystem_available ? 190u : id == FLETLLVM_N_nativeproject_available ? 191u : 192u;
        FrogletValue none = froglet_text_empty();
        value = froglet_from_bool(!froglet_failed(status) && fletllvm_page_say(op, verb, none, &result));
        froglet_release(&none);
        froglet_release(&verb);
        break;
    }
    case FLETLLVM_N_nativeplatform_name:
    case FLETLLVM_N_nativeplatform_form:
        value = fletllvm_page_device(id == FLETLLVM_N_nativeplatform_name ? "data-platform" : "data-form-factor", status);
        if (value.kind == FROGLET_NULL && !froglet_failed(status))
            return false;
        break;
    default:
        return false;
    }
    froglet_move(out, value);
    return true;
}

/* The page types, by their tag. */
static const char *const fletllvm_page_types[] = { "", "Document", "Element", "Event", "DOMTokenList", "CSSStyleDeclaration",
    "Window", "Console", "Json", "Text", "DocumentFragment", "Node", "DOMStringMap", "DOMRect", "History", "Location" };

static const char *fletllvm_page_type_name(const FrogletValue *value) {
    uint8_t tag = value->auxiliary;
    return tag > 0 && tag < sizeof fletllvm_page_types / sizeof fletllvm_page_types[0] ? fletllvm_page_types[tag] : "Any";
}

/* Whether a page value is of the type `bare`, a name without '?'. An Element, a Text and a DocumentFragment are Nodes. */
static bool fletllvm_page_is(const FrogletValue *value, const char *bare) {
    uint8_t tag = value->auxiliary;
    if (strcmp(bare, "Node") == 0)
        return tag == 2 || tag == 9 || tag == 10 || tag == 11;
    return strcmp(bare, fletllvm_page_type_name(value)) == 0;
}

/* A listener called with as many arguments as it takes, up to what the page gives. */
static void fletllvm_page_run(FletLlvmModule *mod, int64_t listener, const FrogletValue *given, int32_t count,
        FrogletStatus *status) {
    /* Held for the call: a listener may take itself away. */
    FrogletValue function = froglet_retain(froglet_dom_listeners[listener - 1]);
    int32_t wants = froglet_as_closure(function)->definition->parameter_count;
    if (wants > count) {
        froglet_fail(status, "FLET2029", "The listener takes more arguments than the page gives.");
    } else {
        FrogletValue args[2] = { froglet_null(), froglet_null() };
        FrogletValue returned = froglet_null();
        for (int32_t i = 0; i < wants; i++)
            args[i] = froglet_retain(given[i]);
        fletllvm_call_value(mod, &function, args, wants, &returned, status);
        froglet_release(&returned);
        froglet_release(&args[0]);
        froglet_release(&args[1]);
    }
    froglet_release(&function);
}

/* The listeners let go when the runtime ends. */
static void froglet_dom_release(void) {
    for (int64_t index = 0; index < froglet_dom_listener_count; index++)
        froglet_release(&froglet_dom_listeners[index]);
    froglet_mem_free(froglet_dom_listeners);
    froglet_dom_listeners = NULL;
    froglet_dom_listener_count = froglet_dom_listener_capacity = froglet_dom_listener_live = 0;
    froglet_mem_free(froglet_dom_listener_index);
    froglet_dom_listener_index = NULL;
    froglet_dom_listener_index_capacity = froglet_dom_listener_index_used = froglet_dom_listener_free_from = 0;
    froglet_trace_depth = 0;
    froglet_trace_sent = 0;
    fletllvm_gl_release();
    froglet_dom_host = NULL;
    froglet_dom_context = NULL;
    froglet_dom_document_id = 0;
    fletllvm_page_timer_set = false;
    free(fletllvm_page_natives);
    fletllvm_page_natives = NULL;
    fletllvm_page_native_count = 0;
}

#endif /* FLETLLVM_DOM_H */
