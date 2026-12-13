using System.Text.RegularExpressions;

using Froglet.Diagnostics;
using Froglet.Hosting;
using Froglet.Text;

namespace Froglet.Interop.Python;

/// <summary>One Python type a typed wrapper converts to or from (Docs/froglet/python.md, "Types").</summary>
/// <param name="Name">The Froglet type: Int, Float, Bool, String, PyObject or Void.</param>
/// <param name="Nullable">Whether None is null (<c>T?</c>).</param>
/// <param name="IsList">Whether it is a <c>List&lt;T&gt;</c> of <paramref name="Name"/>.</param>
/// <param name="IsResult">Whether it is a <c>Result&lt;T, Error&gt;</c>: the Python exception is the Err.</param>
public sealed record FletPythonType(string Name, bool Nullable, bool IsList, bool IsResult)
{
    public string Froglet
    {
        get
        {
            string inner = IsList ? $"List<{Name}>" : Name;
            if (Nullable)
                inner += "?";
            return IsResult ? $"Result<{inner}, Error>" : inner;
        }
    }
}

/// <summary>One parameter of a declared Python function.</summary>
public sealed record FletPythonParameter(string Name, FletPythonType Type);

/// <summary>
/// One declaration of a <c>python/&lt;module&gt;.fleti</c>: a function (<c>native fun</c>) or a module attribute
/// (<c>native let</c>, read by a function of no parameters).
/// </summary>
public sealed record FletPythonDeclaration(
    string Name,
    string PythonName,
    IReadOnlyList<FletPythonParameter> Parameters,
    FletPythonType Result,
    bool IsAttribute,
    IReadOnlyList<string> Documentation);

/// <summary>
/// What <c>python/&lt;module&gt;.fleti</c> declares, read line by line: <c>module m;</c>, <c>///</c> documentation (a
/// <c>@python name</c> line names the Python function when it differs), <c>native fun f(a: T): R;</c> and
/// <c>native let name: T;</c>. The types are those a wrapper converts: Int, Float, Bool, String and PyObject, each
/// possibly <c>?</c>, a <c>List</c> of the first four, Void as a result, and any result in <c>Result&lt;T, Error&gt;</c>.
/// </summary>
public sealed partial class FletPythonInterface
{
    /// <summary>Names every generated module defines itself, which a declaration cannot take.</summary>
    public static readonly IReadOnlySet<string> ReservedNames =
        new HashSet<string>(["pyModule", "pyAttr", "pyCall", "cachedModule"], StringComparer.Ordinal);

    private static readonly IReadOnlySet<string> ScalarNames =
        new HashSet<string>(["Int", "Float", "Bool", "String"], StringComparer.Ordinal);

    private FletPythonInterface(IReadOnlyList<FletPythonDeclaration> declarations, IReadOnlyList<FletProviderDiagnostic> diagnostics)
    {
        Declarations = declarations;
        Diagnostics = diagnostics;
    }

    public IReadOnlyList<FletPythonDeclaration> Declarations { get; }

    public IReadOnlyList<FletProviderDiagnostic> Diagnostics { get; }

    public static FletPythonInterface Read(SourceText text, string module)
    {
        List<FletPythonDeclaration> declarations = [];
        List<FletProviderDiagnostic> diagnostics = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        List<string> documentation = [];
        string source = text.ToString();
        int position = 0;
        while (position <= source.Length)
        {
            int end = source.IndexOf('\n', position);
            if (end < 0)
                end = source.Length;
            string line = source[position..end].TrimEnd('\r');
            string trimmed = line.Trim();
            TextSpan span = new(position + (line.Length - line.TrimStart().Length), trimmed.Length);
            position = end + 1;

            if (trimmed.StartsWith("///", StringComparison.Ordinal))
            {
                documentation.Add(trimmed[3..].Trim());
                continue;
            }
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
            {
                documentation.Clear();
                continue;
            }

            if (ModuleLine().Match(trimmed) is { Success: true } moduleLine)
            {
                if (moduleLine.Groups[1].Value != module)
                    diagnostics.Add(Error(text, span, $"This file types Python module '{module}', but declares 'module {moduleLine.Groups[1].Value};'."));
                documentation.Clear();
                continue;
            }

            FletPythonDeclaration? declaration = ReadDeclaration(trimmed, documentation, text, span, diagnostics);
            documentation.Clear();
            if (declaration is null)
                continue;
            if (ReservedNames.Contains(declaration.Name))
            {
                diagnostics.Add(Error(text, span,
                    $"'{declaration.Name}' is a name every Python module of Froglet defines itself; declare it under another name, with '/// @python {declaration.PythonName}' above it."));
                continue;
            }
            if (!names.Add(declaration.Name))
            {
                diagnostics.Add(Error(text, span, $"'{declaration.Name}' is declared twice: a Python module of Froglet has no overloads."));
                continue;
            }
            declarations.Add(declaration);
        }
        return new FletPythonInterface(declarations, diagnostics);
    }

    private static FletPythonDeclaration? ReadDeclaration(
        string line,
        List<string> documentation,
        SourceText text,
        TextSpan span,
        List<FletProviderDiagnostic> diagnostics)
    {
        string? pythonName = null;
        List<string> docs = [];
        foreach (string doc in documentation)
        {
            if (doc.StartsWith("@python ", StringComparison.Ordinal))
                pythonName = doc["@python ".Length..].Trim();
            else
                docs.Add(doc);
        }

        if (AttributeLine().Match(line) is { Success: true } attribute)
        {
            string name = attribute.Groups[1].Value;
            FletPythonType? type = ReadType(attribute.Groups[2].Value.Trim(), isResult: true, text, span, diagnostics);
            if (type is null)
                return null;
            if (type.Name == "Void")
            {
                diagnostics.Add(Error(text, span, $"An attribute cannot be Void: 'native let {name}' needs a type."));
                return null;
            }
            return new FletPythonDeclaration(name, pythonName ?? name, [], type, IsAttribute: true, docs);
        }

        if (FunctionLine().Match(line) is not { Success: true } function)
        {
            diagnostics.Add(Error(text, span,
                "A python/<module>.fleti line is 'module m;', a '///' comment, 'native fun f(a: T): R;' or 'native let name: T;'."));
            return null;
        }

        List<FletPythonParameter> parameters = [];
        foreach (string part in SplitParameters(function.Groups[2].Value))
        {
            if (ParameterPart().Match(part.Trim()) is not { Success: true } parameter)
            {
                diagnostics.Add(Error(text, span, $"'{part.Trim()}' is not a parameter: 'name: Type'."));
                return null;
            }
            FletPythonType? parameterType = ReadType(parameter.Groups[2].Value.Trim(), isResult: false, text, span, diagnostics);
            if (parameterType is null)
                return null;
            parameters.Add(new FletPythonParameter(parameter.Groups[1].Value, parameterType));
        }

        string resultText = function.Groups[3].Success ? function.Groups[3].Value.Trim() : "Void";
        FletPythonType? result = ReadType(resultText, isResult: true, text, span, diagnostics);
        if (result is null)
            return null;
        string functionName = function.Groups[1].Value;
        return new FletPythonDeclaration(functionName, pythonName ?? functionName, parameters, result, IsAttribute: false, docs);
    }

    private static FletPythonType? ReadType(
        string type,
        bool isResult,
        SourceText text,
        TextSpan span,
        List<FletProviderDiagnostic> diagnostics)
    {
        bool wrapped = false;
        if (isResult && ResultType().Match(type) is { Success: true } result)
        {
            wrapped = true;
            type = result.Groups[1].Value.Trim();
        }

        bool nullable = type.EndsWith('?');
        if (nullable)
            type = type[..^1].Trim();

        bool isList = false;
        if (ListType().Match(type) is { Success: true } list)
        {
            isList = true;
            type = list.Groups[1].Value.Trim();
        }

        bool known = isList
            ? ScalarNames.Contains(type)
            : ScalarNames.Contains(type) || type == "PyObject" || isResult && !nullable && !wrapped && type == "Void";
        if (!known)
        {
            diagnostics.Add(Error(text, span,
                $"'{type}' is not a type a Python call converts: Int, Float, Bool, String or PyObject (each possibly '?'), " +
                "a List of Int, Float, Bool or String, Void as a result, and a result in Result<T, Error>."));
            return null;
        }
        if (isList && nullable && isResult)
        {
            diagnostics.Add(Error(text, span, "A list result cannot be nullable: declare List<T>, or PyObject? to tell None apart."));
            return null;
        }
        return new FletPythonType(type, nullable, isList, wrapped);
    }

    private static IEnumerable<string> SplitParameters(string parameters)
    {
        if (parameters.Trim().Length == 0)
            yield break;
        int depth = 0;
        int start = 0;
        for (int index = 0; index < parameters.Length; index++)
        {
            char current = parameters[index];
            if (current == '<')
                depth++;
            else if (current == '>')
                depth--;
            else if (current == ',' && depth == 0)
            {
                yield return parameters[start..index];
                start = index + 1;
            }
        }
        yield return parameters[start..];
    }

    private static FletProviderDiagnostic Error(SourceText text, TextSpan span, string message) =>
        new("FLET1875", message, span, text.FilePath);

    [GeneratedRegex(@"^module\s+([A-Za-z_][A-Za-z0-9_.]*)\s*;$")]
    private static partial Regex ModuleLine();

    [GeneratedRegex(@"^native\s+fun\s+([A-Za-z_][A-Za-z0-9_]*)\s*\((.*)\)\s*(?::\s*(.+?))?\s*;$")]
    private static partial Regex FunctionLine();

    [GeneratedRegex(@"^native\s+let\s+([A-Za-z_][A-Za-z0-9_]*)\s*:\s*(.+?)\s*;$")]
    private static partial Regex AttributeLine();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*:\s*(.+)$")]
    private static partial Regex ParameterPart();

    [GeneratedRegex(@"^Result\s*<\s*(.+?)\s*,\s*Error\s*>$")]
    private static partial Regex ResultType();

    [GeneratedRegex(@"^List\s*<\s*(.+?)\s*>$")]
    private static partial Regex ListType();
}
