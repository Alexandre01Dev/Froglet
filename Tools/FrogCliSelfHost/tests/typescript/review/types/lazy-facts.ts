function pick(ok: boolean): number | undefined { return ok ? 1 : undefined; }
const n = pick(false);
if (n !== undefined) console.log(copy());
console.log(copy());
function copy() { return n; }
