using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Froglet.Diagnostics;
using Froglet.Js;

namespace FrogletJsDemo;

internal static class DemoGenerator
{
    private const string SOURCE_RESOURCE = "FrogletJsDemo.demo.flet";
    private const string HTML_RESOURCE = "FrogletJsDemo.demo.html";
    private const string ADAPTER_RESOURCE = "FrogletJsDemo.adapter.js";

    public static int Run(string[] args, TextWriter standardOutput, TextWriter standardError)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]) ||
            args[0].StartsWith("--", StringComparison.Ordinal))
        {
            standardError.WriteLine("Usage: FrogletJsDemo <existing-empty-output-directory>");
            standardError.WriteLine("Pass exactly one output directory; command-line options are not supported.");
            return 2;
        }

        string outputDirectory;
        try
        {
            outputDirectory = Path.GetFullPath(args[0]);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException)
        {
            standardError.WriteLine($"Invalid output directory '{args[0]}': {exception.Message}");
            return 2;
        }

        try
        {
            return Generate(LoadResource(SOURCE_RESOURCE), outputDirectory, standardOutput, standardError);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           InvalidOperationException)
        {
            standardError.WriteLine($"Could not load the checked-in demo files: {exception.Message}");
            return 1;
        }
    }

    internal static string LoadDemoSource() => LoadResource(SOURCE_RESOURCE);

    internal static int Generate(string source, string outputDirectory, TextWriter standardOutput,
        TextWriter standardError, Action<string, int>? beforeFileCreateForTesting = null,
        Action<string, int>? afterFileCreateForTesting = null)
    {
        string fullOutputDirectory;
        try
        {
            fullOutputDirectory = Path.GetFullPath(outputDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or
                                           PathTooLongException)
        {
            standardError.WriteLine($"Invalid output directory '{outputDirectory}': {exception.Message}");
            return 2;
        }

        FletJsCompilationResult compilation = FletJsCompiler.Compile(source);
        if (!compilation.IsSuccess)
        {
            foreach (Diagnostic diagnostic in compilation.Diagnostics)
            {
                standardError.WriteLine(diagnostic.ToString());
            }
            standardError.WriteLine(
                $"Froglet compilation failed; no output files were written to {fullOutputDirectory}.");
            return 1;
        }

        List<DemoFile> files;
        try
        {
            files =
            [
                new("demo.mjs", compilation.JavaScript!),
                new("demo.html", LoadResource(HTML_RESOURCE)),
                new("adapter.js", LoadResource(ADAPTER_RESOURCE))
            ];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           InvalidOperationException)
        {
            standardError.WriteLine(
                $"Could not load all demo resources; no output files were written: {exception.Message}");
            return 1;
        }

        if (!Directory.Exists(fullOutputDirectory))
        {
            standardError.WriteLine(
                $"Output directory must already exist and be empty; it was not created: {fullOutputDirectory}");
            return 1;
        }

        try
        {
            using IEnumerator<string> entries = Directory.EnumerateFileSystemEntries(fullOutputDirectory)
                .GetEnumerator();
            if (entries.MoveNext())
            {
                standardError.WriteLine($"Refusing non-empty output directory: {fullOutputDirectory}");
                standardError.WriteLine($"Existing entry left untouched: {entries.Current}");
                standardError.WriteLine("Choose a dedicated, empty directory; no output files were written.");
                return 1;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            standardError.WriteLine($"Could not inspect output directory {fullOutputDirectory}: {exception.Message}");
            standardError.WriteLine("No output files were written.");
            return 1;
        }

        for (int i = 0; i < files.Count; i++)
        {
            DemoFile file = files[i];
            string target = Path.Combine(fullOutputDirectory, file.Name);
            try
            {
                beforeFileCreateForTesting?.Invoke(target, i + 1);
                using FileStream stream = new(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                afterFileCreateForTesting?.Invoke(target, i + 1);
                using StreamWriter writer = new(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                    bufferSize: 1024, leaveOpen: true);
                writer.Write(file.Content);
                writer.Flush();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                               ArgumentException or NotSupportedException)
            {
                standardError.WriteLine($"Could not create or write {target}: {exception.Message}");
                standardError.WriteLine(
                    $"Partial output may remain in {fullOutputDirectory}. Files already present were not removed; " +
                    "no cleanup or rollback was attempted.");
                return 1;
            }

            standardOutput.WriteLine($"Wrote {target}");
        }

        return 0;
    }

    private static string LoadResource(string name)
    {
        using Stream stream = typeof(DemoGenerator).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded demo file '{name}' is missing.");
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private sealed record DemoFile(string Name, string Content);
}
