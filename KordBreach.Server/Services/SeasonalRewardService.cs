using KordBreach.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;

namespace KordBreach.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class SeasonalRewardService(
    ISptLogger<SeasonalRewardService> logger,
    SeasonTable seasonTable,
    ProfileHelper profileHelper,
    RewardHelper rewardHelper,
    MailSendService mailSendService,
    HttpResponseUtil httpResponseUtil,
    EventOutputHolder eventOutputHolder
)
{
    public ItemEventRouterResponse ObtainSeasonalReward(
        PmcData pmcData,
        ObtainSeasonalRewardRequest request,
        MongoId sessionId
    )
    {
        var output = eventOutputHolder.GetOutput(sessionId);
        var season = seasonTable.Active?.Season;
        var rewardConfig = season?.SeasonalRewards?.FirstOrDefault(r => r.Id == request.SeasonalRewardConfigId);

        if (season is null || rewardConfig is null)
        {
            logger.Error($"[KordBreach] Unknown seasonal reward id '{request.SeasonalRewardConfigId}'");
            return httpResponseUtil.AppendErrorToOutput(output, "Unknown seasonal reward");
        }

        // Verify unlock conditions (Level, Quest completion, HideoutArea)
        if (!AreConditionsMet(pmcData, rewardConfig.Conditions))
        {
            logger.Warning($"[KordBreach] Seasonal reward '{rewardConfig.Id}' conditions not yet met for session {sessionId}");
            return httpResponseUtil.AppendErrorToOutput(output, "Seasonal reward conditions not met");
        }

        var claimedMap = GetOrCreateClaimedMap(pmcData);
        if (!claimedMap.TryGetValue(season.Id, out var claimedIds))
        {
            claimedIds = [];
            claimedMap[season.Id] = claimedIds;
        }

        if (claimedIds.Contains(rewardConfig.Id))
        {
            logger.Warning($"[KordBreach] Seasonal reward '{rewardConfig.Id}' already claimed");
            return output;
        }

        claimedIds.Add(rewardConfig.Id);
        pmcData.SeasonalRewards = new DictionaryOrList<MongoId, List<MongoId>>(claimedMap, null);

        var fullProfile = profileHelper.GetFullProfile(sessionId);
        if (fullProfile is not null)
        {
            var mailItems = rewardHelper.ApplyRewards(
                rewardConfig.Rewards ?? [],
                CustomisationSource.UNLOCKED_IN_GAME,
                fullProfile,
                pmcData,
                rewardConfig.Id,
                output
            );

            if (mailItems.Count > 0)
            {
                mailSendService.SendSystemMessageToPlayer(
                    sessionId,
                    "[KORD BREACH] Seasonal milestone reward claimed!",
                    mailItems
                );
            }
        }

        if (output.ProfileChanges.TryGetValue(sessionId, out var changes))
        {
            changes.SeasonalRewards = pmcData.SeasonalRewards;
        }

        logger.Success($"[KordBreach] Session {sessionId} claimed seasonal reward '{rewardConfig.Id}'");
        return output;
    }

    private static bool AreConditionsMet(PmcData pmc, List<QuestCondition>? conditions)
    {
        if (conditions is null || conditions.Count == 0)
        {
            return true;
        }

        foreach (var cond in conditions)
        {
            switch (cond.ConditionType)
            {
                case "Level":
                {
                    var level = pmc.Info?.Level ?? 1;
                    var req = (int)(cond.Value ?? 0);
                    if (level < req)
                    {
                        return false;
                    }

                    break;
                }
                case "Quest":
                {
                    var targetId = cond.Target?.Item;
                    if (string.IsNullOrEmpty(targetId))
                    {
                        continue;
                    }

                    var quest = pmc.Quests?.FirstOrDefault(q => q.QId == targetId);
                    var requiredStatuses = cond.Status ?? [QuestStatusEnum.Success];
                    if (quest is null || !requiredStatuses.Contains(quest.Status))
                    {
                        return false;
                    }

                    break;
                }
                case "HideoutArea":
                {
                    if (cond.AreaType is null)
                    {
                        continue;
                    }

                    var area = pmc.Hideout?.Areas?.FirstOrDefault(a => a.Type == cond.AreaType.Value);
                    var reqLvl = (int)(cond.Value ?? 0);
                    if (area is null || area.Level < reqLvl)
                    {
                        return false;
                    }

                    break;
                }
            }
        }

        return true;
    }

    private static Dictionary<MongoId, List<MongoId>> GetOrCreateClaimedMap(PmcData pmc)
    {
        if (pmc.SeasonalRewards?.Dictionary is not null)
        {
            return new Dictionary<MongoId, List<MongoId>>(pmc.SeasonalRewards.Dictionary);
        }

        return new Dictionary<MongoId, List<MongoId>>();
    }
}
