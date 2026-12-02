namespace DestinyLauncher.Models;

public sealed class PackManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string PackId { get; set; } = "";
    public string Version { get; set; } = "";
    public string MinecraftVersion { get; set; } = "1.20.1";
    public string FabricLoaderVersion { get; set; } = "0.16.9";
    public int JavaVersion { get; set; } = 21;
    public List<PackManifestFile> Files { get; set; } = [];
    /// <summary>
    /// Optional large data packages (the baked world map) downloaded on Play by <c>DataPackageService</c>, outside
    /// <see cref="Files"/>. Added without raising <see cref="SchemaVersion"/>: older launchers ignore unknown members.
    /// </summary>
    public List<DataPackageReference>? DataPackages { get; set; }
}

public sealed class DataPackageReference
{
    /// <summary>Folder name under <c>destinydynasty/mappack/</c>; also the <c>id</c> of its channel index.</summary>
    public string Id { get; set; } = "";
    /// <summary>Public GitHub repository (owner/name) holding <c>channels/&lt;channel&gt;.json</c> and the lot releases.</summary>
    public string Repository { get; set; } = "";
    public string Channel { get; set; } = "";
}

/// <summary>The channel index of a data package. Extra members (tiles for the game, etc.) are ignored.</summary>
public sealed class DataPackageIndex
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public string? Kind { get; set; }
    public string Version { get; set; } = "";
    public List<DataPackageLot> Lots { get; set; } = [];
}

public sealed class DataPackageLot
{
    public string Name { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public string Url { get; set; } = "";
}

public sealed class PackManifestFile
{
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("github")]
    public GitHubModSource? GitHub { get; set; }
}

public sealed class GitHubModSource
{
    public string Repository { get; set; } = "";
    public string Release { get; set; } = "latest";
    public string Asset { get; set; } = "";
    public string? Channel { get; set; }
}

public sealed class ManagedPackState
{
    public string PackId { get; set; } = "";
    public string Version { get; set; } = "";
    public List<ManagedPackFile> Files { get; set; } = [];
    public List<string> Overrides { get; set; } = [];
}

public sealed class ManagedPackFile
{
    public string Path { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
    public string Url { get; set; } = "";
    public string SourceKey { get; set; } = "";
}

public sealed record PackUpdateCheck(PackManifest Manifest, IReadOnlyList<PackManifestFile> ChangedFiles, IReadOnlyList<string> RemovedFiles, IReadOnlyList<string> PreservedOverrides, bool FloatingOnly = false)
{
    public int TotalFiles => Manifest.Files.Count;
    public bool HasChanges => ChangedFiles.Count > 0 || RemovedFiles.Count > 0;
}
