using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Froglet.Hosting;
using Froglet.LanguageServer.Language;
using Froglet.Text;

namespace Froglet.LanguageServer.Engine;

/// <summary>Where a native declaration is written down.</summary>
/// <param name="FilePath">The <c>.fleti</c> contract that declares it.</param>
/// <param name="Text">That file's text, as the span was computed on.</param>
/// <param name="NameSpan">The declared name.</param>
/// <param name="FullSpan">The whole declaration: its line, or a type's block.</param>
/// <param name="IsRendered">
/// True when no contract on disk declared it and the server rendered one from the host — see
/// <see cref="NativeContractLocator"/>.
/// </param>
public sealed record ContractLocation(string FilePath, SourceText Text, TextSpan NameSpan, TextSpan FullSpan, bool IsRendered);

/// <summary>
/// Finds the <c>.fleti</c> contract that declares a native function, type, member, event or module — what
/// Ctrl/Cmd-click on a native opens, as C# opens metadata and Python opens stubs.
/// </summary>
/// <remarks>
/// <para>
/// <b>Real files first.</b> The contracts searched are exactly the ones the analysis registers for the file
/// (<see cref="InterfaceFileReader.Discover"/>): the project's generated <c>obj/Froglet/interfaces</c>, the
/// interfaces installed packages ship, and the first-party contracts bundled beside the server. The first of
/// them whose module and declaration match is opened where it lies.
/// </para>
/// <para>
/// <b>A contract that only lives in the server</b> — a module a host registers in code, with no file
/// anywhere — is rendered by the compiler's own generator (<see cref="FletLibraryInterfaceGenerator"/>) into a
/// read-only cached file: <c>obj/Froglet/language-server/&lt;module&gt;.fleti</c> under the project, or a
/// per-content folder of the server's private temporary folder for a loose script. A cached file rather than a
/// virtual document: every editor opens a <c>file://</c> location with no client code, while a custom URI
/// scheme needs a content provider written three times — in the VS Code extension, the JetBrains plugin and
/// the Neovim configuration. The copy is rewritten only when the host's contract changes, and marked
/// read-only so an edit cannot be mistaken for a change to the native.
/// </para>
/// </remarks>
public sealed class NativeContractLocator
{
    /// <summary>The folder, under a project's <c>obj/Froglet</c>, that rendered contracts are cached in.</summary>
    public const string CacheFolderName = "language-server";

    /// <summary>The first lines of a rendered contract, which say where it came from.</summary>
    public const string RenderedHeader =
        "// Rendered by the Froglet language server from the native module this host registers.\n" +
        "// No contract file declares it, so this read-only copy is regenerated on demand; edits are not used.\n\n";

    private readonly ConcurrentDictionary<string, ParsedContract> _contracts = new(StringComparer.Ordinal);
    private readonly Lock _writeGate = new();

    private sealed record ParsedContract(string Stamp, InterfaceModule Module, SourceText Text);

    /// <summary>
    /// The declaration of <paramref name="target"/> for a file analysed with <paramref name="host"/>, or
    /// <see langword="null"/> when neither a contract nor the host knows the module.
    /// </summary>
    public ContractLocation? Locate(string sourceFilePath, NativeTarget target, Func<FletHost> host)
    {
        foreach (string path in Candidates(sourceFilePath))
        {
            ParsedContract? contract = Load(path);
            if (contract is null || !string.Equals(contract.Module.ModuleName, target.ModuleName, StringComparison.Ordinal))
                continue;

            // A contract that names the module but not the declaration is stale; a later one, or the host's own
            // rendering, may still have it.
            if (Find(contract.Module, target) is { } declaration)
                return new ContractLocation(path, contract.Text, declaration.NameSpan, declaration.FullSpan, false);
        }

        return Render(sourceFilePath, target, host);
    }

    /// <summary>The contract file at <paramref name="path"/>, read and indexed, cached by its write time.</summary>
    public InterfaceModule? Read(string path) => Load(path)?.Module;

    /// <summary>The declaration of a target in a parsed contract; a constructor falls back to its type.</summary>
    public static InterfaceDeclaration? Find(InterfaceModule module, NativeTarget target)
    {
        if (target.Kind == NativeTargetKind.Module)
            return module.ModuleDeclaration;

        if (module.Declarations.TryGetValue(target.Key, out InterfaceDeclaration? declaration))
            return declaration;

        return target.Kind == NativeTargetKind.Constructor && target.TypeName is not null &&
               module.Declarations.TryGetValue(target.TypeName, out InterfaceDeclaration? type)
            ? type
            : null;
    }

    /// <summary>
    /// The contracts to search, the project's generated ones first: when two files claim one module, the one
    /// the build produced for this project describes it best.
    /// </summary>
    private static IEnumerable<string> Candidates(string sourceFilePath) =>
        InterfaceFileReader.ByPrecedence(InterfaceFileReader.Discover(sourceFilePath));

    private ParsedContract? Load(string path)
    {
        string stamp;
        try
        {
            FileInfo info = new(path);
            if (!info.Exists)
                return null;
            stamp = $"{info.LastWriteTimeUtc.Ticks}:{info.Length}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or ArgumentException or NotSupportedException)
        {
            return null;
        }

        if (_contracts.TryGetValue(path, out ParsedContract? cached) && cached.Stamp == stamp)
            return cached;

        try
        {
            string text = File.ReadAllText(path);
            ParsedContract parsed = new(
                stamp,
                InterfaceFileReader.Parse(text, Path.GetFileNameWithoutExtension(path)),
                SourceText.From(text, path));
            _contracts[path] = parsed;
            return parsed;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ServerLog.Warning($"could not read the contract '{path}': {exception.Message}");
            return null;
        }
    }

    private ContractLocation? Render(string sourceFilePath, NativeTarget target, Func<FletHost> host)
    {
        string text;
        try
        {
            text = RenderedHeader + FletLibraryInterfaceGenerator.Generate(host(), target.ModuleName);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // The host does not register the module: there is nothing to show.
            ServerLog.Debug($"no contract for '{target.ModuleName}': {exception.Message}");
            return null;
        }

        // The module name becomes a file name: one a folder's own contracts chose ("../../x") must never pick where
        // the server writes.
        if (!IsSafeModuleFileName(target.ModuleName))
        {
            ServerLog.Warning($"not rendering a contract for the module name '{target.ModuleName}': it is not a plain name");
            return null;
        }

        string? cache = CachePathFor(sourceFilePath, target.ModuleName, text);
        string? path = (cache is null ? null : Write(cache, text))
            ?? (TemporaryPathFor(target.ModuleName, text) is { } temporary ? Write(temporary, text) : null);
        if (path is null)
            return null;

        InterfaceModule module = InterfaceFileReader.Parse(text, target.ModuleName);
        InterfaceDeclaration? declaration = Find(module, target) ?? module.ModuleDeclaration;
        if (declaration is null)
            return null;

        return new ContractLocation(path, SourceText.From(text, path), declaration.NameSpan, declaration.FullSpan, true);
    }

    /// <summary>
    /// Where a rendered contract is cached: under the project's <c>obj/Froglet</c>, else in the temp folder. Null when a
    /// folder on the way inside the project is a symbolic link: a cloned repository could point <c>obj</c> anywhere on
    /// the disk, and the server would then write there.
    /// </summary>
    private static string? CachePathFor(string sourceFilePath, string moduleName, string text)
    {
        string? project = InterfaceFileReader.ProjectDirectoryOf(sourceFilePath);
        if (project is null)
            return TemporaryPathFor(moduleName, text);

        string current = project;
        foreach (string segment in new[] { "obj", "Froglet", CacheFolderName, $"{moduleName}.fleti" })
        {
            current = Path.Combine(current, segment);
            try
            {
                if ((File.Exists(current) || Directory.Exists(current)) &&
                    (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    ServerLog.Warning($"not caching a contract under '{current}': it is a symbolic link");
                    return null;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }
        return current;
    }

    /// <summary>A module name usable as a file name: ASCII letters, digits, '_' and '.', never "." or "..".</summary>
    internal static bool IsSafeModuleFileName(string moduleName) =>
        moduleName.Length is > 0 and <= 128 &&
        moduleName.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '.') &&
        !moduleName.StartsWith('.') && !moduleName.Contains("..", StringComparison.Ordinal);

    /// <summary>
    /// A folder per content, so two loose scripts with different hosts never share a copy, while the tab still
    /// reads <c>module.fleti</c>; under this server's private temporary folder (<see cref="ContractAccess.RenderedDirectory"/>),
    /// never a shared one. Null when the temporary folder refuses it.
    /// </summary>
    private static string? TemporaryPathFor(string moduleName, string text)
    {
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..12];
        try
        {
            return Path.Combine(ContractAccess.RenderedDirectory, hash, $"{moduleName}.fleti");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ServerLog.Warning($"no private temporary folder for rendered contracts: {exception.Message}");
            return null;
        }
    }

    /// <summary>Writes a rendered contract read-only, unless the same text is already there.</summary>
    private string? Write(string path, string text)
    {
        lock (_writeGate)
        {
            try
            {
                if (File.Exists(path))
                {
                    if (string.Equals(File.ReadAllText(path), text, StringComparison.Ordinal))
                        return path;

                    File.SetAttributes(path, FileAttributes.Normal);
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
                File.SetAttributes(path, FileAttributes.ReadOnly);
                return path;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or NotSupportedException)
            {
                ServerLog.Warning($"could not cache the contract '{path}': {exception.Message}");
                return null;
            }
        }
    }
}
