using System.Runtime.InteropServices;
using System.Text;

namespace Froglet.LanguageServer.Tests.Harness;

/// <summary>
/// Temporary folders for the tests, under their canonical long name.
/// </summary>
/// <remarks>
/// On Windows, <see cref="Path.GetTempPath"/> can return a short 8.3 name (<c>C:\Users\ALEXAN~1\AppData\Local\Temp\</c>)
/// that names the same folder as the long one. The server meets the long spelling as soon as a path goes through the
/// file system (enumeration, a process' working directory), so a test that keeps the short spelling compares two
/// strings that name one file and fails. Every temporary path of these tests goes through <see cref="Canonical"/>.
/// </remarks>
public static class TempPaths
{
    /// <summary>The temporary folder, under its long name.</summary>
    public static string Root => Canonical(Path.GetTempPath());

    /// <summary>Creates a fresh temporary folder and returns its long name.</summary>
    public static string CreateDirectory(string prefix) => Canonical(Directory.CreateTempSubdirectory(prefix).FullName);

    /// <summary>The long name of an existing path (Windows), or the full path unchanged elsewhere.</summary>
    public static string Canonical(string path)
    {
        string full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || !full.Contains('~'))
            return full;
        var buffer = new StringBuilder(1024);
        uint length = GetLongPathNameW(full, buffer, (uint)buffer.Capacity);
        if (length > buffer.Capacity)
        {
            buffer.Capacity = (int)length;
            length = GetLongPathNameW(full, buffer, (uint)buffer.Capacity);
        }
        return length == 0 ? full : buffer.ToString();
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathNameW(string shortPath, StringBuilder longPath, uint bufferLength);
}
