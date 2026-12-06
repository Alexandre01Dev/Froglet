using System.Security.Cryptography;
using System.Text;

namespace Froglet.Registry.Security;

/// <summary>
/// Passwords: PBKDF2-HMAC-SHA256 with 600 000 iterations and a 16-byte salt (OWASP's figure for 2023 onwards),
/// stored as <c>pbkdf2-sha256$600000$&lt;salt&gt;$&lt;hash&gt;</c>, compared in constant time.
/// </summary>
public static class Passwords
{
    public const int Iterations = 600_000;
    public const int MinLength = 12;
    public const int MaxLength = 1024;

    /// <summary>The iteration count, lowered by tests only (a hash of 600 000 iterations takes ~0.3 s).</summary>
    internal static int IterationsInUse { get; set; } = Iterations;

    public static string Hash(string password)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        int iterations = IterationsInUse;
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256${iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string password, string? stored)
    {
        if (stored is null || password.Length > MaxLength)
            return false;
        string[] parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out int iterations) ||
            iterations is < 1 or > 10_000_000)
            return false;
        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expected = Convert.FromBase64String(parts[3]);
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations,
                HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Why a new password is refused, or null.</summary>
    public static string? Weakness(string? password, string userName)
    {
        if (password is null || password.Length < MinLength)
            return $"A password needs at least {MinLength} characters.";
        if (password.Length > MaxLength)
            return "That password is too long.";
        if (password.Contains(userName, StringComparison.OrdinalIgnoreCase))
            return "A password must not contain the account name.";
        if (password.Distinct().Count() < 5)
            return "That password repeats too few characters.";
        return null;
    }

    /// <summary>A hash to verify against when the account does not exist, so the answer takes as long either way.</summary>
    internal static readonly Lazy<string> Decoy = new(() => Hash(Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))));
}

/// <summary>What an API token may do (DESIGN-FROGPKG.md F8).</summary>
[Flags]
public enum TokenScopes
{
    None = 0,
    /// <summary>Publish new versions of the packages the account owns (or may claim).</summary>
    Publish = 1,
    /// <summary>Yank and restore versions.</summary>
    Yank = 2,
    /// <summary>Register and revoke signing keys.</summary>
    Keys = 4,
    /// <summary>
    /// Read the index and archives of the packages the token covers on a private registry (<c>--private</c>). Publish
    /// implies it for the packages it covers; yank and keys do not.
    /// </summary>
    Read = 8,
    All = Publish | Yank | Keys | Read
}

/// <summary>Random secrets: API tokens, session ids, CSRF tokens. Only their SHA-256 is ever stored.</summary>
public static class Secrets
{
    public const string TokenPrefix = "frogpkg_";

    /// <summary>A new API token: the prefix and 256 random bits, base64url.</summary>
    public static string NewToken() => TokenPrefix + NewRandom();

    /// <summary>256 random bits, base64url.</summary>
    public static string NewRandom() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>The stored form of a secret: lowercase hex SHA-256.</summary>
    public static string HashHex(string secret) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret))).ToLowerInvariant();

    public static bool FixedTimeEquals(string? left, string? right)
    {
        if (left is null || right is null)
            return false;
        byte[] a = SHA256.HashData(Encoding.UTF8.GetBytes(left));
        byte[] b = SHA256.HashData(Encoding.UTF8.GetBytes(right));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    public static string FormatScopes(TokenScopes scopes) =>
        string.Join(",", new[] { (TokenScopes.Publish, "publish"), (TokenScopes.Yank, "yank"), (TokenScopes.Keys, "keys"), (TokenScopes.Read, "read") }
            .Where(pair => scopes.HasFlag(pair.Item1)).Select(pair => pair.Item2));

    public static TokenScopes ParseScopes(string? text)
    {
        TokenScopes scopes = TokenScopes.None;
        foreach (string part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            scopes |= part switch
            {
                "publish" => TokenScopes.Publish,
                "yank" => TokenScopes.Yank,
                "keys" => TokenScopes.Keys,
                "read" => TokenScopes.Read,
                _ => throw new FormatException($"unknown scope '{part}' (publish, yank, keys, read)")
            };
        }
        return scopes;
    }
}
