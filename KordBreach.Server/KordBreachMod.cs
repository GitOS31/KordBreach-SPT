using KordBreach.Server.Patches;
using KordBreach.Server.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace KordBreach.Server;

[Injectable(TypePriority = OnLoadOrder.PostLoad + 100)]
public sealed class KordBreachMod(
    ISptLogger<KordBreachMod> logger,
    SeasonalProfileManager profileManager,
    SeasonalQuestService questService,
    KordBreachServerPatches serverPatches
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        profileManager.Initialize();
        questService.RegisterSeasonalQuests();
        serverPatches.Apply();

        logger.Success("============================================================");
        logger.Success("[KordBreach] Season 1: KORD BREACH enabled for SP-Tushonka!");
        logger.Success($"[KordBreach] Seasonal Mode: {profileManager.Config.EnableSeasonalMode} | Quests: {profileManager.Config.EnableSeasonalQuests} | Perks: {profileManager.Config.EnableServerPerkEffects}");
        logger.Success("============================================================");

        return Task.CompletedTask;
    }
}
