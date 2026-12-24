/* Six threads, each with states of Lua of its own that come and go, in one library: what one gave it, another calls and has it let go of. */
#include <lauxlib.h>
#include <lua.h>
#include <lualib.h>
#include <pthread.h>
#include <stdio.h>

static void *work(void *script) {
    for (int turn = 0; turn < 3; turn++) {
        lua_State *L = luaL_newstate();
        luaL_openlibs(L);
        if (luaL_dofile(L, (const char *)script) != 0)
            printf("failed: %s\n", lua_tostring(L, -1));
        else
            printf("%s\n", lua_tostring(L, -1));
        lua_close(L);
    }
    return NULL;
}

int main(void) {
    pthread_t threads[6];
    static char script[] = "work.lua";
    for (int k = 0; k < 6; k++)
        pthread_create(&threads[k], NULL, work, script);
    for (int k = 0; k < 6; k++)
        pthread_join(threads[k], NULL);
    return 0;
}
