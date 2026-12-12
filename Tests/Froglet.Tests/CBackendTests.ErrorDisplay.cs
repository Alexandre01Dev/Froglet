using Xunit;

namespace Froglet.Tests;

/// <summary>
/// A boxed Error — the payload of an Err, a value typed Any — is displayed as the virtual machine's FormatError writes
/// it, <c>Error(code): message</c>. The native display had no case for it and stopped the program with FLET9033.
/// </summary>
public sealed partial class CBackendTests
{
    [Fact]
    public void ABoxedErrorIsDisplayedAsTheVirtualMachineDisplaysIt() => AssertVmAndNativeAgree("""
        Result<Int, Error> failed = Err(Error("E1", "bad é"));
        print(failed);
        Any boxed = Error("E2", "worse");
        print(str(boxed));
        List<Any?> both = [boxed, 3];
        print(both);
        """, "Err(Error(E1): bad é)\nError(E2): worse\n[Error(E2): worse, 3]\nstatus ok");
}
