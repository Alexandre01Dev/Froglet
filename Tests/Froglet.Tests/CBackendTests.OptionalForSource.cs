using Xunit;

namespace Froglet.Tests;

/// <summary>
/// <c>for (item in x?)</c> compiled natively, held to the virtual machine's answer as the other loop programs are. The
/// lowering adds no instruction, so the C backend sees an ordinary iteration behind a null test; inside the body the
/// source is the loop's own copy, a T where the variable declares a T?, which is what lets a map's index and methods
/// be emitted.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    [InlineData("""
        enum Key { WORLD, FROG }
        fun show(greetings: Map<Key, String>?) {
            for (key in greetings?) { print(greetings[key]); }
            for (_, value in greetings?) { print(value); }
            for (key, value in greetings?) { print(key == Key.WORLD, value, greetings.length); }
            print("end");
        }
        show(null);
        Map<Key, String> filled = {};
        filled[Key.FROG] = "frog";
        filled[Key.WORLD] = "world";
        show(filled);
        Map<Key, String> empty = {};
        show(empty);
        """)]
    [InlineData("""
        fun total(xs: List<Int>?): Int {
            var sum = 0;
            for (x in xs?) {
                if (x == 1) { continue; }
                if (x == 9) { break; }
                sum += x * xs.length;
            }
            return sum;
        }
        List<Int> none = [];
        print(total([1, 2, 3, 9, 4]), total(none), total(null));
        fun cells(rows: List<Int>?, columns: List<Int>?) {
            for (row in rows?) {
                for (column in columns?) { print(row * 10 + column); }
            }
        }
        cells([1, 2], [3, 4]);
        cells(null, [3]);
        cells([1], null);
        """)]
    [InlineData("""
        fun sets(items: Set<Int>?, queue: Deque<Int>?) {
            for (item in items?) { print(item); }
            for (entry in queue?) { print(entry); }
            print("done");
        }
        Set<Int> unique = Set<Int>();
        unique.add(5);
        unique.add(6);
        Deque<Int> line = Deque<Int>();
        line.pushBack(9);
        line.pushFront(8);
        sets(unique, line);
        sets(null, null);
        """)]
    [InlineData("""
        fun some(): List<Int>? { print("some"); return [1, 2]; }
        fun nothing(): List<Int>? { print("nothing"); return null; }
        fun body(xs: List<Int>?, r: Result<Int, String>): Result<Int, String> {
            for (x in xs?) {
                var value = r?;
                print(x + value);
            }
            return Ok(1);
        }
        for (x in some()?) { print(x); }
        for (x in nothing()?) { print(x); }
        print(str(body([1, 2], Ok(10))), str(body([1], Err("stopped"))), str(body(null, Err("unused"))));
        """)]
    public void AnOptionalForSourceGivesTheVirtualMachinesAnswerNatively(string source) => AssertProgramMatches(source);

    [Fact]
    public void TheOptionalForSourceCorpusProgramRunsNatively() =>
        AssertProgramMatches(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Tests", "Froglet.Corpus",
            "programs", "for-optional-source.flet")));
}
