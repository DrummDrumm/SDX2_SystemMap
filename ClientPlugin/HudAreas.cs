using System;
using System.Collections.Generic;
using VRage;
using VRageMath;

namespace SDX2_SystemMap;

/// <summary>
/// The map's side of the shared HUD areas (<see cref="HudAreasApi"/>): tells the other Protogen Systems plugins where the
/// map draws on the HUD, and reads where they draw, so each settings window can show the others' panels as outlines and
/// the player can keep them apart. The plugins meet in the AppDomain, so it works in the main menu too.
/// </summary>
internal static class HudAreas
{
    private static HudAreasApi api;
    private static readonly List<MyTuple<string, Vector4, bool>> mine = new List<MyTuple<string, Vector4, bool>>();
    private static readonly List<MyTuple<string, Vector4, bool>> temporary = new List<MyTuple<string, Vector4, bool>>();
    private static readonly List<MyTuple<string, string, Vector4, bool, string, bool>> none = new List<MyTuple<string, string, Vector4, bool, string, bool>>();

    public static void Load()
    {
        try { api = new HudAreasApi("SDX2 System Map", Mine, "System Map settings (" + Binds.Settings.Display + ")", Temporary); api.Load(); }
        catch (Exception e) { api = null; Plugin.Log("HUD areas: not shared with the other plugins: " + e.Message); }
        try { HudAreasVanilla.Load(); } catch (Exception e) { Plugin.Log("HUD areas: the game's own HUD isn't listed: " + e.Message); }
    }

    public static void Unload()
    {
        try { api?.Unload(); } catch { }
        api = null;
    }

    /// <summary>The map's own areas now: (name, rect as fractions of the display, drawn right now). Never throws.</summary>
    public static List<MyTuple<string, Vector4, bool>> Mine()
    {
        mine.Clear();
        try { SidePreview.HudAreas(mine, false); } catch { mine.Clear(); }
        return mine;
    }

    /// <summary>What the map only shows for a while (the destination view, the route panel, the autopilot's lines, the burn
    /// guide), each at its place even while it isn't up. Never throws.</summary>
    public static List<MyTuple<string, Vector4, bool>> Temporary()
    {
        temporary.Clear();
        try { SidePreview.HudAreas(temporary, true); } catch { temporary.Clear(); }
        return temporary;
    }

    /// <summary>The other plugins' areas now: (owner, name, rect, drawn right now, where the player moves it or "", temporary).</summary>
    public static List<MyTuple<string, string, Vector4, bool, string, bool>> Others()
    {
        try { return api?.Others() ?? none; } catch { return none; }
    }
}
