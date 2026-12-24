using System.Reflection;
using EFT;
using EFT.UI.Matchmaker;
using HarmonyLib;
using JsonType;
using SPTushonka.Reflection.Patching;
using SPTushonka.Reflection.Utils;

namespace KordBreach.Client.Patches;

/// <summary>
/// Ensures that when playing in Kord Breach (EGameMode.PvpSeason), hosting/joining a Fika raid
/// or starting a solo raid always enters LocalGameMatching instead of online BSG NetworkGameMatching.
/// Leaves normal PvE raids completely untouched.
/// </summary>
public static class SeasonalLocalRaidPatches
{
    internal static bool IsSeasonalSession()
    {
        try
        {
            var app = ClientAppUtils.GetMainApp();
            var session = app?.Session;
            return session != null && session.GameMode == EGameMode.PvpSeason;
        }
        catch
        {
            return false;
        }
    }

    internal static void ForceLocalRaidSettings(RaidSettings raidSettings)
    {
        if (raidSettings == null)
        {
            return;
        }

        raidSettings.RaidMode = ERaidMode.Local;
        raidSettings.IsPveOffline = true;
        raidSettings.OnlinePveRaid = false;
    }

    /// <summary>
    /// Forces local raid settings as soon as the Matchmaker / Fika lobby screen opens in PvpSeason.
    /// </summary>
    public sealed class MatchMakerAcceptScreenShowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(MatchMakerAcceptScreen),
                nameof(MatchMakerAcceptScreen.Show),
                [typeof(IEftSession), typeof(RaidSettings), typeof(RaidSettings)]
            );
        }

        [PatchPrefix]
        public static void Prefix(RaidSettings raidSettings)
        {
            if (!IsSeasonalSession())
            {
                return;
            }

            ForceLocalRaidSettings(raidSettings);
        }
    }

    /// <summary>
    /// IL2CPP inlines TarkovApplication.OnReadyToStartMatchingAsync() into Method_Private_Void_PDM_0().
    /// Patching this caller ensures RaidSettings are forced to Local before /client/raid/configuration is sent.
    /// </summary>
    public sealed class OnReadyToStartMatchingCallerPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(TarkovApplication), "Method_Private_Void_PDM_0")
                ?? AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.OnReadyToStartMatchingAsync));
        }

        [PatchPrefix]
        public static void Prefix(TarkovApplication __instance)
        {
            if (!IsSeasonalSession())
            {
                return;
            }

            ForceLocalRaidSettings(__instance._raidSettings);
        }
    }

    /// <summary>
    /// Bulletproof redirect: if TarkovApplication still enters NetworkGameMatching during PvpSeason
    /// (e.g. because EFT branches on GameMode == EGameMode.Pve internally), redirect directly into
    /// LocalGameMatching so SPT and Fika handle raid creation/hosting normally instead of calling
    /// /client/match/available and failing with "The game servers are too busy or unavailable".
    /// </summary>
    public sealed class NetworkGameMatchingRedirectPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.NetworkGameMatching));
        }

        [PatchPrefix]
        public static bool Prefix(
            TarkovApplication __instance,
            Il2CppSystem.Threading.CancellationToken preparationCancellation,
            ref Il2CppSystem.Threading.Tasks.Task __result)
        {
            if (!IsSeasonalSession())
            {
                return true;
            }

            var raidSettings = __instance._raidSettings;
            ForceLocalRaidSettings(raidSettings);

            var timeAndWeather = raidSettings != null ? raidSettings.TimeAndWeatherSettings : default;
            var inTransition = raidSettings != null && raidSettings.isInTransition;

            Plugin.LogSource?.LogInfo("[KordBreach.Client] Redirecting PvpSeason NetworkGameMatching -> LocalGameMatching");
            __result = __instance.LocalGameMatching(timeAndWeather, inTransition, preparationCancellation);
            return false;
        }
    }

    public sealed class NeedToGoOnlineBySideAndLocationPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(RaidSettings),
                nameof(RaidSettings.NeedToGoOnlineInPve),
                [typeof(ESideType), typeof(LocationSettings.Location)]
            );
        }

        [PatchPrefix]
        public static bool Prefix(ref bool __result)
        {
            if (!IsSeasonalSession())
            {
                return true;
            }

            __result = false;
            return false;
        }
    }
}
