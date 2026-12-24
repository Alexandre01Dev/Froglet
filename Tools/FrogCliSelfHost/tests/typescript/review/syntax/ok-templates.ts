const xs = [1, 2, 3];
const name = "a`b";
console.log(`<${xs.map((x) => `[${x > 1 ? `${x}!` : "one"}]`).join("")}>`);
console.log(`it's ${"}"} and ${`{${name}}`} costs \${5} $5 $ {6} $`);
console.log(`a${1}${2}b\
c`, `${xs.map((x) => { return x * 2; }).join("/")}'s`, `${{ v: 7 }.v}"`);
console.log(`two
lines`);
