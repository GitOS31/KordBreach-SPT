using System.Text.Json.Serialization;

namespace KordBreach.Server.Models;

public sealed class KordBreachConfig
{
    [JsonPropertyName("enableSeasonalMode")]
    public bool EnableSeasonalMode { get; set; } = true;

    [JsonPropertyName("enableSeasonalQuests")]
    public bool EnableSeasonalQuests { get; set; } = true;

    [JsonPropertyName("enableSeasonalSpawns")]
    public bool EnableSeasonalSpawns { get; set; } = true;

    [JsonPropertyName("enableServerPerkEffects")]
    public bool EnableServerPerkEffects { get; set; } = true;

    [JsonPropertyName("enforcePerkPointBalance")]
    public bool EnforcePerkPointBalance { get; set; } = true;

    [JsonPropertyName("extraModifierPoints")]
    public int ExtraModifierPoints { get; set; } = 0;

    [JsonPropertyName("streetTaxMinRoubles")]
    public int StreetTaxMinRoubles { get; set; } = 150000;

    [JsonPropertyName("streetTaxMaxRoubles")]
    public int StreetTaxMaxRoubles { get; set; } = 350000;

    [JsonPropertyName("armorShortageRemoveClass4PlusFromTraders")]
    public bool ArmorShortageRemoveClass4PlusFromTraders { get; set; } = false;

    [JsonPropertyName("unlockSeasonalRewardsAcrossModes")]
    public bool UnlockSeasonalRewardsAcrossModes { get; set; } = true;

    [JsonPropertyName("verboseLogging")]
    public bool VerboseLogging { get; set; } = true;
}
