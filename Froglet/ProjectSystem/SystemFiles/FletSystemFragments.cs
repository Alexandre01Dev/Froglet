using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Froglet.Diagnostics;
using Froglet.Text;

namespace Froglet.ProjectSystem.SystemFiles;

/// <summary>
/// The fragments of <c>platforms/&lt;platform&gt;/</c> (FROGLET_SPEC.md §15.4.9 (d)): what the manifest cannot say,
/// merged over the generated files. They are read as untrusted input — a project or a package may carry them — so the
/// readers resolve no external entity, expand no DTD, and bound the size and the depth of what they read.
/// </summary>
public static class FletSystemFragments
{
    /// <summary>The largest fragment read, in characters.</summary>
    public const int MaxFragmentCharacters = 1 << 20;

    /// <summary>How deep a property list's dictionaries and arrays may nest.</summary>
    public const int MaxPlistDepth = 32;

    private const string AndroidNamespace = "http://schemas.android.com/apk/res/android";
    private const string ToolsNamespace = "http://schemas.android.com/tools";

    /// <summary>The files each platform's folder may hold, and the folders copied as they are.</summary>
    private static readonly Dictionary<string, (string[] Files, string[] Folders)> Allowed = new(StringComparer.Ordinal)
    {
        ["ios"] = (["Info.plist", "App.entitlements", "PrivacyInfo.xcprivacy"], ["files"]),
        ["macos"] = (["Info.plist", "App.entitlements"], ["files"]),
        ["android"] = (["AndroidManifest.xml"], ["res", "files"]),
        ["windows"] = (["app.manifest", "AppxManifest.xml"], ["files"]),
        ["linux"] = (["app.desktop", "flatpak.yml"], ["files"]),
        ["web"] = ([], ["files"])
    };

    /// <summary>The Info.plist keys a manifest line generates, and the line to write instead (FLET4222).</summary>
    private static readonly Dictionary<string, string> PlistKeysFromLines = new(StringComparer.Ordinal)
    {
        ["CFBundleIdentifier"] = "app id",
        ["CFBundleDisplayName"] = "app title",
        ["CFBundleShortVersionString"] = "version",
        ["CFBundleVersion"] = "app build",
        ["MinimumOSVersion"] = "ios min-os",
        ["LSMinimumSystemVersion"] = "macos min-os",
        ["LSApplicationCategoryType"] = "macos category",
        ["UIStatusBarStyle"] = "ios status-bar",
        ["UIStatusBarHidden"] = "ios status-bar",
        ["UIDeviceFamily"] = "ios devices",
        ["ITSAppUsesNonExemptEncryption"] = "ios encryption",
        ["UISupportedInterfaceOrientations"] = "app orientation",
        ["CFBundleURLTypes"] = "app scheme",
        ["com.apple.security.app-sandbox"] = "macos sandbox"
    };

    /// <summary>Merges the fragments of <paramref name="platform"/> over <paramref name="generated"/>.</summary>
    public static List<FletSystemFile> Merge(
        List<FletSystemFile> generated,
        FletProjectPlatforms platforms,
        string platform,
        string projectDirectory,
        DiagnosticBag diagnostics)
    {
        string folder = Path.Combine(projectDirectory, "platforms", platform);
        if (!Directory.Exists(folder))
            return generated;
        (string[] files, string[] folders) = Allowed[platform];
        List<FletSystemFile> result = [.. generated];

        foreach (string entry in Directory.EnumerateFileSystemEntries(folder).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(entry);
            bool isFolder = Directory.Exists(entry);
            if (isFolder ? !folders.Contains(name, StringComparer.Ordinal) : !files.Contains(name, StringComparer.Ordinal))
            {
                diagnostics.Report("FLET4220",
                    $"platforms/{platform}/ holds {string.Join(", ", files.Concat(folders.Select(f => f + "/")))}: " +
                    $"'{name}{(isFolder ? "/" : string.Empty)}' is not one of them.",
                    SourceText.From(string.Empty, entry), new TextSpan(0, 0));
                continue;
            }
            if (isFolder)
            {
                foreach (string file in Directory.EnumerateFiles(entry, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                {
                    string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                    result.Add(new FletSystemFile(relative, string.Empty) { SourcePath = file });
                }
                continue;
            }
            if (!TryRead(entry, diagnostics, out SourceText text))
                continue;
            switch (name)
            {
                case "Info.plist" or "App.entitlements":
                    MergePlist(result, name, text, platforms, diagnostics);
                    break;
                case "PrivacyInfo.xcprivacy":
                    if (ParsePlist(text, diagnostics) is not null)
                        result.Add(new FletSystemFile(name, text.ToString()));
                    break;
                case "AndroidManifest.xml":
                    MergeAndroidManifest(result, text, platforms, diagnostics);
                    break;
                case "app.manifest" or "AppxManifest.xml":
                    MergeWindowsManifest(result, name, text, diagnostics);
                    break;
                case "app.desktop":
                    MergeDesktopEntry(result, text, diagnostics);
                    break;
                case "flatpak.yml":
                    MergeFlatpak(result, text, diagnostics);
                    break;
            }
        }
        return result;
    }

    private static bool TryRead(string path, DiagnosticBag diagnostics, out SourceText text)
    {
        text = SourceText.From(string.Empty, path);
        try
        {
            FileInfo info = new(path);
            if (info.Length > MaxFragmentCharacters * 4L)
            {
                diagnostics.Report("FLET4221", $"A fragment is at most {MaxFragmentCharacters} characters.", text, new TextSpan(0, 0));
                return false;
            }
            string content = File.ReadAllText(path, Encoding.UTF8);
            text = SourceText.From(content, path);
            if (content.Length > MaxFragmentCharacters)
            {
                diagnostics.Report("FLET4221", $"A fragment is at most {MaxFragmentCharacters} characters.", text, new TextSpan(0, 0));
                return false;
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            diagnostics.Report("FLET4221", $"The fragment cannot be read: {exception.Message}", text, new TextSpan(0, 0));
            return false;
        }
    }

    // ---- XML, read safely --------------------------------------------------------------------------------------

    /// <summary>
    /// Parses an XML fragment with no DTD processing, no resolver and a size bound; null, after FLET4221 at the line of
    /// the fault, when it is not well formed.
    /// </summary>
    internal static XDocument? ParseXml(SourceText text, DiagnosticBag diagnostics)
    {
        XmlReaderSettings settings = new()
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            MaxCharactersInDocument = MaxFragmentCharacters,
            MaxCharactersFromEntities = 0,
            IgnoreComments = false,
            CloseInput = true
        };
        try
        {
            using StringReader reader = new(text.ToString());
            using XmlReader xml = XmlReader.Create(reader, settings);
            XDocument document = XDocument.Load(xml, LoadOptions.SetLineInfo);
            if (Depth(document.Root) > MaxPlistDepth * 2 + 4)
            {
                diagnostics.Report("FLET4221", $"The fragment nests deeper than {MaxPlistDepth * 2 + 4} elements.",
                    text, new TextSpan(0, 0));
                return null;
            }
            return document;
        }
        catch (XmlException exception)
        {
            ReportAtLine(diagnostics, text, exception.LineNumber, $"The fragment is not well-formed XML: {exception.Message}");
            return null;
        }
    }

    private static int Depth(XElement? element)
    {
        if (element is null)
            return 0;
        int depth = 0;
        Stack<(XElement Element, int Depth)> stack = new([(element, 1)]);
        while (stack.Count > 0)
        {
            (XElement current, int level) = stack.Pop();
            depth = Math.Max(depth, level);
            if (depth > 4096)
                return depth;
            foreach (XElement child in current.Elements())
                stack.Push((child, level + 1));
        }
        return depth;
    }

    private static void ReportAtLine(DiagnosticBag diagnostics, SourceText text, int line, string message, string code = "FLET4221")
    {
        int start = LineStart(text, line);
        TextPosition position = text.GetPosition(start);
        diagnostics.AddRange([new Diagnostic(code, message, text.FilePath, new TextSpan(start, 0), position)
        {
            // FLET4222 warns: the fragment wins, but the manifest line is the place for that value.
            Severity = code == "FLET4222" ? FletDiagnosticSeverity.Warning : FletDiagnosticSeverity.Error
        }]);
    }

    private static int LineStart(SourceText text, int line)
    {
        string content = text.ToString();
        int start = 0;
        for (int current = 1; current < line && start < content.Length; current++)
        {
            int next = content.IndexOf('\n', start);
            if (next < 0)
                break;
            start = next + 1;
        }
        return Math.Min(start, content.Length);
    }

    private static int LineOf(XObject node) => node is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 1;

    // ---- Property lists ----------------------------------------------------------------------------------------

    /// <summary>A plist document as a dictionary, or null (FLET4221) when it is not one.</summary>
    internal static (PlistDict Dict, Dictionary<string, int> KeyLines)? ParsePlist(SourceText text, DiagnosticBag diagnostics)
    {
        XDocument? document = ParseXml(text, diagnostics);
        if (document is null)
            return null;
        XElement? root = document.Root;
        XElement? dict = root?.Name.LocalName == "plist" ? root.Elements().FirstOrDefault() : root;
        if (dict?.Name.LocalName != "dict")
        {
            ReportAtLine(diagnostics, text, root is null ? 1 : LineOf(root), "A property list fragment is a <plist> holding one <dict>.");
            return null;
        }
        Dictionary<string, int> lines = new(StringComparer.Ordinal);
        try
        {
            PlistDict parsed = (PlistDict)ReadPlistValue(dict, 0, lines, topLevel: true);
            return (parsed, lines);
        }
        catch (FormatException exception)
        {
            ReportAtLine(diagnostics, text, exception.Data["line"] is int line ? line : 1, exception.Message);
            return null;
        }
    }

    private static object ReadPlistValue(XElement element, int depth, Dictionary<string, int> lines, bool topLevel = false)
    {
        if (depth > MaxPlistDepth)
            throw Fault(element, $"A property list nests at most {MaxPlistDepth} levels.");
        switch (element.Name.LocalName)
        {
            case "dict":
            {
                PlistDict dict = new();
                XElement[] children = element.Elements().ToArray();
                if (children.Length % 2 != 0)
                    throw Fault(element, "A <dict> alternates <key> and value elements.");
                for (int index = 0; index < children.Length; index += 2)
                {
                    if (children[index].Name.LocalName != "key")
                        throw Fault(children[index], "A <dict> alternates <key> and value elements.");
                    string key = children[index].Value;
                    if (topLevel)
                        lines[key] = LineOf(children[index]);
                    dict.Set(key, ReadPlistValue(children[index + 1], depth + 1, lines));
                }
                return dict;
            }
            case "array":
                return element.Elements().Select(child => ReadPlistValue(child, depth + 1, lines)).ToList();
            case "string":
                return element.Value;
            case "true":
                return true;
            case "false":
                return false;
            case "integer":
                return long.TryParse(element.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)
                    ? number
                    : throw Fault(element, $"'{element.Value}' is not an <integer>.");
            case "real":
                return double.TryParse(element.Value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
                    ? real
                    : throw Fault(element, $"'{element.Value}' is not a <real>.");
            case "date" or "data":
                return new PlistRaw(new XElement(element.Name.LocalName, element.Value));
            default:
                throw Fault(element, $"<{element.Name.LocalName}> is not a property list element.");
        }
    }

    private static FormatException Fault(XElement element, string message)
    {
        FormatException exception = new(message);
        exception.Data["line"] = LineOf(element);
        return exception;
    }

    private static void MergePlist(
        List<FletSystemFile> files,
        string name,
        SourceText fragment,
        FletProjectPlatforms platforms,
        DiagnosticBag diagnostics)
    {
        if (ParsePlist(fragment, diagnostics) is not { } parsed)
            return;
        int index = files.FindIndex(file => file.Path == name);
        DiagnosticBag internalBag = new();
        PlistDict target = index >= 0 && ParsePlist(SourceText.From(files[index].Content, name), internalBag) is { } generated
            ? generated.Dict
            : new PlistDict();

        HashSet<string> fromCapabilities = new(platforms.Capabilities
            .Where(request => request.Reason is not null)
            .SelectMany(request => UsageKeys(request.Name)), StringComparer.Ordinal);
        foreach ((string key, object value) in parsed.Dict.Entries)
        {
            if (target.Get(key) is { } existing && !(existing is PlistDict && value is PlistDict) &&
                !PlistEquals(existing, value))
            {
                string? line = PlistKeysFromLines.GetValueOrDefault(key) ??
                    (fromCapabilities.Contains(key) ? "the reason of its capability line" : null);
                if (line is not null)
                {
                    ReportAtLine(diagnostics, fragment, parsed.KeyLines.GetValueOrDefault(key, 1),
                        $"'{key}' replaces the value {FletProjectManifest.DefaultFileName} generates: set it with {line} instead.", "FLET4222");
                }
            }
            target.MergeSet(key, target.Get(key), value);
        }
        string merged = target.ToDocument();
        if (index >= 0)
            files[index] = files[index] with { Content = merged };
        else
            files.Add(new FletSystemFile(name, merged));
    }

    private static IEnumerable<string> UsageKeys(string capability) => capability switch
    {
        "camera" => ["NSCameraUsageDescription"],
        "microphone" => ["NSMicrophoneUsageDescription"],
        "location" or "location-background" => ["NSLocationWhenInUseUsageDescription", "NSLocationUsageDescription",
            "NSLocationAlwaysAndWhenInUseUsageDescription"],
        "photos" => ["NSPhotoLibraryUsageDescription"],
        "photos-add" => ["NSPhotoLibraryAddUsageDescription"],
        "bluetooth" => ["NSBluetoothAlwaysUsageDescription"],
        "contacts" => ["NSContactsUsageDescription"],
        "local-network" => ["NSLocalNetworkUsageDescription"],
        _ => []
    };

    private static bool PlistEquals(object a, object b) =>
        PlistDict.ToElement(a).ToString(SaveOptions.DisableFormatting) ==
        PlistDict.ToElement(b).ToString(SaveOptions.DisableFormatting);

    private static void MergeSet(this PlistDict target, string key, object? existing, object value)
    {
        // Dictionaries merge key by key, recursively; any other value is replaced.
        if (existing is PlistDict existingDict && value is PlistDict valueDict)
        {
            foreach ((string innerKey, object innerValue) in valueDict.Entries)
                existingDict.MergeSet(innerKey, existingDict.Get(innerKey), innerValue);
            return;
        }
        target.Set(key, value);
    }

    // ---- AndroidManifest.xml -----------------------------------------------------------------------------------

    private static void MergeAndroidManifest(
        List<FletSystemFile> files,
        SourceText fragment,
        FletProjectPlatforms platforms,
        DiagnosticBag diagnostics)
    {
        XDocument? document = ParseXml(fragment, diagnostics);
        if (document?.Root is not { } root)
            return;
        if (root.Name.LocalName != "manifest")
        {
            ReportAtLine(diagnostics, fragment, LineOf(root), "An AndroidManifest.xml fragment is a <manifest> element.");
            return;
        }
        int index = files.FindIndex(file => file.Path == "AndroidManifest.xml");
        if (index < 0)
            return;
        XDocument generated = XDocument.Parse(files[index].Content);
        XElement manifest = generated.Root!;
        XNamespace android = AndroidNamespace;
        XNamespace tools = ToolsNamespace;
        HashSet<string> needed = new(NeededPermissions(platforms), StringComparer.Ordinal);

        void MergeChildren(XElement into, XElement from)
        {
            foreach (XElement child in from.Elements())
            {
                if (child.Name.LocalName == "application" && into == manifest)
                {
                    XElement application = manifest.Element("application") ?? new XElement("application");
                    if (application.Parent is null)
                        manifest.Add(application);
                    foreach (XAttribute attribute in child.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
                        application.SetAttributeValue(attribute.Name, attribute.Value);
                    MergeChildren(application, child);
                    continue;
                }
                string? name = (string?)child.Attribute(android + "name");
                XElement? same = name is null
                    ? null
                    : into.Elements(child.Name).FirstOrDefault(candidate => (string?)candidate.Attribute(android + "name") == name);
                if ((string?)child.Attribute(tools + "node") == "remove")
                {
                    string? permission = name?.StartsWith("android.permission.", StringComparison.Ordinal) == true
                        ? name["android.permission.".Length..]
                        : null;
                    if (permission is not null && needed.Contains(permission))
                    {
                        ReportAtLine(diagnostics, fragment, LineOf(child),
                            $"This removes {name}, which a requested capability needs: withdraw the capability with " +
                            "'capability <name> off' instead.", "FLET4223");
                        continue;
                    }
                    same?.Remove();
                    continue;
                }
                if (same is not null)
                {
                    foreach (XAttribute attribute in child.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
                        same.SetAttributeValue(attribute.Name, attribute.Value);
                    continue;
                }
                into.Add(new XElement(child));
            }
        }

        foreach (XAttribute attribute in root.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
        {
            if (attribute.Name == "package" || attribute.Name == android + "versionCode" || attribute.Name == android + "versionName")
            {
                ReportAtLine(diagnostics, fragment, LineOf(root),
                    $"'{attribute.Name.LocalName}' replaces the value {FletProjectManifest.DefaultFileName} generates: set it with " +
                    $"{(attribute.Name == "package" ? "app id" : attribute.Name.LocalName == "versionCode" ? "app build" : "version")} instead.",
                    "FLET4222");
            }
            manifest.SetAttributeValue(attribute.Name, attribute.Value);
        }
        MergeChildren(manifest, root);
        // The application element closes the manifest, as Android's tools write it.
        if (manifest.Element("application") is { } last && last != manifest.Elements().Last())
        {
            last.Remove();
            manifest.Add(last);
        }
        files[index] = files[index] with { Content = FletSystemFiles.ToXml(generated) };
    }

    /// <summary>The permissions the requested capabilities need (the generated ones of FletSystemFiles).</summary>
    private static IEnumerable<string> NeededPermissions(FletProjectPlatforms platforms)
    {
        foreach (FletCapabilityRequest request in platforms.Capabilities.Where(request => request.IsDevice))
        {
            switch (request.Name)
            {
                case "camera": yield return "CAMERA"; break;
                case "microphone": yield return "RECORD_AUDIO"; break;
                case "location" or "location-background":
                    yield return "ACCESS_COARSE_LOCATION";
                    if (!request.Options.Contains("approximate"))
                        yield return "ACCESS_FINE_LOCATION";
                    if (request.Name == "location-background")
                        yield return "ACCESS_BACKGROUND_LOCATION";
                    break;
                case "photos": yield return "READ_MEDIA_IMAGES"; break;
                case "notifications": yield return "POST_NOTIFICATIONS"; break;
                case "bluetooth": yield return "BLUETOOTH_SCAN"; yield return "BLUETOOTH_CONNECT"; break;
                case "contacts": yield return "READ_CONTACTS"; break;
                case "background-audio": yield return "FOREGROUND_SERVICE"; break;
                case "local-network": yield return "INTERNET"; break;
            }
        }
    }

    // ---- Windows manifests -------------------------------------------------------------------------------------

    private static void MergeWindowsManifest(List<FletSystemFile> files, string name, SourceText fragment, DiagnosticBag diagnostics)
    {
        XDocument? document = ParseXml(fragment, diagnostics);
        if (document?.Root is not { } root)
            return;
        int index = files.FindIndex(file => file.Path == name);
        if (index < 0)
            return; // the other Windows packaging is in use: an .exe has no AppxManifest, an MSIX no app.manifest.
        XDocument generated = XDocument.Parse(files[index].Content);
        XElement target = generated.Root!;
        if (root.Name != target.Name)
        {
            ReportAtLine(diagnostics, fragment, LineOf(root), $"This fragment's root is <{root.Name.LocalName}>, not <{target.Name.LocalName}>.");
            return;
        }
        // The fragment's elements are added; an element of the same name and identity replaces the generated one.
        foreach (XElement child in root.Elements())
        {
            string? identity = Identity(child);
            XElement? same = target.Elements(child.Name).FirstOrDefault(candidate => Identity(candidate) == identity);
            if (same is not null)
                same.ReplaceWith(new XElement(child));
            else
                target.Add(new XElement(child));
        }
        files[index] = files[index] with { Content = FletSystemFiles.ToXml(generated) };
    }

    private static string? Identity(XElement element) =>
        (string?)element.Attribute("Name") ?? (string?)element.Attribute("name") ?? (string?)element.Attribute("Id") ??
        element.Elements().FirstOrDefault()?.Name.ToString();

    // ---- Linux -------------------------------------------------------------------------------------------------

    private static void MergeDesktopEntry(List<FletSystemFile> files, SourceText fragment, DiagnosticBag diagnostics)
    {
        int index = files.FindIndex(file => file.Path.EndsWith(".desktop", StringComparison.Ordinal));
        if (index < 0 || ReadDesktopEntry(fragment, diagnostics) is not { } keys)
            return;
        List<string> lines = [.. files[index].Content.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
        foreach ((string key, string value) in keys)
        {
            int at = lines.FindIndex(line => line.StartsWith(key + "=", StringComparison.Ordinal));
            if (at >= 0)
                lines[at] = key + "=" + value;
            else
                lines.Add(key + "=" + value);
        }
        files[index] = files[index] with { Content = string.Join('\n', lines) + "\n" };
    }

    /// <summary>The keys of a desktop entry's <c>[Desktop Entry]</c> group, or null (FLET4221) when a line is not one.</summary>
    internal static List<(string Key, string Value)>? ReadDesktopEntry(SourceText fragment, DiagnosticBag diagnostics)
    {
        List<(string, string)> keys = [];
        string? group = null;
        string[] lines = fragment.ToString().ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                group = line[1..^1];
                continue;
            }
            int equals = line.IndexOf('=');
            if (equals <= 0 || group is null || !IsDesktopKey(line[..equals].Trim()))
            {
                ReportAtLine(diagnostics, fragment, index + 1,
                    "A desktop entry line is a [group], a comment or 'Key=value' inside a group.");
                return null;
            }
            if (group == "Desktop Entry")
                keys.Add((line[..equals].Trim(), line[(equals + 1)..].Trim()));
        }
        return keys;
    }

    private static bool IsDesktopKey(string key) =>
        key.Length > 0 && key.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '[' or ']' or '@' or '_' or '.');

    /// <summary>
    /// Merges a <c>flatpak.yml</c> fragment: its <c>finish-args</c> are added, its other top-level keys replace the
    /// generated ones. The reader takes that subset of YAML only — top-level <c>key: value</c> lines and the
    /// <c>finish-args</c> list — and reports anything else as FLET4221.
    /// </summary>
    private static void MergeFlatpak(List<FletSystemFile> files, SourceText fragment, DiagnosticBag diagnostics)
    {
        int index = files.FindIndex(file => file.Path.EndsWith(".yml", StringComparison.Ordinal));
        if (index < 0 || ReadFlatpak(fragment, diagnostics) is not { } parsed)
            return;
        List<string> lines = [.. files[index].Content.Split('\n')];
        foreach ((string key, string value) in parsed.Keys)
        {
            int at = lines.FindIndex(line => line.StartsWith(key + ":", StringComparison.Ordinal));
            if (at >= 0)
                lines[at] = key + ": " + value;
            else
                lines.Insert(lines.FindIndex(line => line.StartsWith("finish-args:", StringComparison.Ordinal)), key + ": " + value);
        }
        int finish = lines.FindIndex(line => line.StartsWith("finish-args:", StringComparison.Ordinal));
        int end = finish + 1;
        while (end < lines.Count && lines[end].StartsWith("  - ", StringComparison.Ordinal))
            end++;
        HashSet<string> present = new(lines.Skip(finish + 1).Take(end - finish - 1).Select(line => line[4..]), StringComparer.Ordinal);
        foreach (string argument in parsed.FinishArgs.Where(present.Add))
            lines.Insert(end++, "  - " + argument);
        files[index] = files[index] with { Content = string.Join('\n', lines) };
    }

    internal static (List<(string Key, string Value)> Keys, List<string> FinishArgs)? ReadFlatpak(
        SourceText fragment,
        DiagnosticBag diagnostics)
    {
        List<(string, string)> keys = [];
        List<string> finishArgs = [];
        bool inFinishArgs = false;
        string[] lines = fragment.ToString().ReplaceLineEndings("\n").Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            string raw = lines[index];
            string line = raw.TrimEnd();
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
                continue;
            if (inFinishArgs && line.StartsWith("  - ", StringComparison.Ordinal) && line.Length > 4)
            {
                finishArgs.Add(Unquote(line[4..].Trim()));
                continue;
            }
            inFinishArgs = false;
            int colon = line.IndexOf(':');
            if (!char.IsWhiteSpace(line[0]) && colon > 0 && line[..colon].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            {
                string key = line[..colon];
                string value = line[(colon + 1)..].Trim();
                if (key == "finish-args" && value.Length == 0)
                {
                    inFinishArgs = true;
                    continue;
                }
                if (value.Length > 0 && key != "modules")
                {
                    keys.Add((key, value));
                    continue;
                }
            }
            ReportAtLine(diagnostics, fragment, index + 1,
                "flatpak.yml is read as top-level 'key: value' lines and a 'finish-args:' list of '  - --share=…' items; " +
                "this line is neither.");
            return null;
        }
        return (keys, finishArgs);
    }

    private static string Unquote(string value) =>
        value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'') ? value[1..^1] : value;
}

/// <summary>A property-list value kept as written (<c>&lt;date&gt;</c>, <c>&lt;data&gt;</c>).</summary>
internal sealed record PlistRaw(XElement Element);
