using System;
using System.Collections.Generic;

namespace SDX2_SystemMap;

/// <summary>
/// What a route through some stops would cost, planned as the map plans its own (detours round worlds, grids and
/// fields, stops short of stations, the route's thrust, brake and speed limits), without touching the route on the
/// map: for other plugins (<c>RouteApi</c>) weighing one trip against another.
/// </summary>
public static class RouteEstimate
{
    public struct Result
    {
        /// <summary>Seconds for every leg (burn, coast, brake), metres along the path, litres of water (NaN: unknown drives).</summary>
        public double Eta, Distance, Water;
        /// <summary>"" = fine; else what to tell the pilot (too little water, ...).</summary>
        public string Warning;
        public RoutePath Path;
    }

    /// <summary>The most stops in one route: the destination and the map's eight waypoints.</summary>
    public const int MaxStops = 9;

    /// <summary>
    /// Plans ship → stops[0] → ... → the last stop. like = the map's own tracker (its detour settings, obstacles and
    /// limits are copied); accel = the ship's acceleration at full thrust now, massKg its mass (0 = unknown: the extra
    /// mass is then ignored), extraMassKg = cargo it would carry; water in litres, rate = the drives' use at full thrust
    /// (L/s; 0 = unknown). False (with why in Warning) when it can't be planned.
    /// </summary>
    public static bool Make(RouteTracker like, IList<V3> stops, V3 ship, V3 velocity, double accel, double maxSpeed,
        double massKg, double extraMassKg, double water, double waterCap, double rate, out Result r)
    {
        r = new Result { Eta = double.NaN, Distance = double.NaN, Water = double.NaN, Warning = "" };
        if (stops == null || stops.Count == 0) { r.Warning = "No stops."; return false; }
        if (stops.Count > MaxStops) { r.Warning = MaxStops + " stops at most."; return false; }
        if (!(accel > 0)) { r.Warning = "No working drives."; return false; }
        foreach (var s in stops) if (double.IsNaN(s.X + s.Y + s.Z) || double.IsInfinity(s.X + s.Y + s.Z)) { r.Warning = "A stop has no position."; return false; }
        if (massKg > 0 && extraMassKg > 0) accel *= massKg / (massKg + extraMassKg);

        var t = new RouteTracker
        {
            Avoid = like.Avoid, AvoidFields = like.AvoidFields, Clearance = like.Clearance, ArriveRadius = like.ArriveRadius,
            Obstacles = like.Obstacles, AccelScale = like.AccelScale, BrakeScale = like.BrakeScale, SpeedCap = like.SpeedCap, Curved = like.Curved,
        };
        int n = stops.Count;
        t.Update("Stop " + n, stops[n - 1], true, ship, velocity, accel, maxSpeed);
        for (int i = 0; i < n - 1; i++)
            if (!t.AddUser("Stop " + (i + 1), stops[i])) { r.Warning = "Stop " + (i + 1) + " is at the same place as another stop."; return false; }
        t.Update("Stop " + n, stops[n - 1], true, ship, velocity, accel, maxSpeed);
        var p = t.Path;
        if (p == null || double.IsNaN(p.Eta) || double.IsInfinity(p.Eta)) { r.Warning = "No route found."; return false; }
        r.Path = p; r.Eta = p.Eta; r.Distance = p.Distance;
        if (rate > 0)
        {
            r.Water = RouteFuel.Litres(p, accel, rate);
            if (waterCap > 0 && r.Water > water) r.Warning = "Not enough water: needs " + RouteFuel.Volume(r.Water) + ", has " + RouteFuel.Volume(water) + ".";
            else if (RouteFuel.Low(water, waterCap, r.Water))
                r.Warning = "Low water: leaves " + Fmt.Num(RouteFuel.LeftAfter(water, waterCap, r.Water) * 100, "0") + " % in the tanks.";
        }
        return true;
    }
}
