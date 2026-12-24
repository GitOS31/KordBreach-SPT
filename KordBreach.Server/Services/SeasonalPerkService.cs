using KordBreach.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Seasons;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Commerce;
using SPTarkov.Server.Core.Utils;

namespace KordBreach.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class SeasonalPerkService(
    ISptLogger<SeasonalPerkService> logger,
    SeasonTable seasonTable,
    TemplateTable templateTable,
    SaveServer saveServer,
    MailSendService mailSendService,
    TimeUtil timeUtil,
    SeasonalProfileManager profileManager
)
{
    public List<SeasonalPerk> GetActivePerks(PmcData? pmc)
    {
        if (pmc?.SeasonalPerks is null || pmc.SeasonalPerks.Count == 0)
        {
            return [];
        }

        var perkLookup = BuildPerkLookup();
        var active = new List<SeasonalPerk>();
        foreach (var id in pmc.SeasonalPerks)
        {
            if (perkLookup.TryGetValue(id, out var perk))
            {
                active.Add(perk);
            }
        }

        return active;
    }

    public bool HasEffect(PmcData? pmc, string effectId)
    {
        if (!profileManager.Config.EnableServerPerkEffects || pmc is null)
        {
            return false;
        }

        return GetActivePerks(pmc)
            .SelectMany(p => p.Effects)
            .Any(e => string.Equals(e.EffectId, effectId, StringComparison.OrdinalIgnoreCase));
    }

    public double GetCombinedMultiplier(PmcData? pmc, string effectId)
    {
        if (!profileManager.Config.EnableServerPerkEffects || pmc is null)
        {
            return 1.0;
        }

        double result = 1.0;
        foreach (var effect in GetActivePerks(pmc).SelectMany(p => p.Effects))
        {
            if (string.Equals(effect.EffectId, effectId, StringComparison.OrdinalIgnoreCase) && effect.Multiplicator.HasValue)
            {
                result *= effect.Multiplicator.Value;
            }
        }

        return result;
    }

    public double GetTraderBuyPriceMultiplier(PmcData? pmc, MongoId traderId)
    {
        if (!profileManager.Config.EnableServerPerkEffects || pmc is null)
        {
            return 1.0;
        }

        double result = 1.0;
        foreach (var effect in GetActivePerks(pmc).SelectMany(p => p.Effects))
        {
            if (!string.Equals(effect.EffectId, "trader_prices_by_trader_multiplicator", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(effect.TradeAction, "buy", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (effect.TraderIds is not null && effect.TraderIds.Contains(traderId) && effect.Multiplicator.HasValue)
            {
                result *= effect.Multiplicator.Value;
            }
        }

        return result;
    }

    /// <summary>
    /// Validates and applies Kord Breach common + selected personal perks to a newly created seasonal PMC.
    /// </summary>
    public void ApplyPerksOnProfileCreate(MongoId sessionId, PmcData pmc, List<MongoId>? requestedPersonalPerkIds)
    {
        var commonPerks = seasonTable.Perks?.Common ?? [];
        var personalPerks = seasonTable.Perks?.Personal ?? [];
        var personalById = personalPerks.ToDictionary(p => p.Id);

        var validatedPersonal = new List<SeasonalPerk>();
        var selectedSet = new HashSet<MongoId>();

        foreach (var rawId in requestedPersonalPerkIds ?? [])
        {
            if (!personalById.TryGetValue(rawId, out var perk))
            {
                logger.Warning($"[KordBreach] Ignoring unknown personal perk id '{rawId}'");
                continue;
            }

            if (selectedSet.Contains(rawId))
            {
                continue;
            }

            var hasConflict = perk.MutuallyExclusiveSeasonalPerkIds.Any(conflictId => selectedSet.Contains(conflictId));
            if (hasConflict)
            {
                logger.Warning($"[KordBreach] Skipping mutually exclusive perk '{rawId}'");
                continue;
            }

            selectedSet.Add(rawId);
            validatedPersonal.Add(perk);
        }

        if (profileManager.Config.EnforcePerkPointBalance && validatedPersonal.Count > 0)
        {
            var pointSum = validatedPersonal.Sum(p => p.Points ?? 0) + profileManager.Config.ExtraModifierPoints;
            if (pointSum < 0)
            {
                logger.Warning($"[KordBreach] Selected perks had negative point balance ({pointSum}); keeping client selection but logging warning.");
            }
        }

        // Always attach all Kord Breach common modifiers + validated personal perks
        var finalIds = new List<MongoId>();
        foreach (var c in commonPerks)
        {
            finalIds.Add(c.Id);
        }

        foreach (var p in validatedPersonal)
        {
            if (!finalIds.Contains(p.Id))
            {
                finalIds.Add(p.Id);
            }
        }

        pmc.SeasonalPerks = finalIds;
        pmc.SeasonalPerkEffectParameters ??= new SeasonalPerkEffectParameters();
        pmc.SeasonalRewards ??= new(new Dictionary<MongoId, List<MongoId>>(), null);

        var allActivePerks = commonPerks.Concat(validatedPersonal).ToList();

        // 1. Populate Allergy target items so the EFT client's AllergyPerkEffect works out of the box
        ApplyAllergyParameters(pmc, allActivePerks);

        // 2. Apply skill_level_preset (e.g., Crafting Lvl 51 from common perk, Sniper 25, Strength/Endurance 15, All Skills 25)
        ApplySkillLevelPresets(pmc, allActivePerks);

        // 3. Deliver immediate scheduled_mail perks (e.g., Kappa Protocol -> Secure Container Kappa)
        DeliverInitialScheduledMails(sessionId, allActivePerks);

        if (profileManager.Config.VerboseLogging)
        {
            logger.Success(
                $"[KordBreach] Applied {commonPerks.Count} common + {validatedPersonal.Count} personal perks to seasonal PMC '{pmc.Info?.Nickname}'"
            );
        }
    }

    private void ApplyAllergyParameters(PmcData pmc, List<SeasonalPerk> activePerks)
    {
        var itemsDb = templateTable.Items;
        var allergyDict = pmc.SeasonalPerkEffectParameters?.Allergy ?? new Dictionary<MongoId, AllergyPerkEffectParameters>();

        foreach (var perk in activePerks)
        {
            foreach (var effect in perk.Effects)
            {
                if (!string.Equals(effect.EffectId, "allergy", StringComparison.OrdinalIgnoreCase) || effect.ItemFilter is null)
                {
                    continue;
                }

                var candidates = ResolveFilterItems(itemsDb, effect.ItemFilter);
                if (candidates.Count == 0)
                {
                    continue;
                }

                var pickCount = Math.Min(effect.RandomSlotCount ?? 3, candidates.Count);
                var picked = candidates
                    .OrderBy(_ => Random.Shared.Next())
                    .Take(pickCount)
                    .ToList();

                allergyDict[perk.Id] = new AllergyPerkEffectParameters { TargetItems = picked };
            }
        }

        if (allergyDict.Count > 0)
        {
            pmc.SeasonalPerkEffectParameters ??= new SeasonalPerkEffectParameters();
            pmc.SeasonalPerkEffectParameters.Allergy = allergyDict;
        }
    }

    private static List<MongoId> ResolveFilterItems(Dictionary<MongoId, TemplateItem> itemsDb, SeasonalPerkItemFilter filter)
    {
        var result = new HashSet<MongoId>();
        var excludedTpls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excludedParents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var ex in filter.Exclude)
        {
            if (string.Equals(ex.Field, "_tpl", StringComparison.OrdinalIgnoreCase))
            {
                excludedTpls.Add(ex.Value);
            }
            else if (string.Equals(ex.Field, "ParentId", StringComparison.OrdinalIgnoreCase))
            {
                excludedParents.Add(ex.Value);
            }
        }

        foreach (var inc in filter.Include)
        {
            if (string.Equals(inc.Field, "_tpl", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrEmpty(inc.Value) && MongoId.IsValidMongoId(inc.Value) && !excludedTpls.Contains(inc.Value))
                {
                    result.Add(new MongoId(inc.Value));
                }
            }
            else if (string.Equals(inc.Field, "ParentId", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var (tplId, item) in itemsDb)
                {
                    if (item.Type != BaseClasses.ITEM || item.Parent.IsEmpty)
                    {
                        continue;
                    }

                    var parentStr = item.Parent.ToString();
                    if (string.Equals(parentStr, inc.Value, StringComparison.OrdinalIgnoreCase)
                        && !excludedTpls.Contains(tplId.ToString())
                        && !excludedParents.Contains(parentStr))
                    {
                        result.Add(tplId);
                    }
                }
            }
        }

        return result.ToList();
    }

    private static void ApplySkillLevelPresets(PmcData pmc, List<SeasonalPerk> activePerks)
    {
        var commonSkills = pmc.Skills?.Common;
        if (commonSkills is null)
        {
            return;
        }

        var skillList = commonSkills.ToList();
        var skillsById = skillList.ToDictionary(s => s.Id.ToString(), StringComparer.OrdinalIgnoreCase);

        foreach (var effect in activePerks.SelectMany(p => p.Effects))
        {
            if (!string.Equals(effect.EffectId, "skill_level_preset", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (effect.SkillIds is null || !effect.IntValue.HasValue)
            {
                continue;
            }

            // In Tarkov, 100 skill points = 1 level (level 51 = 5100)
            var targetProgress = effect.IntValue.Value * 100d;
            foreach (var skillId in effect.SkillIds)
            {
                if (skillsById.TryGetValue(skillId, out var skill))
                {
                    skill.Progress = Math.Max(skill.Progress, targetProgress);
                }
            }
        }
    }

    private void DeliverInitialScheduledMails(MongoId sessionId, List<SeasonalPerk> activePerks)
    {
        var state = profileManager.GetOrLoadState(sessionId);
        var now = timeUtil.GetTimeStamp();

        foreach (var perk in activePerks)
        {
            var mailEffect = perk.Effects.FirstOrDefault(e => string.Equals(e.EffectId, "scheduled_mail", StringComparison.OrdinalIgnoreCase));
            if (mailEffect is null)
            {
                continue;
            }

            if (perk.Id == KordBreachConstants.KappaProtocolPerkId)
            {
                var kappaItem = new Item
                {
                    Id = new MongoId(),
                    Template = KordBreachConstants.SecureContainerKappaTpl,
                    Upd = new Upd { SpawnedInSession = true, StackObjectsCount = 1 },
                };

                mailSendService.SendSystemMessageToPlayer(
                    sessionId,
                    "[KORD BREACH] Kappa Protocol activated. Your Secure Container Kappa has been delivered.",
                    [kappaItem]
                );
                state.LastScheduledMailByPerk[perk.Id.ToString()] = now;
            }
            else if (perk.Id == KordBreachConstants.StreetTaxPerkId)
            {
                // Start weekly Street Tax schedule; deliver first tribute immediately so the player sees it works
                SendStreetTaxMail(sessionId);
                state.LastScheduledMailByPerk[perk.Id.ToString()] = now;
            }
        }

        profileManager.SaveState(sessionId, state);
    }

    public void CheckScheduledMails(MongoId sessionId)
    {
        if (!profileManager.IsSeasonalMode(sessionId) || !profileManager.Config.EnableServerPerkEffects)
        {
            return;
        }

        if (!saveServer.ProfileExists(sessionId))
        {
            return;
        }

        var pmc = saveServer.GetProfile(sessionId).CharacterData?.PmcData;
        if (pmc?.SeasonalPerks is null || !pmc.SeasonalPerks.Contains(KordBreachConstants.StreetTaxPerkId))
        {
            return;
        }

        var perk = GetActivePerks(pmc).FirstOrDefault(p => p.Id == KordBreachConstants.StreetTaxPerkId);
        var period = perk?.Effects.FirstOrDefault(e => e.EffectId == "scheduled_mail")?.PeriodUnixSeconds ?? 604800;

        var state = profileManager.GetOrLoadState(sessionId);
        var key = KordBreachConstants.StreetTaxPerkId.ToString();
        var now = timeUtil.GetTimeStamp();

        if (!state.LastScheduledMailByPerk.TryGetValue(key, out var lastSent) || (now - lastSent) >= period)
        {
            SendStreetTaxMail(sessionId);
            state.LastScheduledMailByPerk[key] = now;
            profileManager.SaveState(sessionId, state);
        }
    }

    private void SendStreetTaxMail(MongoId sessionId)
    {
        var min = Math.Max(10000, profileManager.Config.StreetTaxMinRoubles);
        var max = Math.Max(min, profileManager.Config.StreetTaxMaxRoubles);
        var amount = Random.Shared.Next(min, max + 1);

        var cash = new Item
        {
            Id = new MongoId(),
            Template = KordBreachConstants.RoublesTpl,
            Upd = new Upd { StackObjectsCount = amount },
        };

        mailSendService.SendDirectNpcMessageToPlayer(
            sessionId,
            Traders.FENCE.ToString(),
            MessageType.MessageWithItems,
            $"[KORD BREACH - Street Tax] The local Scavs dropped off your weekly protection tribute ({amount:N0} RUB).",
            [cash]
        );
    }

    /// <summary>
    /// Applies server-side post-raid perk modifiers (PMC XP multiplier, skill XP multiplier,
    /// skill max level caps, skill_not_growing locks, and mechanical key durability conservation).
    /// </summary>
    public void ApplyPostRaidPerkAdjustments(PmcData preRaidPmc, PmcData postRaidPmc)
    {
        if (!profileManager.Config.EnableServerPerkEffects)
        {
            return;
        }

        var activePerks = GetActivePerks(preRaidPmc);
        if (activePerks.Count == 0)
        {
            return;
        }

        // 1. PMC Experience Multiplier (e.g., 1.25x from Kord Breach common perk)
        var xpMult = GetCombinedMultiplier(preRaidPmc, "pmc_experience_multiplicator");
        if (Math.Abs(xpMult - 1.0) > 0.0001 && preRaidPmc.Info?.Experience is not null && postRaidPmc.Info?.Experience is not null)
        {
            var gainedXp = postRaidPmc.Info.Experience.Value - preRaidPmc.Info.Experience.Value;
            if (gainedXp > 0)
            {
                var adjustedGain = (int)Math.Round(gainedXp * xpMult);
                postRaidPmc.Info.Experience = preRaidPmc.Info.Experience.Value + adjustedGain;
            }
        }

        // 2. Skill Experience Multipliers, Caps, and Locks
        ApplyPostRaidSkillPerks(preRaidPmc, postRaidPmc, activePerks);

        // 3. Key Durability Conservation (key_durability_multiplicator = 0.25 -> refund 75% of uses lost in raid)
        ApplyPostRaidKeyDurabilityPerk(preRaidPmc, postRaidPmc, activePerks);
    }

    private static void ApplyPostRaidSkillPerks(PmcData preRaidPmc, PmcData postRaidPmc, List<SeasonalPerk> activePerks)
    {
        var preSkills = preRaidPmc.Skills?.Common?.ToDictionary(s => s.Id.ToString(), StringComparer.OrdinalIgnoreCase);
        var postSkills = postRaidPmc.Skills?.Common;
        if (preSkills is null || postSkills is null)
        {
            return;
        }

        var lockedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var skillCaps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var skillMultipliers = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        foreach (var effect in activePerks.SelectMany(p => p.Effects))
        {
            if (effect.SkillIds is null)
            {
                continue;
            }

            if (string.Equals(effect.EffectId, "skill_not_growing", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var s in effect.SkillIds)
                {
                    lockedSkills.Add(s);
                }
            }
            else if (string.Equals(effect.EffectId, "skill_max_level_cap", StringComparison.OrdinalIgnoreCase) && effect.IntValue.HasValue)
            {
                var cap = effect.IntValue.Value * 100d;
                foreach (var s in effect.SkillIds)
                {
                    skillCaps[s] = skillCaps.TryGetValue(s, out var existing) ? Math.Min(existing, cap) : cap;
                }
            }
            else if (string.Equals(effect.EffectId, "skill_experience_multiplicator", StringComparison.OrdinalIgnoreCase) && effect.Multiplicator.HasValue)
            {
                foreach (var s in effect.SkillIds)
                {
                    skillMultipliers[s] = skillMultipliers.TryGetValue(s, out var existing)
                        ? existing * effect.Multiplicator.Value
                        : effect.Multiplicator.Value;
                }
            }
        }

        foreach (var postSkill in postSkills)
        {
            var skillName = postSkill.Id.ToString();
            var preVal = preSkills.TryGetValue(skillName, out var preSkill) ? preSkill.Progress : 0d;
            var postVal = postSkill.Progress;

            if (lockedSkills.Contains(skillName))
            {
                postSkill.Progress = preVal;
                continue;
            }

            if (skillMultipliers.TryGetValue(skillName, out var mult) && Math.Abs(mult - 1.0) > 0.0001)
            {
                var delta = postVal - preVal;
                if (delta > 0d)
                {
                    postVal = preVal + (delta * mult);
                }
            }

            if (skillCaps.TryGetValue(skillName, out var cap) && postVal > cap)
            {
                postVal = cap;
            }

            postSkill.Progress = postVal;
        }
    }

    private static void ApplyPostRaidKeyDurabilityPerk(PmcData preRaidPmc, PmcData postRaidPmc, List<SeasonalPerk> activePerks)
    {
        var keyMult = 1.0;
        foreach (var effect in activePerks.SelectMany(p => p.Effects))
        {
            if (string.Equals(effect.EffectId, "key_durability_multiplicator", StringComparison.OrdinalIgnoreCase) && effect.Multiplicator.HasValue)
            {
                keyMult *= effect.Multiplicator.Value;
            }
        }

        if (keyMult >= 0.999)
        {
            return;
        }

        var preItems = preRaidPmc.Inventory?.Items?.ToDictionary(i => i.Id);
        var postItems = postRaidPmc.Inventory?.Items;
        if (preItems is null || postItems is null)
        {
            return;
        }

        foreach (var postItem in postItems)
        {
            if (postItem.Upd?.Key?.NumberOfUsages is null)
            {
                continue;
            }

            if (!preItems.TryGetValue(postItem.Id, out var preItem))
            {
                continue;
            }

            var preUsed = preItem.Upd?.Key?.NumberOfUsages ?? 0;
            var postUsed = postItem.Upd.Key.NumberOfUsages.Value;
            var delta = postUsed - preUsed;
            if (delta > 0)
            {
                // Apply durability multiplier probabilistically for small deltas (e.g. 0.25 => 25% chance a single use is consumed)
                int adjustedDelta = 0;
                for (int i = 0; i < delta; i++)
                {
                    if (Random.Shared.NextDouble() < keyMult)
                    {
                        adjustedDelta++;
                    }
                }

                postItem.Upd.Key.NumberOfUsages = preUsed + adjustedDelta;
            }
        }
    }

    private Dictionary<MongoId, SeasonalPerk> BuildPerkLookup()
    {
        var dict = new Dictionary<MongoId, SeasonalPerk>();
        foreach (var p in seasonTable.Perks?.Common ?? [])
        {
            dict[p.Id] = p;
        }

        foreach (var p in seasonTable.Perks?.Personal ?? [])
        {
            dict[p.Id] = p;
        }

        return dict;
    }
}
