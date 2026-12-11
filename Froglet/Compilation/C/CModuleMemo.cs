using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Froglet.Bytecode;

namespace Froglet.Compilation.C;

/// <summary>
/// What the C backend's type questions answer for one module, kept while the module lives. They are pure (a module
/// is not changed once compiled) and asked again for every slot of every function: Tadpole's 3 405 functions asked
/// 1.2 million times whether a type is representable, 2.3 million times which class a name is, and 1.8 million
/// times for a sum type's layout, which took 9 of the 16 s the functions' emission took.
/// </summary>
internal static class CModuleMemo
{
    private static readonly ConditionalWeakTable<BytecodeModule, Tables> ByModule = new();

    internal sealed class Tables
    {
        internal readonly ConcurrentDictionary<string, bool> Representable = new(StringComparer.Ordinal);
        internal readonly ConcurrentDictionary<string, bool> RepresentableAtBoundary = new(StringComparer.Ordinal);
        internal readonly ConcurrentDictionary<string, FletClass?> Classes = new(StringComparer.Ordinal);
        internal readonly ConcurrentDictionary<string, CValueModel.SumLayout?> Sums = new(StringComparer.Ordinal);
    }

    internal static Tables For(BytecodeModule module) => ByModule.GetValue(module, _ => new Tables());
}
