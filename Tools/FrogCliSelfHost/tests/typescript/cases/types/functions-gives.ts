interface Hit { at: number; }
class A { kind = "a"; }
class B extends A { kind = "b"; }
class C extends A { kind = "c"; }
function find(all: number[], wanted: number) { for (const one of all) if (one === wanted) return { at: one }; }
function pick(n: number) { if (n === 0) return new B(); if (n === 1) return new C(); return new A(); }
function level(n: number) { return n > 5 ? "high" : "low"; }
const choose = (n: number) => { if (n > 0) return n; };
function fail(message: string): never { throw new Error(message); }
function must(hit: Hit | undefined): Hit { if (hit === undefined) fail("no hit"); return hit; }
function count(n: number) { if (n > 0) { console.log(n); count(n - 1); } }
function size(all?: number[]) { return (all ?? []).length + (all?.length ?? 100); }
console.log(must(find([1, 2], 2)).at, find([1], 5) === undefined, pick(0).kind + pick(1).kind + pick(2).kind);
const now: "high" | "low" = level(6);
console.log(now, choose(3) ?? 9, choose(-1) ?? 0, size(), size([1]));
count(2);
const it = find([7], 7) ?? fail("none");
console.log(it.at);
