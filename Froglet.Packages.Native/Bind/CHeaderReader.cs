using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Packages.Native.Bind;

/// <summary>
/// Reads C headers through clang: functions, structs, enums and typedefs from <c>-Xclang -ast-dump=json</c>, and
/// object-like macros from <c>-E -dD</c>, their values and types computed by clang itself in a probe file (so
/// <c>(SQLITE_IOERR | (1&lt;&lt;8))</c> is the number the compiler sees, not a guess). Only the declarations of the
/// given headers are kept — or, with prefixes, those whose names start with one.
/// </summary>
public sealed partial class CHeaderReader(ClangTool clang, FrogBindSettings settings, string packageDirectory)
{
    private const string ProbeName = "froglet_bind_probe";

    private readonly HashSet<string> _headers = settings.Headers
        .Select(header => Normalize(settings.HeaderPath(header, packageDirectory)))
        .ToHashSet(StringComparer.Ordinal);

    public async Task<CHeaderModel> ReadAsync(CancellationToken cancellationToken)
    {
        string work = Directory.CreateTempSubdirectory("frog-bind").FullName;
        try
        {
            string probe = Path.Combine(work, ProbeName + Extension);
            await File.WriteAllTextAsync(probe, Includes(), cancellationToken).ConfigureAwait(false);
            FrogProcessResult ast = await clang.RunAsync(Cpp, [.. LanguageArguments, .. CommonArguments(),
                "-Xclang", "-ast-dump=json", "-fsyntax-only", probe], work, cancellationToken).ConfigureAwait(false);
            CHeaderModel model;
            using (JsonDocument document = JsonDocument.Parse(ast.Output, new JsonDocumentOptions { MaxDepth = 4096 }))
                model = ReadDeclarations(document.RootElement);
            await ReadMacrosAsync(model, work, cancellationToken).ConfigureAwait(false);
            return model;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A temporary folder left behind is not a failure.
            }
        }
    }

    private bool Cpp => settings.Language == FrogBindLanguage.Cpp;

    private string Extension => Cpp ? ".cpp" : ".c";

    private IEnumerable<string> LanguageArguments => Cpp ? ["-x", "c++", "-std=c++17"] : ["-x", "c", "-std=c11"];

    private IEnumerable<string> CommonArguments()
    {
        foreach (string directory in settings.IncludeDirectories)
            yield return "-I" + Path.GetFullPath(directory, packageDirectory);
        foreach (string define in settings.Defines)
            yield return "-D" + define;
        yield return "-ferror-limit=0";
        yield return "-Wno-pragma-once-outside-header";
    }

    private string Includes()
    {
        StringBuilder text = new();
        foreach (string header in settings.Headers)
            text.Append("#include ").Append(settings.ProbeInclude(header, packageDirectory)).Append('\n');
        return text.ToString();
    }

    /// <summary>Whether a declaration named <paramref name="name"/> in <paramref name="file"/> is the library's own.</summary>
    public bool IsOwn(string? file, string name)
    {
        if (settings.Prefixes.Count > 0)
            return settings.Prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));
        return file is not null && _headers.Contains(Normalize(file));
    }

    private static string Normalize(string path) => path.Replace('\\', '/');

    // ───────────────────────────── declarations ─────────────────────────────

    private CHeaderModel ReadDeclarations(JsonElement root)
    {
        Dictionary<string, string> typedefs = new(StringComparer.Ordinal);
        Dictionary<string, CRecord> recordsById = new(StringComparer.Ordinal);
        Dictionary<string, CRecord> recordsByTag = new(StringComparer.Ordinal);
        Dictionary<string, CRecord> recordsByTypedef = new(StringComparer.Ordinal);
        Dictionary<string, CEnum> enumsById = new(StringComparer.Ordinal);
        HashSet<string> enumTags = new(StringComparer.Ordinal);
        HashSet<string> enumTypedefs = new(StringComparer.Ordinal);
        List<(JsonElement Node, string? File)> functions = [];
        List<(JsonElement Node, string? File)> variables = [];
        List<CEnum> ownEnums = [];

        foreach ((JsonElement node, string? file) in ClangTool.TopLevel(root))
        {
            string kind = node.GetProperty("kind").GetString()!;
            string name = node.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() ?? "" : "";
            switch (kind)
            {
                case "RecordDecl":
                {
                    string id = node.GetProperty("id").GetString()!;
                    CRecord record = name.Length > 0 && recordsByTag.TryGetValue(name, out CRecord? known)
                        ? known
                        : new CRecord { Id = id, Tag = name };
                    recordsById[id] = record;
                    if (node.TryGetProperty("previousDecl", out JsonElement previous) &&
                        recordsById.TryGetValue(previous.GetString()!, out CRecord? earlier))
                    {
                        record = earlier;
                        recordsById[id] = record;
                    }
                    if (name.Length > 0)
                        recordsByTag[name] = record;
                    record.IsUnion = node.TryGetProperty("tagUsed", out JsonElement tag) && tag.GetString() == "union";
                    if (node.TryGetProperty("completeDefinition", out JsonElement complete) && complete.GetBoolean())
                    {
                        record.IsComplete = true;
                        record.File = file;
                        record.RawFields.Clear();
                        foreach (JsonElement field in Inner(node).Where(child => Kind(child) == "FieldDecl"))
                        {
                            record.RawFields.Add((field.TryGetProperty("name", out JsonElement fieldName) ? fieldName.GetString() ?? "" : "",
                                QualType(field)));
                            if (field.TryGetProperty("isBitfield", out JsonElement bits) && bits.GetBoolean())
                                record.HasBitFields = true;
                        }
                    }
                    record.File ??= file;
                    break;
                }
                case "EnumDecl":
                {
                    CEnum declared = new() { Name = name, File = file };
                    enumsById[node.GetProperty("id").GetString()!] = declared;
                    if (name.Length > 0)
                        enumTags.Add(name);
                    long next = 0;
                    foreach (JsonElement constant in Inner(node).Where(child => Kind(child) == "EnumConstantDecl"))
                    {
                        long value = next;
                        bool unsigned = false;
                        JsonElement? evaluated = FindConstantExpression(constant);
                        if (evaluated is { } expression && expression.TryGetProperty("value", out JsonElement text))
                        {
                            string literal = text.GetString()!;
                            if (!long.TryParse(literal, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) &&
                                ulong.TryParse(literal, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong large))
                            {
                                value = unchecked((long)large);
                                unsigned = true;
                            }
                        }
                        declared.Constants.Add((constant.GetProperty("name").GetString()!, value, unsigned));
                        next = value + 1;
                    }
                    if (declared.Constants.Count > 0 && (IsOwn(file, name) || declared.Constants.Any(c => IsOwn(file, c.Name))))
                        ownEnums.Add(declared);
                    break;
                }
                case "TypedefDecl":
                {
                    string underlying = node.GetProperty("type").GetProperty("qualType").GetString()!;
                    typedefs.TryAdd(name, underlying);
                    string? owned = OwnedTag(node);
                    if (owned is not null && recordsById.TryGetValue(owned, out CRecord? record))
                    {
                        record.TypedefName ??= name;
                        recordsByTypedef[name] = record;
                    }
                    else if (owned is not null && enumsById.TryGetValue(owned, out CEnum? enumeration))
                    {
                        enumeration.TypedefName ??= name;
                        enumTypedefs.Add(name);
                    }
                    else if (StructTag().Match(underlying) is { Success: true } match &&
                             recordsByTag.TryGetValue(match.Groups["tag"].Value, out CRecord? tagged))
                    {
                        if (tagged.TypedefName is null && name == tagged.Tag || tagged.TypedefName is null)
                            tagged.TypedefName = name;
                        recordsByTypedef[name] = tagged;
                    }
                    else if (underlying.StartsWith("enum ", StringComparison.Ordinal))
                    {
                        enumTypedefs.Add(name);
                    }
                    break;
                }
                case "FunctionDecl":
                    functions.Add((node, file));
                    break;
                case "VarDecl":
                    variables.Add((node, file));
                    break;
            }
        }

        CTypeResolver types = new(typedefs, recordsByTypedef, recordsByTag, enumTags, enumTypedefs);
        CHeaderModel model = new() { Types = types };
        foreach (CRecord record in recordsById.Values.Distinct())
        {
            foreach ((string fieldName, string spelling) in record.RawFields)
                record.Fields.Add((fieldName, types.Resolve(spelling)));
            record.IsOwn = record.Name.Length > 0 && IsOwn(record.File, record.Name);
            model.Records.Add(record);
        }

        Dictionary<string, CFunction> byName = new(StringComparer.Ordinal);
        // A library's variables are listed, never dropped: an extern block binds functions and constants only.
        foreach ((JsonElement node, string? file) in variables)
        {
            string name = node.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() ?? "" : "";
            if (IsOwn(file, name) && !name.StartsWith("__", StringComparison.Ordinal))
            {
                // An array's bounds follow the name, as C declares it: const char sqlite3_version[].
                string type = QualType(node);
                int bounds = type.IndexOf('[');
                string declaration = bounds < 0 ? $"{type} {name}" : $"{type[..bounds].TrimEnd()} {name}{type[bounds..]}";
                model.Skipped.Add(new CSkipped(name, $"extern {declaration}",
                    "a variable: an extern block binds functions and constants (a getter function in the library, or a shim, reads it)"));
            }
        }
        foreach ((JsonElement node, string? file) in functions)
        {
            string name = node.GetProperty("name").GetString()!;
            if (!IsOwn(file, name) || name.StartsWith("__", StringComparison.Ordinal))
                continue;
            bool hasBody = Inner(node).Any(child => Kind(child) == "CompoundStmt");
            bool isStatic = node.TryGetProperty("storageClass", out JsonElement storage) && storage.GetString() == "static";
            bool isExtern = storage.ValueKind == JsonValueKind.String && storage.GetString() == "extern";
            bool isInline = node.TryGetProperty("inline", out JsonElement inline) && inline.GetBoolean();
            if (byName.TryGetValue(name, out CFunction? existing))
            {
                if (hasBody && (isStatic || isInline && !isExtern))
                    existing.NeedsWrapper = true;
                continue;
            }
            string type = StripTrailingAttributes(node.GetProperty("type").GetProperty("qualType").GetString()!);
            int open = CFunction.ParameterListStart(type);
            CFunction function = new()
            {
                Name = name,
                TypeSpelling = type,
                ResultSpelling = open < 0 ? type : type[..open].Trim(),
                Parameters = Inner(node).Where(child => Kind(child) == "ParmVarDecl")
                    .Select(parameter => (parameter.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "", QualType(parameter)))
                    .ToList(),
                IsVariadic = node.TryGetProperty("variadic", out JsonElement variadic) && variadic.GetBoolean(),
                NeedsWrapper = hasBody && (isStatic || isInline && !isExtern) || isStatic,
                File = file
            };
            byName[name] = function;
            model.Functions.Add(function);
        }

        model.Enums.AddRange(ownEnums);
        return model;
    }

    internal static JsonElement? FindConstantExpression(JsonElement node)
    {
        // The value is on the first ConstantExpr, which an implicit conversion (to the enum's widened type, for a
        // value outside int) may wrap.
        foreach (JsonElement child in Inner(node))
        {
            if (Kind(child) == "ConstantExpr")
                return child;
            if (Kind(child) == "ImplicitCastExpr" && FindConstantExpression(child) is { } inner)
                return inner;
        }
        return null;
    }

    private static string? OwnedTag(JsonElement typedef)
    {
        foreach (JsonElement child in Inner(typedef))
        {
            if (child.TryGetProperty("ownedTagDecl", out JsonElement owned))
                return owned.GetProperty("id").GetString();
            if (Kind(child) is "ElaboratedType" && OwnedTag(child) is { } nested)
                return nested;
        }
        return null;
    }

    public static IEnumerable<JsonElement> Inner(JsonElement node) =>
        node.TryGetProperty("inner", out JsonElement inner) ? inner.EnumerateArray() : [];

    public static string Kind(JsonElement node) =>
        node.TryGetProperty("kind", out JsonElement kind) ? kind.GetString() ?? "" : "";

    public static string QualType(JsonElement node) =>
        node.TryGetProperty("type", out JsonElement type) ? type.GetProperty("qualType").GetString() ?? "" : "";

    private static string StripTrailingAttributes(string type)
    {
        string trimmed = type.Trim();
        while (TrailingAttribute().Match(trimmed) is { Success: true } match)
            trimmed = trimmed[..match.Index].TrimEnd();
        return trimmed;
    }

    [GeneratedRegex(@"\s*__attribute__\(\(.*\)\)$")]
    private static partial Regex TrailingAttribute();

    [GeneratedRegex(@"^(?:const\s+)?(?:struct|union)\s+(?<tag>\w+)$")]
    private static partial Regex StructTag();

    // ───────────────────────────── macros ─────────────────────────────

    private async Task ReadMacrosAsync(CHeaderModel model, string work, CancellationToken cancellationToken)
    {
        string probe = Path.Combine(work, ProbeName + Extension);
        FrogProcessResult preprocessed = await clang.RunAsync(Cpp, [.. LanguageArguments, .. CommonArguments(), "-E", "-dD", probe],
            work, cancellationToken).ConfigureAwait(false);

        string? file = null;
        SortedDictionary<string, string> candidates = new(StringComparer.Ordinal);
        HashSet<string> functionNames = model.Functions.Select(function => function.Name).ToHashSet(StringComparer.Ordinal);
        foreach (string line in preprocessed.Output.Split('\n'))
        {
            if (LineMarker().Match(line) is { Success: true } marker)
            {
                file = marker.Groups["file"].Value;
                continue;
            }
            if (!line.StartsWith("#define ", StringComparison.Ordinal))
                continue;
            Match define = Define().Match(line);
            if (!define.Success || define.Groups["args"].Success)
                continue;
            string name = define.Groups["name"].Value;
            if (!IsOwn(file, name) || name.StartsWith("__", StringComparison.Ordinal))
                continue;
            string body = define.Groups["body"].Value.Trim();
            if (body.Length == 0)
            {
                model.EmptyMacros++;
                continue;
            }
            if (functionNames.Contains(body) || functionNames.Contains(name))
            {
                model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "names a function, not a value"));
                continue;
            }
            candidates[name] = body;
        }

        Dictionary<string, string> typesOf = await ProbeAsync(work, candidates.Keys.ToList(),
            (name, index) => $"extern __typeof__(({name})) froglet_probe_{index};", "froglet_probe_", cancellationToken).ConfigureAwait(false);
        List<string> integers = [];
        foreach ((string name, string body) in candidates)
        {
            if (!typesOf.TryGetValue(name, out string? expressionType))
            {
                model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "not a constant expression"));
                continue;
            }
            CType type = model.Types.Resolve(expressionType);
            if (TryString(body, out string? text, out int bytes))
            {
                if (text!.Contains('\0'))
                    model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "a string holding a NUL byte"));
                else
                    model.Constants.Add(new CConstant { Name = name, Type = "String", Literal = FrogletString(text), Origin = "#define", StringBytes = bytes });
                continue;
            }
            if (type.Kind == CTypeKind.Pointer || type.Kind == CTypeKind.Function)
            {
                Match sentinel = SentinelValue().Match(body);
                long address = 0;
                if (sentinel.Success &&
                    long.TryParse(sentinel.Groups["value"].Value.Replace(" ", ""), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out address) &&
                    address != 0)
                {
                    model.Constants.Add(new CConstant
                    {
                        Name = name, Type = "Pointer", Literal = address.ToString(CultureInfo.InvariantCulture), Origin = "#define"
                    });
                }
                else
                {
                    model.Skipped.Add(new CSkipped(name, $"#define {name} {body}",
                        address == 0 && sentinel.Success ? "NULL: pass null to a Pointer? parameter"
                            : type.Kind == CTypeKind.Pointer && type.Pointee!.IsCharacter ? "a string computed at run time, not a literal"
                            : $"a pointer value ({type.Spelling}), not a cast integer"));
                }
                continue;
            }
            if (type.Kind == CTypeKind.Scalar && CTypeResolver.IsFloating(type.Scalar!))
            {
                if (TryFloat(body, out double value))
                {
                    string literal = FloatLiteral(value);
                    model.Constants.Add(new CConstant
                    {
                        Name = name, Type = type.Scalar!, Literal = literal, CLiteral = literal + (type.Scalar == "Float32" ? "f" : ""), Origin = "#define"
                    });
                }
                else
                {
                    model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "a floating-point expression, not a literal"));
                }
                continue;
            }
            if (type.Kind == CTypeKind.Scalar && type.Scalar != "Bool")
            {
                integers.Add(name);
                continue;
            }
            model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", $"a value of type '{type.Spelling}'"));
        }

        Dictionary<string, string> values = await ProbeAsync(work, integers,
            (name, index) => $"enum {{ froglet_probe_{index} = ({name}) }};", "froglet_probe_", cancellationToken, enumValues: true).ConfigureAwait(false);
        foreach (string name in integers)
        {
            string body = candidates[name];
            CType type = model.Types.Resolve(typesOf[name]);
            if (!values.TryGetValue(name, out string? text))
            {
                model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "not an integer constant expression"));
                continue;
            }
            bool negative = text.StartsWith('-');
            string froglet = type.Scalar switch
            {
                "Int8" or "Int16" or "Int32" or "UInt8" or "UInt16" => "Int32",
                "UInt32" => "UInt32",
                "UInt64" or "CULong" => "UInt64",
                _ => "Int64"
            };
            if (froglet == "UInt64" && !long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            {
                model.Skipped.Add(new CSkipped(name, $"#define {name} {body}", "a value above Int64.MaxValue, which a Froglet literal cannot write"));
                continue;
            }
            if (froglet == "Int32" && !int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                froglet = "Int64";
            model.Constants.Add(new CConstant
            {
                Name = name,
                Type = froglet,
                Literal = text,
                CLiteral = negative || froglet is "Int32" or "Int64" ? text + "LL" : text + "ULL",
                Origin = "#define"
            });
        }
    }

    /// <summary>
    /// Compiles one probe line per name, dropping the lines clang refuses until the probe compiles, then reads the
    /// type (or the enumerator value) of each line that remained from the AST.
    /// </summary>
    private async Task<Dictionary<string, string>> ProbeAsync(string work, List<string> names, Func<string, int, string> line,
        string prefix, CancellationToken cancellationToken, bool enumValues = false)
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        if (names.Count == 0)
            return found;
        string includes = Includes();
        int firstLine = includes.Count(c => c == '\n') + 1;
        List<int> alive = Enumerable.Range(0, names.Count).ToList();
        string file = Path.Combine(work, ProbeName + "_values" + Extension);
        for (int round = 0; round < 8; round++)
        {
            StringBuilder text = new(includes);
            List<int> order = [];
            foreach (int index in alive)
            {
                text.Append(line(names[index], index)).Append('\n');
                order.Add(index);
            }
            await File.WriteAllTextAsync(file, text.ToString(), cancellationToken).ConfigureAwait(false);
            FrogProcessResult result = await clang.RunAsync(Cpp, [.. LanguageArguments, .. CommonArguments(), "-Wno-everything",
                "-Xclang", "-ast-dump=json", "-fsyntax-only", file], work, cancellationToken, allowFailure: true).ConfigureAwait(false);
            if (result.ExitCode == 0)
            {
                using JsonDocument document = JsonDocument.Parse(result.Output, new JsonDocumentOptions { MaxDepth = 4096 });
                foreach (JsonElement node in Inner(document.RootElement))
                {
                    if (enumValues && Kind(node) == "EnumDecl")
                    {
                        foreach (JsonElement constant in Inner(node))
                        {
                            string constantName = constant.GetProperty("name").GetString()!;
                            if (constantName.StartsWith(prefix, StringComparison.Ordinal) &&
                                FindConstantExpression(constant) is { } expression &&
                                expression.TryGetProperty("value", out JsonElement value))
                            {
                                found[names[int.Parse(constantName[prefix.Length..], CultureInfo.InvariantCulture)]] = value.GetString()!;
                            }
                        }
                    }
                    else if (!enumValues && Kind(node) == "VarDecl" && node.GetProperty("name").GetString() is { } variable &&
                             variable.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        JsonElement type = node.GetProperty("type");
                        string spelled = type.TryGetProperty("desugaredQualType", out JsonElement desugared)
                            ? desugared.GetString()! : type.GetProperty("qualType").GetString()!;
                        found[names[int.Parse(variable[prefix.Length..], CultureInfo.InvariantCulture)]] = spelled;
                    }
                }
                return found;
            }
            HashSet<int> failed = ClangTool.ErrorLines(result.Error, Path.GetFileName(file));
            if (failed.Count == 0)
                return found;
            alive = order.Where((_, position) => !failed.Contains(firstLine + position)).ToList();
            if (alive.Count == 0)
                return found;
        }
        return found;
    }

    [GeneratedRegex(@"^# \d+ ""(?<file>[^""]*)""")]
    private static partial Regex LineMarker();

    [GeneratedRegex(@"^#define (?<name>[A-Za-z_]\w*)(?<args>\([^)]*\))?(?<body>.*)$")]
    private static partial Regex Define();

    [GeneratedRegex(@"\)\s*\(?\s*(?<value>-?\s*\d+)[uUlL]*\s*\)?\s*\)*\s*$")]
    private static partial Regex SentinelValue();

    // ───────────────────────────── literals ─────────────────────────────

    /// <summary>A macro body made only of string literals (adjacent ones concatenated), decoded.</summary>
    public static bool TryString(string body, out string? text, out int bytes)
    {
        text = null;
        bytes = 0;
        string rest = body.Trim();
        while (rest.StartsWith('(') && rest.EndsWith(')'))
            rest = rest[1..^1].Trim();
        if (!rest.StartsWith('"'))
            return false;
        List<byte> decoded = [];
        int index = 0;
        while (index < rest.Length)
        {
            if (char.IsWhiteSpace(rest[index]))
            {
                index++;
                continue;
            }
            if (rest[index] != '"')
                return false;
            index++;
            while (index < rest.Length && rest[index] != '"')
            {
                char c = rest[index++];
                if (c != '\\')
                {
                    decoded.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
                    continue;
                }
                if (index >= rest.Length)
                    return false;
                char escape = rest[index++];
                switch (escape)
                {
                    case 'n': decoded.Add(10); break;
                    case 't': decoded.Add(9); break;
                    case 'r': decoded.Add(13); break;
                    case '0' or '1' or '2' or '3' or '4' or '5' or '6' or '7':
                    {
                        int value = escape - '0';
                        for (int digits = 1; digits < 3 && index < rest.Length && rest[index] is >= '0' and <= '7'; digits++)
                            value = value * 8 + (rest[index++] - '0');
                        decoded.Add((byte)value);
                        break;
                    }
                    case 'x':
                    {
                        int value = 0;
                        int start = index;
                        while (index < rest.Length && Uri.IsHexDigit(rest[index]))
                            value = value * 16 + Convert.ToInt32(rest[index++].ToString(), 16);
                        if (index == start)
                            return false;
                        decoded.Add((byte)value);
                        break;
                    }
                    case '\\' or '"' or '\'' or '?': decoded.Add((byte)escape); break;
                    case 'a': decoded.Add(7); break;
                    case 'b': decoded.Add(8); break;
                    case 'f': decoded.Add(12); break;
                    case 'v': decoded.Add(11); break;
                    default: return false;
                }
            }
            if (index >= rest.Length)
                return false;
            index++;
        }
        bytes = decoded.Count;
        text = Encoding.UTF8.GetString(decoded.ToArray());
        return true;
    }

    /// <summary>A String literal Froglet reads back as <paramref name="text"/>.</summary>
    public static string FrogletString(string text)
    {
        StringBuilder literal = new("\"");
        foreach (char c in text)
        {
            literal.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\t' => "\\t",
                '\r' => "\\r",
                '$' => "\\$",
                _ when c < ' ' => $"\\u{{{(int)c:X}}}",
                _ => c.ToString()
            });
        }
        return literal.Append('"').ToString();
    }

    /// <summary>A floating literal, possibly parenthesised, signed or suffixed.</summary>
    public static bool TryFloat(string body, out double value)
    {
        string text = body.Trim();
        while (text.StartsWith('(') && text.EndsWith(')'))
            text = text[1..^1].Trim();
        text = text.Replace(" ", "");
        if (text.Length > 0 && text[^1] is 'f' or 'F' or 'l' or 'L')
            text = text[..^1];
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
    }

    /// <summary>A Float literal that round-trips and that Froglet and C both read as a floating number.</summary>
    public static string FloatLiteral(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        if (text.Contains('E'))
            text = text.Replace("E", "e");
        if (!text.Contains('.') && !text.Contains('e'))
            text += ".0";
        return text;
    }
}
