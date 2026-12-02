namespace Bloodborne.Modding;

/// <summary>Constants of the on-disk contract (docs/bbmod/STANDARD.md).</summary>
public static class BbmodStandard
{
    /// <summary>The standard version this merger implements and writes into the merge record.</summary>
    public const int Version = 1;

    /// <summary>The merge folder bbport loads (<c>&lt;mods&gt;/zz-bbmod</c>): late in the alphabet, so new installs load last.</summary>
    public const string BbportFolderName = "zz-bbmod";

    /// <summary>Folder, beside <c>dvdroot_ps4</c>, holding installed packages and the merge record; the game never reads it.</summary>
    public const string StateFolder = "bbmod";

    public const string PackagesFolder = "mods";

    public const string ManifestFileName = "bbmod.json";

    public const string RecordFileName = "merge.json";

    /// <summary>Copies of foreign files adopted as bases on shadPS4, restored when no package needs them anymore.</summary>
    public const string AdoptedFolder = "base";
}
