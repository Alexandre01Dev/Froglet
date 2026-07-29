using Froglet.Hosting;
using Froglet.LanguageServer.Language;
using Froglet.Runtime;

namespace Froglet.LanguageServer.Engine;

/// <summary>
/// A host module built from generated <c>.fleti</c> declarations rather than from code.
/// </summary>
/// <remarks>
/// <para>
/// This is what stops a Studio project being one long red underline. The compiler decides a
/// name is undefined by asking the host, and the server's host knew only the standard library —
/// so <c>createSprite</c>, <c>keyDown</c> and <c>find</c> were all reported as errors in code
/// that is perfectly correct.
/// </para>
/// <para>
/// Every implementation here throws. That is not a shortcut: <b>the language server never runs
/// a program.</b> It compiles, reads diagnostics, and discards the bytecode. A body that runs
/// would be dead weight pretending to be an engine, and one that throws states plainly that
/// calling it is a bug in the server rather than in the user's script.
/// </para>
/// </remarks>
public sealed class InterfaceBackedModule : IFletModule
{
    private readonly InterfaceModule _declarations;

    public InterfaceBackedModule(InterfaceModule declarations)
    {
        _declarations = declarations;
        Info = new FletModuleInfo(declarations.ModuleName, new Version(1, 0), FletApiVersion.V1);
    }

    public FletModuleInfo Info { get; }

    public void Register(FletModuleBuilder module)
    {
        foreach (LibraryEntry entry in _declarations.Globals)
        {
            switch (entry.Kind)
            {
                case LibraryEntryKind.Type:
                    module.NativeType(entry.Name, entry.Summary);
                    break;

                case LibraryEntryKind.Function:
                    (int minimum, int maximum) = CountParameters(entry.Signature);
                    module.NativeFunction(entry.Name, minimum, maximum, NotRunnable);
                    break;

                case LibraryEntryKind.Event:
                    RegisterEvent(module, entry);
                    break;
            }
        }

        foreach ((string typeName, IReadOnlyList<LibraryEntry> members) in _declarations.MembersByType)
        {
            foreach (LibraryEntry member in members)
            {
                (int minimum, int maximum) = CountParameters(member.Signature);
                module.NativeMethod(typeName, member.Name, minimum, maximum, NotRunnable);
            }
        }
    }

    /// <summary>
    /// Registers a native event so that <c>on game.update(dt: Float)</c> compiles.
    /// </summary>
    /// <remarks>
    /// Skipped at first, on the grounds that inventing an interface might contradict the engine.
    /// A screenshot of a real Neovim session settled that: <b>every</b> engine script begins with
    /// an <c>on game.update</c> handler, and every one of them was underlined. The declaration is
    /// in the interface file — name, parameter names, parameter types — so nothing is invented.
    /// </remarks>
    private void RegisterEvent(FletModuleBuilder module, LibraryEntry entry)
    {
        IReadOnlyList<InterfaceParameter> parameters =
            _declarations.ParametersByName.GetValueOrDefault(entry.Name, []);

        List<FletNativeParameterInfo> declared = parameters
            .Select(parameter => new FletNativeParameterInfo(
                parameter.Name,
                parameter.TypeName,
                // The platform rejects optional event parameters outright; an interface file
                // should never declare one, and forcing it through would throw at registration.
                IsOptional: false,
                parameter.Description))
            .ToList();

        try
        {
            module.NativeEvent(entry.Name, new FletNativeEventInterface(
                _declarations.SummaryByName.GetValueOrDefault(entry.Name, $"Native event '{entry.Name}'."),
                declared));
        }
        catch (ArgumentException exception)
        {
            // A declaration the platform refuses is worth a line in the log, not a dead server.
            ServerLog.Warning($"could not register the event '{entry.Name}': {exception.Message}");
        }
    }

    /// <summary>Reads the arity out of a declared signature, optional parameters included.</summary>
    private static (int Minimum, int Maximum) CountParameters(string signature)
    {
        int open = signature.IndexOf('(');
        int close = signature.LastIndexOf(')');

        if (open < 0 || close <= open)
            return (0, 0);

        string inside = signature[(open + 1)..close].Trim();
        if (inside.Length == 0)
            return (0, 0);

        string[] parameters = inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // `texture?: Any` marks an optional parameter, so it lifts the maximum without lifting
        // the minimum. Getting this wrong would turn correct calls into arity errors.
        int required = parameters.Count(parameter =>
            !parameter.Contains('?', StringComparison.Ordinal)
            && !parameter.Contains('=', StringComparison.Ordinal));

        return (required, parameters.Length);
    }

    private static FletCallResult NotRunnable(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        throw new InvalidOperationException(
            "This declaration comes from a .fleti interface file and exists only so the language " +
            "server can type-check calls. The language server never executes Froglet code.");
}
