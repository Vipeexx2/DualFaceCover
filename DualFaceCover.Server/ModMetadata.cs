using SPTarkov.Server.Core.Models.Spt.Mod;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace DualFaceCover.Server;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.vipeexx2.dualfacecover";
    public string Name { get; init; } = "DualFaceCover";
    public string Author { get; init; } = "Vipeexx2";
    public List<string>? Contributors { get; init; } = null;
    public Version Version { get; init; } = new("1.1.0");
    public Range SptVersion { get; init; } = new("~5.0.0");
    public List<string>? Incompatibilities { get; init; } = null;
    public Dictionary<string, Range>? ModDependencies { get; init; } = null;
    public string? Url { get; init; } = null;
    public bool HasPrepatcher { get; init; } = false;
    public string License { get; init; } = "MIT";
}
