using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A global the top-level code sets after a call is read as Any by every function (GlobalTypesForFunctions): it may
/// still be null when a function runs. Writing such a list by index was FLETC1510, "indexed assignment into 'Any'";
/// lily.router's module lists of records and its <c>signedIn[0] = true</c> met it. The runtime now writes the list
/// as the virtual machine's TryWriteIndex does.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void ALateGlobalListOfRecordsHoldingFunctionsIsWrittenByIndex() => AssertVmAndNativeAgree("""
        record Setup { views: List<fun(Int): Int>, mode: Int }

        fun emptySetup(): Setup {
            List<fun(Int): Int> views = [];
            return Setup(views: views, mode: 0);
        }

        var setup: List<Setup> = [emptySetup()];

        fun write() {
            setup[0] = Setup(views: setup[0].views, mode: 1);
            print(setup[0].mode);
        }

        write();
        """, "1\nstatus ok");

    [Fact]
    public void ALateGlobalListOfScalarsIsWrittenAndUpdatedByIndex() => AssertVmAndNativeAgree("""
        fun seed(): Bool { return false; }
        fun two(): Int { return 2; }

        var signedIn: List<Bool> = [seed()];
        var counts: List<Int> = [two(), 5];

        fun isSignedIn(): Bool { return signedIn[0]; }

        fun main() {
            signedIn[0] = true;
            counts[1] += 3;
            print(isSignedIn());
            print(counts[0]);
            print(counts[1]);
        }

        main();
        """, "true\n2\n8\nstatus ok");

    [Fact]
    public void ALateGlobalListOfInlineRecordsIsWrittenByIndex() => AssertVmAndNativeAgree("""
        record Point { x: Int, y: Int }

        fun origin(): Point { return Point(x: 0, y: 0); }

        var points: List<Point> = [origin(), origin()];

        fun main() {
            points[1] = Point(x: 3, y: 4);
            print(points[1].x + points[1].y);
            print(points[0].x);
        }

        main();
        """, "7\n0\nstatus ok");

    [Fact]
    public void ALateGlobalListWrittenOutOfBoundsFailsAsTheVirtualMachineDoes() => AssertVmAndNativeAgree("""
        fun seed(): Int { return 1; }

        var late: List<Int> = [seed()];

        fun main() {
            print("before");
            late[3] = 4;
            print("after");
        }

        main();
        """, "before\nstatus FLET2501");
}
