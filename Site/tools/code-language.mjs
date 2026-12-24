// The language of a piece of code that a page only shows: <Code text={"…"}/> says its text and nothing else. The answer is the
// ending a file of that language has. The block gets its colours from it (shell/bloc.fletx), and the Markdown its fence.
//
// "sh" is what a reader types, with what is printed under it. "txt" is what is no code: a message, a table, the answer of a
// server, the files of a folder. A page draws both plain, without numbers. A language that Ribbit has no colours for (Go,
// Swift, Zig…) keeps its numbers and is plain too.

const commands = /^(frog|frogpkg|frog-docs|\$|>|dotnet|git|curl|cd|cc|clang|npm|\.\/\S+|export \w+=.*|[A-Z_]+=.*)( |$)/;

/** What the first line of Froglet looks like: a remark, a word of the language, a call, a member with its type, the end of a line of code. */
const froglet = /^(\/[/*]|[@<{]|[\w.]+(<\w+>)?\(|\w+ = |\w+: [A-Z][\w.<>?]*$|(include|import|export|extern|abstract|var|const|record|fun|native) )|[;{}]$/;

/** The first that fits says the language, so the order counts. */
const signs = [
    ["md", /^(---\n\w+: |# .+\n\n[^#\n]|```)/],
    // A remark may come before the first command.
    ["sh", (text) => commands.test(text.replace(/^(# .*\n+)+/, "").split("\n")[0])],
    // A request and its answer, two sides that talk, columns, the machine code of LLVM.
    ["txt", /^((GET|PUT|POST|DELETE) \/|HTTP\/|>> |[\w.-]+ {2,}[^ =]|define |%\w+ = )/],
    ["json", /^(\/\/.*\n)?([[{]\s*)?"[^"\n]*"\s*:|^\[\s*\{\s*"/],
    ["toml", /^\[\[?[\w.-]+\]\]?$/m],
    ["ebnf", /^\w+ *= [^]* ;($|\s)/],
    ["fgram", /^(language \w+ \{|tokens \{\n|(token|recover) \w+ |\w+ += (\w+:\w|"[^"]*" \w))/],
    ["pad", /^((project|pack) [\w.]+ \{|(dependencies|registries|upstream|features|blackbox) \{|(platforms|capability|capabilities|forbid) \w|(startup|edition|registry|sources) = ["[\d]|native \w+( \{|,)|include std$)/m],
    ["php", /^<\?php/],
    ["html", (text) => /^<(!--|\w+[\s>])/.test(text) && !/=\{|>\{/.test(text)],
    ["go", /^(package \w+$|module \S+\n\ngo )/m],
    ["zig", /@import\(|^export fn |\bb\.dependency\(/m],
    ["rs", /^(use \w+::|#!?\[\w+|(pub )?fn )/m],
    ["swift", /^(@c public func |let \w+ = try )/m],
    ["kt", /^fun main\(\) \{\n +println\(/m],
    ["nim", /^(proc|echo) /m],
    ["rb", /^puts /m],
    ["lua", /^(local \w+ = |-- |require\("\w+"\)\.)/m],
    ["ts", /^import \{.*\} from "[^]*^const \w+: /m],
    ["js", /^import \{.*\} from "|\bJSON\.parse\(process\./m],
    ["py", /^((def|class) \w+.*:$|from \w+ import |import ctypes)/m],
    ["cs", /^using static |\bpublic static class |\bConsole\.WriteLine\(/m],
    ["java", /^import (static )?[\w.]+;$|\bpublic (static|class) /m],
    ["cpp", /\bstd::|^extern "C" \{/m],
    ["c", /^(#include|typedef|static void) |^(void|int|float|double|u?int\d+_t|\w+_\w+) \**\w+( = |\()|^public float|\bsizeof\(/m],
    ["css", /^(@media|:root|[.#][\w-]+|\[data-[^\]]*\])[^;(]*\{/],
    ["moss", /^breakpoints \{/],
    ["txt", (text) => !froglet.test(text.split("\n")[0])],
];

/** The ending of a file of that language, without its dot: "flet" when nothing says that it is another. */
export function languageOf(text) {
    const code = text.trim();
    return signs.find(([, sign]) => (typeof sign === "function" ? sign(code) : sign.test(code)))?.[0] ?? "flet";
}
