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
                    (int minimum, int maximum) = LenientArity(ParametersOf(entry.Name, entry.Signature));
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
                if (IsConstructor(typeName, member))
                {
                    RegisterConstructor(module, typeName, member);
                }
                else if (member.Kind == LibraryEntryKind.Property)
                {
                    RegisterProperty(module, typeName, member);
                }
                else
                {
                    (int minimum, int maximum) =
                        LenientArity(ParametersOf($"{typeName}.{member.Name}", member.Signature));
                    module.NativeMethod(typeName, member.Name, minimum, maximum, NotRunnable);
                }
            }
        }
    }

    /// <summary>Whether a member entry is the type's <c>native init(…)</c> rather than a method.</summary>
    /// <remarks>
    /// The reader files a constructor among the type's members, under the same <c>Type.init</c> key a
    /// <c>native fun init()</c> method would have; the declaration it recorded says which one it read.
    /// </remarks>
    private bool IsConstructor(string typeName, LibraryEntry member) =>
        member.Kind == LibraryEntryKind.Method &&
        string.Equals(member.Name, NativeTarget.ConstructorName, StringComparison.Ordinal) &&
        _declarations.Declarations.TryGetValue(
            NativeTarget.KeyOf(NativeTargetKind.Constructor, member.Name, typeName), out InterfaceDeclaration? declared) &&
        declared.Kind == NativeTargetKind.Constructor;

    /// <summary>
    /// Registers <c>native init(…)</c> as the type's constructor, so <c>HttpServer()</c> is a call the compiler
    /// knows and its result is an <c>HttpServer</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Registered as a method, it left the editor with no constructor at all: <c>HttpServer server = HttpServer()</c>
    /// was "Undefined function 'HttpServer'" in every editor, in a program that compiles and runs.
    /// </para>
    /// <para>
    /// The interface carries the declared parameters — names, types, optionality, <c>ref</c>, variadic — because
    /// the contract is a rendering of the real module's registration: the editor then checks a constructor call
    /// the way <c>frog check</c> does with the real module. A declaration the platform refuses (a required
    /// parameter after an optional one, an optional <c>ref</c>) is still a constructor, with every parameter
    /// optional and untyped: a missing check beats a false error.
    /// </para>
    /// </remarks>
    private void RegisterConstructor(FletModuleBuilder module, string typeName, LibraryEntry member)
    {
        IReadOnlyList<InterfaceParameter> parameters =
            ParametersOf(NativeTarget.KeyOf(NativeTargetKind.Constructor, member.Name, typeName), member.Signature);
        string summary = string.IsNullOrWhiteSpace(member.Summary) ? $"Creates a {typeName}." : member.Summary;
        bool variadic = parameters.Count > 0 && parameters[^1].IsVariadic;
        int maximum = variadic ? int.MaxValue : parameters.Count;

        List<FletNativeParameterInfo> declared = parameters
            .Select(parameter => new FletNativeParameterInfo(
                parameter.Name, parameter.TypeName, parameter.IsOptional, parameter.Description, parameter.IsReference))
            .ToList();

        try
        {
            try
            {
                module.NativeConstructor(
                    typeName,
                    declared.Count(parameter => !parameter.IsOptional),
                    maximum,
                    NotRunnable,
                    constructorInterface: new FletNativeFunctionInterface(summary, typeName, declared, variadic));
            }
            catch (ArgumentException exception)
            {
                ServerLog.Warning(
                    $"the constructor of '{typeName}' is registered without its parameter types: {exception.Message}");
                module.NativeConstructor(
                    typeName,
                    0,
                    maximum,
                    NotRunnable,
                    constructorInterface: new FletNativeFunctionInterface(
                        summary,
                        typeName,
                        declared.Select(parameter => parameter with
                            {
                                TypeName = FletTypeFacts.Any, IsOptional = true, IsReference = false,
                            })
                            .ToList(),
                        variadic));
            }
        }
        catch (InvalidOperationException exception)
        {
            // A second `native init`, or a global function of the type's name: the host allows one constructor
            // per type and one callable per name. The rest of the module still registers.
            ServerLog.Warning($"could not register the constructor of '{typeName}': {exception.Message}");
        }
    }

    /// <summary>
    /// Registers <c>native property x: T</c> as a property of type <c>T</c>, so <c>server.port</c> reads it.
    /// </summary>
    /// <remarks>
    /// Registered as a method, a property was "Undefined native property": the compiler looks a member access
    /// up among properties only. A property documented <c>Writable: yes.</c> gets a setter, so <c>ref x.value</c>
    /// is accepted where the real module accepts it.
    /// </remarks>
    private void RegisterProperty(FletModuleBuilder module, string typeName, LibraryEntry member)
    {
        string type = string.IsNullOrWhiteSpace(member.ReturnTypeName) ? FletTypeFacts.Any : member.ReturnTypeName;
        string summary = string.IsNullOrWhiteSpace(member.Summary)
            ? $"Native property '{typeName}.{member.Name}'."
            : member.Summary;
        bool writable = _declarations.WritableProperties.Contains($"{typeName}.{member.Name}");

        module.NativeProperty(
            typeName,
            member.Name,
            NotRunnable,
            memberInterface: new FletNativeMemberInterface(summary, type),
            setter: writable ? NotRunnable : null);
    }

    /// <summary>
    /// The declared parameters of a function or member: what the reader recorded under its key, else parsed from
    /// the displayed signature (a module built from entries rather than read from a file).
    /// </summary>
    private IReadOnlyList<InterfaceParameter> ParametersOf(string key, string signature)
    {
        if (_declarations.ParametersByName.TryGetValue(key, out IReadOnlyList<InterfaceParameter>? recorded))
            return recorded;

        int open = signature.IndexOf('(');
        int close = MatchingParenthesis(signature, open);
        return open < 0 || close < 0
            ? []
            : InterfaceParameters.Parse(signature[(open + 1)..close], new Dictionary<string, string>());
    }

    private static int MatchingParenthesis(string text, int open)
    {
        if (open < 0)
            return -1;

        int depth = 0;
        for (int index = open; index < text.Length; index++)
        {
            if (text[index] == '(')
                depth++;
            else if (text[index] == ')' && --depth == 0)
                return index;
        }

        return -1;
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

    /// <summary>
    /// The arity of a function or method registered without an interface, optional parameters included.
    /// </summary>
    /// <remarks>
    /// <c>texture?: Any</c> marks an optional parameter, so it lifts the maximum without lifting the minimum;
    /// getting this wrong would turn correct calls into arity errors. A parameter of a nullable type does not
    /// lift the minimum either — these registrations carry no types, so they stay as lenient as they always were —
    /// and a variadic one lifts the maximum without bound.
    /// </remarks>
    private static (int Minimum, int Maximum) LenientArity(IReadOnlyList<InterfaceParameter> parameters)
    {
        int required = parameters.Count(parameter =>
            !parameter.IsOptional && !parameter.IsVariadic && !parameter.TypeName.EndsWith('?'));
        bool variadic = parameters.Count > 0 && parameters[^1].IsVariadic;

        return (required, variadic ? int.MaxValue : parameters.Count);
    }

    private static FletCallResult NotRunnable(ref FletCallContext context, ReadOnlySpan<FletValue> arguments) =>
        throw new InvalidOperationException(
            "This declaration comes from a .fleti interface file and exists only so the language " +
            "server can type-check calls. The language server never executes Froglet code.");
}
