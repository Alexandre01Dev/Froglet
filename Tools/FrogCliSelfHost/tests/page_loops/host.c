/* A small page for an application built as a library: host <app.html> <steps.json>. It holds the templates of the page, answers
 * what std.ui asks, runs the timers of 0 ms, and does the steps of Examples/Froglet/web_weight/check/page.mjs that its loops page
 * needs (click, each, text), printing what that prints. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "app.h"

enum { DOCUMENT = 1, BODY = 2, MOST = 1 << 16, ATTRIBUTES = 8 };
static struct node {
    char *tag, *text, *name[ATTRIBUTES], *value[ATTRIBUTES];
    int parent, first, last, before, after;
    int64_t click;
} nodes[MOST];
static int made = BODY;
static int64_t timers[1024], found[MOST];
static int timer_count;
static app_runtime *runtime;

static char *copy(const char *text, size_t length) {
    char *made_text = malloc(length + 1);
    memcpy(made_text, text, length);
    made_text[length] = 0;
    return made_text;
}

static int add(const char *tag, const char *text) {
    if (++made == MOST) exit(3);
    nodes[made].tag = tag == NULL ? NULL : copy(tag, strlen(tag));
    nodes[made].text = text == NULL ? NULL : copy(text, strlen(text));
    return made;
}

static void take(int node) {
    struct node *n = &nodes[node];
    if (n->parent == 0) return;
    *(n->before ? &nodes[n->before].after : &nodes[n->parent].first) = n->after;
    *(n->after ? &nodes[n->after].before : &nodes[n->parent].last) = n->before;
    n->parent = n->before = n->after = 0;
}

/* Puts the node before `after`, or last (0). */
static void put(int parent, int node, int after) {
    take(node);
    int before = after ? nodes[after].before : nodes[parent].last;
    nodes[node].parent = parent;
    nodes[node].before = before;
    nodes[node].after = after;
    *(before ? &nodes[before].after : &nodes[parent].first) = node;
    *(after ? &nodes[after].before : &nodes[parent].last) = node;
}

static char **attribute(int node, const char *name, int make) {
    for (int i = 0; i < ATTRIBUTES; i++) {
        if (nodes[node].name[i] == NULL && make) nodes[node].name[i] = copy(name, strlen(name));
        if (nodes[node].name[i] != NULL && strcmp(nodes[node].name[i], name) == 0) return &nodes[node].value[i];
    }
    return NULL;
}

static void set(int node, const char *name, const char *value) {
    char **at = attribute(node, name, 1);
    if (at == NULL) exit(3);
    *at = value == NULL ? NULL : copy(value, strlen(value));
}

static const char *get(int node, const char *name) {
    char **at = attribute(node, name, 0);
    return at == NULL ? NULL : *at;
}

static int clone(int node) {
    int same = add(nodes[node].tag, nodes[node].text);
    for (int i = 0; i < ATTRIBUTES; i++)
        if (nodes[node].value[i] != NULL) set(same, nodes[node].name[i], nodes[node].value[i]);
    for (int child = nodes[node].first; child; child = nodes[child].after) put(same, clone(child), 0);
    return same;
}

/* The elements under a node, in order, that have the attribute, with that value when one is given. */
static int select_nodes(int node, const char *name, const char *value, int count) {
    for (int child = nodes[node].first; child; child = nodes[child].after) {
        const char *has = get(child, name);
        if (has != NULL && (value == NULL || strcmp(has, value) == 0)) found[count++] = child;
        count = select_nodes(child, name, value, count);
    }
    return count;
}

static void show(int node) {
    if (nodes[node].text != NULL) printf("%s", nodes[node].text);
    for (int child = nodes[node].first; child; child = nodes[child].after) show(child);
}

static void host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    (void)context;
    int node = (int)call->node, other = (int)call->other;
    char *text = call->text == NULL ? NULL : copy(call->text, call->text_length);
    char *text2 = call->text2 == NULL ? NULL : copy(call->text2, call->text2_length);
    switch (call->op) {
    case 1: result->value = DOCUMENT; break;
    case 2: timers[timer_count++] = call->other; result->value = 1; break;
    case 10:                                                            /* getElementById: a template's, here */
        for (int i = BODY + 1; i <= made && result->value == 0; i++)
            if (nodes[i].parent == 0 && get(i, "id") != NULL && strcmp(get(i, "id"), text) == 0) result->value = i;
        break;
    case 13: result->value = add(text, NULL); break;                    /* createElement */
    case 14: result->value = BODY; break;
    case 19: result->value = add(NULL, text); break;                    /* createTextNode */
    case 30: nodes[node].click = call->other; break;                    /* addEventListener */
    case 41: nodes[node].text = copy(text, strlen(text)); break;        /* a text's data */
    case 48: set(node, text, text2); break;
    case 49: if (get(node, text) != NULL) set(node, text, NULL); break;
    case 50: result->value = get(node, text) != NULL; break;
    case 51: set(node, text, call->number ? "" : NULL); break;
    case 52: put(node, other, 0); result->value = other; break;
    case 160: put(node, add(NULL, text), 0); break;                     /* append, of a text */
    case 54: take(node); break;
    case 56: put(node, other, (int)call->number); result->value = other; break;
    case 57: put(nodes[node].parent, other, node); take(node); break;
    case 58: put(nodes[node].parent, other, node); break;
    case 61:
        if (strcmp(text, "[data-fx]") != 0) exit(4);
        result->nodes = found;
        result->node_count = (size_t)select_nodes(node, "data-fx", NULL, 0);
        break;
    case 64: result->value = nodes[node].parent; break;
    case 66: for (int child = nodes[node].first; child && !result->value; child = nodes[child].after) if (nodes[child].tag) result->value = child; break;
    case 71: result->value = clone(node); break;
    case 72: result->value = node; break;                               /* a template's content */
    default: printf("[operation %u is not in this host]\n", call->op); exit(4);
    }
    free(text);
    free(text2);
}

static void done(const char *what, app_status status) {
    if (status != APP_OK) printf("[%s stopped: %s %s]\n", what, app_error_code(runtime), app_error_message(runtime));
    while (timer_count > 0) {
        int64_t timer = timers[0];
        memmove(timers, timers + 1, (size_t)--timer_count * sizeof *timers);
        status = app_dom_dispatch(runtime, timer, 0);
        if (status != APP_OK) printf("[a timer stopped: %s %s]\n", app_error_code(runtime), app_error_message(runtime));
        app_dom_forget(runtime, timer);
    }
}

static char *read_file(const char *path) {
    FILE *file = fopen(path, "rb");
    if (file == NULL) exit(2);
    char *all = calloc(1, 1 << 20);
    size_t length = fread(all, 1, (1 << 20) - 1, file);
    fclose(file);
    return length ? all : NULL;
}

/* One template: its elements, their attributes between double quotes or bare, and its texts. Gives where it ends. */
static char *read_template(char *at) {
    int open = 0;
    do {
        if (strncmp(at, "</", 2) == 0) {
            at = strchr(at, '>') + 1;
            if (nodes[open].parent == 0) return at;
            open = nodes[open].parent;
        } else if (*at == '<') {
            size_t length = strcspn(++at, " >");
            char *tag = copy(at, length);
            int node = add(tag, NULL);
            free(tag);
            for (at += length; *at == ' ';) {
                length = strcspn(++at, "= >");
                char *name = copy(at, length), *value = "";
                at += length;
                if (*at == '=') {
                    length = strcspn(at += 2, "\"");
                    value = copy(at, length);
                    at += length + 1;
                }
                set(node, name, value);
                free(name);
            }
            at++;
            if (open) put(open, node, 0);
            open = node;
        } else {
            size_t length = strcspn(at, "<");
            char *text = copy(at, length);
            put(open, add(NULL, text), 0);
            free(text);
            at += length;
        }
    } while (*at);
    return at;
}

int main(int count, char **given) {
    if (count != 3) return 2;
    char *at = read_file(given[1]), *steps = read_file(given[2]), step[16], where[64];
    while ((at = strstr(at, "<template id=")) != NULL) at = read_template(at);
    if (app_runtime_create(&runtime) != APP_OK) return 1;
    app_dom_attach(runtime, host, NULL);
    done("start", app_start(runtime));
    for (; (steps = strchr(steps, '{')) != NULL; steps++) {
        if (sscanf(steps, "{\"%15[a-z]\": \"%63[^\"]\"", step, where) != 2) continue;
        int64_t chosen[64];
        int many = select_nodes(BODY, where[0] == '#' ? "id" : "class", where + 1, 0);
        if (many == 0 || many > 64) { printf("%s: none\n", where); continue; }
        memcpy(chosen, found, (size_t)many * sizeof *chosen);
        if (strcmp(step, "text") == 0) { printf("%s: ", where); show((int)chosen[0]); printf("\n"); continue; }
        for (int i = 0; i < (strcmp(step, "each") == 0 ? many : 1); i++) done("a click", app_dom_dispatch(runtime, nodes[chosen[i]].click, 1));
    }
    app_runtime_destroy(runtime);
    return 0;
}
