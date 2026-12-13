using System.Diagnostics;
using System.Text;
using Froglet.Compilation;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// The hard limits and strict rules of language-extension packages (Part H of LILYFRAME_PLAN.md, §7d): one test per
/// limit and per rule, the expansion budget of lowering, the parser's bounds, and seeded random inputs over the reader
/// and over lowering. Every test runs under a timeout: a package must never be able to freeze the compiler, the
/// language server or the playground.
/// </summary>
public sealed class PackageLimitsTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    // ───────────────────────────── builders ─────────────────────────────

    private const string ValueCapture = """{ "kind": "expression", "capture": "value" }""";

    private const string TimesTwo =
        """{ "kind": "binary", "operator": "*", "left": { "kind": "capture", "capture": "value" }, "right": { "kind": "intLiteral", "value": 2 } }""";

    private static string Lowering(string expression = TimesTwo) =>
        $$"""{ "declarations": [ { "kind": "expressionStatement", "expression": {{expression}} } ] }""";

    private static string Syntax(
        string id = "twice",
        string keyword = "twice",
        string pattern = ValueCapture,
        string? lowering = null,
        string category = "expressionHead",
        string extra = "") =>
        $$"""
        { "id": "{{id}}", "category": "{{category}}", {{extra}}
          "pattern": [ { "kind": "keyword", "text": "{{keyword}}" }, {{pattern}} ],
          "lowering": {{lowering ?? Lowering()}} }
        """;

    private static string Feature(string name = "acme.twice", string? syntaxes = null, string annotations = "", string extra = "") =>
        $$"""
        { "name": "{{name}}", {{extra}}
          "syntaxes": [ {{syntaxes ?? Syntax()}} ],
          "annotations": [ {{annotations}} ] }
        """;

    private static string Package(string id = "acme.twice", string? features = null, string extra = "") =>
        $$"""
        { "schemaVersion": 1, "id": "{{id}}", "version": "1.0.0", {{extra}}
          "features": [ {{features ?? Feature()}} ] }
        """;

    private static string Annotation(string name = "Tag", string extra = "") =>
        $$"""{ "name": "{{name}}", "targets": ["class", "function"], {{extra}} "repeatable": false }""";

    private static string Repeat(int count, Func<int, string> item) =>
        string.Join(", ", Enumerable.Range(0, count).Select(item));

    private static string Nested(string kind, int levels) => levels == 0
        ? """{ "kind": "punctuation", "text": "!" }"""
        : $$"""{ "kind": "{{kind}}", "elements": [ {{Nested(kind, levels - 1)}} ] }""";

    private static string NestedBinary(int levels) => levels == 0
        ? """{ "kind": "capture", "capture": "value" }"""
        : $$"""{ "kind": "binary", "operator": "+", "left": {{NestedBinary(levels - 1)}}, "right": { "kind": "intLiteral", "value": 1 } }""";

    private static T Within<T>(Func<T> work, TimeSpan? timeout = null)
    {
        Task<T> task = Task.Run(work);
        TimeSpan limit = timeout ?? Timeout;
        Assert.True(task.Wait(limit), $"did not finish within {limit.TotalSeconds:0} s");
        return task.Result;
    }

    private static FletPackageReadResult Read(string json) => Within(() => FletPackageJsonReader.Read(json, "limits.json"));

    private static void AssertIssue(FletPackageReadResult result, string code)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(result.Errors.Count, result.Issues.Count);
        Assert.True(result.Issues.Any(issue => issue.Code == code),
            $"expected {code}, got: {string.Join("; ", result.Issues.Select(issue => $"{issue.Code} {issue.Message}"))}");
    }

    private static FletHost HostWith(params string[] packages)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .AddStandardLoweringHandlers();
        foreach (string json in packages)
        {
            FletPackageReadResult read = FletPackageJsonReader.Read(json, "limits.json");
            Assert.True(read.IsSuccess, string.Join("; ", read.Errors));
            builder.AddPackage(read.Package!);
        }
        return builder.Build();
    }

    private static FletCompilationResult Compile(string source, params string[] packages)
    {
        FletHost host = HostWith(packages);
        return Within(() => FletCompilation.Create(source, "limits-test.flet").Compile(host));
    }

    // ───────────────────────────── the baseline ─────────────────────────────

    [Fact]
    public void TheBaselinePackageIsValidAndRuns()
    {
        Assert.True(Read(Package()).IsSuccess, string.Join("; ", Read(Package()).Errors));
        FletCompilationResult result = Compile("use acme.twice;\nprint(twice 21);\n", Package());
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics));
    }

    [Fact]
    public void EveryLimitIsAcceptedExactlyAtItsValue()
    {
        string atLimit = Package(features: Repeat(FletPackageLimits.MaxFeatures, index => Feature(
            name: $"acme.f{index}",
            syntaxes: index == 0
                ? Syntax(pattern: Repeat(FletPackageLimits.MaxPatternElements - 2, _ => """{ "kind": "punctuation", "text": "!" }""") + ", " + ValueCapture)
                : Syntax(id: $"s{index}", keyword: $"twice{index}"),
            annotations: index == 1 ? Annotation(extra: $$"""
                "parameters": [ {{Repeat(FletPackageLimits.MaxParameters, p => $$"""{ "name": "p{{p}}", "type": "Int" }""")}} ],
                "metadata": { {{Repeat(FletPackageLimits.MaxMetadataEntries, m => $"\"k{m}\": \"v\"")}} },
                """) : "")));
        FletPackageReadResult result = Read(atLimit);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));

        string repeatAtLimit = Package(features: Feature(syntaxes: Syntax(pattern:
            $$"""{ "kind": "repeat", "maxCount": {{FletPackageLimits.MaxRepeatCount}}, "elements": [ { "kind": "punctuation", "text": "!" } ] }, """ +
            ValueCapture)));
        Assert.True(Read(repeatAtLimit).IsSuccess);

        string nestingAtLimit = Package(features: Feature(syntaxes: Syntax(
            pattern: Nested("optional", FletPackageLimits.MaxPatternNesting) + ", " + ValueCapture,
            lowering: Lowering(NestedBinary(FletPackageLimits.MaxExpressionNesting - 1)))));
        FletPackageReadResult nested = Read(nestingAtLimit);
        Assert.True(nested.IsSuccess, string.Join("; ", nested.Errors));
    }

    // ───────────────────────────── FLET1740: size ─────────────────────────────

    [Fact]
    public void ADocumentOver256KilobytesIsRefusedBeforeItIsParsed()
    {
        string padding = new(' ', FletPackageLimits.MaxFileBytes);
        FletPackageReadResult result = Read(Package() + padding);
        AssertIssue(result, "FLET1740");
        Assert.Single(result.Issues);

        // Exactly at the limit is fine.
        string exact = Package();
        exact += new string(' ', FletPackageLimits.MaxFileBytes - Encoding.UTF8.GetByteCount(exact));
        Assert.True(Read(exact).IsSuccess);

        // Measured in UTF-8 bytes, not characters: 'é' is two bytes.
        string accented = Package(extra: $"\"documentation\": \"{new string('é', 4000)}\",") +
            new string(' ', FletPackageLimits.MaxFileBytes - 8000);
        AssertIssue(Read(accented), "FLET1740");
    }

    [Fact]
    public void ACandidateOrAProjectFileOver256KilobytesReportsFLET1740()
    {
        byte[] large = Encoding.UTF8.GetBytes(Package() + new string(' ', FletPackageLimits.MaxFileBytes));
        FletPackageReadResult candidate = FletPackageSourceResolver.ReadCandidate(new FletPackageCandidate("large.json", large));
        AssertIssue(candidate, "FLET1740");

        string root = Directory.CreateTempSubdirectory("froglet-limits-").FullName;
        try
        {
            // Ten megabytes: the reader stops one byte past the limit instead of loading it.
            using (FileStream stream = File.Create(Path.Combine(root, "huge.json")))
                stream.SetLength(10 * 1024 * 1024);
            DiagnosticBag diagnostics = new();
            IReadOnlyList<FletPackage> packages = Within(() => FletPackageResolver.LoadProjectPackages(
                ["huge.json"], root, diagnostics, SourceText.From("", "manifest"), new TextSpan(0, 0)));
            Assert.Empty(packages);
            Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1740");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ───────────────────────────── FLET1741: depth ─────────────────────────────

    [Theory]
    [InlineData("json")]
    [InlineData("pattern")]
    [InlineData("expression")]
    public void NestingDeeperThanItsLimitReportsFLET1741(string where)
    {
        string json = where switch
        {
            "json" => Package(extra: $"\"extra\": {new string('[', 40)}{new string(']', 40)},"),
            "pattern" => Package(features: Feature(syntaxes: Syntax(
                pattern: Nested("optional", FletPackageLimits.MaxPatternNesting + 1) + ", " + ValueCapture))),
            "expression" => Package(features: Feature(syntaxes: Syntax(
                lowering: Lowering(NestedBinary(FletPackageLimits.MaxExpressionNesting + 1))))),
            _ => throw new ArgumentOutOfRangeException(nameof(where))
        };
        AssertIssue(Read(json), "FLET1741");
    }

    [Fact]
    public void TheNestingScanIgnoresBracketsInStringsAndComments()
    {
        string brackets = new('[', 100);
        Assert.Equal(1, FletPackageJsonReader.JsonNestingDepth($"{{ \"a\": \"{brackets}\" }}"));
        Assert.Equal(1, FletPackageJsonReader.JsonNestingDepth($"{{ // {brackets}\n \"a\": 1 /* {brackets} */ }}"));
        Assert.Equal(1, FletPackageJsonReader.JsonNestingDepth("{ \"a\": \"\\\"[[[\" }"));
        Assert.Equal(3, FletPackageJsonReader.JsonNestingDepth("[[[]]]"));
    }

    // ───────────────────────────── FLET1742: counts and lengths ─────────────────────────────

    [Theory]
    [InlineData("features")]
    [InlineData("syntaxes")]
    [InlineData("syntaxes-in-one-feature")]
    [InlineData("annotations")]
    [InlineData("pattern-elements")]
    [InlineData("repeat-count")]
    [InlineData("declarations")]
    [InlineData("fields")]
    [InlineData("handlers")]
    [InlineData("parameters")]
    [InlineData("call-arguments")]
    [InlineData("metadata")]
    [InlineData("dependencies")]
    [InlineData("required-modules")]
    [InlineData("documentation")]
    [InlineData("template")]
    [InlineData("id-length")]
    public void ExceedingACountOrALengthReportsFLET1742(string limit)
    {
        const string bang = """{ "kind": "punctuation", "text": "!" }""";
        string json = limit switch
        {
            "features" => Package(features: Repeat(FletPackageLimits.MaxFeatures + 1, index =>
                Feature(name: $"acme.f{index}", syntaxes: Syntax(id: $"s{index}", keyword: $"k{index}")))),
            "syntaxes" => Package(features: Repeat(3, feature => Feature(name: $"acme.f{feature}",
                syntaxes: Repeat(FletPackageLimits.MaxSyntaxes / 3 + 1, index =>
                    Syntax(id: $"s{feature}x{index}", keyword: $"k{feature}x{index}"))))),
            "syntaxes-in-one-feature" => Package(features: Feature(syntaxes: Repeat(FletPackageLimits.MaxSyntaxes + 1,
                index => Syntax(id: $"s{index}", keyword: $"k{index}")))),
            "annotations" => Package(features: Feature(annotations: Repeat(FletPackageLimits.MaxAnnotations + 1,
                index => Annotation($"Tag{index}")))),
            "pattern-elements" => Package(features: Feature(syntaxes: Syntax(
                pattern: Repeat(FletPackageLimits.MaxPatternElements, _ => bang) + ", " + ValueCapture))),
            "repeat-count" => Package(features: Feature(syntaxes: Syntax(pattern:
                $$"""{ "kind": "repeat", "maxCount": {{FletPackageLimits.MaxRepeatCount + 1}}, "elements": [ {{bang}} ] }, {{ValueCapture}}"""))),
            "declarations" => Package(features: Feature(syntaxes: Syntax(lowering:
                $$"""{ "declarations": [ {{Repeat(FletPackageLimits.MaxLoweringDeclarations + 1,
                    _ => $$"""{ "kind": "expressionStatement", "expression": {{TimesTwo}} }""")}} ] }"""))),
            "fields" => Package(features: Feature(syntaxes: Syntax(category: "typeDeclaration",
                pattern: """{ "kind": "identifier", "capture": "name" }""",
                lowering: $$"""{ "declarations": [ { "kind": "class", "name": { "capture": "name" }, "fields": [ {{
                    Repeat(FletPackageLimits.MaxFields + 1, index => $$"""{ "type": { "template": "Int" }, "name": { "template": "f{{index}}" } }""")
                }} ] } ] }"""))),
            "handlers" => Package(features: Feature(syntaxes: Syntax(category: "typeDeclaration",
                pattern: """{ "kind": "identifier", "capture": "name" }""",
                lowering: $$"""{ "declarations": [ { "kind": "class", "name": { "capture": "name" }, "handlers": [ {{
                    Repeat(FletPackageLimits.MaxHandlers + 1, index => $$"""{ "id": "acme.h{{index}}", "version": "1.0" }""")
                }} ] } ] }"""))),
            "parameters" => Package(features: Feature(annotations: Annotation(extra:
                $$""" "parameters": [ {{Repeat(FletPackageLimits.MaxParameters + 1, p => $$"""{ "name": "p{{p}}", "type": "Int" }""")}} ], """))),
            "call-arguments" => Package(features: Feature(syntaxes: Syntax(lowering: Lowering(
                $$"""{ "kind": "call", "name": "max", "arguments": [ {{Repeat(FletPackageLimits.MaxParameters + 1,
                    _ => """{ "kind": "intLiteral", "value": 1 }""")}} ] }""")))),
            "metadata" => Package(features: Feature(annotations: Annotation(extra:
                $$""" "metadata": { {{Repeat(FletPackageLimits.MaxMetadataEntries + 1, m => $"\"k{m}\": \"v\"")}} }, """))),
            "dependencies" => Package(extra: $$""" "dependencies": [ {{Repeat(FletPackageLimits.MaxDependencies + 1,
                index => $$"""{ "id": "dep.d{{index}}", "minimumVersion": "1.0" }""")}} ], """),
            "required-modules" => Package(features: Feature(extra: $$""" "requiredModules": [ {{Repeat(FletPackageLimits.MaxNameListEntries + 1,
                index => $"\"m{index}\"")}} ], """)),
            "documentation" => Package(extra: $"\"documentation\": \"{new string('d', FletPackageLimits.MaxTextLength + 1)}\","),
            "template" => Package(features: Feature(syntaxes: Syntax(lowering: Lowering(
                $$"""{ "kind": "stringTemplate", "template": "{{new string('t', FletPackageLimits.MaxTemplateLength + 1)}}" }""")))),
            "id-length" => Package(id: new string('a', FletPackageLimits.MaxNameLength + 1)),
            _ => throw new ArgumentOutOfRangeException(nameof(limit))
        };
        AssertIssue(Read(json), "FLET1742");
    }

    // ───────────────────────────── FLET1743: strict identifiers ─────────────────────────────

    [Theory]
    [InlineData("package id with capitals", "package:Acme.Twice")]
    [InlineData("package id with '..'", "package:acme..twice")]
    [InlineData("package id starting with '-'", "package:-acme")]
    [InlineData("package id with a Cyrillic 'а'", "package:аcme.twice")]
    [InlineData("package id with a slash", "package:acme/twice")]
    [InlineData("feature with capitals", "feature:Acme.Twice")]
    [InlineData("feature with a dash, which 'use' cannot name", "feature:acme.my-twice")]
    [InlineData("feature without a dot", "feature:twice")]
    [InlineData("syntax id with capitals", "syntax:singletonClass")]
    [InlineData("dependency id with a space", "dependency:acme twice")]
    [InlineData("handler id with a slash", "handler:acme/handler")]
    [InlineData("capture with a dash", "capture:my-value")]
    [InlineData("keyword with an accent", "keyword:twicé")]
    [InlineData("punctuation made of letters", "punctuation:ab")]
    [InlineData("annotation with a Greek letter", "annotation:Tαg")]
    [InlineData("metadata key with a space", "metadata:a key")]
    [InlineData("template with a semicolon", "template:x;y")]
    [InlineData("required module with capitals", "module:Std")]
    [InlineData("incompatible feature without a dot", "incompatible:other")]
    [InlineData("call name with a dot", "call:a.b")]
    public void ANameOutsideItsAlphabetReportsFLET1743(string description, string spec)
    {
        _ = description;
        string[] parts = spec.Split(':', 2);
        string value = parts[1];
        string json = parts[0] switch
        {
            "package" => Package(id: value),
            "feature" => Package(features: Feature(name: value)),
            "syntax" => Package(features: Feature(syntaxes: Syntax(id: value))),
            "dependency" => Package(extra: $$""" "dependencies": [ { "id": "{{value}}", "minimumVersion": "1.0" } ], """),
            "handler" => Package(features: Feature(annotations: Annotation(extra: $$""" "handler": { "id": "{{value}}", "version": "1.0" }, """))),
            "capture" => Package(features: Feature(syntaxes: Syntax(pattern: $$"""{ "kind": "expression", "capture": "{{value}}" }"""))),
            "keyword" => Package(features: Feature(syntaxes: Syntax(keyword: value))),
            "punctuation" => Package(features: Feature(syntaxes: Syntax(
                pattern: $$"""{ "kind": "punctuation", "text": "{{value}}" }, {{ValueCapture}}"""))),
            "annotation" => Package(features: Feature(annotations: Annotation(value))),
            "metadata" => Package(features: Feature(annotations: Annotation(extra: $$""" "metadata": { "{{value}}": "v" }, """))),
            "template" => Package(features: Feature(syntaxes: Syntax(category: "typeDeclaration",
                pattern: """{ "kind": "identifier", "capture": "name" }""",
                lowering: $$"""{ "declarations": [ { "kind": "class", "name": { "template": "{{value}}" } } ] }"""))),
            "module" => Package(features: Feature(extra: $$""" "requiredModules": [ "{{value}}" ], """)),
            "incompatible" => Package(features: Feature(extra: $$""" "incompatibleFeatures": [ "{{value}}" ], """)),
            "call" => Package(features: Feature(syntaxes: Syntax(lowering: Lowering(
                $$"""{ "kind": "call", "name": "{{value}}", "arguments": [] }""")))),
            _ => throw new ArgumentOutOfRangeException(nameof(spec))
        };
        AssertIssue(Read(json), "FLET1743");
    }

    [Theory]
    [InlineData("acme.twice")]
    [InlineData("a")]
    [InlineData("acme-tools.twice_2")]
    [InlineData("0.9-beta")]
    public void StrictNamesAcceptTheirAlphabet(string name) => Assert.True(FletPackageNames.IsStrictName(name));

    // ───────────────────────────── FLET1744: core keywords ─────────────────────────────

    [Theory]
    [InlineData("if")]
    [InlineData("else")]
    [InlineData("for")]
    [InlineData("while")]
    [InlineData("return")]
    [InlineData("fun")]
    [InlineData("class")]
    [InlineData("record")]
    [InlineData("enum")]
    [InlineData("import")]
    [InlineData("include")]
    [InlineData("using")]
    [InlineData("var")]
    [InlineData("on")]
    [InlineData("match")]
    [InlineData("extern")]
    [InlineData("async")]
    [InlineData("await")]
    [InlineData("use")]
    [InlineData("struct")]
    [InlineData("native")]
    public void ASyntaxStartingWithACoreKeywordReportsFLET1744(string keyword)
    {
        Assert.True(FletCoreKeywords.IsKeyword(keyword));
        AssertIssue(Read(Package(features: Feature(syntaxes: Syntax(keyword: keyword)))), "FLET1744");
    }

    [Theory]
    [InlineData("allow")]
    [InlineData("class")]
    [InlineData("if")]
    public void AnAnnotationShadowingACoreNameReportsFLET1744(string name) =>
        AssertIssue(Read(Package(features: Feature(annotations: Annotation(name)))), "FLET1744");

    [Fact]
    public void ACoreKeywordMayFollowTheLeadingKeyword()
    {
        // `singleton class Name { … }`: only the first word is the package's own.
        string json = Package(features: Feature(syntaxes: Syntax(category: "typeDeclaration",
            keyword: "singleton",
            pattern: """{ "kind": "keyword", "text": "class" }, { "kind": "identifier", "capture": "name" }, { "kind": "classBody", "capture": "body" }""",
            lowering: """{ "declarations": [ { "kind": "class", "name": { "capture": "name" }, "body": { "capture": "body" } } ] }""")));
        FletPackageReadResult result = Read(json);
        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
    }

    // ───────────────────────────── FLET1745: two packages, one syntax ─────────────────────────────

    [Fact]
    public void TwoPackagesClaimingOneKeywordReportFLET1745NamingBoth()
    {
        DiagnosticBag diagnostics = ResolveAndActivateAll(
            Package(id: "acme.twice"),
            Package(id: "other.twice", features: Feature(name: "other.twice")));
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Code == "FLET1745");
        Assert.Contains("'twice'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'acme.twice'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'other.twice'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoPackagesClaimingOneAnnotationReportFLET1745NamingBoth()
    {
        DiagnosticBag diagnostics = ResolveAndActivateAll(
            Package(id: "acme.tags", features: Feature(name: "acme.tags", syntaxes: Syntax(id: "a", keyword: "atag"), annotations: Annotation("Tag"))),
            Package(id: "other.tags", features: Feature(name: "other.tags", syntaxes: Syntax(id: "b", keyword: "btag"), annotations: Annotation("Tag"))));
        Diagnostic diagnostic = Assert.Single(diagnostics, d => d.Code == "FLET1745");
        Assert.Contains("'@Tag'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("acme.tags", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("other.tags", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoPackagesClaimingOneKeywordAreNoConflictWhileInstalledOnly()
    {
        // Syntax is off until a file or the project turns it on (FROGLET_SPEC.md §15.1, "Library syntax").
        DiagnosticBag diagnostics = Resolve(
            Package(id: "acme.twice"),
            Package(id: "other.twice", features: Feature(name: "other.twice")));
        Assert.DoesNotContain(diagnostics, d => d.Code == "FLET1745");
    }

    [Fact]
    public void OnePackageMayReuseAKeywordAcrossItsOwnFeatures()
    {
        DiagnosticBag diagnostics = ResolveAndActivateAll(Package(features:
            Feature(name: "acme.one") + ", " + Feature(name: "acme.two", syntaxes: Syntax(category: "statement"))));
        Assert.DoesNotContain(diagnostics, d => d.Code == "FLET1745");
    }

    /// <summary>Resolves the packages and turns every feature on in one module, as a file using them all would.</summary>
    private static DiagnosticBag ResolveAndActivateAll(params string[] packages)
    {
        DiagnosticBag diagnostics = new();
        SourceText source = SourceText.From("", "module.flet");
        FletPackageSet set = FletPackageResolver.Resolve(
            packages.Select(json => FletPackageJsonReader.Read(json, "p.json").Package!).ToArray(),
            diagnostics,
            source,
            new TextSpan(0, 0));
        FletActiveSyntaxSet.Create(set.Features, set, diagnostics, source, new TextSpan(0, 0));
        return diagnostics;
    }

    private static DiagnosticBag Resolve(params string[] packages)
    {
        DiagnosticBag diagnostics = new();
        FletPackageResolver.Resolve(
            packages.Select(json =>
            {
                FletPackageReadResult read = FletPackageJsonReader.Read(json, "p.json");
                Assert.True(read.IsSuccess, string.Join("; ", read.Errors));
                return read.Package!;
            }).ToArray(),
            diagnostics,
            SourceText.From("", "manifest"),
            new TextSpan(0, 0));
        return diagnostics;
    }

    // ───────────────────────────── FLET1706: paths ─────────────────────────────

    [Theory]
    [InlineData("../outside")]
    [InlineData("./here")]
    [InlineData("nested/../escape")]
    [InlineData("/etc/passwd")]
    [InlineData("link-to-folder")]
    [InlineData("real/link-to-file.json")]
    [InlineData("link-to-folder/froglet-package.json")]
    public void UnsafePackagePathsReportFLET1706(string path)
    {
        string root = Directory.CreateTempSubdirectory("froglet-paths-").FullName;
        string outside = Directory.CreateTempSubdirectory("froglet-outside-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "froglet-package.json"), Package());
            Directory.CreateDirectory(Path.Combine(root, "real"));
            File.WriteAllText(Path.Combine(root, "real", "froglet-package.json"), Package());
            Directory.CreateSymbolicLink(Path.Combine(root, "link-to-folder"), outside);
            File.CreateSymbolicLink(Path.Combine(root, "real", "link-to-file.json"), Path.Combine(outside, "froglet-package.json"));

            DiagnosticBag diagnostics = new();
            IReadOnlyList<FletPackage> packages = FletPackageResolver.LoadProjectPackages(
                [path], root, diagnostics, SourceText.From("", "manifest"), new TextSpan(0, 0));
            Assert.Empty(packages);
            Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1706");

            // The same folder, named directly, is fine: the rule is about the path, not the content.
            DiagnosticBag fine = new();
            Assert.Single(FletPackageResolver.LoadProjectPackages(
                ["real"], root, fine, SourceText.From("", "manifest"), new TextSpan(0, 0)));
            Assert.Empty(fine);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    // ───────────────────────────── FLET1746: the expansion budget ─────────────────────────────

    private const string Pair =
        """{ "kind": "binary", "operator": "+", "left": { "kind": "capture", "capture": "value" }, "right": { "kind": "capture", "capture": "value" } }""";

    private static readonly string FourCopies =
        $$"""{ "kind": "binary", "operator": "+", "left": {{Pair}}, "right": {{Pair}} }""";

    [Fact]
    public void ExpressionsCopyingTheirCaptureStopAtTheBudget()
    {
        string four = Package(id: "acme.four", features: Feature(name: "acme.four",
            syntaxes: Syntax(id: "four", keyword: "four", lowering: Lowering(FourCopies))));
        Stopwatch clock = Stopwatch.StartNew();
        FletCompilationResult result = Compile(
            "use acme.four;\nprint(" + string.Concat(Enumerable.Repeat("four ", 14)) + "1);\n", four);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1746");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");

        // Used normally, the same syntax is fine.
        FletCompilationResult fine = Compile("use acme.four;\nprint(four four 1);\n", four);
        Assert.True(fine.IsSuccess, string.Join("\n", fine.Diagnostics));
    }

    [Fact]
    public void StatementsCopyingTheirBodyStopAtTheBudget()
    {
        // `dup name { … }` lowers to eight functions sharing the body: eight copies per level.
        string dup = Package(id: "acme.dup", features: Feature(name: "acme.dup", syntaxes: Syntax(
            id: "dup", keyword: "dup", category: "statement", extra: "\"contexts\": [\"topLevel\", \"block\"],",
            pattern: """{ "kind": "identifier", "capture": "name" }, { "kind": "block", "capture": "body" }""",
            lowering: $$"""{ "declarations": [ {{Repeat(8,
                _ => """{ "kind": "function", "name": { "capture": "name" }, "body": { "capture": "body" } }""")}} ] }""")));
        StringBuilder source = new("use acme.dup;\n");
        for (int level = 0; level < 10; level++)
            source.Append($"dup f{level} {{\n");
        source.Append("print(1);\n").Append(new string('}', 10)).Append('\n');

        Stopwatch clock = Stopwatch.StartNew();
        FletCompilationResult result = Compile(source.ToString(), dup);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1746");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
    }

    [Fact]
    public void AGeneratedNameOrStringOverItsLengthReportsFLET1746()
    {
        string longName = Package(id: "acme.long", features: Feature(name: "acme.long", syntaxes: Syntax(
            id: "mint", keyword: "mint", category: "typeDeclaration",
            pattern: """{ "kind": "identifier", "capture": "name" }""",
            lowering: $$"""{ "declarations": [ { "kind": "class", "name": { "template": "{{string.Concat(Enumerable.Repeat("{name}", 40))}}" } } ] }""")));
        FletCompilationResult names = Compile($"use acme.long;\nmint {new string('n', 60)}\n", longName);
        Assert.Contains(names.Diagnostics, diagnostic => diagnostic.Code == "FLET1746");

        string longString = Package(id: "acme.text", features: Feature(name: "acme.text", syntaxes: Syntax(
            id: "say", keyword: "say", pattern: """{ "kind": "identifier", "capture": "word" }""",
            lowering: Lowering($$"""{ "kind": "stringTemplate", "template": "{{string.Concat(Enumerable.Repeat("{word}", 40))}}" }"""))));
        FletCompilationResult strings = Compile($"use acme.text;\nprint(say {new string('w', 2000)});\n", longString);
        Assert.Contains(strings.Diagnostics, diagnostic => diagnostic.Code == "FLET1746");
    }

    [Fact]
    public void ALargeButLinearExpansionFitsTheBudget()
    {
        StringBuilder source = new("use acme.twice;\nvar total = 0;\n");
        for (int index = 0; index < 5000; index++)
            source.Append("total = total + twice ").Append(index % 7).Append(";\n");
        source.Append("print(total);\n");
        FletCompilationResult result = Compile(source.ToString(), Package());
        Assert.True(result.IsSuccess, string.Join("\n", result.Diagnostics.Take(5)));
    }

    // ───────────────────────────── the parser's bounds ─────────────────────────────

    [Fact]
    public void ARepeatThatMatchesNothingDoesNotMultiply()
    {
        // Three repeats of 256 around an expression: without the progress rule, a line holding only the keyword
        // tried 256³ empty matches and reported a diagnostic for each one.
        string many = Package(id: "acme.many", features: Feature(name: "acme.many", syntaxes: Syntax(
            id: "many", keyword: "many", category: "statement",
            pattern: """
                { "kind": "repeat", "maxCount": 256, "elements": [
                  { "kind": "repeat", "maxCount": 256, "elements": [
                    { "kind": "repeat", "maxCount": 256, "elements": [ { "kind": "expression", "capture": "value" } ] } ] } ] }
                """,
            lowering: Lowering("""{ "kind": "intLiteral", "value": 0 }"""))));
        Stopwatch clock = Stopwatch.StartNew();
        FletCompilationResult result = Compile("use acme.many;\nmany\n", many);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"took {clock.Elapsed}");
        Assert.True(result.Diagnostics.Count < 50, $"{result.Diagnostics.Count} diagnostics");
    }

    [Fact]
    public void DeeplyNestedExtensionConstructsStopAtTheDepthLimitWithoutRecursing()
    {
        string wrap = Package(id: "acme.wrap", features: Feature(name: "acme.wrap", syntaxes: Syntax(
            id: "wrap", keyword: "wrap", category: "statement",
            pattern: """{ "kind": "statement", "capture": "inner" }""",
            lowering: """{ "declarations": [ { "kind": "passthrough", "passthroughCapture": "inner" } ] }""")));
        string source = "use acme.wrap;\n" + string.Concat(Enumerable.Repeat("wrap ", 50_000)) + "print(1);\n";
        FletCompilationResult result = Compile(source, wrap);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1711");
    }

    // ───────────────────────────── the schema says the same ─────────────────────────────

    [Fact]
    public void TheSchemaStatesTheSameLimitsAndKeywords()
    {
        string schemaPath = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(ExamplePackagePath)!)!, "froglet-package.schema.json");
        Assert.True(File.Exists(schemaPath), schemaPath);
        using System.Text.Json.JsonDocument schema = System.Text.Json.JsonDocument.Parse(File.ReadAllText(schemaPath));
        System.Text.Json.JsonElement root = schema.RootElement;
        System.Text.Json.JsonElement definitions = root.GetProperty("$defs");
        int MaxItems(System.Text.Json.JsonElement element) => element.GetProperty("maxItems").GetInt32();

        Assert.Equal(FletPackageLimits.MaxFeatures, MaxItems(root.GetProperty("properties").GetProperty("features")));
        Assert.Equal(FletPackageLimits.MaxDependencies, MaxItems(root.GetProperty("properties").GetProperty("dependencies")));
        System.Text.Json.JsonElement feature = definitions.GetProperty("feature").GetProperty("properties");
        Assert.Equal(FletPackageLimits.MaxSyntaxes, MaxItems(feature.GetProperty("syntaxes")));
        Assert.Equal(FletPackageLimits.MaxAnnotations, MaxItems(feature.GetProperty("annotations")));
        Assert.Equal(FletPackageLimits.MaxPatternElements, MaxItems(definitions.GetProperty("syntax").GetProperty("properties").GetProperty("pattern")));
        Assert.Equal(FletPackageLimits.MaxRepeatCount,
            definitions.GetProperty("patternElement").GetProperty("properties").GetProperty("maxCount").GetProperty("maximum").GetInt32());
        Assert.Equal(FletPackageLimits.MaxLoweringDeclarations, MaxItems(definitions.GetProperty("lowering").GetProperty("properties").GetProperty("declarations")));
        System.Text.Json.JsonElement declaration = definitions.GetProperty("loweredDeclaration").GetProperty("properties");
        Assert.Equal(FletPackageLimits.MaxFields, MaxItems(declaration.GetProperty("fields")));
        Assert.Equal(FletPackageLimits.MaxHandlers, MaxItems(declaration.GetProperty("handlers")));
        Assert.Equal(FletPackageLimits.MaxMetadataEntries, definitions.GetProperty("metadata").GetProperty("maxProperties").GetInt32());
        Assert.Equal(FletPackageLimits.MaxTextLength, definitions.GetProperty("text").GetProperty("maxLength").GetInt32());
        Assert.Equal(FletPackageLimits.MaxNameLength, definitions.GetProperty("strictName").GetProperty("maxLength").GetInt32());
        Assert.Equal(FletPackageLimits.MaxIdentifierLength, definitions.GetProperty("identifier").GetProperty("maxLength").GetInt32());
        Assert.Contains("256 KB", root.GetProperty("description").GetString(), StringComparison.Ordinal);

        string[] listed = definitions.GetProperty("coreKeyword").GetProperty("enum").EnumerateArray().Select(word => word.GetString()!).ToArray();
        Assert.All(listed, word => Assert.True(FletCoreKeywords.IsKeyword(word), $"'{word}' is listed but not a core keyword"));
        foreach (Froglet.Syntax.SyntaxKind kind in Enum.GetValues<Froglet.Syntax.SyntaxKind>())
        {
            string name = kind.ToString();
            if (!name.EndsWith("Keyword", StringComparison.Ordinal))
                continue;
            string word = char.ToLowerInvariant(name[0]) + name[1..^"Keyword".Length];
            if (Froglet.Syntax.SyntaxFacts.GetKeywordKind(word) == kind)
                Assert.Contains(word, listed);
        }
    }

    // ───────────────────────────── seeded random inputs ─────────────────────────────

    private const int Seed = 20261121;

    [Fact]
    public void TheReaderSurvivesSeededRandomDocuments()
    {
        Random random = new(Seed);
        string[] corpus =
        [
            Package(),
            Package(features: Feature(annotations: Annotation(extra: """ "parameters": [ { "name": "P", "type": "String", "default": "x" } ], "metadata": { "kind": "k" }, """))),
            Package(features: Feature(syntaxes: Syntax(category: "typeDeclaration",
                pattern: """{ "kind": "identifier", "capture": "name" }, { "kind": "optional", "elements": [ { "kind": "punctuation", "text": ":" }, { "kind": "typeReference", "capture": "t" } ] }, { "kind": "classBody", "capture": "body" }""",
                lowering: """{ "declarations": [ { "kind": "class", "name": { "capture": "name" }, "body": { "capture": "body" }, "fields": [ { "type": { "template": "Int" }, "name": { "template": "{name}_id" }, "default": { "kind": "intLiteral", "value": 1 } } ] } ] }"""))),
            File.Exists(ExamplePackagePath) ? File.ReadAllText(ExamplePackagePath) : Package(),
        ];
        const string alphabet = "{}[]\",:0123456789aZ_.-\\/* \néа";
        int accepted = 0;

        Within(() =>
        {
            for (int index = 0; index < 3000; index++)
            {
                string document = Mutate(corpus[random.Next(corpus.Length)], corpus, random, alphabet);
                FletPackageReadResult result;
                try
                {
                    result = FletPackageJsonReader.Read(document, "fuzz.json");
                }
                catch (Exception exception)
                {
                    throw new InvalidOperationException($"case {index} (seed {Seed}) threw on: {Shorten(document)}", exception);
                }
                Assert.Equal(result.Errors.Count, result.Issues.Count);
                if (result.Package is { } package)
                {
                    accepted++;
                    Assert.True(FletPackageNames.IsStrictName(package.Id), package.Id);
                    Assert.InRange(package.Features.Count, 1, FletPackageLimits.MaxFeatures);
                    Assert.All(package.Features, feature => Assert.True(FletPackageNames.IsFeatureName(feature.Name)));
                    Assert.All(package.Features.SelectMany(feature => feature.Syntaxes),
                        syntax => Assert.False(FletCoreKeywords.IsKeyword(syntax.Pattern[0].Text!)));
                }
            }
            return 0;
        }, TimeSpan.FromSeconds(120));
        Assert.True(accepted > 0, "no mutation kept a valid document: the corpus or the mutator is broken");
    }

    private static string ExamplePackagePath
    {
        get
        {
            for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            {
                string candidate = Path.Combine(directory.FullName, "Examples", "Froglet", "packages", "example-shortcuts", "froglet-package.json");
                if (File.Exists(candidate))
                    return candidate;
            }
            return "";
        }
    }

    private static string Mutate(string document, string[] corpus, Random random, string alphabet)
    {
        StringBuilder text = new(document);
        int mutations = random.Next(0, 4);
        for (int step = 0; step < mutations && text.Length > 0; step++)
        {
            int at = random.Next(text.Length);
            switch (random.Next(8))
            {
                case 0:
                    text[at] = alphabet[random.Next(alphabet.Length)];
                    break;
                case 1:
                    text.Insert(at, new string(random.Next(2) == 0 ? '[' : '{', random.Next(1, 80)));
                    break;
                case 2:
                {
                    int length = Math.Min(text.Length - at, random.Next(1, 400));
                    string slice = text.ToString(at, length);
                    for (int copy = random.Next(1, 6); copy > 0 && text.Length < 300_000; copy--)
                        text.Insert(at, slice);
                    break;
                }
                case 3:
                    text.Remove(at, Math.Min(text.Length - at, random.Next(1, 200)));
                    break;
                case 4:
                {
                    string other = corpus[random.Next(corpus.Length)];
                    int from = random.Next(other.Length);
                    text.Insert(at, other.AsSpan(from, Math.Min(other.Length - from, random.Next(1, 500))));
                    break;
                }
                case 5:
                    text.Insert(at, random.Next(3) switch { 0 => "99999999999999999999", 1 => "-1", _ => "1e308" });
                    break;
                case 6:
                    text.Insert(at, "\"" + new string((char)random.Next(0x20, 0x3000), random.Next(1, 50)) + "\"");
                    break;
                default:
                    text.Insert(at, random.Next(4) switch { 0 => "if", 1 => "class", 2 => "allow", _ => "Acme" });
                    break;
            }
        }
        return text.ToString();
    }

    [Fact]
    public void LoweringSurvivesSeededRandomPackagesAndSources()
    {
        Random random = new(Seed + 1);
        string[] elementKinds = ["expression", "identifier", "block", "statement", "typeReference", "punctuation", "optional", "repeat"];
        int compiled = 0;
        for (int index = 0; index < 250; index++)
        {
            string keyword = "k" + random.Next(1000);
            string category = random.Next(3) switch { 0 => "expressionHead", 1 => "statement", _ => "typeDeclaration" };
            List<string> captures = [];
            string pattern = string.Join(", ", Enumerable.Range(0, random.Next(1, 4)).Select(_ => RandomElement(random, elementKinds, captures, 0)));
            string lowering = RandomLowering(random, category, captures);
            string json = Package(id: "fuzz.pkg", features: Feature(name: "fuzz.feature", syntaxes: Syntax(
                id: "s", keyword: keyword, category: category, pattern: pattern, lowering: lowering,
                extra: "\"contexts\": [\"topLevel\", \"block\", \"classBody\", \"expression\"],")));
            FletPackageReadResult read = Within(() => FletPackageJsonReader.Read(json, "fuzz.json"));
            if (!read.IsSuccess)
                continue;
            string source = "use fuzz.feature;\n" + RandomSource(random, keyword);
            FletHost host = new FletHostBuilder()
                .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
                .AddStandardLoweringHandlers()
                .AddPackage(read.Package!)
                .Build();
            try
            {
                Within(() => FletCompilation.Create(source, "fuzz.flet").Compile(host), TimeSpan.FromSeconds(15));
            }
            catch (AggregateException exception)
            {
                throw new InvalidOperationException(
                    $"case {index} (seed {Seed + 1}) threw.\npackage: {json}\nsource: {Shorten(source)}", exception.InnerException);
            }
            compiled++;
        }
        Assert.True(compiled > 50, $"only {compiled} random packages were valid: the generator is broken");
    }

    private static string RandomElement(Random random, string[] kinds, List<string> captures, int nesting)
    {
        string kind = kinds[random.Next(nesting >= 3 ? kinds.Length - 2 : kinds.Length)];
        switch (kind)
        {
            case "punctuation":
                return $$"""{ "kind": "punctuation", "text": "{{(random.Next(3) switch { 0 => "!", 1 => ":", _ => "=>" })}}" }""";
            case "optional" or "repeat":
                string children = string.Join(", ", Enumerable.Range(0, random.Next(1, 3))
                    .Select(_ => RandomElement(random, kinds, captures, nesting + 1)));
                string count = kind == "repeat" ? $"\"maxCount\": {random.Next(1, 257)}, " : "";
                return $$"""{ "kind": "{{kind}}", {{count}}"elements": [ {{children}} ] }""";
            default:
                string capture = "c" + captures.Count;
                captures.Add(capture);
                return $$"""{ "kind": "{{kind}}", "capture": "{{capture}}" }""";
        }
    }

    private static string RandomLowering(Random random, string category, List<string> captures)
    {
        string Capture() => captures.Count == 0 || random.Next(5) == 0 ? "missing" : captures[random.Next(captures.Count)];
        string Expression(int depth) => (depth > 3 ? random.Next(3) : random.Next(5)) switch
        {
            0 => $$"""{ "kind": "capture", "capture": "{{Capture()}}" }""",
            1 => $$"""{ "kind": "intLiteral", "value": {{random.Next(100)}} }""",
            2 => $$"""{ "kind": "stringTemplate", "template": "{{{Capture()}}}-{{{Capture()}}}" }""",
            3 => $$"""{ "kind": "binary", "operator": "+", "left": {{Expression(depth + 1)}}, "right": {{Expression(depth + 1)}} }""",
            _ => $$"""{ "kind": "call", "name": "max", "arguments": [ {{Expression(depth + 1)}}, {{Expression(depth + 1)}} ] }"""
        };
        string Declaration() => category switch
        {
            "expressionHead" => $$"""{ "kind": "expressionStatement", "expression": {{Expression(0)}} }""",
            "statement" => random.Next(3) switch
            {
                0 => $$"""{ "kind": "passthrough", "passthroughCapture": "{{Capture()}}" }""",
                1 => $$"""{ "kind": "function", "name": { "capture": "{{Capture()}}" }, "body": { "capture": "{{Capture()}}" } }""",
                _ => $$"""{ "kind": "expressionStatement", "expression": {{Expression(0)}} }"""
            },
            _ => $$"""{ "kind": "{{(random.Next(2) == 0 ? "class" : "struct")}}", "name": { "{{(random.Next(2) == 0 ? "capture" : "template")}}": "{{(random.Next(2) == 0 ? Capture() : "{" + Capture() + "}T")}}" }, "body": { "capture": "{{Capture()}}" } }"""
        };
        return $$"""{ "declarations": [ {{string.Join(", ", Enumerable.Range(0, random.Next(1, 17)).Select(_ => Declaration()))}} ] }""";
    }

    private static string RandomSource(Random random, string keyword)
    {
        string[] pieces = [keyword, keyword, keyword, "x", "1", "{", "}", "(", ")", "!", ":", "=>", "Int", "\n", ";", "print", "\"s\"", "+"];
        StringBuilder source = new();
        int length = random.Next(1, 400);
        for (int index = 0; index < length; index++)
            source.Append(pieces[random.Next(pieces.Length)]).Append(' ');
        return source.ToString();
    }

    private static string Shorten(string text) => text.Length <= 400 ? text : text[..400] + "…";
}
