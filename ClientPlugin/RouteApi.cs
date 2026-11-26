using System;
using VRageMath;

namespace SDX2_SystemMap;

/// <summary>
/// For other client plugins (called by reflection, so neither needs the other to build or run): what a trip through
/// some stops would cost with this ship, planned as the map plans its own routes, and a way to hand such a trip to the
/// map's route planner. Game thread only. Nothing here flies the ship or talks to the server: <see cref="Plan"/> only
/// sets the route and opens the Route Plan, where the pilot chooses ENGAGE AUTOPILOT or FLY MANUAL.
/// Type name: SDX2_SystemMap.RouteApi, in the assembly SDX2_SystemMap.
/// </summary>
public static class RouteApi
{
    /// <summary>Goes up when a member changes meaning; members are only ever added within a version.</summary>
    public const int Version = 1;

    /// <summary>The most stops in one call (the destination and eight waypoints).</summary>
    public const int MaxStops = RouteEstimate.MaxStops;

    /// <summary>False with no world, off SDX2, while the map is paused, or with no ship under control.</summary>
    public static bool Ready
    {
        get { try { return WorldGate.Active && !PlayGuard.Blocked && SidePreview.Snap.HasShip && DriveCheck.Ship != null; } catch { return false; } }
    }

    /// <summary>
    /// Plans the controlled ship → stops[0] → ... → the last stop with the map's detour settings and the Route Plan's
    /// limits (thrust, brake, top speed), as if the ship carried extraMassKg more. Doesn't change the map. etaS =
    /// seconds for all legs, waterL = litres burned (NaN when the drives' use isn't known), distanceM = metres along the
    /// path, warning = "" or what's wrong (too little water, ...). False when it can't plan (the numbers are then NaN and
    /// warning says why). About a millisecond a call; keep it to some tens of calls every few seconds.
    /// </summary>
    public static bool Estimate(Vector3D[] stops, double extraMassKg, out double etaS, out double waterL, out double distanceM, out string warning)
    {
        etaS = waterL = distanceM = double.NaN; warning = "";
        try
        {
            if (!Ready) { warning = "System Map has no ship to plan for."; return false; }
            if (!SidePreview.Estimate(stops, extraMassKg, out var r)) { warning = r.Warning; return false; }
            etaS = r.Eta; waterL = r.Water; distanceM = r.Distance; warning = r.Warning ?? "";
            return true;
        }
        catch (Exception e) { Plugin.LogThrottled("RouteApi.Estimate failed: " + e); warning = "System Map couldn't plan that route."; return false; }
    }

    /// <summary>
    /// Makes this the route in the map's planner: the last stop is the destination (set in Flip and Burn), the others
    /// waypoints in order, each under its name, and opens the full map with the Route Plan. Not while the autopilot is
    /// flying. False, with the reason in warning, if it couldn't; true with a warning when a waypoint was left out.
    /// title is shown in the notice ("PriceScout: ore run").
    /// </summary>
    public static bool Plan(string title, Vector3D[] stops, string[] names, out string warning)
    {
        warning = "";
        try
        {
            if (!Ready) { warning = "System Map has no ship to plan for."; return false; }
            return SidePreview.PlanStops(title, stops, names, out warning);
        }
        catch (Exception e) { Plugin.LogThrottled("RouteApi.Plan failed: " + e); warning = "System Map couldn't set that route."; return false; }
    }

    /// <summary>
    /// The ship as the map reads it: mass now (kg, with cargo), acceleration at full thrust (m/s²), water in the tanks
    /// and their capacity (L), and the fusion drives' water use at full thrust (L/s). 0 = not known. False with no ship.
    /// </summary>
    public static bool Ship(out double massKg, out double accel, out double waterL, out double waterCapL, out double waterRate)
    {
        massKg = accel = waterL = waterCapL = waterRate = 0;
        try
        {
            if (!Ready) return false;
            var s = SidePreview.Snap;
            massKg = SidePreview.ShipMass(); accel = s.MaxAccel; waterL = s.Water; waterCapL = s.WaterCap; waterRate = s.WaterRate;
            return true;
        }
        catch (Exception e) { Plugin.LogThrottled("RouteApi.Ship failed: " + e); return false; }
    }
}
