// Les commandes et leurs resultats, tels que frog les a donnes sur ce Mac le 23 decembre 2026 : .work/accueil5/sorties/captures
export const SORTIES = {
  wheel: `import std.math.{PI}

/// How far a wheel rolls in one turn.
export fun turn(radius: Float): Float {
    return 2.0 * PI * radius;
}`,
  usages: [
    { cle: 'program', nom: 'Un programme', fichier: 'main.flet', langue: 'froglet', mot: 'turn', code: `import wheel.{turn}

print("One turn: \${turn(0.3).toFixed(2)} m");`, sortie: '$ frog build --native main.flet\nBuilt native executable: build/main\n$ ./build/main\nOne turn: 1.88 m' },
    { cle: 'page', nom: 'Une page web', fichier: 'main.fletx', langue: 'froglet', mot: 'turn', code: `include std.dom;
import wheel.{turn}

state rolled = 0.0;

fun roll(e: Event) { rolled += turn(0.3); }

export fun App(): Node {
    return <button onClick={roll}>
        Rolled {rolled.toFixed(2)} m
    </button>;
}`, sortie: '$ frog build --target web main.fletx\nBuilt the screens for the web: build/web' },
    { cle: 'c', nom: 'Une bibliothèque C', fichier: 'main.c', langue: 'c', mot: 'wheel_turn', code: `#include <stdio.h>
#include "wheel.h"

int main(void) {
    wheel_runtime *froglet;
    double meters;
    wheel_runtime_create(&froglet);
    wheel_turn(froglet, 0.3, &meters);
    printf("One turn: %.2f m\\n", meters);
}`, sortie: '$ frog build --lib wheel.flet\nBuilt C library in build\n$ clang main.c -Ibuild build/libwheel.a -o main\n$ ./main\nOne turn: 1.88 m' },
    { cle: 'python', nom: 'Un paquet Python', fichier: 'main.py', langue: 'python', mot: 'turn', code: `from wheel import turn

print(f"One turn: {turn(0.3):.2f} m")`, sortie: '$ frog build --lib --for python wheel.flet\nBuilt C library in build\n$ PYTHONPATH=build/python python3 main.py\nOne turn: 1.88 m' },
  ],
}
// Chaque exemple tourne dans la page : le compilateur pour les uns, le vrai frog (`frog`) pour ceux qui veulent un disque, un terminal ou la carte graphique
export const LIVRES = [
 {
  "nom": "json",
  "dit": "Lire et écrire du JSON, avec vos propres types.",
  "code": "include std.json as json;\n\nrecord Frog { name: String, jumps: Int }\n\nconst kero = json.decode<Frog>(\"{\\\"name\\\": \\\"Kero\\\", \\\"jumps\\\": 3}\");\nprint(\"${kero.name} jumps ${kero.jumps} times\");\nprint(json.encode<Frog>(Frog(name: \"Lily\", jumps: 5)));",
  "sortie": "Kero jumps 3 times\n{\"name\":\"Lily\",\"jumps\":5}"
 },
 {
  "nom": "list",
  "dit": "Trier, filtrer, transformer.",
  "code": "var jumps = [3, 1, 4, 1, 5];\n\nprint(jumps.map(n -> n * 10));\nprint(jumps.filter(n -> n > 2));\njumps.sort();\nprint(jumps, \"best:\", jumps.last);",
  "sortie": "[30, 10, 40, 10, 50]\n[3, 4, 5]\n[1, 1, 3, 4, 5] best: 5"
 },
 {
  "nom": "text",
  "dit": "Couper et chercher dans un texte, accents compris.",
  "code": "const song = \"Coâ coâ, dit Kero\";\n\nprint(song.replace(\"coâ\", \"crac\"));\nprint(song.length, \"characters,\", song.utf8Length, \"bytes\");\nprint(song.substring(0, 3), song.indexOf(\"Kero\"), song.contains(\"dit\"));",
  "sortie": ""
 },
 {
  "nom": "Set",
  "dit": "Jamais deux fois le même.",
  "code": "var seen = Set<String>();\nfor (name in [\"Kero\", \"Lily\", \"Kero\", \"Moss\", \"Lily\"]) {\n    if (!seen.add(name)) { print(\"${name} again!\"); }\n}\nprint(seen.length, \"different frogs\");",
  "sortie": "Kero again!\nLily again!\n3 different frogs"
 },
 {
  "nom": "SortedMap",
  "dit": "Une journée toujours dans l’ordre.",
  "code": "var day = SortedMap();\nday.set(12, \"lunch\");\nday.set(9, \"wake up\");\nday.set(18, \"croak\");\n\nprint(day);\nprint(\"After 13:00:\", day.get(day.ceiling(13)));",
  "sortie": "SortedMap{9: wake up, 12: lunch, 18: croak}\nAfter 13:00: croak"
 },
 {
  "nom": "PriorityQueue",
  "dit": "Le plus urgent d’abord.",
  "code": "var tasks = PriorityQueue();\ntasks.push(\"water the lilies\", 5);\ntasks.push(\"feed the frogs\", 1);\ntasks.push(\"fix the pump\", 2);\n\nwhile (tasks.length > 0) { print(tasks.pop()); }",
  "sortie": "feed the frogs\nfix the pump\nwater the lilies"
 },
 {
  "nom": "enum",
  "dit": "Tous les cas, et aucun d’oublié.",
  "code": "enum Weather { Sun, Rain(Int), Storm }\n\nfun plan(w: Weather): String {\n    return match (w) {\n        Weather.Sun => \"a nap on a lily pad\",\n        Weather.Rain(mm) => \"${mm} mm, a good bath\",\n        Weather.Storm => \"under a leaf\",\n    };\n}\n\nprint(plan(Weather.Rain(12)));",
  "sortie": "12 mm, a good bath"
 },
 {
  "nom": "math",
  "dit": "Des nombres et des formules.",
  "code": "import std.math.{PI, sqrt}\n\nconst area = 2.0;\nconst radius = sqrt(area / PI);\nprint(\"A round pond of ${area} m² is ${(radius * 2.0).toFixed(2)} m wide\");",
  "sortie": "A round pond of 2 m² is 1.60 m wide"
 },
 {
  "nom": "time",
  "dit": "Des durées qui s’écrivent comme on les dit.",
  "code": "const nap = 20min;\n\nprint(\"Half a nap:\", nap / 2, \"seconds\");\nprint(\"Nap and lunch:\", nap + 45min, \"seconds\");",
  "sortie": ""
 },
 {
  "nom": "sleep",
  "dit": "Attendre sans rien bloquer.",
  "code": "fun blink() {\n    for (i in 1..4) {\n        print(\"blink ${i}\");\n        await sleep(400ms);\n    }\n    print(\"awake\");\n}\n\nblink().detach();",
  "sortie": "blink 1\nblink 2\nblink 3\nawake"
 },
 {
  "nom": "streams",
  "dit": "Des données qui arrivent au fil de l’eau.",
  "code": "import std.streams.{streamOf, filter, take, collect}\n\nfun main() {\n    const even = filter(streamOf([1, 2, 3, 4, 5, 6, 7, 8]), n -> n % 2 == 0);\n    print(await collect(take(even, 3)));\n}\n\nmain().detach();",
  "sortie": "[2, 4, 6]"
 },
 {
  "nom": "sync",
  "dit": "Deux tâches qui se passent des mouches.",
  "code": "import std.sync.{Channel}\n\nconst flies = Channel(capacity: 2);\n\nfun hunt() {\n    for (i in 1..4) { await flies.send(\"fly ${i}\"); }\n    flies.close();\n}\n\nfun eat() {\n    for await (fly in flies) { print(\"Yum, ${fly}\"); }\n}\n\nhunt().detach();\neat().detach();",
  "sortie": "Yum, fly 1\nYum, fly 2\nYum, fly 3"
 },
 {
  "nom": "actors",
  "dit": "Un gardien qui compte les arrivées.",
  "code": "import std.actors.{spawn, send, stop}\n\nasync fun pond(frogs: Int, arrivals: Int): Int {\n    print(\"${frogs + arrivals} frogs in the pond\");\n    return frogs + arrivals;\n}\n\nfun main() {\n    const keeper = spawn(name: \"keeper\", initial: 0, handle: pond, capacity: 4);\n    await send(keeper, 2);\n    await send(keeper, 3);\n    await stop(keeper);\n}\n\nmain().detach();",
  "sortie": "2 frogs in the pond\n5 frogs in the pond"
 },
 {
  "nom": "dom",
  "dit": "Une page qui réagit : cliquez.",
  "code": "include std.dom;\n\nstate flies = 0;\n\nexport fun App(): Node {\n    return <button onClick={fun(e: Event) { flies += 1; }}>\n        {flies} flies\n    </button>;\n}",
  "sortie": "0 flies",
  "fichier": "main.fletx"
 },
 {
  "nom": "fs",
  "dit": "Des dossiers et des fichiers.",
  "frog": [
   "run",
   "main.flet"
  ],
  "code": "include std.fs as fs;\n\nfs.createFolder(\"saves\");\nfs.writeText(\"saves/slot1.txt\", \"level 3\");\nprint(fs.list(\"saves\"));\nprint(fs.readText(\"saves/slot1.txt\"));\nprint(fs.exists(\"saves/slot2.txt\"));",
  "sortie": "$ frog run main.flet\n[slot1.txt]\nlevel 3\nfalse"
 },
 {
  "nom": "cli",
  "dit": "Un programme à qui l’on parle depuis le terminal.",
  "frog": [
   "run",
   "main.flet",
   "--",
   "Kero",
   "Lily"
  ],
  "code": "include std.cli as cli;\n\nfor (name in cli.args()) {\n    print(\"Hello, ${name}!\");\n}",
  "sortie": "$ frog run main.flet -- Kero Lily\nHello, Kero!\nHello, Lily!"
 },
 {
  "nom": "test",
  "dit": "Vos essais rangés à côté du code, lancés par frog.",
  "frog": [
   "test"
  ],
  "fichier": "wheel_test.flet",
  "fichiers": {
   "wheel.flet": "import std.math.{PI}\n\n/// How far a wheel rolls in one turn.\nexport fun turn(radius: Float): Float {\n    return 2.0 * PI * radius;\n}\n"
  },
  "code": "import wheel.{turn}\n\nfun testBiggerWheelsGoFurther() {\n    assert(turn(0.5) > turn(0.3));\n}",
  "sortie": "$ frog test\nok    wheel_test.flet › testBiggerWheelsGoFurther\n1 test passed"
 },
 {
  "nom": "contracts",
  "dit": "Une règle écrite avec la fonction, et vérifiée à chaque appel.",
  "frog": [
   "run",
   "main.flet"
  ],
  "code": "import std.contracts.* with syntax;\n\nfun share(flies: Int, frogs: Int): Int\n    requires frogs > 0\n{\n    return flies / frogs;\n}\n\nprint(share(flies: 6, frogs: 2));\nprint(share(flies: 6, frogs: 0));",
  "sortie": "$ frog run main.flet\n3\nFLET2016: share(flies = 6, frogs = 0) breaks its requires: frogs > 0"
 },
 {
  "nom": "dew",
  "dit": "Dessiner avec la carte graphique. Changez un nombre, l’eau suit.",
  "frog": [
   "dew",
   "pond.dew",
   "Pond"
  ],
  "fichier": "pond.dew",
  "dessin": true,
  "code": "/// Two drops fall in the pond, and their rings meet.\nexport shader Pond(time: Float) {\n    pixel {\n        const left = sin(distance(uv, vec2(0.3, 0.6)) * 60.0 - time * 4.0)\n        const right = sin(distance(uv, vec2(0.7, 0.4)) * 60.0 - time * 4.0)\n        color = mix(#0f7669, #8fd8c8, 0.5 + 0.25 * (left + right))\n    }\n}",
  "sortie": ""
 }
]
