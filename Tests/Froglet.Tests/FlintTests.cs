using System.Text.Json;
using Froglet.Compilation;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.StandardLibrary;
using Froglet.StandardLibrary.Trace;
using Froglet.Runtime;
using Xunit;

namespace Froglet.Tests;

public sealed class FlintTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "froglet-flint-" + Guid.NewGuid().ToString("N"));
    private readonly FletHost _host = new FletHostBuilder()
        .AddModule(new StandardFletModule(TextWriter.Null), exposeGlobally: true)
        .AddModule(new StandardTraceModule()).Build();

    public FlintTests() => Directory.CreateDirectory(_root);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private FletCompilationResult Compile(string source, string[] rules, string[]? syntax = null, bool activate = true)
    {
        File.WriteAllText(Path.Combine(_root, "rules.json"), JsonSerializer.Serialize(new
        {
            schemaVersion = 1, id = "test.flint", version = "0.1.0",
            features = new[] { new { name = "test.strict", validationRules = rules, forbiddenSyntax = syntax ?? [] } },
        }));
        File.WriteAllText(Path.Combine(_root, "project.pad"),
            "project test {\ninclude std\nextensions = [\"rules.json\"]\n" +
            (activate ? "features { test.strict = [declarative] }\n" : "") + "}");
        string path = Path.Combine(_root, "main.flet");
        File.WriteAllText(path, source);
        return FletCompilation.Create(source, path).Compile(_host);
    }

    [Fact]
    public void InstallationDoesNotEnableRulesAndExplicitActivationDoes()
    {
        const string source = "var value = 1;\nfun run(x) { print(x); }\nrun(value);";
        Assert.True(Compile(source, ["explicit-types", "no-any"], activate: false).IsSuccess);
        FletCompilationResult strict = Compile(source, ["explicit-types", "no-any"]);
        Assert.False(strict.IsSuccess);
        Assert.Contains(strict.Diagnostics, diagnostic => diagnostic.Code == "FLINT1001");
        Assert.True(strict.ValidationPolicy.Has("no-any"));
    }

    [Fact]
    public void SyntaxMutabilityReferencesAndTypesAreEnforced()
    {
        FletCompilationResult result = Compile(
            "Any dynamic = 1; Int value = 1; ref Int alias = value; fun run(x) {}",
            ["explicit-types", "no-any", "explicit-mutability", "no-ref"], ["type-first-declaration"]);
        foreach (string code in new[] { "FLINT1001", "FLINT1002", "FLINT1003", "FLINT1004", "FLINT1005" })
            Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == code);
    }

    [Fact]
    public void StaticallyUnknownExpressionIsRejectedWithoutRequiringExplicitTypes()
    {
        FletCompilationResult result = Compile("fun dynamic(x) { print(x); }\ndynamic(1);", ["no-any"]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLINT1002");
    }

    [Fact]
    public void NumericConversionNeedsAnExplicitConversion()
    {
        Assert.True(Compile("var value: Float = 1;", [], activate: false).IsSuccess);
        Assert.Contains(Compile("var value: Float = 1;", ["no-implicit-numeric-conversions"]).Diagnostics,
            diagnostic => diagnostic.Code == "FLET1215");
        Assert.True(Compile("var value: Float = Float(1);", ["no-implicit-numeric-conversions"]).IsSuccess);
        Assert.Contains(Compile("fun take(x: Float): Void {}\ntake(1);", ["no-implicit-numeric-conversions"]).Diagnostics,
            diagnostic => diagnostic.Code == "FLET1216");
    }

    [Fact]
    public void NullSkippingAndDiscardedResultsAreRejectedButHandlingRemainsValid()
    {
        Assert.Contains(Compile("var values: List<Int>? = null; for (value in values?) { print(value); }",
            [], ["nullable-loop"]).Diagnostics, diagnostic => diagnostic.Code == "FLINT1005");
        const string producer = "fun read(): Result<Int, Error> { return Ok(1); }\n";
        Assert.Contains(Compile(producer + "read();", ["must-use-result"]).Diagnostics,
            diagnostic => diagnostic.Code == "FLINT1006");
        Assert.True(Compile(producer + "var result: Result<Int, Error> = read();", ["must-use-result"]).IsSuccess);
    }

    [Theory]
    [InlineData("var twice = x => x * 2;", 14)]
    [InlineData("var add = (a: Int, b: Int) => a + b;", 27)]
    [InlineData("var zero = () => 0;", 14)]
    [InlineData("var inc = fun(x: Int) => x + 1;", 22)]
    [InlineData("var make = fun() => {\"a\": 1};", 17)]
    public void FatArrowLambdaAliasIsRejectedOnlyWhenForbidden(string source, int arrowStart)
    {
        Assert.True(Compile(source, []).IsSuccess);
        FletCompilationResult result = Compile(source, [], ["fat-arrow-lambda"]);
        Assert.False(result.IsSuccess);
        var finding = Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FLINT1005");
        Assert.Equal(arrowStart, finding.Span.Start);
        Assert.Equal(2, finding.Span.Length);
    }

    [Fact]
    public void ThinArrowLambdasAndMatchArmsPassTheFatArrowRule()
    {
        FletCompilationResult result = Compile("""
            var values: List<Int> = [1, 2, 3, 4];
            var total: Int = values.filter(s -> s > 1).map((s: Int) -> s * 10).sum();
            var block = fun(x: Int) -> { var t = x * 2; t > 3 };
            var label: String = match (total) {
                90 => "ninety",
                _ => "other",
            };
            print(label);
            """, [], ["fat-arrow-lambda"]);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [Fact]
    public void UnusedImportsAreBuildErrorsAndImportedProjectSourcesAreChecked()
    {
        File.WriteAllText(Path.Combine(_root, "module.flet"),
            "export fun used(): Int { return 1; }\nexport fun unused(): Int { return 2; }");
        FletCompilationResult result = Compile("import module.{used, unused}; print(used());", ["unused-imports"]);
        Assert.Single(result.Diagnostics, diagnostic => diagnostic.Code == "FROG2201");
        Assert.False(result.IsSuccess);
        File.WriteAllText(Path.Combine(_root, "module.flet"), "export fun used(x) { return x; }");
        result = Compile("import module.{used}; print(used(1));", ["explicit-types"]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLINT1001" &&
            diagnostic.FilePath == Path.Combine(_root, "module.flet"));
    }

    [Theory]
    [InlineData("not-a-rule", "class")]
    [InlineData("no-any", "not-a-syntax")]
    public void UnknownRulesAndSyntaxAreConfigurationErrors(string rule, string syntax)
    {
        FletCompilationResult result = Compile("", [rule], [syntax]);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1743");
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void MissingAuthorizedFeatureCannotSilentlyDisableValidation()
    {
        Compile("", []);
        File.WriteAllText(Path.Combine(_root, "project.pad"),
            "project test {\ninclude std\nextensions = [\"rules.json\"]\nfeatures { test.missing = [declarative] }\n}");
        FletCompilationResult result = FletCompilation.Create("", Path.Combine(_root, "main.flet")).Compile(_host);
        Assert.Contains(result.Diagnostics, diagnostic => diagnostic.Code == "FLET1601");
    }

    [Fact]
    public void NullMapIsSkippedAndOptionalGetOnlyCreatesMissingValues()
    {
        FletCompilationResult result = Compile("""
            var calls: Int = 0;
            fun greet(): String {
                calls += 1;
                return "hello";
            }
            fun fill(map: Map<String, String>?): Void {
                if (map != null) {
                    map["world"] = map.get("world") ?? greet();
                }
            }
            fill(null);
            var values: Map<String, String> = Map<String, String>();
            fill(values);
            fill(values);
            """, ["explicit-types", "no-any", "explicit-mutability", "no-ref", "must-use-result",
                "no-implicit-numeric-conversions"]);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        using FletVirtualMachine vm = new(result.Module!, _host);
        Assert.True(vm.Execute().IsSuccess);
        Assert.True(vm.TryGetGlobal("calls", out FletValue calls));
        Assert.Equal(FletValue.FromInteger(1), calls);
    }

    [Fact]
    public void GeneratedDeclarationsDoNotTriggerSourceStyleRules()
    {
        const string source = "include std.trace as trace;\ntrace.measure(\"work\", fun(): Void {});";
        FletCompilationResult result = Compile(source, ["explicit-types"]);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
        result = Compile(source + "\nimport missing.{work};", ["explicit-types"]);
        Assert.False(result.IsSuccess);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "FLINT1001");
        File.WriteAllText(Path.Combine(_root, "module.flet"), """
            include std.trace as trace;
            export fun work(): Void {
                trace.measure("work", fun(): Void {});
            }
            """);
        result = Compile("import module.{work};\nwork();", ["explicit-types"]);
        Assert.True(result.IsSuccess, string.Join(Environment.NewLine, result.Diagnostics));
    }
}
