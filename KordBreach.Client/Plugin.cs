using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using KordBreach.Client.Patches;
using SPTushonka.Reflection.Patching;

namespace KordBreach.Client;

[BepInPlugin("com.kordbreach.spt.client", "Kord Breach Seasonal Client", "1.0.0")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource LogSource { get; private set; }

    public override void Load()
    {
        LogSource = Log;

        new PatchManager(this, true).EnablePatches();
        ModulePatch.Summarise("KordBreach.Client");

        LogSource.LogInfo("[KordBreach.Client] Loaded! Kord Breach (pvp-season) local raid support enabled.");
    }
}
