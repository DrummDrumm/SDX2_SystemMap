using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using VRage.Input;

namespace SDX2_SystemMap;

/// <summary>
/// Keeps a mod from acting on the plain key of one of the map's own combos. A mod's bind on M alone (SDX2's hand
/// terminal, through Rich HUD) fires with Shift held too, so Shift+M opened the map and the terminal behind it. While
/// one of the map's combos is held with exactly its modifiers, mods are told its key is up, until the key is let go
/// (so letting go of Shift first doesn't hand them the key either). Only the key reads mods make are changed: the
/// game and other plugins read the keyboard as before, and M alone still reaches the mod.
/// </summary>
[HarmonyPatch]
internal static class ModKeyGuard
{
    private static readonly HashSet<MyKeys> hidden = new HashSet<MyKeys>();

    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var name in new[] { "VRage.ModAPI.IMyInput.IsKeyPress", "VRage.ModAPI.IMyInput.IsNewKeyPressed" })
        {
            var m = AccessTools.Method(typeof(MyVRageInput), name, new[] { typeof(MyKeys) });
            if (m != null) yield return m;
            else Plugin.Log("mod key guard: " + name + " not found, a mod's key may fire with the map's");
        }
    }

    private static void Postfix(MyKeys key, ref bool __result)
    {
        try
        {
            if (hidden.Count > 0 && hidden.Contains(key))
            {
                var input = MyInput.Static;
                if (input != null && input.IsKeyPress(key)) { __result = false; return; }
                hidden.Remove(key); // let go
            }
            if (!__result || !WorldGate.Active) return;
            if (Mine(key)) { hidden.Add(key); __result = false; }
        }
        catch { }
    }

    /// <summary>One of the map's combos with a modifier has this key, and exactly its modifiers are held now.</summary>
    private static bool Mine(MyKeys key)
    {
        var input = MyInput.Static;
        if (input == null) return false;
        bool ctrl = input.IsAnyCtrlKeyPressed(), shift = input.IsAnyShiftKeyPressed(), alt = input.IsAnyAltKeyPressed();
        if (!ctrl && !shift && !alt) return false;
        return Is(Binds.Map, key, ctrl, shift, alt) || Is(Binds.Autopilot, key, ctrl, shift, alt) || Is(Binds.Pin, key, ctrl, shift, alt)
            || Is(Binds.Steer, key, ctrl, shift, alt) || Is(Binds.Settings, key, ctrl, shift, alt) || Is(Binds.SecondScreen, key, ctrl, shift, alt);
    }

    private static bool Is(KeyCombo k, MyKeys key, bool ctrl, bool shift, bool alt) =>
        !k.IsNone && k.Ctrl == ctrl && k.Shift == shift && k.Alt == alt && Binds.GameKey(k) == key;
}
