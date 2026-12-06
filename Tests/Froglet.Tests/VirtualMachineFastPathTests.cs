using System.Text.Json.Nodes;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The virtual machine's fast path (FletVirtualMachine.Fast.cs) against its reference loop: every program runs
/// both ways under every instruction budget, and both must end identically — the value, or the error code,
/// message, file and position, and the executed instruction count.
/// </summary>
/// <remarks>
/// This is the proof that the fast path counts the budget exactly: a budget that runs out in the middle of a
/// superinstruction, a call or a handler must fail at the same instruction with the same count. The programs
/// cover each fast case and each superinstruction; several end in a runtime error, so the error paths are
/// compared at every budget too.
/// </remarks>
public sealed class VirtualMachineFastPathTests
{
    /// <summary>Budgets tried per program: all of them up to this many instructions, a sample beyond.</summary>
    private const int ExhaustiveBudgetLimit = 2500;

    public static TheoryData<string, string> Programs => new()
    {
        {
            "arithmetic, comparisons and branches",
            """
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    checksum += (index % 7) * 3 - index / 2;
                    if (index >= 3 && index != 5) {
                        checksum -= 1;
                    }
                    if (!(index < 8) || index == 2) {
                        checksum = checksum * 2;
                    }
                    index += 1;
                }
                Float value = 0.5;
                Int step = 0;
                while (step < 6) {
                    value = value * 1.5 + step;
                    value = value - step / 4.0;
                    step += 1;
                }
                if (value > 10) {
                    checksum += 1;
                }
                Int big = 9007199254740993;
                if (big > 9007199254740992) {
                    checksum += 100;
                }
                return checksum + -index;
            }

            Int checksum = kernel(14);
            """
        },
        {
            "ranges, continue, break, match and if expressions",
            """
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                for (i in 0..iterations) {
                    if (i % 11 == 0) {
                        continue;
                    }
                    Int bucket = match (i % 4) { 0 => 3, 1 => 5, 2 => 7, _ => 11 };
                    checksum += if (i % 2 == 0) bucket else 0 - bucket;
                    for (j in 0..10 step 3) {
                        if (j > 6) {
                            break;
                        }
                        checksum += j;
                    }
                }
                return checksum;
            }

            Int checksum = kernel(24);
            """
        },
        {
            "recursive calls",
            """
            fun fib(n: Int): Int {
                if (n < 2) {
                    return n;
                }
                return fib(n - 1) + fib(n - 2);
            }

            Int checksum = fib(9) + fib(3);
            """
        },
        {
            "records and with",
            """
            record Box { value: Int, tag: Int }
            record Pair { left: Box, right: Box }

            fun step(pair: Pair): Pair {
                return pair with { left: pair.left with { value: pair.left.value + pair.right.tag } };
            }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Pair pair = Pair(left: Box(value: 1, tag: 2), right: Box(value: 3, tag: 4));
                Int index = 0;
                while (index < iterations) {
                    var box = Box(value: index % 97, tag: index % 7);
                    var moved = box with { value: box.value + 1 };
                    checksum += box.value + moved.value + moved.tag;
                    pair = step(pair);
                    index += 1;
                }
                return checksum + pair.left.value;
            }

            Int checksum = kernel(12);
            """
        },
        {
            "classes, fields, methods, interfaces and structs",
            """
            interface Shape {
                fun area(): Int
            }

            class Square : Shape {
                var side: Int = 0;

                init(side: Int) {
                    this.side = side;
                }

                fun area(): Int {
                    return this.side * this.side;
                }
            }

            class Rect : Shape {
                var width: Int = 0;
                var height: Int = 0;

                init(width: Int, height: Int) {
                    this.width = width;
                    this.height = height;
                }

                fun area(): Int {
                    return this.width * this.height;
                }
            }

            class Counter {
                var value: Int = 0;
                var steps: Int = 0;

                fun add(amount: Int): Int {
                    this.value = this.value + amount;
                    this.steps += 1;
                    return this.value;
                }
            }

            struct Vec2 {
                Int x = 0;
                Int y = 0;

                fun translate(dx: Int, dy: Int): Void {
                    this.x += dx;
                    this.y += dy;
                }
            }

            fun moved(value: Vec2): Vec2 {
                value.translate(1, 2);
                return value;
            }

            fun kernel(iterations: Int): Int {
                Counter counter = Counter();
                Vec2 position = Vec2();
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    Shape square = Square(index % 5);
                    Shape rect = Rect(index % 3, index % 4);
                    Shape shape = rect;
                    if (index % 2 == 0) {
                        shape = square;
                    }
                    checksum += shape.area() + counter.add(index % 9);
                    Vec2 next = moved(position);
                    checksum += next.x + position.y;
                    position = next;
                    index += 1;
                }
                return checksum + counter.steps;
            }

            Int checksum = kernel(10);
            """
        },
        {
            "var assignments copy struct objects and nothing else",
            """
            struct Point {
                Int x = 0;
                Int y = 0;
            }

            class Box {
                var size: Int = 0;
            }

            fun kernel(iterations: Int): Int {
                Point origin = Point();
                Box box = Box();
                List<Int> items = [];
                var checksum = 0;
                var index = 0;
                while (index < iterations) {
                    var copy = origin;
                    copy.x += index;
                    var same = box;
                    same.size += 1;
                    var list = items;
                    list.add(index);
                    var text = "t" + str(index);
                    Any any = box;
                    if (index % 2 == 0) {
                        any = copy;
                    }
                    var again = any;
                    checksum += copy.x + origin.x * 100 + box.size + items.length + text.length;
                    if (again is Point) {
                        checksum += 1000;
                    }
                    origin = copy;
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(9);
            """
        },
        {
            "ref parameters",
            """
            fun bump(ref value: Int, amount: Int): Void {
                value += amount;
            }

            fun kernel(iterations: Int): Int {
                Int total = 0;
                Int count = 0;
                Int index = 0;
                while (index < iterations) {
                    bump(ref total, index % 97);
                    bump(ref count, 1);
                    index += 1;
                }
                return total + count;
            }

            Int checksum = kernel(20);
            """
        },
        {
            "closures and upvalues",
            """
            fun apply(f: fun(Int): Int, value: Int): Int {
                return f(value);
            }

            fun kernel(iterations: Int): Int {
                Int total = 0;
                var accumulate = fun(amount: Int): Int {
                    total += amount;
                    return total;
                };
                var triple = fun(x: Int): Int => x * 3;
                Int index = 0;
                while (index < iterations) {
                    Int bias = index % 5;
                    var shift = fun(x: Int): Int => x + bias;
                    accumulate(apply(shift, apply(triple, index % 97)));
                    index += 1;
                }
                return total;
            }

            Int checksum = kernel(12);
            """
        },
        {
            "enums, match and Result",
            """
            enum Shape { Circle(Int), Rect(Int, Int), Empty }

            fun area(shape: Shape): Int {
                return match (shape) {
                    Shape.Circle(radius) => 3 * radius * radius,
                    Shape.Rect(width, height) => width * height,
                    Shape.Empty => 0
                };
            }

            fun parse(value: Int): Result<Int, String> {
                if (value % 10 == 0) {
                    return Err("multiple of ten");
                }
                return Ok(value * 2);
            }

            fun combine(a: Int, b: Int): Result<Int, String> {
                var left = parse(a)?;
                var right = parse(b)?;
                return Ok(left + right);
            }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    Shape shape = match (index % 3) {
                        0 => Shape.Circle(index % 13),
                        1 => Shape.Rect(index % 7, index % 11),
                        _ => Shape.Empty
                    };
                    checksum += area(shape);
                    match (combine(index % 97, index % 89)) {
                        Ok(value) => { checksum += value; },
                        Err(message) => { checksum += message.length; }
                    }
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(12);
            """
        },
        {
            "enum tags compared with == and !=",
            """
            enum Kind { Plus, Minus, Name, End }
            enum Other { Plus, Minus }
            enum Token { Word(String), Mark }

            fun kindOf(index: Int): Kind {
                return match (index % 4) {
                    0 => Kind.Plus,
                    1 => Kind.Minus,
                    2 => Kind.Name,
                    _ => Kind.End
                };
            }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                Kind kept = Kind.Name;
                while (index < iterations) {
                    Kind kind = kindOf(index);
                    if (kind == Kind.Plus) { checksum += 1; }
                    if (kind != Kind.Minus) { checksum += 2; }
                    if (kind == kept) { checksum += 4; }
                    if (kind == kindOf(index + 4)) { checksum += 8; }
                    Any loose = if (index % 2 == 0) Other.Plus else Other.Minus;
                    Any tag = kind;
                    if (tag == loose) { checksum += 16; }
                    Token word = if (index % 3 == 0) Token.Word("a") else Token.Mark;
                    if (word == Token.Mark) { checksum += 32; }
                    if (word == Token.Word("a")) { checksum += 64; }
                    if (word != Token.Word("b")) { checksum += 128; }
                    Kind? maybe = if (index % 5 == 0) null else kind;
                    if (maybe == null) { checksum += 256; }
                    if (maybe == Kind.End) { checksum += 512; }
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(12);
            """
        },
        {
            "add and length on lists, strings and maps, one site meeting several kinds",
            """
            fun sizeOf(value: Any): Int {
                return value.length;
            }

            fun kernel(iterations: Int): Int {
                List<Int> numbers = [];
                List<String> words = [];
                List<Any> mixed = [];
                Map<String, Int> seen = Map<String, Int>();
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    numbers.add(index * 3);
                    words.add("w" + str(index));
                    mixed.add(index);
                    mixed.add("m");
                    seen["k" + str(index % 4)] = index;
                    checksum += numbers.length + words.length * 2 + mixed.length * 3 + seen.length * 5;
                    checksum += words[index].length + "abc".length;
                    checksum += sizeOf(numbers) + sizeOf(words[0]) + sizeOf(seen);
                    index += 1;
                }
                Any notSized = checksum;
                return checksum + sizeOf(mixed) + sizeOf(notSized);
            }

            Int checksum = kernel(7);
            """
        },
        {
            "lists, maps and iteration",
            """
            fun kernel(iterations: Int): Int {
                List<Int> values = [];
                Map<Int, Int> counts = Map<Int, Int>();
                Map<String, Int> names = Map<String, Int>();
                Int index = 0;
                while (index < iterations) {
                    values.add(index * 3 % 17);
                    Int key = (index * 7) % 5;
                    if (counts.containsKey(key)) {
                        counts[key] = counts[key] + 1;
                    } else {
                        counts[key] = 1;
                    }
                    names["k" + str(index % 3)] = index;
                    index += 1;
                }
                Int position = 0;
                while (position < values.length) {
                    values[position] = values[position] * 2 + values[-1];
                    position += 1;
                }
                Int checksum = 0;
                for (value in values) {
                    checksum += value;
                }
                for (key in counts) {
                    checksum += key * counts[key];
                }
                return checksum + names["k1"] + counts.length;
            }

            Int checksum = kernel(9);
            """
        },
        {
            "exceptions",
            """
            fun check(value: Int): Int {
                if (value % 5 == 0) {
                    throw Error("BAD_VALUE", "value is a multiple of five");
                }
                return value * 2;
            }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    try {
                        checksum += check(index % 1000);
                    }
                    catch (error: Error) {
                        if (error.code == "BAD_VALUE") {
                            checksum += 9;
                        }
                    }
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(16);
            """
        },
        {
            "strings",
            """
            fun kernel(iterations: Int): Int {
                String text = "";
                Int index = 0;
                while (index < iterations) {
                    text = text + str(index % 10);
                    if (text == "0123") {
                        text = text + "!";
                    }
                    index += 1;
                }
                return text.length;
            }

            Int checksum = kernel(14);
            """
        },
        {
            "indexed stores, through a value computed with calls and locals",
            """
            record Particle { x: Int, speed: Int }

            fun boost(value: Int): Int {
                if (value % 4 == 3) {
                    throw Error("BOOST", "no boost at three");
                }
                return value + 1;
            }

            fun kernel(iterations: Int): Int {
                List<Particle> particles = [];
                List<Int> values = [0, 0, 0, 0, 0, 0];
                Map<Int, Int> totals = Map<Int, Int>();
                Int index = 0;
                while (index < 6) {
                    particles.add(Particle(x: index, speed: index % 3));
                    index += 1;
                }
                Int step = 0;
                while (step < iterations) {
                    Int slot = step % 6;
                    Particle particle = particles[slot];
                    particles[slot] = particle with { x: particle.x + particle.speed };
                    try {
                        values[slot] = boost(values[slot]) * 2;
                    }
                    catch (error: Error) {
                        values[-1] = values[-1] + 1;
                    }
                    totals[slot % 2] = slot + step;
                    step += 1;
                }
                Int checksum = totals[0] + totals[1];
                for (value in values) {
                    checksum += value;
                }
                for (particle in particles) {
                    checksum += particle.x;
                }
                return checksum;
            }

            Int checksum = kernel(15);
            """
        },
        {
            "an indexed store out of bounds ends the run",
            """
            fun kernel(iterations: Int): Int {
                List<Int> values = [1, 2, 3];
                Int index = 0;
                while (index < iterations) {
                    values[index] = values[0] + index;
                    index += 1;
                }
                return values[0];
            }

            Int checksum = kernel(8);
            """
        },
        {
            "sorted, persistent and slot collections",
            """
            record Enemy { name: String, hp: Int }

            fun kernel(iterations: Int): Int {
                SortedMap<Int, Int> sorted = SortedMap();
                SortedSet<Int> seen = SortedSet();
                SlotMap<Enemy> enemies = SlotMap();
                List<Int> source = [4, 5, 6];
                var history = PersistentList([1, 2, 3]);
                var lookup = PersistentMap({hp: 3, mp: 1});
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    sorted[index % 5] = index;
                    seen.add(index % 7);
                    var handle = enemies.insert(Enemy(name: "frog", hp: index));
                    enemies[handle] = enemies[handle] with { hp: enemies[handle].hp + 1 };
                    history = history.add(index);
                    checksum += history[index % history.length] + lookup["hp"] + sorted[index % 5];
                    if (history == PersistentList([1, 2, 3])) {
                        checksum += 1000;
                    }
                    index += 1;
                }
                for (key in sorted) {
                    checksum += key * sorted[key];
                }
                for (value in seen) {
                    checksum += value;
                }
                for (enemy in enemies) {
                    checksum += enemy.hp;
                }
                for (value in history) {
                    checksum += value;
                }
                var built = PersistentList(source);
                return checksum + built.length + built[2];
            }

            Int checksum = kernel(12);
            """
        },
        {
            "a stale slot map handle ends the run",
            """
            fun kernel(iterations: Int): Int {
                SlotMap<Int> slots = SlotMap();
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    var handle = slots.insert(index);
                    checksum += slots[handle];
                    slots.remove(handle);
                    if (index == iterations - 1) {
                        checksum += slots[handle];
                    }
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(6);
            """
        },
        {
            "integer overflow ends the run",
            """
            fun grow(value: Int): Int {
                return value * 1000 + 7;
            }

            Int checksum = 0;
            Int value = 3;
            while (true) {
                value = grow(value);
                checksum += 1;
            }
            """
        },
        {
            "division by zero ends the run",
            """
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int divisor = iterations;
                while (true) {
                    checksum += 100 / divisor;
                    divisor -= 1;
                }
                return checksum;
            }

            Int checksum = kernel(6);
            """
        },
        {
            "a list index out of bounds ends the run",
            """
            fun kernel(iterations: Int): Int {
                List<Int> values = [1, 2, 3];
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    checksum += values[index];
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(8);
            """
        }
    };

    [Theory]
    [MemberData(nameof(Programs))]
    public void The_fast_path_ends_every_budget_exactly_as_the_reference_loop(string name, string source)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "fast-path.flet").Compile(host);
        Assert.True(compilation.IsSuccess, $"{name}: " + string.Join(Environment.NewLine,
            compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));

        FletVirtualMachine fast = new(compilation.Module!, host);
        FletVirtualMachine reference = new(compilation.Module!, host) { IsFastPathEnabled = false };
        Assert.True(fast.IsFastPathEnabled);

        FletExecutionResult unlimited = reference.Execute(new FletExecutionOptions { InstructionBudget = 1L << 40 });
        long total = unlimited.ExecutedInstructionCount;
        Assert.True(total > 20, $"{name}: the program ran only {total} instructions.");
        AssertSameEnd(name, 1L << 40, unlimited, fast.Execute(new FletExecutionOptions { InstructionBudget = 1L << 40 }),
            reference, fast);

        foreach (long budget in Budgets(total))
        {
            FletExecutionOptions options = new() { InstructionBudget = budget };
            AssertSameEnd(name, budget, reference.Execute(options), fast.Execute(options), reference, fast);
        }
    }

    /// <summary>Every program of the differential corpus (Tests/Froglet.Corpus), by its path in the manifest.</summary>
    public static TheoryData<string> CorpusPrograms()
    {
        TheoryData<string> data = new();
        JsonObject manifest = JsonNode.Parse(File.ReadAllText(Path.Combine(CorpusRoot(), "corpus.json")))!.AsObject();
        foreach (JsonNode? entry in manifest["programs"]!.AsArray())
            data.Add(entry!["path"]!.GetValue<string>());
        return data;
    }

    /// <summary>
    /// The corpus grows with the language, so this is what catches a fast case that drifted from a reference
    /// handler changed later: every program, printed output included, must end alike both ways at its full
    /// budget and at budgets spread across its run.
    /// </summary>
    [Theory]
    [MemberData(nameof(CorpusPrograms))]
    public void Every_corpus_program_ends_alike_with_and_without_the_fast_path(string path)
    {
        // The full path names the file, as CorpusTests does: a multi-file program resolves its imports from it.
        string fullPath = Path.GetFullPath(Path.Combine(CorpusRoot(), path));
        string source = File.ReadAllText(fullPath);
        (FletExecutionResult result, string output) Run(bool fastPath, long budget)
        {
            StringWriter output = new();
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(output), exposeGlobally: true)
                .Build();
            FletCompilationResult compilation = FletCompilation.Create(source, fullPath).Compile(host);
            Assert.True(compilation.IsSuccess, $"{path} does not compile.");
            using FletVirtualMachine vm = new(compilation.Module!, host) { IsFastPathEnabled = fastPath };
            FletExecutionResult result = vm.Execute(new FletExecutionOptions { InstructionBudget = budget });
            return (result, output.ToString());
        }

        (FletExecutionResult full, string fullOutput) = Run(fastPath: false, budget: 1L << 40);
        long total = full.ExecutedInstructionCount;
        HashSet<long> budgets = [1L << 40, total, total + 1];
        for (long step = 1; step <= 24; step++)
            budgets.Add(Math.Max(1, total * step / 24));
        for (long budget = 1; budget <= Math.Min(total, 12); budget++)
            budgets.Add(budget);

        foreach (long budget in budgets)
        {
            (FletExecutionResult expected, string expectedOutput) = budget == 1L << 40
                ? (full, fullOutput)
                : Run(fastPath: false, budget);
            (FletExecutionResult actual, string actualOutput) = Run(fastPath: true, budget);
            string at = $"{path}, budget {budget}";
            Assert.True(expected.IsSuccess == actual.IsSuccess,
                $"{at}: reference {Describe(expected)}, fast {Describe(actual)}.");
            Assert.True(expected.ExecutedInstructionCount == actual.ExecutedInstructionCount,
                $"{at}: reference counted {expected.ExecutedInstructionCount}, fast {actual.ExecutedInstructionCount}.");
            Assert.Equal(expectedOutput, actualOutput);
            Assert.Equal(expected.Error?.Code, actual.Error?.Code);
            Assert.Equal(expected.Error?.Message, actual.Error?.Message);
            Assert.Equal(expected.Error?.Span, actual.Error?.Span);
            if (expected.IsSuccess)
                Assert.Equal(expected.Value.ToDisplayString(), actual.Value.ToDisplayString());
        }
    }

    private static string CorpusRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Tests", "Froglet.Corpus");
            if (File.Exists(Path.Combine(candidate, "corpus.json")))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Tests/Froglet.Corpus/corpus.json was not found.");
    }

    [Fact]
    public void The_fast_path_leaves_the_module_bytecode_untouched()
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(
            (string)Programs.First(row => (string)row[0] == "records and with")[1], "fast-path.flet").Compile(host);
        Assert.True(compilation.IsSuccess);
        BytecodeModule module = compilation.Module!;
        Instruction[] before = [.. module.Instructions];

        FletVirtualMachine vm = new(module, host);
        Assert.True(vm.Execute().IsSuccess);

        // Superinstructions live in the machine's own array; the module the IL tier and the C backend read is
        // the one the compiler produced, opcode for opcode.
        Assert.Equal(before, module.Instructions);
        Assert.All(module.Instructions, instruction => Assert.True(Enum.IsDefined(instruction.OpCode)));
    }

    /// <summary>
    /// A tag test (<c>kind == Kind.X</c> on payload-free variants) stays in the fast loop and allocates nothing.
    /// The reference handler allocated about a kilobyte per comparison: a stack and two sets per operand for the
    /// cycle check, a stack and a set for the traversal.
    /// </summary>
    [Fact]
    public void Comparing_payload_free_enum_values_allocates_nothing_per_comparison()
    {
        const string Program = """
            enum Kind { Plus, Minus, Name }

            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                Kind kind = Kind.Plus;
                while (index < iterations) {
                    if (kind == Kind.Minus) { checksum += 1; }
                    if (kind != Kind.Name) { checksum += 2; }
                    if (kind == Kind.Plus) { checksum += 4; }
                    index += 1;
                }
                return checksum;
            }

            Int checksum = kernel(ITERATIONS);
            """;
        long none = AllocatedBytesOfSecondRun(Program.Replace("ITERATIONS", "0"), out FletValue _);
        long many = AllocatedBytesOfSecondRun(Program.Replace("ITERATIONS", "20000"), out FletValue checksum);

        Assert.Equal("120000", checksum.ToDisplayString());
        Assert.True(many - none < 64 * 1024,
            $"60000 enum comparisons allocated {many - none} bytes more than none.");
    }

    /// <summary>Compiles and runs a program once (so code and site caches are warm), then measures a second run.</summary>
    private static long AllocatedBytesOfSecondRun(string source, out FletValue checksum)
    {
        FletHost host = CreateHost();
        FletCompilationResult compilation = FletCompilation.Create(source, "fast-path.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine,
            compilation.Diagnostics.Select(diagnostic => diagnostic.ToString())));
        FletVirtualMachine vm = new(compilation.Module!, host);
        Assert.True(vm.Execute().IsSuccess);
        long bytes = CollectionTypeTests.MeasureAllocatedBytes(() => Assert.True(vm.Execute().IsSuccess));
        Assert.True(vm.TryGetGlobal("checksum", out checksum));
        return bytes;
    }

    private static IEnumerable<long> Budgets(long total)
    {
        if (total + 1 <= ExhaustiveBudgetLimit)
        {
            for (long budget = 1; budget <= total + 1; budget++)
                yield return budget;
            yield break;
        }

        long stride = Math.Max(1, total / ExhaustiveBudgetLimit);
        for (long budget = 1; budget <= total + 1; budget++)
        {
            if (budget <= 600 || budget > total - 600 || budget % stride == 0)
                yield return budget;
        }
    }

    private static void AssertSameEnd(
        string name,
        long budget,
        FletExecutionResult expected,
        FletExecutionResult actual,
        FletVirtualMachine reference,
        FletVirtualMachine fast)
    {
        string at = $"{name}, budget {budget}";
        Assert.True(expected.IsSuccess == actual.IsSuccess,
            $"{at}: reference {Describe(expected)}, fast {Describe(actual)}.");
        Assert.True(expected.ExecutedInstructionCount == actual.ExecutedInstructionCount,
            $"{at}: reference counted {expected.ExecutedInstructionCount}, fast {actual.ExecutedInstructionCount}.");
        if (expected.IsSuccess)
        {
            Assert.Equal(expected.Value.ToDisplayString(), actual.Value.ToDisplayString());
        }
        else
        {
            FletRuntimeError left = expected.Error!;
            FletRuntimeError right = actual.Error!;
            Assert.True(left.Code == right.Code, $"{at}: reference {left.Code}, fast {right.Code}.");
            Assert.Equal(left.Message, right.Message);
            Assert.Equal(left.FilePath, right.FilePath);
            Assert.Equal(left.Span, right.Span);
            Assert.Equal(left.Position, right.Position);
        }

        bool referenceHas = reference.TryGetGlobal("checksum", out FletValue referenceChecksum);
        bool fastHas = fast.TryGetGlobal("checksum", out FletValue fastChecksum);
        Assert.Equal(referenceHas, fastHas);
        if (referenceHas)
            Assert.Equal(referenceChecksum.ToDisplayString(), fastChecksum.ToDisplayString());
    }

    private static string Describe(FletExecutionResult result) =>
        result.IsSuccess ? $"success {result.Value.ToDisplayString()}" : $"{result.Error!.Code} {result.Error.Message}";

    private static FletHost CreateHost() =>
        new FletHostBuilder().AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true).Build();
}
