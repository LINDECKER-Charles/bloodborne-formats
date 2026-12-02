using System.Security.Cryptography;
using System.Text;

namespace Bloodborne.Modding;

/// <summary>A package folder: its manifest and the files it cites (standard § 3).</summary>
public sealed class ModPackage
{
    private ModPackage(string root, ModManifest manifest)
    {
        Root = root;
        Manifest = manifest;
    }

    public string Root { get; }

    public ModManifest Manifest { get; }

    public string Id => Manifest.Id;

    /// <summary>Reads <c>bbmod.json</c> and checks that every file it cites exists inside the folder.</summary>
    public static ModPackage Load(string directory)
    {
        var root = Path.GetFullPath(directory);
        var manifestPath = Path.Combine(root, BbmodStandard.ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw new BbmodException($"{root} n'est pas un paquet bbmod : {BbmodStandard.ManifestFileName} manquant.");
        }

        var package = new ModPackage(root, ModManifest.Parse(File.ReadAllText(manifestPath)));
        var missing = package.Manifest.Patches
            .SelectMany(p => p.PackageFiles)
            .Where(file => !File.Exists(package.Resolve(file)))
            .Select(file => $"{package.Id} : fichier cité absent du paquet : {file}")
            .ToList();
        return missing.Count == 0 ? package : throw new BbmodException(missing);
    }

    public byte[] ReadFile(string relativePath) => File.ReadAllBytes(Resolve(relativePath));

    /// <summary>SHA-256 of every file of the folder (relative path and content, in ordinal path order).</summary>
    public string ComputeHash()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
                     .Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/'))
                     .Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(file));
            hash.AppendData([0]);
            hash.AppendData(File.ReadAllBytes(Path.Combine(Root, file)));
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private string Resolve(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(Root, relativePath));
        return full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full
            : throw new BbmodException($"{Id} : « {relativePath} » sort du dossier du paquet.");
    }
}
