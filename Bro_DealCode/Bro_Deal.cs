
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace Bro_Deal;

[ModInitializer(nameof(Initialize))]
public class BroDeal
{
    private static Harmony? _harmony;

    public static void Initialize()
    {
        GD.Print("[Bro_Deal] Mod initialized!");

        Godot.Bridge.ScriptManagerBridge.LookupScriptsInAssembly(typeof(BroDeal).Assembly);

        _harmony = new Harmony("Tindeland.Bro_Deal");
        _harmony.PatchAll();

        GD.Print("[Bro_Deal] Harmony patches applied!");
    }
}
