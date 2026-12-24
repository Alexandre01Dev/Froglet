// What a reader may do to the wheel of the home page, and what comes back: the messages, word for word.
const { compile, run } = window.demo;
const box = document.createElement("div"); document.body.append(box);
const main = `include std.dom;
import roue.{corners}

state sides = 4;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120">
        <polygon points={corners(sides)}/>
    </svg>;
}
`, roue = demo.files()["roue.flet"];
const edits = [
  ["the number: 30", main.replace("= 4", "= 30"), roue],
  ["the number taken away", main.replace("= 4", "= "), roue],
  ["the number: 4.5", main.replace("= 4", "= 4.5"), roue],
  ["the number: -3", main.replace("= 4", "= -3"), roue],
  ["the number: 0", main.replace("= 4", "= 0"), roue],
  ["the number: a word", main.replace("= 4", "= four"), roue],
  ["the function renamed in roue.flet only", main, roue.replace("fun corners", "fun coins")],
  ["the function renamed in both files", main.replaceAll("corners", "coins"), roue.replace("fun corners", "fun coins")],
  ["a letter missing: conrers(sides)", main.replace("{corners(", "{conrers("), roue],
  ["the state renamed: state cotes", main.replace("state sides", "state cotes"), roue],
  ["a parenthesis missing", main.replace("corners(sides)", "corners(sides"), roue],
  ["a brace missing at the end", main.replace(/\}\n$/, ""), roue],
  ["the tag not closed", main.replace("/>", ">"), roue],
  ["polygon misspelt", main.replace("polygon", "polygone"), roue],
  ["a second polygon, half as many corners", main.replace("/>\n", `/>\n        <polygon points={corners(sides / 2)} fill="white"/>\n`), roue],
  ["two roots", main.replace("</svg>;", "</svg><p>x</p>;"), roue],
  ["a circle and a colour", main.replace("/>\n", `/>\n        <circle r="8" fill="orange"/>\n`), roue],
  ["export taken away", main, roue.replace("export fun", "fun")],
  ["a semicolon taken away", main, roue.replace('var points = "";', 'var points = ""')],
  ["let instead of var", main, roue.replace("var points", "let points")],
  ["the loop as in JavaScript", main, roue.replace("for (i in 0..n)", "for (let i = 0; i < n; i++)")],
  ["Int divided by Int: i / n", main, roue.replace("Float(i) / Float(n)", "i / n")],
  ["a text for a number: corners(\"4\")", main.replace("corners(sides)", 'corners("4")'), roue],
  ["the import taken away", main.replace("import roue.{corners}\n", ""), roue],
  ["a million sides", main.replace("= 4", "= 1000000"), roue],
];
const rows = [];
for (const [what, m, r] of edits) {
  const a = await compile({ "main.fletx": m, "roue.flet": r });
  let problems = a.problems, got = "refused";
  if (a.ok) { const x = run(a.module, box); problems = [...problems, ...x.problems]; got = x.ok ? "drawn: " + [...box.querySelectorAll("polygon,circle")].map((e) => e.tagName + (e.hasAttribute("points") ? " " + (e.getAttribute("points").trim() ? e.getAttribute("points").trim().split(" ").length : 0) : "")).join(", ") : "stopped"; }
  rows.push(`${what}  [${Math.round(a.ms)} ms]  ${got}` + problems.map((p) => `\n    ${p.severity} ${p.file}:${p.line}:${p.column} (${p.length}) ${p.code}: ${p.message}${p.help ? "\n      help: " + p.help : ""}${p.write !== undefined ? `\n      write${p.certain ? " (certain)" : ""}: ${p.write}` : ""}`).join(""));
}
box.remove();
return rows.join("\n");
