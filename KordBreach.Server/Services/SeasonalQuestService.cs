using KordBreach.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Json;

namespace KordBreach.Server.Services;

/// <summary>
/// Registers the Season 1 KORD BREACH quest chain using the REAL official MongoIds
/// present in database/locales/global/*.json, database/templates/questChains.json,
/// and database/season/active.json — so all official localized titles, dialogues,
/// quest chains, and Seasons Hub seasonal reward unlocks connect natively.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SeasonalQuestService(
    ISptLogger<SeasonalQuestService> logger,
    TemplateTable templateTable,
    SeasonalProfileManager profileManager
)
{
    // Official Kord Breach quest chain IDs (from questChains.json 6a629c3863af1b7fd602191b & active.json)
    public static readonly MongoId Q01_UninvitedGuests1 = new("6a4f528221e50974ab006f6f");
    public static readonly MongoId Q02_UninvitedGuests2 = new("6a4f53f6be2cd3a87c0b708d");
    public static readonly MongoId Q03_CastTheNet = new("6a4f5a3d6bfb56d6de0b2dd8");
    public static readonly MongoId Q04_KnowYourEnemy = new("6a4f5b7a5bf30a99be02698c");
    public static readonly MongoId Q05_ReverseGear = new("6a4f5c207368e70cae00e6ec"); // Unlocks Seasonal Reward #1
    public static readonly MongoId Q06_KeyToUnderstanding = new("6a4f5eed0aba4eefcd0b1cc7");
    public static readonly MongoId Q07_WhatsInTheBag = new("6a4f5f87c72b01b42201fc68");
    public static readonly MongoId Q08_ForbiddenKnowledge = new("6a4f5fda45f72a73f3089a8a"); // Unlocks Seasonal Reward #2
    public static readonly MongoId Q09_SheepInWolfsClothing = new("6a4f602f02d214b87f065c40"); // Unlocks Seasonal Reward #4
    public static readonly MongoId Q10_FinalStretch = new("6a4f64f1ca96a0831f08433a");
    public static readonly MongoId Q11_Consequences = new("6a4f658002d214b87f065c47");
    public static readonly MongoId Q12_DesperateAssault = new("6a4f789e78d54a8494027cbf");
    public static readonly MongoId Q13_BreakTheChain = new("6a4f79d1b62a467c220e4acd");
    public static readonly MongoId Q14_DigitalPuzzle = new("6a4f7a63e41198323708563b"); // Unlocks Seasonal Reward #3
    public static readonly MongoId Q15_PriceForInformation = new("6a4f8263880234875007d5fa");
    public static readonly MongoId Q16_InTheNameOfHumanity = new("6a4f82d2c871d92f960543c6");
    public static readonly MongoId Q17_HistoricalProspects = new("6a4f82e11b7350af050b2e1c"); // Unlocks Seasonal Reward #5
    public static readonly MongoId Q18_UnansweredCalls = new("6a4f83001b7350af050b2e1f");
    public static readonly MongoId Q19_RidingTheWave = new("6a4f833633bd1e904c091ef2");
    public static readonly MongoId Q20_StayClearOfBlastZone = new("6a4f8365d46563d5d90b6ccc");

    private static readonly HashSet<MongoId> AllKordBreachQuestIds =
    [
        Q01_UninvitedGuests1, Q02_UninvitedGuests2, Q03_CastTheNet, Q04_KnowYourEnemy, Q05_ReverseGear,
        Q06_KeyToUnderstanding, Q07_WhatsInTheBag, Q08_ForbiddenKnowledge, Q09_SheepInWolfsClothing, Q10_FinalStretch,
        Q11_Consequences, Q12_DesperateAssault, Q13_BreakTheChain, Q14_DigitalPuzzle, Q15_PriceForInformation,
        Q16_InTheNameOfHumanity, Q17_HistoricalProspects, Q18_UnansweredCalls, Q19_RidingTheWave, Q20_StayClearOfBlastZone,
    ];

    public static int TotalKordBreachQuestCount => AllKordBreachQuestIds.Count;

    public static bool IsKordBreachQuest(MongoId questId) => AllKordBreachQuestIds.Contains(questId);

    // Well-known EFT item templates for handover / rewards
    private static readonly MongoId WifiCameraTpl = new("5b4391a586f7745321235ab2");
    private static readonly MongoId SecureFlashDriveTpl = new("590c621186f774138d11ea29");
    private static readonly MongoId SsdDriveTpl = new("5d1b371186f774253763a656");
    private static readonly MongoId IntelligenceFolderTpl = new("5c12613b86f7743bbe2c3f76");
    private static readonly MongoId MilitaryFlashDriveTpl = new("61bf7c024770ee5d7900d258");
    private static readonly MongoId EncryptedDriveFallbackTpl = new("5c0530ee86f774697952d952"); // Military COFDM
    private static readonly MongoId BitCoinTpl = new("59faff1d86f7746c51718c9c");

    public void RegisterSeasonalQuests()
    {
        if (!profileManager.Config.EnableSeasonalQuests)
        {
            return;
        }

        var questsDb = templateTable.Quests;
        var added = 0;

        foreach (var quest in BuildKordBreachQuestChain())
        {
            if (questsDb.TryAdd(quest.Id, quest))
            {
                added++;
            }
        }

        if (added > 0)
        {
            logger.Success($"[KordBreach] Registered {added} official-ID [KORD BREACH] seasonal quests.");
        }
    }

    private List<Quest> BuildKordBreachQuestChain()
    {
        var list = new List<Quest>
        {
            // 1. Uninvited Guests - Part 1 (Prapor, Shoreline: eliminate enemies & survive Shoreline)
            CreateQuest(
                Q01_UninvitedGuests1, Traders.PRAPOR, "5704e554d2720bac5b8b456e", QuestTypeEnum.Elimination,
                minLevel: 5, prevQuest: null,
                finishConditions:
                [
                    MakeKillCondition(Q01_UninvitedGuests1, 0, "Any", 5, ["Shoreline"]),
                    MakeSurviveCondition(Q01_UninvitedGuests1, 1, ["Shoreline"], 1),
                ],
                xp: 8500, roubles: 55000, rep: 0.03
            ),

            // 2. Uninvited Guests - Part 2 (Prapor, Woods/Streets: survive Woods & hand over Intelligence/Flash drive)
            CreateQuest(
                Q02_UninvitedGuests2, Traders.PRAPOR, "5704e3c2d2720bac5b8b4567", QuestTypeEnum.PickUp,
                minLevel: 7, prevQuest: Q01_UninvitedGuests1,
                finishConditions:
                [
                    MakeSurviveCondition(Q02_UninvitedGuests2, 0, ["Woods", "TarkovStreets"], 1),
                    MakeHandoverCondition(Q02_UninvitedGuests2, 1, SecureFlashDriveTpl, 1, fir: false),
                ],
                xp: 10000, roubles: 75000, rep: 0.03
            ),

            // 3. Cast the Net (Prapor: hand over Wi-Fi Cameras & survive Shoreline/Streets/Ground Zero)
            CreateQuest(
                Q03_CastTheNet, Traders.PRAPOR, "any", QuestTypeEnum.Exploration,
                minLevel: 10, prevQuest: Q02_UninvitedGuests2,
                finishConditions:
                [
                    MakeHandoverCondition(Q03_CastTheNet, 0, WifiCameraTpl, 3, fir: false),
                    MakeSurviveCondition(Q03_CastTheNet, 1, ["Shoreline", "TarkovStreets", "Sandbox", "Sandbox_high"], 2),
                ],
                xp: 12500, roubles: 95000, rep: 0.03
            ),

            // 4. Know Your Enemy (Prapor: eliminate PMC / Black Division operatives)
            CreateQuest(
                Q04_KnowYourEnemy, Traders.PRAPOR, "any", QuestTypeEnum.Elimination,
                minLevel: 12, prevQuest: Q03_CastTheNet,
                finishConditions:
                [
                    MakeKillCondition(Q04_KnowYourEnemy, 0, "AnyPmc", 6, null),
                ],
                xp: 15000, roubles: 120000, rep: 0.04
            ),

            // 5. Reverse Gear (Prapor -> Unlocks Seasonal Reward #1!)
            CreateQuest(
                Q05_ReverseGear, Traders.PRAPOR, "any", QuestTypeEnum.PickUp,
                minLevel: 14, prevQuest: Q04_KnowYourEnemy,
                finishConditions:
                [
                    MakeSurviveCondition(Q05_ReverseGear, 0, ["Shoreline", "TarkovStreets", "Sandbox", "Sandbox_high"], 2),
                    MakeHandoverCondition(Q05_ReverseGear, 1, SsdDriveTpl, 2, fir: false),
                ],
                xp: 18500, roubles: 150000, rep: 0.04,
                bonusItemTpl: KordBreachConstants.BlackDivisionGearCrateTpl
            ),

            // 6. Key to Understanding (Peacekeeper)
            CreateQuest(
                Q06_KeyToUnderstanding, Traders.PEACEKEEPER, "any", QuestTypeEnum.PickUp,
                minLevel: 16, prevQuest: Q05_ReverseGear,
                finishConditions:
                [
                    MakeHandoverCondition(Q06_KeyToUnderstanding, 0, IntelligenceFolderTpl, 1, fir: false),
                ],
                xp: 19000, roubles: 160000, rep: 0.03
            ),

            // 7. What's in the Bag? (Fence)
            CreateQuest(
                Q07_WhatsInTheBag, Traders.FENCE, "any", QuestTypeEnum.Elimination,
                minLevel: 18, prevQuest: Q06_KeyToUnderstanding,
                finishConditions:
                [
                    MakeKillCondition(Q07_WhatsInTheBag, 0, "Savage", 10, ["Woods", "Shoreline", "Interchange", "TarkovStreets"]),
                ],
                xp: 21000, roubles: 180000, rep: 0.05
            ),

            // 8. Forbidden Knowledge (Mechanic -> Unlocks Seasonal Reward #2!)
            CreateQuest(
                Q08_ForbiddenKnowledge, Traders.MECHANIC, "any", QuestTypeEnum.Discover,
                minLevel: 20, prevQuest: Q07_WhatsInTheBag,
                finishConditions:
                [
                    MakeHandoverCondition(Q08_ForbiddenKnowledge, 0, EncryptedDriveFallbackTpl, 1, fir: false),
                    MakeSurviveCondition(Q08_ForbiddenKnowledge, 1, ["Interchange", "TarkovStreets", "laboratory"], 1),
                ],
                xp: 24000, roubles: 210000, rep: 0.04,
                bonusItemTpl: KordBreachConstants.BlackDivisionGearCrateTpl
            ),

            // 9. Sheep in Wolf's Clothing (Ragman -> Unlocks Seasonal Reward #4 at Level 25!)
            CreateQuest(
                Q09_SheepInWolfsClothing, Traders.RAGMAN, "any", QuestTypeEnum.Elimination,
                minLevel: 22, prevQuest: Q08_ForbiddenKnowledge,
                finishConditions:
                [
                    MakeKillCondition(Q09_SheepInWolfsClothing, 0, "AnyPmc", 8, null),
                    MakeSurviveCondition(Q09_SheepInWolfsClothing, 1, ["Interchange", "TarkovStreets"], 2),
                ],
                xp: 27000, roubles: 240000, rep: 0.04
            ),

            // 10. Final Stretch (Skier)
            CreateQuest(
                Q10_FinalStretch, Traders.SKIER, "any", QuestTypeEnum.Elimination,
                minLevel: 24, prevQuest: Q09_SheepInWolfsClothing,
                finishConditions:
                [
                    MakeKillCondition(Q10_FinalStretch, 0, "Any", 12, ["Woods", "Shoreline", "Lighthouse", "TarkovStreets"]),
                ],
                xp: 29000, roubles: 260000, rep: 0.04
            ),

            // 11. Consequences of Our Decisions (Fence)
            CreateQuest(
                Q11_Consequences, Traders.FENCE, "any", QuestTypeEnum.Exploration,
                minLevel: 25, prevQuest: Q10_FinalStretch,
                finishConditions:
                [
                    MakeSurviveCondition(Q11_Consequences, 0, ["bigmap", "RezervBase", "Lighthouse"], 2),
                ],
                xp: 31000, roubles: 280000, rep: 0.05
            ),

            // 12. Desperate Assault (Prapor)
            CreateQuest(
                Q12_DesperateAssault, Traders.PRAPOR, "any", QuestTypeEnum.Elimination,
                minLevel: 26, prevQuest: Q11_Consequences,
                finishConditions:
                [
                    MakeKillCondition(Q12_DesperateAssault, 0, "AnyPmc", 10, null),
                ],
                xp: 34000, roubles: 300000, rep: 0.04
            ),

            // 13. Break the Chain (Mechanic)
            CreateQuest(
                Q13_BreakTheChain, Traders.MECHANIC, "any", QuestTypeEnum.PickUp,
                minLevel: 27, prevQuest: Q12_DesperateAssault,
                finishConditions:
                [
                    MakeHandoverCondition(Q13_BreakTheChain, 0, SsdDriveTpl, 3, fir: false),
                    MakeHandoverCondition(Q13_BreakTheChain, 1, IntelligenceFolderTpl, 2, fir: false),
                ],
                xp: 36000, roubles: 320000, rep: 0.04
            ),

            // 14. Digital Puzzle (Mechanic -> Unlocks Seasonal Reward #3 at Level 30!)
            CreateQuest(
                Q14_DigitalPuzzle, Traders.MECHANIC, "any", QuestTypeEnum.Discover,
                minLevel: 28, prevQuest: Q13_BreakTheChain,
                finishConditions:
                [
                    MakeHandoverCondition(Q14_DigitalPuzzle, 0, EncryptedDriveFallbackTpl, 2, fir: false),
                    MakeSurviveCondition(Q14_DigitalPuzzle, 1, ["laboratory", "TarkovStreets", "Lighthouse"], 2),
                ],
                xp: 42000, roubles: 380000, rep: 0.05,
                bonusItemTpl: KordBreachConstants.BlackDivisionGearCrateTpl
            ),

            // 15. Price for Information (Fence)
            CreateQuest(
                Q15_PriceForInformation, Traders.FENCE, "any", QuestTypeEnum.Merchant,
                minLevel: 29, prevQuest: Q14_DigitalPuzzle,
                finishConditions:
                [
                    MakeHandoverCondition(Q15_PriceForInformation, 0, BitCoinTpl, 1, fir: false),
                ],
                xp: 40000, roubles: 400000, rep: 0.05
            ),

            // 16. In the Name of Humanity... (Therapist)
            CreateQuest(
                Q16_InTheNameOfHumanity, Traders.THERAPIST, "any", QuestTypeEnum.Exploration,
                minLevel: 29, prevQuest: Q15_PriceForInformation,
                finishConditions:
                [
                    MakeSurviveCondition(Q16_InTheNameOfHumanity, 0, ["Shoreline", "Woods", "TarkovStreets", "laboratory"], 3),
                ],
                xp: 44000, roubles: 420000, rep: 0.05
            ),

            // 17. Historical Prospects (Peacekeeper -> Unlocks Seasonal Reward #5 at Level 30!)
            CreateQuest(
                Q17_HistoricalProspects, Traders.PEACEKEEPER, "any", QuestTypeEnum.Elimination,
                minLevel: 30, prevQuest: Q16_InTheNameOfHumanity,
                finishConditions:
                [
                    MakeKillCondition(Q17_HistoricalProspects, 0, "AnyPmc", 12, null),
                    MakeSurviveCondition(Q17_HistoricalProspects, 1, ["Lighthouse", "TarkovStreets", "laboratory"], 2),
                ],
                xp: 50000, roubles: 500000, rep: 0.06,
                bonusItemTpl: KordBreachConstants.BlackDivisionGearCrateTpl
            ),

            // 18. Unanswered Calls (Mechanic)
            CreateQuest(
                Q18_UnansweredCalls, Traders.MECHANIC, "any", QuestTypeEnum.Exploration,
                minLevel: 30, prevQuest: Q17_HistoricalProspects,
                finishConditions:
                [
                    MakeSurviveCondition(Q18_UnansweredCalls, 0, ["RezervBase", "Lighthouse", "laboratory"], 2),
                ],
                xp: 52000, roubles: 520000, rep: 0.05
            ),

            // 19. Riding the Wave (Jaeger)
            CreateQuest(
                Q19_RidingTheWave, Traders.JAEGER, "any", QuestTypeEnum.Elimination,
                minLevel: 30, prevQuest: Q18_UnansweredCalls,
                finishConditions:
                [
                    MakeKillCondition(Q19_RidingTheWave, 0, "Any", 20, null),
                ],
                xp: 56000, roubles: 550000, rep: 0.05
            ),

            // 20. Stay Clear of Blast Zone (Prapor — Season Finale!)
            CreateQuest(
                Q20_StayClearOfBlastZone, Traders.PRAPOR, "any", QuestTypeEnum.Completion,
                minLevel: 30, prevQuest: Q19_RidingTheWave,
                finishConditions:
                [
                    MakeKillCondition(Q20_StayClearOfBlastZone, 0, "AnyPmc", 15, null),
                    MakeSurviveCondition(Q20_StayClearOfBlastZone, 1, ["TarkovStreets", "laboratory", "Lighthouse"], 3),
                ],
                xp: 75000, roubles: 1000000, rep: 0.10,
                bonusItemTpl: KordBreachConstants.IcebreakerModelTpl
            ),
        };

        return list;
    }

    private Quest CreateQuest(
        MongoId id,
        MongoId traderId,
        string location,
        QuestTypeEnum questType,
        int minLevel,
        MongoId? prevQuest,
        List<QuestCondition> finishConditions,
        int xp,
        int roubles,
        double rep,
        MongoId? bonusItemTpl = null
    )
    {
        var startConditions = new List<QuestCondition>
        {
            new()
            {
                Id = DeterministicMongoId(id, "lvl"),
                Index = 0,
                DynamicLocale = false,
                ConditionType = "Level",
                CompareMethod = ">=",
                Value = minLevel,
                ParentId = string.Empty,
                GlobalQuestCounterId = string.Empty,
                VisibilityConditions = [],
            },
        };

        if (prevQuest.HasValue)
        {
            startConditions.Add(
                new QuestCondition
                {
                    Id = DeterministicMongoId(id, "prev"),
                    Index = 1,
                    DynamicLocale = false,
                    ConditionType = "Quest",
                    Target = new ListOrT<string>(null, prevQuest.Value.ToString()),
                    Status = [QuestStatusEnum.Success],
                    AvailableAfter = 0,
                    Dispersion = 0,
                    ParentId = string.Empty,
                    GlobalQuestCounterId = string.Empty,
                    VisibilityConditions = [],
                }
            );
        }

        var roubleItemId = DeterministicMongoId(id, "rub");
        var successRewards = new List<Reward>
        {
            new()
            {
                Id = DeterministicMongoId(id, "rxp"),
                Index = 0,
                Type = RewardType.Experience,
                Value = xp,
                Unknown = false,
            },
            new()
            {
                Id = DeterministicMongoId(id, "rrub"),
                Index = 1,
                Type = RewardType.Item,
                Target = roubleItemId.ToString(),
                Value = roubles,
                FindInRaid = true,
                Unknown = false,
                Items =
                [
                    new Item
                    {
                        Id = roubleItemId,
                        Template = KordBreachConstants.RoublesTpl,
                        Upd = new Upd { StackObjectsCount = roubles, SpawnedInSession = true },
                    },
                ],
            },
            new()
            {
                Id = DeterministicMongoId(id, "rrep"),
                Index = 2,
                Type = RewardType.TraderStanding,
                Target = traderId.ToString(),
                Value = rep,
                Unknown = false,
            },
        };

        if (bonusItemTpl.HasValue && templateTable.Items.ContainsKey(bonusItemTpl.Value))
        {
            var bonusItemId = DeterministicMongoId(id, "bns");
            successRewards.Add(
                new Reward
                {
                    Id = DeterministicMongoId(id, "rbns"),
                    Index = 3,
                    Type = RewardType.Item,
                    Target = bonusItemId.ToString(),
                    Value = 1,
                    FindInRaid = true,
                    Unknown = false,
                    Items =
                    [
                        new Item
                        {
                            Id = bonusItemId,
                            Template = bonusItemTpl.Value,
                            Upd = new Upd { StackObjectsCount = 1, SpawnedInSession = true },
                        },
                    ],
                }
            );
        }

        return new Quest
        {
            Id = id,
            CanShowNotificationsInGame = true,
            Conditions = new QuestConditionTypes
            {
                AvailableForStart = startConditions,
                AvailableForFinish = finishConditions,
                Fail = [],
            },
            Name = $"{id} name",
            Description = $"{id} description",
            Note = $"{id} note",
            FailMessageText = $"{id} failMessageText",
            StartedMessageText = $"{id} startedMessageText",
            SuccessMessageText = $"{id} successMessageText",
            AcceptPlayerMessage = $"{id} acceptPlayerMessage",
            DeclinePlayerMessage = $"{id} declinePlayerMessage",
            CompletePlayerMessage = $"{id} completePlayerMessage",
            ChangeQuestMessageText = $"{id} changeQuestMessageText",
            AcceptanceAndFinishingSource = "eft",
            ProgressSource = "eft",
            TraderId = traderId,
            Location = location,
            Image = "/files/quest/icon/596b455186f77457cb50eccb.jpg",
            Type = questType,
            IsKey = false,
            Restartable = false,
            InstantComplete = false,
            SecretQuest = false,
            Status = QuestStatusEnum.Locked,
            Side = "Pmc",
            RankingModes = [],
            GameModes = [KordBreachConstants.SeasonalGameMode],
            ArenaLocations = [],
            Rewards = new Dictionary<string, List<Reward>>
            {
                ["Started"] = [],
                ["Success"] = successRewards,
                ["Fail"] = [],
            },
        };
    }

    private static QuestCondition MakeKillCondition(MongoId questId, int index, string target, int count, List<string>? locations)
    {
        var subConditions = new List<QuestConditionCounterCondition>
        {
            new()
            {
                Id = DeterministicMongoId(questId, $"k{index}a"),
                ConditionType = "Kills",
                CompareMethod = ">=",
                Target = new ListOrT<string>(null, target),
                Value = 1,
                DynamicLocale = false,
            },
        };

        if (locations is not null && locations.Count > 0)
        {
            subConditions.Add(
                new QuestConditionCounterCondition
                {
                    Id = DeterministicMongoId(questId, $"k{index}b"),
                    ConditionType = "Location",
                    Target = new ListOrT<string>(locations, null),
                    DynamicLocale = false,
                }
            );
        }

        return new QuestCondition
        {
            Id = DeterministicMongoId(questId, $"fc{index}"),
            Index = index,
            DynamicLocale = false,
            ConditionType = "CounterCreator",
            Type = "Elimination",
            Value = count,
            CompleteInSeconds = 0,
            DoNotResetIfCounterCompleted = false,
            OneSessionOnly = false,
            IsNecessary = false,
            IsResetOnConditionFailed = false,
            ParentId = string.Empty,
            GlobalQuestCounterId = string.Empty,
            VisibilityConditions = [],
            Counter = new QuestConditionCounter
            {
                Id = DeterministicMongoId(questId, $"ct{index}"),
                Conditions = subConditions,
            },
        };
    }

    private static QuestCondition MakeSurviveCondition(MongoId questId, int index, List<string> locations, int count)
    {
        return new QuestCondition
        {
            Id = DeterministicMongoId(questId, $"fc{index}"),
            Index = index,
            DynamicLocale = false,
            ConditionType = "CounterCreator",
            Type = "Completion",
            Value = count,
            CompleteInSeconds = 0,
            DoNotResetIfCounterCompleted = false,
            OneSessionOnly = false,
            IsNecessary = false,
            IsResetOnConditionFailed = false,
            ParentId = string.Empty,
            GlobalQuestCounterId = string.Empty,
            VisibilityConditions = [],
            Counter = new QuestConditionCounter
            {
                Id = DeterministicMongoId(questId, $"ct{index}"),
                Conditions =
                [
                    new QuestConditionCounterCondition
                    {
                        Id = DeterministicMongoId(questId, $"s{index}a"),
                        ConditionType = "Location",
                        Target = new ListOrT<string>(locations, null),
                        DynamicLocale = false,
                    },
                    new QuestConditionCounterCondition
                    {
                        Id = DeterministicMongoId(questId, $"s{index}b"),
                        ConditionType = "ExitStatus",
                        Status = ["Survived"],
                        DynamicLocale = false,
                    },
                ],
            },
        };
    }

    private static QuestCondition MakeHandoverCondition(MongoId questId, int index, MongoId itemTpl, int count, bool fir)
    {
        return new QuestCondition
        {
            Id = DeterministicMongoId(questId, $"fc{index}"),
            Index = index,
            DynamicLocale = false,
            ConditionType = "HandoverItem",
            Target = new ListOrT<string>([itemTpl.ToString()], null),
            Value = count,
            OnlyFoundInRaid = fir,
            MinDurability = 0,
            MaxDurability = 100,
            DogtagLevel = 0,
            IsEncoded = false,
            ParentId = string.Empty,
            GlobalQuestCounterId = string.Empty,
            VisibilityConditions = [],
        };
    }

    private static MongoId DeterministicMongoId(MongoId seed, string tag)
    {
        var bytes = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes($"kb:{seed}:{tag}"));
        return new MongoId(Convert.ToHexStringLower(bytes)[..24]);
    }
}
