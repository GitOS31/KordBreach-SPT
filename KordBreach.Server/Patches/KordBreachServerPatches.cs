using System.Reflection;
using HarmonyLib;
using KordBreach.Server.Models;
using KordBreach.Server.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Helpers.Quest;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Insurance;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Match;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Routers;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Utils;

namespace KordBreach.Server.Patches;

/// <summary>
/// Applies server-side Kord Breach rules and perk effects cleanly via Harmony:
/// - Insurance disabled (common perk)
/// - Craft time multiplier (0.87x common perk)
/// - Trader buy price multipliers (personal perks)
/// - Flea Market NPC-only restriction (personal perk)
/// - Post-raid PMC XP multiplier, skill XP/caps/locks, key durability conservation
/// - Mode-aware [KORD BREACH] seasonal quest visibility (only on pvp-season profiles)
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class KordBreachServerPatches(
    ISptLogger<KordBreachServerPatches> logger,
    SeasonalProfileManager profileManager,
    SeasonalPerkService perkService,
    SaveServer saveServer,
    ProfileHelper profileHelper,
    HttpResponseUtil httpResponseUtil,
    EventOutputHolder eventOutputHolder
)
{
    private readonly SeasonalProfileManager _profileManager = profileManager;
    private readonly SeasonalPerkService _perkService = perkService;
    private readonly SaveServer _saveServer = saveServer;
    private readonly ProfileHelper _profileHelper = profileHelper;
    private readonly HttpResponseUtil _httpResponseUtil = httpResponseUtil;
    private readonly EventOutputHolder _eventOutputHolder = eventOutputHolder;

    private static KordBreachServerPatches? _instance;
    private Harmony? _harmony;

    public void Apply()
    {
        _instance = this;
        _harmony = new Harmony("com.kordbreach.spt.server");

        TryPatch(
            typeof(InsuranceController),
            nameof(InsuranceController.Insure),
            prefix: nameof(InsurePrefix)
        );

        TryPatch(
            typeof(HideoutHelper),
            nameof(HideoutHelper.GetAdjustedCraftTimeWithSkills),
            postfix: nameof(CraftTimePostfix)
        );

        TryPatch(
            typeof(TraderAssortHelper),
            nameof(TraderAssortHelper.GetAssort),
            postfix: nameof(GetAssortPostfix)
        );

        TryPatch(
            typeof(RagfairController),
            nameof(RagfairController.GetOffers),
            postfix: nameof(GetOffersPostfix)
        );

        TryPatch(
            typeof(LocationLifecycleService),
            nameof(LocationLifecycleService.EndLocalRaidAsync),
            prefix: nameof(EndLocalRaidPrefix),
            postfix: nameof(EndLocalRaidPostfix)
        );
    }

    private void TryPatch(Type targetType, string methodName, string? prefix = null, string? postfix = null)
    {
        try
        {
            var original = AccessTools.Method(targetType, methodName);
            if (original is null)
            {
                logger.Warning($"[KordBreach] Could not locate {targetType.Name}.{methodName} for Harmony patch.");
                return;
            }

            var pre = prefix is not null ? new HarmonyMethod(typeof(KordBreachServerPatches), prefix) : null;
            var post = postfix is not null ? new HarmonyMethod(typeof(KordBreachServerPatches), postfix) : null;
            _harmony!.Patch(original, prefix: pre, postfix: post);

            if (_profileManager.Config.VerboseLogging)
            {
                logger.Info($"[KordBreach] Hooked {targetType.Name}.{methodName}");
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[KordBreach] Failed hooking {targetType.Name}.{methodName}: {ex.Message}");
        }
    }

    // 1. Block insurance when 'insurance_disabled' perk is active
    private static bool InsurePrefix(PmcData pmcData, InsureRequestData request, MongoId sessionId, ref ItemEventRouterResponse __result)
    {
        var inst = _instance;
        if (inst is null || !inst._profileManager.IsSeasonalMode(sessionId))
        {
            return true;
        }

        if (inst._perkService.HasEffect(pmcData, "insurance_disabled"))
        {
            var output = inst._eventOutputHolder.GetOutput(sessionId);
            __result = inst._httpResponseUtil.AppendErrorToOutput(output, "Insurance is disabled in Kord Breach seasonal mode.");
            return false;
        }

        return true;
    }

    // 2. Apply craft_time_multiplicator (e.g., 0.87x from Kord Breach common perk)
    private static void CraftTimePostfix(PmcData pmcData, ref int? __result)
    {
        var inst = _instance;
        if (inst is null || !__result.HasValue || __result.Value <= 0)
        {
            return;
        }

        var mult = inst._perkService.GetCombinedMultiplier(pmcData, "craft_time_multiplicator");
        if (Math.Abs(mult - 1.0) > 0.0001)
        {
            __result = Math.Max(1, (int)Math.Round(__result.Value * mult));
        }
    }

    // 3. Apply trader_prices_by_trader_multiplicator on trader assorts
    private static void GetAssortPostfix(MongoId sessionId, MongoId traderId, ref TraderAssort __result)
    {
        var inst = _instance;
        if (inst is null || !inst._profileManager.IsSeasonalMode(sessionId) || __result?.BarterScheme is null)
        {
            return;
        }

        var pmc = inst._profileHelper.GetPmcProfile(sessionId);
        if (pmc is null)
        {
            return;
        }

        var priceMult = inst._perkService.GetTraderBuyPriceMultiplier(pmc, traderId);
        if (Math.Abs(priceMult - 1.0) <= 0.0001)
        {
            return;
        }

        foreach (var (_, schemes) in __result.BarterScheme)
        {
            foreach (var scheme in schemes)
            {
                foreach (var barter in scheme)
                {
                    if (barter.Count.HasValue && barter.Count.Value > 0 && IsCurrency(barter.Template))
                    {
                        barter.Count = Math.Max(1, Math.Round(barter.Count.Value * priceMult));
                    }
                }
            }
        }
    }

    // 4. Apply flea_market_npc_only restriction in Ragfair
    private static void GetOffersPostfix(MongoId sessionID, ref GetOffersResult __result)
    {
        var inst = _instance;
        if (inst is null || !inst._profileManager.IsSeasonalMode(sessionID) || __result?.Offers is null)
        {
            return;
        }

        var pmc = inst._profileHelper.GetPmcProfile(sessionID);
        if (pmc is null || !inst._perkService.HasEffect(pmc, "flea_market_npc_only"))
        {
            return;
        }

        __result.Offers = __result.Offers.Where(offer => offer.IsTraderOffer()).ToList();
        __result.OffersCount = __result.Offers.Count;
    }

    // 5. Apply post-raid PMC XP multiplier, skill XP/caps/locks, and key durability conservation
    private static void EndLocalRaidPrefix(MongoId sessionId, EndLocalRaidRequestData request)
    {
        var inst = _instance;
        if (inst is null || !inst._profileManager.IsSeasonalMode(sessionId))
        {
            return;
        }

        var postRaidProfile = request?.Results?.Profile;
        if (postRaidProfile is null || !inst._saveServer.ProfileExists(sessionId))
        {
            return;
        }

        var serverPmc = inst._saveServer.GetProfile(sessionId).CharacterData?.PmcData;
        if (serverPmc is null)
        {
            return;
        }

        // Only adjust PMC raids (scav raids have different id)
        if (postRaidProfile.Id == serverPmc.Id)
        {
            inst._perkService.ApplyPostRaidPerkAdjustments(serverPmc, postRaidProfile);
        }
    }

    private static void EndLocalRaidPostfix(MongoId sessionId, ref Task __result)
    {
        var inst = _instance;
        if (inst is null || !inst._profileManager.IsSeasonalMode(sessionId))
        {
            return;
        }

        __result = ContinueAfterRaidAsync(__result, inst, sessionId);
    }

    private static async Task ContinueAfterRaidAsync(Task originalTask, KordBreachServerPatches inst, MongoId sessionId)
    {
        await originalTask;
        inst._profileManager.SyncActiveProfileSnapshot(sessionId);
    }

    private static bool IsCurrency(MongoId tpl)
    {
        return tpl == Money.ROUBLES || tpl == Money.EUROS || tpl == Money.DOLLARS;
    }
}
