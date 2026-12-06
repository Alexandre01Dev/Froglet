using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A <c>List&lt;T&gt;?</c> after a null test keeps its declared type in the bytecode: its members are emitted as a
/// list's, behind a null check, as indexing it already was.
/// </summary>
public sealed partial class CBackendTests
{
    [Theory]
    // A method and both properties on a parameter tested against null, in either branch shape.
    [InlineData("""
        fun grow(found: List<Int>?): Int {
            if (found == null) {
                return -1;
            }
            found.add(4);
            return found.length * 10 + found.last;
        }
        List<Int> empty = [];
        print(grow([1, 2]), grow(null), grow(empty));
        """)]
    // What a map lookup gives: appended to when present, made when absent (FletMap's buckets in Tools/FletVm).
    [InlineData("""
        fun file(buckets: Map<String, List<Int>>, count: Int) {
            for (position in 0..count) {
                String hash = str(position % 3);
                List<Int>? found = buckets.get(hash);
                if (found == null) {
                    List<Int> positions = [position];
                    buckets.set(hash, positions);
                } else {
                    found.add(position);
                }
            }
        }
        Map<String, List<Int>> buckets = {};
        file(buckets, 7);
        print(buckets);
        """)]
    // An indexed assignment, plain and compound, into a nullable field tested against null.
    [InlineData("""
        class Frame {
            var cells: List<Int>?;
            init(cells: List<Int>?) {
                this.cells = cells;
            }
        }
        fun bump(frame: Frame, slot: Int): Int {
            List<Int>? cells = frame.cells;
            if (cells == null) {
                return -1;
            }
            cells[slot] = cells[slot] + 5;
            cells[0] += 1;
            return cells[slot];
        }
        fun show(frame: Frame): String {
            List<Int>? cells = frame.cells;
            if (cells == null) {
                return "none";
            }
            return str(cells);
        }
        var frame = Frame([1, 2, 3]);
        print(bump(frame, 2), bump(Frame(null), 0), show(frame));
        """)]
    public void AMemberOfANullableListTestedAgainstNullRunsAsOnTheVirtualMachine(string source) =>
        AssertProgramMatches(source);
}
