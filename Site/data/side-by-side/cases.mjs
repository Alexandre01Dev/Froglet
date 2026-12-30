// What the home page puts side by side: one good idea of a language, in that language and in Froglet, and a program that grows. This
// file is the only place that says which programs. check.mjs runs all of them and writes recorded.json, and tools/side-by-side.mjs
// puts both in shell/pairs.flet. The sentences are in the pages, in their language.
//
//   file     the program, in programs/. A C# one ends in .txt, for this repository holds no C# source of its own.
//   marks    the words that answer each other, a list for each side. ours are those of the Froglet program.
//   turns    a program that has several states: each one is a file of its own, and test: true runs `frog test` on it.
//   also     programs that no box shows whole: they hold the small lines of the page, so that those are checked too.
const kept = (language, extension, marks, ours) => ({ id: language, froglet: { file: `keep/${language}.flet`, turns: { all: {} } }, beside: [{ language, file: `keep/${language}.${extension}`, marks, ours, turns: { all: {} } }] });

export const cases = [
    kept("javascript", "mjs", ["n => n > 5", "n => `${n} m`"], ["n -> n > 5", "n -> \"${n} m\""]),
    kept("python", "py", ["for frog in", "{frog} jumps"], ["for (frog in", "${frog} jumps"]),
    kept("typescript", "ts", ["score: number, points = 3", "const total"], ["score: Int, points = 3", "const total"]),
    kept("java", "java", ["interface Jumper", "implements Jumper"], ["interface Jumper", ": Jumper"]),
    kept("kotlin", "kt", ["String?", "name?.length ?: 0"], ["String?", "name?.length ?? 0"]),
    kept("csharp", "cs.txt", ["lily with { Score = 10 }"], ["lily with { score: 10 }"]),
    kept("rust", "rs", ["Landed(i32)", "Jump::Landed(m)"], ["Landed(Int)", ".Landed(m)"]),
    kept("swift", "swift", ["defer { print(\"close the gate\") }"], ["defer print(\"close the gate\")"]),
    { id: "also", beside: [], froglet: { file: "keep/also.flet", turns: { all: {} } } },
    { id: "grow", beside: [], froglet: { file: "grow/1-line.flet", turns: {
        line: {}, function: { file: "grow/2-function.flet" }, types: { file: "grow/3-types.flet" }, test: { file: "grow/4-test.flet", test: true }, object: { file: "grow/5-object.flet" } } } },
];

export const NAMES = { javascript: "JavaScript", python: "Python", typescript: "TypeScript", java: "Java", kotlin: "Kotlin", csharp: "C#", rust: "Rust", swift: "Swift", froglet: "Froglet" };
