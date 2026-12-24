function risky(n: number): number {
  if (n > 2) throw new Error("too big: " + n);
  return n;
}
function safe(n: number): string {
  try {
    return "ok " + risky(n);
  } catch (e) {
    return "caught " + (e instanceof Error ? e.message : "?");
  } finally {
    console.log("finally", n);
  }
}
console.log(safe(1));
console.log(safe(3));

try { risky(9); } catch (error: any) { console.log(error.name, error.message); }
try { risky(9); } catch { console.log("no name"); }
try { console.log("only finally"); } finally { console.log("done"); }

// Out of a try by every way.
for (let i = 0; i < 5; i++) {
  try {
    if (i === 1) continue;
    if (i === 3) break;
    risky(i + 2);
    console.log("body", i);
  } catch (e: any) {
    console.log("catch", i, e.message);
    if (i === 2) continue;
  } finally {
    console.log("end", i);
  }
  console.log("after", i);
}

function again(): void {
  try {
    try { risky(5); } catch (e) { console.log("inner"); throw e; } finally { console.log("inner finally"); }
  } catch (e: any) {
    console.log("outer", e.message);
    throw new Error("another");
  }
}
try { again(); } catch (e: any) { console.log(e.message); }

const tries = [1, 5, 2].map((n) => { try { return risky(n); } catch { return -1; } });
console.log(tries.join(","));

// What JavaScript itself throws.
try { console.log("a".repeat(-1)); } catch (e: any) { console.log(e.name + ": " + e.message); }
try { const xs = [1]; xs.length = -1; } catch (e: any) { console.log(e.name + ": " + e.message); }
try { const none: number[] = []; console.log(none.reduce((a, b) => a + b)); } catch (e: any) { console.log(e.name + ": " + e.message); }

let x = 1;
try { x = 2; risky(7); x = 3; } catch { x *= 10; } finally { x += 1; }
console.log(x);
const kept = new Error("kept");
let last: Error | undefined;
try { throw kept; } catch (e: any) { last = e; }
console.log(last === undefined, last?.message);
class Loader {
  tries = 0;
  load(name: string): string {
    while (true) {
      try {
        this.tries += 1;
        if (this.tries < 3) throw new Error("not yet");
        return name + this.tries;
      } catch (e: any) {
        console.log(e.message);
      }
    }
  }
}
console.log(new Loader().load("a"));
function ends(k: number): string {
  let said = "";
  for (let i = 0; i < 3; i++) {
    try { if (i === k) continue; said += i; } finally {
      switch (i) { case 0: said += "a"; break; case 1: said += "b"; default: said += "c"; }
      for (const x of [1, 2, 3]) { if (x === 1) continue; switch (x) { case 2: if (k > 1) break; said += "!"; } if (x === 2) break; }
    }
  }
  return said;
}
console.log(ends(0), ends(1), ends(5));
