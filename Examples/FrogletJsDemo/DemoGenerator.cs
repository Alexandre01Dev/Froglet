using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] != "--force") ||
            string.IsNullOrWhiteSpace(args[0]))
        {
            standardError.WriteLine("Usage: FrogletJsDemo <output-directory> [--force]");
            standardError.WriteLine("The output directory is required; existing targets require --force.");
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
            return Generate(LoadResource(SOURCE_RESOURCE), outputDirectory, args.Length == 2, standardOutput,
                standardError);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           InvalidOperationException)
        {
            standardError.WriteLine($"Could not load the checked-in demo files: {exception.Message}");
            return 1;
        }
    }

    internal static string LoadDemoSource() => LoadResource(SOURCE_RESOURCE);

    internal static int Generate(string source, string outputDirectory, bool force, TextWriter standardOutput,
        TextWriter standardError)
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
            foreach (Froglet.Diagnostics.Diagnostic diagnostic in compilation.Diagnostics)
            {
                standardError.WriteLine(diagnostic.ToString());
            }
            standardError.WriteLine(
                $"Froglet compilation failed; no output files were written to {fullOutputDirectory}.");
            return 1;
        }

        Dictionary<string, string> files = new(StringComparer.Ordinal)
        {
            ["demo.mjs"] = compilation.JavaScript!,
            ["demo.html"] = LoadResource(HTML_RESOURCE),
            ["adapter.js"] = LoadResource(ADAPTER_RESOURCE)
        };
        List<string> targets = files.Keys.Select(name => Path.Combine(fullOutputDirectory, name)).ToList();
        if (!CanWriteTargets(targets, force, standardError))
        {
            return 1;
        }

        List<(string Target, string Staged)> stagedFiles = new();
        Dictionary<string, string> backups = new(StringComparer.Ordinal);
        List<string> installedFiles = new();
        bool committed = false;
        try
        {
            Directory.CreateDirectory(fullOutputDirectory);
            foreach (KeyValuePair<string, string> file in files)
            {
                string target = Path.Combine(fullOutputDirectory, file.Key);
                string stagingPath = Path.Combine(fullOutputDirectory, $".froglet-js-demo-{Guid.NewGuid():N}.tmp");
                File.WriteAllText(stagingPath, file.Value, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                stagedFiles.Add((target, stagingPath));
            }

            if (!CanWriteTargets(targets, force, standardError))
            {
                return 1;
            }

            if (force)
            {
                foreach (string target in targets)
                {
                    if (!File.Exists(target))
                    {
                        continue;
                    }
                    string backupPath = Path.Combine(fullOutputDirectory, $".froglet-js-demo-{Guid.NewGuid():N}.bak");
                    File.Move(target, backupPath);
                    backups.Add(target, backupPath);
                }
            }

            foreach ((string target, string stagingPath) in stagedFiles)
            {
                File.Move(stagingPath, target);
                installedFiles.Add(target);
            }

            committed = true;
            foreach (string backupPath in backups.Values)
            {
                TryDelete(backupPath, standardError);
            }
            foreach (string target in targets)
            {
                standardOutput.WriteLine($"Wrote {target}");
            }
            return 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                           ArgumentException or NotSupportedException)
        {
            standardError.WriteLine($"Could not write the demo files in {fullOutputDirectory}: {exception.Message}");
            return 1;
        }
        finally
        {
            foreach ((_, string stagingPath) in stagedFiles)
            {
                TryDelete(stagingPath, standardError);
            }

            if (!committed)
            {
                foreach (string target in installedFiles)
                {
                    TryDelete(target, standardError);
                }
                foreach (KeyValuePair<string, string> backup in backups)
                {
                    if (File.Exists(backup.Value) && !File.Exists(backup.Key))
                    {
                        try
                        {
                            File.Move(backup.Value, backup.Key);
                        }
                        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                        {
                            standardError.WriteLine(
                                $"Could not restore {backup.Key} from {backup.Value}: {exception.Message}");
                        }
                    }
                }
            }
        }
    }

    private static void TryDelete(string path, TextWriter standardError)
    {
        if (!File.Exists(path))
        {
            return;
        }
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            standardError.WriteLine($"Could not remove temporary file {path}: {exception.Message}");
        }
    }

    private static bool CanWriteTargets(IEnumerable<string> targets, bool force, TextWriter standardError)
    {
        List<string> existingFiles = new();
        foreach (string target in targets)
        {
            if (Directory.Exists(target))
            {
                standardError.WriteLine($"Refusing to replace a directory target: {target}");
                return false;
            }
            if (File.Exists(target))
            {
                existingFiles.Add(target);
            }
        }

        if (!force && existingFiles.Count > 0)
        {
            foreach (string target in existingFiles)
            {
                standardError.WriteLine($"Refusing to overwrite existing target: {target}");
            }
            standardError.WriteLine("Choose an empty output directory or pass --force to replace these files.");
            return false;
        }
        return true;
    }

    private static string LoadResource(string name)
    {
        using Stream stream = typeof(DemoGenerator).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Embedded demo file '{name}' is missing.");
        using StreamReader reader = new(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}
