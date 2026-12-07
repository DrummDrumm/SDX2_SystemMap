using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Sandbox.Game.World;

namespace SDX2_SystemMap;

/// <summary>
/// The stations among the points of interest SDX2's GameCore mod (workshop 3580646967) holds for you: the same ones it
/// lists under Flip and Burn's N (Session.ClientPointsOfInterest, sent by the server per player). Only discovered ones
/// count as stations: the server sends an undiscovered point without its name and category, so the map shows no
/// station you haven't found. The other points go on the map as markers: an undiscovered one as "Unknown Point of
/// Interest" (what the N list calls it), a discovered one by its name. Read only; nothing is asked of the server.
/// </summary>
internal static class PoiWatch
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static bool found, failed;
    private static double nextSearch;
    private static FieldInfo cache;
    private static PropertyInfo pois;
    private static FieldInfo fName, fX, fY, fZ, fCategory;
    private static readonly List<KeyValuePair<string, V3>> none = new List<KeyValuePair<string, V3>>();

    public static void Reset() { found = false; failed = false; nextSearch = 0; fName = null; }

    public const string UnknownName = "Unknown Point of Interest";

    /// <summary>The discovered stations (name, position); empty without the mod. <paramref name="others"/> gets the
    /// other points: Name, Pos, and Unknown for an undiscovered one.</summary>
    public static List<KeyValuePair<string, V3>> Stations(double now, List<MapSnapshot.Poi> others)
    {
        others.Clear();
        try
        {
            if (!found && !failed && now >= nextSearch && MyScriptManager.Static != null)
            {
                nextSearch = now + 5;
                foreach (var asm in MyScriptManager.Static.Scripts.Values)
                {
                    cache = asm.GetType("GameCore.Session", false)?.GetField("ClientPointsOfInterest", Any);
                    pois = cache?.FieldType.GetProperty("Pois", Any);
                    if (pois == null) continue;
                    found = true;
                    Plugin.Log("GameCore found in " + asm.GetName().Name + ": discovered stations come from its points of interest too");
                    break;
                }
            }
            if (!found) return none;
            var list = new List<KeyValuePair<string, V3>>();
            if (!(pois.GetValue(cache.GetValue(null)) is IEnumerable all)) return none;
            foreach (var p in all)
            {
                if (p == null) continue;
                if (fName == null)
                {
                    var t = p.GetType();
                    fName = t.GetField("Name"); fX = t.GetField("X"); fY = t.GetField("Y"); fZ = t.GetField("Z"); fCategory = t.GetField("Category");
                    if (fName == null || fX == null || fY == null || fZ == null || fCategory == null)
                    { failed = true; found = false; Plugin.Log("GameCore's point data has changed: stations come from your GPS only"); return none; }
                }
                string name = (fName.GetValue(p) as string)?.Trim(), category = fCategory.GetValue(p) as string;
                var pos = new V3((double)fX.GetValue(p), (double)fY.GetValue(p), (double)fZ.GetValue(p));
                // undiscovered: no name, no category
                bool unknown = string.IsNullOrEmpty(name) || string.IsNullOrEmpty(category);
                if (!unknown && category.IndexOf("Station", StringComparison.OrdinalIgnoreCase) >= 0) list.Add(new KeyValuePair<string, V3>(name, pos));
                else others.Add(new MapSnapshot.Poi { Name = unknown ? UnknownName : name, Pos = pos, Unknown = unknown });
            }
            return list;
        }
        catch (Exception e) { others.Clear(); Plugin.LogThrottled("point of interest read failed: " + (e.InnerException ?? e).Message); return none; }
    }
}
