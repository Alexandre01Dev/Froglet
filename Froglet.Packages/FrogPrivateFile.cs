using System.Security.AccessControl;
using System.Security.Principal;

namespace Froglet.Packages;

/// <summary>
/// Writes a file that holds secrets (<c>credentials.json</c>, a registry's <c>tokens.json</c>) so that no other user of
/// the machine can open it at any moment, its temporary copy included: the file is created private, never made
/// private after the fact (another user could open it in between and keep the handle).
/// <list type="bullet">
/// <item>Unix: a folder frog creates is 0700, the temporary file is created 0600 (<see cref="FileStreamOptions.UnixCreateMode"/>),
/// then renamed over the old one.</item>
/// <item>Windows: the temporary file is created with an access list that names the current user only (inheritance cut),
/// which the rename keeps.</item>
/// </list>
/// </summary>
public static class FrogPrivateFile
{
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode OwnerFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>Replaces <paramref name="path"/> with <paramref name="bytes"/>, readable by the current user only.</summary>
    public static void WriteAtomically(string path, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        path = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(path)!;
        if (!Directory.Exists(folder))
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(folder);
            else
                Directory.CreateDirectory(folder, OwnerFolder);
        }
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream stream = CreatePrivate(temporary))
                stream.Write(bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static FileStream CreatePrivate(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            SecurityIdentifier user = WindowsIdentity.GetCurrent().User
                                      ?? throw new UnauthorizedAccessException("The current Windows user has no SID.");
            FileSecurity security = new();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.SetOwner(user);
            security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
            return new FileInfo(path).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadData |
                FileSystemRights.Synchronize, FileShare.None, 4096, FileOptions.None, security);
        }
        return new FileStream(path, new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = OwnerFile
        });
    }
}
