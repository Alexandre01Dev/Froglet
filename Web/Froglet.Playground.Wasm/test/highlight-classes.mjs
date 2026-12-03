// Reads a JSON array of Froglet sources on stdin and prints, for each, one letter per UTF-16 unit: the class
// froglet-code.js's lexer gives it (k keyword, s string, n number, c comment, t type, f function, p punctuation,
// . none). RunnableTests compares it with the server's FrogletHighlighter on the same sources: a block must not
// change colour when it becomes its own editor.
import { lex } from "../wwwroot/froglet-code.js";

const CODES = { "tok-kw": "k", "tok-str": "s", "tok-num": "n", "tok-com": "c", "tok-type": "t", "tok-fn": "f", "tok-punct": "p" };

let input = "";
for await (const chunk of process.stdin) input += chunk;
const sources = JSON.parse(input);
const out = sources.map(source => {
    const codes = new Array(source.length).fill(".");
    let covered = 0;
    for (const piece of lex(source)) {
        if (piece.start !== covered) throw new Error(`a gap before ${piece.start}`);
        covered = piece.end;
        codes.fill(CODES[piece.cls] ?? ".", piece.start, piece.end);
    }
    if (covered !== source.length) throw new Error(`the pieces stop at ${covered} of ${source.length}`);
    return codes.join("");
});
process.stdout.write(JSON.stringify(out));
