using Froglet.Bytecode;
using Froglet.Bytecode.Serialization;
using Froglet.Extensions;
using Froglet.Hosting;
using Froglet.Mods;
using Froglet.ProjectSystem;

namespace Froglet.Packages.Mods;

/// <summary>A mod that passed every check: its manifest, its verified code bound to the game's host, its assets.</summary>
public sealed record FrogLoadedMod(
    FrogModManifest Manifest,
    BytecodeModule Module,
    IReadOnlyDictionary<string, byte[]> Assets,
    string Digest,
    string? SignedBy);

/// <summary>
/// Loads a <c>.fletmod</c> under a game's <see cref="FrogModPolicy"/>, refusing it at the first check it fails
/// (FROGLET_SPEC.md §15.9.4): the archive's sizes, names and digests; its signature, as the game asks; the game
/// and API version it is for; its code, read against the game's host and verified; its rights against its code and
/// against the modules the game allows.
/// </summary>
public static class FrogModLoader
{
    public const string GameCode = "FLET6026";
    public const string RightsCode = "FLET6027";

    /// <param name="archiveBytes">The .fletmod file, as untrusted bytes.</param>
    /// <param name="policy">What the game allows its mods.</param>
    /// <param name="host">The host the game runs mods with: the game's API modules and the standard library.</param>
    public static FrogLoadedMod Load(byte[] archiveBytes, FrogModPolicy policy, FletHost host)
    {
        ArgumentNullException.ThrowIfNull(archiveBytes);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(host);
        FrogModArchive archive = FrogModArchive.Open(archiveBytes, policy);
        FrogModManifest manifest = archive.Manifest;
        string? signedBy = CheckSignature(archive, policy);

        if (policy.Game is { } game && manifest.Game is { } wanted && !string.Equals(game, wanted, StringComparison.Ordinal))
            throw new FrogModException(GameCode, $"{manifest.Name} {manifest.Version} is a mod for '{wanted}', not '{game}'.");
        if (policy.ApiVersion is { } api)
        {
            FletVersionRange range = FletVersionRange.Parse(manifest.GameApi);
            if (!range.IsSatisfiedBy(api))
            {
                throw new FrogModException(GameCode,
                    $"{manifest.Name} {manifest.Version} works with versions {manifest.GameApi} of the game's API, and this " +
                    $"game's API is {api}.", "Install a version of the mod made for this version of the game.");
            }
        }

        BytecodeModule module;
        try
        {
            module = FletBytecodeFile.Read(archive.Code, host);
        }
        catch (FletBytecodeFormatException exception)
        {
            throw new FrogModException(exception.Code, $"{manifest.Name} {manifest.Version}: {exception.Reason}");
        }

        CheckRights(manifest, module, policy, host);
        IReadOnlyList<FletVerificationError> errors = FletBytecodeVerifier.Verify(module, host, policy.ModulesForVerifier());
        if (errors.Count > 0)
        {
            throw new FrogModException(errors[0].Code,
                $"{manifest.Name} {manifest.Version} was refused: " + string.Join("; ", errors.Take(5)));
        }
        return new FrogLoadedMod(manifest, module, archive.Assets, archive.ManifestDigest, signedBy);
    }

    private static string? CheckSignature(FrogModArchive archive, FrogModPolicy policy)
    {
        FrogModManifest manifest = archive.Manifest;
        if (policy.Signatures == FrogModSignatureRule.Off)
            return null;
        if (archive.Signature is null)
        {
            if (policy.Signatures == FrogModSignatureRule.Required)
            {
                throw new FrogModException(FrogModArchive.SignatureCode,
                    $"{manifest.Name} {manifest.Version} is not signed, and this game loads signed mods only.",
                    "Ask its author for a signed build ('frog build --mod' signs with the key of 'frog key generate').");
            }
            return null;
        }
        if (!FrogSignatures.VerifyMod(archive.Signature, manifest.Name, manifest.Version, archive.ManifestDigest, out string? reason))
            throw new FrogModException(FrogModArchive.SignatureCode, $"{manifest.Name} {manifest.Version}: {reason}.");
        if (policy.TrustedKeys.Count > 0 && !policy.TrustedKeys.Contains(archive.Signature.KeyId))
        {
            throw new FrogModException(FrogModArchive.SignatureCode,
                $"{manifest.Name} {manifest.Version} is signed by {archive.Signature.KeyId}, which this game does not trust.");
        }
        return archive.Signature.KeyId;
    }

    /// <summary>
    /// The modules the code calls, 'std' aside, must be the ones the manifest declares (a mod shows what it uses),
    /// and each must be one the game allows.
    /// </summary>
    private static void CheckRights(FrogModManifest manifest, BytecodeModule module, FrogModPolicy policy, FletHost host)
    {
        SortedSet<string> used = new(StringComparer.Ordinal);
        foreach (Instruction instruction in module.Instructions)
        {
            if (instruction.OpCode == OpCode.CallNative) // FletBytecodeFile.Read bound each to a function of the host
                used.Add(host.GetFunction(instruction.Operand).ModuleName);
        }
        used.Remove("std");
        string[] undeclared = used.Where(name => !manifest.Rights.Contains(name)).ToArray();
        if (undeclared.Length > 0)
        {
            throw new FrogModException(RightsCode,
                $"{manifest.Name} {manifest.Version} calls {string.Join(", ", undeclared.Select(name => $"'{name}'"))} " +
                "without declaring it in its rights.");
        }
        IReadOnlyCollection<string> allowed = policy.ModulesForVerifier();
        string[] refused = manifest.Rights.Where(right => !allowed.Contains(right)).ToArray();
        if (refused.Length > 0)
        {
            throw new FrogModException(RightsCode,
                $"{manifest.Name} {manifest.Version} asks for {string.Join(", ", refused.Select(name => $"'{name}'"))}, " +
                $"which this game does not give mods (it gives: {string.Join(", ", allowed.Order(StringComparer.Ordinal))}).");
        }
    }

    /// <summary>The rights a module's code needs: the native modules it calls, 'std' aside, sorted.</summary>
    public static IReadOnlyList<string> RightsOf(BytecodeModule module, FletHost host)
    {
        SortedSet<string> used = new(StringComparer.Ordinal);
        foreach (Instruction instruction in module.Instructions)
        {
            if (instruction.OpCode == OpCode.CallNative)
                used.Add(host.GetFunction(instruction.Operand).ModuleName);
        }
        used.Remove("std");
        return used.ToArray();
    }
}
