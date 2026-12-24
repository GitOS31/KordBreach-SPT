using KordBreach.Server.Models;
using KordBreach.Server.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Game;
using SPTarkov.Server.Core.Models.Eft.Quests;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace KordBreach.Server.Routers;

/// <summary>
/// Executes after SPT's core routers (TypePriority = OnLoadOrder.Routers + 100) to unlock
/// the Kord Breach (pvp-season) slot on character selection, handle mode switching cleanly,
/// capture seasonalPerkIds during profile creation, and serve offline-safe Leagues endpoints.
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers + 100)]
public sealed class KordBreachStaticRouter(
    JsonUtil jsonUtil,
    HttpResponseUtil httpResponseUtil,
    HttpServerHelper httpServerHelper,
    GameController gameController,
    QuestController questController,
    SaveServer saveServer,
    SeasonalProfileManager profileManager,
    SeasonalPerkService perkService
)
    : StaticRouter(
        jsonUtil,
        [
            new StreamedRouteAction<EmptyRequestData>(
                "/v2/client/game/profiles/",
                async (url, info, sessionID, cancellationToken) =>
                {
                    var slots = await profileManager.BuildCharacterSelectionProfilesAsync(sessionID, cancellationToken);
                    return httpResponseUtil.GetStreamedBody(slots);
                }
            ),
            new RouteAction<GameModeRequestData>(
                "/client/game/mode",
                async (url, info, sessionID, output, cancellationToken) =>
                {
                    var activeMode = await profileManager.SwitchModeAsync(sessionID, info.SessionMode, cancellationToken);
                    var response = new GameModeResponse
                    {
                        GameMode = activeMode,
                        BackendUrl = httpServerHelper.GetBackendUrl(),
                    };
                    return httpResponseUtil.GetBody(response);
                }
            ),
            new RouteAction<EmptyRequestData>(
                "/client/game/config",
                (url, info, sessionID, output, cancellationToken) =>
                {
                    var config = gameController.GetGameConfig(sessionID);
                    config.SessionMode = profileManager.GetActiveMode(sessionID);

                    // Deliver any periodic Kord Breach mails (e.g. Street Tax)
                    perkService.CheckScheduledMails(sessionID);

                    return new ValueTask<string>(httpResponseUtil.GetBody(config));
                }
            ),
            new RouteAction<SeasonalProfileCreateRequest>(
                "/client/game/profile/create",
                async (url, info, sessionID, output, cancellationToken) =>
                {
                    // Core ProfileStaticRouter already created the profile in SaveServer.
                    // If we are in Kord Breach (pvp-season) mode, apply the chosen seasonal perks & save snapshot.
                    if (profileManager.IsSeasonalMode(sessionID) && saveServer.ProfileExists(sessionID))
                    {
                        var pmc = saveServer.GetProfile(sessionID).CharacterData?.PmcData;
                        if (pmc is not null)
                        {
                            perkService.ApplyPerksOnProfileCreate(sessionID, pmc, info.SeasonalPerkIds);
                            await profileManager.OnSeasonalProfileCreatedAsync(sessionID, cancellationToken);
                        }
                    }

                    return output ?? string.Empty;
                }
            ),
            new RouteAction<EmptyRequestData>(
                "/client/game/logout",
                (url, info, sessionID, output, cancellationToken) =>
                {
                    profileManager.SyncActiveProfileSnapshot(sessionID);
                    return new ValueTask<string>(output ?? string.Empty);
                }
            ),
            new RouteAction<EmptyRequestData>(
                "/client/leagues/state",
                (url, info, sessionID, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.GetBody(new LeagueStateResponse()))
            ),
            new RouteAction<EmptyRequestData>(
                "/client/leagues/leaderboard",
                (url, info, sessionID, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.GetBody(new LeagueLeaderboardResponse()))
            ),
            new RouteAction<EmptyRequestData>(
                "/client/leagues/acknowledge",
                (url, info, sessionID, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.NullResponse())
            ),
            new StreamedRouteAction<ListQuestsRequestData>(
                "/client/quest/list",
                (url, info, sessionID, cancellationToken) =>
                {
                    var quests = questController.GetClientQuests(sessionID);
                    if (!profileManager.IsSeasonalMode(sessionID))
                    {
                        quests = quests.Where(q => !SeasonalQuestService.IsKordBreachQuest(q.Id)).ToList();
                    }

                    return new ValueTask<SPTarkov.Server.Core.Models.Spt.Servers.StreamedJsonBody>(
                        httpResponseUtil.GetStreamedBody(quests)
                    );
                }
            ),
        ]
    )
{ }
