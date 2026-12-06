using Froglet.ProjectSystem;

namespace Froglet.CodeRun;

/// <summary>
/// What a well-formed example is: file names that are plain module names (no folder, nothing a file system could read
/// as a path or a device), an entry file, sizes and budgets within <see cref="CodeRunLimits"/>, known capabilities.
/// Requests come from pages readers edit and from messages of another origin: everything is checked before a file is
/// written.
/// </summary>
public static class CodeRunValidation
{
    /// <summary>The capabilities an example may declare: Froglet's, and <c>ui</c> (a window or a page).</summary>
    public static bool IsKnownCapability(string? name) => name == CodeRunCapabilities.Ui || FletCapabilities.IsKnown(name);

    /// <summary>Whether <paramref name="name"/> is a file name an example may have: <c>[a-z_][a-z0-9_]{0,63}.flet</c>.</summary>
    public static bool IsValidFileName(string? name)
    {
        const string Extension = ".flet";
        if (name is null || name.Length <= Extension.Length || name.Length > 64 + Extension.Length ||
            !name.EndsWith(Extension, StringComparison.Ordinal))
            return false;
        ReadOnlySpan<char> stem = name.AsSpan(0, name.Length - Extension.Length);
        if (!(stem[0] is (>= 'a' and <= 'z') or '_'))
            return false;
        foreach (char character in stem)
        {
            if (!(character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
                return false;
        }
        return !IsDeviceName(stem);
    }

    /// <summary>Windows opens a device, not a file, for these names whatever their extension: <c>con.flet</c> is the console.</summary>
    private static bool IsDeviceName(ReadOnlySpan<char> stem) =>
        stem is "con" or "prn" or "aux" or "nul" ||
        (stem.Length == 4 && (stem.StartsWith("com") || stem.StartsWith("lpt")) && stem[3] is >= '0' and <= '9');

    /// <summary>What is wrong with the request, in a sentence, or null.</summary>
    public static string? Problem(CodeRunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        IReadOnlyList<CodeRunFile>? files = request.Files;
        if (files is null || files.Count == 0)
            return "The example has no files.";
        if (files.Count > CodeRunLimits.MaxFiles)
            return $"The example has {files.Count} files; at most {CodeRunLimits.MaxFiles} are run.";
        HashSet<string> names = new(StringComparer.Ordinal);
        long total = 0;
        foreach (CodeRunFile file in files)
        {
            if (file is null || !IsValidFileName(file.Name))
                return $"'{Shown(file?.Name)}' is not a file name an example may have: lower-case letters, digits and '_', then '.flet'.";
            if (!names.Add(file.Name))
                return $"The example has two files named '{file.Name}'.";
            if (file.Text is null)
                return $"'{file.Name}' has no text.";
            if (file.Text.Length > CodeRunLimits.MaxFileChars)
                return $"'{file.Name}' is longer than {CodeRunLimits.MaxFileChars} characters.";
            total += file.Text.Length;
        }
        if (total > CodeRunLimits.MaxTotalChars)
            return $"The example's files are longer than {CodeRunLimits.MaxTotalChars} characters in all.";
        if (!names.Contains(CodeRunLimits.EntryFileName))
            return $"The example has no '{CodeRunLimits.EntryFileName}', the file that runs.";
        if (request.Stdin is { Length: > CodeRunLimits.MaxStdinChars })
            return $"The example's standard input is longer than {CodeRunLimits.MaxStdinChars} characters.";
        if (request.InstructionBudget > CodeRunLimits.MaxInstructionBudget)
            return $"An example runs at most {CodeRunLimits.MaxInstructionBudget} instructions.";
        if (request.OutputLimit > CodeRunLimits.MaxOutputLimit)
            return $"An example keeps at most {CodeRunLimits.MaxOutputLimit} characters of output.";
        IReadOnlyList<string>? capabilities = request.Capabilities;
        if (capabilities is null)
            return "The example's capabilities are missing.";
        if (capabilities.Count > CodeRunLimits.MaxCapabilities)
            return $"The example declares {capabilities.Count} capabilities; at most {CodeRunLimits.MaxCapabilities}.";
        foreach (string capability in capabilities)
        {
            if (!IsKnownCapability(capability))
                return $"'{Shown(capability)}' is not a capability.";
        }
        return null;
    }

    /// <summary>A name as a message may quote it: control characters replaced, at most 40 characters.</summary>
    internal static string Shown(string? text)
    {
        if (text is null)
            return "(none)";
        string clean = new([.. text.Take(40).Select(character => char.IsControl(character) ? '?' : character)]);
        return text.Length > 40 ? clean + "…" : clean;
    }
}

/// <summary>
/// Which declared capabilities a runner gives. In this version none: the host offers no module that reaches files, the
/// network, processes, the environment, native code or a window, so an example that declares one is shown with its
/// expected output and the reason, and only compiled in CI. Virtual files and environment come with <c>std.fs</c> and
/// <c>std.env</c>; a virtual HTTP endpoint and live <c>ui</c> previews later.
/// </summary>
public static class CodeRunCapabilities
{
    /// <summary>A window or a page: fletx and MOSS examples.</summary>
    public const string Ui = "ui";

    /// <summary>The capabilities a run gives today.</summary>
    public static IReadOnlySet<string> Given { get; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Why an example declaring <paramref name="capabilities"/> is not run, or null when it is.</summary>
    public static string? WhyNotRunnable(IReadOnlyList<string> capabilities)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        List<string> missing = [.. capabilities.Where(capability => !Given.Contains(capability)).Distinct(StringComparer.Ordinal)];
        if (missing.Count == 0)
            return null;
        return $"This example needs {string.Join(", ", missing.Select(CodeRunValidation.Shown))}, which examples run in a page do not get: " +
               "its expected output is shown instead.";
    }
}
