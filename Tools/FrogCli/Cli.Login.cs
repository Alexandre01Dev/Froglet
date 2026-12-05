using System.Text;
using Froglet.Packages;

namespace Froglet.Cli;

/// <summary>
/// <c>frog login</c> and <c>frog logout</c>: the token of one registry, stored in <c>~/.frog/credentials.json</c> under
/// the registry's exact address (<see cref="FrogCredentials"/>). The token is read from standard input — typed without
/// echo, or piped — never from the command line, where the shell history and the process list would keep it.
/// </summary>
internal sealed partial class Cli
{
    private int Login()
    {
        string address = LoginAddress();
        string token = ReadSecret($"Token for {address}: ");
        if (!FrogCredentials.IsValidToken(token))
            throw new FrogPackageException("That is not a token: it is empty, too long, or has spaces or control characters.");
        FrogCredentials credentials = FrogCredentials.Load();
        credentials.Set(address, token);
        Succeed($"Stored the token for {address}",
        [
            "in " + DisplayPath(credentials.FilePath) + " (readable by you only)",
            "frog sends it to that address only, never to another registry.",
        ]);
        return 0;
    }

    private int Logout()
    {
        string address = LoginAddress();
        FrogCredentials credentials = FrogCredentials.Load();
        if (!credentials.Remove(address))
        {
            _out.Line($"No token was stored for {address}.");
            return 0;
        }
        Succeed($"Removed the token for {address}", ["Revoke it on the registry too if it may have leaked."]);
        return 0;
    }

    /// <summary>
    /// The registry <c>frog login</c> is about: the address given (<c>frog login https://…</c>), else <c>--registry</c> (an
    /// address, or a name the project declares), else the registry this project uses. Always an HTTP registry: a folder
    /// has no token.
    /// </summary>
    private string LoginAddress()
    {
        string? location = _args.Positionals.FirstOrDefault();
        if (location is null)
        {
            using RegistryScope scope = new(OpenRegistry(TryLoadProject()));
            location = scope.Registry.Location;
        }
        if (!FrogRegistryAddress.IsHttp(location))
        {
            throw new FrogPackageException($"{DisplayPath(location)} is a folder registry: it takes no token, its folder's " +
                "permissions are its access control.", "Name an HTTP registry: frog login https://registry.example");
        }
        return FrogRegistryAddress.NormalizeOrThrow(location);
    }

    /// <summary>A line from standard input; typed without echo when it is a terminal.</summary>
    private string ReadSecret(string prompt)
    {
        if (Console.IsInputRedirected)
            return (Console.In.ReadLine() ?? "").Trim();
        Console.Error.Write(prompt);
        StringBuilder secret = new();
        while (true)
        {
            ConsoleKeyInfo key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (secret.Length > 0)
                    secret.Length--;
                continue;
            }
            if (!char.IsControl(key.KeyChar))
                secret.Append(key.KeyChar);
        }
        Console.Error.WriteLine();
        return secret.ToString().Trim();
    }
}
