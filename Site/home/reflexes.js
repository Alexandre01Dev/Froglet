// Ecrits et repares par frog, le 22 decembre 2026 : .work/accueil5/reflexes
export const REFLEXES = [
 {
  "nom": "JavaScript",
  "avant": "let frogs = [\"Lily\", \"Mint\"];\nfrogs.push(\"Moss\");\nfor (const frog of frogs) {\n    let mood = frog === \"Moss\" ? \"asleep\" : \"awake\";\n    console.log(frog + \" is \" + mood);\n}",
  "apres": "var frogs = [\"Lily\", \"Mint\"];\nfrogs.add(\"Moss\");\nfor (frog in frogs) {\n    var mood = if (frog == \"Moss\") \"asleep\" else \"awake\";\n    print(frog + \" is \" + mood);\n}",
  "mots": [
   [
    1,
    "let"
   ],
   [
    2,
    ".push"
   ],
   [
    3,
    "const"
   ],
   [
    3,
    "of"
   ],
   [
    4,
    "==="
   ],
   [
    4,
    "? :"
   ],
   [
    5,
    "console.log"
   ]
  ]
 },
 {
  "nom": "Python",
  "avant": "sides = 30\nfrogs = [\"Lily\", \"Mint\"]\nfrogs.append(\"Moss\")\nawake = [frog for frog in frogs if frog != \"Moss\"]\nrolls = len(awake) > 1 and sides >= 30\nprint(\"Awake:\", awake)\nprint(\"The wheel rolls:\", rolls)",
  "apres": "var sides = 30\nvar frogs = [\"Lily\", \"Mint\"]\nfrogs.add(\"Moss\")\nvar awake = frogs.filter(frog -> frog != \"Moss\")\nvar rolls = len(awake) > 1 && sides >= 30\nprint(\"Awake:\", awake)\nprint(\"The wheel rolls:\", rolls)",
  "mots": [
   [
    1,
    "sides ="
   ],
   [
    3,
    ".append"
   ],
   [
    4,
    "[ … for … ]"
   ],
   [
    5,
    "and"
   ]
  ]
 },
 {
  "nom": "Java",
  "avant": "List<String> frogs = new ArrayList<>();\nfrogs.add(\"Lily\");\nfrogs.add(\"Moss\");\nfor (int i = 0; i < frogs.size(); i++) {\n    String mood = frogs.get(i).equals(\"Moss\") ? \"asleep\" : \"awake\";\n    System.out.println(frogs.get(i) + \" is \" + mood);\n}",
  "apres": "List<String> frogs = [];\nfrogs.add(\"Lily\");\nfrogs.add(\"Moss\");\nfor (i in 0..(frogs.length)) {\n    String mood = if (frogs[i] == \"Moss\") \"asleep\" else \"awake\";\n    print(frogs[i] + \" is \" + mood);\n}",
  "mots": [
   [
    1,
    "new ArrayList<>()"
   ],
   [
    4,
    "i++"
   ],
   [
    4,
    ".size()"
   ],
   [
    5,
    ".get(i)"
   ],
   [
    5,
    ".equals"
   ],
   [
    5,
    "? :"
   ],
   [
    6,
    "System.out.println"
   ]
  ]
 },
 {
  "nom": "C#",
  "avant": "List<string> frogs = [\"Lily\", \"Mint\"];\nfrogs.Add(\"Moss\");\nforeach (var frog in frogs)\n{\n    string mood = frog == \"Moss\" ? \"asleep\" : \"awake\";\n    Console.WriteLine(frog + \" is \" + mood);\n}",
  "apres": "List<String> frogs = [\"Lily\", \"Mint\"];\nfrogs.add(\"Moss\");\nfor (frog in frogs)\n{\n    String mood = if (frog == \"Moss\") \"asleep\" else \"awake\";\n    print(frog + \" is \" + mood);\n}",
  "mots": [
   [
    1,
    "<string>"
   ],
   [
    2,
    ".Add"
   ],
   [
    3,
    "foreach"
   ],
   [
    5,
    "? :"
   ],
   [
    6,
    "Console.WriteLine"
   ]
  ]
 },
 {
  "nom": "Rust",
  "avant": "let mut frogs = vec![\"Lily\", \"Mint\"];\nfrogs.push(\"Moss\");\nfor turn in 1..=4 {\n    let frog = frogs[turn % frogs.len()];\n    println!(\"{}\", frog);\n}",
  "apres": "var frogs = [\"Lily\", \"Mint\"];\nfrogs.add(\"Moss\");\nfor (turn in 1..5) {\n    var frog = frogs[turn % frogs.length];\n    print(frog);\n}",
  "mots": [
   [
    1,
    "let mut"
   ],
   [
    1,
    "vec!"
   ],
   [
    2,
    ".push"
   ],
   [
    3,
    "1..=4"
   ],
   [
    4,
    ".len()"
   ],
   [
    5,
    "println!"
   ]
  ]
 },
 {
  "nom": "Go",
  "avant": "func mood(frog string, hour int) string {\n    if frog == \"Moss\" { return \"asleep\" }\n    return \"awake since \" + strconv.Itoa(hour)\n}\nfmt.Println(\"Lily is\", mood(\"Lily\", 7))\nfmt.Println(\"Moss is\", mood(\"Moss\", 7))",
  "apres": "fun mood(frog: String, hour: Int): String {\n    if frog == \"Moss\" { return \"asleep\" }\n    return \"awake since \" + str(hour)\n}\nprint(\"Lily is\", mood(\"Lily\", 7))\nprint(\"Moss is\", mood(\"Moss\", 7))",
  "mots": [
   [
    1,
    "func"
   ],
   [
    1,
    "string"
   ],
   [
    3,
    "strconv.Itoa"
   ],
   [
    5,
    "fmt.Println"
   ],
   [
    6,
    "fmt.Println"
   ]
  ]
 }
]
