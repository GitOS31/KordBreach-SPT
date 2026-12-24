# Kord Breach for SP-Tushonka (SPT 5.0)

Brings **Season 1: KORD BREACH** natively into **SP-Tushonka 5.0 (EFT 1.3.5.1 / Unity 6 IL2CPP)** — unlocking the official Kord Breach seasonal slot, native Perk Selection screen, server-side & client-side perk effects, official-ID `[KORD BREACH]` quest chain, Seasons Hub rewards, and local offline raids, while keeping your existing PvE character 100% separate and safe.

## Components
- **`KordBreach.Server`** (`C:\SPT\SPT_Runtime\user\mods\KordBreach\KordBreach.Server.dll`)
  - Dual-profile manager (`pve` <-> `pvp-season`) with automatic backups in `user\mods\KordBreach\data\profiles\`.
  - Unlocks the `pvp-season` slot in `/v2/client/game/profiles/`, `/client/game/mode`, and `/client/game/config`.
  - Captures `seasonalPerkIds` on `/client/game/profile/create` and applies all **6 common modifiers + 34 personal perks**:
    - Insurance disabled, 0.87x craft time, 1.25x PMC XP, Hideout FIR disabled (`not_require`).
    - Skill level presets (e.g., Crafting Lvl 51, Sniper 25, Strength/Endurance 15), skill XP multipliers, skill max level caps, and `skill_not_growing` locks.
    - Trader buy price multipliers, Flea Market NPC-only restriction, mechanical key durability conservation.
    - Allergy random target item generation (`SeasonalPerkEffectParameters.Allergy`).
    - Scheduled mail perks: **Kappa Protocol** (delivers Secure Container Kappa) & **Street Tax** (weekly Scav protection money).
  - Handles `ObtainSeasonalReward` in `/client/game/profile/items/moving` and offline-safe `/client/leagues/*` routes.
  - Registers the 20-quest `[KORD BREACH]` seasonal task line using official MongoIds (connecting natively to `en.json` locales, `questChains.json`, and `active.json` Seasonal Rewards) — visible only on your Kord Breach character.
- **`KordBreach.Client`** (`C:\SPT\BepInEx\plugins\KordBreach\KordBreach.Client.dll`)
  - BepInEx 6 (IL2CPP) plugin ensuring raids & transits started in `EGameMode.PvpSeason` run as local offline raids instead of attempting live BSG matchmaking.

## Build & Deploy
```powershell
.\build-and-deploy.ps1
```

## Configuration
Edit `C:\SPT\SPT_Runtime\user\mods\KordBreach\config.json` to toggle seasonal quests, perk enforcement, Street Tax amounts, or extra modifier points.
