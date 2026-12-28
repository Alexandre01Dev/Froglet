/* bench/calls.sh: nanoseconds of one call from C into Froglet, and of a loop of ten million turns: the same functions in
 * a native library (frog build --lib) and as bytecode in FletVm's embedding library, an event and a message of a page in
 * its page runner, and LuaJIT where there is one. The least of several rounds, in processor time. */
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#include "fletvm_dom.h"
#include "fletvm_embed.h"
#include "script.h"
#ifdef WITH_LUA
#include <lauxlib.h>
#include <lua.h>
#include <lualib.h>
#endif

static double now(void) {
    struct timespec at;
    clock_gettime(CLOCK_PROCESS_CPUTIME_ID, &at);
    return (double)at.tv_sec * 1e9 + (double)at.tv_nsec;
}

static void must(int ok, const char *what) {
    if (!ok) {
        fprintf(stderr, "%s failed\n", what);
        exit(1);
    }
}

#define LEAST(best, rounds, count, call) do { \
    for (int round = 0; round < rounds; round++) { \
        double start = now(); \
        for (int turn = 0; turn < (count); turn++) { call; } \
        double each = (now() - start) / (count); \
        if (round == 0 || each < best) best = each; \
    } } while (0)

static fletvm_embed_runtime *machine;
static int64_t module;

static int64_t lookup(const char *name) {
    int64_t function = -1;
    fletvm_embed_lookup(machine, module, name, strlen(name), &function);
    must(function >= 0, name);
    return function;
}

static int64_t invoke(int64_t function, int64_t a, int64_t b, int count) {
    int64_t answer = 0;
    fletvm_embed_argClear(machine);
    fletvm_embed_argInt(machine, a);
    if (count == 2)
        fletvm_embed_argInt(machine, b);
    fletvm_embed_invoke(machine, module, function, &answer);
    must(answer == 1, "invoke");
    fletvm_embed_resultInt(machine, &answer);
    return answer;
}

static int64_t click, message;

static void page_host(void *context, const FrogletDomCall *call, FrogletDomResult *result) {
    (void)context;
    if (call->op == 1)
        result->value = 1; /* document */
    else if (call->op == 30)
        click = call->other; /* addEventListener */
    else if (call->op == 6)
        message = call->other; /* onMessage */
    else
        result->value = 5;
}

int main(int count, char **arguments) {
    must(count == 3, "usage: calls <script.fletbc> <page.fletbc>");
    double call = 0, loop = 0;
    int64_t sum = 0, kept = 0;

    script_runtime *native = NULL;
    must(script_runtime_create(&native) == SCRIPT_OK, "the native library");
    LEAST(call, 9, 1000000, { script_add(native, turn, 1, &sum); kept += sum; });
    LEAST(loop, 5, 1, { script_turns(native, 10000000 + round, &sum); kept += sum; });
    printf("native library   a call %7.1f ns   10M turns %8.2f ms\n", call, loop / 1e6);

    must(fletvm_embed_runtime_create(&machine) == FLETVM_EMBED_OK, "the embedding library");
    fletvm_embed_load(machine, arguments[1], strlen(arguments[1]), &module);
    must(module != 0, arguments[1]);
    int64_t add = lookup("add"), turns = lookup("turns");
    for (int limited = 0; limited < 2; limited++) {
        if (limited)
            fletvm_embed_limits(machine, 1000000000, (int64_t)1 << 28);
        LEAST(call, 9, 20000, kept += invoke(add, turn, 1, 2));
        LEAST(loop, 3, 1, kept += invoke(turns, 10000000, 0, 1));
        printf("bytecode%s a call %7.1f ns   10M turns %8.2f ms\n", limited ? ", limits" : "        ", call, loop / 1e6);
    }

    fletvm_dom_runtime *pages = NULL;
    fletvm_dom_string answer = { NULL, 0 };
    must(fletvm_dom_runtime_create(&pages) == FLETVM_DOM_OK, "the page runner");
    fletvm_dom_open(pages, arguments[2], strlen(arguments[2]), &answer);
    must(answer.length == 0, answer.utf8 == NULL ? arguments[2] : answer.utf8);
    fletvm_dom_string_free(&answer);
    must(fletvm_dom_dom_attach(pages, page_host, NULL) == FLETVM_DOM_OK, "attach");
    must(fletvm_dom_start(pages) == FLETVM_DOM_OK, "start");
    must(click != 0 && message != 0, "the page's listeners");
    must(fletvm_dom_dom_dispatch(pages, click, 5) == FLETVM_DOM_OK, "an event");
    LEAST(call, 9, 10000, fletvm_dom_dom_dispatch(pages, click, 5));
    LEAST(loop, 9, 10000, fletvm_dom_dom_message(pages, message, "hud", 3, "{\"health\":70}", 13));
    printf("page, bytecode   an event %5.1f ns   a message %8.1f ns\n", call, loop);

#ifdef WITH_LUA
    lua_State *lua = luaL_newstate();
    luaL_openlibs(lua);
    must(luaL_dostring(lua, "function add(a, b) return a + b end\n"
        "function turns(count) local total, index = 0, 0 while index < count do total = total + index % 7 index = index + 1 end return total end") == 0, "Lua");
    for (int interpreted = 0; interpreted < 2; interpreted++) {
        if (interpreted)
            must(luaL_dostring(lua, "if jit then jit.off() jit.flush() end") == 0, "jit.off");
        LEAST(call, 9, 1000000, {
            lua_getglobal(lua, "add"); lua_pushnumber(lua, turn); lua_pushnumber(lua, 1);
            lua_call(lua, 2, 1); kept += (int64_t)lua_tonumber(lua, -1); lua_pop(lua, 1); });
        LEAST(loop, 5, 1, {
            lua_getglobal(lua, "turns"); lua_pushnumber(lua, 10000000);
            lua_call(lua, 1, 1); kept += (int64_t)lua_tonumber(lua, -1); lua_pop(lua, 1); });
        printf("LuaJIT, %s a call %7.1f ns   10M turns %8.2f ms\n", interpreted ? "jit off" : "jit on ", call, loop / 1e6);
    }
#endif
    return kept == 0;
}
