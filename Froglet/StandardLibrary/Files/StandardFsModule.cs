using System.Text;
using Froglet.Hosting;
using Froglet.Runtime;

namespace Froglet.StandardLibrary.Files;

/// <summary>
/// <c>std.fs</c>: text files, within the folders the project grants. It stands for the <c>fs</c> capability: a package
/// declares it in its <c>capabilities</c> line (FLET1736 otherwise), a project may forbid it (<c>forbid fs</c>), and at
/// run time each call is checked against the host's <see cref="FletRuntimeGrants"/> — <c>capability fs &lt;folder&gt;</c>
/// to read and write, <c>capability fs-read &lt;folder&gt;</c> to read — and fails with FLET3006 outside them.
/// </summary>
/// <remarks>
/// A relative path is taken from the manifest's folder (<see cref="FletRuntimeGrants.BaseDirectory"/>), not from
/// wherever the program was started. Links and junctions are resolved before the check, so a link in a granted folder
/// that leads outside it is refused. A host offers the module by registering it; <c>std</c> does not bring it.
/// </remarks>
/// <example>
/// <code>
/// include std.fs as fs;
///
/// fs.writeText("saves/slot1.txt", "level 3")     // capability fs ./saves
/// print(fs.readText("saves/slot1.txt"))          // level 3
/// print(fs.list("saves"))                        // [slot1.txt]
/// </code>
/// </example>
public sealed class StandardFsModule : IFletModule
{
    /// <summary>The qualified module name.</summary>
    public const string Name = "std.fs";

    /// <summary>The failure code of a file that cannot be read, written or listed.</summary>
    public const string FailureCode = "FLET3005";

    /// <summary>The largest file <c>readText</c> reads (64 MiB): a bound, not a promise to read that much quickly.</summary>
    public const long MaxReadBytes = 64L << 20;

    private static long s_identity = 1L << 52;

    /// <inheritdoc />
    public FletModuleInfo Info { get; } = new(
        Name,
        new Version(1, 0, 0),
        FletApiVersion.V1,
        Capability: ProjectSystem.FletCapabilities.Fs,
        Platforms: "windows, macos, linux, android");

    /// <inheritdoc />
    public void Register(FletModuleBuilder module)
    {
        FletNativeParameterInfo path = new("path", FletTypeFacts.String,
            Description: "A file's path, relative to the project's folder or absolute.");
        module.NativeFunction("readText", 1, 1, ReadText, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("Reads a whole UTF-8 text file; fails with FLET3006 outside the granted folders.",
                FletTypeFacts.String, [path]));
        module.NativeFunction("writeText", 2, 2, WriteText, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface(
                "Writes a UTF-8 text file, replacing it; fails with FLET3006 outside the folders granted to write.",
                "Void", [path, new FletNativeParameterInfo("text", FletTypeFacts.String, Description: "The file's new contents.")]));
        module.NativeFunction("exists", 1, 1, Exists, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface("Whether a file or folder is there; fails with FLET3006 outside the granted folders.",
                "Bool", [path]));
        module.NativeFunction("list", 1, 1, List, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("The names in a folder, sorted; fails with FLET3006 outside the granted folders.",
                "List<String>", [new FletNativeParameterInfo("folder", FletTypeFacts.String, Description: "The folder.")]));
        // Bytes as a List<UInt8>, as toUtf8 and fromUtf8 take them: what a compiler written in Froglet needs to write a
        // .fletbc file (Tools/Ccmel), and the smallest fix GAPS.md §2 of Tools/FletSelfHost names.
        module.NativeFunction("readBytes", 1, 1, ReadBytes, realTimeSafe: false, mayAllocate: true,
            new FletNativeFunctionInterface("Reads a whole file as bytes; fails with FLET3006 outside the granted folders.",
                FletTypeFacts.MakeListType(FletTypeFacts.UInt8), [path]));
        module.NativeFunction("writeBytes", 2, 2, WriteBytes, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Writes bytes to a file, replacing it; fails with FLET3006 outside the folders granted to write.",
                "Void", [path, new FletNativeParameterInfo("bytes", FletTypeFacts.MakeListType(FletTypeFacts.UInt8),
                    Description: "The file's new contents, each from 0 to 255.")]));
        // Last, so the functions above keep their numbers (Tools/Ccmel/host-surface.txt).
        module.NativeFunction("createFolder", 1, 1, CreateFolder, realTimeSafe: false, mayAllocate: false,
            new FletNativeFunctionInterface(
                "Creates a folder and the folders above it that are missing; nothing when it is already there. Fails " +
                "with FLET3006 outside the folders granted to write.",
                "Void", [new FletNativeParameterInfo("folder", FletTypeFacts.String, Description: "The folder.")]));
    }

    private static FletCallResult ReadBytes(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryPath(ref context, values[0], write: false, out string full, out FletCallResult failure))
            return failure;
        if (context.Runtime is not { } runtime)
            return FletCallResult.Failure(FletStandardFunctions.MissingRuntimeCode, "readBytes was called without a runtime to own its List.");
        try
        {
            FileInfo file = new(full);
            if (file.Exists && file.Length > MaxReadBytes)
                return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' is larger than {MaxReadBytes} bytes.");
            byte[] bytes = File.ReadAllBytes(full);
            long[] items = new long[bytes.Length];
            for (int index = 0; index < bytes.Length; index++)
                items[index] = bytes[index];
            return FletCallResult.Success(runtime.AdoptIntegerList(items));
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be read: {exception.Message}");
        }
    }

    private static FletCallResult WriteBytes(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (values[1].Kind != FletValueKind.List)
            return FletCallResult.Failure("FLET3002", "writeBytes's bytes must be a List<UInt8>.");
        FletList list = values[1].AsList();
        byte[] bytes = new byte[list.Count];
        for (int index = 0; index < bytes.Length; index++)
        {
            FletValue element = list.GetUnchecked(index);
            if (element.Kind != FletValueKind.Integer || element.AsInteger() is < 0 or > 255)
                return FletCallResult.Failure("FLET3002", $"writeBytes expects bytes from 0 to 255; element {index} is not one.");
            bytes[index] = (byte)element.AsInteger();
        }
        if (!TryPath(ref context, values[0], write: true, out string full, out FletCallResult failure))
            return failure;
        try
        {
            File.WriteAllBytes(full, bytes);
            return FletCallResult.Success(FletValue.Null);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be written: {exception.Message}");
        }
    }

    private static FletCallResult ReadText(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryPath(ref context, values[0], write: false, out string full, out FletCallResult failure))
            return failure;
        try
        {
            FileInfo file = new(full);
            if (file.Exists && file.Length > MaxReadBytes)
                return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' is larger than {MaxReadBytes} bytes.");
            return FletCallResult.Success(FletValue.FromString(File.ReadAllText(full, Encoding.UTF8)));
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be read: {exception.Message}");
        }
    }

    private static FletCallResult WriteText(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (values[1].Kind != FletValueKind.String)
            return FletCallResult.Failure("FLET3002", "writeText's text must be a String.");
        if (!TryPath(ref context, values[0], write: true, out string full, out FletCallResult failure))
            return failure;
        try
        {
            File.WriteAllText(full, values[1].AsString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return FletCallResult.Success(FletValue.Null);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be written: {exception.Message}");
        }
    }

    private static FletCallResult Exists(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryPath(ref context, values[0], write: false, out string full, out FletCallResult failure))
            return failure;
        return FletCallResult.Success(FletValue.FromBoolean(File.Exists(full) || Directory.Exists(full)));
    }

    private static FletCallResult CreateFolder(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryPath(ref context, values[0], write: true, out string full, out FletCallResult failure))
            return failure;
        try
        {
            Directory.CreateDirectory(full);
            return FletCallResult.Success(FletValue.Null);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be created: {exception.Message}");
        }
    }

    private static FletCallResult List(ref FletCallContext context, ReadOnlySpan<FletValue> values)
    {
        if (!TryPath(ref context, values[0], write: false, out string full, out FletCallResult failure))
            return failure;
        try
        {
            FletValue[] names = Directory.EnumerateFileSystemEntries(full)
                .Select(Path.GetFileName)
                .Order(StringComparer.Ordinal)
                .Select(name => FletValue.FromString(name!))
                .ToArray();
            return FletCallResult.Success(FletValue.FromList(
                new FletList(Interlocked.Increment(ref s_identity), names)));
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            return FletCallResult.Failure(FailureCode, $"'{values[0].AsString()}' cannot be listed: {exception.Message}");
        }
    }

    /// <summary>The argument as a full path the grants let through, or the failure to return.</summary>
    private static bool TryPath(ref FletCallContext context, FletValue value, bool write, out string full,
        out FletCallResult failure)
    {
        full = string.Empty;
        if (value.Kind != FletValueKind.String || value.AsString() is not { Length: > 0 } path || path.Contains('\0'))
        {
            failure = FletCallResult.Failure("FLET3002", "A path is a non-empty String without NUL characters.");
            return false;
        }
        FletRuntimeGrants grants = context.Host.Grants;
        if ((write ? grants.CheckWrite(path) : grants.CheckRead(path)) is { } refused)
        {
            failure = FletCallResult.Failure(FletRuntimeGrants.RefusedCode, refused);
            return false;
        }
        try
        {
            full = grants.FullPath(path);
        }
        catch (Exception exception) when (IsFileError(exception))
        {
            failure = FletCallResult.Failure(FailureCode, $"'{path}' is not a path: {exception.Message}");
            return false;
        }
        failure = default;
        return true;
    }

    private static bool IsFileError(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or System.Security.SecurityException;
}
