using KordBreach.Server.Models;
using KordBreach.Server.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.DI.Routing;

namespace KordBreach.Server.Routers;

[Injectable(TypePriority = OnLoadOrder.Routers + 100)]
public sealed class KordBreachItemEventRouter(SeasonalRewardService seasonalRewardService)
    : ItemEventRouter([
        new ItemRouteAction<ObtainSeasonalRewardRequest>(
            KordBreachConstants.ObtainSeasonalRewardAction,
            (url, pmcData, body, sessionID, output, cancellationToken) =>
                new ValueTask<SPTarkov.Server.Core.Models.Eft.ItemEvent.ItemEventRouterResponse>(
                    seasonalRewardService.ObtainSeasonalReward(pmcData, body, sessionID)
                )
        ),
    ])
{ }
