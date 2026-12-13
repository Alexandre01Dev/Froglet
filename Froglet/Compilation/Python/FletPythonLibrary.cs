using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Compilation.Java;
using Froglet.Hosting;

namespace Froglet.Compilation.Python;

/// <summary>
/// One function the Python module exposes: <see cref="Function"/> is the language-neutral description the Java
/// classes are made from too (its bytecode name, kind, owner, parameters and types), <see cref="PythonName"/> its name
/// in Python (the Froglet name, a Python keyword followed by '_'; a field's name for a getter or a setter).
/// </summary>
public sealed record FletPythonFunction(FletJavaFunction Function, string PythonName)
{
    public FletJavaMemberKind Kind => Function.Kind;
    public IReadOnlyList<FletJavaParameter> Parameters => Function.Parameters;
    public FletJavaType Return => Function.Return;
}

public sealed record FletPythonClass(string Name, string? Documentation, IReadOnlyList<FletPythonFunction> Members);

/// <summary>The Python API of a module and the module compiled with the glue its classes' members are called through.</summary>
public sealed class FletPythonApi
{
    public required BytecodeModule Module { get; init; }
    public required IReadOnlyList<FletPythonFunction> Functions { get; init; }
    public required IReadOnlyList<FletPythonClass> Classes { get; init; }
    public string? ModuleDocumentation { get; init; }

    /// <summary>What is exported but has no Python form, each named (FLETPY1001, FLETPY1002): left out, said so.</summary>
    public required IReadOnlyList<FletCFallbackReason> Warnings { get; init; }

    /// <summary>Every function the generated module calls, in the order of the indexes it passes.</summary>
    public IReadOnlyList<string> CalledFunctions =>
        [.. Functions.Select(function => function.Function.BytecodeName),
         .. Classes.SelectMany(type => type.Members).Select(member => member.Function.BytecodeName)];
}

/// <summary>
/// <c>frog build --python</c>: a module's exports as a typed Python package run by the embedded FletVm
/// (Docs/froglet/python.md). The exports, their glue and their types are read once, for every host language, by
/// <see cref="FletJavaLibrary.Compile"/> (built on <see cref="FletCLibraryExports"/>); this class only names them the
/// Python way and leaves out what Python cannot tell apart (overloads).
/// </summary>
public static class FletPythonLibrary
{
    /// <summary>The name the generated module keeps for its engine handle; an export of that name is left out.</summary>
    public const string ModuleAccessor = "module";

    /// <summary>
    /// Compiles the module with the glue its exported classes need. Null when the module does not compile;
    /// <paramref name="compilation"/> says why.
    /// </summary>
    /// <example>
    /// <code>
    /// FletPythonApi? api = FletPythonLibrary.Compile(File.ReadAllText("scoring.flet"), "scoring.flet", host, out var result);
    /// var files = new FletPythonWriter(api!, "scoring", "scoring", "scoring.flet").Write();
    /// </code>
    /// </example>
    public static FletPythonApi? Compile(string source, string filePath, FletHost host, out FletCompilationResult compilation)
    {
        FletJavaApi? java = FletJavaLibrary.Compile(source, filePath, host, out compilation);
        if (java is null)
            return null;
        List<FletCFallbackReason> warnings = [.. java.Warnings.Select(Reword)];
        HashSet<string> topLevel = new(StringComparer.Ordinal) { ModuleAccessor };
        foreach (FletJavaClass type in java.Classes)
            topLevel.Add(type.Name);
        List<FletPythonFunction> functions = Distinct(java.Functions, topLevel, warnings);
        List<FletPythonClass> classes = [];
        foreach (FletJavaClass type in java.Classes)
        {
            HashSet<string> names = new(StringComparer.Ordinal);
            classes.Add(new FletPythonClass(type.Name, type.Documentation, Distinct(type.Members, names, warnings)));
        }
        return new FletPythonApi
        {
            Module = java.Module,
            Functions = functions,
            Classes = classes,
            ModuleDocumentation = java.ModuleDocumentation,
            Warnings = warnings
        };
    }

    /// <summary>A reason the shared reader gave in Java's words, in Python's.</summary>
    private static FletCFallbackReason Reword(FletCFallbackReason reason)
    {
        string code = reason.Code switch
        {
            "FLETJ1001" => "FLETPY1001",
            "FLETJ1002" => "FLETPY1002",
            _ => reason.Code
        };
        string message = reason.Message
            .Replace(" is not in the Java classes:", ":", StringComparison.Ordinal)
            .Replace("Docs/froglet/java.md", "Docs/froglet/python.md", StringComparison.Ordinal)
            .Replace("the Java classes", "the Python module", StringComparison.Ordinal)
            .Replace("Java signature", "Python name", StringComparison.Ordinal)
            .Replace("Java", "Python", StringComparison.Ordinal);
        return new FletCFallbackReason(code, message);
    }

    /// <summary>
    /// Python has no overloads: the first function of a name is kept, the others are left out (FLETPY1002). A getter
    /// and its setter share the field's name, as one property.
    /// </summary>
    private static List<FletPythonFunction> Distinct(IEnumerable<FletJavaFunction> functions, HashSet<string> taken,
        List<FletCFallbackReason> warnings)
    {
        List<FletPythonFunction> kept = [];
        HashSet<string> getters = new(StringComparer.Ordinal);
        HashSet<string> setters = new(StringComparer.Ordinal);
        bool constructor = false;
        foreach (FletJavaFunction function in functions)
        {
            string name = Name(function);
            bool clash = function.Kind switch
            {
                FletJavaMemberKind.Constructor => constructor,
                FletJavaMemberKind.Getter => !getters.Add(name) || (taken.Contains(name) && !setters.Contains(name)),
                FletJavaMemberKind.Setter => !setters.Add(name) || (taken.Contains(name) && !getters.Contains(name)),
                _ => !taken.Add(name)
            };
            if (function.Kind == FletJavaMemberKind.Constructor)
                constructor = true;
            else if (function.Kind is FletJavaMemberKind.Getter or FletJavaMemberKind.Setter)
                taken.Add(name);
            if (clash)
            {
                warnings.Add(new FletCFallbackReason("FLETPY1002", $"Left out of the Python module: {function.FrogletSignature} " +
                    $"has the Python name '{name}' of another export{(name == ModuleAccessor ? " (module() is the engine's handle)" : "")}; " +
                    "Python has no overloads. Give it another name."));
                continue;
            }
            kept.Add(new FletPythonFunction(function, name));
        }
        return kept;
    }

    /// <summary>The Python name of an export: its Froglet name, or its field's for a getter or a setter.</summary>
    private static string Name(FletJavaFunction function)
    {
        string froglet;
        if (function.Kind is FletJavaMemberKind.Getter or FletJavaMemberKind.Setter)
        {
            string signature = function.FrogletSignature;
            if (signature.StartsWith("static ", StringComparison.Ordinal))
                signature = signature["static ".Length..];
            int colon = signature.IndexOf(':', StringComparison.Ordinal);
            string head = colon < 0 ? signature : signature[..colon];
            froglet = head[(head.LastIndexOf('.') + 1)..].Trim();
        }
        else
        {
            froglet = function.JavaName;
            if (froglet.EndsWith('_') && FletJavaLibrary.JavaKeywords.Contains(froglet[..^1]))
                froglet = froglet[..^1];
        }
        return Identifier(froglet);
    }

    /// <summary>The words Python reserves (and its soft keywords a name can still collide with in stubs).</summary>
    internal static readonly HashSet<string> PythonKeywords = new(StringComparer.Ordinal)
    {
        "False", "None", "True", "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del",
        "elif", "else", "except", "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "nonlocal",
        "not", "or", "pass", "raise", "return", "try", "while", "with", "yield"
    };

    internal static string Identifier(string name) => PythonKeywords.Contains(name) ? name + "_" : name;

    /// <summary>
    /// The default Python package of a module: its file name in snake_case (<c>Scoring.flet</c> → <c>scoring</c>,
    /// <c>my-lib.flet</c> → <c>my_lib</c>).
    /// </summary>
    public static string DefaultPackage(string moduleName)
    {
        StringBuilder builder = new();
        foreach (char character in moduleName)
        {
            if (char.IsAsciiLetterOrDigit(character))
            {
                if (char.IsAsciiLetterUpper(character) && builder.Length > 0 && builder[^1] != '_')
                    builder.Append('_');
                builder.Append(char.ToLowerInvariant(character));
            }
            else if (builder.Length > 0 && builder[^1] != '_')
                builder.Append('_');
        }
        string name = builder.ToString().Trim('_');
        if (name.Length == 0)
            name = "library";
        if (char.IsAsciiDigit(name[0]))
            name = "lib_" + name;
        return PythonKeywords.Contains(name) ? name + "_" : name;
    }

    /// <summary>Whether <paramref name="package"/> is a Python package name: one identifier, not a keyword.</summary>
    public static bool IsValidPackage(string package) =>
        package.Length > 0 && (char.IsAsciiLetter(package[0]) || package[0] == '_') &&
        package.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') &&
        !PythonKeywords.Contains(package) && package != "froglet";

    /// <summary>Whether <paramref name="version"/> is a release version a wheel accepts (PEP 440, numbers and dots).</summary>
    public static bool IsValidVersion(string version) =>
        version.Split('.').All(part => part.Length > 0 && part.All(char.IsAsciiDigit));
}
