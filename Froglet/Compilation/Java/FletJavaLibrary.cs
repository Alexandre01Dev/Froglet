using System.Text;
using Froglet.Bytecode;
using Froglet.Compilation.C;
using Froglet.Hosting;

namespace Froglet.Compilation.Java;

/// <summary>What runs the Froglet code behind the generated Java classes (Docs/froglet/java.md).</summary>
public enum FletJavaEngine
{
    /// <summary>FletVm, compiled natively, loaded through Java's FFM API; the bytecode is a resource of the jar.</summary>
    Embedded,

    /// <summary>JVM bytecode written by Tools/FletJvm: the wrapper calls <c>&lt;Class&gt;$Impl</c>'s static methods.</summary>
    Jvm
}

/// <summary>
/// How one Froglet type crosses to Java. <see cref="Kind"/>: J long, I int, D double, F float, Z boolean, S String,
/// V void, L a list (of <see cref="Element"/>), C an exported class (<see cref="ClassName"/>).
/// </summary>
public sealed record FletJavaType(char Kind, bool Nullable, FletJavaType? Element = null, string? ClassName = null)
{
    public bool IsScalar => Kind is 'J' or 'I' or 'D' or 'F' or 'Z';

    /// <summary>The Java type a parameter or a result of this type has.</summary>
    public string Java => Nullable && IsScalar ? Boxed : Kind switch
    {
        'J' => "long",
        'I' => "int",
        'D' => "double",
        'F' => "float",
        'Z' => "boolean",
        'S' => "String",
        'V' => "void",
        'L' => $"java.util.List<{Element!.Boxed}>",
        'C' => ClassName!,
        _ => throw new InvalidOperationException($"no Java type for kind {Kind}")
    };

    /// <summary>The type as a type argument: the boxed form of a scalar.</summary>
    public string Boxed => Kind switch
    {
        'J' => "Long",
        'I' => "Integer",
        'D' => "Double",
        'F' => "Float",
        'Z' => "Boolean",
        _ => Java
    };

    /// <summary>The erased Java type, for telling two overloads apart.</summary>
    public string Erased => Kind == 'L' ? "java.util.List" : Java;
}

public sealed record FletJavaParameter(string Name, FletJavaType Type);

public enum FletJavaMemberKind
{
    Function,
    Constructor,
    NamedConstructor,
    Method,
    StaticMethod,
    Getter,
    Setter
}

/// <summary>
/// One function the Java classes expose. <see cref="BytecodeName"/> is the function the engine calls: the export
/// itself, or the glue function of a class member (<see cref="FletCLibraryExports.Glue"/>), whose first parameter is the
/// receiver for a method, a getter or a setter of an instance field (<see cref="HasReceiver"/>).
/// </summary>
public sealed record FletJavaFunction(
    FletJavaMemberKind Kind, string BytecodeName, string JavaName, string? Owner, bool HasReceiver,
    IReadOnlyList<FletJavaParameter> Parameters, FletJavaType Return, string? Documentation, string FrogletSignature);

public sealed record FletJavaClass(string Name, string? Documentation, IReadOnlyList<FletJavaFunction> Members);

/// <summary>The Java API of a module, and the module compiled with the glue its classes' members are called through.</summary>
public sealed class FletJavaApi
{
    public required BytecodeModule Module { get; init; }
    public required IReadOnlyList<FletJavaFunction> Functions { get; init; }
    public required IReadOnlyList<FletJavaClass> Classes { get; init; }
    public string? ModuleDocumentation { get; init; }

    /// <summary>What is exported but has no Java form, each named (FLETJ1001, FLETJ1002): left out, said so.</summary>
    public required IReadOnlyList<FletCFallbackReason> Warnings { get; init; }

    /// <summary>Every function the generated classes call, in the order of the indexes they pass.</summary>
    public IReadOnlyList<string> CalledFunctions =>
        [.. Functions.Select(function => function.BytecodeName),
         .. Classes.SelectMany(type => type.Members).Select(member => member.BytecodeName)];
}

/// <summary>
/// <c>frog build --java</c>: a module's exports as Java classes. Reads the exports with <see cref="FletCLibraryExports"/>
/// (the C library's reader: same exports, same glue for class members), maps their types to Java, and writes the
/// classes for an engine (<see cref="FletJavaEngine"/>). Docs/froglet/java.md is the contract.
/// </summary>
public static class FletJavaLibrary
{
    /// <summary>
    /// Compiles the module's source with the glue its exported classes need, the glue functions named after the
    /// members (<c>__flet_c_Counter_bump</c>) so that a reload of edited code finds them again. Null when the module
    /// does not compile; <paramref name="compilation"/> says why.
    /// </summary>
    public static FletJavaApi? Compile(string source, string filePath, FletHost host, out FletCompilationResult compilation)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(host);
        FletCompilation plain = FletCompilation.Create(source, filePath);
        compilation = plain.Compile(host);
        if (!compilation.IsSuccess)
            return null;
        FletCLibraryExports exports = FletCLibraryExports.FromSyntax(plain.SyntaxTree);
        List<FletCFallbackReason> warnings = [.. exports.Problems, .. exports.LeftOut];
        Dictionary<string, string> renamed = new(StringComparer.Ordinal);
        string glue = exports.Glue;
        foreach (FletCLibraryExport member in exports.Functions.Where(export => export.IsMember))
        {
            string stable = FletCLibraryExports.GluePrefix + member.MemberSymbol;
            renamed[member.Name] = stable;
            glue = glue.Replace("fun " + member.Name + "(", "fun " + stable + "(", StringComparison.Ordinal);
        }
        if (glue.Length > 0)
        {
            if (compilation.Module!.Functions.Any(function =>
                    function.Name.StartsWith(FletCLibraryExports.GluePrefix, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"A function of the module is named with '{FletCLibraryExports.GluePrefix}', " +
                    "which frog build --java keeps for the functions that call an exported class's members.");
            }
            FletCompilationResult glued = FletCompilation.Create(source + "\n\n" + glue, filePath).Compile(host);
            if (!glued.IsSuccess)
                throw new InvalidOperationException("The glue of the exported classes did not compile, a defect of frog build --java: " +
                    string.Join("; ", glued.Diagnostics.Select(diagnostic => diagnostic.ToString())));
            compilation = glued;
        }

        BytecodeModule module = compilation.Module!;
        HashSet<string> classNames = new(exports.Classes, StringComparer.Ordinal);
        Mapper mapper = new(classNames, warnings);
        List<FletJavaFunction> functions = [];
        Dictionary<string, List<FletJavaFunction>> members = new(StringComparer.Ordinal);
        foreach (string type in exports.Classes)
            members[type] = [];
        foreach (FletCLibraryExport export in exports.Functions)
        {
            if (export.IsExtern)
            {
                warnings.Add(Left($"the export extern '{export.Name}' (line {export.Line}) is a C function, which Java reaches " +
                    "through its own FFM binding, not through Froglet"));
                continue;
            }
            string name = renamed.GetValueOrDefault(export.Name, export.Name);
            FletFunction? function = module.Functions.FirstOrDefault(candidate => candidate.Name == name);
            string where = export.Description ?? $"the function '{export.Name}' (line {export.Line})";
            if (export.IsGeneric || export.IsAsync || function is null)
            {
                warnings.Add(Left($"{where} is not in the Java classes: " + (export.IsGeneric
                    ? "it is generic, and a generated method has one signature"
                    : export.IsAsync ? "it is async, and its Future does not cross to Java yet"
                    : "it was not found in the compiled module")));
                continue;
            }
            if (mapper.Map(export, function, where) is { } mapped)
            {
                if (mapped.Owner is null)
                    functions.Add(mapped);
                else if (members.TryGetValue(mapped.Owner, out List<FletJavaFunction>? list))
                    list.Add(mapped);
            }
        }

        List<FletJavaClass> classes = [];
        foreach (string type in exports.Classes)
        {
            exports.TypeDocumentation.TryGetValue(type, out string? documentation);
            classes.Add(new FletJavaClass(type, documentation, Distinct(members[type], warnings)));
        }
        return new FletJavaApi
        {
            Module = module,
            Functions = Distinct(functions, warnings),
            Classes = classes,
            ModuleDocumentation = exports.ModuleDocumentation,
            Warnings = warnings
        };
    }

    private static FletCFallbackReason Left(string message) => new("FLETJ1001", "Left out of the Java classes: " + message + ".");

    /// <summary>Overloads whose Java signatures erase to the same one: the first is kept, the others are refused (FLETJ1002).</summary>
    private static List<FletJavaFunction> Distinct(List<FletJavaFunction> functions, List<FletCFallbackReason> warnings)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<FletJavaFunction> kept = [];
        foreach (FletJavaFunction function in functions)
        {
            string key = (function.Kind == FletJavaMemberKind.Constructor ? "<init>" : function.JavaName) + "(" +
                string.Join(",", function.Parameters.Select(parameter => parameter.Type.Erased)) + ")";
            if (!seen.Add(key))
            {
                warnings.Add(new FletCFallbackReason("FLETJ1002", $"Left out of the Java classes: {function.FrogletSignature} has the " +
                    $"same Java signature as another export, {key}. Give one of them another name, or other parameter types."));
                continue;
            }
            kept.Add(function);
        }
        return kept;
    }

    /// <summary>Maps the exports' Froglet types to Java ones.</summary>
    private sealed class Mapper(HashSet<string> classes, List<FletCFallbackReason> warnings)
    {
        internal FletJavaFunction? Map(FletCLibraryExport export, FletFunction function, string where)
        {
            (FletJavaMemberKind kind, string? owner, string javaName) = Shape(export);
            bool receiver = kind is FletJavaMemberKind.Method ||
                (kind is FletJavaMemberKind.Getter or FletJavaMemberKind.Setter && !export.Signature!.StartsWith("static ", StringComparison.Ordinal));
            List<FletJavaParameter> parameters = [];
            int index = 0;
            foreach (FletParameterInfo parameter in function.Parameters)
            {
                if (receiver && index++ == 0)
                    continue;
                if (parameter.IsReference)
                    return Refuse(where, $"its parameter '{parameter.Name}' is a ref");
                FletJavaType? type = Type(parameter.TypeName, false);
                if (type is null || type.Kind == 'V')
                    return Refuse(where, $"its parameter '{parameter.Name}: {parameter.TypeName ?? "(no type)"}' has no Java form");
                parameters.Add(new FletJavaParameter(Identifier(parameter.Name), type));
            }
            FletJavaType? result = Type(function.ReturnTypeName, true);
            if (result is null)
                return Refuse(where, $"its result '{function.ReturnTypeName}' has no Java form");
            if (kind is FletJavaMemberKind.Constructor or FletJavaMemberKind.NamedConstructor && result.Kind != 'C')
                return Refuse(where, "it does not make an object of its class");
            string signature = export.Signature ?? $"fun {javaName}(" + string.Join(", ", function.Parameters.Select(parameter =>
                $"{parameter.Name}: {parameter.TypeName}")) + ")" + (function.ReturnTypeName is { } returns ? $": {returns}" : "");
            return new FletJavaFunction(kind, function.Name, Identifier(javaName), owner, receiver, parameters, result,
                export.Documentation, signature);
        }

        private FletJavaFunction? Refuse(string where, string why)
        {
            warnings.Add(Left($"{where} is not in the Java classes: {why}. Docs/froglet/java.md lists the types that cross"));
            return null;
        }

        /// <summary>The kind, the class and the Java name of an export, from the signature its glue was made for.</summary>
        private static (FletJavaMemberKind Kind, string? Owner, string JavaName) Shape(FletCLibraryExport export)
        {
            if (!export.IsMember)
            {
                int paren = export.Name.IndexOf('(', StringComparison.Ordinal);
                return (FletJavaMemberKind.Function, null, paren < 0 ? export.Name : export.Name[..paren]);
            }
            string signature = export.Signature!;
            string description = export.Description ?? "";
            if (signature.StartsWith("init ", StringComparison.Ordinal))
            {
                string rest = signature["init ".Length..];
                string head = rest[..rest.IndexOf('(', StringComparison.Ordinal)];
                int dot = head.IndexOf('.', StringComparison.Ordinal);
                return dot < 0
                    ? (FletJavaMemberKind.Constructor, head, head)
                    : (FletJavaMemberKind.NamedConstructor, head[..dot], head[(dot + 1)..]);
            }
            if (description.StartsWith("the getter", StringComparison.Ordinal) ||
                description.StartsWith("the setter", StringComparison.Ordinal))
            {
                string rest = signature.StartsWith("static ", StringComparison.Ordinal) ? signature["static ".Length..] : signature;
                string head = rest[..rest.IndexOf(':', StringComparison.Ordinal)];
                int dot = head.IndexOf('.', StringComparison.Ordinal);
                string field = head[(dot + 1)..];
                string accessor = char.ToUpperInvariant(field[0]) + field[1..];
                bool getter = description.StartsWith("the getter", StringComparison.Ordinal);
                return (getter ? FletJavaMemberKind.Getter : FletJavaMemberKind.Setter, head[..dot], (getter ? "get" : "set") + accessor);
            }
            {
                bool isStatic = signature.StartsWith("static fun ", StringComparison.Ordinal);
                string rest = signature[(isStatic ? "static fun ".Length : "fun ".Length)..];
                string head = rest[..rest.IndexOf('(', StringComparison.Ordinal)];
                int dot = head.IndexOf('.', StringComparison.Ordinal);
                return (isStatic ? FletJavaMemberKind.StaticMethod : FletJavaMemberKind.Method, head[..dot], head[(dot + 1)..]);
            }
        }

        /// <summary>The Java form of a Froglet type name, or null when it has none.</summary>
        internal FletJavaType? Type(string? name, bool isResult)
        {
            if (name is null)
                return isResult ? new FletJavaType('V', false) : null;
            string text = name.Replace(" ", string.Empty, StringComparison.Ordinal);
            if (text == "Void")
                return isResult ? new FletJavaType('V', false) : null;
            if (isResult && text.StartsWith("Result<", StringComparison.Ordinal) && text.EndsWith('>'))
            {
                string[] arguments = SplitArguments(text["Result<".Length..^1]);
                return arguments.Length == 2 ? Type(arguments[0], true) : null;
            }
            bool nullable = text.EndsWith('?');
            if (nullable)
                text = text[..^1];
            if (text.StartsWith("List<", StringComparison.Ordinal) && text.EndsWith('>'))
            {
                FletJavaType? element = Type(text["List<".Length..^1], false);
                if (element is null || element.Kind == 'L')
                    return null;
                return new FletJavaType('L', nullable, element);
            }
            char? kind = text switch
            {
                "Int" or "Int64" => 'J',
                "Int32" => 'I',
                "Float" or "Float64" => 'D',
                "Float32" => 'F',
                "Bool" => 'Z',
                "String" => 'S',
                _ => null
            };
            if (kind is { } scalar)
                return new FletJavaType(scalar, nullable);
            if (classes.Contains(text))
                return new FletJavaType('C', nullable, ClassName: text);
            return null;
        }

        private static string[] SplitArguments(string text)
        {
            List<string> parts = [];
            int depth = 0;
            int start = 0;
            for (int index = 0; index < text.Length; index++)
            {
                char character = text[index];
                if (character == '<')
                    depth++;
                else if (character == '>')
                    depth--;
                else if (character == ',' && depth == 0)
                {
                    parts.Add(text[start..index]);
                    start = index + 1;
                }
            }
            parts.Add(text[start..]);
            return [.. parts];
        }
    }

    /// <summary>The words Java reserves, which a generated name never is: such a Froglet name gets a trailing '_'.</summary>
    internal static readonly HashSet<string> JavaKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "assert", "boolean", "break", "byte", "case", "catch", "char", "class", "const", "continue",
        "default", "do", "double", "else", "enum", "extends", "final", "finally", "float", "for", "goto", "if",
        "implements", "import", "instanceof", "int", "interface", "long", "native", "new", "package", "private",
        "protected", "public", "return", "short", "static", "strictfp", "super", "switch", "synchronized", "this",
        "throw", "throws", "transient", "try", "void", "volatile", "while", "true", "false", "null", "var", "yield",
        "record", "sealed", "permits", "_"
    };

    internal static string Identifier(string name) => JavaKeywords.Contains(name) ? name + "_" : name;

    /// <summary>
    /// The default class name of a module: its file name in UpperCamelCase (<c>scoring.flet</c> → <c>Scoring</c>,
    /// <c>my-lib.flet</c> → <c>MyLib</c>), with <c>Lib</c> after it when an exported class already has that name.
    /// </summary>
    public static string DefaultClassName(string moduleName, IEnumerable<string> exportedClasses)
    {
        StringBuilder builder = new();
        bool upper = true;
        foreach (char character in moduleName)
        {
            if (!char.IsAsciiLetterOrDigit(character))
            {
                upper = true;
                continue;
            }
            builder.Append(upper ? char.ToUpperInvariant(character) : character);
            upper = false;
        }
        string name = builder.Length == 0 ? "Library" : builder.ToString();
        if (char.IsAsciiDigit(name[0]))
            name = "Lib" + name;
        if (JavaKeywords.Contains(name) || exportedClasses.Contains(name, StringComparer.Ordinal))
            name += "Lib";
        return name;
    }

    /// <summary>Whether <paramref name="package"/> is a Java package name: dotted identifiers, none a keyword.</summary>
    public static bool IsValidPackage(string package) =>
        package.Split('.').All(part => part.Length > 0 && (char.IsAsciiLetter(part[0]) || part[0] == '_') &&
            part.All(character => char.IsAsciiLetterOrDigit(character) || character == '_') && !JavaKeywords.Contains(part));

    /// <summary>Whether <paramref name="name"/> can name the module's class.</summary>
    public static bool IsValidClassName(string name) => IsValidPackage(name) && !name.Contains('.', StringComparison.Ordinal);
}
