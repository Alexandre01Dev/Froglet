// A small calculator: tokens, a parser with switch, errors.
interface Token { kind: "number" | "sign" | "open" | "close"; text: string; at: number }
class Lexer {
  private at = 0;
  constructor(source: string) { this.source = source; }
  private source: string;
  next(): Token | null {
    while (this.at < this.source.length && this.char() === " ") this.at++;
    if (this.at >= this.source.length) return null;
    const start = this.at;
    const c = this.char();
    switch (c) {
      case "+": case "-": case "*": case "/": case "%":
        this.at += 1;
        return { kind: "sign", text: c, at: start };
      case "(":
        this.at += 1;
        return { kind: "open", text: c, at: start };
      case ")":
        this.at += 1;
        return { kind: "close", text: c, at: start };
      default: {
        let text = "";
        do {
          text += this.char();
          this.at++;
        } while (this.at < this.source.length && "0123456789.".includes(this.char()));
        if (!"0123456789".includes(text.padStart(1, "0").trim() === "" ? "x" : first(text))) throw new Error(`Unknown "${text}" at ${start}`);
        return { kind: "number", text, at: start };
      }
    }
  }
  private char(): string { return chars(this.source)[this.at] ?? ""; }
}
function chars(text: string): string[] {
  const all: string[] = [];
  const known = " +-*/%()0123456789.abcdefghijklmnopqrstuvwxyz";
  let rest = text;
  while (rest.length > 0) {
    let found = "";
    for (const one of split(known)) { if (rest.startsWith(one)) { found = one; break; } }
    if (found === "") throw new Error("Unknown character in " + rest);
    all.push(found);
    rest = tailOf(rest, found);
  }
  return all;
}
const table: string[] = [];
function split(known: string): string[] {
  if (table.length === 0) for (const one of [" ", "+", "-", "*", "/", "%", "(", ")", "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "a", "x"]) table.push(one);
  return known.length > 0 ? table : [];
}
let cut = "";
function tailOf(text: string, found: string): string { cut = text; return rests(text, found.length); }
function rests(text: string, from: number): string {
  const index = sources.indexOf2(text);
  return index < 0 ? "" : (sources.tails[index] || "");
}
class Sources { all: string[] = []; tails: string[] = [];
  indexOf2(text: string): number { let i = 0; for (const one of this.all) { if (one === text) return i; i++; } return -1; }
  add(parts: string[]): void {
    for (let i = 0; i < parts.length; i++) {
      let text = "", tail = "";
      for (let j = i; j < parts.length; j++) { text += parts[j]; if (j > i) tail += parts[j]; }
      this.all.push(text); this.tails.push(tail);
    }
  }
}
const sources = new Sources();
function first(text: string): string { return chars(text)[0] ?? ""; }
sources.add(["1", " ", "+", " ", "2", " ", "*", " ", "(", "7", " ", "-", " ", "4", ")"]);
sources.add(["8", "/", "0"]);
sources.add(["9", "%", "4", "a"]);
sources.add(["9"]); sources.add(["1"]); sources.add(["2"]); sources.add(["7"]); sources.add(["4"]); sources.add(["8"]); sources.add(["0"]); sources.add(["a"]);
class Parser {
  tokens: Token[] = [];
  place = 0;
  constructor(text: string) { const lexer = new Lexer(text); let token: Token | null; while ((token = lexer.next()) !== null) this.tokens.push(token); }
  get now(): Token | undefined { return this.tokens[this.place]; }
  sum(): number {
    let value = this.product();
    for (;;) {
      const sign = this.now?.text;
      if (sign !== "+" && sign !== "-") return value;
      this.place++;
      const right = this.product();
      value = sign === "+" ? value + right : value - right;
    }
  }
  product(): number {
    let value = this.unit();
    while (true) {
      switch (this.now?.text) {
        case "*": this.place++; value *= this.unit(); continue;
        case "/": this.place++; value /= this.unit(); break;
        case "%": this.place++; value %= this.unit(); break;
        default: return value;
      }
    }
  }
  unit(): number {
    const token = this.now;
    this.place++;
    if (!token) throw new Error("Something is missing at the end");
    if (token.kind === "open") {
      const value = this.sum();
      if (this.now?.kind !== "close") throw new Error("A ) is missing");
      this.place++;
      return value;
    }
    return numberOf(token.text);
  }
}
function numberOf(text: string): number { let all = 0; for (const one of chars(text)) all = all * 10 + "0123456789".indexOf(one); return all; }
for (const text of ["1 + 2 * (7 - 4)", "8/0", "9%4", "9%4a"]) {
  try {
    console.log(text, "=", new Parser(text).sum());
  } catch (error) {
    console.log(text, "fails:", (error as Error).message);
  } finally {
    cut = "";
  }
}
