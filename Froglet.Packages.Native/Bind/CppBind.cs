using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Froglet.Packages.Native.Bind;

/// <summary>A function or method of a C++ header: what the shim calls.</summary>
public sealed class CppFunction
{
    public required string Name { get; init; }

    /// <summary>The namespace path, without the class: <c>ministats</c>.</summary>
    public required string Namespace { get; init; }

    /// <summary>The class a method belongs to, or null for a free function.</summary>
    public CppClass? Class { get; init; }

    public required string ResultSpelling { get; init; }

    public required List<(string Name, string Type)> Parameters { get; init; }

    public bool IsStatic { get; init; }

    public bool IsConstructor { get; init; }

    /// <summary>A template's parameter names; empty for an ordinary function.</summary>
    public List<string> TemplateParameters { get; init; } = [];

    public string QualifiedName => (Class is not null ? Class.QualifiedName : Namespace.Length > 0 ? Namespace : "") is { Length: > 0 } scope
        ? scope + "::" + Name : Name;

    /// <summary>How overload rules and decisions name it: <c>ministats::Bag::add(std::int64_t)</c>.</summary>
    public string Signature => $"{QualifiedName}({string.Join(", ", Parameters.Select(parameter => parameter.Type))})";
}

/// <summary>A class of a C++ header, bound as a handle.</summary>
public sealed class CppClass
{
    public required string Name { get; init; }

    public required string QualifiedName { get; init; }

    public List<CppFunction> Constructors { get; } = [];

    public List<CppFunction> Methods { get; } = [];

    public bool DestructorIsPublic { get; set; } = true;

    public bool IsAbstract { get; set; }
}

/// <summary>Everything frog bind read from C++ headers.</summary>
public sealed class CppModel
{
    public List<CppClass> Classes { get; } = [];

    public List<CppFunction> Functions { get; } = [];

    public List<CppFunction> Templates { get; } = [];

    public List<(string Name, string QualifiedName, bool Scoped, List<(string Name, long Value)> Constants)> Enums { get; } = [];

    public List<CSkipped> Skipped { get; } = [];
}

/// <summary>
/// Reads C++ headers through clang: the public classes, free functions, function templates and enums of the
/// library's namespaces (the prefixes, or the namespaces the headers open). Only what the shim can call is kept;
/// everything else is listed as skipped.
/// </summary>
public sealed partial class CppHeaderReader(ClangTool clang, FrogBindSettings settings, string packageDirectory)
{
    public const string Standard = "-std=c++20";

    public async Task<CppModel> ReadAsync(FrogBindRules rules, CancellationToken cancellationToken)
    {
        List<string> namespaces = settings.Prefixes.Count > 0 ? [.. settings.Prefixes.Select(prefix => prefix.TrimEnd(':'))] : Namespaces();
        if (namespaces.Count == 0)
        {
            throw new FrogBindException("frog bind reads a C++ library's namespace, and the headers open none.",
                "Name the namespace to bind with --prefix <namespace>.");
        }
        string work = Directory.CreateTempSubdirectory("frog-bind").FullName;
        CppModel model = new();
        try
        {
            string probe = Path.Combine(work, "froglet_bind_probe.cpp");
            StringBuilder includes = new();
            foreach (string header in settings.Headers)
                includes.Append("#include ").Append(settings.ProbeInclude(header, packageDirectory)).Append('\n');
            await File.WriteAllTextAsync(probe, includes.ToString(), cancellationToken).ConfigureAwait(false);
            foreach (string space in namespaces)
            {
                List<string> arguments = ["-x", "c++", Standard, "-ferror-limit=0", "-Wno-pragma-once-outside-header"];
                foreach (string directory in settings.IncludeDirectories)
                    arguments.Add("-I" + Path.GetFullPath(directory, packageDirectory));
                foreach (string define in settings.Defines)
                    arguments.Add("-D" + define);
                arguments.AddRange(["-Xclang", "-ast-dump=json", "-Xclang", "-ast-dump-filter", "-Xclang", space, "-fsyntax-only", probe]);
                FrogProcessResult result = await clang.RunAsync(true, arguments, work, cancellationToken).ConfigureAwait(false);
                foreach (JsonElement root in Documents(result.Output))
                {
                    if (CHeaderReader.Kind(root) == "NamespaceDecl" && root.TryGetProperty("name", out JsonElement name) && name.GetString() == space)
                        ReadNamespace(root, space, model);
                }
            }
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // Left behind: not a failure.
            }
        }
        _ = rules;
        return model;
    }

    /// <summary>The namespaces the headers open at file scope, read from their text.</summary>
    private List<string> Namespaces()
    {
        SortedSet<string> found = new(StringComparer.Ordinal);
        foreach (string header in settings.Headers)
        {
            string path = settings.HeaderPath(header, packageDirectory);
            if (!File.Exists(path))
                throw new FrogBindException($"The header '{header}' does not exist.");
            // Only the namespaces at file scope: a nested one is read with the namespace that contains it.
            string text = CommentOrLiteral().Replace(File.ReadAllText(path), " ");
            int depth = 0;
            int position = 0;
            foreach (Match match in NamespacePattern().Matches(text))
            {
                for (; position < match.Index; position++)
                    depth += text[position] == '{' ? 1 : text[position] == '}' ? -1 : 0;
                if (depth == 0)
                    found.Add(match.Groups["name"].Value);
            }
        }
        found.RemoveWhere(name => name is "std" or "detail" or "internal");
        return [.. found];
    }

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/|""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*'", RegexOptions.Singleline)]
    private static partial Regex CommentOrLiteral();

    [GeneratedRegex(@"\bnamespace\s+(?<name>[A-Za-z_]\w*)\s*\{")]
    private static partial Regex NamespacePattern();

    private static IEnumerable<JsonElement> Documents(string output)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(output);
        List<JsonElement> roots = [];
        Utf8JsonReader reader = new(bytes, new JsonReaderOptions { AllowMultipleValues = true, MaxDepth = 4096 });
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                continue;
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            roots.Add(document.RootElement.Clone());
        }
        return roots;
    }

    private static void ReadNamespace(JsonElement node, string path, CppModel model)
    {
        foreach (JsonElement child in CHeaderReader.Inner(node))
        {
            string kind = CHeaderReader.Kind(child);
            string name = child.TryGetProperty("name", out JsonElement nameElement) ? nameElement.GetString() ?? "" : "";
            if (child.TryGetProperty("isImplicit", out JsonElement implicitElement) && implicitElement.GetBoolean())
                continue;
            switch (kind)
            {
                case "NamespaceDecl":
                    if (name.Length > 0 && name is not ("detail" or "internal" or "impl"))
                        ReadNamespace(child, path + "::" + name, model);
                    break;
                case "CXXRecordDecl" when child.TryGetProperty("completeDefinition", out JsonElement complete) && complete.GetBoolean() && name.Length > 0:
                    ReadClass(child, path, name, model);
                    break;
                case "FunctionDecl":
                    if (!name.StartsWith("operator", StringComparison.Ordinal) && Function(child, path, null) is { } function)
                    {
                        if (model.Functions.Any(existing => existing.Signature == function.Signature))
                            break;
                        model.Functions.Add(function);
                    }
                    break;
                case "FunctionTemplateDecl":
                {
                    List<string> parameters = CHeaderReader.Inner(child).Where(item => CHeaderReader.Kind(item) == "TemplateTypeParmDecl")
                        .Select(item => item.TryGetProperty("name", out JsonElement parameter) ? parameter.GetString() ?? "" : "").ToList();
                    JsonElement? templated = CHeaderReader.Inner(child).Where(item => CHeaderReader.Kind(item) == "FunctionDecl").Cast<JsonElement?>().FirstOrDefault();
                    if (templated is { } declaration && Function(declaration, path, null, parameters) is { } template)
                        model.Templates.Add(template);
                    model.Skipped.Add(new CSkipped(path + "::" + name, $"template <{string.Join(", ", parameters.Select(p => "class " + p))}> {path}::{name}",
                        "a function template: an 'instantiate' rule binds an instantiation of it"));
                    break;
                }
                case "ClassTemplateDecl":
                    model.Skipped.Add(new CSkipped(path + "::" + name, $"template class {path}::{name}", "a class template"));
                    break;
                case "EnumDecl" when name.Length > 0:
                {
                    bool scoped = child.TryGetProperty("scopedEnumTag", out _);
                    List<(string, long)> constants = [];
                    long next = 0;
                    foreach (JsonElement constant in CHeaderReader.Inner(child).Where(item => CHeaderReader.Kind(item) == "EnumConstantDecl"))
                    {
                        long value = next;
                        // An explicit value is a ConstantExpr, which a conversion to the enum's type may wrap.
                        if (CHeaderReader.FindConstantExpression(constant) is { } expression &&
                            expression.TryGetProperty("value", out JsonElement text))
                        {
                            long.TryParse(text.GetString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
                        }
                        constants.Add((constant.GetProperty("name").GetString()!, value));
                        next = value + 1;
                    }
                    model.Enums.Add((name, path + "::" + name, scoped, constants));
                    break;
                }
            }
        }
    }

    private static void ReadClass(JsonElement node, string path, string name, CppModel model)
    {
        bool isClass = node.TryGetProperty("tagUsed", out JsonElement tag) && tag.GetString() == "class";
        CppClass declared = new() { Name = name, QualifiedName = path + "::" + name };
        string access = isClass ? "private" : "public";
        foreach (JsonElement member in CHeaderReader.Inner(node))
        {
            string kind = CHeaderReader.Kind(member);
            if (kind == "AccessSpecDecl")
            {
                access = member.GetProperty("access").GetString()!;
                continue;
            }
            bool isImplicit = member.TryGetProperty("isImplicit", out JsonElement implicitElement) && implicitElement.GetBoolean();
            bool deleted = member.TryGetProperty("explicitlyDeleted", out JsonElement deletedElement) && deletedElement.GetBoolean();
            if (member.TryGetProperty("pure", out JsonElement pure) && pure.GetBoolean())
                declared.IsAbstract = true;
            string memberName = member.TryGetProperty("name", out JsonElement memberNameElement) ? memberNameElement.GetString() ?? "" : "";
            switch (kind)
            {
                case "CXXDestructorDecl":
                    if (access != "public" && !isImplicit || deleted)
                        declared.DestructorIsPublic = false;
                    break;
                case "CXXConstructorDecl" when access == "public" && !isImplicit && !deleted:
                {
                    CppFunction? constructor = Function(member, path, declared, isConstructor: true);
                    if (constructor is null)
                        break;
                    // Copy and move constructors are how C++ copies; the handle has no use for them.
                    if (constructor.Parameters.Count == 1 && Regex.IsMatch(constructor.Parameters[0].Type, $@"^(const\s+)?({Regex.Escape(name)}|{Regex.Escape(declared.QualifiedName)})\s*&&?$"))
                        break;
                    declared.Constructors.Add(constructor);
                    break;
                }
                case "CXXMethodDecl" when access == "public" && !isImplicit && !deleted:
                    if (memberName.StartsWith("operator", StringComparison.Ordinal))
                    {
                        model.Skipped.Add(new CSkipped(declared.QualifiedName + "::" + memberName, declared.QualifiedName + "::" + memberName, "an operator"));
                        break;
                    }
                    if (Function(member, path, declared) is { } method)
                        declared.Methods.Add(method);
                    break;
                case "FunctionTemplateDecl" when access == "public":
                    model.Skipped.Add(new CSkipped(declared.QualifiedName + "::" + memberName, $"template {declared.QualifiedName}::{memberName}", "a member template"));
                    break;
                case "FieldDecl" when access == "public":
                    model.Skipped.Add(new CSkipped(declared.QualifiedName + "::" + memberName, $"{CHeaderReader.QualType(member)} {declared.QualifiedName}::{memberName}",
                        "a public field: a handle exposes methods only (add a getter in C++, or bind it by hand)"));
                    break;
                case "CXXRecordDecl" when !isImplicit && access == "public" && memberName.Length > 0:
                    model.Skipped.Add(new CSkipped(declared.QualifiedName + "::" + memberName, $"class {declared.QualifiedName}::{memberName}", "a nested class"));
                    break;
            }
        }
        model.Classes.Add(declared);
    }

    private static CppFunction? Function(JsonElement node, string path, CppClass? owner, List<string>? templateParameters = null,
        bool isConstructor = false)
    {
        string type = CHeaderReader.QualType(node);
        int open = CFunction.ParameterListStart(type);
        string result = open < 0 ? "void" : type[..open].Trim();
        return new CppFunction
        {
            Name = node.GetProperty("name").GetString()!,
            Namespace = path,
            Class = owner,
            ResultSpelling = isConstructor ? "void" : result,
            Parameters = CHeaderReader.Inner(node).Where(child => CHeaderReader.Kind(child) == "ParmVarDecl")
                .Select(parameter => (parameter.TryGetProperty("name", out JsonElement n) ? n.GetString() ?? "" : "", CHeaderReader.QualType(parameter)))
                .ToList(),
            IsStatic = node.TryGetProperty("storageClass", out JsonElement storage) && storage.GetString() == "static",
            IsConstructor = isConstructor,
            TemplateParameters = templateParameters ?? []
        };
    }
}

/// <summary>What a C++ type is, for the shim: how it crosses the <c>extern "C"</c> boundary.</summary>
public enum CppTypeKind
{
    Void,
    Scalar,
    Enum,
    CString,
    String,
    StringView,
    Vector,
    Span,
    Class,
    ClassPointer,
    Unsupported
}

/// <summary>A classified C++ type.</summary>
public sealed record CppType(CppTypeKind Kind, string Spelling, string? Scalar = null, CppClass? Class = null, string? CppElement = null,
    bool IsReference = false, bool IsConst = false, string? Reason = null);

/// <summary>
/// Decides how each public class, method and function of a C++ library crosses into Froglet, through a generated shim
/// of <c>extern "C"</c> functions that never let an exception out (<c>froglet::guard</c>, FROGLET_SPEC.md §14.6.4).
/// </summary>
public sealed partial class CppBindPlanner(FrogBindSettings settings, FrogBindRules rules, CppModel model)
{
    private readonly BindPlan _plan = new() { Settings = settings };
    private readonly Dictionary<CppClass, PlannedHandle> _handles = [];
    private readonly SortedDictionary<string, string> _vectors = new(StringComparer.Ordinal);
    private readonly HashSet<string> _symbols = new(StringComparer.Ordinal);
    private bool _usesStrings;

    private string Lib => settings.Library;

    public BindPlan Plan()
    {
        foreach (CppClass declared in model.Classes.OrderBy(declared => declared.QualifiedName, StringComparer.Ordinal))
        {
            if (Skip(declared.QualifiedName) || Skip(declared.Name))
            {
                _plan.Skipped.Add(new CSkipped(declared.QualifiedName, "class " + declared.QualifiedName, "a skip rule"));
                continue;
            }
            if (!declared.DestructorIsPublic)
            {
                _plan.Skipped.Add(new CSkipped(declared.QualifiedName, "class " + declared.QualifiedName, "its destructor is not public, so a handle could not release it"));
                continue;
            }
            string name = model.Classes.Count(other => other.Name == declared.Name) > 1
                ? BindNames.TypeName(declared.QualifiedName.Replace("::", "_"), [])
                : BindNames.TypeName(declared.Name, []);
            _handles[declared] = new PlannedHandle(name, declared.QualifiedName, $"{Lib}_{declared.Name}_free");
        }
        foreach (CppClass declared in model.Classes.Where(_handles.ContainsKey).OrderBy(declared => declared.QualifiedName, StringComparer.Ordinal))
            PlanClass(declared);
        foreach (IGrouping<string, CppFunction> group in model.Functions.GroupBy(function => function.QualifiedName).OrderBy(group => group.Key, StringComparer.Ordinal))
            PlanOverloads(group.ToList(), function => $"{Lib}_{function.Name}");
        PlanInstantiations();
        PlanEnums();
        _plan.Skipped.AddRange(model.Skipped.Where(skipped => !_plan.Skipped.Any(planned => planned.Name == skipped.Name)));
        _plan.Handles.AddRange(_handles.Values.OrderBy(handle => handle.Name, StringComparer.Ordinal));
        foreach ((string scalar, string handle) in _vectors)
            AddVectorSupport(scalar, handle);
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = $"{Lib}_take_error",
            Symbol = $"{Lib}_take_error",
            Parameters = [],
            Result = "Int64",
            Library = Lib,
            Comment = "the code of the last C++ exception a shim function caught on this thread, 0 for none; cleared as it is read",
            CheckName = $"{Lib}_take_error",
            CheckType = "std::int64_t() noexcept"
        });
        _plan.ShimLibrary = Lib;
        _plan.ShimPrologue = Prologue();
        _plan.FacadeBody = Facade();
        ReportRules();
        return _plan;
    }

    private bool Skip(string name)
    {
        BindRule? rule = rules.OfKind("skip").FirstOrDefault(rule => rule[0] == name);
        if (rule is not null)
            rule.Used = true;
        return rule is not null;
    }

    // ───────────────────────────── classes and functions ─────────────────────────────

    private void PlanClass(CppClass declared)
    {
        PlannedHandle handle = _handles[declared];
        if (declared.IsAbstract)
            _plan.Skipped.Add(new CSkipped(declared.QualifiedName + "::" + declared.Name, $"{declared.QualifiedName}::{declared.Name}(...)", "an abstract class has no constructor to call"));
        else
            PlanOverloads(declared.Constructors, _ => $"{Lib}_{declared.Name}_new");
        foreach (IGrouping<string, CppFunction> group in declared.Methods.GroupBy(method => method.Name).OrderBy(group => group.Key, StringComparer.Ordinal))
            PlanOverloads(group.ToList(), method => $"{Lib}_{declared.Name}_{method.Name}");
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = handle.Close,
            Symbol = handle.Close,
            Parameters = ["self: " + handle.Name],
            Library = Lib,
            Comment = $"releases a {handle.Name}, as dispose() does",
            CheckName = handle.Close,
            CheckType = $"void({declared.QualifiedName} *) noexcept",
            Shim = $"FROGLET_EXPORT void {handle.Close}({declared.QualifiedName} *self) noexcept {{\n    delete self;\n}}\n"
        });
    }

    /// <summary>Functions of one name: one gets the plain symbol, several the overload rules' suffixes, else _1, _2….</summary>
    private void PlanOverloads(List<CppFunction> functions, Func<CppFunction, string> symbol)
    {
        List<CppFunction> kept = functions.Where(function => !Skip(function.Signature) && !Skip(function.QualifiedName)).ToList();
        foreach (CppFunction function in functions.Except(kept))
            _plan.Skipped.Add(new CSkipped(function.Signature, function.Signature, "a skip rule"));
        for (int index = 0; index < kept.Count; index++)
        {
            CppFunction function = kept[index];
            string name = symbol(function);
            if (kept.Count > 1)
            {
                BindRule? overload = rules.OfKind("overload").FirstOrDefault(rule => Normalize(rule.Rest[..rule.Rest.LastIndexOf(' ')]) == Normalize(function.Signature));
                string suffix;
                if (overload is not null)
                {
                    overload.Used = true;
                    suffix = overload.Arguments[^1].Text;
                }
                else
                {
                    suffix = "_" + (index + 1).ToString(CultureInfo.InvariantCulture);
                    _plan.Decisions.Add($"overload {function.Signature} {suffix}  # default: overload {index + 1} of {kept.Count}, in declaration order");
                }
                name += suffix.StartsWith('_') ? suffix : "_" + suffix;
            }
            PlanFunction(function, name, function.TemplateParameters.Count == 0 ? null : []);
        }
    }

    private static string Normalize(string signature) => Regex.Replace(signature, @"\s+", "");

    private void PlanInstantiations()
    {
        foreach (BindRule rule in rules.OfKind("instantiate"))
        {
            string text = rule.Rest[..rule.Rest.LastIndexOf(" as ", StringComparison.Ordinal)].Trim();
            string alias = rule.Arguments[^1].Text;
            int angle = text.IndexOf('<');
            string templateName = text[..angle].Trim();
            List<string> arguments = SplitArguments(text[(angle + 1)..text.LastIndexOf('>')]);
            CppFunction? template = model.Templates.FirstOrDefault(candidate => candidate.QualifiedName == templateName || candidate.Name == templateName);
            if (template is null)
            {
                string? close = FrogBindRules.Closest(templateName, model.Templates.Select(candidate => candidate.QualifiedName));
                rules.Report(rule, 0, $"'{templateName}' is not a function template of the headers" + (close is null ? "" : $"; did you mean '{close}'?"));
                continue;
            }
            if (arguments.Count != template.TemplateParameters.Count)
            {
                rules.Report(rule, 0, $"{template.QualifiedName} takes {template.TemplateParameters.Count} template argument(s), not {arguments.Count}");
                continue;
            }
            rule.Used = true;
            string Substitute(string type)
            {
                for (int index = 0; index < arguments.Count; index++)
                    type = Regex.Replace(type, $@"\b{Regex.Escape(template.TemplateParameters[index])}\b", arguments[index]);
                return type;
            }
            CppFunction instance = new()
            {
                Name = template.Name,
                Namespace = template.Namespace,
                Class = template.Class,
                ResultSpelling = Substitute(template.ResultSpelling),
                Parameters = template.Parameters.Select(parameter => (parameter.Name, Substitute(parameter.Type))).ToList(),
                IsStatic = template.IsStatic
            };
            _plan.Skipped.RemoveAll(skipped => skipped.Name == template.QualifiedName);
            model.Skipped.RemoveAll(skipped => skipped.Name == template.QualifiedName);
            PlanFunction(instance, $"{Lib}_{alias}", arguments);
        }
    }

    private static List<string> SplitArguments(string text)
    {
        List<string> parts = [];
        int depth = 0;
        int start = 0;
        for (int index = 0; index < text.Length; index++)
        {
            if (text[index] == '<') depth++;
            else if (text[index] == '>') depth--;
            else if (text[index] == ',' && depth == 0)
            {
                parts.Add(text[start..index].Trim());
                start = index + 1;
            }
        }
        parts.Add(text[start..].Trim());
        return parts;
    }

    private void PlanFunction(CppFunction function, string symbol, List<string>? templateArguments)
    {
        if (!_symbols.Add(symbol))
        {
            _plan.Skipped.Add(new CSkipped(function.Signature, function.Signature, $"its C name {symbol} is taken: an overload or rename rule gives it another"));
            return;
        }
        if (rules.OfKind("rename").FirstOrDefault(rule => rule[0] == symbol) is { } rename)
            rename.Used = true;
        List<string> frogletParameters = [];
        List<string> cParameters = [];
        List<string> arguments = [];
        HashSet<string> names = new(StringComparer.Ordinal);
        string call;
        PlannedHandle? owner = function.Class is not null && !function.IsStatic && !function.IsConstructor ? _handles[function.Class] : null;
        if (owner is not null)
        {
            names.Add("self");
            frogletParameters.Add("self: " + owner.Name);
            cParameters.Add($"{function.Class!.QualifiedName} *self");
        }
        for (int index = 0; index < function.Parameters.Count; index++)
        {
            (string cName, string spelling) = function.Parameters[index];
            string name = BindNames.Parameter(cName, index, names);
            CppType type = Classify(spelling);
            switch (type.Kind)
            {
                case CppTypeKind.Scalar:
                    Note(type);
                    frogletParameters.Add($"{name}: {type.Scalar}");
                    cParameters.Add($"{CElement(type.Scalar!)} {name}");
                    arguments.Add($"static_cast<{type.CppElement}>({name})");
                    break;
                case CppTypeKind.Enum:
                    frogletParameters.Add($"{name}: Int32");
                    cParameters.Add($"std::int32_t {name}");
                    arguments.Add($"static_cast<{type.CppElement}>({name})");
                    break;
                case CppTypeKind.CString:
                    frogletParameters.Add($"{name}: String?");
                    cParameters.Add($"const char *{name}");
                    arguments.Add(name);
                    break;
                case CppTypeKind.String or CppTypeKind.StringView:
                {
                    string length = BindNames.Parameter(name + "_length", index, names);
                    frogletParameters.Add($"{name}: String");
                    frogletParameters.Add($"{length}: UInt64");
                    cParameters.Add($"const char *{name}");
                    cParameters.Add($"std::uint64_t {length}");
                    arguments.Add(type.Kind == CppTypeKind.String
                        ? $"std::string({name}, static_cast<std::size_t>({length}))"
                        : $"std::string_view({name}, static_cast<std::size_t>({length}))");
                    _plan.Decisions.Add($"# {function.Signature}: '{cName}' is a {spelling}: two parameters, the text and its UTF-8 length (pass text.utf8Length)");
                    break;
                }
                case CppTypeKind.Vector or CppTypeKind.Span:
                {
                    Note(type);
                    string element = CElement(type.Scalar!);
                    frogletParameters.Add($"{name}: List<{type.Scalar}>");
                    cParameters.Add($"const {element} *{name}");
                    cParameters.Add($"std::size_t {name}_count");
                    arguments.Add(type.Kind == CppTypeKind.Vector
                        ? $"std::vector<{type.CppElement}>({name}, {name} + {name}_count)"
                        : $"std::span<const {element}>({name}, {name}_count)");
                    break;
                }
                case CppTypeKind.Class or CppTypeKind.ClassPointer when _handles.TryGetValue(type.Class!, out PlannedHandle? handle):
                    frogletParameters.Add($"{name}: {handle.Name}");
                    cParameters.Add($"{type.Class!.QualifiedName} *{name}");
                    arguments.Add(type.Kind == CppTypeKind.ClassPointer ? name : $"*{name}");
                    break;
                default:
                    _plan.Skipped.Add(new CSkipped(function.Signature, function.Signature,
                        $"the parameter '{cName}' of type '{spelling}'" + (type.Reason is null ? "" : ": " + type.Reason)));
                    return;
            }
        }

        string target = function.IsConstructor ? $"new {function.Class!.QualifiedName}"
            : owner is not null ? $"self->{function.Name}"
            : function.Class is not null ? $"{function.Class.QualifiedName}::{function.Name}"
            : $"{(function.Namespace.Length > 0 ? function.Namespace + "::" : "")}{function.Name}{(templateArguments is { Count: > 0 } ? $"<{string.Join(", ", templateArguments)}>" : "")}";
        call = $"{target}({string.Join(", ", arguments)})";

        string cResult;
        string? frogletResult;
        string? free = null;
        string? comment = null;
        string body;
        if (function.IsConstructor)
        {
            PlannedHandle handle = _handles[function.Class!];
            cResult = $"{function.Class!.QualifiedName} *";
            frogletResult = handle.Name + "?";
            body = $"return froglet::guard([&]() -> {cResult} {{ return {call}; }}, static_cast<{cResult}>(nullptr));";
        }
        else
        {
            CppType result = Classify(function.ResultSpelling);
            switch (result.Kind)
            {
                case CppTypeKind.Void:
                    cResult = "void";
                    frogletResult = null;
                    body = $"froglet::guard([&] {{ {call}; }});";
                    break;
                case CppTypeKind.Scalar or CppTypeKind.Enum:
                {
                    string scalar = result.Kind == CppTypeKind.Enum ? "Int32" : result.Scalar!;
                    Note(result);
                    cResult = CElement(scalar);
                    frogletResult = scalar;
                    body = $"return froglet::guard([&] {{ return static_cast<{cResult}>({call}); }}, {cResult}{{}});";
                    break;
                }
                case CppTypeKind.String or CppTypeKind.StringView:
                    _usesStrings = true;
                    cResult = "char *";
                    frogletResult = "String?";
                    free = $"{Lib}_string_free";
                    body = $"return froglet::guard([&]() -> char * {{ return {Lib}_copy_string({call}); }}, static_cast<char *>(nullptr));";
                    break;
                case CppTypeKind.CString:
                    cResult = "const char *";
                    frogletResult = "String?";
                    comment = "borrowed: the library keeps the text";
                    body = $"return froglet::guard([&]() -> const char * {{ return {call}; }}, static_cast<const char *>(nullptr));";
                    break;
                case CppTypeKind.Vector:
                {
                    Note(result);
                    string handleName = Vector(result.Scalar!);
                    string vector = $"std::vector<{CElement(result.Scalar!)}>";
                    cResult = vector + " *";
                    frogletResult = handleName + "?";
                    body = $"return froglet::guard([&]() -> {cResult} {{ auto values = {call}; return new {vector}(values.begin(), values.end()); }}, static_cast<{cResult}>(nullptr));";
                    _plan.Decisions.Add($"# {function.Signature}: its {function.ResultSpelling} comes back as a {handleName} (size, copy, then dispose)");
                    break;
                }
                case CppTypeKind.Class when !result.IsReference && _handles.TryGetValue(result.Class!, out PlannedHandle? handle):
                    cResult = $"{result.Class!.QualifiedName} *";
                    frogletResult = handle.Name + "?";
                    body = $"return froglet::guard([&]() -> {cResult} {{ return new {result.Class.QualifiedName}({call}); }}, static_cast<{cResult}>(nullptr));";
                    break;
                default:
                    _plan.Skipped.Add(new CSkipped(function.Signature, $"{function.ResultSpelling} {function.Signature}",
                        $"returns '{function.ResultSpelling}'" + (result.Reason is null ? "" : ": " + result.Reason)));
                    return;
            }
        }

        string declarator = cResult.EndsWith('*') ? $"{cResult}{symbol}" : $"{cResult} {symbol}";
        string shim = $"FROGLET_EXPORT {declarator}({string.Join(", ", cParameters)}) noexcept {{\n    {body}\n}}\n";
        string froglet = rules.OfKind("rename").FirstOrDefault(rule => rule[0] == symbol) is { } renamed ? renamed[1] : symbol;
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = froglet,
            Symbol = symbol,
            Parameters = frogletParameters,
            Result = frogletResult,
            Free = free,
            Comment = comment ?? $"{(function.IsConstructor ? "new " : "")}{function.Signature}",
            Library = Lib,
            CheckName = symbol,
            CheckType = $"{cResult}({string.Join(", ", cParameters.Select(parameter => StripName(parameter)))}) noexcept",
            Shim = shim
        });
    }

    private static string StripName(string parameter) => Regex.Replace(parameter, @"\s*\b[A-Za-z_]\w*$", "").Trim();

    private void PlanEnums()
    {
        foreach ((string name, string qualified, bool scoped, List<(string Name, long Value)> constants) in model.Enums.OrderBy(e => e.QualifiedName, StringComparer.Ordinal))
        {
            if (Skip(qualified) || Skip(name))
                continue;
            foreach ((string constant, long value) in constants)
            {
                string frogletName = scoped ? $"{name}_{constant}" : constant;
                string cName = scoped ? $"{qualified}::{constant}" : $"{qualified[..qualified.LastIndexOf("::", StringComparison.Ordinal)]}::{constant}";
                string type = value is >= int.MinValue and <= int.MaxValue ? "Int32" : "Int64";
                string literal = value.ToString(CultureInfo.InvariantCulture);
                _plan.Constants.Add(new PlannedConstant(frogletName, type, literal, $"static_cast<long long>({cName}) == {literal}LL", null));
            }
        }
        _plan.Constants.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
    }

    // ───────────────────────────── types ─────────────────────────────

    private static readonly Dictionary<string, string> Scalars = new(StringComparer.Ordinal)
    {
        ["bool"] = "Bool", ["char"] = "Int8", ["signed char"] = "Int8", ["unsigned char"] = "UInt8",
        ["short"] = "Int16", ["unsigned short"] = "UInt16", ["int"] = "Int32", ["unsigned int"] = "UInt32", ["unsigned"] = "UInt32",
        ["long"] = "CLong", ["unsigned long"] = "CULong", ["long long"] = "Int64", ["unsigned long long"] = "UInt64",
        ["float"] = "Float32", ["double"] = "Float",
        ["int8_t"] = "Int8", ["int16_t"] = "Int16", ["int32_t"] = "Int32", ["int64_t"] = "Int64",
        ["uint8_t"] = "UInt8", ["uint16_t"] = "UInt16", ["uint32_t"] = "UInt32", ["uint64_t"] = "UInt64",
        ["size_t"] = "UInt64", ["ptrdiff_t"] = "Int64", ["intptr_t"] = "Int64", ["uintptr_t"] = "UInt64"
    };

    public CppType Classify(string spelling)
    {
        string text = Regex.Replace(spelling.Trim(), @"\s+", " ");
        text = text.Replace("std::__cxx11::", "std::").Replace("std::__1::", "std::").Replace("class ", "").Replace("struct ", "").Replace("enum ", "");
        bool reference = false;
        if (text.EndsWith("&&", StringComparison.Ordinal))
            text = text[..^2].Trim();
        else if (text.EndsWith('&'))
        {
            reference = true;
            text = text[..^1].Trim();
        }
        bool isConst = text.StartsWith("const ", StringComparison.Ordinal) || text.EndsWith(" const", StringComparison.Ordinal);
        string bare = Regex.Replace(text, @"(^const\s+)|(\s+const$)", "").Trim();
        if (bare == "void")
            return new CppType(CppTypeKind.Void, spelling);
        if (bare.EndsWith('*'))
        {
            string pointee = Regex.Replace(bare[..^1].Trim(), @"(^const\s+)|(\s+const$)", "").Trim();
            if (pointee == "char" && (bare.StartsWith("const", StringComparison.Ordinal) || text.StartsWith("const ", StringComparison.Ordinal)))
                return new CppType(CppTypeKind.CString, spelling);
            if (FindClass(pointee) is { } pointed)
                return new CppType(CppTypeKind.ClassPointer, spelling, Class: pointed);
            return new CppType(CppTypeKind.Unsupported, spelling, Reason: "a raw pointer");
        }
        string scalarName = bare.StartsWith("std::", StringComparison.Ordinal) ? bare[5..] : bare;
        if (Scalars.TryGetValue(scalarName, out string? scalar))
            return new CppType(CppTypeKind.Scalar, spelling, scalar, CppElement: bare, IsReference: reference, IsConst: isConst);
        if (bare is "std::string" or "std::basic_string<char>" || bare.StartsWith("std::basic_string<char,", StringComparison.Ordinal))
            return reference && !isConst
                ? new CppType(CppTypeKind.Unsupported, spelling, Reason: "a std::string the function may change")
                : new CppType(CppTypeKind.String, spelling, IsReference: reference, IsConst: isConst);
        if (bare is "std::string_view" or "std::basic_string_view<char>" || bare.StartsWith("std::basic_string_view<char,", StringComparison.Ordinal))
            return new CppType(CppTypeKind.StringView, spelling);
        if (Match(bare, "std::vector") is { } vectorElement)
        {
            if (reference && !isConst)
                return new CppType(CppTypeKind.Unsupported, spelling, Reason: "a std::vector the function may change");
            string element = vectorElement.StartsWith("std::", StringComparison.Ordinal) ? vectorElement[5..] : vectorElement;
            if (Scalars.TryGetValue(element, out string? elementScalar) && elementScalar != "Bool")
                return new CppType(CppTypeKind.Vector, spelling, elementScalar, CppElement: vectorElement);
            return new CppType(CppTypeKind.Unsupported, spelling, Reason: "a vector of something other than numbers");
        }
        if (Match(bare, "std::span") is { } spanElement)
        {
            string element = Regex.Replace(spanElement.Split(',')[0], @"^const\s+", "").Trim();
            string key = element.StartsWith("std::", StringComparison.Ordinal) ? element[5..] : element;
            if (spanElement.TrimStart().StartsWith("const", StringComparison.Ordinal) && Scalars.TryGetValue(key, out string? elementScalar) && elementScalar != "Bool")
                return new CppType(CppTypeKind.Span, spelling, elementScalar, CppElement: element);
            return new CppType(CppTypeKind.Unsupported, spelling, Reason: "a span the function may write through, or of something other than numbers");
        }
        if (model.Enums.FirstOrDefault(candidate => candidate.QualifiedName == bare || candidate.Name == bare ||
                                                     candidate.QualifiedName.EndsWith("::" + bare, StringComparison.Ordinal)) is { Name: not null } enumeration)
            return new CppType(CppTypeKind.Enum, spelling, "Int32", CppElement: enumeration.QualifiedName);
        if (FindClass(bare) is { } found)
        {
            if (reference && !isConst)
                return new CppType(CppTypeKind.Class, spelling, Class: found, IsReference: true);
            return new CppType(CppTypeKind.Class, spelling, Class: found, IsReference: reference, IsConst: isConst);
        }
        return new CppType(CppTypeKind.Unsupported, spelling, Reason: "a type frog bind cannot pass to C");
    }

    private CppClass? FindClass(string name) =>
        model.Classes.FirstOrDefault(candidate => candidate.QualifiedName == name || candidate.Name == name ||
                                                  candidate.QualifiedName.EndsWith("::" + name, StringComparison.Ordinal));

    /// <summary>The element of <c>std::vector&lt;T&gt;</c> or <c>std::vector&lt;T, std::allocator&lt;T&gt;&gt;</c>.</summary>
    private static string? Match(string type, string template)
    {
        if (!type.StartsWith(template + "<", StringComparison.Ordinal) || !type.EndsWith('>'))
            return null;
        List<string> arguments = SplitArguments(type[(template.Length + 1)..^1]);
        return template == "std::span" ? string.Join(",", arguments) : arguments[0];
    }

    private static string CElement(string scalar) => scalar switch
    {
        "Bool" => "bool",
        "Int8" => "std::int8_t",
        "Int16" => "std::int16_t",
        "Int32" => "std::int32_t",
        "Int64" => "std::int64_t",
        "UInt8" => "std::uint8_t",
        "UInt16" => "std::uint16_t",
        "UInt32" => "std::uint32_t",
        "UInt64" => "std::uint64_t",
        "CLong" => "long",
        "CULong" => "unsigned long",
        "Float32" => "float",
        _ => "double"
    };

    private void Note(CppType type)
    {
        if (type.Scalar is { } scalar && type.CppElement is { } spelling && type.Kind is CppTypeKind.Scalar or CppTypeKind.Vector or CppTypeKind.Span)
            _plan.ScalarSpellings[spelling] = scalar;
    }

    private string Vector(string scalar)
    {
        if (!_vectors.TryGetValue(scalar, out string? name))
            _vectors[scalar] = name = scalar + "Vector";
        return name;
    }

    private void AddVectorSupport(string scalar, string handle)
    {
        string element = CElement(scalar);
        string vector = $"std::vector<{element}>";
        string prefix = $"{Lib}_{scalar.ToLowerInvariant()}_vector";
        _plan.Handles.Add(new PlannedHandle(handle, vector, prefix + "_free"));
        _plan.Handles.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = prefix + "_free", Symbol = prefix + "_free", Parameters = ["self: " + handle], Library = Lib,
            Comment = $"releases a {handle}, as dispose() does",
            CheckName = prefix + "_free", CheckType = $"void({vector} *) noexcept",
            Shim = $"FROGLET_EXPORT void {prefix}_free({vector} *self) noexcept {{\n    delete self;\n}}\n"
        });
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = prefix + "_size", Symbol = prefix + "_size", Parameters = ["self: " + handle], Result = "UInt64", Library = Lib,
            Comment = "how many elements the vector holds",
            CheckName = prefix + "_size", CheckType = $"std::uint64_t({vector} *) noexcept",
            Shim = $"FROGLET_EXPORT std::uint64_t {prefix}_size({vector} *self) noexcept {{\n    return self->size();\n}}\n"
        });
        _plan.Functions.Add(new PlannedFunction
        {
            FrogletName = prefix + "_copy", Symbol = prefix + "_copy", Parameters = ["self: " + handle, $"into: List<{scalar}>"], Result = "UInt64", Library = Lib,
            Comment = "copies the first elements into the list (as many as it holds) and gives how many it copied",
            CheckName = prefix + "_copy", CheckType = $"std::uint64_t({vector} *, {element} *, std::size_t) noexcept",
            Shim = $"FROGLET_EXPORT std::uint64_t {prefix}_copy({vector} *self, {element} *into, std::size_t count) noexcept {{\n" +
                   $"    std::size_t copied = count < self->size() ? count : self->size();\n" +
                   $"    for (std::size_t index = 0; index < copied; index++)\n        into[index] = (*self)[index];\n    return copied;\n}}\n"
        });
    }

    // ───────────────────────────── shim and facade ─────────────────────────────

    private string Prologue()
    {
        StringBuilder text = new();
        text.Append("/* shim.cpp — the extern \"C\" boundary of '").Append(Lib).Append("', generated by frog bind; do not edit.\n")
            .Append("   Every function is noexcept and runs in froglet::guard, so no C++ exception ever crosses into Froglet: it is\n")
            .Append("   recorded, and ").Append(Lib).Append("_take_error() gives its code (froglet_boundary.hpp, FROGLET_SPEC.md §14.6.4). */\n");
        text.Append("#include <cstddef>\n#include <cstdint>\n#include <cstdlib>\n#include <cstring>\n#include <new>\n#include <string>\n#include <string_view>\n#include <vector>\n");
        text.Append("#include <froglet_boundary.hpp>\n\n");
        text.Append("/* The library's own code is its author's: its warnings are not this file's. */\n");
        text.Append("@INCLUDES@\n");
        text.Append("FROGLET_ERRORS(").Append(Lib).Append(")\n");
        if (_usesStrings)
        {
            text.Append("\nnamespace {\n/* A std::string result as a malloc'd UTF-8 copy, which Froglet frees with ").Append(Lib).Append("_string_free. */\n")
                .Append("char *").Append(Lib).Append("_copy_string(std::string_view text) {\n")
                .Append("    char *copy = static_cast<char *>(std::malloc(text.size() + 1));\n")
                .Append("    if (copy == nullptr)\n        throw std::bad_alloc();\n")
                .Append("    std::memcpy(copy, text.data(), text.size());\n    copy[text.size()] = '\\0';\n    return copy;\n}\n}\n\n")
                .Append("FROGLET_EXPORT void ").Append(Lib).Append("_string_free(void *text) noexcept {\n    std::free(text);\n}\n");
        }
        return text.ToString();
    }

    private string Facade()
    {
        StringBuilder text = new();
        text.Append("/// Throws the C++ exception the last call of this thread caught, as a Froglet Error; does nothing when there was none.\n")
            .Append("/// Call it after each shim function: an exception never crosses, it leaves a code instead.\n")
            .Append("fun check() {\n")
            .Append("    Int64 code = ").Append(Lib).Append("_take_error();\n")
            .Append("    if (code == 0) { return; }\n")
            .Append("    if (code == 2) { throw Error(\"INVALID_ARGUMENT\", \"the C++ library refused an argument\"); }\n")
            .Append("    if (code == 3) { throw Error(\"OUT_OF_RANGE\", \"the C++ library was given an index or a size out of range\"); }\n")
            .Append("    if (code == 4) { throw Error(\"OUT_OF_MEMORY\", \"the C++ library ran out of memory\"); }\n")
            .Append("    throw Error(\"CPP_EXCEPTION\", \"the C++ library threw an exception (code ${code})\");\n")
            .Append("}\n");
        foreach ((string scalar, string handle) in _vectors)
        {
            string prefix = $"{Lib}_{scalar.ToLowerInvariant()}_vector";
            text.Append("\n/// The elements of a vector the library returned, as a list; the vector is released.\n")
                .Append("fun to").Append(scalar).Append("List(vector: ").Append(handle).Append("): List<").Append(scalar).Append("> {\n")
                .Append("    List<").Append(scalar).Append("> values = [];\n")
                .Append("    values.resize(").Append(prefix).Append("_size(vector), 0);\n")
                .Append("    ").Append(prefix).Append("_copy(vector, values);\n")
                .Append("    vector.dispose();\n")
                .Append("    return values;\n}\n");
        }
        return text.ToString();
    }

    private void ReportRules()
    {
        foreach (BindRule rule in rules.Rules.Where(rule => !rule.Used))
        {
            switch (rule.Kind)
            {
                case "overload":
                {
                    // The suggestion is by name: the overloads of the closest overloaded name, with their signatures.
                    string signature = rule.Rest[..rule.Rest.LastIndexOf(' ')];
                    string name = signature.Split('(')[0].Trim();
                    List<CppFunction> overloaded = model.Classes.SelectMany(c => c.Methods.Concat(c.Constructors)).Concat(model.Functions)
                        .GroupBy(function => function.QualifiedName, StringComparer.Ordinal).Where(group => group.Count() > 1)
                        .SelectMany(group => group).ToList();
                    string? close = FrogBindRules.Closest(name, overloaded.Select(function => function.QualifiedName).Distinct());
                    string[] candidates = overloaded.Where(function => function.QualifiedName == close).Select(function => function.Signature).ToArray();
                    rules.Report(rule, 0, $"'{signature}' is not an overloaded function of the headers" +
                        (close is null ? "" : $"; the overloads of {close} are {string.Join(" and ", candidates)}"));
                    break;
                }
                case "skip":
                    if (!_plan.Skipped.Any(skipped => skipped.Name == rule[0]) && !model.Enums.Any(e => e.Name == rule[0] || e.QualifiedName == rule[0]))
                    {
                        string? close = FrogBindRules.Closest(rule[0], model.Classes.Select(c => c.QualifiedName)
                            .Concat(model.Functions.Select(f => f.QualifiedName)).Concat(model.Enums.Select(e => e.QualifiedName)).Distinct());
                        rules.Report(rule, 0, $"'{rule[0]}' is not a class, function or enum of the headers" + (close is null ? "" : $"; did you mean '{close}'?"));
                    }
                    break;
                case "rename":
                {
                    string? close = FrogBindRules.Closest(rule[0], _plan.Functions.Select(function => function.Symbol));
                    rules.Report(rule, 0, $"'{rule[0]}' is not a function of the shim; the names are {Lib}_<Class>_<method> and {Lib}_<function>" +
                        (close is null ? "" : $"; did you mean '{close}'?"));
                    break;
                }
                case "handle" or "free" or "borrowed" or "owned" or "param" or "implementation" or "macro":
                    rules.Report(rule.Line, rule.Column, $"'{rule.Kind}' applies to C bindings; a C++ binding's shim decides it from the C++ types");
                    break;
            }
        }
    }
}
