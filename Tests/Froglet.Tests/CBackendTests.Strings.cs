using Froglet.Bytecode;
using Froglet.Compilation;
using Froglet.Compilation.C;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// Strings, maps and list slices on the native backend, against the virtual machine. Same harness as the rest
/// of the class: the emitted C built under ASan and UBSan with -Werror, run, its answer and its failure code
/// compared with the interpreter's, and a cell still live at exit is a failure.
/// </summary>
/// <remarks>
/// The string cases go out of their way to leave ASCII: a native string is UTF-16 code units held one byte
/// each while they fit, two otherwise, and every operation that crosses between the two forms — an astral
/// character's two units, a lone surrogate a substring leaves, a case mapping out of Latin-1, a replacement
/// that removes the only wide unit — is where a byte-oriented implementation would silently disagree.
/// </remarks>
public sealed partial class CBackendTests
{
    [Theory]
    // Concatenation, str, interpolation, length, contains: the strings kernel's shape.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                String name = "frog" + str(index % 1000);
                String label = "${name}:${index % 7}";
                checksum += label.length;
                if (label.contains("7")) { checksum += 1; }
                index += 1;
            }
            return checksum;
        }
        """, 3000)]
    // A string grown in place, then reset: the in-place append must never be seen through another holder.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String line = "";
            String kept = "";
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                line = line + str(index % 10);
                if (index % 5 == 0) { kept = line; }
                if (line.length >= 16) {
                    checksum += line.indexOf("9") + line.length + kept.length;
                    line = "";
                }
                index += 1;
            }
            if (kept == line) { checksum += 1000; }
            return checksum + line.length + kept.length;
        }
        """, 500)]
    // Two holders of one string: appending to one leaves the other as it was.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String a = "ab" + str(iterations);
            String b = a;
            a = a + "cd";
            a = a + "ef";
            Int checksum = a.length * 100 + b.length;
            if (b == "ab" + str(iterations)) { checksum += 1; }
            if (a.endsWith("cdef")) { checksum += 2; }
            return checksum;
        }
        """, 42)]
    // Astral characters are two code units; substring can split one and leave a lone surrogate.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String s = "a😀b𐐷c";
            Int checksum = s.length;
            checksum = checksum * 10 + s.indexOf("b");
            checksum = checksum * 10 + s.indexOf("𐐷");
            String high = s.substring(1, 1);
            String low = s.substring(2, 1);
            checksum = checksum * 10 + high.length;
            checksum = checksum * 10 + s.indexOf(low);
            if (high + low == "😀") { checksum += 7; }
            if (s.contains(high)) { checksum += 100000000; }
            if (s.startsWith("a" + high)) { checksum += 200000000; }
            if (s.substring(4).startsWith("𐐷")) { checksum += 400000000; }
            return checksum + iterations;
        }
        """, 1)]
    // Invariant casing, out of ASCII: ß stays, ÿ and µ leave Latin-1 when uppercased, ı and İ keep the
    // invariant culture's rules, and Deseret is an astral pair that maps to another one.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String s = "straße ǆ ÿ µ ı İ 𐐨 Ω é Ā";
            String upper = s.toUpper();
            String lower = s.toLower();
            Int checksum = upper.length * 1000 + lower.length;
            checksum = checksum * 7 + upper.indexOf("Ÿ") + 3 * upper.indexOf("Μ") + 5 * upper.indexOf("𐐀");
            checksum = checksum * 7 + upper.indexOf("ı") + 3 * upper.indexOf("I") + 5 * upper.indexOf("Ǆ");
            checksum = checksum * 7 + lower.indexOf("i̇") + 3 * lower.indexOf("ω") + 5 * lower.indexOf("ā");
            checksum = checksum * 7 + lower.indexOf("İ") + 3 * lower.indexOf("ǆ") + 5 * lower.indexOf("𐐨");
            if (upper == "STRASSE Ǆ Ÿ Μ ı İ 𐐀 Ω É Ā") { checksum += 1; }
            if (upper == "STRAßE Ǆ Ÿ Μ ı İ 𐐀 Ω É Ā") { checksum += 2; }
            if ("ÿ".toUpper().toLower() == "ÿ") { checksum += 4; }
            if ("ABC".toLower() == "abc" && "abc".toUpper() == "ABC") { checksum += 8; }
            return checksum + iterations;
        }
        """, 1)]
    // Case changes of a string held only once, which are written where it is: unchanged, changed, and one
    // that leaves Latin-1 (ÿ uppercases to Ÿ), which must not be half-rewritten first. The strings come back
    // from a function, so they are on the heap with a count of one, and the results go into a map.
    [InlineData("""
        fun make(prefix: String, n: Int, suffix: String): String { return prefix + str(n) + suffix; }
        fun kernel(iterations: Int): Int {
            Map<Int, String> results = Map<Int, String>();
            String plain = make("AB", iterations, "");
            results[1] = plain.toUpper();
            String mixed = make("ab", iterations, "é");
            results[2] = mixed.toUpper();
            String leaving = make("ab", iterations, "ÿµ");
            results[3] = leaving.toUpper();
            String lowered = make("Ÿ", iterations, "Q");
            results[4] = lowered.toLower();
            Int checksum = 0;
            for (key in results) { checksum = checksum * 100 + results[key].length * 10 + key; }
            if (results[1] == "AB" + str(iterations)) { checksum += 1; }
            if (results[2] == "AB" + str(iterations) + "É") { checksum += 2; }
            if (results[3] == "AB" + str(iterations) + "ŸΜ") { checksum += 4; }
            if (results[4] == "ÿ" + str(iterations) + "q") { checksum += 8; }
            return checksum;
        }
        """, 7)]
    // Trim removes .NET's white space, which reaches well past ASCII; a wide string whose wide units are all
    // trimmed must compare equal to the narrow literal. (A C# string rather than a raw one: Froglet has no
    // escape for these characters, so they go into the source themselves.)
    [InlineData("fun kernel(iterations: Int): Int {\n" +
        "    String s = \"\u3000\u2028\t a b \u00A0\u0085\u2009\";\n" +
        "    String t = s.trim();\n" +
        "    Int checksum = s.length * 100 + t.length;\n" +
        "    if (t == \"a b\") { checksum += 1; }\n" +
        "    if (\"  \".trim() == \"\") { checksum += 2; }\n" +
        "    if (\"x\".trim() == \"x\") { checksum += 4; }\n" +
        "    return checksum + iterations;\n" +
        "}\n", 1)]
    // replace: every occurrence, left to right, non-overlapping; removing the only wide unit narrows.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = "aaa".replace("aa", "b").length;
            if ("aaa".replace("aa", "b") == "ba") { checksum += 10; }
            if ("aĀb".replace("Ā", "") == "ab") { checksum += 100; }
            if ("ab".replace("b", "Ā😀") == "aĀ😀") { checksum += 1000; }
            if ("abc".replace("x", "y") == "abc") { checksum += 10000; }
            checksum += "one two two".replace("two", "three").indexOf("three") * 100000;
            return checksum + iterations;
        }
        """, 1)]
    // The text kernel's members, every iteration.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String sentence = "  The quick frog jumps over the lazy toad  ";
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                String trimmed = sentence.trim();
                String word = trimmed.substring(index % 20, 5);
                String upper = word.toUpper();
                String swapped = trimmed.replace("frog", "newt");
                checksum += upper.length + swapped.indexOf("newt");
                if (trimmed.startsWith("The")) { checksum += 1; }
                if (upper.endsWith("O")) { checksum += 2; }
                if (word.isEmpty) { checksum += 1000; }
                index += 1;
            }
            return checksum;
        }
        """, 300)]
    // str of the extreme Ints, of Bools, and of strings; equality is ordinal.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int smallest = -9223372036854775807 - iterations;
            String a = str(smallest) + "|" + str(9223372036854775807) + "|" + str(0) + "|" + str(-7);
            String b = str(true) + str(false) + str("x");
            Int checksum = a.length * 100 + b.length;
            if (a == "-9223372036854775808|9223372036854775807|0|-7") { checksum += 1; }
            if (b == "truefalsex") { checksum += 2; }
            if ("é" != "e") { checksum += 4; }
            return checksum;
        }
        """, 1)]
    // A substring outside the string is the virtual machine's FLET3002, raised natively too.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String s = "hello";
            return s.substring(iterations * 3).length;
        }
        """, 2)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String s = "hello";
            return s.substring(1, iterations * 3).length;
        }
        """, 2)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String search = "";
            if (iterations == 1) { search = "l"; }
            return "hello".replace(search, "L").length;
        }
        """, 2)]
    // Strings held in Any: two of them concatenate, and length is resolved by the kind at runtime.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Any a = "ab";
            Any b = "cd" + str(iterations);
            Any c = a + b;
            Any d = iterations + 1;
            Any e = d + 2;
            if (c == "abcd" + str(iterations)) { return c.length * 100 + e; }
            return 0;
        }
        """, 5)]
    // A string through a function and back: the callee's count is handed over.
    [InlineData("""
        fun shout(text: String, times: Int): String {
            String result = text;
            Int index = 0;
            while (index < times) { result = result + "!"; index += 1; }
            return result.toUpper();
        }
        fun kernel(iterations: Int): Int {
            String loud = shout("hey" + str(iterations), iterations);
            return loud.length * 10 + loud.indexOf("!");
        }
        """, 4)]
    // Strings that stay in the frame are built on the stack. Here one is read across a branch, read again at the
    // top of the next pass before it is rebuilt, and read after the loop; another escapes into a map key and a
    // third into another local, and both of those must stay on the heap.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String last = "x";
            Map<String, Int> seen = Map<String, Int>();
            String kept = "";
            Int checksum = 0;
            Int index = 0;
            while (index < iterations) {
                checksum += last.length * 3;
                last = ("  ab" + str(index % 13) + "  ").trim();
                if (index % 2 == 0) { checksum += last.indexOf("b"); }
                String key = ("k" + str(index % 5)).toUpper();
                seen[key] = index;
                String copy = last.substring(1);
                if (index % 3 == 0) { kept = copy; }
                checksum += copy.length;
                index += 1;
            }
            return checksum + last.length + seen.length * 1000 + kept.length * 100000;
        }
        """, 40)]
    // str, interpolation and print cut a string longer than one rendering may be (16 384 characters with the
    // marker), one unit sooner when the cut would split a surrogate pair.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String plain = "a";
            while (plain.length < 20000) { plain = plain + plain; }
            String astral = "a";
            while (astral.length < 20000) { astral = astral + "😀"; }
            Int checksum = str(plain).length * 10 + str(astral).length;
            checksum = checksum * 100 + "${plain}".length % 97;
            if (str(plain).endsWith("<output-limit>")) { checksum += 1; }
            if (str("short") == "short") { checksum += 2; }
            return checksum + iterations;
        }
        """, 1)]
    // Truthiness, FletValue.IsTruthy's: an empty string and an empty map are false, a non-empty one true,
    // whether the slot is typed or the value arrives in an Any.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Int checksum = 0;
            String empty = "";
            String full = "x" + str(iterations);
            Map<Int, Int> none = Map<Int, Int>();
            Map<Int, Int> some = { 1: iterations };
            if ("") { checksum += 1; }
            if (empty) { checksum += 2; }
            if (full) { checksum += 4; }
            if (!none) { checksum += 8; }
            if (!some) { checksum += 16; }
            if (some && full) { checksum += 32; }
            Any boxed = empty;
            Any boxedMap = some;
            if (boxed) { checksum += 64; }
            if (boxedMap) { checksum += 128; }
            if (!boxed || none) { checksum += 256; }
            // -0.0 is false, as FletValue.IsTruthy compares the double with zero.
            Float zero = -0.0 * iterations;
            Any boxedZero = zero;
            if (zero) { checksum += 512; }
            if (boxedZero) { checksum += 1024; }
            if (!zero && !boxedZero) { checksum += 2048; }
            return checksum;
        }
        """, 3)]
    // Ranges of a literal that stay in the frame are views of its units: here one is a needle ending at the
    // literal's last unit (read as one word only when eight bytes follow it), one is a view of a view, and one
    // is a range of a two-byte literal holding only one-byte units, which must be narrowed, not viewed.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            String eight = "abcdefgh";
            String tail = eight.substring(6);
            Int checksum = "xxgh".indexOf(tail) * 10 + tail.length;
            String inner = eight.substring(1, 6).substring(2, 3);
            if (inner == "def") { checksum += 100; }
            String wide = "Āabc";
            String narrow = wide.substring(1);
            if (narrow == "abc") { checksum += 1000; }
            if (wide.substring(0, 1) == "Ā") { checksum += 2000; }
            String spaced = "   padded   ".trim();
            if (spaced.startsWith("pad") && spaced.endsWith("ded")) { checksum += 4000; }
            return checksum + iterations;
        }
        """, 1)]
    public void StringsGiveTheVirtualMachinesAnswerNatively(string source, long argument) =>
        AssertNativeMatchesVirtualMachine(source, argument);

    [Theory]
    // The map-int kernel's shape: containsKey, an indexed read and write, then iteration in insertion order.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> counts = Map<Int, Int>();
            Int index = 0;
            while (index < iterations) {
                Int key = (index * 7) % 1024;
                if (counts.containsKey(key)) { counts[key] = counts[key] + 1; } else { counts[key] = 1; }
                index += 1;
            }
            Int checksum = 0;
            Int position = 0;
            for (key in counts) {
                checksum += key * counts[key] + position;
                position += 1;
            }
            return checksum + counts.length;
        }
        """, 5000)]
    // String keys built by concatenation, so equal keys are different cells.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<String, Int> totals = Map<String, Int>();
            Int index = 0;
            while (index < iterations) {
                String key = "k" + str(index % 37);
                if (totals.containsKey(key)) { totals[key] = totals[key] + index % 7; } else { totals[key] = index % 7; }
                index += 1;
            }
            Int checksum = 0;
            Int position = 1;
            for (key in totals) {
                checksum += totals[key] * key.length * position;
                position += 1;
            }
            return checksum + totals.length;
        }
        """, 2000)]
    // Removal, re-insertion at the end, get with and without a fallback, remove of an absent key, clear.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = { 1: 10, 2: 20, 3: 30, 1: 11 };
            Int checksum = m.length;
            if (m.remove(2)) { checksum += 100; }
            if (!m.remove(2)) { checksum += 200; }
            m[2] = 22;
            m.set(4, 44);
            Int position = 1;
            for (key in m) {
                checksum = checksum * 3 + key * position + m[key];
                position += 1;
            }
            checksum += m.get(3, -1) + m.get(99, -1);
            if (m.get(99) == null) { checksum += 1000; }
            if (m.get(1) == 11) { checksum += 2000; }
            m.clear();
            m.clear();
            return checksum * 10 + m.length + iterations;
        }
        """, 1)]
    // String values are counted: overwritten, removed and dropped with the map, none may survive.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<String, String> names = { "a": "alpha", "b": "beta" };
            names["c"] = "gam" + "ma";
            names["a"] = names["a"] + str(iterations);
            names.remove("b");
            Int checksum = 0;
            for (key in names) { checksum = checksum * 10 + names[key].length + key.length; }
            if (names["a"] == "alpha" + str(iterations)) { checksum += 1000; }
            return checksum;
        }
        """, 3)]
    // Many removals: tombstones, compaction and the index's markers, with the order checked afterwards.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Float> m = Map<Int, Float>();
            Int index = 0;
            while (index < iterations) {
                m[index] = 0.5;
                if (index % 3 != 0) { m.remove(index - 1); }
                index += 1;
            }
            Int checksum = 0;
            Int position = 1;
            for (key in m) { checksum += key * position; position += 1; }
            return checksum * 10 + m.length;
        }
        """, 700)]
    // A missing key read with m[k] is FLET2502.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Bool> m = { 1: true };
            if (m[iterations]) { return 1; }
            return 0;
        }
        """, 2)]
    // A store during iteration is FLET2504, even one that replaces a value.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = { 1: 1, 2: 2, 3: 3 };
            Int checksum = 0;
            for (key in m) {
                checksum += key;
                if (iterations > 1 && key == 2) { m[1] = 5; }
            }
            return checksum;
        }
        """, 2)]
    // Removing an absent key does not move the version, so the loop carries on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = { 1: 1, 2: 2, 3: 3 };
            Int checksum = 0;
            for (key in m) {
                checksum += key;
                m.remove(99);
                if (iterations > 1 && key == 3) { m.remove(1); }
            }
            return checksum;
        }
        """, 2)]
    // A lookup is reused across containsKey, the read and the store only while nothing can have moved the
    // entries: here an alias removes the key, the key local is reassigned, and an insertion grows the map in
    // between, and each must look again.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = { 1: 10, 2: 20 };
            Map<Int, Int> alias = m;
            Int key = 1;
            Int checksum = 0;
            if (m.containsKey(key)) {
                checksum += m[key];
                key = 2;
                checksum += m[key] * 10;
                Int other = 100;
                while (other < 100 + iterations * 40) { m[other] = other; other += 1; }
                m[key] = m[key] + 1;
                checksum += m[key] * 100;
                alias.remove(key);
                checksum += m.get(key, -1) * 1000;
                if (iterations > 1) { checksum += m[key]; }
            }
            return checksum;
        }
        """, 1)]
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = { 1: 10, 2: 20 };
            Map<Int, Int> alias = m;
            Int key = 2;
            Int checksum = 0;
            if (m.containsKey(key)) {
                alias.remove(key);
                if (iterations > 1) { checksum += m[key]; }
                m[key] = 5;
                checksum += m[key];
            }
            return checksum + m.length;
        }
        """, 2)]
    // A remove whose answer is dropped, and the only Bool of its function.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<String, Int> m = { "a": 1, "b": 2 };
            m.remove("a");
            Map loose = { a: 1 };
            loose.remove("a");
            return m.length * 10 + loose.length + iterations;
        }
        """, 3)]
    // Lookups in a map that never had a block, and in one cleared: the index every probe stops at.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> empty = Map<Int, Int>();
            Int total = 0;
            if (!empty.containsKey(iterations)) { total += 1; }
            total += empty.get(iterations, 40);
            empty[iterations] = 2;
            empty.clear();
            if (!empty.containsKey(iterations)) { total += 100; }
            total += empty.get(iterations, 1000);
            return total + empty[iterations];
        }
        """, 3)]
    // Keys 2, 7, 34, 39 and 66 share their first slot in a map's first index: a lookup probes past the others,
    // past a removal's marker, and an Int key is matched by the key alone.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Int, Int> m = Map<Int, Int>();
            m[2] = 1;
            m[7] = 2;
            m[34] = 3;
            m[39] = 4;
            m[66] = 5;
            m.remove(7);
            m.remove(34);
            Int total = 0;
            if (!m.containsKey(7)) { total += 10; }
            if (!m.containsKey(34)) { total += 20; }
            total += m[39] * 100 + m[66] * 1000 + m[2];
            m[34] = iterations;
            m[7] = 6;
            Int order = 0;
            for (key in m) { order = order * 100 + key; }
            return total + m[34] * 10000 + m.length + order % 1000000;
        }
        """, 9)]
    public void MapsGiveTheVirtualMachinesAnswerNatively(string source, long argument) =>
        AssertNativeMatchesVirtualMachine(source, argument);

    [Theory]
    // The slices kernel's shape.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [];
            Int index = 0;
            while (index < 64) { values.add(index * 3 % 17); index += 1; }
            Int checksum = 0;
            Int pass = 0;
            while (pass < iterations) {
                Int start = pass % 16;
                List<Int> window = values[start:start + 32];
                checksum += window[0] + window[-1] + window.length;
                pass += 1;
            }
            return checksum;
        }
        """, 500)]
    // Python's rules: negative bounds, omitted parts, negative steps, clamping, an empty result.
    [InlineData("""
        fun weigh(values: List<Int>): Int {
            Int total = 0;
            Int index = 0;
            while (index < values.length) { total = total * 31 + values[index] + 1; index += 1; }
            return total * 100 + values.length;
        }
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19];
            Int checksum = weigh(values[2:5]);
            checksum = checksum * 7 + weigh(values[:3]);
            checksum = checksum * 7 + weigh(values[-3:]);
            checksum = checksum * 7 + weigh(values[::-1]);
            checksum = checksum * 7 + weigh(values[8:2:-2]);
            checksum = checksum * 7 + weigh(values[-100:100:3]);
            checksum = checksum * 7 + weigh(values[5:5]);
            checksum = checksum * 7 + weigh(values[100:-100:-4]);
            checksum = checksum * 7 + weigh(values[1::9223372036854775807]);
            return checksum % 1000000007 + iterations;
        }
        """, 1)]
    // A zero step is FLET2506.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [1, 2, 3];
            List<Int> part = values[0:3:iterations - 2];
            return part.length;
        }
        """, 2)]
    // A slice is a new list: changing it leaves the original alone.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Float> values = [1.5, 2.5, 3.5];
            List<Float> copy = values[:];
            copy.add(4.5);
            copy[0] = 9.5;
            if (values[0] == 1.5 && values.length == 3 && copy.length == 4) { return 1 + iterations; }
            return 0;
        }
        """, 1)]
    // A slice that is only indexed and measured is a view; one whose source changes before its last read, or
    // that is read after a branch, must be a copy. Both are checked against the interpreter's copy.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> values = [10, 11, 12, 13, 14, 15];
            List<Int> view = values[1:5:2];
            Int checksum = view[0] * 100 + view[-1] * 10 + view.length;
            List<Int> copy = values[1:4];
            values[1] = 99;
            checksum = checksum * 1000 + copy[0] + values[1];
            List<Int> later = values[::-1];
            if (iterations > 0) { checksum += later[0] * 7; }
            List<Int> gone = values[2:3];
            values.add(gone[0]);
            return checksum + values.length + gone.length;
        }
        """, 1)]
    public void SlicesGiveTheVirtualMachinesAnswerNatively(string source, long argument) =>
        AssertNativeMatchesVirtualMachine(source, argument);

    [Theory]
    [InlineData("strings")]
    [InlineData("string-build")]
    [InlineData("text")]
    [InlineData("map-int")]
    [InlineData("map-string")]
    [InlineData("slices")]
    public void EverySuiteKernelOfStringsMapsAndSlicesAgreesNatively(string kernel)
    {
        string path = Path.Combine(FindRepositoryRoot(), "Tools", "FrogletBenchmarks", "Suite", "Kernels", kernel + ".flet");
        AssertNativeMatchesVirtualMachine("Int iterationCount = 3;" + Environment.NewLine + File.ReadAllText(path), 2500);
    }

    [Theory]
    // Floats as .NET's "G" writes them: shortest round-trip digits, fixed up to 17 places, scientific past.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Float third = 1.0 / 3.0;
            print(0.1, 0.1 + 0.2, third, -1.5, 100.0, 2.5, -0.0 * iterations);
            print(1000000000000000.0, 10000000000000000.0, 100000000000000000.0, 123456789012345680000.0);
            print(0.0001, 0.00001, 0.00000015);
            Float big = 1.0;
            Float small = 1.0;
            Int power = 0;
            while (power < 300) { big = big * 10.0; small = small / 7.0; power += 1; }
            print(big, small, big * 1.7, small * small);
            print(str(2.0 / 7.0) + "|" + "${third * 3.0}" + "|" + str(iterations * 0.25));
            return iterations;
        }
        """, 3)]
    // Lists, records, maps, null and Any, as FletValue.ToDisplayString renders them.
    [InlineData("""
        record Point { x: Int, y: Int }
        record Segment { from: Point, to: Point }
        record Named { label: String, weight: Float }
        fun kernel(iterations: Int): Int {
            List<Int> ints = [1, 2, iterations];
            List<Float> floats = [1.5, 2.0, 0.1];
            List<Bool> flags = [true, false];
            List<Int> none = [];
            print(ints, floats, flags, none);
            Point p = Point(x: iterations, y: -2);
            Segment s = Segment(from: p, to: Point(x: 3, y: 4));
            Named n = Named(label: "frog", weight: 0.25);
            print(p, s, n);
            List<Point> points = [p, Point(x: 5, y: 6)];
            print(points);
            Map<Int, String> names = { 1: "one", 2: "two" };
            Map<String, Float> weights = { "a": 1.5, "b": 100000000000000000000.0 };
            print(names, weights);
            Any boxedList = ints;
            Any boxedPoint = p;
            Any boxedMap = names;
            Any boxedFloat = 2.5;
            print(boxedList, boxedPoint, boxedMap, boxedFloat);
            print("p is ${p}, ints are ${ints}, n is ${n}");
            return str(s).length + str(points).length;
        }
        """, 7)]
    // One rendering writes at most 16 384 characters and visits at most 4 096 values, then the marker.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            List<Int> many = [];
            Int index = 0;
            while (index < 5000) { many.add(index * iterations); index += 1; }
            String shown = str(many);
            print(shown.length, shown.endsWith("<output-limit>"));
            List<Int> wide = [];
            index = 0;
            while (index < 3000) { wide.add(1000000 + index); index += 1; }
            print(str(wide).length, str(wide).substring(16370));
            print(many);
            return shown.length;
        }
        """, 3)]
    // Maps of dynamic keys and values: the bare Map, numbers that are one key whatever their kind, records
    // compared by value, lists by identity, list values, removal, iteration and display.
    [InlineData("""
        record Point { x: Int, y: Int }
        fun kernel(iterations: Int): Int {
            Map values = { frog: 1 };
            values["frog"] = 2;
            values["toad"] = "green";
            values[3] = 1.5;
            values[3.0] = "three";
            values[true] = iterations;
            print(values, values.length, values[3], values.get(99, "none"));
            Map<Point, Int> grid = Map<Point, Int>();
            grid[Point(x: 1, y: 2)] = 10;
            grid[Point(x: 1, y: 2)] = grid[Point(x: 1, y: 2)] + iterations;
            grid[Point(x: 2, y: 1)] = 5;
            print(grid, grid.containsKey(Point(x: 2, y: 1)), grid.containsKey(Point(x: 9, y: 9)));
            List<Int> a = [1, 2];
            List<Int> b = [1, 2];
            Map<List<Int>, String> byList = Map<List<Int>, String>();
            byList[a] = "a";
            byList[b] = "b";
            print(byList.length, byList[a], byList[b], byList.containsKey([1, 2]));
            Map<Int, List<Int>> lists = { 1: [1], 2: [2, 2] };
            lists[3] = [3, 3, 3];
            lists.remove(1);
            Int total = 0;
            for (key in lists) { total += key * lists[key].length; }
            print(lists, total);
            values.remove("toad");
            Int keys = 0;
            for (key in values) { keys += 1; }
            return keys * 100 + total;
        }
        """, 4)]
    public void DisplayIsWhatTheVirtualMachineWrites(string source, long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        BytecodeModule module = Compile(source);
        FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        output.GetStringBuilder().Clear();
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(argument)]);
        Assert.True(call.IsSuccess, call.Error?.ToString());

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string native = BuildAndRun(compiler, emitted, argument);
        Assert.Equal(output.ToString().ReplaceLineEndings("\n") + $"ok {call.Value.AsInteger()}",
            native.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void FloatsDisplayAsDotNetWritesThem()
    {
        if (FindCCompiler() is not { } compiler)
            return;
        // Every power of two, and random doubles: the runtime's formatter against double.ToString("G").
        Random random = new(20261121);
        List<double> values = [];
        for (int exponent = -1074; exponent <= 1023; exponent++)
        {
            values.Add(Math.ScaleB(1.0, exponent));
            values.Add(-Math.ScaleB(1.0, exponent));
        }
        for (int sample = 0; sample < 20000; sample++)
            values.Add(BitConverter.Int64BitsToDouble(random.NextInt64()));
        values.AddRange([0.0, -0.0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, double.Epsilon,
            double.MaxValue, 1e15, 1e16, 1e17, 0.0001, 0.00001, 56210138090652800.0]);

        string expected = string.Join("\n", values.Select(value =>
            value.ToString("G", System.Globalization.CultureInfo.InvariantCulture)));
        string program = """
            #include "froglet-rt.h"
            #include <stdio.h>
            int main(void) {
                static const uint64_t bits[] = { BITS };
                for (size_t index = 0; index < sizeof bits / sizeof bits[0]; index++) {
                    double value;
                    memcpy(&value, &bits[index], sizeof value);
                    char text[32];
                    int length = froglet_format_f64(value, text);
                    if (index > 0) fputc('\n', stdout);
                    fwrite(text, 1, (size_t)length, stdout);
                }
                return 0;
            }
            """.Replace("BITS", string.Join(", ", values.Select(value =>
                $"0x{BitConverter.DoubleToInt64Bits(value):x16}ull")), StringComparison.Ordinal);
        Assert.Equal(expected, RunRuntimeProgram(compiler, program));
    }

    /// <summary>A host module whose two functions have C implementations declared in CNativeFunctions.</summary>
    private sealed class TableNativesModule : IFletModule
    {
        public FletModuleInfo Info { get; } = new("tablenatives", new Version(1, 0, 0), FletApiVersion.V1);

        public void Register(FletModuleBuilder module)
        {
            module.NativeFunction("halve", 1, 1, Halve, realTimeSafe: true, mayAllocate: false,
                functionInterface: new FletNativeFunctionInterface("Halves an even Int.", "Int",
                    [new FletNativeParameterInfo("value", "Int", false, "An even Int.")]));
            module.NativeFunction("shout", 1, 1, Shout, realTimeSafe: false, mayAllocate: true,
                functionInterface: new FletNativeFunctionInterface("Adds an exclamation mark.", "String",
                    [new FletNativeParameterInfo("text", "String", false, "Text.")]));
        }

        private static FletCallResult Halve(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            arguments[0].AsInteger() % 2 != 0
                ? FletCallResult.Failure("FLET3002", "halve expects an even Int.")
                : FletCallResult.Success(FletValue.FromInteger(arguments[0].AsInteger() / 2));

        private static FletCallResult Shout(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
            FletCallResult.Success(FletValue.FromString(arguments[0].AsString() + "!"));
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void AHostFunctionWithACImplementationInTheTableIsCalledDirectly(long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;
        CNativeFunctions.Register("tablenatives.halve", 1, new CNativeFunctions.Native(
            [Froglet.Compilation.Il.IlValueType.FromDynamic("Int")],
            Froglet.Compilation.Il.IlValueType.FromDynamic("Int"), "flet_test_halve", TakesStatus: true,
            Definition: """
                static inline int64_t flet_test_halve(int64_t value, FrogletStatus *status) {
                    if (value % 2 != 0) {
                        froglet_fail(status, "FLET3002", "halve expects an even Int.");
                        return 0;
                    }
                    return value / 2;
                }
                """));
        CNativeFunctions.Register("tablenatives.shout", 1, new CNativeFunctions.Native(
            [Froglet.Compilation.Il.IlValueType.String], Froglet.Compilation.Il.IlValueType.String,
            "flet_test_shout", TakesStatus: true, Definition: """
                static inline FrogletValue flet_test_shout(FrogletValue text, FrogletStatus *status) {
                    static struct { FrogletString header; uint8_t units[8]; } mark =
                        { { FROGLET_TEXT_IMMORTAL, 0, 1, mark.units, 8, 0, 0, 1, 0 }, { '!' } };
                    return froglet_text_concat(text, froglet_from_text(&mark.header), NULL, status);
                }
                """));
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
            .AddModule(new TableNativesModule(), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create("""
            fun kernel(iterations: Int): Int {
                String loud = shout("frog" + str(iterations));
                return halve(iterations * 2) * 100 + loud.length * 10 + halve(iterations) * 1000;
            }
            var unused = kernel(2);
            """, "natives.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(argument)]);
        string expected = call.IsSuccess ? $"ok {call.Value.AsInteger()}" : $"error {call.Error?.Code}";

        FletCCompilationResult emitted = new FletCCompiler(module, host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal(expected, BuildAndRun(compiler, emitted, argument));
    }

    [Fact]
    public void PrintWritesWhatTheVirtualMachineWrites()
    {
        if (FindCCompiler() is not { } compiler)
            return;
        const string source = """
            fun kernel(iterations: Int): Int {
                if (iterations > 1) {
                    print("héllo", iterations, true, "😀" + str(-iterations));
                    String long = "ab";
                    while (long.length < 17000) { long = long + long; }
                    print(long.substring(0, 5), long);
                    print();
                    print("a" + "b");
                }
                return iterations;
            }
            """;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        BytecodeModule module = Compile(source);
        FletVirtualMachine machine = new(module, host);
        Assert.True(machine.Execute().IsSuccess);
        FletExecutionResult call = machine.InvokeFunction("kernel", [FletValue.FromInteger(3)]);
        Assert.True(call.IsSuccess);

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string native = BuildAndRun(compiler, emitted, 3);
        Assert.Equal(output.ToString().ReplaceLineEndings("\n") + "ok 3", native.ReplaceLineEndings("\n"));
    }

    [Theory]
    // A bare Map held by a global: a whole program keeps its globals as dynamic values, and reads it back as
    // the Map it was declared.
    [InlineData("""
        Map values = { frog: 1 };
        print(values);
        values["toad"] = "green";
        values[3] = 4.5;
        print(values, values["frog"]);
        fun grow(): Int {
            values[true] = "yes";
            return values.length;
        }
        Int result = grow() * 10 + values.length;
        print(values);
        """)]
    [InlineData("""
        Map values = { frog: 1 };
        values.remove("frog");
        Int result = values.length;
        print(values);
        """)]
    public void AProgramsGlobalBareMapGivesTheVirtualMachinesAnswer(string source)
    {
        if (FindCCompiler() is not { } compiler)
            return;
        StringWriter output = new();
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .Build();
        FletCompilationResult compilation = FletCompilation.Create(source, "program.flet").Compile(host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        BytecodeModule module = compilation.Module!;
        FletVirtualMachine machine = new(module, host);
        FletExecutionResult execution = machine.Execute();
        Assert.True(execution.IsSuccess, execution.Error?.ToString());
        Assert.True(machine.TryGetGlobal("result", out FletValue result));

        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileProgram();
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        string native = BuildAndRunProgram(compiler, emitted, module.GlobalNames.ToList().IndexOf("result"));
        Assert.Equal(output.ToString().ReplaceLineEndings("\n") + $"ok {result.AsInteger()}",
            native.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ATypedMapReadAsABareMapIsRefused()
    {
        // The virtual machine accepts any map as a Map; natively a Map<Int, Int> stores its entries as scalars,
        // so reading it as a map of dynamic values would be wrong, and the program is refused.
        FletCompilationResult compilation = FletCompilation.Create("""
            Map<Int, Int> typed = {1: 2};
            Map values = typed;
            Int result = values.length;
            """, "program.flet").Compile(Host);
        Assert.True(compilation.IsSuccess, string.Join(Environment.NewLine, compilation.Diagnostics));
        FletCCompilationResult emitted = new FletCCompiler(compilation.Module!, Host).CompileProgram();
        Assert.False(emitted.IsSuccess);
        Assert.Equal("FLETC1512", emitted.FailureReason!.Code);
    }

    [Theory]
    // A map key the runtime does not hold: a Float key may be an Int the program stored, which the virtual
    // machine keeps as an Integer and a typed read would fail on.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map<Float, Int> m = Map<Float, Int>();
            m[1.5] = iterations;
            return m.length;
        }
        """, "kernel", "FLETC1501")]
    // A map stored in a map of dynamic values: the one way a map could reach itself, which counts cannot free.
    [InlineData("""
        fun kernel(iterations: Int): Int {
            Map m = { a: 1 };
            Map inner = { b: 2 };
            m["inner"] = inner;
            return m.length + iterations;
        }
        """, "kernel", "FLETC1512")]
    // A String crossing the entry point: the host passes and receives C scalars there.
    [InlineData("""
        fun measure(text: String): Int { return text.length; }
        fun kernel(iterations: Int): Int { return measure("abc") + iterations; }
        """, "measure", "FLETC1501")]
    public void WhatTheNativeRuntimeCannotGetExactlyRightIsRefused(string source, string entry, string code)
    {
        BytecodeModule module = Compile(source);
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction(entry);
        Assert.False(emitted.IsSuccess);
        Assert.Equal(code, emitted.FailureReason!.Code);
    }

    [Fact]
    public void TrimRemovesExactlyWhatDotNetCallsWhiteSpace()
    {
        if (FindCCompiler() is not { } compiler)
            return;
        // Every one of the 65 536 code units through the runtime's predicate, against char.IsWhiteSpace.
        string expected = string.Join(",", Enumerable.Range(0, 65536).Where(unit => char.IsWhiteSpace((char)unit)));
        string actual = RunRuntimeProgram(compiler, """
            #include "froglet-rt.h"
            #include <stdio.h>
            int main(void) {
                int first = 1;
                for (int unit = 0; unit < 65536; unit++) {
                    if (!froglet_is_white_space((uint16_t)unit)) continue;
                    printf(first ? "%d" : ",%d", unit);
                    first = 0;
                }
                return 0;
            }
            """);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void InvariantCasingIsOneCodePointForOneOfTheSameLength()
    {
        // What the native tables rest on, checked against this .NET: every mapped code point keeps its UTF-16
        // length and plane, and mapping a string is mapping each of its code points, lone surrogates untouched.
        Assert.NotNull(CTextCasing.Mappings(upper: true));
        Assert.NotNull(CTextCasing.Mappings(upper: false));
        Random random = new(20261121);
        for (int sample = 0; sample < 2000; sample++)
        {
            char[] units = new char[random.Next(1, 12)];
            for (int index = 0; index < units.Length; index++)
                units[index] = (char)random.Next(0, 0x10000);
            string text = new(units);
            Assert.Equal(text.ToUpperInvariant(), MapByCodePoint(text, upper: true));
            Assert.Equal(text.ToLowerInvariant(), MapByCodePoint(text, upper: false));
        }
    }

    private static string MapByCodePoint(string text, bool upper)
    {
        System.Text.StringBuilder result = new();
        for (int index = 0; index < text.Length; index++)
        {
            if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
            {
                string pair = text.Substring(index, 2);
                result.Append(upper ? pair.ToUpperInvariant() : pair.ToLowerInvariant());
                index++;
                continue;
            }
            if (char.IsSurrogate(text[index]))
            {
                result.Append(text[index]);
                continue;
            }
            result.Append(upper ? char.ToUpperInvariant(text[index]) : char.ToLowerInvariant(text[index]));
        }
        return result.ToString();
    }

    private static void AssertNativeMatchesVirtualMachine(string source, long argument)
    {
        if (FindCCompiler() is not { } compiler)
            return;

        BytecodeModule module = Compile(source);
        string expected = RunOnVirtualMachine(module, argument);

        // With the host: `str` and `print` are host functions, which the typed lowering resolves through it.
        FletCCompilationResult emitted = new FletCCompiler(module, Host).CompileFunction("kernel");
        Assert.True(emitted.IsSuccess, emitted.FailureReason?.ToString());
        Assert.Equal(expected, BuildAndRun(compiler, emitted, argument));
    }

    private static string RunRuntimeProgram(string compiler, string program)
    {
        string work = Directory.CreateTempSubdirectory("froglet-c-runtime").FullName;
        try
        {
            File.WriteAllText(Path.Combine(work, "froglet-rt.h"), FletCCompiler.RuntimeHeaderSource);
            File.WriteAllText(Path.Combine(work, "froglet-rt.c"), FletCCompiler.RuntimeSource);
            File.WriteAllText(Path.Combine(work, "main.c"), program);
            string binary = Path.Combine(work, "program");
            (int exitCode, string _, string error) = Execute(compiler,
                ["-std=c11", "-Wall", "-Wextra", "-Werror", "-O1", "-I", work, Path.Combine(work, "main.c"),
                    Path.Combine(work, "froglet-rt.c"), "-o", binary, "-lm"], work);
            Assert.True(exitCode == 0, error);
            return Execute(binary, [], work).Output.Trim();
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

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FrogEngine.sln")))
                return directory.FullName;
        }
        throw new InvalidOperationException("The repository root was not found above the test assembly.");
    }
}
