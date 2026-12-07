using System;
using System.Diagnostics;
using Sandbox.Game.GameSystems.TextSurfaceScripts;
using Sandbox.ModAPI.Ingame;
using VRage.Game.GUI.TextPanel;
using VRage.Game.ModAPI.Ingame;
using VRageMath;

namespace SDX2_SystemMap;

/// <summary>
/// The base of the map's other LCD scripts (beside "System Map: route"): the sprite frame, and the same rules as the
/// Virtual Displays apps: a note instead of the screen outside an SDX2 world and while the map is paused. They draw on
/// this PC only (the screen just stores the script's name); players without the plugin see a blank screen. Found by
/// the game with the route script (<see cref="RouteLcdRegister"/>).
/// </summary>
public abstract class MapLcdBase : MyTSSCommon
{
    private protected readonly SpriteCanvas canvas;
    private protected static readonly Stopwatch clock = Stopwatch.StartNew();

    protected MapLcdBase(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size)
    {
        canvas = new SpriteCanvas(surface);
    }

    private protected abstract string Title { get; }
    private protected abstract void Draw(Box box);

    public override void Run()
    {
        base.Run();
        try
        {
            using (var f = m_surface.DrawFrame())
            {
                var off = (m_surface.TextureSize - m_surface.SurfaceSize) / 2;
                var box = new Box(off.X, off.Y, m_surface.SurfaceSize.X, m_surface.SurfaceSize.Y);
                canvas.Begin(f);
                try
                {
                    canvas.Rect(box.X, box.Y, box.W, box.H, MapTheme.Current.Bg);
                    if (!WorldGate.Active) VdApps.Note(canvas, box, Title, "Not an SDX2 world");
                    else if (PlayGuard.Blocked && !PlayGuard.ViewOnly) VdApps.Note(canvas, box, Title, "Paused");
                    else Draw(box);
                }
                finally { canvas.End(); }
            }
        }
        catch (Exception e) { Plugin.LogThrottled("map screen failed: " + e.Message); }
    }
}

/// <summary>
/// "System Map: map" in an LCD's or a cockpit screen's Script list: the system map round your ship, following it,
/// with your route, turned as your map is (the "MAP - System map" virtual screen, on a block's screen). Each screen
/// keeps its own view; it starts framed as the map preview does.
/// </summary>
[MyTextSurfaceScript(Id, "System Map: map")]
public sealed class MapLcd : MapLcdBase
{
    public const string Id = "SDX2Map_Map";

    private readonly MapScene scene = new MapScene { Compact = true, Mini = true, TitleText = "SYSTEM MAP" };
    private double last;
    private bool framed;

    public override ScriptUpdate NeedsUpdate => ScriptUpdate.Update10;
    private protected override string Title => "SYSTEM MAP";

    public MapLcd(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size) { }

    private protected override void Draw(Box box)
    {
        double now = clock.Elapsed.TotalSeconds, dt = last > 0 ? Math.Min(0.25, now - last) : 0;
        last = now;
        var snap = SidePreview.Snap;
        scene.Snap = snap; scene.Path = SidePreview.Path; scene.Bends = SidePreview.Tracker.Bends; scene.Original = null;
        scene.Opt = Plugin.Settings.Options;
        scene.MouseX = scene.MouseY = float.NaN; scene.Help = "";
        scene.Cam.Setup(box.X, box.Y, box.W, box.H);
        if (!framed) { scene.Cam.Yaw = Plugin.Settings.Yaw; scene.Cam.Pitch = Plugin.Settings.Pitch; scene.FrameDefault(true); framed = true; }
        if (snap.HasShip) { scene.Cam.GoalTarget = snap.ShipPos; scene.Cam.Target = snap.ShipPos; }
        scene.Cam.Tick(dt);
        scene.Draw(canvas, box);
    }
}

/// <summary>
/// "System Map: route info" in an LCD's or a cockpit screen's Script list: the route's figures as a card
/// (destination, distance, time, speeds, flip point, water, the autopilot's state), as the "MAP - Route info"
/// virtual screen.
/// </summary>
[MyTextSurfaceScript(Id, "System Map: route info")]
public sealed class RouteInfoLcd : MapLcdBase
{
    public const string Id = "SDX2Map_Info";

    public override ScriptUpdate NeedsUpdate => ScriptUpdate.Update10;
    private protected override string Title => "ROUTE";

    public RouteInfoLcd(IMyTextSurface surface, IMyCubeBlock block, Vector2 size) : base(surface, block, size) { }

    private protected override void Draw(Box box) => VdApps.Info(canvas, box);
}
