using Froglet.Hosting;
using Froglet.Interop.Python;

namespace Froglet.Interop;

/// <summary>
/// Another language a Froglet file may import from (Docs/froglet/interop.md): <c>interop python</c> heads the file,
/// <c>interop python</c> in project.pad embeds the runtime, and <c>import python "numpy" as np</c> binds a module of
/// that language. The module the file sees is Froglet source the language writes (<see cref="Module"/>); it reaches
/// the runtime through the language's bridge, a module of Froglet source too (<see cref="Bridge"/>), so every backend
/// that compiles Froglet and its <c>extern</c> calls runs it. (The languages an <c>extern</c> binds on a device,
/// Kotlin and Swift, are another axis: Froglet.Compilation.Foreign.FletForeignLanguages.)
/// </summary>
public interface IFletForeignLanguage
{
    /// <summary>The word of the header, the manifest and the import: <c>python</c>.</summary>
    string Name { get; }

    /// <summary>The bridge's module name, which an interop file may include for the dynamic API: <c>froglet.python</c>.</summary>
    string BridgeModuleName { get; }

    /// <summary>The native library the bridge's <c>extern</c> block binds (<c>python3</c>), which the project's
    /// <c>interop</c> line authorizes for the bridge alone.</summary>
    string NativeLibrary { get; }

    /// <summary>The bridge: the runtime embedded and its values, as Froglet source.</summary>
    IFletGeneratedModuleProvider Bridge { get; }

    /// <summary>Why <paramref name="module"/> cannot name a module of the language, or null when it can.</summary>
    string? CheckModuleName(string module);

    /// <summary>The generated module that stands for <paramref name="module"/> of the language.</summary>
    IFletGeneratedModuleProvider Module(string module);

    /// <summary>
    /// The target whose programs alone run the language (<c>jvm</c> for Java), or null when any program may embed it:
    /// a file that imports it starts with <c>target</c> naming it (FLET4130), so it is in that target's program only.
    /// </summary>
    string? RequiredTarget => null;
}

/// <summary>The languages Froglet imports from, by name.</summary>
public static class FletForeignLanguages
{
    private static readonly Dictionary<string, IFletForeignLanguage> ByName = new(StringComparer.Ordinal)
    {
        [FletPythonLanguage.Instance.Name] = FletPythonLanguage.Instance,
        [Java.FletJavaLanguage.Instance.Name] = Java.FletJavaLanguage.Instance,
    };

    public static IReadOnlyCollection<IFletForeignLanguage> All => ByName.Values;

    public static IFletForeignLanguage? Find(string name) => ByName.GetValueOrDefault(name);

    /// <summary>The language whose bridge module is <paramref name="moduleName"/>, or null.</summary>
    public static IFletForeignLanguage? FindByBridge(string moduleName) =>
        ByName.Values.FirstOrDefault(language => language.BridgeModuleName == moduleName);
}
