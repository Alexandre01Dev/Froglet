using Xunit;

namespace Froglet.Tests;

/// <summary>
/// An empty list literal stored over a list local takes the old list back, emptied, when nothing else holds it; a
/// list something else still holds is left alone and a new one is made.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void AnEmptyListStoredOverAListLocalReusesTheOldList()
    {
        const string source = """
            record Item { id: Int, price: Int }

            fun kernel(passes: Int): Int {
                Int checksum = 0;
                Int pass = 0;
                while (pass < passes) {
                    List<Item> items = [];
                    Int index = 0;
                    while (index < 40 + pass) {
                        items.add(Item(id: index, price: (index * 7 + pass) % 13));
                        index += 1;
                    }
                    for (item in items) {
                        checksum += item.price * item.id;
                    }
                    checksum += items.length;
                    pass += 1;
                }
                return checksum;
            }

            print(kernel(6));
            """;
        AssertVmAndNativeAgree(source, "32096\nstatus ok");
        Assert.Contains("froglet_list_new_over(", FunctionBody(EmittedProgram(source), "kernel"));
    }

    [Fact]
    public void AListSomethingElseStillHoldsIsNotEmptiedByTheLiteral()
    {
        const string source = """
            fun kernel(): Void {
                List<Int> saved = [];
                Int pass = 0;
                while (pass < 3) {
                    List<Int> items = [];
                    items.add(pass);
                    items.add(pass * 10);
                    if (pass == 1) {
                        saved = items;
                    }
                    print(items);
                    pass += 1;
                }
                print(saved);
            }

            kernel();
            """;
        AssertVmAndNativeAgree(source, "[0, 0]\n[1, 10]\n[2, 20]\n[1, 10]\nstatus ok");
    }

    [Fact]
    public void AListAFieldKeepsIsNotEmptiedByTheLiteral()
    {
        const string source = """
            class Keeper {
                List<Int> kept = [];
            }

            fun kernel(keeper: Keeper): Void {
                Int pass = 0;
                while (pass < 3) {
                    List<Int> items = [];
                    items.add(pass);
                    items.add(pass + 5);
                    if (pass == 0) {
                        keeper.kept = items;
                    }
                    pass += 1;
                }
            }

            Keeper keeper = Keeper();
            kernel(keeper);
            print(keeper.kept);
            """;
        AssertVmAndNativeAgree(source, "[0, 5]\nstatus ok");
    }

    [Fact]
    public void AListHeldByAnotherListIsNotEmptiedByTheLiteral()
    {
        const string source = """
            fun kernel(): Void {
                List<List<Int>> rows = [];
                Int pass = 0;
                while (pass < 3) {
                    List<Int> row = [];
                    row.add(pass);
                    row.add(pass + 1);
                    rows.add(row);
                    pass += 1;
                }
                print(rows);
            }

            kernel();
            """;
        AssertVmAndNativeAgree(source, "[[0, 1], [1, 2], [2, 3]]\nstatus ok");
    }
}
