using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

internal sealed partial class Cli
{
    /// <summary>
    /// <c>frog new language &lt;id&gt; [--extension .ext]</c>: a language package in the current project,
    /// <c>.froglet/languages/&lt;id&gt;/</c>, that froglet-lsp serves as soon as the folder is opened, in every
    /// editor, without a new extension (LILYFRAME_FLETX_MOSS_PLAN.md §4.5): its manifest, the declarative analyzer with
    /// empty rules to fill in, and a corpus with one example and its expectations.
    /// </summary>
    private int NewLanguage()
    {
        if (_args.Positionals.Count != 2)
            throw new CliUsageException("give the language an id: frog new language toy  (or --extension .toy)");
        string id = _args.Positionals[1];
        string extension = _args.Value("extension") ?? "." + id;

        string directory = Path.Combine(Environment.CurrentDirectory, ".froglet", "languages", id);
        IReadOnlyList<LanguagePackageFile> files;
        try
        {
            files = LanguagePackageTemplate.Files(id, extension);
        }
        catch (ArgumentException exception)
        {
            throw new CliUsageException(exception.Message);
        }
        if (File.Exists(Path.Combine(directory, "language.json")))
        {
            throw new FrogPackageException($"The language '{id}' already exists in '{DisplayPath(directory)}'.",
                "Edit its language.json, or pick another id.");
        }

        List<string> created = [];
        foreach (LanguagePackageFile file in files)
        {
            string path = Path.Combine(directory, file.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Content, new UTF8Encoding(false));
            created.Add(Terminal.PadVisible(_out.Green(file.Path), 24) + "  " + file.Description);
        }

        _out.Line($"Language '{id}' created in {DisplayPath(directory)}");
        foreach (string line in created)
            _out.Line("  " + line);
        _out.Line();
        _out.Line($"froglet-lsp serves *{extension} the next time this folder is opened in an editor.");
        _out.Line("Fill in \"lexical\" (keywords, types, comments, strings) to colour it and complete its words.");
        return 0;
    }
}
