function fail(why: string): never { throw new Error(why); }
function half(x: number | undefined): number {
  if (x === undefined) fail("nothing");
  return x / 2;
}
console.log(half(8));
