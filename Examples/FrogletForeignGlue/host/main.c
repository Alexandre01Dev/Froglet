/* A stand-in for the application that loads the library (LilyFrame on a phone). It starts the platform's runtime, a
 * JVM when built with FROGLET_JVM (Swift needs nothing), then calls the Froglet library through its C API: greeting.h,
 * which frog build --lib writes. */
#include <stdio.h>
#include <string.h>

#include "greeting.h"

#ifdef FROGLET_JVM
#include <jni.h>
#include "froglet_foreign.h"
#endif

static void welcome(greeting_runtime *runtime, const char *name, int32_t hour) {
    greeting_string text = {0};
    if (greeting_welcome(runtime, name, strlen(name), hour, &text) == GREETING_OK) {
        printf("welcome(\"%s\", %d) = %s\n", name, (int)hour, text.utf8);
        greeting_string_free(&text);
    } else {
        printf("welcome(\"%s\", %d) failed: %s %s\n", name, (int)hour, greeting_error_code(runtime),
               greeting_error_message(runtime));
    }
}

int main(int argc, char **argv) {
#ifdef FROGLET_JVM
    /* On Android the JVM is already there and System.loadLibrary runs the glue's JNI_OnLoad; here the host starts a
     * JVM with the class path it was given (-Djava.class.path=...) and initializes the glue itself. */
    if (argc < 2) {
        puts("usage: host -Djava.class.path=<classes>");
        return 2;
    }
    JavaVMOption options[2];
    options[0].optionString = argv[1];
    options[1].optionString = "-Xcheck:jni";
    JavaVMInitArgs arguments = {.version = JNI_VERSION_1_8, .nOptions = 2, .options = options};
    JavaVM *vm = NULL;
    JNIEnv *env = NULL;
    if (JNI_CreateJavaVM(&vm, (void **)&env, &arguments) != JNI_OK || fletkt_bridge_init(vm, env) != 0) {
        puts("the JVM or the Kotlin bridge did not start");
        return 1;
    }
#else
    (void)argc;
    (void)argv;
#endif
    greeting_runtime *runtime = NULL;
    if (greeting_runtime_create(&runtime) != GREETING_OK) {
        puts("the Froglet runtime did not start");
        return 1;
    }
    welcome(runtime, "Ada", 9);
    welcome(runtime, "Grace", 23);
    welcome(runtime, "Zoë 🐸", 12);
    welcome(runtime, "", 9);
    greeting_runtime_destroy(runtime);
    return 0;
}
