using System.Collections.Immutable;

using Froglet.Generators;
using Froglet.Hosting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Froglet.Tests;

public sealed class NativeGeneratorDiagnosticTests
{
    [Fact]
    public void Generator_ReportsDeterministicTypeMemberConstructorAndEventDiagnostics()
    {
        const string source = """
            using Froglet.Hosting;

            [FletModule("diagnostics")]
            public static partial class DiagnosticModule
            {
                [FletType("Invalid")]
                public class InvalidType<T>
                {
                }

                [FletType("Duplicate")]
                public static class FirstDuplicate
                {
                }

                [FletType("Duplicate")]
                public static class SecondDuplicate
                {
                }

                [FletType("Members")]
                public static class Members
                {
                    [FletConstructor]
                    public static int InvalidConstructor() => 1;

                    [FletConstructor]
                    public static long DuplicateConstructor() => 2;

                    [FletMethod("same")]
                    public static int First(long handle) => 1;

                    [FletProperty("same")]
                    public static int Second(long handle) => 2;

                    [FletMethod]
                    public static int MissingHandle(int value) => value;
                }

                [FletEvent("diagnostics.optional")]
                public static void OptionalEvent(int value = 0) { }

                [FletEvent("diagnostics.duplicate")]
                public static void FirstEvent(int value) { }

                [FletEvent("diagnostics.duplicate")]
                public static void SecondEvent(int value) { }
            }
            """;

        GeneratorDriver driver = CreateDriver();
        CSharpCompilation compilation = CreateCompilation(source);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        HashSet<string> diagnosticIds = driver.GetRunResult().Diagnostics
            .Select(diagnostic => diagnostic.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (string diagnosticId in new[]
                 {
                     "FROGGEN107", "FROGGEN108", "FROGGEN109", "FROGGEN110",
                     "FROGGEN111", "FROGGEN112", "FROGGEN113", "FROGGEN114"
                 })
        {
            Assert.Contains(diagnosticId, diagnosticIds);
        }
    }

    [Fact]
    public void Generator_RejectsUnsafeReferenceAndUnregisteredObjectShapes()
    {
        const string source = """
            using Froglet.Hosting;

            [FletModule("reference.diagnostics")]
            public static partial class ReferenceDiagnosticModule
            {
                [FletFunction(MayAllocate = false)]
                public static void AllocationFree(ref int value) { }

                public sealed class Unregistered { }

                [FletFunction]
                public static Unregistered Unsupported(Unregistered value) => value;

                [FletType("ReferenceType")]
                public static class ReferenceType
                {
                    [FletMethod]
                    public static void Multiple(long handle, ref int first, ref int second) { }
                }
            }
            """;

        GeneratorDriver driver = CreateDriver();
        CSharpCompilation compilation = CreateCompilation(source);
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out _);
        ImmutableArray<Diagnostic> diagnostics = driver.GetRunResult().Diagnostics;

        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FROGGEN103" &&
            diagnostic.GetMessage().Contains("FletReferenceCell", StringComparison.Ordinal));
        Assert.Contains(diagnostics, diagnostic =>
            diagnostic.Id == "FROGGEN103" &&
            diagnostic.GetMessage().Contains("not supported", StringComparison.Ordinal));
        Assert.DoesNotContain(diagnostics, diagnostic =>
            diagnostic.Id == "FROGGEN111" &&
            diagnostic.GetMessage().Contains("at most one ref parameter", StringComparison.Ordinal));
    }

    /// <summary>FROGLET_SPEC.md §15.4.7: <c>[FletModule(Platforms = "mobile")]</c> becomes the module's availability.</summary>
    [Fact]
    public void Generator_CarriesTheModulesPlatforms_AndRefusesUnknownNames()
    {
        const string source = """
            using Froglet.Hosting;

            [FletModule("haptics", Platforms = "mobile")]
            public static partial class HapticsModule
            {
                [FletFunction]
                public static void Buzz() { }
            }

            [FletModule("desk", Platforms = "tablet")]
            public static partial class DeskModule
            {
                [FletFunction]
                public static void Ring() { }
            }
            """;

        GeneratorDriver driver = CreateDriver();
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out Microsoft.CodeAnalysis.Compilation output, out _);
        string generated = string.Join("\n", driver.GetRunResult().GeneratedTrees.Select(tree => tree.ToString()));
        Assert.Contains("Platforms: \"mobile\"", generated);
        Assert.Contains(driver.GetRunResult().Diagnostics, diagnostic =>
            diagnostic.GetMessage().Contains("'tablet' is not a list of platform names", StringComparison.Ordinal));
        Assert.DoesNotContain(output.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static CSharpGeneratorDriver CreateDriver() => CSharpGeneratorDriver.Create(
        [new FrogletNativeSourceGenerator().AsSourceGenerator()],
        parseOptions: new CSharpParseOptions(LanguageVersion.Preview));

    private static CSharpCompilation CreateCompilation(string source)
    {
        string trustedAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ??
            throw new InvalidOperationException("The runtime did not expose trusted platform assemblies.");
        List<MetadataReference> references = trustedAssemblies
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(FletModuleAttribute).Assembly.Location));

        return CSharpCompilation.Create(
            "NativeGeneratorDiagnostics",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
    }
}
