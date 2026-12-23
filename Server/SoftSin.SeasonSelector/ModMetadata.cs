using System.Text.Json;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Server;
using Version = SemanticVersioning.Version;
using VersionRange = SemanticVersioning.Range;


namespace SoftSin.SeasonSelector;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.krieggeist.norvinskweatherauthority";
    public string Name { get; init; } = "NorvinskWeatherAuthority";
    public string Author { get; init; } = "krieggeist";
    public List<string>? Contributors { get; init; }
    public Version Version { get; init; } = new("1.0.0");
    public VersionRange SptVersion { get; init; } = new(">=5.0.0 <5.0.1");
    public bool HasPrepatcher { get; init; } = false;
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, VersionRange>? ModDependencies { get; init; }
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
}
