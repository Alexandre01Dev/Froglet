using Froglet.Bytecode;
using Froglet.Workbench;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;

namespace Froglet.Extensions;

/// <summary>
/// The <c>froglet</c> lowering (handler <c>froglet.lowering.froglet</c>, docs 04 §"Amendment: a lowering written in
/// Froglet"): a package's syntax is lowered by a function of the package, written in Froglet, which reads the construct's
/// source text and answers Froglet source. The compiler parses that answer as it parses any source, so the package
/// reaches no structure of the compiler.
/// </summary>
/// <remarks>
/// <para>Off unless a project grants it: the feature's line must say <c>lowering-code</c>
/// (<c>features { lily.app = [lowering-code] }</c>), and a host that authorizes every registered feature never
/// grants it (FletExtensionPipeline).</para>
/// <para>The function runs on the virtual machine with no capability: the host holds only the pure part of std
/// (no clock, no workers, no machine facts; print goes nowhere) and std.math; a module with an extern, or a call to
/// any other native, is refused before it runs. Its run is bounded by <see cref="InstructionBudget"/> and
/// <see cref="AllocationBudget"/>, and its answer by <see cref="MaxOutputLength"/>. The same text gives the same
/// answer: nothing it can call depends on the machine or the moment.</para>
/// </remarks>
public sealed class FletFrogletLowering
{
    /// <summary>The handler's name, as diagnostics and the docs give it.</summary>
    public const string HandlerId = "froglet.lowering.froglet";

    /// <summary>Instructions one lowering may run (module initialization included).</summary>
    public const long InstructionBudget = 200_000_000;

    /// <summary>Bytes one lowering may allocate.</summary>
    public const long AllocationBudget = 512L * 1024 * 1024;

    /// <summary>Characters of Froglet one lowering may answer.</summary>
    public const int MaxOutputLength = 4 * 1024 * 1024;

    // Natives the function may call: std's (the pure part: StandardFletModule(pure: true)) and std.math's.
    private static readonly HashSet<string> AllowedNativeModules = new(StringComparer.Ordinal)
    {
        "std",
        StandardLibrary.Mathematics.StandardMathModule.NativeHostModule
    };

    private readonly Func<string, string?> _packageDirectoryOf;
    private readonly Func<string, Func<string, string?>?>? _shippedFilesOf;
    private readonly Dictionary<string, Compiled> _compiled = new(StringComparer.Ordinal);

    /// <param name="packageDirectoryOf">The folder of the package that declares a feature, by the feature's name.</param>
    public FletFrogletLowering(Func<string, string?> packageDirectoryOf)
    {
        _packageDirectoryOf = packageDirectoryOf ?? throw new ArgumentNullException(nameof(packageDirectoryOf));
    }

    private FletFrogletLowering(Func<string, string?> packageDirectoryOf, Func<string, Func<string, string?>?> shippedFilesOf)
        : this(packageDirectoryOf)
    {
        _shippedFilesOf = shippedFilesOf;
    }

    /// <summary>
    /// The lowering of the packages of <paramref name="packages"/>: each feature's module is read beside its package
    /// file, or, for a bundled package, from the files the toolchain ships.
    /// </summary>
    public static FletFrogletLowering For(FletPackageSet packages) =>
        new(featureName => packages.TryGetFeature(featureName, out FletResolvedFeature? feature) &&
                           feature!.Package.ReadFile is null
                ? Path.GetDirectoryName(Path.GetFullPath(feature.Package.SourcePath))
                : null,
            featureName => packages.TryGetFeature(featureName, out FletResolvedFeature? feature)
                ? feature!.Package.ReadFile
                : null);

    /// <summary>
    /// Runs <paramref name="function"/> of the package's <paramref name="module"/> on <paramref name="text"/> (the
    /// construct, keyword to closing brace) and <paramref name="fileName"/> (the name of its file, without folder); a
    /// function with a third parameter also gets <paramref name="where"/>: "async" for a statement in an async function,
    /// "sync" for one elsewhere, "expression" for an expression syntax.
    /// </summary>
    public FletFrogletLoweringResult Run(string featureName, string module, string function, string text, string fileName,
        string where = "sync")
    {
        Compiled? compiled;
        if (_shippedFilesOf?.Invoke(featureName) is { } readShipped)
        {
            if (module.Split('/', '\\').Any(segment => segment is "" or "." or ".."))
                return FletFrogletLoweringResult.Failed($"'{module}' is not inside the package");
            string key = "bundled:" + featureName + "/" + module;
            if (!_compiled.TryGetValue(key, out compiled))
            {
                if (readShipped(module) is not { } shipped)
                    return FletFrogletLoweringResult.Failed($"the package has no '{module}'");
                // In angle brackets: a memory source, never taken for a file of the current folder.
                compiled = Compile("<" + key + ">", shipped);
                _compiled[key] = compiled;
            }
        }
        else
        {
            string? directory = _packageDirectoryOf(featureName);
            if (directory is null)
                return FletFrogletLoweringResult.Failed($"the package of feature '{featureName}' has no folder to read '{module}' from");
            string path = Path.GetFullPath(Path.Combine(directory, module));
            string root = Path.GetFullPath(directory);
            if (!path.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return FletFrogletLoweringResult.Failed($"'{module}' is not inside the package");
            if (!File.Exists(path))
                return FletFrogletLoweringResult.Failed($"the package has no '{module}'");

            if (!_compiled.TryGetValue(path, out compiled))
            {
                compiled = Compile(path);
                _compiled[path] = compiled;
            }
        }
        if (compiled.Error is not null)
            return FletFrogletLoweringResult.Failed(compiled.Error);
        FletFunction? lowering = compiled.Module!.Functions
            .FirstOrDefault(candidate => string.Equals(candidate.Name, function, StringComparison.Ordinal));
        if (lowering is null)
            return FletFrogletLoweringResult.Failed($"'{module}' has no function '{function}'");

        FletExecutionOptions options = new()
        {
            InstructionBudget = InstructionBudget,
            AllocationBudget = AllocationBudget
        };
        using FletVirtualMachine machine = new(compiled.Module!, compiled.Host!);
        FletExecutionResult initialized = machine.Execute(options);
        if (!initialized.IsSuccess)
            return FletFrogletLoweringResult.Failed($"'{module}' failed to start: {Describe(initialized.Error!)}");
        FletExecutionResult result = machine.InvokeFunction(
            function,
            lowering.ParameterCount >= 3
                ? [FletValue.FromString(text), FletValue.FromString(fileName), FletValue.FromString(where)]
                : [FletValue.FromString(text), FletValue.FromString(fileName)],
            options);
        if (!result.IsSuccess)
            return FletFrogletLoweringResult.Failed($"{function} failed: {Describe(result.Error!)}");
        if (result.Value.Kind != FletValueKind.String)
            return FletFrogletLoweringResult.Failed($"{function} answered a {result.Value.Kind}, not a String of Froglet");
        string output = result.Value.AsString();
        if (output.Length > MaxOutputLength)
            return FletFrogletLoweringResult.Failed($"{function} answered more than {MaxOutputLength} characters");
        return FletFrogletLoweringResult.Succeeded(output);
    }

    internal LanguageDeclaration Grammar(string feature, string module)
    {
        if (!module.EndsWith(".fgram", StringComparison.Ordinal) || Path.IsPathRooted(module) ||
            module.Contains(':') || module.Split('/', '\\').Any(segment => segment is "" or "." or ".."))
            throw new IOException("Expected a grammar inside the package.");
        if (_shippedFilesOf?.Invoke(feature) is { } read)
            return FgramReader.Read(read(module) ?? throw new IOException($"Missing '{module}'."), module, "", []);
        string root = _packageDirectoryOf(feature) ?? throw new IOException($"Missing folder for '{feature}'.");
        return WorkbenchCatalog.LocalGrammar(root, module, []);
    }

    private static string Describe(FletRuntimeError error) => error.Code switch
    {
        "FLET5001" => $"it ran past its budget of {InstructionBudget} instructions (FLET5001), at {Path.GetFileName(error.FilePath)}:{error.Position.Line}",
        "FLET5002" => $"it allocated past its budget of {AllocationBudget} bytes (FLET5002), at {Path.GetFileName(error.FilePath)}:{error.Position.Line}",
        _ => $"{Path.GetFileName(error.FilePath)}:{error.Position.Line}:{error.Position.Column} {error.Code}: {error.Message}"
    };

    private static Compiled Compile(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException exception)
        {
            return new Compiled(null, null, $"'{Path.GetFileName(path)}' could not be read: {exception.Message}");
        }
        return Compile(path, text);
    }

    private static Compiled Compile(string path, string text)
    {
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(TextWriter.Null, pure: true), exposeGlobally: true)
            .UseGrants(FletRuntimeGrants.None)
            .Build();
        FletCompilationResult result = FletCompilation.Create(text, path).Compile(host);
        if (!result.IsSuccess || result.Module is null)
        {
            string errors = string.Join("; ", result.Diagnostics
                .Where(diagnostic => diagnostic.Severity == FletDiagnosticSeverity.Error)
                .Take(5)
                .Select(diagnostic => diagnostic.ToString()));
            return new Compiled(null, null, $"'{Path.GetFileName(path)}' does not compile without capabilities: {errors}");
        }
        BytecodeModule module = result.Module;
        if (module.Externs.Count > 0)
            return new Compiled(null, null,
                $"'{Path.GetFileName(path)}' declares extern '{module.Externs[0].Name}': a lowering calls no native code");
        foreach (Instruction instruction in module.Instructions)
        {
            if (instruction.OpCode is not (OpCode.CallNative or OpCode.CallExtern))
                continue;
            if (instruction.OpCode == OpCode.CallExtern)
                return new Compiled(null, null, $"'{Path.GetFileName(path)}' calls an extern: a lowering calls no native code");
            NativeFunctionDescriptor native = host.GetFunction(instruction.Operand);
            if (!AllowedNativeModules.Contains(native.ModuleName))
                return new Compiled(null, null,
                    $"'{Path.GetFileName(path)}' calls {native.QualifiedName}, of {native.ModuleName}: a lowering may call std and std.math only");
        }
        return new Compiled(module, host, null);
    }

    private sealed record Compiled(BytecodeModule? Module, FletHost? Host, string? Error);
}

/// <summary>What a <see cref="FletFrogletLowering"/> run answered: Froglet source, or why there is none.</summary>
public sealed record FletFrogletLoweringResult(string? Output, string? Error)
{
    public static FletFrogletLoweringResult Succeeded(string output) => new(output, null);

    public static FletFrogletLoweringResult Failed(string error) => new(null, error);
}
