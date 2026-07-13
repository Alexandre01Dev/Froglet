using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Froglet.Generators;

[Generator(LanguageNames.CSharp)]
public sealed class FrogletSourceGenerator : IIncrementalGenerator
{
    private const string NamespaceProperty = "build_property.FrogletGeneratedNamespace";

    private static readonly DiagnosticDescriptor DuplicateClass = new(
        "FROGGEN001",
        "Duplicate exported Froglet class",
        "Exported Froglet class '{0}' is declared more than once",
        "Froglet",
        DiagnosticSeverity.Error,
        true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        IncrementalValuesProvider<FletFileContract> files = context.AdditionalTextsProvider
            .Where(file => string.Equals(Path.GetExtension(file.Path), ".flet", StringComparison.OrdinalIgnoreCase))
            .Select((file, cancellationToken) => FletContractParser.Parse(
                file.Path,
                file.GetText(cancellationToken)?.ToString() ?? string.Empty));
        IncrementalValueProvider<(ImmutableArray<FletFileContract>, AnalyzerConfigOptionsProvider)> input =
            files.Collect().Combine(context.AnalyzerConfigOptionsProvider);

        context.RegisterSourceOutput(input, static (productionContext, value) =>
        {
            string generatedNamespace = GetNamespace(value.Item2);
            Generate(productionContext, value.Item1, generatedNamespace);
        });
    }

    private static string GetNamespace(AnalyzerConfigOptionsProvider options)
    {
        if (options.GlobalOptions.TryGetValue(NamespaceProperty, out string? value) &&
            !string.IsNullOrWhiteSpace(value))
        {
            return value.Trim();
        }

        return "Froglet.Generated";
    }

    private static void Generate(
        SourceProductionContext context,
        ImmutableArray<FletFileContract> files,
        string generatedNamespace)
    {
        Dictionary<string, FletClassContract> classes = new(StringComparer.Ordinal);
        foreach (FletClassContract declaration in files.SelectMany(file => file.Classes))
        {
            if (classes.ContainsKey(declaration.Name))
            {
                context.ReportDiagnostic(Diagnostic.Create(DuplicateClass, Location.None, declaration.Name));
                continue;
            }

            classes.Add(declaration.Name, declaration);
        }

        if (classes.Count == 0 && files.All(file => file.Globals.Count == 0))
            return;

        string source = FletBindingWriter.Write(
            generatedNamespace,
            classes.Values.OrderBy(item => item.Name, StringComparer.Ordinal).ToArray(),
            files.SelectMany(file => file.Globals).ToArray(),
            classes);
        context.AddSource("FrogletBindings.g.cs", SourceText.From(source, Encoding.UTF8));
    }
}
