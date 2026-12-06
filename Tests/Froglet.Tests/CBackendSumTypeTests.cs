using System.Reflection;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Sum types and errors on the native backend — enums, Result, Optional and null, try/catch/finally/throw —
/// tested as the rest of the backend is: the emitted C is compiled under AddressSanitizer and UBSan, run, and its
/// answer compared with the virtual machine's, failures and leaked cells included.
/// </summary>
/// <remarks>
/// The harness's module also runs <c>kernel(1)</c> when it initialises, so a case that should fail does so only
/// for its own argument: a failure at 1 would fail the initialisation instead.
/// </remarks>
public sealed class CBackendSumTypeTests
{
    [Theory]
    // The enums kernel's shape: a payload enum built by a match, joined, passed by value, matched again; and a
    // plain enum carried around the loop and through a call that returns it.
    [InlineData("""
        enum Shape { Circle(Int), Rect(Int, Int), Empty }
        enum Direction { North, East, South, West }
        fun area(shape: Shape): Int {
            return match (shape) {
                Shape.Circle(radius) => 3 * radius * radius,
                Shape.Rect(width, height) => width * height,
                Shape.Empty => 0
            };
        }
        fun turn(direction: Direction): Direction {
            return match (direction) {
                Direction.North => Direction.East,
                Direction.East => Direction.South,
                Direction.South => Direction.West,
                Direction.West => Direction.North
            };
        }
        fun ordinal(direction: Direction): Int {
            return match (direction) {
                Direction.North => 0,
                Direction.East => 1,
                Direction.South => 2,
                Direction.West => 3
            };
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Direction heading = Direction.North;
            Int index = 0;
            while (index < iterations) {
                Shape shape = match (index % 3) {
                    0 => Shape.Circle(index % 13),
                    1 => Shape.Rect(index % 7, index % 11),
                    _ => Shape.Empty
                };
                checksum += area(shape) + ordinal(heading);
                heading = turn(heading);
                index += 1;
            }
            return checksum;
        }
        """, 500)]
    // Equality is the variant and then its payload, as FletValue.Equals compares them.
    [InlineData("""
        enum Shape { Circle(Int), Rect(Int, Int), Empty }
        fun pick(value: Int): Shape {
            return match (value % 4) {
                0 => Shape.Circle(value % 3),
                1 => Shape.Rect(value % 2, 1),
                2 => Shape.Circle(1),
                _ => Shape.Empty
            };
        }
        fun kernel(iterations: Int): Int {
            Int count = 0;
            Int index = 0;
            while (index < iterations) {
                Shape a = pick(index);
                Shape b = pick(index + 2);
                if (a == b) { count += 1; }
                if (a != Shape.Empty) { count += 10; }
                if (a == Shape.Circle(1)) { count += 100; }
                index += 1;
            }
            return count;
        }
        """, 200)]
    // Float and Bool payloads, a payload-free variant, and a match whose arms are blocks.
    [InlineData("""
        enum Token { Number(Float), Flag(Bool), End }
        fun weigh(token: Token): Int {
            match (token) {
                Token.Number(value) => {
                    if (value > 2.5) { return 3; }
                    return 2;
                },
                Token.Flag(set) => {
                    if (set) { return 1; }
                    return 0;
                },
                Token.End => { return -1; }
            }
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Token token = match (index % 3) {
                    0 => Token.Number(index * 0.5),
                    1 => Token.Flag(index % 2 == 0),
                    _ => Token.End
                };
                total += weigh(token);
                index += 1;
            }
            return total;
        }
        """, 300)]
    // An overflow inside a payload's arithmetic is FLET2003 on every backend.
    [InlineData("""
        enum Shape { Circle(Int), Empty }
        fun area(shape: Shape): Int {
            return match (shape) {
                Shape.Circle(radius) => 3 * radius * radius,
                Shape.Empty => 0
            };
        }
        fun kernel(iterations: Int): Int {
            return area(Shape.Circle(iterations));
        }
        """, 3037000500)]
    // A Void function, which leaves the null every Froglet call has: what `sort` was refused for.
    [InlineData("""
        fun bump(values: List<Int>, by: Int): Void {
            if (by > 3) { return; }
            values.add(by);
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int index = 0;
            while (index < iterations) {
                bump(values, index % 7);
                index += 1;
            }
            return values.length;
        }
        """, 100)]
    public void AnEnumOrAVoidCallGivesTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeAgrees(source, argument);

    [Theory]
    // Result with `?`: each Ok and Err is a precise value struct, converted to the declared Result<Int, Int>.
    [InlineData("""
        fun parse(value: Int): Result<Int, Int> {
            if (value % 10 == 0) { return Err(value); }
            return Ok(value * 2);
        }
        fun combine(a: Int, b: Int): Result<Int, Int> {
            var left = parse(a)?;
            var right = parse(b)?;
            return Ok(left + right);
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                match (combine(index % 97, index % 89)) {
                    Ok(value) => { checksum += value; },
                    Err(code) => { checksum += code * 3; }
                }
                index += 1;
            }
            return checksum;
        }
        """, 300)]
    // A Result made by a match: the arms join as the built-in Result, which is a cell.
    [InlineData("""
        fun classify(value: Int): Result<Int, Int> {
            return match (value % 3) {
                0 => Ok(value),
                1 => Err(value),
                _ => Ok(-value)
            };
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                match (classify(index)) {
                    Ok(value) => { total += value; },
                    Err(code) => { total += code * 100; }
                }
                index += 1;
            }
            return total;
        }
        """, 60)]
    // A nullable enum, compared with null and with a value struct of its enum.
    [InlineData("""
        enum Shape { Circle(Int), Empty }
        fun find(value: Int): Shape? {
            if (value % 2 == 0) { return null; }
            if (value % 3 == 0) { return Shape.Empty; }
            return Shape.Circle(value % 5);
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Shape? found = find(index);
                if (found != null) { total += 1; }
                if (found == Shape.Circle(3)) { total += 100; }
                if (found == Shape.Empty) { total += 10000; }
                index += 1;
            }
            return total;
        }
        """, 60)]
    // An enum whose payload is a record: a cell holding a cell, released together.
    [InlineData("""
        record Point { x: Int, y: Int }
        enum Signal { Move(Point), Stop }
        fun weigh(signal: Signal): Int {
            return match (signal) {
                Signal.Move(point) => point.x + point.y * 10,
                Signal.Stop => -1
            };
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Signal signal = match (index % 2) {
                    0 => Signal.Move(Point(x: index, y: 1)),
                    _ => Signal.Stop
                };
                total += weigh(signal);
                if (signal == Signal.Stop) { total += 1000; }
                index += 1;
            }
            return total;
        }
        """, 40)]
    // An enum stored as Any, compared, and read back by a match.
    [InlineData("""
        enum Shape { Circle(Int), Empty }
        fun size(value: Any): Int {
            if (value == Shape.Circle(2)) { return 2; }
            if (value == Shape.Empty) { return 0; }
            return 1;
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Any boxed = Shape.Circle(index % 3);
                total += size(boxed) + size(Shape.Empty);
                index += 1;
            }
            return total;
        }
        """, 30)]
    // The result kernel: an Err carrying a String, re-wrapped by `?`, and its length read from the payload.
    [InlineData("""
        fun parse(value: Int): Result<Int, String> {
            if (value % 10 == 0) { return Err("multiple of ten"); }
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
                match (combine(index % 97, index % 89)) {
                    Ok(value) => { checksum += value; },
                    Err(message) => { checksum += message.length; }
                }
                index += 1;
            }
            return checksum;
        }
        """, 1000)]
    // An Err whose message is built at runtime: no longer only literals, so the module keeps String payloads
    // in counted cells, and every one is released.
    [InlineData("""
        fun parse(value: Int): Result<Int, String> {
            if (value % 10 == 0) { return Err("bad " + str(value)); }
            return Ok(value);
        }
        fun forward(value: Int): Result<Int, String> {
            var parsed = parse(value)?;
            return Ok(parsed + 1);
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                match (forward(index)) {
                    Ok(value) => { total += value; },
                    Err(message) => { total += message.length * 1000; }
                }
                index += 1;
            }
            return total;
        }
        """, 120)]
    // A user enum with String payloads that are all literals: value structs, compared payload and all.
    [InlineData("""
        enum Token { Word(String), Number(Int), End }
        fun pick(value: Int): Token {
            return match (value % 4) {
                0 => Token.Word("alpha"),
                1 => Token.Word("beta"),
                2 => Token.Number(value),
                _ => Token.End
            };
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Token token = pick(index);
                if (token == Token.Word("beta")) { total += 7; }
                match (token) {
                    Token.Word(text) => { total += text.length; },
                    Token.Number(number) => { total += number; },
                    Token.End => { total -= 1; }
                }
                index += 1;
            }
            return total;
        }
        """, 90)]
    // An enum's display string, held as a value struct, through `str` and interpolation: the variant, then
    // its payloads, as FletValue.ToDisplayString writes them.
    [InlineData("""
        enum Shape { Circle(Int), Rect(Int, Float), Empty }
        enum Token { Word(String), End }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Shape shape = match (index % 3) {
                    0 => Shape.Circle(index),
                    1 => Shape.Rect(index, 1.5),
                    _ => Shape.Empty
                };
                String shown = str(shape);
                String line = "shape ${shape} and ${Token.Word("frog")}";
                total += shown.length * 100 + line.length;
                if (shown == "Circle(3)") { total += 100000; }
                if (str(Token.End) == "End") { total += 1; }
                index += 1;
            }
            return total;
        }
        """, 30)]
    // A Result's display, precise struct and declared type alike.
    [InlineData("""
        fun parse(value: Int): Result<Int, String> {
            if (value % 4 == 0) { return Err("four"); }
            return Ok(value * 2);
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                String shown = "${parse(index)}";
                total += shown.length;
                if (shown == "Ok(6)") { total += 1000; }
                if (str(parse(4)) == "Err(four)") { total += 1; }
                index += 1;
            }
            return total;
        }
        """, 20)]
    // A Result whose error is an Error, and one whose value is Void, checked at their boundary (append_log's
    // `open` and `flush`): the Err payload is an Error value, the Ok payload of a Void is null.
    [InlineData("""
        class LogError extends Error { }
        fun failure(code: Int): Error {
            return Error("LogError", "failed with " + str(code));
        }
        fun open(code: Int): Result<Int, Error> {
            if (code < 0) { return Err(failure(code)); }
            if (code == 4) { return Err(LogError()); }
            return Ok(code * 2);
        }
        fun flush(code: Int): Result<Void, Error> {
            if (code % 3 == 0) { return Err(failure(code)); }
            return Ok(null);
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0 - 3;
            while (index < iterations) {
                total += match (open(index)) { Ok(value) => value, Err(error) => 11 };
                total += match (flush(index)) { Ok(_) => 1, Err(error) => 100 };
                index += 1;
            }
            return total;
        }
        """, 9)]
    public void AResultOrABoxedEnumGivesTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeAgrees(source, argument);

    [Theory]
    // The optional kernel's shape: `Int?` returned, `??`, and a null test.
    [InlineData("""
        fun lookup(index: Int): Int? {
            if (index % 3 == 0) { return null; }
            return index % 97;
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                Int? found = lookup(index);
                checksum += found ?? 5;
                if (found != null) { checksum += 1; }
                index += 1;
            }
            return checksum;
        }
        """, 400)]
    // Null as an argument, stored in a typed local, compared both ways round; and Optional<T> spelled out.
    [InlineData("""
        fun choose(value: Int?, fallback: Int): Int {
            if (value == null) { return fallback; }
            return value ?? 0;
        }
        fun maybe(index: Int): Optional<Int> {
            if (index % 2 == 0) { return index; }
            return null;
        }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Int? none = null;
                total += choose(none, 2) + choose(index, 0);
                Optional<Int> spelled = maybe(index);
                if (null != spelled) { total += 3; }
                index += 1;
            }
            return total;
        }
        """, 50)]
    // A record whose field is a nullable record, built with null and with a value.
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Maybe { value: Vec?, tag: Int }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                Maybe empty = Maybe(value: null, tag: 1);
                Maybe full = Maybe(value: Vec(x: index, y: 2), tag: 2);
                if (empty.value == null) { total += empty.tag; }
                if (full.value != null) { total += full.tag * 10; }
                if (full.value == empty.value) { total += 1000; }
                index += 1;
            }
            return total;
        }
        """, 40)]
    public void NullAndOptionalValuesGiveTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeAgrees(source, argument);

    [Theory]
    // The exceptions kernel's shape: a throw from a callee caught in a loop, and its code compared.
    [InlineData("""
        fun check(value: Int): Int {
            if (value % 50 == 0) { throw Error("BAD_VALUE", "value is a multiple of fifty"); }
            return value * 2;
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                try { checksum += check(index % 1000); }
                catch (error: Error) { if (error.code == "BAD_VALUE") { checksum += 9; } }
                index += 1;
            }
            return checksum;
        }
        """, 400)]
    // A runtime failure is catchable, with its own code.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int caught = 0;
            Int index = 0;
            while (index < iterations) {
                try { caught += 10 / (index % 4); }
                catch (error: Error) {
                    if (error.code == "FLET2002") { caught += 1000; }
                }
                index += 1;
            }
            return caught;
        }
        """, 30)]
    // An uncaught throw ends the call with its code.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations > 5) { throw Error("TOO_BIG", "the argument is too big"); }
            return iterations;
        }
        """, 10)]
    // A thrown String is FLET4000.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            try {
                if (iterations > 0) { throw "broken"; }
                return 0;
            }
            catch (error: Error) {
                if (error.code == "FLET4000") { return 7; }
                return 1;
            }
        }
        """, 3)]
    // A bare rethrow from an inner catch reaches the outer one, and finally runs on both paths.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> log = [];
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                try {
                    try {
                        if (index % 3 == 0) { throw Error("INNER", "inner"); }
                        total += 1;
                    }
                    catch (error: Error) {
                        total += 100;
                        throw;
                    }
                    finally { log.add(index); }
                }
                catch (error: Error) {
                    if (error.code == "INNER") { total += 10000; }
                }
                index += 1;
            }
            return total + log.length;
        }
        """, 20)]
    // A failure inside a try body whose record local is still taken apart into C variables: the handler has to
    // see the record as it was when the call failed.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun risky(value: Int): Int {
            if (value % 4 == 0) { throw Error("E", "e"); }
            return value;
        }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var p = Point(x: index, y: 1);
                try {
                    p = Point(x: risky(index), y: 2);
                    checksum += p.y;
                }
                catch (error: Error) { checksum += p.x + p.y * 100; }
                index += 1;
            }
            return checksum;
        }
        """, 30)]
    // Return from inside a try, a catch that returns, and a finally that records each call.
    [InlineData("""
        fun step(log: List<Int>, value: Int): Int {
            try {
                if (value % 2 == 0) { return value; }
                throw Error("ODD", "odd");
            }
            catch (error: Error) { return -1; }
            finally { log.add(value); }
        }
        fun kernel(iterations: Int): Int {
            List<Int> log = [];
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += step(log, index);
                index += 1;
            }
            return total * 1000 + log.length;
        }
        """, 25)]
    // An overflow inside try/finally: the finally runs, then the failure leaves the call.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> log = [];
            Int big = 9223372036854775800;
            try { big = big + iterations; }
            finally { log.add(1); }
            return big + log.length;
        }
        """, 100)]
    // A break out of a catch block, which the interpreter allows and the native stack reproduces.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int index = 0;
            while (index < iterations) {
                try {
                    if (index == 7) { throw Error("STOP", "stop"); }
                }
                catch (error: Error) { break; }
                index += 1;
            }
            return index;
        }
        """, 20)]
    public void ErrorsAndHandlersGiveTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeAgrees(source, argument);

    [Theory]
    // A break out of a try body leaves the interpreter's handler installed until the function returns, so a
    // later failure lands in a catch the program has left. Refused rather than given other semantics.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int index = 0;
            while (index < iterations) {
                try { if (index == 3) { break; } }
                catch (error: Error) { return -1; }
                index += 1;
            }
            return index;
        }
        """, "FLETC1511")]
    // An error's source file, which the native runtime does not know.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            try { return 10 / (iterations - 3); }
            catch (error: Error) {
                if (error.filePath == "x") { return 1; }
                return 2;
            }
        }
        """, "FLETC1514")]
    public void ASumTypeConstructTheBackendCannotReproduceIsRefused(string source, string code)
    {
        BytecodeModule module = CBackendTests.Compile(source);
        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.Equal(code, emitted.FailureReason!.Code);
    }

    [Theory]
    // A list bounds check that passed is reused within straight-line code on the same index local (a swap
    // checks j three times): the sort kernel's partition.
    [InlineData("""
        fun partition(values: List<Int>, low: Int, high: Int): Int {
            Int pivot = values[high];
            Int i = low;
            Int j = low;
            while (j < high) {
                if (values[j] < pivot) {
                    Int swap = values[i];
                    values[i] = values[j];
                    values[j] = swap;
                    i += 1;
                }
                j += 1;
            }
            Int last = values[i];
            values[i] = values[high];
            values[high] = last;
            return i;
        }
        fun quicksort(values: List<Int>, low: Int, high: Int): Void {
            if (low < high) {
                Int middle = partition(values, low, high);
                quicksort(values, low, middle - 1);
                quicksort(values, middle + 1, high);
            }
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int seed = 12345;
            Int index = 0;
            while (index < iterations) {
                seed = (seed * 1103515245 + 12345) % 2147483648;
                values.add(seed % 1000);
                index += 1;
            }
            quicksort(values, 0, values.length - 1);
            Int checksum = 0;
            Int position = 0;
            while (position < values.length) {
                checksum += values[position] * (position % 7 + 1);
                position += 1;
            }
            return checksum;
        }
        """, 300)]
    // The index local changes between two accesses: the second is checked again, and fails past the end.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3, 4];
            Int total = 0;
            Int i = 0;
            Int step = 0;
            while (step < 4) {
                total += values[i];
                values[i] = total;
                i += iterations;
                total += values[i];
                step += 1;
            }
            return total;
        }
        """, 1)]
    // A negative index, which counts from the end, reused as such; and a capture made before the local moved.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [5, 6, 7, 8];
            Int total = 0;
            Int k = 0 - iterations;
            Int step = 0;
            while (step < 3) {
                values[k] = values[k] + 1;
                total += values[k];
                k = k - 1;
                values[k] = values[k + 1] * 2;
                step += 1;
            }
            return total + values[0];
        }
        """, 1)]
    public void AReusedListCheckGivesTheVirtualMachinesAnswer(string source, long argument) =>
        AssertNativeAgrees(source, argument);

    [Theory]
    // Corpus programs the Error and Optional work frees, run whole: every line they print and the way they end.
    [InlineData("compilation-l446.flet")]
    [InlineData("compilation-l527.flet")]
    [InlineData("compilation-l555.flet")]
    [InlineData("compilation-l581.flet")]
    [InlineData("compilation-l602.flet")]
    [InlineData("il-compilation-l116.flet")]
    [InlineData("il-compilation-l1352.flet")]
    [InlineData("example-optional-collections.flet")]
    public void ACorpusProgramGivesTheVirtualMachinesOutputNatively(string program)
    {
        string source = File.ReadAllText(Path.Combine(CorpusPrograms.Value, program));
        AssertProgramAgrees(source, program);
    }

    [Theory]
    // An Error stored in a global and in an Any, read back, rethrown, and its code and message printed.
    [InlineData("""
        Any? kept = null;
        try { throw Error("FIRST", "the first error"); }
        catch (error: Error) { kept = error; }
        if (kept is Error) { print("kept an error"); }
        try {
            try { throw "plain text"; }
            catch (inner: Error) { throw; }
        }
        catch (outer: Error) { print(outer.code, outer.message); }
        try { Int zero = 0; print(10 / zero); }
        catch (failure: Error) { print(failure.code, failure.message); }
        """)]
    // A runtime failure whose message the interpreter writes with details: reading it is FLET9032 natively, so
    // the program is refused at run time rather than printing other words.
    [InlineData("""
        try { List<Int> values = []; print(values[2]); }
        catch (failure: Error) {
            print(failure.code);
            print(failure.message);
        }
        """)]
    public void AnErrorInADynamicSlotGivesTheVirtualMachinesOutput(string source) =>
        AssertProgramAgrees(source, "program.flet");

    private static readonly Lazy<string> CorpusPrograms = new(() =>
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            string candidate = Path.Combine(directory.FullName, "Tests", "Froglet.Corpus", "programs");
            if (Directory.Exists(candidate))
                return candidate;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Tests/Froglet.Corpus/programs was not found.");
    });

    /// <summary>
    /// A whole program on the virtual machine and natively: the same printed lines, then the same ending — `ok`,
    /// or the code of the failure that ended it — with no cell alive once the program's globals are released.
    /// </summary>
    internal static void AssertProgramAgrees(string source, string name)
    {
        StringWriter output = new();
        Hosting.FletHost host = new Hosting.FletHostBuilder()
            .AddModule(new StandardLibrary.StandardFletModule(output), exposeGlobally: true)
            .Build();
        Compilation.FletCompilationResult compilation = Compilation.FletCompilation.Create(source, name).Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        Runtime.FletExecutionResult execution = new Runtime.FletVirtualMachine(module, host).Execute();
        string expected = output.ToString().ReplaceLineEndings("\n") +
            (execution.IsSuccess ? "ok" : $"error {execution.Error?.Code}");

        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        string actual = BuildAndRunWholeProgram(compiler, emitted).ReplaceLineEndings("\n");
        // A message the native runtime cannot reproduce stops the program instead of differing from the VM.
        if (actual.EndsWith("error FLET9032", StringComparison.Ordinal))
            Assert.StartsWith(actual[..^"error FLET9032".Length], expected);
        else
            Assert.Equal(expected, actual);
    }

    private static string BuildAndRunWholeProgram(string compiler, FletCCompilationResult emitted)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-whole-program").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    fflush(stdout);
                    flet_program_release();
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    froglet_pool_drain();
                    if (status.code != NULL)
                        printf("error %s", status.code);
                    else
                        printf("ok");
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            // Bounded: a miscompiled endless loop fails the test instead of holding the test host.
            (int buildExit, _, string error) = BoundedProcess.Run(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    .. CSanitizers.For(compiler, CSanitizers.AddressAndUndefined), "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"),
                    Path.Combine(work, "main.c"), "-o", binary, "-lm"], work);
            Assert.True(buildExit == 0, $"The emitted C did not compile:{Environment.NewLine}{error}");
            (int runExit, string printed, string failure) = BoundedProcess.Run(binary, [], work);
            Assert.True(runExit == 0, $"The native binary failed:{Environment.NewLine}{failure}");
            return printed;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public void AScalarEnumIsAValueStructAndNeverACell()
    {
        BytecodeModule module = CBackendTests.Compile("""
            enum Shape { Circle(Int), Rect(Int, Int), Empty }
            fun area(shape: Shape): Int {
                return match (shape) {
                    Shape.Circle(radius) => radius,
                    Shape.Rect(width, height) => width * height,
                    Shape.Empty => 0
                };
            }
            fun kernel(iterations: Int): Int { return area(Shape.Rect(iterations, 2)); }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("typedef struct flet_enum_", emitted.Source);
        Assert.DoesNotContain("froglet_record_new", emitted.Source);
    }

    private static void AssertNativeAgrees(string source, long argument)
    {
        BytecodeModule module = CBackendTests.Compile(source);
        string expected = CBackendTests.RunOnVirtualMachine(module, argument);

        // The IL tier is held to the same answer wherever it accepts the program — except that it rethrows a
        // thrown non-Error value as itself, where the interpreter turns it into FLET4000, which is its own bug.
        if (TryRunOnIl(module, argument) is { } il)
            Assert.Equal(expected, il);

        FletCCompilationResult emitted = new FletCCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        if (CBackendTests.FindCCompiler() is not { } compiler)
            return;
        Assert.Equal(expected, CBackendTests.BuildAndRun(compiler, emitted, argument));
    }

    private static string? TryRunOnIl(BytecodeModule module, long argument)
    {
        FletIlCompilationResult compiled = new FletIlCompiler(module, CBackendTests.Host).CompileFunction("kernel");
        if (!compiled.IsSuccess)
            return null;
        try
        {
            return $"ok {compiled.Function!.Invoke(argument)}";
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            Runtime.FletValue thrown = IlDynamicOperations.GetExceptionValue(exception.InnerException);
            return thrown.Kind == Runtime.FletValueKind.Error ? $"error {thrown.AsError().Code}" : null;
        }
    }
}
