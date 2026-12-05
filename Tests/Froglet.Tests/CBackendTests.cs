using System.Diagnostics;
using System.Reflection;
using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Compilation.Il;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The native backend, tested the only way that means anything: the emitted C is compiled by a real C
/// compiler, the binary is run, and its answer is compared with the virtual machine's.
/// </summary>
/// <remarks>
/// <para>
/// Asserting on the emitted text would test the emitter against itself. What has to hold is that a Froglet
/// program gives the same answer natively as it does interpreted, which only running it can establish — and
/// the same answer includes the same failure: a native binary that overflowed silently where the interpreter
/// reports FLET2003 would pass a test that only compared successful results.
/// </para>
/// <para>
/// These tests need a C compiler on the machine. When there is none they are skipped rather than failed,
/// because a missing clang says nothing about the backend; <see cref="TheEmitterItselfNeedsNoCCompiler"/>
/// keeps a share of the coverage on a machine without one.
/// </para>
/// </remarks>
public sealed partial class CBackendTests
{
    // The standard library is there because List's members — add, length, removeAt — come from it. The
    // output it would print to goes nowhere: these tests compare results and failure codes, not output.
    internal static readonly FletHost Host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .Build();

    [Theory]
    // Arithmetic, a loop and a comparison: the shape every other case is built on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += (index * 3 + 7) % 1000;
                index += 1;
            }
            return checksum;
        }
        """, 1000)]
    // A call chain, so the emitter is shown to agree across a function boundary and not only inside one.
    [InlineData("""
        fun triple(value: Int): Int { return value * 3; }
        fun shift(value: Int): Int { return triple(value) - 1; }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += shift(index);
                index += 1;
            }
            return total;
        }
        """, 500)]
    // Integer overflow. The virtual machine evaluates `checked` and reports FLET2003; C would wrap, or
    // rather is entitled to do anything at all, so this case is the whole reason the runtime has helpers.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = 9223372036854775807;
            return value + iterations;
        }
        """, 1)]
    // Division by zero, which is an error in Froglet rather than an infinity or a trap.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            return 10 / (iterations - 3);
        }
        """, 3)]
    // Negation of the most negative integer: the one signed division-adjacent case C leaves undefined.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = -9223372036854775807 - iterations;
            return -value;
        }
        """, 1)]
    // Subtraction and multiplication overflow too, mid-loop with a list held, so the failing branch the
    // checked operation jumps from releases what the function owns on the way out.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> seen = [];
            Int value = 3037000000;
            Int index = 0;
            while (index < iterations) {
                seen.add(value);
                value = value + 100;
                Int square = value * value;
                index += 1;
            }
            return seen.length;
        }
        """, 10)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int value = -9223372036854775800;
            Int index = 0;
            while (index < iterations) { value = value - 3; index += 1; }
            return value;
        }
        """, 4)]
    // Division and remainder by literals. A positive or negative literal other than 0 and -1 cannot fail and
    // compiles to the C operator, truncating toward zero like .NET; -1 keeps the runtime helper, where
    // MIN / -1 and MIN % -1 both overflow (FLET2003, as .NET's checked long arithmetic throws); a literal 0
    // still fails.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int low = -9223372036854775807 - 1;
            Int total = 0;
            Int index = -iterations;
            while (index < iterations) {
                total += index / 8 + index % 8 + index / -3 + index % -3 + (index * 7) % 1000;
                index += 1;
            }
            total += 5 % -1 + low / 2 + low % 7;
            return total;
        }
        """, 50)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int low = -9223372036854775807 - iterations;
            return low / -1;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int low = -9223372036854775807 - iterations;
            return low % -1;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            return iterations % 0;
        }
        """, 1)]
    // Branching both ways, so a label that is jumped over is emitted as well as one jumped to.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            if (iterations > 10) {
                return iterations * 2;
            }
            return iterations - 2;
        }
        """, 4)]
    // Records, which is where the native port's gain lives: a cell with a reference count, no object
    // header, and no collector. Built and dropped many times over, so a miscounted reference shows up as a
    // leak or a double free rather than staying hidden behind one correct answer.
    [InlineData("""
        record Box { value: Int, tag: Int }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var box = Box(value: index % 97, tag: index % 7);
                var moved = box with { value: box.value + 1 };
                checksum += box.value + moved.value + moved.tag;
                index += 1;
            }
            return checksum;
        }
        """, 500)]
    // A record holding records: releasing the outer one must release what it held, and the field contract
    // is nominal, so the inner definition has to be declared in the unit too.
    [InlineData("""
        record Point { x: Int, y: Int }
        record Segment { from: Point, to: Point }
        fun kernel(iterations: Int): Int {
            var a = Point(x: iterations, y: iterations * 2);
            var b = Point(x: iterations * 3, y: iterations * 4);
            var segment = Segment(from: a, to: b);
            return segment.from.x + segment.to.y;
        }
        """, 7)]
    // Equality on records is structural, and two records with identical fields are still different types.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var a = Point(x: iterations, y: 2);
            var b = Point(x: iterations, y: 2);
            if (a == b) { return 1; }
            return 0;
        }
        """, 5)]
    // A record crossing a function boundary: the callee hands over the count it no longer holds.
    [InlineData("""
        record Pair { a: Int, b: Int }
        fun build(seed: Int): Pair { return Pair(a: seed, b: seed + 1); }
        fun kernel(iterations: Int): Int {
            var p = build(iterations);
            return p.a * 100 + p.b;
        }
        """, 4)]
    // Failing inside a record's field: the epilogue still runs, so the partly built record is released and
    // the error is the virtual machine's own FLET2003 rather than a wrapped integer.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            var h = Holder(value: 9223372036854775807);
            return h.value + iterations;
        }
        """, 1)]
    // A record mixing a Float and an Int field, so the dynamic arithmetic and comparison paths — where the
    // virtual machine promotes to double — are exercised rather than the typed ones.
    [InlineData("""
        record Mixed { ratio: Float, count: Int }
        fun kernel(iterations: Int): Int {
            var m = Mixed(ratio: 2.5, count: iterations);
            if (m.ratio > 2.0) { return m.count * 2; }
            return m.count;
        }
        """, 6)]
    // Escape cases for virtual records, which is where taking a record apart into its fields could go wrong.
    // A record alive across the loop's back edge: it has to be a real cell there, every iteration.
    [InlineData("""
        record Acc { total: Int, count: Int }
        fun kernel(iterations: Int): Int {
            var acc = Acc(total: 0, count: 0);
            Int index = 0;
            while (index < iterations) {
                acc = acc with { total: acc.total + index, count: acc.count + 1 };
                index += 1;
            }
            return acc.total * 1000 + acc.count;
        }
        """, 200)]
    // A record changed on one branch only and read after the join, so both paths must agree on it.
    [InlineData("""
        record P { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var p = P(x: iterations, y: 2);
            if (iterations > 3) { p = p with { x: 100 }; }
            return p.x + p.y;
        }
        """, 7)]
    [InlineData("""
        record P { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var p = P(x: iterations, y: 2);
            if (iterations > 3) { p = p with { x: 100 }; }
            return p.x + p.y;
        }
        """, 1)]
    // A virtual passed to a function escapes there, and only there.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun measure(p: Point): Int { return p.x * 10 + p.y; }
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += measure(Point(x: index, y: 1));
                index += 1;
            }
            return total;
        }
        """, 50)]
    // A record built before the loop and only read inside it: materialised once, at the loop's edge.
    [InlineData("""
        record Step { size: Int, bias: Int }
        fun kernel(iterations: Int): Int {
            var step = Step(size: 3, bias: 1);
            Int total = 0;
            Int index = 0;
            while (index < iterations) {
                total += step.size * index + step.bias;
                index += 1;
            }
            return total;
        }
        """, 100)]
    // A dynamic value of the wrong kind reaching a typed field fails with the interpreter's own code.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            Any candidate = 1.5;
            var holder = Holder(value: candidate);
            return holder.value;
        }
        """, 1)]
    // And one of the right kind is accepted through the same path.
    [InlineData("""
        record Holder { value: Int }
        fun kernel(iterations: Int): Int {
            Any candidate = iterations * 2;
            var holder = Holder(value: candidate);
            return holder.value;
        }
        """, 21)]
    // Records carried across a label as join variables. Two locals carried at the same label that share
    // field variables: copying one join variable before reading the other's source would hand it a value
    // already overwritten, which is why each edge reads every source before writing any destination.
    [InlineData("""
        record P { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            var a = P(x: 1, y: 2);
            var b = a;
            Int index = 0;
            while (index < iterations) {
                b = a;
                a = a with { x: a.x + b.y, y: b.x };
                index += 1;
            }
            return a.x * 1000 + a.y * 10 + b.x;
        }
        """, 20)]
    // A carried record that becomes a real cell on one path — read back out of a record that holds it. The
    // optimistic assumption must be noticed as wrong there and withdrawn, not trusted.
    [InlineData("""
        record P { x: Int, y: Int }
        record Pair { first: P, second: P }
        fun kernel(iterations: Int): Int {
            var p = P(x: 0, y: 1);
            Int index = 0;
            while (index < iterations) {
                if (index % 3 == 0) {
                    var pair = Pair(first: p, second: p with { x: p.x + 1 });
                    p = pair.second;
                } else {
                    p = p with { y: p.y + p.x };
                }
                index += 1;
            }
            return p.x * 1000 + p.y;
        }
        """, 30)]
    // Records by value across calls: a parameter that escapes inside the callee, a record returned from a
    // real cell, and recursion with a record going in and out of every level.
    [InlineData("""
        record P { x: Int, y: Int }
        record Pair { first: P, second: P }
        fun wrap(p: P): Pair { return Pair(first: p, second: p with { y: p.y * 2 }); }
        fun pick(pair: Pair): P { return pair.second; }
        fun bump(p: P, n: Int): P {
            if (n == 0) { return p; }
            return bump(p with { x: p.x + n }, n - 1);
        }
        fun kernel(iterations: Int): Int {
            var p = bump(P(x: 0, y: iterations), 10);
            var q = pick(wrap(p));
            return q.x * 1000 + q.y;
        }
        """, 7)]
    // A by-value record failing inside the callee: the error crosses the call with the interpreter's code.
    [InlineData("""
        record P { x: Int, y: Int }
        fun grow(p: P): P { return p with { x: p.x * 9223372036854775807 }; }
        fun kernel(iterations: Int): Int {
            var p = grow(P(x: iterations, y: 1));
            return p.x;
        }
        """, 2)]
    // Lists, stored by element type. A mix of everything: an empty literal typed by its declaration, add,
    // indexed assignment, a list of records read by index, length, and iteration over both kinds.
    [InlineData("""
        record Particle { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            values.add(iterations % 7);
            values[0] = 5;
            List<Particle> particles = [Particle(x: 1, y: 2)];
            particles.add(Particle(x: iterations, y: 4));
            Int total = values[0] + particles[1].x + values.length;
            for (value in values) { total += value; }
            for (p in particles) { total += p.y; }
            return total;
        }
        """, 9)]
    // Growing far past the inline capacity, so the array moves out of the cell and is freed separately.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2];
            Int index = 0;
            while (index < iterations) { values.add(index * 3 % 11); index += 1; }
            Int total = 0;
            for (value in values) { total += value; }
            return total * 1000 + values.length;
        }
        """, 1000)]
    // A list changed while it is being iterated is the interpreter's FLET2504, not a read of the new array.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            Int total = 0;
            for (value in values) {
                total += value;
                if (value == 2) { values.add(iterations); }
            }
            return total;
        }
        """, 4)]
    // Negative indices count from the end; one past either end is FLET2501.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            return values[-1] + values[-3] + values[iterations];
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            return values[iterations];
        }
        """, 3)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            return values[0 - iterations];
        }
        """, 4)]
    // removeAt hands back what it removed and answers FLET3002 out of bounds; indexOf, contains and clear.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30, 40];
            Int removed = values.removeAt(iterations);
            Int found = values.indexOf(30);
            Int total = removed * 1000 + found * 100 + values.length;
            if (values.contains(99)) { total += 7; }
            values.clear();
            return total + values.length;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20];
            Int removed = values.removeAt(iterations);
            return removed;
        }
        """, 5)]
    // A compound assignment through an index, which reads and writes through the same reference.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            Int index = 0;
            while (index < values.length) {
                values[index] += iterations * index;
                index += 1;
            }
            return values[0] * 10000 + values[1] * 100 + values[2];
        }
        """, 3)]
    // A list passed into a function, filled there, and handed back: shared, not copied.
    [InlineData("""
        fun fill(values: List<Int>, count: Int): List<Int> {
            Int index = 0;
            while (index < count) { values.add(index * index); index += 1; }
            return values;
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            List<Int> same = fill(values, iterations);
            Int total = 0;
            for (value in values) { total += value; }
            return total * 10 + same.length;
        }
        """, 12)]
    // Records in a list updated in place through an index: the array of structs a vertex buffer is.
    [InlineData("""
        record Particle { x: Int, velocity: Int }
        fun kernel(iterations: Int): Int {
            List<Particle> particles = [];
            Int index = 0;
            while (index < 50) { particles.add(Particle(x: index, velocity: index % 7 - 3)); index += 1; }
            Int step = 0;
            while (step < iterations) {
                Int i = 0;
                while (i < particles.length) {
                    var p = particles[i];
                    particles[i] = p with { x: p.x + p.velocity };
                    i += 1;
                }
                step += 1;
            }
            Int checksum = 0;
            for (p in particles) { checksum += p.x; }
            return checksum;
        }
        """, 20)]
    // A local lent to the stack and then overwritten before the loan is read: the old list must outlive the
    // assignment that drops it, exactly as it does in the virtual machine.
    [InlineData("""
        fun pick(first: List<Int>, second: List<Int>): Int { return first[0] * 100 + second[0]; }
        fun kernel(iterations: Int): Int {
            List<Int> a = [iterations, 2];
            List<Int> b = [7];
            return pick(a, a = b);
        }
        """, 4)]
    // The same with an index reference: the list the reference captured is dropped by its own right-hand side.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            List<Int> kept = values;
            List<Int> other = [40, 50];
            values[0] = (values = other).length + iterations;
            return kept[0] * 100 + values[0];
        }
        """, 5)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            List<Int> other = [40, 50];
            values[0] = (values = other).length + iterations;
            return values[0];
        }
        """, 5)]
    // A loan read twice, then overwritten: the second read takes the list, a later push at the same depth
    // drops it, and a new list of the same size could reuse the cell while the first loan is still unread.
    [InlineData("""
        fun pick(first: List<Int>, second: Int): Int { return first[0] * 100 + second; }
        fun kernel(iterations: Int): Int {
            List<Int> a = [iterations, 2];
            List<Int> b = [7];
            return pick(a, a.length + (a = b).length + [9, 9].length + [8, 8][0]);
        }
        """, 4)]
    [InlineData("""
        fun pick(first: List<Int>, second: Int, third: Int): Int { return first[0] * 10000 + second * 100 + third; }
        fun kernel(iterations: Int): Int {
            List<Int> a = [iterations, 2];
            List<Int> b = [7];
            return pick(a, a.length, (a = b).length + [9, 9].length + [8, 8][0]);
        }
        """, 4)]
    // The loan's owner taken by a second read, then dropped when a call result lands in the same owning slot,
    // and its cell reused by the next list of the same size before the loan is read.
    [InlineData("""
        fun same(count: Int, values: List<Int>): List<Int> { return values; }
        fun pick(first: List<Int>, second: List<Int>): Int {
            List<Int> fresh = [5, 5];
            return first[0] * 10000 + second[0] * 100 + fresh[0];
        }
        fun kernel(iterations: Int): Int {
            List<Int> a = [iterations, 2];
            List<Int> b = [7];
            return pick(a, same(a.length, a = b));
        }
        """, 4)]
    // A lent list held by an index reference whose right-hand side makes the lending local let go of it:
    // first by a read that takes it, then by an assignment. The write still lands in the old list.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            List<Int> kept = values;
            List<Int> other = [40, 50];
            values[0] = values.length + (values = other).length + iterations;
            return kept[0] * 100 + values[0] + values.length;
        }
        """, 4)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            List<Int> other = [40, 50];
            values[0] = values.length + (values = other).length + [9, 9, 9].length + iterations;
            return values[0] + values.length;
        }
        """, 4)]
    // A calm loop's element writes bump the version once, when it is left: by its condition, by a break, or
    // by a return — and an iteration over the same list still sees the change at its next step (FLET2504).
    // The module also runs kernel(1) when it initialises, so each case writes only for larger arguments.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            Int total = 0;
            for (value in values) {
                total += value;
                Int i = 0;
                while (i < iterations - 1) {
                    values[0] = i;
                    i += 1;
                }
            }
            return total;
        }
        """, 3)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [5, 6, 7];
            Int total = 0;
            for (value in values) {
                total += value;
                Int i = 0;
                while (true) {
                    if (iterations > 1) {
                        values[1] = 9;
                    }
                    if (i >= iterations) {
                        break;
                    }
                    i += 1;
                }
            }
            return total;
        }
        """, 3)]
    [InlineData("""
        fun bump(values: List<Int>, count: Int): Int {
            Int i = 0;
            while (i < values.length) {
                if (count > 1) {
                    values[i] = values[i] + 1;
                }
                if (i == count) {
                    return i;
                }
                i += 1;
            }
            return -1;
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3, 4];
            Int total = 0;
            for (value in values) { total += value + bump(values, iterations); }
            return total;
        }
        """, 2)]
    [InlineData("""
        fun bump(values: List<Int>, count: Int): Int {
            Int i = 0;
            while (i < values.length) {
                values[i] = values[i] + count;
                i += 1;
            }
            return values[0];
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3, 4];
            Int first = bump(values, iterations);
            Int total = 0;
            for (value in values) { total += value; }
            return total * 100 + first;
        }
        """, 3)]
    // Bounds checked against the count a calm loop holds in a register: negative indices still count from the
    // end, and one past either end is still FLET2501, for reads and for writes.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            Int total = 0;
            Int i = 0;
            while (i < iterations) {
                total += values[0 - i - 1];
                i += 1;
            }
            return total;
        }
        """, 3)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            Int total = 0;
            Int i = 0;
            while (i < iterations) {
                total += values[0 - i - 1];
                i += 1;
            }
            return total;
        }
        """, 4)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            Int i = 0;
            while (i < iterations) {
                values[i] = values[i] * 2;
                i += 1;
            }
            return values[0] + values[1] + values[2];
        }
        """, 3)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 20, 30];
            Int i = 0;
            while (i < iterations) {
                values[i] = values[i] * 2;
                i += 1;
            }
            return values[0] + values[1] + values[2];
        }
        """, 4)]
    // An append loop keeps its list's header in registers: the count and version are written back when it
    // is left normally, by a return inside it, and by a failure inside it (an overflow after some appends).
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int index = 0;
            while (index < iterations) {
                values.add(index * 3);
                index += 1;
            }
            Int total = 0;
            for (value in values) { total += value; }
            return total * 1000 + values.length;
        }
        """, 300)]
    [InlineData("""
        fun fill(values: List<Int>, count: Int): Int {
            Int index = 0;
            while (true) {
                values.add(index);
                if (index == count) {
                    return index;
                }
                index += 1;
            }
            return -1;
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [7];
            Int last = fill(values, iterations);
            return values.length * 1000 + values[values.length - 1] * 10 + last;
        }
        """, 37)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int index = 0;
            Int big = 9223372036854775800;
            while (index < 20) {
                values.add(index);
                big = big + (iterations - 1);
                index += 1;
            }
            return values.length;
        }
        """, 3)]
    // Range loops with a step: positive, negative, a step that does not divide the range, a break and a
    // continue, and a step computed at runtime that is zero (FLET2505). kernel(1) runs at initialisation.
    [InlineData("""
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
        """, 500)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int total = 0;
            for (i in 20..0 step -3) {
                total = total * 3 + i;
            }
            for (k in 0..iterations step 4) {
                total += k;
            }
            return total;
        }
        """, 17)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int total = 0;
            for (i in 0..10 step iterations - 3) {
                total += i;
            }
            return total;
        }
        """, 3)]
    // Records holding records, held inline as structs: the suite's nested kernel, equality through nested
    // fields (NaN equal to NaN, as the interpreter has it), three levels with narrow fields, a list of them,
    // and an Any rejected by an inline field's contract. (A null literal is still refused natively.)
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Body { position: Vec, velocity: Vec, mass: Int }

        fun advance(body: Body): Body {
            var position = body.position;
            return body with { position: Vec(x: position.x + body.velocity.x, y: position.y + body.velocity.y) };
        }

        fun kernel(iterations: Int): Int {
            var body = Body(position: Vec(x: 0, y: 0), velocity: Vec(x: 3, y: -2), mass: 5);
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                body = advance(body);
                if (body.position.x > 1000) {
                    body = body with { velocity: Vec(x: -3, y: body.velocity.y) };
                }
                if (body.position.x < 0) {
                    body = body with { velocity: Vec(x: 3, y: body.velocity.y) };
                }
                if (body.position.y < -1000) {
                    body = body with { velocity: Vec(x: body.velocity.x, y: 2) };
                }
                if (body.position.y > 0) {
                    body = body with { velocity: Vec(x: body.velocity.x, y: -2) };
                }
                checksum += body.position.x + body.mass;
                index += 1;
            }
            return checksum + body.position.y;
        }
        """, 2000)]
    [InlineData("""
        record Vec { x: Float, y: Float }
        record Pair { a: Vec, b: Vec }
        fun kernel(iterations: Int): Int {
            Float nan = 0.0 / 0.0;
            var p = Pair(a: Vec(x: nan, y: 1.0), b: Vec(x: 2.0, y: 0.0 - 0.0));
            var q = Pair(a: Vec(x: nan, y: 1.0), b: Vec(x: 2.0, y: 0.0));
            Int total = 0;
            if (p == q) { total += 1; }
            if (p.a == q.a) { total += 10; }
            if (p != Pair(a: Vec(x: 1.0, y: 1.0), b: p.b)) { total += 100; }
            return total + iterations;
        }
        """, 3)]
    [InlineData("""
        record Flags { active: Bool, weight: Float }
        record Inner { flags: Flags, count: Int }
        record Outer { inner: Inner, label: Int, other: Inner }
        fun bump(o: Outer): Outer {
            return o with { inner: o.inner with { count: o.inner.count + o.label, flags: Flags(active: !o.inner.flags.active, weight: o.inner.flags.weight * 2.0) } };
        }
        fun kernel(iterations: Int): Int {
            var o = Outer(inner: Inner(flags: Flags(active: true, weight: 0.5), count: 1), label: 3, other: Inner(flags: Flags(active: false, weight: 1.0), count: 7));
            Int index = 0;
            while (index < iterations) {
                o = bump(o);
                index += 1;
            }
            Int lit = if (o.inner.flags.active) 1 else 0;
            return o.inner.count * 1000 + lit * 100 + o.other.count + (if (o.inner.flags.weight > 100.0) 10 else 0);
        }
        """, 9)]
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Body { position: Vec, velocity: Vec }
        fun kernel(iterations: Int): Int {
            List<Body> bodies = [];
            Int index = 0;
            while (index < 20) {
                bodies.add(Body(position: Vec(x: index, y: 0), velocity: Vec(x: index % 3 - 1, y: 1)));
                index += 1;
            }
            Int step = 0;
            while (step < iterations) {
                Int i = 0;
                while (i < bodies.length) {
                    var b = bodies[i];
                    bodies[i] = b with { position: Vec(x: b.position.x + b.velocity.x, y: b.position.y + b.velocity.y) };
                    i += 1;
                }
                step += 1;
            }
            Int checksum = 0;
            for (b in bodies) { checksum += b.position.x * 100 + b.position.y; }
            return checksum;
        }
        """, 6)]
    [InlineData("""
        record Vec { x: Int, y: Int }
        record Body { position: Vec, mass: Int }
        fun kernel(iterations: Int): Int {
            Any wrong = Vec(x: 1, y: 2);
            if (iterations > 1) {
                wrong = 7;
            }
            var body = Body(position: wrong, mass: 3);
            return body.mass + body.position.x;
        }
        """, 2)]
    // Equality through exact-width fields, flat and inline: an Int32 or a Float32 field compares as the
    // interpreter compares it.
    [InlineData("""
        record Small { a: Int32, b: Float32, c: UInt8 }
        record Holder { small: Small, tag: Int }
        fun kernel(iterations: Int): Int {
            var x = Holder(small: Small(a: 7, b: 1.5, c: 200), tag: iterations);
            var y = Holder(small: Small(a: 7, b: 1.5, c: 200), tag: iterations);
            var z = Holder(small: Small(a: 8, b: 1.5, c: 200), tag: iterations);
            Int total = 0;
            if (x == y) { total += 1; }
            if (x != z) { total += 10; }
            if (x.small == y.small) { total += 100; }
            return total + x.small.c;
        }
        """, 3)]
    // A list literal read back only by constant indices and its length is never built: its elements are
    // variables. Negative indices count from the end; a list of records reads its fields; an unread element
    // is fine; and a list that escapes — passed on, written, iterated — is still a real list.
    [InlineData("""
        record Box { value: Int, tag: Int }
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                var box = Box(value: index % 97, tag: index % 7);
                var moved = box with { value: box.value + 1 };
                List<Int> items = [box.value, moved.value, box.tag];
                checksum += items[0] + items[1] + items[2] + items[-1] * items.length;
                index += 1;
            }
            return checksum;
        }
        """, 300)]
    [InlineData("""
        record Vec { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            List<Vec> corners = [Vec(x: 0, y: iterations), Vec(x: iterations, y: 1), Vec(x: 2, y: 2)];
            return corners[1].x * 100 + corners[0].y + corners[-1].x;
        }
        """, 7)]
    [InlineData("""
        fun total(values: List<Int>): Int {
            Int sum = 0;
            for (value in values) { sum += value; }
            return sum;
        }
        fun kernel(iterations: Int): Int {
            List<Int> kept = [iterations, 2, 3];
            List<Int> passed = [4, iterations, 6];
            List<Int> written = [7, 8, 9];
            written[0] = iterations;
            return kept[0] + kept[2] + total(passed) * 100 + written[0] * 10000;
        }
        """, 5)]
    // Exact-width arithmetic is done in 64 bits, as the interpreter does it, and narrowed with its check
    // only where a value meets a width: the suite's widths kernel, an intermediate that leaves the narrow
    // range but comes back into it, a store that does not fit (FLET2005), and truthiness on every kind.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int32 accumulator = 0;
            UInt8 small = 0;
            UInt16 medium = 0;
            UInt32 large = 0;
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                small = (small + 7) % 251;
                medium = (medium + small * 3) % 65000;
                large = (large + medium) % 4000000000;
                accumulator = accumulator + medium - 32000;
                if (accumulator > 1000000 || accumulator < -1000000) {
                    checksum += accumulator;
                    accumulator = 0;
                }
                index += 1;
            }
            return checksum + accumulator + small + medium + large;
        }
        """, 20000)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            UInt8 a = 200;
            UInt8 b = 100;
            UInt8 c = (a * b) % 251;
            UInt8 d = 0;
            if (iterations > 2) {
                d = a + b;
            }
            return c + d;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            UInt8 a = 200;
            UInt8 b = 100;
            UInt8 d = 0;
            if (iterations > 2) {
                d = a + b;
            }
            return d;
        }
        """, 3)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int total = 0;
            Float zero = 0.0;
            Float negativeZero = 0.0 - 0.0;
            List<Int> empty = [];
            List<Int> full = [iterations];
            if (iterations) { total += 1; }
            if (!zero) { total += 10; }
            if (negativeZero) { total += 100; }
            if (!empty) { total += 1000; }
            if (full && iterations > 0 || zero) { total += 10000; }
            return total;
        }
        """, 4)]
    public void ANativeBinaryGivesTheSameAnswerAsTheVirtualMachine(string source, long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;

        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());

        string actual = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(expected, actual);
    }

    // An exact width is a contract, not an arithmetic type: the virtual machine holds every integer in 64 bits
    // and every float in 64, so a value outside Int32 or Float32 is only ever found out where it meets the
    // declared type, and fails that contract. Each backend must say so with the contract's code — FLET2005, or
    // FLET2006 for a return — and keep FLET2003 for arithmetic overflow; a checked CLR conversion would
    // report FLET2003 for all of them. The last column says whether the native backend emits the program.
    [Theory]
    // An Int argument too large for an Int32 parameter, and one that fits.
    [InlineData("""
        fun take(value: Int32): Int { return value; }
        fun kernel(iterations: Int): Int { return take(iterations); }
        """, 3000000000L, "error FLET2005", true)]
    [InlineData("""
        fun take(value: Int32): Int { return value; }
        fun kernel(iterations: Int): Int { return take(iterations); }
        """, -2147483648L, "ok -2147483648", true)]
    // A Float beyond Float32's range handed to a Float32 parameter. Only the second call overflows float.
    [InlineData("""
        fun take(value: Float32): Int { return 1; }
        fun kernel(iterations: Int): Int {
            Float big = 100000000000000000000.0;
            Float value = big;
            if (iterations > 1) { value = big * big; }
            return take(value);
        }
        """, 2L, "error FLET2005", true)]
    // A typed Int8 local, declared and then assigned.
    [InlineData("""
        fun kernel(iterations: Int): Int { Int8 small = iterations; return small; }
        """, 300L, "error FLET2005", true)]
    [InlineData("""
        fun kernel(iterations: Int): Int { Int8 small = 0; small = iterations; return small; }
        """, -129L, "error FLET2005", true)]
    // A negative Int into an unsigned parameter, and an unsigned value too large for a signed one.
    [InlineData("""
        fun take(value: UInt8): Int { return value; }
        fun kernel(iterations: Int): Int { return take(iterations); }
        """, -1L, "error FLET2005", true)]
    [InlineData("""
        fun take(value: Int32): Int { return value; }
        fun kernel(iterations: Int): Int {
            UInt32 word = 4294967295;
            if (iterations > 1) { return take(word); }
            return 0;
        }
        """, 2L, "error FLET2005", true)]
    // The same contracts on a dynamic value, which the native backend does not hold as a typed one.
    [InlineData("""
        fun take(value: Int32): Int { return value; }
        fun kernel(iterations: Int): Int { Any boxed = iterations; return take(boxed); }
        """, 3000000000L, "error FLET2005", false)]
    [InlineData("""
        fun kernel(iterations: Int): Int { Any boxed = iterations; Int8 small = boxed; return small; }
        """, 300L, "error FLET2005", false)]
    // A return value is checked once the frame is gone: FLET2006, which the function's own handler cannot
    // catch. (The native backend reports a return narrowing as FLET2005 for now, and emits no try at all.)
    [InlineData("""
        fun narrow(value: Int): Int32 { return value; }
        fun kernel(iterations: Int): Int { return narrow(iterations); }
        """, 3000000000L, "error FLET2006", false)]
    [InlineData("""
        fun narrow(value: Int): Int32 {
            try { return value; }
            catch (error: Error) { return 7; }
        }
        fun kernel(iterations: Int): Int { return narrow(iterations); }
        """, 3000000000L, "error FLET2006", false)]
    // Arithmetic overflow keeps its own code.
    [InlineData("""
        fun kernel(iterations: Int): Int { Int value = 9223372036854775807; return value + iterations; }
        """, 1L, "error FLET2003", true)]
    public void AValueOutsideAnExactWidthFailsTheSameContractOnEveryBackend(
        string source, long argument, string expected, bool native)
    {
        BytecodeModule module = Compile(source);
        Assert.Equal(expected, RunOnVirtualMachine(module, argument));
        Assert.Equal(expected, RunOnIl(module, argument));

        if (!native || FindCCompiler() is not { } compiler)
            return;
        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal(expected, BuildAndRun(compiler, emitted, argument));
    }

    // Whole programs: top-level code, globals read and written by functions, a global that holds a list and
    // one that holds a record, a function reading a global before its initialiser has run (null, as in the
    // virtual machine), and a failure in top-level code.
    [Theory]
    [InlineData("""
        Int scale = 3;
        Int counter = 0;
        fun bump(by: Int): Int {
            counter = counter + by * scale;
            return counter;
        }
        Int first = bump(2);
        Int result = bump(first) + counter;
        """, "result")]
    [InlineData("""
        List<Int> values = [1, 2, 3];
        fun grow(count: Int): Int {
            Int index = 0;
            while (index < count) {
                values.add(index * index);
                index += 1;
            }
            return values.length;
        }
        Int grown = grow(5);
        Int result = grown * 100 + values[7];
        """, "result")]
    [InlineData("""
        record Vec { x: Int, y: Int }
        Vec origin = Vec(x: 4, y: 5);
        fun shifted(by: Int): Vec {
            return origin with { x: origin.x + by };
        }
        Vec moved = shifted(10);
        Int result = moved.x * 100 + moved.y;
        """, "result")]
    [InlineData("""
        Int total = 0;
        Int index = 0;
        while (index < 1000) {
            total = total + index % 7;
            index = index + 1;
        }
        Int result = total;
        """, "result")]
    [InlineData("""
        Int big = 9223372036854775807;
        Int result = big + 1;
        """, "result")]
    [InlineData("""
        fun early(): Int {
            return late + 1;
        }
        Int first = early();
        Int late = 5;
        Int result = first;
        """, "result")]
    // A boxed Error held where the native objects lot and the sum types lot meet: in a record field and in a
    // global, replaced and dropped, so its cell is released through every merged path.
    [InlineData("""
        record Report { failure: Any, tag: Int }
        Int result = 0;
        Any last = 0;
        Int index = 0;
        while (index < 5) {
            try { throw Error("E" + str(index), "failure number " + str(index)); }
            catch (error: Error) {
                var report = Report(failure: error, tag: index);
                last = report.failure;
                result = result + report.tag;
            }
            index = index + 1;
        }
        last = 7;
        result = result * 100 + 1;
        """, "result")]
    public void ANativeProgramGivesTheSameGlobalsAsTheVirtualMachine(string source, string global)
    {
        if (FindCCompiler() is not { } compiler)
            return;

        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;

        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult execution = machine.Execute();
        string expected = !execution.IsSuccess
            ? $"error {execution.Error?.Code}"
            : machine.TryGetGlobal(global, out FletValue value) ? $"ok {value.AsInteger()}" : "missing";

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        int globalIndex = module.GlobalNames.ToList().IndexOf(global);
        Assert.True(globalIndex >= 0);
        string actual = BuildAndRunProgram(compiler, emitted, globalIndex);
        Assert.Equal(expected, actual);
    }

    private static string BuildAndRunProgram(string compiler, FletCCompilationResult emitted, int globalIndex)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-program").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "program.c"), emitted.Source!);
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                void {{emitted.EntryPointName}}(FrogletStatus *);
                FrogletValue flet_program_global(int32_t);
                void flet_program_release(void);
                int main(void) {
                    FrogletStatus status = FROGLET_OK;
                    {{emitted.EntryPointName}}(&status);
                    char text[64];
                    if (status.code != NULL)
                        snprintf(text, sizeof text, "error %s", status.code);
                    else
                        snprintf(text, sizeof text, "ok %lld", (long long)froglet_as_i64(flet_program_global({{globalIndex}})));
                    flet_program_release();
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    froglet_pool_drain();
                    printf("%s", text);
                    return 0;
                }
                """);
            string binary = Path.Combine(work, "program");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "program.c"), Path.Combine(work, "froglet-rt.c"),
                    Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");
            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); }
            catch (IOException) { }
        }
    }

    [Fact]
    public void TheEmitterItselfNeedsNoCCompiler()
    {
        // Worth its own case: it keeps the emitter covered on a machine with no C compiler, and it pins the
        // two properties the generated unit must have to be compilable at all.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): Int { return iterations + 1; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("#include \"froglet-rt.h\"", emitted.Source);
        Assert.Contains(emitted.EntryPointName!, emitted.Source);
        Assert.Contains("FROGLET_RT_H", FletCCompiler.RuntimeHeaderSource);
        Assert.Contains("froglet_runtime_version", FletCCompiler.RuntimeSource);
    }

    [Fact]
    public void ARecordsDefinitionIsEmittedAsStaticDataAndItsAddressIsItsIdentity()
    {
        // Pinned because it is the property nominal typing rests on natively: two records with identical
        // fields are different types because they are different addresses, which is what comparing
        // FletRecordDefinition by reference means interpreted.
        BytecodeModule module = Compile("""
            record Point { x: Int }
            record Other { x: Int }
            fun read(point: Point): Int { return point.x; }
            fun kernel(iterations: Int): Int {
                var a = Point(x: iterations);
                var b = Other(x: iterations);
                return read(a) + b.x;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Contains("FrogletRecordDef flet_record_0", emitted.Source);
        Assert.Contains("FrogletRecordDef flet_record_1", emitted.Source);
        Assert.Contains("\"Point\"", emitted.Source);
        Assert.Contains("\"Other\"", emitted.Source);

        // Between emitted functions a record crosses by value, and a virtual's definition is known when the
        // program is compiled, so this program needs no runtime receiver check anywhere.
        Assert.DoesNotContain("froglet_is_record_of", emitted.Source);

        // The entry point is the exception: its record comes from the host, as a real cell the backend did
        // not build, so it is checked against the definition it must belong to — exactly as the virtual
        // machine checks it.
        FletCCompilationResult entry = new FletCCompiler(module).CompileFunction("read");
        Assert.True(entry.IsSuccess, entry.FailureReason?.ToString());
        Assert.Contains("froglet_is_record_of", entry.Source);
    }

    [Fact]
    public void ARecordThatNeverEscapesIsNeverAllocated()
    {
        // The largest single gain in the native backend, and the property that makes it legal: a Froglet
        // record is immutable and has no identity a program can observe, so taking it apart into its fields
        // is indistinguishable from keeping it whole. Checked on the text, so it holds without a C compiler.
        BytecodeModule module = Compile("""
            record Box { value: Int, tag: Int }
            fun kernel(iterations: Int): Int {
                Int checksum = 0;
                Int index = 0;
                while (index < iterations) {
                    var box = Box(value: index % 97, tag: index % 7);
                    var moved = box with { value: box.value + 1 };
                    checksum += box.value + moved.value + moved.tag;
                    index += 1;
                }
                return checksum;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.DoesNotContain("froglet_record_new", emitted.Source);
        Assert.DoesNotContain("froglet_record_copy", emitted.Source);
    }

    [Fact]
    public void AnAnyTypedParameterIsRefusedWhileAnAnyValueInsideAFunctionIsNot()
    {
        // The boundary rule, worth a test because it is a judgement rather than a limitation. Inside a
        // function the backend accepted, the only values that exist are ones its own code produced, so an
        // Any slot is safe. A parameter is different: the value comes from code the backend did not emit
        // and could be a string, which the native runtime has no representation for.
        BytecodeModule boundary = Compile("""
            fun kernel(value: Any): Int { return 1; }
            """);
        FletCCompilationResult refused = new FletCCompiler(boundary).CompileFunction("kernel");
        Assert.False(refused.IsSuccess);
        Assert.Equal("FLETC1501", refused.FailureReason!.Code);

        // Reading a record field yields a dynamic value and adding to it leaves the lowering with `Any`,
        // which is accepted — the same program would otherwise be unreachable for the backend entirely.
        BytecodeModule inside = Compile("""
            record Holder { value: Int }
            fun kernel(iterations: Int): Int {
                var h = Holder(value: iterations);
                return h.value + 1;
            }
            """);
        FletCCompilationResult accepted = new FletCCompiler(inside).CompileFunction("kernel");
        Assert.True(accepted.IsSuccess, accepted.FailureReason?.ToString());
    }

    [Fact]
    public void TheCellPoolReusesCellsKeepsThemClearAndItsCapIsABound()
    {
        // The pool is what takes the record kernel from 39.5 ms to 27.1 ms, and it is also the part most
        // able to fail quietly: a cell handed back with a stale field would keep a reference alive, and a
        // pool without a cap would hold a program's peak for ever. Tested at the C level, because none of
        // this is visible from a Froglet program — only from the counters and the addresses.
        if (FindCCompiler() is not { } compiler)
            return;

        string work = Directory.CreateTempSubdirectory("froglet-c-pool").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "pool.c"), """
                #include "froglet-rt.h"
                #include <stdio.h>

                static const FrogletFieldCheck two_fields[] = {
                    { FROGLET_CHECK_ANY, 0, true, NULL },
                    { FROGLET_CHECK_ANY, 0, true, NULL },
                };
                static const FrogletRecordDef two = { "Two", 2, two_fields, 0, NULL };
                static const FrogletFieldCheck no_fields[] = { { FROGLET_CHECK_ANY, 0, true, NULL } };
                static const FrogletRecordDef none = { "None", 0, no_fields, 0, NULL };

                int main(void) {
                    FrogletStatus status = FROGLET_OK;

                    FrogletValue first = froglet_record_new(&two, &status);
                    void *address = first.payload.reference;
                    froglet_release(&first);
                    FrogletValue second = froglet_record_new(&two, &status);
                    printf("reused=%d ", second.payload.reference == address);
                    printf("bytes=%llu ", (unsigned long long)froglet_allocated_bytes);

                    FrogletRecord *cell = froglet_as_record(second);
                    printf("clear=%d ", cell->fields[0].kind == FROGLET_NULL &&
                        cell->fields[1].kind == FROGLET_NULL);
                    froglet_release(&second);

                    /* A zero-field record pools as well, which is why the free link lives in the
                       definition slot: there is no field zero to hide it in. */
                    FrogletValue empty = froglet_record_new(&none, &status);
                    void *empty_address = empty.payload.reference;
                    froglet_release(&empty);
                    FrogletValue again = froglet_record_new(&none, &status);
                    printf("empty_pools=%d ", again.payload.reference == empty_address);
                    froglet_release(&again);

                    enum { BURST = FROGLET_POOL_CAPACITY + 64 };
                    FrogletValue burst[BURST];
                    for (int i = 0; i < BURST; i++) burst[i] = froglet_record_new(&two, &status);
                    for (int i = 0; i < BURST; i++) froglet_release(&burst[i]);
                    /* Keyed by size now, not by field count: a typed cell and a uniform one of the same
                       arity are different sizes and are not interchangeable. */
                    int32_t pool_class = froglet_pool_class(froglet_cell_size(&two));
                    printf("capped=%d ", froglet_pool_depth[pool_class] == FROGLET_POOL_CAPACITY);
                    printf("live=%llu ", (unsigned long long)froglet_live_cells);

                    froglet_pool_drain();
                    printf("drained=%d ", froglet_pool_depth[pool_class] == 0);
                    printf("failed=%d", froglet_failed(&status));
                    return 0;
                }
                """);

            string binary = Path.Combine(work, "pool");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "pool.c"), Path.Combine(work, "froglet-rt.c"),
                    "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The pool test did not compile:{Environment.NewLine}{build.error}");

            (int exitCode, string output, string error) run = Execute(binary, [], work);
            Assert.True(run.exitCode == 0, $"The pool test failed:{Environment.NewLine}{run.error}");

            // One cell asked of the system, reused, handed back clear; a zero-field record pools too; the
            // cap holds; nothing stays live; and draining gives it all back.
            Assert.Equal(
                "reused=1 bytes=48 clear=1 empty_pools=1 capped=1 live=0 drained=1 failed=0",
                run.output.Trim());
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    [Fact]
    public void AStateAdvancedByAFunctionInALoopIsNeverAllocated()
    {
        // The game-loop shape: a record carried around a loop and through a call on every iteration. It
        // crosses the call as a value struct and the loop's back edge as join variables, so nothing in the
        // unit allocates — which is how the step kernel goes from 6.8 ms to 0.41 ms.
        BytecodeModule module = Compile("""
            record State { position: Int, velocity: Int, steps: Int }
            fun step(state: State): State {
                var next = state with { position: state.position + state.velocity, steps: state.steps + 1 };
                if (next.position > 1000) { return next with { velocity: -1 }; }
                if (next.position < 0) { return next with { velocity: 1 }; }
                return next;
            }
            fun kernel(iterations: Int): Int {
                var state = State(position: 0, velocity: 1, steps: 0);
                Int index = 0;
                while (index < iterations) {
                    state = step(state);
                    index += 1;
                }
                return state.position * 1000000 + state.steps;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.DoesNotContain("froglet_record_new", emitted.Source);
        Assert.DoesNotContain("froglet_record_copy", emitted.Source);
        Assert.Contains("_value", emitted.Source);
    }

    [Fact]
    public void AFunctionTheBackendCannotEmitIsRefusedWithACodeRatherThanEmittedWrong()
    {
        // The backend's subset is scalars. A refusal has to name what it could not do, because the next
        // piece of work is chosen from these codes — and because a backend that silently emitted something
        // for a string would be worse than one that declines.
        BytecodeModule module = Compile("""
            fun kernel(iterations: Int): String { return "value"; }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
        Assert.StartsWith("FLETC15", emitted.FailureReason!.Code);
    }

    [Fact]
    public void ACallerWhoseCalleeCannotBeEmittedIsRefusedToo()
    {
        // Not an arbitrary restriction: a function split between native code and the interpreter would need
        // both to agree on the representation of every live value at the boundary. The callee returns a bare
        // Set, the gradual form, which the native runtime holds no layout for: its collections store elements by
        // their declared type (it used to be a String, until strings arrived, then a Set<Int>, until collections).
        BytecodeModule module = Compile("""
            fun label(): Set { return Set(); }
            fun kernel(iterations: Int): Int {
                var values = label();
                return iterations;
            }
            """);

        FletCCompilationResult emitted = new FletCCompiler(module).CompileFunction("kernel");
        Assert.False(emitted.IsSuccess);
        Assert.NotNull(emitted.FailureReason);
    }

    internal static BytecodeModule Compile(string source)
    {
        FletCompilationResult compilation = FletCompilation
            // `var` rather than a written type, so the epilogue holds whatever the kernel under test returns.
            .Create($"{source}{Environment.NewLine}var unused = kernel(1);", "backend.flet")
            .Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        return compilation.Module!;
    }

    internal static string RunOnVirtualMachine(BytecodeModule module, long argument)
    {
        FletVirtualMachine machine = new(module, Host);
        FletExecutionResult initialization = machine.Execute();
        if (!initialization.IsSuccess)
            return $"error {initialization.Error?.Code}";

        FletExecutionResult call = machine.InvokeFunction("kernel", new[] { FletValue.FromInteger(argument) });
        return call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}";
    }

    /// <summary>Runs <c>kernel</c> as typed IL, rendered in the virtual machine's two shapes.</summary>
    internal static string RunOnIl(BytecodeModule module, long argument)
    {
        FletIlCompilationResult compiled = new FletIlCompiler(module, Host).CompileFunction("kernel");
        Assert.True(compiled.IsSuccess, compiled.FailureReason);
        try
        {
            return $"ok {compiled.Function!.Invoke(argument)}";
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            return $"error {IlDynamicOperations.GetExceptionValue(exception.InnerException).AsError().Code}";
        }
    }

    internal static string BuildAndRun(string compiler, FletCCompilationResult emitted, long argument)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-backend").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "kernel.c"), emitted.Source!);

            // The harness prints the same two shapes the virtual machine's result is rendered as, so the
            // comparison is a string equality and not a mapping that could itself be wrong.
            //
            // It also reports a leak before anything else, because a reference-counting mistake shows up as
            // a surviving cell rather than as a wrong answer: every record a function built must be gone by
            // the time it returns, and a result that happens to be right while a cell survives is still a
            // bug. The count is exact for this allocator, which a platform leak checker may not even offer
            // — LeakSanitizer does not exist on arm64 macOS.
            File.WriteAllText(Path.Combine(work, "main.c"), $$"""
                #include "froglet-rt.h"
                #include <stdio.h>
                #include <stdlib.h>
                int64_t {{emitted.EntryPointName}}(int64_t, FrogletStatus *);
                int main(int argc, char **argv) {
                    (void)argc;
                    FrogletStatus status = FROGLET_OK;
                    int64_t result = {{emitted.EntryPointName}}(atoll(argv[1]), &status);
                    if (froglet_live_cells != 0) {
                        printf("leaked %llu", (unsigned long long)froglet_live_cells);
                        return 0;
                    }
                    /* The pool holds cells that are free but still allocated, so it is drained before
                       exit: anything left after that is a genuine leak rather than a cell waiting to be
                       reused, which is the distinction a platform leak checker could not make for us. */
                    froglet_pool_drain();
                    if (status.code != NULL) {
                        printf("error %s", status.code);
                        return 0;
                    }
                    printf("ok %lld", (long long)result);
                    return 0;
                }
                """);

            // -Werror on purpose: generated C that warns is generated C that is about to be wrong, and a
            // warning here is a defect in the emitter rather than noise to tolerate. The sanitizers catch
            // what a result comparison cannot — a double free or a use after free from a miscounted
            // reference — and the allocation counters make the leak check possible.
            string binary = Path.Combine(work, "kernel");
            (int exitCode, string output, string error) build = Execute(
                compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-g",
                    "-fsanitize=address,undefined", "-DFROGLET_TRACK_ALLOCATIONS", "-I", work,
                    Path.Combine(work, "kernel.c"), Path.Combine(work, "froglet-rt.c"),
                    Path.Combine(work, "main.c"), "-o", binary, "-lm"],
                work);
            Assert.True(build.exitCode == 0, $"The emitted C did not compile:{Environment.NewLine}{build.error}");

            (int exitCode, string output, string error) run = Execute(binary, [argument.ToString()], work);
            Assert.True(run.exitCode == 0, $"The native binary failed:{Environment.NewLine}{run.error}");
            return run.output.Trim();
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temporary directory is not a test failure.
            }
        }
    }

    private static (int ExitCode, string Output, string Error) Execute(
        string file, string[] arguments, string workingDirectory)
    {
        ProcessStartInfo info = new(file)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        using Process process = Process.Start(info)
            ?? throw new InvalidOperationException($"'{file}' could not be started.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output, error);
    }

    internal static string? FindCCompiler()
    {
        foreach (string candidate in (string[])["clang", "gcc", "cc"])
        {
            try
            {
                if (Execute(candidate, ["--version"], Path.GetTempPath()).ExitCode == 0)
                    return candidate;
            }
            catch (Exception exception) when (
                exception is System.ComponentModel.Win32Exception or InvalidOperationException
                    or FileNotFoundException)
            {
                // Not installed, or not executable here; try the next one.
            }
        }

        return null;
    }
}
