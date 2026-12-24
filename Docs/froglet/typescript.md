# TypeScript files in a Froglet program

Put a `.ts` file beside a program, say `using interop.typescript;` ([why](interop.md#saying-which-language)), and import from it. Froglet's own
compiler turns it into machine code with the rest: no Node, no Bun, no engine in the program, nothing to install and no `node_modules`.

```typescript
// cart.ts
/** A line of a cart. */
export interface Line { name: string; price: number; quantity: number; gift?: boolean }

/** What a cart costs: a gift costs nothing. */
export function total(lines: Line[]): number {
  return lines.filter((line) => !line.gift).reduce((sum, line) => sum + line.price * line.quantity, 0);
}
```

```froglet
using interop.typescript;

import cart.{Line, total}

print(total([Line("tea", 4.5, 2.0), Line("cup", 7.25, 1.0)]));   // 16.25
```

`frog run app.ts` runs a program that is all in TypeScript, and `import { step } from "./physics.flet"` in a `.ts` file takes a function of a Froglet one.
The whole example is in [Examples/Interop/typescript](../../Examples/Interop/typescript).

## What each thing becomes

| TypeScript | Froglet |
|---|---|
| `number`, `string`, `boolean` | `Float`, `String`, `Bool` |
| `T[]` | `List<T>` |
| `x?: T`, `T \| undefined` | `T?`, left out of a constructor |
| an interface, an object type | a class whose constructor takes its fields, those that may be left out last |
| a class | a class; a getter is a method: `counter.total()` |
| a function type, an arrow function | a function type, a closure |
| `export default` | a name, `default`: `import tools.{default};`, or `tools.default(…)` after `include tools as tools;` |
| `export const VERSION = "1.2"` | a constant. A value made when the program starts is not offered: export a function that gives it |

What a program prints is what Node prints: `1/3` has the same digits, `1e21` too, and `lines[9]` is `undefined`.
A file runs once, in JavaScript's order, however many import it.

## Which file a module is

- `import date_utils.{pad};` finds `date-utils.ts`: a `-` in a file's name is written `_` in Froglet.
- A `.flet` file wins over the `.ts` of the same name. Between `tools.ts` and `tools.h`, the language that the program announces wins; when it announces both,
  say which at the end of the line: `import tools.{other} using interop.typescript;`.
- A `.ts` imports a `.ts`, a `.json` and a `.flet`, by a path or by the `paths` of `tsconfig.json`. That file is looked for up to the project's folder, no further.
- A `.flet` and a `.ts` cannot wait for each other. When `app.ts` imports `geometry.flet`, which imports `tools.ts`, `app.ts` cannot import `tools.ts` too:
  give `geometry.flet` what it needs as a parameter.
- In a package, a `.ts` reads the files of its package only.
- A library for other languages (`frog build --lib`) is built from a `.flet`, which imports the `.ts` and exports what it offers.

## What is not compiled yet

Froglet compiles TypeScript whose types say what each value is. It refuses the rest where it is written, in the `.ts` file, and says what to write:

```text
error FLET1362: This may be undefined: test it first, or write lines[0].next?.price.
  --> cart.ts:5:10
```

- **Types**: a value of two types (`string | number`), type parameters (`<T>`), `any` and `unknown`, tuples, dictionaries, patterns (`const { name } = line`).
- **Statements**: generators, `async`, labels; only an `Error` is thrown.
- **Library**: `console.log`, `Math`, and the methods of numbers, texts and arrays that the messages name.
- **Texts**: half of a character, `"\uD83D"`: write both halves together, or `"\u{1F600}"`.
- **Packages of npm**: their code is JavaScript, which has no types to compile from. `node:` modules are Node's own: Froglet's library has files, processes and the web.

Froglet does not replace `tsc`: it finds the types it needs, and your editor goes on judging the rest. [Docs/design/typescript.md](../design/typescript.md) says in what order
the rest comes.
