using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Path = System.IO.Path;
using KordBreach.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Items;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Cloners;

namespace KordBreach.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class SeasonalProfileManager(
    ISptLogger<SeasonalProfileManager> logger,
    SaveServer saveServer,
    ProfileHelper profileHelper,
    ItemHelper itemHelper,
    GameController gameController,
    JsonUtil jsonUtil,
    ICloner cloner
)
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new() { WriteIndented = true };

    private readonly ConcurrentDictionary<MongoId, SessionModeState> _states = new();
    private readonly ConcurrentDictionary<MongoId, SemaphoreSlim> _sessionLocks = new();

    private string _modRootDir = string.Empty;
    private string _profilesDir = string.Empty;
    private string _stateDir = string.Empty;

    public KordBreachConfig Config { get; private set; } = new();

    public void Initialize()
    {
        _modRootDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;
        _profilesDir = Path.Combine(_modRootDir, "data", "profiles");
        _stateDir = Path.Combine(_modRootDir, "data", "state");

        Directory.CreateDirectory(_profilesDir);
        Directory.CreateDirectory(_stateDir);

        LoadConfig();
        BootstrapExistingProfiles();
    }

    private void LoadConfig()
    {
        var configPath = Path.Combine(_modRootDir, "config.json");
        try
        {
            if (File.Exists(configPath))
            {
                var raw = File.ReadAllText(configPath);
                Config = JsonSerializer.Deserialize<KordBreachConfig>(raw) ?? new KordBreachConfig();
            }
            else
            {
                Config = new KordBreachConfig();
                File.WriteAllText(configPath, JsonSerializer.Serialize(Config, PrettyJsonOptions));
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[KordBreach] Failed reading config.json, using defaults: {ex.Message}");
            Config = new KordBreachConfig();
        }
    }

    private void BootstrapExistingProfiles()
    {
        foreach (var (sessionId, profile) in saveServer.GetProfiles())
        {
            var state = GetOrLoadState(sessionId);

            // Always ensure we have a backup copy of whichever mode is currently in SaveServer
            var currentPath = GetModeProfilePath(sessionId, state.ActiveMode);
            if (!File.Exists(currentPath) && profile.ProfileInfo?.IsWiped != true && profile.CharacterData?.PmcData?.Info?.Nickname is not null)
            {
                SaveModeProfileToDisk(sessionId, state.ActiveMode, profile);
                if (state.ActiveMode == KordBreachConstants.SeasonalGameMode)
                {
                    state.HasSeasonalProfile = true;
                    SaveState(sessionId, state);
                }
            }

            if (File.Exists(GetModeProfilePath(sessionId, KordBreachConstants.SeasonalGameMode)))
            {
                state.HasSeasonalProfile = true;
                SaveState(sessionId, state);
            }
        }
    }

    public SessionModeState GetOrLoadState(MongoId sessionId)
    {
        return _states.GetOrAdd(
            sessionId,
            id =>
            {
                var statePath = GetStatePath(id);
                if (File.Exists(statePath))
                {
                    try
                    {
                        var loaded = JsonSerializer.Deserialize<SessionModeState>(File.ReadAllText(statePath));
                        if (loaded is not null)
                        {
                            if (loaded.ActiveMode is not (KordBreachConstants.PveGameMode or KordBreachConstants.SeasonalGameMode))
                            {
                                loaded.ActiveMode = KordBreachConstants.PveGameMode;
                            }

                            return loaded;
                        }
                    }
                    catch (Exception ex)
                    {
                        logger.Warning($"[KordBreach] Could not read state for {id}: {ex.Message}");
                    }
                }

                return new SessionModeState { ActiveMode = KordBreachConstants.PveGameMode };
            }
        );
    }

    public void SaveState(MongoId sessionId, SessionModeState state)
    {
        _states[sessionId] = state;
        var statePath = GetStatePath(sessionId);
        File.WriteAllText(statePath, JsonSerializer.Serialize(state, PrettyJsonOptions));
    }

    public string GetActiveMode(MongoId sessionId)
    {
        return GetOrLoadState(sessionId).ActiveMode;
    }

    public bool IsSeasonalMode(MongoId sessionId)
    {
        return Config.EnableSeasonalMode
            && string.Equals(GetActiveMode(sessionId), KordBreachConstants.SeasonalGameMode, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<string> SwitchModeAsync(MongoId sessionId, string? requestedMode, CancellationToken cancellationToken = default)
    {
        var targetMode = NormalizeMode(requestedMode);
        if (!Config.EnableSeasonalMode)
        {
            return KordBreachConstants.PveGameMode;
        }

        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var state = GetOrLoadState(sessionId);
            var currentMode = state.ActiveMode;

            if (string.Equals(currentMode, targetMode, StringComparison.OrdinalIgnoreCase))
            {
                return targetMode;
            }

            if (!saveServer.ProfileExists(sessionId))
            {
                logger.Warning($"[KordBreach] SwitchMode requested for unknown session {sessionId}");
                return KordBreachConstants.PveGameMode;
            }

            var currentProfile = saveServer.GetProfile(sessionId);

            // 1. Persist the profile we are leaving so it is 100% safe on disk
            if (currentProfile.ProfileInfo?.IsWiped != true && currentProfile.CharacterData?.PmcData?.Info?.Nickname is not null)
            {
                SaveModeProfileToDisk(sessionId, currentMode, currentProfile);
                if (currentMode == KordBreachConstants.SeasonalGameMode)
                {
                    state.HasSeasonalProfile = true;
                }
            }

            // 2. Load or synthesize the target mode's profile
            SptProfile? targetProfile = await LoadModeProfileFromDiskAsync(sessionId, targetMode, cancellationToken);
            if (targetProfile is null)
            {
                if (targetMode == KordBreachConstants.SeasonalGameMode)
                {
                    // Empty shell triggers EFT's native Kord Breach character creation + perk selection screen
                    targetProfile = CreateEmptySeasonalShell(currentProfile);
                    state.HasSeasonalProfile = false;
                }
                else
                {
                    // Fallback if PvE copy wasn't saved yet: never lose the current profile
                    targetProfile = currentProfile;
                }
            }

            // 3. Swap inside SaveServer
            saveServer.DeleteProfileById(sessionId);
            saveServer.AddProfile(targetProfile);

            state.ActiveMode = targetMode;
            SaveState(sessionId, state);

            // Persist the swapped active profile to SPT's main profile file so server restarts stay consistent
            await saveServer.SaveProfileAsync(sessionId, cancellationToken);

            if (Config.VerboseLogging)
            {
                logger.Success($"[KordBreach] Switched session {sessionId} from '{currentMode}' -> '{targetMode}' (wiped={targetProfile.ProfileInfo?.IsWiped})");
            }

            return targetMode;
        }
        finally
        {
            sessionLock.Release();
        }
    }

    public async Task OnSeasonalProfileCreatedAsync(MongoId sessionId, CancellationToken cancellationToken = default)
    {
        var sessionLock = _sessionLocks.GetOrAdd(sessionId, _ => new SemaphoreSlim(1, 1));
        await sessionLock.WaitAsync(cancellationToken);
        try
        {
            var state = GetOrLoadState(sessionId);
            if (state.ActiveMode != KordBreachConstants.SeasonalGameMode)
            {
                return;
            }

            if (saveServer.ProfileExists(sessionId))
            {
                var profile = saveServer.GetProfile(sessionId);
                SaveModeProfileToDisk(sessionId, KordBreachConstants.SeasonalGameMode, profile);
                state.HasSeasonalProfile = true;
                SaveState(sessionId, state);
                await saveServer.SaveProfileAsync(sessionId, cancellationToken);
            }
        }
        finally
        {
            sessionLock.Release();
        }
    }

    public void SyncActiveProfileSnapshot(MongoId sessionId)
    {
        if (!saveServer.ProfileExists(sessionId))
        {
            return;
        }

        var state = GetOrLoadState(sessionId);
        var profile = saveServer.GetProfile(sessionId);
        if (profile.ProfileInfo?.IsWiped != true && profile.CharacterData?.PmcData?.Info?.Nickname is not null)
        {
            SaveModeProfileToDisk(sessionId, state.ActiveMode, profile);
        }
    }

    public async Task<Dictionary<string, CharacterSelectionProfileData>> BuildCharacterSelectionProfilesAsync(
        MongoId sessionId,
        CancellationToken cancellationToken = default
    )
    {
        var state = GetOrLoadState(sessionId);

        SptProfile? pveProfile;
        SptProfile? seasonalProfile;

        if (state.ActiveMode == KordBreachConstants.SeasonalGameMode)
        {
            seasonalProfile = saveServer.ProfileExists(sessionId) ? saveServer.GetProfile(sessionId) : null;
            pveProfile = await LoadModeProfileFromDiskAsync(sessionId, KordBreachConstants.PveGameMode, cancellationToken);
        }
        else
        {
            pveProfile = saveServer.ProfileExists(sessionId) ? saveServer.GetProfile(sessionId) : null;
            seasonalProfile = await LoadModeProfileFromDiskAsync(sessionId, KordBreachConstants.SeasonalGameMode, cancellationToken);
        }

        var pveSlot = BuildSlotData(pveProfile, isSeasonal: false);
        var seasonalSlot = Config.EnableSeasonalMode
            ? BuildSlotData(seasonalProfile, isSeasonal: true)
            : new CharacterSelectionProfileData { Status = KordBreachConstants.LockedStatus };

        return new Dictionary<string, CharacterSelectionProfileData>
        {
            [KordBreachConstants.RegularGameMode] = new CharacterSelectionProfileData { Status = KordBreachConstants.LockedStatus },
            [KordBreachConstants.PveGameMode] = pveSlot,
            [KordBreachConstants.SeasonalGameMode] = seasonalSlot,
        };
    }

    private CharacterSelectionProfileData BuildSlotData(SptProfile? profile, bool isSeasonal)
    {
        var pmc = profile?.CharacterData?.PmcData;
        var hasCharacter = profile is not null
            && profile.ProfileInfo?.IsWiped != true
            && pmc?.Info?.Nickname is not null;

        if (!hasCharacter || pmc is null || profile is null)
        {
            return new CharacterSelectionProfileData
            {
                Status = KordBreachConstants.EmptyStatus,
                SeasonalInfo = isSeasonal ? BuildSeasonalInfo(null) : null,
            };
        }

        var info = pmc.Info!;
        var customisation = pmc.Customization;

        var bpProgress = pmc.BattlePassProgress?.Select(bp => new BattlePassProgress
        {
            BattlePassId = bp.BattlePassId,
            Completed = bp.Completed ?? 0,
            Total = bp.Total ?? 0,
        }).ToList() ?? [];

        return new CharacterSelectionProfileData
        {
            Uid = pmc.Id,
            Aid = profile.ProfileInfo?.Aid,
            Nickname = info.Nickname,
            LowerNickname = info.LowerNickname ?? info.Nickname?.ToLowerInvariant(),
            NicknamePref = string.Empty,
            Side = info.Side,
            Level = info.Level,
            PrestigeLevel = info.PrestigeLevel ?? 0,
            PrestigeGameMode = info.PrestigeGameMode ?? PrestigeGameModes.Regular,
            GameVersion = info.GameVersion,
            MemberCategory = info.MemberCategory,
            AccountType = 0,
            Status = KordBreachConstants.AvailableStatus,
            SeasonalInfo = isSeasonal ? BuildSeasonalInfo(pmc) : null,
            BattlePassProgress = bpProgress,
            PlayerVisualRepresentation = new PlayerVisualRepresentation
            {
                Info = new VisualInfo
                {
                    Side = info.Side,
                    Level = info.Level,
                    Nickname = info.Nickname,
                    MemberCategory = info.MemberCategory,
                    SelectedMemberCategory = info.SelectedMemberCategory,
                    PrestigeLevel = info.PrestigeLevel,
                    PrestigeGameMode = info.PrestigeGameMode ?? PrestigeGameModes.Regular,
                    GameVersion = info.GameVersion,
                },
                Customization = new SPTarkov.Server.Core.Models.Eft.Match.Customization
                {
                    Head = customisation?.Head,
                    Body = customisation?.Body,
                    Feet = customisation?.Feet,
                    Hands = customisation?.Hands,
                    DogTag = customisation?.DogTag,
                    Voice = customisation?.Voice,
                },
                Equipment = GetWornEquipment(pmc),
            },
            UnlockedTraders = [],
            UnlockedRules = [],
            UnlockedTraderDialogues = [],
            UnlockedProductionRecipe = [],
        };
    }

    private CharacterSelectionSeasonalInfo BuildSeasonalInfo(PmcData? pmc)
    {
        var activeSeason = gameController.GetActiveSeason().Season;
        var seasonId = activeSeason?.Id ?? KordBreachConstants.Season1Id;
        var endTs = activeSeason?.EndTs ?? DateTimeOffset.UtcNow.AddDays(180).ToUnixTimeSeconds();

        var bpRewards = pmc?.BattlePassProgress?.Select(bp => new BattlePassProgress
        {
            BattlePassId = bp.BattlePassId,
            Completed = bp.Completed ?? 0,
            Total = bp.Total ?? 0,
        }).ToList() ?? [];

        var (kd, survived) = ComputePmcStats(pmc);

        return new CharacterSelectionSeasonalInfo
        {
            SeasonNameLocalizationKey = $"{seasonId} name",
            SeasonEndAt = DateTimeOffset.FromUnixTimeSeconds(endTs).ToString("O"),
            KdPmc = kd,
            RaidsSurvivedPmc = survived,
            SelectedSeasonalPerkIds = pmc?.SeasonalPerks ?? [],
            BattlePassRewards = bpRewards,
            Achievements = new CharacterSelectionAchievements
            {
                CompletedAchievementIds = pmc?.Achievements?.Keys.ToList() ?? [],
            },
            StoryChapters = new CharacterSelectionStoryChapters
            {
                Completed = pmc?.Quests?.Count(q => q.Status == QuestStatusEnum.Success && SeasonalQuestService.IsKordBreachQuest(q.QId)) ?? 0,
                Total = SeasonalQuestService.TotalKordBreachQuestCount,
            },
        };
    }

    private static (double Kd, int Survived) ComputePmcStats(PmcData? pmc)
    {
        var counters = pmc?.Stats?.Eft?.OverallCounters?.Items;
        if (counters is null || counters.Count == 0)
        {
            return (0d, 0);
        }

        long kills = 0;
        long deaths = 0;
        long survived = 0;

        foreach (var item in counters)
        {
            var keys = item.Key;
            if (keys is null || keys.Count == 0)
            {
                continue;
            }

            if (keys.Count == 1 && keys.Contains("Kills"))
            {
                kills = item.Value ?? 0;
            }
            else if (keys.Count == 1 && keys.Contains("Deaths"))
            {
                deaths = item.Value ?? 0;
            }
            else if (keys.Contains("Sessions") && keys.Contains("Pmc") && keys.Contains("Survived"))
            {
                survived = item.Value ?? 0;
            }
        }

        var kd = deaths > 0 ? Math.Round((double)kills / deaths, 2) : kills;
        return (kd, (int)survived);
    }

    private Equipment? GetWornEquipment(PmcData pmc)
    {
        var equipmentId = pmc.Inventory?.Equipment;
        var items = pmc.Inventory?.Items;
        if (equipmentId is null || items is null)
        {
            return null;
        }

        var root = items.FirstOrDefault(item => item.Id == equipmentId);
        if (root is null)
        {
            return null;
        }

        var worn = itemHelper.FindAndReturnChildrenByAssort(equipmentId.Value, items.CreateParentIdLookupCache(out _));
        if (worn.All(item => item.Id != root.Id))
        {
            worn.Insert(0, root);
        }

        return new Equipment { Id = equipmentId, Items = worn };
    }

    private SptProfile CreateEmptySeasonalShell(SptProfile baseAccount)
    {
        var infoClone = cloner.Clone(baseAccount.ProfileInfo)!;
        infoClone.IsWiped = true;

        return new SptProfile
        {
            ProfileInfo = infoClone,
            CharacterData = new Characters { PmcData = new PmcData(), ScavData = new PmcData() },
            UserBuildData = new UserBuilds(),
            DialogueRecords = new Dictionary<MongoId, Dialogue>(),
            SptData = profileHelper.GetDefaultSptDataObject(),
            InraidData = new Inraid(),
            InsuranceList = [],
            BtrDeliveryList = [],
            TraderPurchases = [],
            FriendProfileIds = [],
            CustomisationUnlocks = [],
        };
    }

    private static string NormalizeMode(string? requestedMode)
    {
        if (string.Equals(requestedMode, KordBreachConstants.SeasonalGameMode, StringComparison.OrdinalIgnoreCase))
        {
            return KordBreachConstants.SeasonalGameMode;
        }

        return KordBreachConstants.PveGameMode;
    }

    private void SaveModeProfileToDisk(MongoId sessionId, string mode, SptProfile profile)
    {
        var path = GetModeProfilePath(sessionId, mode);
        var json = jsonUtil.Serialize(profile, true);
        if (json is not null)
        {
            File.WriteAllText(path, json);
        }
    }

    private async Task<SptProfile?> LoadModeProfileFromDiskAsync(
        MongoId sessionId,
        string mode,
        CancellationToken cancellationToken
    )
    {
        var path = GetModeProfilePath(sessionId, mode);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return await jsonUtil.DeserializeFromFileAsync<SptProfile>(path, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.Error($"[KordBreach] Failed to deserialize {mode} profile at {path}: {ex.Message}");
            return null;
        }
    }

    private string GetModeProfilePath(MongoId sessionId, string mode) => Path.Combine(_profilesDir, $"{sessionId}.{mode}.json");

    private string GetStatePath(MongoId sessionId) => Path.Combine(_stateDir, $"{sessionId}.state.json");
}
