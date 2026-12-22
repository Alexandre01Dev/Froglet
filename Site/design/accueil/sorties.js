// Provisoire : remplace par les textes de .work/accueil5/sorties des que l'agent a tout rejoue
export const SORTIES = {
  wheel: `import std.math.{PI}

/// How far a wheel rolls in one turn.
export fun turn(radius: Float): Float {
    return 2.0 * PI * radius;
}`,
  usages: [
    { cle: 'program', nom: 'Un programme', fichier: 'main.flet', langue: 'froglet', mot: 'turn', code: `import wheel.{turn}

print("One turn: \${turn(0.35).toFixed(2)} m");`, sortie: '$ frog build --native main.flet\n$ ./main\nOne turn: 2.20 m' },
    { cle: 'page', nom: 'Une page web', fichier: 'main.fletx', langue: 'froglet', mot: 'turn', code: `include std.dom;
import wheel.{turn}

state rolled = 0.0;

export fun App(): Node {
    return <button onClick={fun(e: Event) { rolled += turn(0.35); }}>
        Rolled {rolled.toFixed(2)} m
    </button>;
}`, sortie: '$ frog build --target web' },
    { cle: 'c', nom: 'Une bibliothèque C', fichier: 'main.c', langue: 'c', mot: 'wheel_turn', code: `#include <stdio.h>
#include "wheel.h"

int main(void) {
    wheel_runtime *froglet;
    double meters;
    wheel_runtime_create(&froglet);
    wheel_turn(froglet, 0.35, &meters);
    printf("One turn: %.2f m\\n", meters);
}`, sortie: '$ frog build --lib wheel.flet\nOne turn: 2.20 m' },
    { cle: 'python', nom: 'Un paquet Python', fichier: 'main.py', langue: 'python', mot: 'turn', code: `from wheel import turn

print(f"One turn: {turn(0.35):.2f} m")`, sortie: 'One turn: 2.20 m' },
  ],
}
export const LIVRES = [
  { nom: 'math', dit: 'Des nombres justes.', code: 'import std.math.{PI, sqrt}\n\nprint(sqrt(2.0));', sortie: '1.4142135623730951' }, ...['http', 'json', 'dom', 'db', 'fs', 'csv', 'toml', 'yaml', 'xml', 'image', 'crypto', 'regex', 'compress', 'webgl', 'actors', 'parallel', 'streams', 'i18n', 'log', 'process', 'path', 'net', 'contracts', 'cli'].map(nom => ({ nom })),
]
