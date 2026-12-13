using Froglet.ProjectSystem;
using Froglet.Compilation;
using Froglet.Compilation.Il;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.Runtime;
using Froglet.StandardLibrary;
using Froglet.Syntax;
using Froglet.Text;
using Xunit;

namespace Froglet.Tests;

/// <summary>
/// End-to-end coverage for the JSON language-extension framework: package reading and resolution,
/// `use` activation, pattern parsing for every controlled category, the extension AST boundary,
/// declarative lowering, annotations, handlers, conflicts, determinism, and VM/IL parity of the
/// lowered programs. The `component`, `shared`, and `singleton` keywords used here come only from
/// JSON manifests; no compiler or backend source mentions them.
/// </summary>
public sealed class LanguageModdingTests
{
    private const string ShortcutsPackageJson = """
        {
          "schemaVersion": 1,
          "id": "example.shortcuts",
          "version": "1.0.0",
          "froglet": { "minimumVersion": "0.1" },
          "features": [
            {
              "name": "example.components",
              "syntaxes": [
                {
                  "id": "component",
                  "category": "typeDeclaration",
                  "pattern": [
                    { "kind": "keyword", "text": "component" },
                    { "kind": "identifier", "capture": "name" },
                    { "kind": "classBody", "capture": "body" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "class",
                        "name": { "capture": "name" },
                        "body": { "capture": "body" },
                        "metadata": { "kind": "example.component" }
                      }
                    ]
                  }
                }
              ]
            },
            {
              "name": "example.storage",
              "syntaxes": [
                {
                  "id": "shared",
                  "category": "topLevelDeclaration",
                  "pattern": [
                    { "kind": "keyword", "text": "shared" },
                    { "kind": "typeReference", "capture": "type" },
                    { "kind": "identifier", "capture": "name" },
                    {
                      "kind": "optional",
                      "elements": [
                        { "kind": "punctuation", "text": "=" },
                        { "kind": "expression", "capture": "value" }
                      ]
                    }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "global",
                        "type": { "capture": "type" },
                        "name": { "capture": "name" },
                        "initializer": { "capture": "value", "optional": true },
                        "metadata": { "kind": "example.shared" }
                      }
                    ]
                  }
                }
              ]
            },
            {
              "name": "example.singleton",
              "permissions": ["declarative", "compiler"],
              "syntaxes": [
                {
                  "id": "singleton-class",
                  "category": "typeDeclaration",
                  "pattern": [
                    { "kind": "keyword", "text": "singleton" },
                    { "kind": "keyword", "text": "class" },
                    { "kind": "identifier", "capture": "name" },
                    { "kind": "classBody", "capture": "body" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "class",
                        "name": { "capture": "name" },
                        "body": { "capture": "body" },
                        "handlers": [ { "id": "froglet.lowering.lazyInstance", "version": "1.0" } ]
                      }
                    ]
                  }
                }
              ]
            },
            {
              "name": "example.annotations",
              "permissions": ["declarative", "compiler"],
              "annotations": [
                {
                  "name": "GenerateEquality",
                  "targets": ["class", "struct"],
                  "handler": { "id": "froglet.lowering.generateEquality", "version": "1.0" }
                },
                {
                  "name": "Category",
                  "targets": ["class", "global"],
                  "parameters": [ { "name": "Name", "type": "String", "required": true } ],
                  "metadata": { "kind": "example.category" }
                }
              ]
            }
          ]
        }
        """;

    private const string CategoriesPackageJson = """
        {
          "schemaVersion": 1,
          "id": "test.categories",
          "version": "1.0.0",
          "features": [
            {
              "name": "test.tools",
              "syntaxes": [
                {
                  "id": "log",
                  "category": "statement",
                  "pattern": [
                    { "kind": "keyword", "text": "log" },
                    { "kind": "expression", "capture": "value" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "expressionStatement",
                        "expression": {
                          "kind": "call",
                          "name": "print",
                          "arguments": [ { "kind": "capture", "capture": "value" } ]
                        }
                      }
                    ]
                  }
                },
                {
                  "id": "twice",
                  "category": "expressionHead",
                  "pattern": [
                    { "kind": "keyword", "text": "twice" },
                    { "kind": "expression", "capture": "value" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "expressionStatement",
                        "expression": {
                          "kind": "binary",
                          "operator": "*",
                          "left": { "kind": "capture", "capture": "value" },
                          "right": { "kind": "intLiteral", "value": 2 }
                        }
                      }
                    ]
                  }
                },
                {
                  "id": "observable",
                  "category": "modifier",
                  "pattern": [
                    { "kind": "keyword", "text": "observable" },
                    { "kind": "memberDeclaration", "capture": "member" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "passthrough",
                        "passthroughCapture": "member",
                        "metadata": { "kind": "test.observable" }
                      }
                    ]
                  }
                },
                {
                  "id": "service",
                  "category": "topLevelDeclaration",
                  "pattern": [
                    { "kind": "keyword", "text": "service" },
                    { "kind": "identifier", "capture": "name" },
                    { "kind": "parameterList", "capture": "parameters" },
                    { "kind": "block", "capture": "body" }
                  ],
                  "lowering": {
                    "declarations": [
                      {
                        "kind": "function",
                        "name": { "capture": "name" },
                        "parameters": { "capture": "parameters" },
                        "body": { "capture": "body" }
                      }
                    ]
                  }
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void Reader_AcceptsTheCompleteShortcutsPackage()
    {
        FletPackageReadResult result = FletPackageJsonReader.Read(ShortcutsPackageJson, "shortcuts.json");

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        FletPackage package = result.Package!;
        Assert.Equal("example.shortcuts", package.Id);
        Assert.Equal(new Version(1, 0, 0), package.Version);
        Assert.Equal(4, package.Features.Count);
        Assert.Equal(64, package.ContentHash.Length);
        FletPackageFeature singleton = package.Features.Single(f => f.Name == "example.singleton");
        Assert.True(singleton.Permissions.HasFlag(FletFeaturePermission.Compiler));
        Assert.Equal(
            "froglet.lowering.lazyInstance",
            singleton.Syntaxes.Single().Lowering.Declarations.Single().Handlers!.Single().Id);
    }

    [Fact]
    public void Reader_ReportsPreciseSchemaViolations()
    {
        FletPackageReadResult missingId = FletPackageJsonReader.Read(
            """{ "schemaVersion": 1, "version": "1.0.0", "features": [] }""",
            "bad.json");
        Assert.False(missingId.IsSuccess);
        Assert.Contains(missingId.Errors, error => error.Contains("'id' is required", StringComparison.Ordinal));
        Assert.Contains(missingId.Errors, error => error.Contains("at least one feature", StringComparison.Ordinal));

        FletPackageReadResult badPattern = FletPackageJsonReader.Read(
            """
            {
              "schemaVersion": 1, "id": "bad.pattern", "version": "1.0.0",
              "features": [
                {
                  "name": "bad.feature",
                  "syntaxes": [
                    {
                      "id": "broken",
                      "category": "statement",
                      "pattern": [ { "kind": "identifier", "capture": "x" } ],
                      "lowering": { "declarations": [ { "kind": "passthrough" } ] }
                    }
                  ]
                }
              ]
            }
            """,
            "bad.json");
        Assert.False(badPattern.IsSuccess);
        Assert.Contains(
            badPattern.Errors,
            error => error.Contains("must start with a literal keyword", StringComparison.Ordinal));

        FletPackageReadResult badSchema = FletPackageJsonReader.Read(
            """{ "schemaVersion": 7, "id": "a.b", "version": "1.0.0", "features": [] }""",
            "bad.json");
        Assert.Contains(badSchema.Errors, error => error.Contains("schemaVersion 7", StringComparison.Ordinal));

        FletPackageReadResult invalidJson = FletPackageJsonReader.Read("{ not json", "bad.json");
        Assert.Contains(invalidJson.Errors, error => error.StartsWith("invalid JSON", StringComparison.Ordinal));
    }

    [Fact]
    public void Reader_ContentHashIsStableAndContentSensitive()
    {
        string first = FletPackageJsonReader.Read(ShortcutsPackageJson, "a.json").Package!.ContentHash;
        string second = FletPackageJsonReader.Read(ShortcutsPackageJson, "b.json").Package!.ContentHash;
        string changed = FletPackageJsonReader.Read(
            ShortcutsPackageJson.Replace("1.0.0", "1.0.1", StringComparison.Ordinal),
            "c.json").Package!.ContentHash;

        Assert.Equal(first, second);
        Assert.NotEqual(first, changed);
    }

    [Fact]
    public void Resolver_ReportsVersionDependencyAndCycleProblems()
    {
        FletPackage Incompatible() => FletPackageJsonReader.Read(
            """
            {
              "schemaVersion": 1, "id": "future.pkg", "version": "1.0.0",
              "froglet": { "minimumVersion": "99.0" },
              "features": [ { "name": "future.feature" } ]
            }
            """,
            "future.json").Package!;
        FletPackage DependsOnMissing() => FletPackageJsonReader.Read(
            """
            {
              "schemaVersion": 1, "id": "needy.pkg", "version": "1.0.0",
              "dependencies": [ { "id": "absent.pkg", "minimumVersion": "2.0" } ],
              "features": [ { "name": "needy.feature" } ]
            }
            """,
            "needy.json").Package!;
        FletPackage CycleA() => FletPackageJsonReader.Read(
            """
            {
              "schemaVersion": 1, "id": "cycle.a", "version": "1.0.0",
              "dependencies": [ { "id": "cycle.b", "minimumVersion": "1.0" } ],
              "features": [ { "name": "cycle.feature_a" } ]
            }
            """,
            "a.json").Package!;
        FletPackage CycleB() => FletPackageJsonReader.Read(
            """
            {
              "schemaVersion": 1, "id": "cycle.b", "version": "1.0.0",
              "dependencies": [ { "id": "cycle.a", "minimumVersion": "1.0" } ],
              "features": [ { "name": "cycle.feature_b" } ]
            }
            """,
            "b.json").Package!;

        SourceText source = SourceText.From("", "resolver.flet");
        DiagnosticBag diagnostics = new();
        FletPackageResolver.Resolve(
            [Incompatible(), DependsOnMissing(), CycleA(), CycleB()],
            diagnostics,
            source,
            new TextSpan(0, 0));

        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1702");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1703");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Code == "FLET1704");

        DiagnosticBag duplicates = new();
        FletPackage original = FletPackageJsonReader.Read(ShortcutsPackageJson, "one.json").Package!;
        FletPackage copy = FletPackageJsonReader.Read(ShortcutsPackageJson, "two.json").Package!;
        FletPackageResolver.Resolve([original, copy], duplicates, source, new TextSpan(0, 0));
        Assert.Contains(duplicates, diagnostic => diagnostic.Code == "FLET1705");
    }

    [Fact]
    public void Compile_ComponentWithoutUse_ReportsActivationDiagnostic()
    {
        FletCompilationResult result = CompileWithShortcuts(
            """
            component TestComponent {
                Int health;
            }
            """);

        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1709");
        Assert.Contains("use example.components;", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ComponentSharedAndSingleton_LowerAndExecuteInVmAndIl()
    {
        const string source = """
            use example.components;
            use example.storage;
            use example.singleton;

            component TestComponent {
                Int health;
            }

            shared Int score;

            singleton class GameServices {
                Int startedAt;
            }

            TestComponent first = TestComponent();
            first.health = 7;
            score = 41;
            score += 1;

            GameServices services = GameServices.Instance();
            Bool sameInstance = services == GameServices.Instance();
            print("component health", first.health);
            print("shared score", score);
            print("singleton stable", sameInstance);
            """;

        string expected =
            $"component health 7{Environment.NewLine}" +
            $"shared score 42{Environment.NewLine}" +
            $"singleton stable true{Environment.NewLine}";
        AssertVmIlParity(source, expected, out FletCompilationResult result);
        Assert.Contains(result.ExtensionMetadata, record =>
            record.Kind == "example.component" && record.TargetName == "TestComponent");
        Assert.Contains(result.ExtensionMetadata, record =>
            record.Kind == "example.shared" && record.TargetName == "score");
    }

    [Fact]
    public void Compile_SharedWithInitializer_UsesTheCapturedExpression()
    {
        AssertVmIlParity(
            """
            use example.storage;
            shared Int lives = 3 + 1;
            print(lives);
            """,
            $"4{Environment.NewLine}",
            out _);
    }

    [Fact]
    public void Compile_StatementExpressionModifierAndFunctionCategories_Lower()
    {
        const string source = """
            use test.tools;

            service greet(name: String) {
                log name;
            }

            class Holder {
                observable Int value;
            }

            Holder holder = Holder();
            holder.value = twice 21;
            greet("frog");
            log holder.value;
            """;

        string expected = $"frog{Environment.NewLine}42{Environment.NewLine}";
        AssertVmIlParity(source, expected, out FletCompilationResult result, CategoriesPackageJson);
        Assert.Contains(result.ExtensionMetadata, record =>
            record.Kind == "test.observable" && record.TargetName == "value");
    }

    [Fact]
    public void Compile_ExtensionsInsideLambdaBodiesAreLowered()
    {
        const string source = """
            use test.tools;
            var f = fun(x) => twice x;
            var g = fun(x) { log x; };
            print(f(21));
            g(3);
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output, [CategoriesPackageJson]);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}3{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_ExtensionsInsideMatchSubjectsAndArmsAreLowered()
    {
        const string source = """
            use test.tools;
            var value = match (twice 1) { 2 => twice 21, _ => 0 };
            match (value) { 42 => { log value; }, _ => { log 0; } }
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output, [CategoriesPackageJson]);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Compile_MatchChildBlockRetainsExtensionWildcardMeaning()
    {
        string package = CategoriesPackageJson.Replace(
            "{ \"kind\": \"keyword\", \"text\": \"twice\" },",
            "{ \"kind\": \"keyword\", \"text\": \"_\" }, { \"kind\": \"punctuation\", \"text\": \"=>\" },",
            StringComparison.Ordinal);
        const string source = """
            use test.tools;
            fun match(x, children: List): Int { return children[0]; }
            var value = match(1) { _ => 21; };
            print(value);
            """;
        StringWriter output = new();
        FletHost host = CreateHost(output, [package]);
        FletCompilationResult compilation = FletCompilation.Create(source).Compile(host);
        Assert.True(compilation.IsSuccess, FormatDiagnostics(compilation));
        using FletVirtualMachine vm = new(compilation.Module!, host);
        FletExecutionResult result = vm.Execute();
        Assert.True(result.IsSuccess, result.Error?.ToString());
        Assert.Equal($"42{Environment.NewLine}", output.ToString());
    }

    [Fact]
    public void Lowering_RemovesEveryExtensionNodeAndPreservesSpans()
    {
        FletPackage package = FletPackageJsonReader.Read(ShortcutsPackageJson, "shortcuts.json").Package!;
        SourceText source = SourceText.From(
            """
            use example.components;
            component TestComponent {
                Int health;
            }
            """,
            "boundary.flet");
        DiagnosticBag diagnostics = new();
        FletPackageSet set = FletPackageResolver.Resolve([package], diagnostics, source, new TextSpan(0, 0));
        FletResolvedFeature feature = set.Features.Single(f => f.Feature.Name == "example.components");
        FletActiveSyntaxSet activeSet = FletActiveSyntaxSet.Create(
            [feature],
            set,
            diagnostics,
            source,
            new TextSpan(0, 0));

        SyntaxTree parsed = SyntaxTree.Parse(source, activeSet);
        Assert.Empty(parsed.Diagnostics);
        ExtensionDeclarationSyntax extension = parsed.Root.Statements
            .OfType<ExtensionDeclarationSyntax>()
            .Single();
        Assert.Equal("example.components", extension.FeatureName);
        Assert.True(FletExtensionLowerer.ContainsExtensionNodes(parsed));

        SyntaxTree lowered = FletExtensionLowerer.Lower(
            parsed,
            activeSet,
            new Dictionary<string, FletFeaturePermission>(),
            new Dictionary<string, IFletLoweringHandler>(),
            diagnostics,
            out _);

        Assert.Empty(diagnostics);
        Assert.False(FletExtensionLowerer.ContainsExtensionNodes(lowered));
        ClassDeclarationSyntax loweredClass = lowered.Root.Statements
            .OfType<ClassDeclarationSyntax>()
            .Single();
        SyntaxToken originalName = extension.Captures.Single(c => c.Name == "name").Value as SyntaxToken
            ?? throw new InvalidOperationException("missing capture");
        Assert.Equal(originalName.Span, loweredClass.Identifier.Span);
        Assert.Equal(extension.Span.Start, loweredClass.ClassKeyword.Span.Start);
    }

    [Fact]
    public void Compile_KeywordClaimedByTwoPackages_NamesBothPackagesAndFeatures()
    {
        const string conflicting = """
            {
              "schemaVersion": 1, "id": "conflict.pkg", "version": "1.0.0",
              "features": [
                {
                  "name": "conflict.components",
                  "syntaxes": [
                    {
                      "id": "component",
                      "category": "typeDeclaration",
                      "pattern": [
                        { "kind": "keyword", "text": "component" },
                        { "kind": "identifier", "capture": "name" },
                        { "kind": "classBody", "capture": "body" }
                      ],
                      "lowering": {
                        "declarations": [
                          { "kind": "class", "name": { "capture": "name" }, "body": { "capture": "body" } }
                        ]
                      }
                    }
                  ]
                }
              ]
            }
            """;

        FletCompilationResult result = CompileWithShortcuts(
            """
            use example.components;
            use conflict.components;
            component TestComponent {
            }
            """,
            extraPackageJson: conflicting);

        // Two packages claiming one keyword is an error where a module turns both on: which syntax a line means must
        // never be a guess. Installed side by side, each used by its own files, they are no conflict.
        Assert.False(result.IsSuccess);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics, d => d.Code == "FLET1745");
        Assert.Contains("example.shortcuts", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("conflict.pkg", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("example.components", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("conflict.components", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'component'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_ReservedKeywordExtension_ReportsFLET1744()
    {
        const string reserved = """
            {
              "schemaVersion": 1, "id": "reserved.pkg", "version": "1.0.0",
              "features": [
                {
                  "name": "reserved.feature",
                  "syntaxes": [
                    {
                      "id": "clash",
                      "category": "statement",
                      "pattern": [ { "kind": "keyword", "text": "class" } ],
                      "lowering": {
                        "declarations": [
                          {
                            "kind": "expressionStatement",
                            "expression": { "kind": "intLiteral", "value": 1 }
                          }
                        ]
                      }
                    }
                  ]
                }
              ]
            }
            """;

        // The reader refuses the document…
        FletPackageReadResult read = FletPackageJsonReader.Read(reserved, "reserved.json");
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Issues, issue => issue.Code == "FLET1744" && issue.Message.Contains("'class'", StringComparison.Ordinal));

        // …and activation refuses a package a host built in C#, which never went through the reader.
        FletPackage hostBuilt = new(
            "reserved.pkg", new Version(1, 0, 0), new Version(0, 1), [],
            [new FletPackageFeature("reserved.feature", FletFeaturePermission.Declarative, [], [],
                [new FletSyntaxExtension("clash", FletSyntaxCategory.Statement, FletSyntaxContexts.Block | FletSyntaxContexts.TopLevel,
                    [new FletPatternElement(FletPatternElementKind.Keyword, "class")],
                    new FletLoweringTemplate([new FletDeclarationTemplate("expressionStatement",
                        Expression: new FletExpressionTemplate("intLiteral", IntegerValue: 1))]))],
                [])],
            "reserved.json", "hash");
        FletHost host = new FletHostBuilder()
            .AddModule(new StandardFletModule(new StringWriter()), exposeGlobally: true)
            .AddPackage(hostBuilt)
            .Build();
        FletCompilationResult result = FletCompilation.Create("use reserved.feature;\nprint(1);", "modding-test.flet").Compile(host);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1744");
    }

    [Fact]
    public void Compile_AnnotationsValidateAndGenerateAcrossVmAndIl()
    {
        const string source = """
            use example.components;
            use example.annotations;

            @GenerateEquality
            @Category(Name = "gameplay")
            component Position {
                Int x;
                Int y;
            }

            Position first = Position();
            first.x = 3;
            first.y = 4;
            Position second = Position();
            second.x = 3;
            second.y = 4;
            print("equal", first == second);
            print("hash", first.hashCode() == second.hashCode());
            """;

        string expected = $"equal true{Environment.NewLine}hash true{Environment.NewLine}";
        AssertVmIlParity(source, expected, out FletCompilationResult result);
        FletExtensionMetadataRecord category = Assert.Single(
            result.ExtensionMetadata,
            record => record.Kind == "example.category");
        Assert.Equal("Position", category.TargetName);
        Assert.Equal("gameplay", category.Values["argument.Name"]);
    }

    [Fact]
    public void Compile_AnnotationMisuse_ReportsStableDiagnostics()
    {
        FletCompilationResult unknown = CompileWithShortcuts(
            """
            use example.components;
            @Missing
            component Alpha {
            }
            """);
        Assert.Contains(unknown.Diagnostics, diagnostic => diagnostic.Code == "FLET1712");

        FletCompilationResult wrongTarget = CompileWithShortcuts(
            """
            use example.annotations;
            @GenerateEquality
            fun helper(): Int {
                return 1;
            }
            """);
        Assert.Contains(wrongTarget.Diagnostics, diagnostic => diagnostic.Code == "FLET1713");

        FletCompilationResult missingArgument = CompileWithShortcuts(
            """
            use example.annotations;
            @Category
            class Beta {
            }
            """);
        Assert.Contains(missingArgument.Diagnostics, diagnostic => diagnostic.Code == "FLET1714");

        FletCompilationResult repeated = CompileWithShortcuts(
            """
            use example.annotations;
            @Category(Name = "one")
            @Category(Name = "two")
            class Gamma {
            }
            """);
        Assert.Contains(repeated.Diagnostics, diagnostic => diagnostic.Code == "FLET1714");

        FletCompilationResult orphan = CompileWithShortcuts(
            """
            use example.annotations;
            print(1);
            @Category(Name = "orphan")
            """);
        Assert.Contains(orphan.Diagnostics, diagnostic => diagnostic.Code == "FLET1713");
    }

    [Fact]
    public void Compile_UnknownHandlerReference_ReportsFLET1715()
    {
        const string package = """
            {
              "schemaVersion": 1, "id": "handlerless.pkg", "version": "1.0.0",
              "features": [
                {
                  "name": "handlerless.feature",
                  "permissions": ["declarative", "compiler"],
                  "syntaxes": [
                    {
                      "id": "special",
                      "category": "typeDeclaration",
                      "pattern": [
                        { "kind": "keyword", "text": "special" },
                        { "kind": "identifier", "capture": "name" },
                        { "kind": "classBody", "capture": "body" }
                      ],
                      "lowering": {
                        "declarations": [
                          {
                            "kind": "class",
                            "name": { "capture": "name" },
                            "body": { "capture": "body" },
                            "handlers": [ { "id": "missing.handler", "version": "1.0" } ]
                          }
                        ]
                      }
                    }
                  ]
                }
              ]
            }
            """;

        FletCompilationResult result = Compile(
            """
            use handlerless.feature;
            special Thing {
            }
            """,
            [package]);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic =>
            diagnostic.Code == "FLET1715" &&
            diagnostic.Message.Contains("missing.handler", StringComparison.Ordinal));
    }

    [Fact]
    public void Compile_ProjectPackages_LoadAuthorizationAndPermissionsFromManifest()
    {
        using TemporaryModdingProject project = TemporaryModdingProject.Create(
            ShortcutsPackageJson,
            """
            include std
            package example-shortcuts
            feature example.components
            feature example.singleton
            """,
            """
            use example.components;
            use example.singleton;

            component TestComponent {
                Int health;
            }

            singleton class Services {
                Int value;
            }

            print("ok");
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath);

        // example.singleton is authorized without its required 'compiler' permission: activation
        // fails with FLET1603 and the handler is rejected with FLET1715.
        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1715");
    }

    [Fact]
    public void Compile_ProjectPackages_FullyAuthorized_ExecuteFromDisk()
    {
        using TemporaryModdingProject project = TemporaryModdingProject.Create(
            ShortcutsPackageJson,
            """
            include std
            package example-shortcuts
            feature example.components
            feature example.singleton compiler
            """,
            """
            use example.components;
            use example.singleton;

            component TestComponent {
                Int health;
            }

            singleton class Services {
                Int value;
            }

            Services services = Services.Instance();
            TestComponent thing = TestComponent();
            thing.health = 5;
            print("physical", thing.health, services == Services.Instance());
            """);

        FletCompilationResult result = CompilePhysical(project.EntryPath, out StringWriter output);
        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        FletHost host = CreateHost(output, []);
        using FletVirtualMachine vm = new(result.Module!, CompilePhysicalHost(output));
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal($"physical 5 true{Environment.NewLine}", output.ToString());
        _ = host;
    }

    [Fact]
    public void Compile_PackagePathTraversalAndInvalidJson_ReportDiagnostics()
    {
        using TemporaryModdingProject traversal = TemporaryModdingProject.Create(
            ShortcutsPackageJson,
            """
            include std
            package ../outside
            """,
            "print(1);");
        FletCompilationResult traversalResult = CompilePhysical(traversal.EntryPath);
        Assert.Contains(traversalResult.Diagnostics, diagnostic => diagnostic.Code == "FLET1706");

        using TemporaryModdingProject invalid = TemporaryModdingProject.Create(
            "{ this is not json",
            """
            include std
            package example-shortcuts
            """,
            "print(1);");
        FletCompilationResult invalidResult = CompilePhysical(invalid.EntryPath);
        Assert.Contains(invalidResult.Diagnostics, diagnostic => diagnostic.Code == "FLET1701");
    }

    [Fact]
    public void Compile_ExpansionDepthLimit_ReportsFLET1711()
    {
        const string nestingPackage = """
            {
              "schemaVersion": 1, "id": "nesting.pkg", "version": "1.0.0",
              "features": [
                {
                  "name": "nesting.feature",
                  "syntaxes": [
                    {
                      "id": "wrap",
                      "category": "typeDeclaration",
                      "contexts": ["topLevel", "classBody"],
                      "pattern": [
                        { "kind": "keyword", "text": "wrap" },
                        { "kind": "identifier", "capture": "name" },
                        { "kind": "classBody", "capture": "body" }
                      ],
                      "lowering": {
                        "declarations": [
                          { "kind": "class", "name": { "capture": "name" }, "body": { "capture": "body" } }
                        ]
                      }
                    }
                  ]
                }
              ]
            }
            """;

        string nested = "use nesting.feature;\n";
        for (int index = 0; index < 20; index++)
            nested += $"wrap Level{index} {{\n";
        nested += new string('}', 20);

        FletCompilationResult result = Compile(nested, [nestingPackage]);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1711");
    }

    [Fact]
    public void Compile_GeneratedNameCollision_ReportsFLET1716()
    {
        const string collisionPackage = """
            {
              "schemaVersion": 1, "id": "collision.pkg", "version": "1.0.0",
              "features": [
                {
                  "name": "collision.feature",
                  "syntaxes": [
                    {
                      "id": "mint",
                      "category": "typeDeclaration",
                      "pattern": [
                        { "kind": "keyword", "text": "mint" },
                        { "kind": "identifier", "capture": "name" }
                      ],
                      "lowering": {
                        "declarations": [
                          { "kind": "class", "name": { "template": "__froglet_minted" } }
                        ]
                      }
                    }
                  ]
                }
              ]
            }
            """;

        FletCompilationResult result = Compile(
            """
            use collision.feature;
            mint first
            mint second
            print(1);
            """,
            [collisionPackage]);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1716");
    }

    [Fact]
    public void Compile_RepeatedCompilationIsDeterministic()
    {
        const string source = """
            use example.components;
            use example.storage;

            component TestComponent {
                Int health;
            }

            shared Int score = 2;
            print(score);
            """;

        FletCompilationResult first = CompileWithShortcuts(source);
        FletCompilationResult second = CompileWithShortcuts(source);

        Assert.True(first.IsSuccess, FormatDiagnostics(first));
        Assert.True(second.IsSuccess, FormatDiagnostics(second));
        Assert.Equal(first.Module!.Instructions, second.Module!.Instructions);
        Assert.Equal(first.Module.Constants.Count, second.Module.Constants.Count);
        Assert.Equal(
            first.ExtensionMetadata.Select(record => (record.FeatureName, record.Kind, record.TargetName)),
            second.ExtensionMetadata.Select(record => (record.FeatureName, record.Kind, record.TargetName)));
    }

    [Fact]
    public void Example_ShippedPackageProjectCompilesFromTheRepository()
    {
        string? root = FindRepositoryRoot();
        Assert.False(root is null, "repository root with Examples/Froglet/packages was not found");
        string entry = Path.Combine(root!, "Examples", "Froglet", "packages", "shortcuts.flet");
        Assert.True(File.Exists(entry), entry);

        FletCompilationResult result = CompilePhysical(entry, out StringWriter output);
        Assert.True(result.IsSuccess, FormatDiagnostics(result));
        using FletVirtualMachine vm = new(result.Module!, CompilePhysicalHost(output));
        Assert.True(vm.Execute().IsSuccess);
        Assert.Contains("singleton stable true", output.ToString(), StringComparison.Ordinal);
    }

    private const string SettingsPackageJson = """
        {
          "schemaVersion": 1,
          "id": "example.settings",
          "version": "1.0.0",
          "froglet": { "minimumVersion": "0.1" },
          "features": [
            {
              "name": "example.settings",
              "syntaxes": [
                {
                  "id": "settings",
                  "category": "typeDeclaration",
                  "pattern": [
                    { "kind": "keyword", "text": "settings" },
                    { "kind": "identifier", "capture": "name" },
                    { "kind": "punctuation", "text": "{" },
                    {
                      "kind": "repeat", "maxCount": 16,
                      "elements": [
                        { "kind": "identifier", "capture": "key" },
                        { "kind": "punctuation", "text": ";" }
                      ]
                    },
                    { "kind": "punctuation", "text": "}" }
                  ],
                  "lowering": {
                    "declarations": [
                      { "kind": "enum", "name": { "template": "{name}Key" }, "cases": { "capture": "key" } },
                      {
                        "kind": "class",
                        "name": { "capture": "name" },
                        "fields": [
                          {
                            "type": { "template": "String" }, "name": { "capture": "key" }, "forEach": "key",
                            "default": { "kind": "stringTemplate", "template": "<{key}>" }
                          },
                          {
                            "type": { "template": "String" }, "name": { "template": "label" }, "static": true,
                            "default": {
                              "kind": "binary", "operator": "+",
                              "left": { "kind": "stringTemplate", "template": "{name}" },
                              "right": { "kind": "call", "name": "suffix" }
                            }
                          }
                        ]
                      },
                      {
                        "kind": "global",
                        "name": { "template": "{name}Twice" },
                        "type": { "template": "Int" },
                        "value": { "kind": "binary", "operator": "*", "left": { "kind": "call", "name": "two" }, "right": { "kind": "intLiteral", "value": 2 } }
                      },
                      {
                        "kind": "function",
                        "name": { "template": "reset_{key}" },
                        "forEach": "key"
                      }
                    ]
                  }
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void Lowering_RepeatsMembersBuildsEnumsAndInitializesStatics()
    {
        const string source = """
            use example.settings;

            fun suffix(): String {
                return "!";
            }

            fun two(): Int {
                return 2;
            }

            settings Prefs { theme; locale; }

            var prefs = Prefs();
            print(prefs.theme + prefs.locale);
            print(Prefs.label);
            print(PrefsTwice);
            print(PrefsKey.locale == PrefsKey.locale);
            print(PrefsKey.theme == PrefsKey.locale);
            reset_theme();
            reset_locale();
            """;

        string expected = string.Join(Environment.NewLine, "<theme><locale>", "Prefs!", "4", "true", "false") + Environment.NewLine;
        AssertVmIlParity(source, expected, out FletCompilationResult result,
            SettingsPackageJson);
        Assert.True(result.IsSuccess);
    }

    [Fact]
    public void Lowering_ReportsAnEnumVariantGeneratedTwice()
    {
        FletCompilationResult result = Compile("""
            use example.settings;

            fun suffix(): String {
                return "!";
            }

            fun two(): Int {
                return 2;
            }

            settings Twice { theme; theme; }
            """, [SettingsPackageJson]);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1716" &&
            diagnostic.Message.Contains("'theme' twice", StringComparison.Ordinal));
    }

    [Fact]
    public void Reader_AcceptsEnumsRepetitionAndExpressionInitializers()
    {
        FletPackageReadResult result = FletPackageJsonReader.Read(SettingsPackageJson, "settings.json");

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        IReadOnlyList<FletDeclarationTemplate> declarations =
            result.Package!.Features.Single().Syntaxes.Single().Lowering.Declarations;
        Assert.Equal("key", declarations[0].Cases!.Capture);
        Assert.Equal("key", declarations[1].Fields![0].ForEach);
        Assert.Equal("binary", declarations[2].Value!.Kind);
        Assert.Equal("key", declarations[3].ForEach);
    }

    private static void AssertVmIlParity(
        string source,
        string expectedOutput,
        out FletCompilationResult vmResult,
        string packageJson = ShortcutsPackageJson)
    {
        StringWriter vmOutput = new();
        FletHost vmHost = CreateHost(vmOutput, [packageJson]);
        vmResult = FletCompilation.Create(source, "modding-vm.flet").Compile(vmHost);
        Assert.True(vmResult.IsSuccess, FormatDiagnostics(vmResult));
        using FletVirtualMachine vm = new(vmResult.Module!, vmHost);
        Assert.True(vm.Execute().IsSuccess);
        Assert.Equal(expectedOutput, vmOutput.ToString());

        StringWriter ilOutput = new();
        FletHost ilHost = CreateHost(ilOutput, [packageJson]);
        FletCompilationResult ilResult = FletCompilation.Create(source, "modding-il.flet").Compile(ilHost);
        Assert.True(ilResult.IsSuccess, FormatDiagnostics(ilResult));
        FletIlModuleCompilationResult ilCompilation = new FletIlCompiler(ilResult.Module!, ilHost).CompileModule();
        Assert.True(ilCompilation.IsSuccess, ilCompilation.FailureReason);
        ilCompilation.Module!.Initialize();
        Assert.Equal(expectedOutput, ilOutput.ToString());
    }

    private static FletCompilationResult CompileWithShortcuts(string source, string? extraPackageJson = null) =>
        Compile(source, extraPackageJson is null ? [ShortcutsPackageJson] : [ShortcutsPackageJson, extraPackageJson]);

    private static FletCompilationResult Compile(string source, IReadOnlyList<string> packageJsonDocuments)
    {
        FletHost host = CreateHost(new StringWriter(), packageJsonDocuments);
        return FletCompilation.Create(source, "modding-test.flet").Compile(host);
    }

    private static FletHost CreateHost(StringWriter output, IReadOnlyList<string> packageJsonDocuments)
    {
        FletHostBuilder builder = new FletHostBuilder()
            .AddModule(new StandardFletModule(output), exposeGlobally: true)
            .AddStandardLoweringHandlers();
        foreach (string json in packageJsonDocuments)
        {
            FletPackageReadResult package = FletPackageJsonReader.Read(json, "test-package.json");
            Assert.True(package.IsSuccess, string.Join("; ", package.Errors));
            builder.AddPackage(package.Package!);
        }
        return builder.Build();
    }

    private static FletCompilationResult CompilePhysical(string entryPath) =>
        CompilePhysical(entryPath, out _);

    private static FletCompilationResult CompilePhysical(string entryPath, out StringWriter output)
    {
        output = new StringWriter();
        FletHost host = CompilePhysicalHost(output);
        return FletCompilation.Create(File.ReadAllText(entryPath), entryPath).Compile(host);
    }

    private static FletHost CompilePhysicalHost(StringWriter output) => new FletHostBuilder()
        .AddModule(new StandardFletModule(output), exposeGlobally: true)
        .AddStandardLoweringHandlers()
        .Build();

    private static string FormatDiagnostics(FletCompilationResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static string? FindRepositoryRoot()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null)
        {
            if (Directory.Exists(Path.Combine(directory, "Examples", "Froglet", "packages")))
                return directory;
            directory = Path.GetDirectoryName(directory);
        }
        return null;
    }

    private sealed class TemporaryModdingProject : IDisposable
    {
        private TemporaryModdingProject(string directoryPath, string entryPath)
        {
            DirectoryPath = directoryPath;
            EntryPath = entryPath;
        }

        public string DirectoryPath { get; }

        public string EntryPath { get; }

        public static TemporaryModdingProject Create(string packageJson, string manifest, string entrySource)
        {
            string directoryPath = Path.Combine(Path.GetTempPath(), $"froglet-modding-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(directoryPath, "example-shortcuts"));
            File.WriteAllText(
                Path.Combine(directoryPath, "example-shortcuts", "froglet-package.json"),
                packageJson);
            File.WriteAllText(Path.Combine(directoryPath, $"{FletProjectManifest.DefaultFileName}"), manifest);
            string entryPath = Path.Combine(directoryPath, "game.flet");
            File.WriteAllText(entryPath, entrySource);
            return new TemporaryModdingProject(directoryPath, entryPath);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(DirectoryPath, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
