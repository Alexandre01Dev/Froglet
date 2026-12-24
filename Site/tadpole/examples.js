// The programs of the page. Their code is the same in every language of the site; their `///` lines, which are the titles of
// the nodes, are in the language of the page (`say`, the words of Site/content/<language>/tadpole.fletx).
// Site/tools/tadpole-check.mjs gives each of them to frog, in every language.

/** The five programs of the stage. Each one is drawn as it runs, from its first line; a function has its own boxes, which come
 *  when one opens it. `prints` is what the program prints. */
export const examples = (say) => [
    {
        id: "choice", entry: "mood.flet", prints: ["Lily naps on a leaf"],
        files: { "mood.flet": `enum Mood { Hungry, Sleepy, Playful }

var mood = Mood.Sleepy

match (mood) {
    Mood.Hungry => {
        print("Lily catches a fly")
    }
    Mood.Sleepy => {
        print("Lily naps on a leaf")
    }
    Mood.Playful => {
        print("Lily jumps over Mint")
    }
}
` },
    },
    {
        id: "loop", entry: "cross.flet", prints: ["Hop! Leaf 1", "Hop! Leaf 2", "Hop! Leaf 3", "Lily is across the pond"],
        files: { "cross.flet": `var jumps = 0

while (jumps < 3) {
    jumps = jumps + 1
    print("Hop! Leaf", jumps)
}

print("Lily is across the pond")
` },
    },
    {
        id: "calls", entry: "lunch.flet", prints: ["Lily catches 12 flies"],
        files: { "lunch.flet": `/// ${say.fliesCaught}
fun caught(jumps: Int, luck: Int): Int {
    return jumps * luck
}

var jumps = 4
var flies = caught(jumps, 3)

print("Lily catches", flies, "flies")
` },
    },
    {
        id: "files", entry: "main.flet", prints: ["Lily lands on leaf 2"],
        files: { "main.flet": `import pond.{canReach}

var leaf = 2

if (canReach(leaf)) {
    print("Lily lands on leaf", leaf)
} else {
    print("Splash!")
}
`, "pond.flet": `/// ${say.leafReach}
export fun canReach(leaf: Int): Bool {
    return leaf <= 3
}
` },
    },
    {
        id: "mistake", entry: "dinner.flet", prints: ["Mint eats 2 flies"],
        files: { "dinner.flet": `/// ${say.feedFrog}
fun feed(frog: String, flies: Int) {
    print(frog, "eats", flies, "flies")
}

var name = "Mint"
var count = 2

feed(name, count)
` },
    },
];

/** A small project one does not know, for the map: an inn for frogs, in five files. */
export const inn = (say) => ({
    "main.flet": `import desk.{welcome, bill}
import kitchen.{supper}

/// ${say.innEvening}
fun evening(name: String, nights: Int) {
    welcome(name)
    supper(name, 3)
    bill(name, nights)
}

evening("Lily", 2)
evening("Mint", 1)
`,
    "desk.flet": `import rooms.{leafFor, price}

/// ${say.innWelcome}
export fun welcome(name: String) {
    print("Good evening,", name)
    print("Your leaf is number", leafFor(name))
}

/// ${say.innBill}
export fun bill(name: String, nights: Int) {
    print(name, "pays", price(nights), "flies")
}
`,
    "kitchen.flet": `import sky.{rains}

/// ${say.innSupper}
export fun supper(name: String, tries: Int) {
    const flies = hunt(tries)
    print(name, "eats", flies, "flies")
}

/// ${say.innHunt}
export fun hunt(tries: Int): Int {
    if (rains()) {
        return tries * 2
    }
    return tries
}
`,
    "rooms.flet": `import sky.{rains}

/// ${say.innLeaf}
export fun leafFor(name: String): Int {
    if (rains()) {
        return 7
    }
    return name.length
}

/// ${say.innPrice}
export fun price(nights: Int): Int {
    if (rains()) {
        return nights * 2
    }
    return nights * 3
}
`,
    "sky.flet": `/// ${say.innRain}
export fun rains(): Bool {
    return clouds() > 4
}

/// ${say.innClouds}
export fun clouds(): Int {
    return 6
}
`,
});

/** A line with odd spaces, where a pin changes one letter. */
export const careful = () => ({ "dive.flet": `fun dive(power: Int): Bool {
    var far   =   power * 2      // odd spaces
    return   far > 6
}

print( dive(3) )
` });

/** What an agent is asked: a program, and the lines it would write in it. */
export const proposal = () => {
    const before = `var flies = 8

print("Mint eats", flies, "flies")
`;
    return { file: "meal.flet", before, after: before.replace("var flies = 8\n", "var flies = 8\nif (flies > 5) {\n    flies = 5\n}\n") };
};
