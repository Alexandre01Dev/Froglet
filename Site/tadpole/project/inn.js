// The project of the section: an inn for frogs, in eighteen files. Its code is the same in every language of the site; the
// `///` lines, which say what a function does, are in the language of the page (`title`, by the name of the function).
// .work/pond/check.mjs gives these texts to frog: it runs them, it runs their tests, and it compares facts.js with what the
// compiler says of them.
export const inn = (title) => ({
    "main.flet": `import front.desk.{welcome, bill}
import kitchen.supper.{serve}
import outside.lanterns.{lightUp}

/// ${title.evening}
fun evening(name: String, nights: Int) {
    welcome(name)
    serve(name, 3)
    bill(name, nights)
}

lightUp()
evening("Lily", 2)
evening("Mint", 1)
`,
    "hunt_test.flet": `import kitchen.hunt.{hunt}

fun testRain() {
    assert(hunt(3) == 6)
}
`,
    "prices_test.flet": `import rooms.prices.{price}

fun testNights() {
    assert(price(2) < 6)
}
`,
    "front/bell.flet": `/// ${title.ring}
export fun ring(times: Int) {
    for (i in 0..times) {
        print("Ding!")
    }
}
`,
    "front/desk.flet": `import front.bell.{ring}
import front.keys.{giveKey}
import front.ledger.{keep}
import front.words.{greeting, thanks}
import rooms.bath.{warmth}
import rooms.leaves.{leafFor}
import rooms.prices.{price}

/// ${title.welcome}
export fun welcome(name: String) {
    ring(1)
    print(greeting(name))
    giveKey(name, leafFor(name))
    print("The bath is at", warmth(), "degrees")
}

/// ${title.bill}
export fun bill(name: String, nights: Int) {
    const flies = price(nights)
    print(name, "pays", flies, "flies")
    keep(name, flies)
    print(thanks(name))
}
`,
    "front/keys.flet": `import front.ledger.{keep}

/// ${title.giveKey}
export fun giveKey(name: String, leaf: Int) {
    print("Here is the key of leaf", leaf)
    keep(name, 0)
}

/// ${title.takeKey}
export fun takeKey(leaf: Int) {
    print("Leaf", leaf, "is free again")
}
`,
    "front/ledger.flet": `record Line { name: String, flies: Int }

var lines: List<Line> = []

/// ${title.keep}
export fun keep(name: String, flies: Int) {
    lines.add(Line(name: name, flies: flies))
}

/// ${title.total}
export fun total(): Int {
    var sum = 0
    for (line in lines) {
        sum = sum + line.flies
    }
    return sum
}
`,
    "front/words.flet": `import outside.sky.{isDark}

/// ${title.greeting}
export fun greeting(name: String): String {
    if (isDark()) {
        return "Good evening, " + name
    }
    return "Hello, " + name
}

/// ${title.thanks}
export fun thanks(name: String): String {
    return "Sleep well, " + name
}
`,
    "rooms/bath.flet": `import outside.sky.{clouds}

/// ${title.warmth}
export fun warmth(): Int {
    return 30 - clouds()
}
`,
    "rooms/leaves.flet": `import outside.sky.{rains}

/// ${title.leafFor}
export fun leafFor(name: String): Int {
    if (rains()) {
        return 7
    }
    return name.length
}
`,
    "rooms/prices.flet": `import outside.sky.{rains}

/// ${title.price}
export fun price(nights: Int): Int {
    if (rains()) {
        return discount(nights * 3)
    }
    return nights * 3
}

/// ${title.discount}
fun discount(flies: Int): Int {
    return flies - flies / 3
}
`,
    "kitchen/hunt.flet": `import outside.sky.{rains}

/// ${title.hunt}
export fun hunt(tries: Int): Int {
    if (rains()) {
        return tries * 2
    }
    return tries
}
`,
    "kitchen/menu.flet": `import kitchen.pantry.{left}

/// ${title.tonight}
export fun tonight(): String {
    if (left() > 2) {
        return "flies in honey"
    }
    return "flies"
}
`,
    "kitchen/pantry.flet": `var jars = 4

/// ${title.take}
export fun take(count: Int): Int {
    jars = jars - count
    return count
}

/// ${title.left}
export fun left(): Int {
    return jars
}
`,
    "kitchen/supper.flet": `import kitchen.hunt.{hunt}
import kitchen.menu.{tonight}
import kitchen.pantry.{take}

/// ${title.serve}
export fun serve(name: String, tries: Int) {
    const flies = hunt(tries) + take(1)
    print(name, "eats", flies, tonight())
}
`,
    "outside/garden.flet": `import outside.sky.{rains}

/// ${title.puddles}
export fun puddles(): Int {
    if (rains()) {
        return 3
    }
    return 0
}
`,
    "outside/lanterns.flet": `import outside.garden.{puddles}
import outside.sky.{isDark, rains}

/// ${title.lightUp}
export fun lightUp() {
    if (isDark()) {
        print(count(), "lanterns are lit, mind the", puddles(), "puddles")
    }
}

/// ${title.count}
fun count(): Int {
    if (rains()) {
        return 9
    }
    return 5
}
`,
    "outside/sky.flet": `/// ${title.clouds}
export fun clouds(): Int {
    return 6
}

/// ${title.rains}
export fun rains(): Bool {
    return clouds() > 4
}

/// ${title.isDark}
export fun isDark(): Bool {
    return true
}
`,
});

/** What the program prints, as frog ran it. */
export const prints = [
    "9 lanterns are lit, mind the 3 puddles",
    "Ding!", "Good evening, Lily", "Here is the key of leaf 7", "The bath is at 24 degrees", "Lily eats 7 flies in honey", "Lily pays 4 flies", "Sleep well, Lily",
    "Ding!", "Good evening, Mint", "Here is the key of leaf 7", "The bath is at 24 degrees", "Mint eats 7 flies", "Mint pays 2 flies", "Sleep well, Mint",
];

/** The errand of the agent: nights at half price when it rains. The file it opens, the function it changes there, the test it
 *  runs, and what frog prints for that test, without the times. */
export const ERRAND = { file: "rooms/prices.flet", id: "rooms/prices.flet#discount", test: "prices_test.flet", passes: ["ok    prices_test.flet › testNights", "1 test passed"] };
/** Its change: the price, and the line above it that says what the price is. */
export const change = (text, say) => text.replace(say.title.discount, say.half).replace("return flies - flies / 3", "return flies / 2");
