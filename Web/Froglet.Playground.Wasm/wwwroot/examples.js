// The playground's example programs. Every one is checked by test/smoke.mjs, which runs them all and
// compares the exit code announced here (124: stopped by the time limit in the page).

export const examples = [
    {
        id: "hello",
        title: "Hello",
        exitCode: 0,
        source: `var name = "Froglet";
var version = 1;
print("Hello from \${name} \${version}!");
print("2 + 3 =", 2 + 3);
`,
    },
    {
        id: "functions",
        title: "Functions and recursion",
        exitCode: 0,
        source: `fun factorial(n: Int): Int {
    if (n <= 1) {
        return 1;
    }
    return n * factorial(n - 1);
}

fun fibonacci(n: Int): Int {
    if (n < 2) {
        return n;
    }
    return fibonacci(n - 1) + fibonacci(n - 2);
}

for (n in 1..8) {
    print("\${n}! =", factorial(n), " fib =", fibonacci(n));
}
`,
    },
    {
        id: "collections",
        title: "Lists and maps",
        exitCode: 0,
        source: `List<String> groceries = ["bread", "milk"];
groceries.add("eggs");
print("groceries:", groceries.length, "items");

for (item in groceries) {
    print("-", item);
}

List numbers = [5, 3, 8, 1, 9, 2];
print("last:", numbers[-1]);
print("first three:", numbers[:3]);
print("reversed:", numbers[::-1]);

Map stock = { apples: 4, pears: 2 };
stock["kiwis"] = 7;
for (fruit in stock) {
    print(fruit, "→", stock[fruit]);
}
`,
    },
    {
        id: "stack",
        title: "A stack (data structure)",
        exitCode: 0,
        source: `class Stack {
    var items: List = [];

    fun push(value: Int): Void {
        this.items.add(value);
    }

    fun pop(): Int {
        var top = this.items[-1];
        this.items.removeAt(this.items.length - 1);
        return top;
    }

    fun isEmpty(): Bool {
        return this.items.length == 0;
    }
}

Stack stack = Stack();
for (i in 1..5) {
    stack.push(i * 10);
}

while (!stack.isEmpty()) {
    print("pop", stack.pop());
}
`,
    },
    {
        id: "stdin",
        title: "Reading standard input",
        exitCode: 0,
        stdin: "3\n12\n7\n30\n",
        source: `// readLine() reads one line of standard input (null at the end).
var total = 0;
var count = 0;
var line = readLine();
while (line != null) {
    total = total + line.length;
    count = count + 1;
    print("line", count, ":", line);
    line = readLine();
}
print(count, "lines read,", total, "characters");
`,
    },
    {
        id: "compile-error",
        title: "Compile error",
        exitCode: 1,
        source: `fun double(n: Int): Int {
    return n * 2;
}

var result = double("two");
print(result);

Int total = "ten";
`,
    },
    {
        id: "runtime-error",
        title: "Runtime error",
        exitCode: 2,
        source: `List grades = [12, 15, 9];
print("first grade:", grades[0]);
print("fourth grade:", grades[3]);
`,
    },
    {
        id: "infinite-loop",
        title: "Infinite loop",
        exitCode: 124,
        source: `// This loop never ends: the playground stops it
// (time limit, or the VM's instruction budget).
var laps = 0;
while (true) {
    laps = laps + 1;
}
`,
    },
];
