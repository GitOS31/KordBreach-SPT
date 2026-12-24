using SPTarkov.Server.Core.Models.Spt.Mod;
using Range = SemanticVersioning.Range;
using Version = SemanticVersioning.Version;

namespace KordBreach.Server;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.kordbreach.spt";
    public string Name { get; init; } = "Kord Breach Seasonal Mode";
    public string Author { get; init; } = "KordBreachTeam";
    public List<string>? Contributors { get; init; }
    public Version Version { get; init; } = new("1.0.0");
    public Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}
