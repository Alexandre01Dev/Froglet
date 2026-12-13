using System.Text;
using Froglet.Diagnostics;
using Froglet.Extensions;
using Froglet.Packages;
using Froglet.ProjectSystem;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    // ───────────────────────────── the syntax a library brings ─────────────────────────────

    /// <summary>
    /// After <c>frog add</c>: says what syntax each added library brings, as its level asks (FROGLET_SPEC.md §15.1,
    /// "Library syntax"). A <c>recommended</c> one is offered, yes by default, and the answer written into the
    /// manifest; <c>--syntax</c> / <c>--no-syntax</c> answer for the user, and without a terminal the answer is yes,
    /// printed. A <c>required</c> one is announced; an <c>optional</c> one is mentioned with the ways to enable it.
    /// </summary>
    private async Task OfferLibrarySyntax(IReadOnlyList<string> names)
    {
        bool yesFlag = _args.Flag("syntax");
        bool noFlag = _args.Flag("no-syntax");
        if (yesFlag && noFlag)
            throw new CliUsageException("--syntax and --no-syntax contradict each other: pass one of them.");

        FrogProject project = LoadProject(Environment.CurrentDirectory);
        if (FletInstalledPackageSet.Load(project.Manifest, new DiagnosticBag()) is not { } installed)
            return;
        FletSyntaxSettings settings = project.Manifest.Syntax;
        string text = project.ManifestText;
        bool changed = false;
        foreach (string name in names)
        {
            if (LibrarySyntax(installed, name) is not { } language)
                continue;
            string words = string.Join(", ", language.SyntaxKeywords.Concat(language.Features
                .SelectMany(feature => feature.Annotations)
                .Select(annotation => "@" + annotation.Name)
                .Distinct(StringComparer.Ordinal)));
            if (words.Length == 0)
                continue;
            if (settings.Denied.FirstOrDefault(entry => entry.Name == name || entry.Name == language.Id) is { } deny)
            {
                _out.Line(_out.Dim($"{name} brings the syntax {words}; {deny.Origin} refuses it, so it stays off."));
                continue;
            }
            if (settings.Enabled.Any(entry => entry.Name == name || entry.Name == language.Id))
                continue;

            switch (language.SyntaxLevel)
            {
                case FletSyntaxLevel.Required:
                    _out.Line($"{name} brings the syntax {words}: it is on in each file that imports {name}, and only there. " +
                        _out.Dim($"{FletSyntaxSettings.DenyKey} = [{name}] in {FletProjectManifest.DefaultFileName} turns it off."));
                    break;
                case FletSyntaxLevel.Optional:
                    _out.Line(_out.Dim($"{name} offers the syntax {words}, off until you enable it: " +
                        $"{FletSyntaxSettings.EnableKey} = [{name}] in {FletProjectManifest.DefaultFileName}, or " +
                        $"'import {name}.* with syntax' in one file."));
                    break;
                default:
                    bool yes = !noFlag && (yesFlag || !CanAsk || AskSyntax(name, words));
                    if (!yes)
                    {
                        _out.Line(_out.Dim($"The syntax of {name} stays off; enable it later with " +
                            $"{FletSyntaxSettings.EnableKey} = [{name}] in {FletProjectManifest.DefaultFileName}."));
                        break;
                    }
                    text = FrogManifestEditor.EnableSyntax(text, name);
                    changed = true;
                    _out.Line($"Enabled the syntax {words} of {name}: wrote {FletSyntaxSettings.EnableKey} = [{name}] into " +
                        $"{FletProjectManifest.DefaultFileName} " + _out.Dim("(remove it there to turn the syntax off)."));
                    break;
            }
        }

        if (changed)
            await File.WriteAllTextAsync(project.ManifestPath, text, new UTF8Encoding(false));
    }

    /// <summary>The language package an installed library ships at its root (<c>froglet-package.json</c>), or null.</summary>
    private static FletPackage? LibrarySyntax(FletInstalledPackageSet installed, string name)
    {
        FletInstalledPackage? package = installed.Packages.FirstOrDefault(candidate => candidate.Name == name);
        string? path = package is null ? null : Path.Combine(package.RootDirectory, "froglet-package.json");
        if (path is null || !File.Exists(path))
            return null;
        FletPackageReadResult read = FletPackageJsonReader.Read(File.ReadAllText(path), path);
        return read.IsSuccess ? read.Package : null;
    }

    /// <summary>Asks whether to enable a recommended syntax; yes is the default.</summary>
    private bool AskSyntax(string name, string words)
    {
        Console.Out.Flush();
        Console.Error.Write($"  Enable the syntax {words} of {name}? " + _out.Dim("[Y/n] "));
        string? answer = Console.ReadLine()?.Trim();
        return answer is not { Length: > 0 } || answer[0] is not ('n' or 'N');
    }
}
