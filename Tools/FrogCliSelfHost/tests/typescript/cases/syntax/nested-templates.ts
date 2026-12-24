const name = "Ada", n = 2;
console.log(`a${`b${name}`}c`, `${n}${n + 1}`, `${n > 1 ? `more ${n}` : "one"}`, `}${"{"}`, `$${n}`, `$ {n}`, `{${n}}`);
console.log(`${[1, 2].map((x) => `<${x}>`).join("")}`, ``.length, `${"}"}`);
