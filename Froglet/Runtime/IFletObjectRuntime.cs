using Froglet.Bytecode;

namespace Froglet.Runtime;

internal interface IFletObjectRuntime
{
    bool AreObjectsEqual(FletObject left, FletObject right);

    int GetObjectHashCode(FletObject value);

    string GetObjectDisplayString(FletObject value);
}
