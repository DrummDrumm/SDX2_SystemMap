using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProtogenVirtualDisplays.Api;
using VRage;
using VRage.Game.ModAPI;
using VRageMath;

namespace SDX2_SystemMap;

/// <summary>
/// The map's apps on the Virtual Displays plugin's in-cockpit screens: the system map following your ship, your route
/// north up (as the "System Map: route" LCD script) and a card of the route's figures. Optional: without Virtual
/// Displays nothing happens. Drawn on this PC only, from what the map already knows.
/// </summary>
internal static class VdApps
{
    public const string Name = "SDX2 System Map";
    public const string MapKey = "map.preview", RouteKey = "map.route", InfoKey = "map.info";
    private static VirtualDisplaysApi api;
    private static readonly GameCanvas canvas = new GameCanvas();
    private static readonly Stopwatch clock = Stopwatch.StartNew();

    private static readonly List<MyTuple<string, string, string>> apps = new List<MyTuple<string, string, string>>
    {
        new MyTuple<string, string, string>(MapKey, "MAP - System map", "The system map round your ship (follows it), with your route, as in the map preview"),
        new MyTuple<string, string, string>(RouteKey, "MAP - Route", "Your whole route seen from above, north up, framed to fit (as the System Map: route LCD script)"),
        new MyTuple<string, string, string>(InfoKey, "MAP - Route info", "The route's figures: destination, distance, time, top speed, flip point, water it needs and the autopilot's state"),
    };

    /// <summary>Listed outside an SDX2 world (where the map doesn't run): nothing.</summary>
    private static readonly List<MyTuple<string, string, string>> none = new List<MyTuple<string, string, string>>();

    /// <summary>A map per screen (each keeps its own camera).</summary>
    private sealed class View
    {
        public readonly MapScene Scene = new MapScene { Compact = true, Mini = true };
        public readonly List<V3> Frame = new List<V3>();
        public double Last;
        public bool Framed;
        /// <summary>The route view's wheel zoom on top of its framing: below 1 closer.</summary>
        public double Zoom = 1;
    }

    private static readonly Dictionary<(int, string), View> views = new Dictionary<(int, string), View>();

    public static void Load()
    {
        if (api != null) return;
        try
        {
            api = new VirtualDisplaysApi();
            api.Load(() =>
            {
                api.AddApps(Name, _ => WorldGate.Active ? apps : none, Draw); api.SetAppWheel(Name, Wheel);
            });
        }
        catch (Exception e) { Plugin.LogThrottled("Virtual Displays link failed: " + e.Message); api = null; }
    }

    public static void Unload()
    {
        try { api?.Unload(); } catch { }
        api = null;
        views.Clear();
    }

    private static bool Draw(IMyCubeBlock seat, string key, int slot, Vector4 rect, float opacity)
    {
        bool route = key == RouteKey, info = key == InfoKey;
        if (key != MapKey && !route && !info) return false;
        var box = new Box(rect.X, rect.Y, rect.Z, rect.W);
        if (box.W < 32 || box.H < 24) return true;
        canvas.PushClip(box.X, box.Y, box.W, box.H);
        try
        {
            if (!WorldGate.Active) Note(canvas, box, "SYSTEM MAP", "Not an SDX2 world");
            else if (PlayGuard.Blocked && !PlayGuard.ViewOnly) Note(canvas, box, "SYSTEM MAP", "Paused");
            else if (info) Info(canvas, box);
            else Map(box, slot, key, route);
        }
        catch (Exception e) { Plugin.LogThrottled("virtual screen draw failed: " + e.Message); }
        finally { canvas.PopClip(); }
        return true;
    }

    /// <summary>The mouse wheel over a map screen (Virtual Displays' cursor): up zooms in, down out.</summary>
    private static bool Wheel(IMyCubeBlock seat, string key, int slot, double notches)
    {
        if (key != MapKey && key != RouteKey) return false;
        if (!views.TryGetValue((slot, key), out var v)) return true;
        if (key == MapKey) v.Scene.Cam.Zoom(notches);
        else v.Zoom = Math.Max(0.01, Math.Min(20, v.Zoom * Math.Pow(0.82, notches)));
        return true;
    }

    internal static void Note(IMapCanvas canvas, Box b, string title, string msg)
    {
        var th = MapTheme.Current;
        float px = Math.Max(10, b.H / 12);
        canvas.Text(title, b.X + b.W / 2, b.Y + b.H / 2 - px * 1.4f, px, th.Accent, TextAnchor.Center);
        canvas.Text(msg, b.X + b.W / 2, b.Y + b.H / 2 + px * 0.2f, px * 0.8f, th.Dim, TextAnchor.Center);
    }

    private static void Map(Box box, int slot, string key, bool route)
    {
        if (!views.TryGetValue((slot, key), out var v))
        {
            if (views.Count > 12) views.Clear();
            views[(slot, key)] = v = new View();
            if (route) { v.Scene.Cam.TopDown = true; v.Scene.TitleText = "ROUTE  N UP"; }
            else v.Scene.TitleText = "SYSTEM MAP";
        }
        double now = clock.Elapsed.TotalSeconds, dt = v.Last > 0 ? Math.Min(0.25, now - v.Last) : 0;
        v.Last = now;
        var snap = SidePreview.Snap;
        var path = SidePreview.Path;
        var sc = v.Scene;
        sc.Snap = snap; sc.Path = path; sc.Bends = SidePreview.Tracker.Bends; sc.Original = null;
        sc.Opt = Plugin.Settings.Options;
        sc.MouseX = sc.MouseY = float.NaN; sc.Help = "";
        sc.Cam.Setup(box.X, box.Y, box.W, box.H);
        if (route)
        {
            v.Frame.Clear();
            if (path != null) v.Frame.AddRange(path.Points());
            if (snap.HasShip) v.Frame.Add(snap.ShipPos);
            if (path != null) foreach (var q in snap.Prediction) v.Frame.Add(q);
            if (path != null) sc.Cam.FrameFlat(v.Frame, 20e3, 1.3);
            else if (snap.HasShip) sc.Cam.FrameFlat(v.Frame, MapScene.ShipViewDistance);
            else { sc.Cam.GoalTarget = sc.Cam.Target = V3.Zero; sc.Cam.GoalDistance = sc.Cam.Distance = 6e7; }
            sc.Cam.GoalDistance = sc.Cam.Distance = Math.Max(OrbitCamera.MinDistance, Math.Min(OrbitCamera.MaxDistance, sc.Cam.Distance * v.Zoom));
        }
        else
        {
            if (!v.Framed) { sc.Cam.Yaw = Plugin.Settings.Yaw; sc.Cam.Pitch = Plugin.Settings.Pitch; sc.FrameDefault(true); v.Framed = true; }
            if (snap.HasShip) { sc.Cam.GoalTarget = snap.ShipPos; sc.Cam.Target = snap.ShipPos; }
            sc.Cam.Tick(dt);
        }
        sc.Draw(canvas, box);
    }

    /// <summary>The route card: title, then label / value rows.</summary>
    internal static void Info(IMapCanvas canvas, Box b)
    {
        var th = MapTheme.Current;
        var snap = SidePreview.Snap;
        var path = SidePreview.Path;
        var ap = AutopilotLink.Status;
        float pad = Math.Max(3, b.W / 40), titleH = Math.Max(12, b.H / 9), tpx = titleH * 0.6f;
        canvas.Rect(b.X, b.Y, b.W, titleH, th.PanelBg.WithAlpha(0.8f));
        canvas.Rect(b.X, b.Y + titleH - Math.Max(1, b.H / 200), b.W, Math.Max(1, b.H / 200), th.Accent.WithAlpha(0.7f));
        canvas.Text("ROUTE", b.X + pad, b.Y + (titleH - tpx) / 2, tpx, th.Accent);

        var rows = new List<(string Label, string Value, bool Warn)>();
        string speedNow = snap.HasShip ? Fmt.Speed(snap.ShipVel.Length) : "--";
        if (path == null)
        {
            rows.Add(("Destination", snap.FnbTargetName ?? "None picked", false));
            rows.Add(("", "Pick one in Flip and Burn's list (N)", false));
            rows.Add(("Speed", speedNow, false));
        }
        else
        {
            rows.Add(("Destination", MapScene.ShortName(path.TargetName), false));
            rows.Add(("Distance", Fmt.Dist(path.Distance), false));
            rows.Add(("Time", Fmt.Time(path.Eta), false));
            if (path.Waypoints.Count > 0) rows.Add(("Waypoints", Math.Min(path.Next, path.Waypoints.Count) + " / " + path.Waypoints.Count + " passed", false));
            double peak = 0, burn = 0;
            foreach (var leg in path.Legs) { peak = Math.Max(peak, leg.PeakSpeed); burn += leg.FuelBurn + leg.FuelBrake; }
            rows.Add(("Speed now / top", speedNow + " / " + Fmt.Speed(peak), false));
            if (path.Legs.Count > 0 && path.First.HasBurnPlan) rows.Add(("Flip at", Fmt.Dist(Math.Max(0, path.First.FlipAt)) + " along", false));
            double water = !double.IsNaN(snap.WaterUse) ? snap.WaterUse : snap.WaterRate > 0 ? burn * snap.WaterRate : double.NaN;
            if (!double.IsNaN(water))
                rows.Add(("Water needed / aboard", Litres(water) + " / " + Litres(snap.Water), snap.Water < water));
            if (path.Legs.Count > 0 && path.Final.TooFastToStop) rows.Add(("Warning", "Too fast to stop there", true));
        }
        if (ap != null && ap.State != "idle")
            rows.Add(("Autopilot", ap.Flying ? "Flying" + (ap.Count > 0 ? " " + ap.Wp + "/" + ap.Count : "") : ap.Manual ? "Manual (route held)" : ap.State, false));

        float y = b.Y + titleH + pad * 0.6f;
        int n = Math.Max(7, rows.Count);
        float rowH = (b.Bottom - y - pad * 0.5f) / n, px = Math.Min(rowH * 0.62f, b.H / 13);
        foreach (var r in rows)
        {
            float ty = y + (rowH - px) / 2;
            if (r.Label.Length > 0) canvas.Text(r.Label, b.X + pad, ty, px, th.Dim);
            canvas.Text(r.Value, b.Right - pad, ty, px, r.Warn ? th.Warn : th.Text, TextAnchor.Right);
            y += rowH;
        }
    }


    private static string Litres(double l)
    {
        if (double.IsNaN(l)) return "--";
        if (l >= 1e6) return Fmt.Num(l / 1e6, "0.00") + " ML";
        if (l >= 1e4) return Fmt.Num(l / 1000, "0.0") + " kL";
        return Fmt.Num(l, "#,0") + " L";
    }
}
