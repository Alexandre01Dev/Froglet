using System.Text.RegularExpressions;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A local given a field of `this` in a method that cannot overwrite a counted field is lent the field's value
/// rather than counted; a method that can overwrite one keeps the count.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void ALocalGivenAFieldInAMethodThatWritesNoCountedFieldIsLentItsValue()
    {
        const string source = """
            class Column {
                List<Int> members = [];
                List<Int> positions = [];
                Int changes = 0;

                fun insert(index: Int): Bool {
                    List<Int> positions = this.positions;
                    while (positions.length <= index) {
                        positions.add(0);
                    }
                    if (positions[index] != 0) {
                        return false;
                    }
                    List<Int> members = this.members;
                    members.add(index);
                    positions[index] = members.length;
                    this.changes += 1;
                    return true;
                }
            }

            Column column = Column();
            column.insert(3);
            column.insert(1);
            column.insert(3);
            print(column.members);
            print(column.positions);
            print(column.changes);
            """;
        AssertVmAndNativeAgree(source, "[3, 1]\n[0, 2, 0, 1]\n2\nstatus ok");
        string insert = FunctionBody(EmittedProgram(source), "insert");
        Assert.DoesNotMatch(new Regex(@"froglet_assign\(&\w+, FROGLET_FIELD\("), insert);
    }

    [Fact]
    public void ALocalGivenAFieldInAMethodThatCanOverwriteItKeepsItsCount()
    {
        const string source = """
            class Holder {
                List<Int> items = [];

                init() {
                    this.items.add(1);
                    this.items.add(2);
                    this.items.add(3);
                }

                fun swap(): Int {
                    List<Int> before = this.items;
                    this.items = [7];
                    return before.length + this.items.length;
                }

                fun replaceThrough(other: Holder): Int {
                    List<Int> mine = this.items;
                    other.items = [9, 9];
                    return mine.length;
                }
            }

            Holder holder = Holder();
            print(holder.swap());
            print(holder.replaceThrough(holder));
            print(holder.items);
            """;
        AssertVmAndNativeAgree(source, "4\n1\n[9, 9]\nstatus ok");
        string emitted = EmittedProgram(source);
        Assert.Matches(new Regex(@"froglet_assign\(&\w+, FROGLET_FIELD\("), FunctionBody(emitted, "swap"));
        Assert.Matches(new Regex(@"froglet_assign\(&\w+, FROGLET_FIELD\("), FunctionBody(emitted, "replaceThrough"));
    }

    [Fact]
    public void ALocalGivenAFieldInAMethodCallingOneThatOverwritesAFieldKeepsItsCount()
    {
        const string source = """
            class Box {
                List<Int> values = [];

                init() {
                    this.values.add(1);
                    this.values.add(2);
                }

                fun reset(): Void {
                    List<Int> empty = [];
                    this.values = empty;
                }

                fun measure(): Int {
                    List<Int> values = this.values;
                    this.reset();
                    return values.length;
                }
            }

            Box box = Box();
            print(box.measure());
            print(box.values.length);
            """;
        AssertVmAndNativeAgree(source, "2\n0\nstatus ok");
        Assert.Matches(new Regex(@"froglet_assign\(&\w+, FROGLET_FIELD\("), FunctionBody(EmittedProgram(source), "measure"));
    }

    /// <summary>The body of the emitted function whose C name contains <paramref name="name"/>.</summary>
    private static string FunctionBody(string emitted, string name)
    {
        Match header = Regex.Match(emitted, $@"\n[^\n;]*flet_\w*{name}_\d+\([^;\n]*\)\r?\n\{{");
        Assert.True(header.Success, $"no definition of {name} in the emitted C");
        int end = emitted.IndexOf("\n}", header.Index + header.Length, StringComparison.Ordinal);
        return emitted[header.Index..end];
    }
}
