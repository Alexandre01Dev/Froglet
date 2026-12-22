// How long a reader waits: the wheel of the home page, its number changed twenty times, as someone types.
const { compile, run, charge } = window.demo;
const box = document.createElement("div"); document.body.append(box);
const files = (n) => ({ "main.fletx": `include std.dom;\nimport roue.{corners}\n\nstate sides = ${n};\n\nexport fun App(): Node {\n    return <svg viewBox="-60 -60 120 120">\n        <polygon points={corners(sides)}/>\n    </svg>;\n}`, "roue.flet": demo.files()["roue.flet"].trimEnd() });
const rounds = async (from, pause) => {
  const all = [];
  for (let i = 0; i < 20; i++) {
    const t = performance.now(), a = await compile(files(from + i)); if (!a.ok) return a.problems;
    const r = run(a.module, box); all.push(performance.now() - t);
    if (!r.ok || box.querySelector("polygon").getAttribute("points").trim().split(" ").length !== from + i) return "wrong drawing";
    if (pause) await new Promise((ok) => setTimeout(ok, pause));
  }
  const s = [...all].sort((a, b) => a - b); return { median: Math.round(s[10]), worst: Math.round(s[19]), first5: all.slice(0, 5).map(Math.round), last5: all.slice(-5).map(Math.round) };
};
const load = performance.getEntriesByType("resource").map((e) => [e.name.split("/").pop(), Math.round(e.duration)]);
return { said: document.getElementById("state").textContent, first: await rounds(5, 150), then: await rounds(30, 150), load };
