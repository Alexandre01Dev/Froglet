// The examples of try.html: small folders of files, one for each kind of code that the kit knows.
export const examples = [
  { id: "wheel", title: { fr: "Une roue, en Froglet", en: "A wheel, in Froglet" }, says: { fr: "Changez le nombre de côtés, ligne 4.", en: "Change the number of sides, line 4." }, files: {
    "main.fletx": `include std.dom;
import wheel.{corners}

state sides = 6;

export fun App(): Node {
    return <svg viewBox="-60 -60 120 120" height="230" fill="#2f8f4e">
        <polygon points={corners(sides)}/>
    </svg>;
}
`,
    "wheel.flet": `import std.math.{PI, cos, sin}

/// The corners of a wheel that has n sides.
export fun corners(n: Int): String {
    var points = "";
    for (i in 0..n) {
        const a = 2.0 * PI * Float(i) / Float(n);
        points += "\${50.0 * cos(a)},\${50.0 * sin(a)} ";
    }
    return points;
}
`,
  } },
  { id: "tasks", title: { fr: "Un compteur, avec Moss", en: "A counter, with Moss" }, says: { fr: "Une couleur changée dans tasks.moss n’arrête pas la page : le compteur garde son compte.", en: "A colour changed in tasks.moss does not stop the page: the counter keeps its count." }, files: {
    "main.fletx": `include std.dom;
include "tasks.moss" as s;

state done = 0;

export fun App(): Node {
    return <main class={s.page}>
        <h1>Tasks</h1>
        <p>{done} done</p>
        <button class={s.go} onClick={fun(e: Event) { done += 1; }}>One more</button>
    </main>;
}
`,
    "tasks.moss": `tokens {
    ink: #1b2130
    leaf: #2f8f4e
}

style page {
    padding: 24px
    color: ink
    font-family: system-ui
}

style go {
    padding: 10px 16px
    border: 0
    radius: 8px
    background: leaf
    color: #ffffff
    :hover { background: #257a41 }
}
`,
  } },
  { id: "page", title: { fr: "HTML, CSS et JavaScript", en: "HTML, CSS and JavaScript" }, says: { fr: "Écrivez un nom dans la page, puis changez la feuille de style.", en: "Write a name in the page, then change the style sheet." }, files: {
    "index.html": `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <title>Hello</title>
  <link rel="stylesheet" href="style.css">
</head>
<body>
  <h1 id="hello">Hello</h1>
  <input id="name" aria-label="Your name" placeholder="Your name">
  <script type="module" src="main.js"></script>
</body>
</html>
`,
    "style.css": `body {
  margin: 24px;
  background: #eef6f0;
  color: #1b2130;
  font: 18px/1.5 system-ui, sans-serif;
}
input {
  padding: 8px 12px;
  border: 1px solid #b9c6c0;
  border-radius: 7px;
  font: inherit;
}
`,
    "main.js": `import { greet } from './greet.js';

const title = document.getElementById('hello');
document.getElementById('name').addEventListener('input', (event) => {
  title.textContent = greet(event.target.value);
});
`,
    "greet.js": `export const greet = (name) => (name ? \`Hello \${name}\` : 'Hello');
`,
  } },
  { id: "print", title: { fr: "Un programme qui écrit", en: "A program that prints" }, says: { fr: "Sans écran, la vue montre ce que le programme écrit.", en: "Without a screen, the view shows what the program prints." }, files: {
    "main.flet": `for (name in ["Lily", "Mint"]) {
    print("Hello \${name}");
}
`,
  } },
];
