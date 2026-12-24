const parent: string | null = null;
console.log(parent);
function pick(ok: boolean): number | null {
  return ok ? 1 : null;
}
console.log(pick(false));
console.log(`got ${pick(false)}`);
