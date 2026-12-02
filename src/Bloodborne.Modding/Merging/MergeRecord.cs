using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Bloodborne.Modding.Merging;

public sealed record RecordedPackage(string Id, string Version, string Sha256);

public sealed record RecordedBase(string Path, string Provider, string Sha256);

public sealed record RecordedOutput(string Path, string Sha256);

/// <summary><c>bbmod/merge.json</c> (standard § 6): what a merge was made of and what it wrote, to detect a stale merge.</summary>
public sealed record MergeRecord(
    int Standard,
    string Merger,
    DateTimeOffset MergedAt,
    IReadOnlyList<RecordedPackage> Packages,
    IReadOnlyList<RecordedBase> Bases,
    IReadOnlyList<RecordedOutput> Outputs,
    IReadOnlyList<string> Adopted)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>This merger's version, recorded beside the standard version.</summary>
    public static string MergerVersion { get; } =
        typeof(MergeRecord).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0";

    /// <summary>The record of <paramref name="result"/>, hashed before anything is written (a base may be overwritten by the merge).</summary>
    public static MergeRecord Create(MergeResult result, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(clock);
        return new MergeRecord(
            BbmodStandard.Version,
            MergerVersion,
            clock.GetUtcNow(),
            [.. result.Packages.Select(p => new RecordedPackage(p.Id, p.Manifest.Version, p.ComputeHash()))],
            [.. result.Bases.DistinctBy(b => b.GamePath, StringComparer.OrdinalIgnoreCase)
                .Select(b => new RecordedBase(b.GamePath, b.Provider, AtomicFile.Sha256(b.Read())))],
            [.. result.Files.OrderBy(f => f.Key, StringComparer.OrdinalIgnoreCase).Select(f => new RecordedOutput(f.Key, AtomicFile.Sha256(f.Value)))],
            []);
    }

    /// <summary>The record in <paramref name="path"/>, or null when there is none; an unreadable one is an error.</summary>
    public static MergeRecord? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<MergeRecord>(File.ReadAllText(path), Options)
                   ?? throw new BbmodException($"{path} : relevé de fusion vide.");
        }
        catch (JsonException error)
        {
            throw new BbmodException($"{path} : relevé de fusion illisible : {error.Message}", error);
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);
}
