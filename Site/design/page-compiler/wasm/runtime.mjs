// Fits a copy of frog's C runtime (Froglet/Native, Tools/FletLlvm/runtime) to wasm32-wasi:
//
//   node wasm/runtime.mjs <folder with Froglet/Native and Tools/FletLlvm/runtime>        the copy is changed in place
//
// The code that frog writes (LLVM IR) names no machine and passes only numbers and pointers to the runtime, but it reads some
// fields of the runtime's structures at the places they have with pointers of 8 bytes. Here a pointer has 4. So those
// structures keep the places: a pointer, and what follows one, is aligned on 8 bytes. The runtime's own _Static_assert say
// whether it is right. Each place changed must be there: a runtime that has moved on stops this script.
import { readFileSync, writeFileSync } from "node:fs";
import path from "node:path";
const root = process.argv[2];
const edit = (name, change) => { const file = path.join(root, name); writeFileSync(file, change(readFileSync(file, "utf8"))); };
const swap = (text, from, to) => { if (!text.includes(from)) throw new Error("wasm/runtime.mjs: not found: " + from.slice(0, 90)); return text.replace(from, () => to); };

/** Aligns, in the structure whose text starts with `head`, each pointer and each member that follows one. */
const wide = (text, head, end = "\n}") => {
  const a = text.indexOf(head);
  if (a < 0) throw new Error("wasm/runtime.mjs: no structure " + head);
  const b = text.indexOf(end, a);
  let after = false, comment = false, depth = 0;
  const lines = text.slice(a, b).split("\n").map((line, i) => {
    if (i === 0) return line;
    if (/^\s*\/\*/.test(line)) comment = true;
    if (comment) { if (line.includes("*/")) comment = false; return line; }
    if (/^\s*union \{/.test(line)) { depth++; return line; }
    if (depth > 0) { if (/^\s*\}/.test(line)) { depth--; after = true; return line; } return line.replace(/^(\s+)(const |struct |void )/, "$1_Alignas(8) $2"); }
    if (!/;/.test(line) || !line.trim()) return line;
    const pointer = /\*/.test(line) || /^\s*(FrogletMethod|FletLlvmDirect|FrogletClassDef|FrogletRecordDef|FrogletFunctionDef) \w+;/.test(line);
    const out = pointer || after ? line.replace(/^(\s+)/, "$1_Alignas(8) ") : line;
    after = pointer;
    return out;
  });
  return text.slice(0, a) + lines.join("\n") + text.slice(b);
};

/** A closure's cells: the generated code steps through them 8 bytes at a time, twice the size of a pointer here. */
const cells = (t) => t.replace(/captures\[(\w+)\]/g, "captures[($1) * 2]");

edit("Froglet/Native/froglet-rt.h", (t) => {
  // A reference fills the low half of a value's eight bytes: the high half is named, so that a value made from one has it zero.
  t = swap(t, "        uint64_t bits;\n        void *reference;\n", "        uint64_t bits;\n        struct { void *reference; uint32_t reference_high; };\n");
  for (const head of ["struct FrogletRecordDef {", "typedef struct FrogletRecordHeader {", "typedef struct FrogletList {", "struct FrogletClassDef {", "typedef struct FrogletObject {", "struct FrogletClosure {"]) t = wide(t, head);
  t = swap(t, "(size_t)capture_count * sizeof(FrogletCell *)", "(size_t)capture_count * 8u");
  return cells(t);
});
edit("Froglet/Native/froglet-rt.c", cells);
edit("Tools/FletLlvm/runtime/fletllvm-full-rt.c", (t) => {
  for (const head of ["typedef struct FletLlvmClassDesc {", "typedef struct FletLlvmMethodEntry {", "struct FletLlvmModule {"]) t = wide(t, head);
  // No signals: a program's time is bounded by whoever runs it.
  t = swap(t, "    if (seconds > 0) {\n        signal(SIGALRM, fletllvm_out_of_time);\n        alarm((unsigned)seconds);\n    }", "    (void)seconds;");
  // The folder a program starts in is not something WASI says: the page gives it in a variable of its own.
  t = swap(t, "    froglet_cli_set_args(argc, argv);\n", "    if (getenv(\"FROG_PAGE_CWD\") != NULL)\n        (void)chdir(getenv(\"FROG_PAGE_CWD\"));\n    unsetenv(\"FROG_PAGE_CWD\");\n    froglet_cli_set_args(argc, argv);\n");
  return cells(t);
});
// Starting a program is the page's work: its answer comes through two functions the module imports.
edit("Tools/FletLlvm/runtime/fletllvm-process.h", (t) => {
  t = swap(t, "#include <sys/wait.h>\n", "");
  const cut = (name, lines) => { // the body, between the name's #else and #endif
    const at = t.indexOf(name + "("), from = t.indexOf("\n#else\n", at), to = t.indexOf("\n#endif", from);
    if (at < 0 || from < 0 || to < 0) throw new Error("wasm/runtime.mjs: no body of " + name);
    t = t.slice(0, from + 7) + lines + t.slice(to);
  };
  const said = `    int argc = 0;
    char **argv = froglet_os_collect_argv(program, args, has_args, &argc, status);
    if (argv == NULL)
        return NOTHING;
    /* The words, each ended by a zero byte. */
    size_t length = 0, count = 0;
    while (argv[count] != NULL)
        length += strlen(argv[count++]) + 1;
    char *words = (char *)malloc(length + 1);
    size_t at = 0;
    for (size_t i = 0; i < count; i++) {
        memcpy(words + at, argv[i], strlen(argv[i]) + 1);
        at += strlen(argv[i]) + 1;
        free(argv[i]);
    }
    free(argv);
    fflush(stdout);
    fflush(stderr);
`;
  cut("froglet_os_process_run", said.replace("NOTHING", "0") + `    int32_t code = froglet_page_run(words, (int32_t)at);
    free(words);
    if (code < 0) {
        froglet_fail(status, "FLET3005", "Process could not be started.");
        return 0;
    }
    return code;`);
  cut("froglet_os_process_output", said.replace("NOTHING", "froglet_null()") + `    int32_t size = froglet_page_output(words, (int32_t)at);
    free(words);
    if (size < 0) {
        froglet_fail(status, "FLET3005", size == -1 ? "Process could not be started." : "Process exited with non-zero status.");
        return froglet_null();
    }
    char *text = (char *)malloc((size_t)size + 1);
    froglet_page_output_text(text);
    text[size] = '\\0';
    FrogletValue shown = froglet_text_from_utf8((const uint8_t *)text, (size_t)size, status);
    free(text);
    return shown;`);
  return swap(t, "#define FROGLET_OS_MAX_READ_BYTES", `/* Given by the page (cli/wasi.js). */
__attribute__((import_module("frog"), import_name("run"))) int32_t froglet_page_run(const char *words, int32_t length);
__attribute__((import_module("frog"), import_name("output"))) int32_t froglet_page_output(const char *words, int32_t length);
__attribute__((import_module("frog"), import_name("output_text"))) void froglet_page_output_text(char *into);

#define FROGLET_OS_MAX_READ_BYTES`);
});
console.log("the runtime is ready for wasm32-wasi");
