using Froglet.Bytecode;

namespace Froglet.Runtime;

internal interface IFletObjectRuntime
{
    FletValue CreateDefaultList();

    FletValue CreateDefaultMap();

    FletValue CopyValue(FletValue value);

    bool AreObjectsEqual(FletObject left, FletObject right);

    int GetObjectHashCode(FletObject value);

    string GetObjectDisplayString(FletObject value, FletValueDisplayContext context, int depth);
}
