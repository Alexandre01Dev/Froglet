using System.Reflection.PortableExecutable;
using System.Text;

namespace Froglet.Mcp.Tests.Harness;

/// <summary>
/// The DLLs a Windows binary (a PE file) imports, read from its import directory as the Windows loader reads it: what
/// must be found beside the binary, in System32 or on PATH for it to load. Works on any machine.
/// </summary>
public static class PeImports
{
    /// <summary>The names of the DLLs <paramref name="path"/> imports, in the order of its import directory.</summary>
    /// <example>
    /// <code>
    /// PeImports.Read("scoring.dll")   // ["KERNEL32.dll", "msvcrt.dll"] once the MinGW runtime is linked in
    /// </code>
    /// </example>
    public static IReadOnlyList<string> Read(string path)
    {
        using FileStream stream = File.OpenRead(path);
        using PEReader reader = new(stream);
        DirectoryEntry directory = reader.PEHeaders.PEHeader?.ImportTableDirectory ?? default;
        if (directory.RelativeVirtualAddress == 0 || directory.Size == 0)
            return [];
        List<string> names = [];
        // IMAGE_IMPORT_DESCRIPTOR: OriginalFirstThunk, TimeDateStamp, ForwarderChain, Name, FirstThunk (20 bytes); an
        // all-zero descriptor ends the table.
        for (int offset = 0; ; offset += 20)
        {
            var descriptor = reader.GetSectionData(directory.RelativeVirtualAddress + offset).GetReader();
            if (descriptor.Length < 20)
                throw new InvalidDataException($"{path}: the import directory runs past its section.");
            uint lookup = descriptor.ReadUInt32();
            descriptor.ReadUInt32();
            descriptor.ReadUInt32();
            uint name = descriptor.ReadUInt32();
            uint addresses = descriptor.ReadUInt32();
            if (lookup == 0 && name == 0 && addresses == 0)
                break;
            names.Add(ReadName(reader, (int)name, path));
            if (names.Count > 4096)
                throw new InvalidDataException($"{path}: the import directory does not end.");
        }
        return names;
    }

    private static string ReadName(PEReader reader, int rva, string path)
    {
        var text = reader.GetSectionData(rva).GetReader();
        StringBuilder name = new();
        while (text.RemainingBytes > 0)
        {
            byte value = text.ReadByte();
            if (value == 0)
                return name.ToString();
            name.Append((char)value);
        }
        throw new InvalidDataException($"{path}: an imported DLL's name does not end.");
    }
}
