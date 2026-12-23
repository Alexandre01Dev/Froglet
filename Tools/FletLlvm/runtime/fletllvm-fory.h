/* std.fory and std.codec (Bundled/std.fory, Bundled/std.codec) in a native program: values to bytes and back by their
 * static types, in the Apache Fory XLang format, as JSON, or raw. Each call takes the runtime's name of its type first.
 * Included by fletllvm-full-rt.c. */
static void fletllvm_fory_call(FletLlvmModule *mod, uint8_t id, const FrogletValue *args, int32_t argc, FrogletValue *out, FrogletStatus *status) {
    (void)mod; (void)id; (void)args; (void)argc; (void)out;
    froglet_fail(status, "FLET3301", "std.fory is not written yet.");
}
