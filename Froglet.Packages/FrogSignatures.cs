using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Froglet.Packages;

/// <summary>
/// A publisher's signature of one published version, as the registry index carries it. The signed message binds
/// the package name, the version and the archive's integrity (<see cref="FrogSignatures.Message"/>), so a
/// signature cannot be replayed on another package or another version. <see cref="KeyId"/> is the fingerprint of
/// <see cref="PublicKey"/> (<see cref="FrogSignatures.Fingerprint"/>): a mismatch is a forgery, not a typo.
/// </summary>
/// <param name="Algorithm">Always <c>ed25519</c> today.</param>
/// <param name="KeyId"><c>ed25519:</c> and 40 lowercase hex digits: the first 160 bits of the public key's SHA-256.</param>
/// <param name="PublicKey">The 32-byte Ed25519 public key, base64.</param>
/// <param name="Value">The 64-byte signature, base64.</param>
public sealed record FrogSignature(string Algorithm, string KeyId, string PublicKey, string Value);

/// <summary>
/// Ed25519 signatures of packages (DESIGN-FROGPKG.md F5, F6). The implementation is BouncyCastle's RFC 8032 code:
/// no cryptography is written here, only the framing — what is signed, how keys are named and stored.
/// </summary>
public static class FrogSignatures
{
    public const string Algorithm = "ed25519";

    /// <summary>The HTTP header that carries a publish's signature: <c>keyid=…, pub=…, sig=…</c>.</summary>
    public const string Header = "Frog-Signature";

    private const string MessagePrefix = "frogpkg-sig-v1\n";
    private const string PrivateKeyPrefix = "frog-ed25519-private-v1 ";
    private const int KeyBytes = 32;
    private const int SignatureBytes = 64;

    /// <summary>The exact bytes a publisher signs for <paramref name="name"/> <paramref name="version"/>.</summary>
    public static byte[] Message(string name, string version, string integrity) =>
        Encoding.UTF8.GetBytes(MessagePrefix + name + "\n" + version + "\n" + integrity + "\n");

    private const string ModMessagePrefix = "fletmod-sig-v1\n";

    /// <summary>
    /// The exact bytes a mod's author signs: its name, its version and the digest of its manifest, which lists the
    /// digest of every other file. Another prefix than a package's, so neither signature passes for the other.
    /// </summary>
    public static byte[] ModMessage(string name, string version, string manifestDigest) =>
        Encoding.UTF8.GetBytes(ModMessagePrefix + name + "\n" + version + "\n" + manifestDigest + "\n");

    /// <summary>Signs a mod (<see cref="ModMessage"/>) with its author's private seed.</summary>
    public static FrogSignature SignMod(byte[] privateSeed, string name, string version, string manifestDigest) =>
        SignBytes(privateSeed, ModMessage(name, version, manifestDigest));

    /// <summary>Whether <paramref name="signature"/> signs this mod. Untrusted input: never an exception.</summary>
    public static bool VerifyMod(
        FrogSignature? signature, string name, string version, string manifestDigest, out string? reason) =>
        VerifyBytes(signature, ModMessage(name, version, manifestDigest), "the mod", out reason);

    /// <summary>The key id of a public key: <c>ed25519:</c> + the first 20 bytes of its SHA-256, in hex.</summary>
    public static string Fingerprint(ReadOnlySpan<byte> publicKey) =>
        Algorithm + ":" + Convert.ToHexString(SHA256.HashData(publicKey)[..20]).ToLowerInvariant();

    /// <summary>A new key pair: the 32-byte private seed and its public key.</summary>
    public static (byte[] PrivateSeed, byte[] PublicKey) Generate()
    {
        byte[] seed = RandomNumberGenerator.GetBytes(KeyBytes);
        return (seed, PublicKeyOf(seed));
    }

    public static byte[] PublicKeyOf(byte[] privateSeed)
    {
        if (privateSeed is not { Length: KeyBytes })
            throw new FrogPackageException("An Ed25519 private key is 32 bytes.");
        return new Ed25519PrivateKeyParameters(privateSeed, 0).GeneratePublicKey().GetEncoded();
    }

    /// <summary>Signs a version with the publisher's private seed.</summary>
    public static FrogSignature Sign(byte[] privateSeed, string name, string version, string integrity) =>
        SignBytes(privateSeed, Message(name, version, integrity));

    private static FrogSignature SignBytes(byte[] privateSeed, byte[] message)
    {
        byte[] publicKey = PublicKeyOf(privateSeed);
        Ed25519Signer signer = new();
        signer.Init(true, new Ed25519PrivateKeyParameters(privateSeed, 0));
        signer.BlockUpdate(message, 0, message.Length);
        byte[] value = signer.GenerateSignature();
        return new FrogSignature(Algorithm, Fingerprint(publicKey), Convert.ToBase64String(publicKey), Convert.ToBase64String(value));
    }

    /// <summary>
    /// Whether <paramref name="signature"/> is a valid signature of <paramref name="name"/> <paramref name="version"/>
    /// with that integrity. Untrusted input: anything malformed is false, never an exception.
    /// </summary>
    public static bool Verify(FrogSignature? signature, string name, string version, string integrity) =>
        Verify(signature, name, version, integrity, out _);

    /// <summary>As <see cref="Verify(FrogSignature?, string, string, string)"/>, with the reason of a refusal.</summary>
    public static bool Verify(FrogSignature? signature, string name, string version, string integrity, out string? reason) =>
        VerifyBytes(signature, Message(name, version, integrity), "the package", out reason);

    private static bool VerifyBytes(FrogSignature? signature, byte[] message, string what, out string? reason)
    {
        reason = null;
        if (signature is null)
        {
            reason = "no signature";
            return false;
        }
        if (!string.Equals(signature.Algorithm, Algorithm, StringComparison.Ordinal))
        {
            reason = $"unknown signature algorithm '{signature.Algorithm}'";
            return false;
        }
        if (!TryBase64(signature.PublicKey, KeyBytes, out byte[] publicKey))
        {
            reason = "the public key is not 32 bytes of base64";
            return false;
        }
        if (!string.Equals(signature.KeyId, Fingerprint(publicKey), StringComparison.Ordinal))
        {
            reason = "the key id is not the fingerprint of the public key";
            return false;
        }
        if (!TryBase64(signature.Value, SignatureBytes, out byte[] value))
        {
            reason = "the signature is not 64 bytes of base64";
            return false;
        }
        try
        {
            Ed25519Signer verifier = new();
            verifier.Init(false, new Ed25519PublicKeyParameters(publicKey, 0));
            verifier.BlockUpdate(message, 0, message.Length);
            if (verifier.VerifySignature(value))
                return true;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            // A public key that is not a curve point: invalid, like any other forgery.
        }
        reason = $"the signature does not match {what}";
        return false;
    }

    /// <summary>Whether <paramref name="text"/> is a public key as accounts register it: 32 bytes of base64.</summary>
    public static bool TryParsePublicKey(string? text, out byte[] publicKey)
    {
        string trimmed = text?.Trim() ?? "";
        if (trimmed.StartsWith(Algorithm + ":", StringComparison.Ordinal))
            trimmed = trimmed[(Algorithm.Length + 1)..];
        if (!TryBase64(trimmed, KeyBytes, out publicKey))
            return false;
        try
        {
            _ = new Ed25519PublicKeyParameters(publicKey, 0);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The header value carrying <paramref name="signature"/> on a publish.</summary>
    public static string ToHeader(FrogSignature signature) =>
        $"keyid={signature.KeyId}, pub={signature.PublicKey}, sig={signature.Value}";

    /// <summary>Reads a <see cref="Header"/> value; null when it is malformed (the publish is then refused).</summary>
    public static FrogSignature? FromHeader(string? header)
    {
        if (string.IsNullOrWhiteSpace(header) || header.Length > 512)
            return null;
        string? keyId = null, publicKey = null, value = null;
        foreach (string part in header.Split(','))
        {
            int equals = part.IndexOf('=');
            if (equals <= 0)
                return null;
            string key = part[..equals].Trim();
            string text = part[(equals + 1)..].Trim();
            switch (key)
            {
                case "keyid" when keyId is null: keyId = text; break;
                case "pub" when publicKey is null: publicKey = text; break;
                case "sig" when value is null: value = text; break;
                default: return null;
            }
        }
        return keyId is null || publicKey is null || value is null ? null : new FrogSignature(Algorithm, keyId, publicKey, value);
    }

    /// <summary>The text of a private key file.</summary>
    public static string FormatPrivateKey(byte[] privateSeed) =>
        PrivateKeyPrefix + Convert.ToBase64String(privateSeed) + "\n";

    /// <summary>Reads a private key file's text.</summary>
    public static byte[] ParsePrivateKey(string text)
    {
        string trimmed = text.Trim();
        if (!trimmed.StartsWith(PrivateKeyPrefix.TrimEnd(), StringComparison.Ordinal) ||
            !TryBase64(trimmed[PrivateKeyPrefix.Length..].Trim(), KeyBytes, out byte[] seed))
            throw new FrogPackageException("This is not a frog signing key (frog key generate writes one).");
        return seed;
    }

    /// <summary>Writes a private key file readable by its owner only.</summary>
    public static void WritePrivateKey(string path, byte[] privateSeed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        if (File.Exists(path))
            throw new FrogPackageException($"{path} already exists: a signing key is never overwritten.",
                "Remove it yourself if you really mean to replace it, then register the new public key.");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporary, "");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(temporary, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(temporary, FormatPrivateKey(privateSeed));
        File.Move(temporary, path);
    }

    private static bool TryBase64(string? text, int length, out byte[] bytes)
    {
        bytes = [];
        if (text is null || text.Length > 128)
            return false;
        byte[] buffer = new byte[96];
        if (!Convert.TryFromBase64String(text, buffer, out int written) || written != length)
            return false;
        bytes = buffer[..written];
        return true;
    }
}
