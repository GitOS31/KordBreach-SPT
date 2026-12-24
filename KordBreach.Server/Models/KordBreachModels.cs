using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Request;
using SPTarkov.Server.Core.Models.Utils;

namespace KordBreach.Server.Models;

public static class KordBreachConstants
{
    public const string PveGameMode = "pve";
    public const string RegularGameMode = "regular";
    public const string SeasonalGameMode = "pvp-season";

    public const string AvailableStatus = "available";
    public const string EmptyStatus = "empty";
    public const string LockedStatus = "locked";

    public const string ObtainSeasonalRewardAction = "ObtainSeasonalReward";

    // Official Kord Breach Season ID from database/season/active.json
    public static readonly MongoId Season1Id = new("69e232a764dfe95549003f0f");

    // Official Perk IDs from database/season/perks.json
    public static readonly MongoId StreetTaxPerkId = new("69c40cb782362c4aff041510");
    public static readonly MongoId KappaProtocolPerkId = new("69ce64fe6e199f4bbe0ab1a1");
    public static readonly MongoId ArmorShortagePerkId = new("69ce5d9296f3b267fa08f137");
    public static readonly MongoId BlackDivisionPerkId = new("69ce5e104e0a1c7ca20781c9");

    // Official Item Template IDs
    public static readonly MongoId SecureContainerKappaTpl = new("5c093ca986f7740a1867ab12");
    public static readonly MongoId RoublesTpl = new("5449016a4bdc2d6f028b456f");
    public static readonly MongoId BlackDivisionGearCrateTpl = new("6a4fa628b4831242f306e8cd");
    public static readonly MongoId IcebreakerModelTpl = new("6a4ff1e23e95f68a650fcb13");
}

/// <summary>
/// Extends ProfileCreateRequestData with the 1.1+ seasonalPerkIds field sent by the EFT client
/// when creating a character in the Kord Breach (pvp-season) slot.
/// </summary>
public sealed record SeasonalProfileCreateRequest : IRequestData
{
    [JsonPropertyName("side")]
    public string? Side { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("headId")]
    public MongoId HeadId { get; set; }

    [JsonPropertyName("voiceId")]
    public MongoId VoiceId { get; set; }

    [JsonPropertyName("sptForcePrestigeLevel")]
    public int? SptForcePrestigeLevel { get; set; }

    [JsonPropertyName("seasonalPerkIds")]
    public List<MongoId>? SeasonalPerkIds { get; set; }
}

/// <summary>
/// Sent by the EFT client inside /client/game/profile/items/moving when claiming a reward
/// from the Seasons Hub (SeasonalRewards tab).
/// </summary>
public sealed record ObtainSeasonalRewardRequest : BaseInteractionRequestData
{
    [JsonPropertyName("seasonalRewardConfigId")]
    public MongoId SeasonalRewardConfigId { get; set; }
}

/// <summary>
/// Persisted per-session state tracking which mode (pve or pvp-season) currently occupies
/// SPT's main user/profiles/{sessionId}.json slot, plus scheduled mail timestamps.
/// </summary>
public sealed class SessionModeState
{
    [JsonPropertyName("activeMode")]
    public string ActiveMode { get; set; } = KordBreachConstants.PveGameMode;

    [JsonPropertyName("hasSeasonalProfile")]
    public bool HasSeasonalProfile { get; set; }

    [JsonPropertyName("lastScheduledMailByPerk")]
    public Dictionary<string, long> LastScheduledMailByPerk { get; set; } = new();
}

/// <summary>
/// Offline-safe response for /client/leagues/state so the Leagues tab inside Seasons Hub
/// works cleanly without server errors.
/// </summary>
public sealed record LeagueStateResponse
{
    [JsonPropertyName("active")]
    public bool Active { get; set; } = true;

    [JsonPropertyName("seasonId")]
    public MongoId SeasonId { get; set; } = KordBreachConstants.Season1Id;

    [JsonPropertyName("rank")]
    public int Rank { get; set; } = 1;

    [JsonPropertyName("rating")]
    public int Rating { get; set; } = 0;

    [JsonPropertyName("position")]
    public int Position { get; set; } = 1;

    [JsonPropertyName("acknowledged")]
    public bool Acknowledged { get; set; } = true;

    [JsonPropertyName("unclaimedRewards")]
    public List<MongoId> UnclaimedRewards { get; set; } = [];
}

public sealed record LeagueLeaderboardResponse
{
    [JsonPropertyName("entries")]
    public List<object> Entries { get; set; } = [];

    [JsonPropertyName("total")]
    public int Total { get; set; } = 0;
}
