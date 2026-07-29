namespace Froglet.LanguageServer.Engine;

/// <summary>
/// Parameter names of the engine functions the server's host does not carry.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this exists, and what would remove it.</b> Engine-aware completion decides what a
/// string argument means from the <i>parameter name the host declares</i> — <c>texture</c>,
/// <c>component</c>, <c>name</c>. That works for anything in the host the server builds, which
/// is <c>StandardFletModule</c> and nothing else.
/// </para>
/// <para>
/// The functions that matter most here — <c>find</c>, <c>spawn</c>, <c>set</c> from
/// <c>StudioFletModule</c>, <c>createSprite</c> from <c>CoreFletModule</c> — live in the engine
/// and the editor assemblies. Referencing those from a language server would drag in the
/// renderer and its native libraries, and rebuild the C++ layer on every build of the server:
/// a heavy price for four parameter names.
/// </para>
/// <para>
/// So they are declared here, transcribed from the module source, with the file and line each
/// came from. This is a <b>known duplication</b>, deliberately small and deliberately visible.
/// The real fix is for the server to load engine module metadata at startup, and this table is
/// exactly where that plugs in — see the handoff.
/// </para>
/// </remarks>
public static class EngineSignatures
{
    /// <summary>Parameter names, in order, keyed by function name.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> ParametersByFunction { get; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            // Studio/FrogStudio.Kernel/Scripting/StudioFletModule.cs
            ["find"] = ["name"],
            ["spawn"] = ["name"],
            ["set"] = ["component", "property", "value"],

            // Core/Scripting/FrogletBindings/CoreFletModule.cs
            ["createSprite"] = ["x", "y", "texture", "layer"],
        };

    /// <summary>The name of a function's nth parameter, or <see langword="null"/>.</summary>
    public static string? ParameterAt(string function, int index) =>
        ParametersByFunction.TryGetValue(function, out IReadOnlyList<string>? parameters)
        && index >= 0 && index < parameters.Count
            ? parameters[index]
            : null;
}
