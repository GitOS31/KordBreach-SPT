using System.Reflection;
using EFT;
using HarmonyLib;
using JsonType;
using SPTushonka.Reflection.Patching;
using SPTushonka.Reflection.Utils;

namespace KordBreach.Client.Patches;

/// <summary>
/// Ensures that when playing in Kord Breach (EGameMode.PvpSeason), clicking Ready
/// launches a local offline raid instead of attempting online BSG matchmaking.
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

    public sealed class OnReadyToStartMatchingPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(TarkovApplication), nameof(TarkovApplication.OnReadyToStartMatchingAsync));
        }

        [PatchPrefix]
        public static void Prefix(TarkovApplication __instance)
        {
            if (!IsSeasonalSession())
            {
                return;
            }

            var raidSettings = __instance._raidSettings;
            if (raidSettings != null)
            {
                raidSettings.RaidMode = ERaidMode.Local;
                raidSettings.IsPveOffline = true;
                raidSettings.OnlinePveRaid = false;
            }
        }
    }

    public sealed class NeedToGoOnlineBySidePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(RaidSettings), nameof(RaidSettings.NeedToGoOnlineInPve), [typeof(ESideType)]);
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

    public sealed class NeedToGoOfflineBySidePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(RaidSettings), nameof(RaidSettings.NeedToGoOfflineInPve), [typeof(ESideType)]);
        }

        [PatchPrefix]
        public static bool Prefix(ref bool __result)
        {
            if (!IsSeasonalSession())
            {
                return true;
            }

            __result = true;
            return false;
        }
    }

    public sealed class NeedToGoOfflineBySideAndLocationPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(RaidSettings),
                nameof(RaidSettings.NeedToGoOfflineInPve),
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

            __result = true;
            return false;
        }
    }

    public sealed class ShouldTransitToLocalRaidPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(
                typeof(RaidSettings),
                nameof(RaidSettings.ShouldTransitToLocalRaidInPve),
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

            __result = true;
            return false;
        }
    }
}
