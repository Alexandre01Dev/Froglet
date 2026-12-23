// What the page is promised (froglet-page.js), tried in the browser. Each line: what was tried, what came back.
const { compile, run } = window.demo;
const out = [], box = document.createElement("div");
document.body.append(box);
const say = (what, got) => out.push(what.padEnd(46) + " " + (typeof got === "string" ? got : JSON.stringify(got)));
const wheel = { "main.fletx": 'include std.dom;\nimport roue.{corners}\n\nstate sides = 4;\n\nexport fun App(): Node {\n    return <svg viewBox="-60 -60 120 120">\n        <polygon points={corners(sides)}/>\n    </svg>;\n}\n', "roue.flet": demo.files()["roue.flet"] };
const corners = () => box.querySelector("polygon")?.getAttribute("points").trim().split(" ").length ?? 0;
const with_ = (from, to, file = "main.fletx") => ({ ...wheel, [file]: wheel[file].replace(from, to) });
const short = (p) => `${p.file}:${p.line}:${p.column} (${p.length}) ${p.code} ${p.message}`;
const text = (t) => ({ "main.flet": t });
const go = async (files, options) => { const a = await compile(files); if (!a.ok) return { a }; const r = run(a.module, box, options); return { a, r }; };

let { a, r } = await go(wheel);
say("the wheel", { ok: a.ok, ran: r.ok, corners: corners() });
const old = compile(with_("= 4", "= 5")), middle = compile(with_("= 4", "= 6")), last = compile(with_("= 4", "= 7"));
const three = await Promise.all([old, middle, last]);
say("three calls at once", three.map((x) => x.cancelled ? "cancelled" : x.ok ? "ok" : "problem").join(", "));
run(three[2].module, box); say("the last one is shown", { corners: corners() });

// Replaced in one step: no moment where the element is empty.
let empty = 0; const watch = new MutationObserver(() => { if (!box.querySelector("polygon")) empty++; }); watch.observe(box, { childList: true, subtree: true });
await go(with_("= 4", "= 9")); await new Promise((ok) => setTimeout(ok, 0)); watch.disconnect();
say("replaced by nine corners", { corners: corners(), emptyMoments: empty });

const timed = async (files, options) => { const c = await compile(files); if (!c.ok) return c.problems.map(short); const t = performance.now(); const x = run(c.module, box, options); return [Math.round(performance.now() - t) + " ms", x.ok, ...x.problems.map(short)]; };
say("a loop without end", await timed(with_('    var points = "";', '    var points = "";\n    while (true) { points = ""; }', "roue.flet")));
say("  the screen before it is still there", { corners: corners() });
say("  caught by nothing", await timed(text('try {\n    while (true) { }\n} catch (e: Error) {\n    print("caught")\n}\n')));
say("a function that calls itself for ever", await timed(text("fun f(n: Int): Int { return f(n + 1) + 1; }\nprint(f(0))\n")));
say("tasks that follow each other for ever", await timed(text('async fun turn(): Void {\n    while (true) { await Future.resolved(1); }\n}\nturn().detach();\nprint("started")\n'), { onProblem: (p) => say("  later", short(p)) }));
await new Promise((ok) => setTimeout(ok, 1500));
say("a failure at the start", await timed(with_("corners(sides)", "corners(sides / 0)")));
say("a failure in another file", await timed(with_("Float(i) / Float(n)", "Float(i) / Float(n - n)", "roue.flet")));
say("an error the program throws", await timed(text('fun check(n: Int) {\n    if (n > 2) { throw Error("TOO_BIG", "no more than 2") }\n}\nprint("before")\ncheck(1)\ncheck(3)\n')));

const clicks = { "main.fletx": 'include std.dom;\n\nstate count = 0;\n\nexport fun App(): Node {\n    return <button onClick={fun(e: Event) {\n        count += 1;\n        if (count == 3) { throw Error("THREE", "three is too many"); }\n        if (count == 5) { while (true) { } }\n    }}>{count}</button>;\n}\n' };
const later = []; await go(clicks, { onProblem: (p) => later.push(short(p)) });
const b = box.querySelector("button"), seen = [];
for (let i = 0; i < 7; i++) { b.click(); await new Promise((ok) => setTimeout(ok, 0)); seen.push(b.textContent); }
say("clicks", seen.join(" ")); for (const l of later) say("  problem", l);

const ticks = { "main.fletx": 'include std.dom;\n\nstate n = 0;\nsetInterval(fun() { n += 1; }, 20);\n\nexport fun App(): Node {\n    return <p>{n}</p>;\n}\n' };
const t1 = await go(ticks); const p1 = box.querySelector("p"); if (p1) { await new Promise((ok) => setTimeout(ok, 400)); const before = +p1.textContent; await go(wheel); const at = +p1.textContent; await new Promise((ok) => setTimeout(ok, 400)); say("a timer runs, then stops when replaced", { ran: before > 0, stopped: +p1.textContent === at }); } else say("a timer", t1.a.problems.map(short));
say("the page's own document is out of reach", await timed({ "main.fletx": 'include std.dom;\n\nexport fun App(): Node {\n    document.body.textContent = "gone";\n    document.title = "gone";\n    document.querySelector("#files")?.remove();\n    return <p>only here</p>;\n}\n' })); say("  title of the page", document.title); say("  the demo is still there", !!document.getElementById("files"));
box.remove();
return out.join("\n");
