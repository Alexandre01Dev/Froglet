// The playground's example programs. Titles are UI strings (French); every program is checked
// by test/smoke.mjs, which runs them all and compares the exit code announced here.

export const examples = [
    {
        id: "bonjour",
        title: "Bonjour",
        exitCode: 0,
        source: `var nom = "Froglet";
var version = 1;
print("Bonjour depuis \${nom} \${version} !");
print("2 + 3 =", 2 + 3);
`,
    },
    {
        id: "fonctions",
        title: "Fonctions et récursion",
        exitCode: 0,
        source: `fun factorielle(n: Int): Int {
    if (n <= 1) {
        return 1;
    }
    return n * factorielle(n - 1);
}

fun fibonacci(n: Int): Int {
    if (n < 2) {
        return n;
    }
    return fibonacci(n - 1) + fibonacci(n - 2);
}

for (n in 1..8) {
    print("\${n}! =", factorielle(n), " fib =", fibonacci(n));
}
`,
    },
    {
        id: "collections",
        title: "Listes et dictionnaires",
        exitCode: 0,
        source: `List<String> courses = ["pain", "lait"];
courses.add("œufs");
print("courses :", courses.length, "articles");

for (article in courses) {
    print("-", article);
}

List nombres = [5, 3, 8, 1, 9, 2];
print("dernier :", nombres[-1]);
print("trois premiers :", nombres[:3]);
print("à l'envers :", nombres[::-1]);

Map stock = { pommes: 4, poires: 2 };
stock["kiwis"] = 7;
for (fruit in stock) {
    print(fruit, "→", stock[fruit]);
}
`,
    },
    {
        id: "pile",
        title: "Une pile (structure de données)",
        exitCode: 0,
        source: `class Pile {
    var elements: List = [];

    fun empiler(valeur: Int): Void {
        this.elements.add(valeur);
    }

    fun depiler(): Int {
        var sommet = this.elements[-1];
        this.elements.removeAt(this.elements.length - 1);
        return sommet;
    }

    fun estVide(): Bool {
        return this.elements.length == 0;
    }
}

Pile pile = Pile();
for (i in 1..5) {
    pile.empiler(i * 10);
}

while (!pile.estVide()) {
    print("dépile", pile.depiler());
}
`,
    },
    {
        id: "entree",
        title: "Lire l'entrée standard",
        exitCode: 0,
        stdin: "3\n12\n7\n30\n",
        source: `// readLine() lit une ligne de l'entrée standard (null à la fin).
var total = 0;
var compte = 0;
var ligne = readLine();
while (ligne != null) {
    total = total + ligne.length;
    compte = compte + 1;
    print("ligne", compte, ":", ligne);
    ligne = readLine();
}
print(compte, "lignes lues,", total, "caractères");
`,
    },
    {
        id: "erreur-compilation",
        title: "Erreur de compilation",
        exitCode: 1,
        source: `fun double(n: Int): Int {
    return n * 2;
}

var resultat = double("deux");
print(resultat);

Int total = "dix";
`,
    },
    {
        id: "erreur-execution",
        title: "Erreur à l'exécution",
        exitCode: 2,
        source: `List notes = [12, 15, 9];
print("première note :", notes[0]);
print("quatrième note :", notes[3]);
`,
    },
    {
        id: "boucle-infinie",
        title: "Boucle infinie",
        exitCode: 124,
        source: `// Cette boucle ne s'arrête jamais : le playground l'interrompt
// (limite de temps, ou budget d'instructions de la VM).
var tours = 0;
while (true) {
    tours = tours + 1;
}
`,
    },
];
