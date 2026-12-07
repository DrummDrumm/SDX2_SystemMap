using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace SDX2_SystemMap;

/// <summary>
/// The interactive map of the second screen: its own view, touch and mouse, the buttons down its side, the Route Plan
/// with the list of places, and the yes/no questions a click there raises, for the second screen's window
/// (<see cref="SecondScreen"/>). It draws into a <see cref="DrawList"/>.
/// Touch: drag orbit, pinch zoom, two fingers move pan / twist turn, tap focus, hold then let go: set the destination;
/// the TAP button makes a tap set the destination or add / remove waypoints. A mouse works as in the full map.
/// </summary>
internal sealed class MapSurface
{
    public readonly MapScene Scene = new MapScene();
    private readonly MapMouse mouse = new MapMouse();
    private readonly TouchGestures touch = new TouchGestures();
    private readonly PanelUi ui = new PanelUi();
    private readonly HeadingFollow heading = new HeadingFollow();
    private double lastTouch = -10, toastUntil, clearArmedUntil;
    private bool framed, showControls, layers, hidden, uiGrab;
    private string toast;
    private Box controls, bar;
    // the mouse
    private float mx = float.NaN, my = float.NaN, px, py;
    private bool mLeft, mRight;
    private float pinchPan;

    /// <summary>Following the ship (the window shares it with the side preview).</summary>
    private readonly Func<bool> getFollow;
    private readonly Action<bool> setFollow;
    /// <summary>The window's full-screen switch (null: no such button).</summary>
    public Func<bool> Full;
    public Action<bool> SetFull;
    /// <summary>Shift held on the keyboard (a mouse's Shift+click).</summary>
    public Func<bool> Shift = () => false;
    /// <summary>The help lists the mouse too.</summary>
    public bool MouseHelp = true;

    /// <summary>The surface drawing its frame now (a click there asks its questions there).</summary>
    public static MapSurface Current { get; private set; }

    private bool follow { get => getFollow(); set => setFollow(value); }
    private bool Turning => follow && Plugin.Settings.FollowHeading;

    public MapSurface(Func<bool> getFollow, Action<bool> setFollow)
    {
        this.getFollow = getFollow; this.setFollow = setFollow;
        mouse.Toast = Toast;
        mouse.Following = () => follow;
        mouse.Unfollow = () => follow = false;
        mouse.Heading = heading;
        mouse.Turning = () => Turning;
        mouse.Destination = _ => showControls = true;
    }

    /// <summary>Opened again: framed afresh, nothing held, the view turned as the side preview's.</summary>
    public void Reset()
    {
        framed = false; showControls = false; touch.Clear(); mouse.Reset(Scene); mLeft = mRight = false;
        Scene.Cam.Yaw = SidePreview.Camera.Yaw; Scene.Cam.Pitch = SidePreview.Camera.Pitch;
    }

    /// <summary>Not drawing the map (out of the seat, paused): fingers and buttons let go.</summary>
    public void Drop(ConcurrentQueue<WinInput> inputs)
    {
        if (inputs != null) while (inputs.TryDequeue(out _)) { }
        touch.Clear(); mouse.Reset(Scene); mLeft = mRight = false;
    }

    public bool Touching => touch.Touching;
    public double LastTouch => lastTouch;

    public void Toast(string text) { toast = text; toastUntil = Plugin.Now + 4; }

    /// <summary>The game's HUD notices (autopilot engaged, errors) shown here too.</summary>
    public void Echo(string text, bool ok)
    {
        if (string.IsNullOrEmpty(text)) return;
        toast = text; toastUntil = Plugin.Now + (ok ? 4 : 7);
    }

    // ------------------------------------------------------------ questions
    private sealed class Prompt { public string Caption, Text, Yes, No; public Action<bool> Done; }
    private Prompt prompt;

    /// <summary>A yes/no question from a click on this surface, asked over its map.</summary>
    public void Ask(string caption, string text, string yes, string no, Action<bool> done)
    {
        Answer(false); // (one at a time: an older one is answered no)
        prompt = new Prompt { Caption = caption, Text = text, Yes = yes, No = no, Done = done };
    }

    public void Answer(bool yes)
    {
        var p = prompt;
        prompt = null;
        if (p == null) return;
        try { p.Done(yes); } catch (Exception e) { Plugin.LogThrottled("second screen answer failed: " + e); }
    }

    /// <summary>The question over the map; its two buttons answer it.</summary>
    private void DrawPrompt(DrawList c, Box box)
    {
        var p = prompt;
        float px = Math.Max(15f, box.H / 46f), pad = px * 1.1f, w = Math.Min(box.W * 0.86f, px * 34);
        var lines = WrapText(c, p.Text, px * 0.9f, w - pad * 2);
        float lh = px * 1.25f, bh = px * 2.1f;
        float h = PanelStyle.HeaderH(px) + pad * 0.6f + lines.Count * lh + pad + bh + pad;
        var b = new Box(box.X + (box.W - w) / 2, box.Y + Math.Max(px, (box.H - h) / 2), w, h);
        c.Rect(box.X, box.Y, box.W, box.H, MapColor.Rgb(0x000000, 140));
        PanelStyle.Frame(c, b, px / 12f, px, p.Caption.ToUpperInvariant(), null, AutopilotPanel.Panel);
        float y = b.Y + PanelStyle.HeaderH(px) + pad * 0.6f;
        foreach (var l in lines) { c.Text(l, b.X + pad, y, px * 0.9f, AutopilotPanel.Text); y += lh; }
        y += pad;
        float bw = (w - pad * 2 - px) / 2;
        bool yes = ui.Button(new Box(b.X + pad, y, bw, bh), p.Yes, px, AutopilotPanel.Go);
        bool no = ui.Button(new Box(b.X + pad + bw + px, y, bw, bh), p.No, px, AutopilotPanel.Dim);
        if (yes || no) Answer(yes);
    }

    private static List<string> WrapText(DrawList c, string text, float px, float width)
    {
        var lines = new List<string>();
        foreach (var para in (text ?? "").Split('\n'))
        {
            string line = "";
            foreach (var word in para.Split(' '))
            {
                string t = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && c.TextWidth(t, px) > width) { lines.Add(line); line = word; }
                else line = t;
            }
            lines.Add(line);
        }
        return lines;
    }

    // ------------------------------------------------------------ a frame
    /// <summary>One frame: the waiting input (live: false = look only), then the map and its buttons.</summary>
    public void Frame(DrawList c, Box box, double now, double dt, bool live, ConcurrentQueue<WinInput> inputs)
    {
        Current = this;
        try { DoFrame(c, box, now, dt, live, inputs); }
        finally { Current = null; }
    }

    private void DoFrame(DrawList c, Box box, double now, double dt, bool live, ConcurrentQueue<WinInput> inputs)
    {
        var scene = Scene;
        scene.Snap = SidePreview.Snap; scene.Path = SidePreview.Path; scene.Bends = SidePreview.Tracker.Bends; scene.Original = SidePreview.FlownRoute;
        scene.Opt = Plugin.Settings.Options;
        scene.Cam.Setup(box.X, box.Y, box.W, box.H);
        if (!framed) { scene.FrameDefault(true); framed = true; }

        // ---- input
        var m = new MouseInput();
        bool sawLeft = false, sawRight = false, any = false;
        if (live && inputs != null)
            while (inputs.TryPeek(out var e))
            {
                // one press or release per button per frame: a fast click's release waits for the next one
                if (e.Kind == WinInput.K.MouseDown || e.Kind == WinInput.K.MouseUp)
                {
                    if (e.Id == 0 ? sawLeft : sawRight) break;
                    if (e.Id == 0) sawLeft = true; else sawRight = true;
                }
                inputs.TryDequeue(out e);
                any = true;
                switch (e.Kind)
                {
                    case WinInput.K.TouchDown: touch.Down(e.Id, e.X, e.Y, now); lastTouch = now; break;
                    case WinInput.K.TouchMove: touch.Move(e.Id, e.X, e.Y); lastTouch = now; break;
                    case WinInput.K.TouchUp: case WinInput.K.TouchLost: touch.Up(e.Id, e.X, e.Y); lastTouch = now; break;
                    case WinInput.K.MouseMove: mx = e.X; my = e.Y; break;
                    case WinInput.K.MouseDown:
                        mx = e.X; my = e.Y;
                        if (e.Id == 0) { mLeft = m.NewLeft = true; } else { mRight = m.NewRight = true; }
                        break;
                    case WinInput.K.MouseUp:
                        mx = e.X; my = e.Y;
                        if (e.Id == 0) { mLeft = false; m.LeftReleased = true; } else { mRight = false; m.RightReleased = true; }
                        break;
                    case WinInput.K.Wheel: m.Notches += e.Delta / 120.0; break;
                }
            }
        if (any) PlayGuard.NoteInput(now);
        var tf = live ? touch.Step(now) : new TouchFrame { X = float.NaN, Y = float.NaN, Spread = 1 };
        bool fingers = touch.Touching || now - lastTouch < 0.3;
        float x, y;
        if (fingers)
        {
            x = tf.X; y = tf.Y;
            m = new MouseInput { Left = tf.Left, NewLeft = tf.NewLeft, LeftReleased = tf.LeftReleased, Right = tf.Right, NewRight = tf.NewRight, RightReleased = tf.RightReleased, Shift = tf.Shift };
        }
        else
        {
            x = mx; y = my;
            m.Left = mLeft; m.Right = mRight; m.Shift = Shift();
        }
        scene.HoverReach = now - lastTouch < 5 ? 24 : 10;
        mouse.ClickSlop = fingers ? TouchGestures.TapSlop : 6;
        if (!float.IsNaN(x)) { px = x; py = y; }
        if (tf.Cancel) mouse.Reset(scene);

        // two fingers: pinch, pan, twist
        if (tf.Spread != 1 && tf.Spread > 0)
        {
            scene.Cam.Zoom(Math.Log(tf.Spread) / -Math.Log(0.82));
            scene.Cam.Distance = scene.Cam.GoalDistance;
        }
        if (touch.Pinching)
        {
            pinchPan += Math.Abs(tf.PanX) + Math.Abs(tf.PanY);
            if (pinchPan > 24 && (tf.PanX != 0 || tf.PanY != 0))
            {
                scene.Cam.Pan(tf.PanX, tf.PanY);
                if (follow) { follow = false; Toast("Follow ship: off (panned)"); }
            }
            if (tf.Twist != 0) { scene.Cam.Orbit(tf.Twist, 0); if (Turning) heading.Turned(tf.Twist); }
        }
        else pinchPan = 0;

        // a press on the buttons or the autopilot controls stays with them until let go
        bool down = m.Left || m.Right, pressed = m.NewLeft || m.NewRight, released = m.LeftReleased || m.RightReleased;
        bool overUi = prompt != null || !float.IsNaN(x) && (controls.W > 0 && controls.Contains(x, y) || bar.W > 0 && bar.Contains(x, y) || destBox.W > 0 && destBox.Contains(x, y));
        if (pressed) uiGrab = overUi;
        bool toUi = uiGrab || overUi && !down && !released;
        if (live && (uiGrab || overUi)) mouse.Handle(scene, new MouseInput(), px, py, false);
        else if (live) mouse.Handle(scene, m, px, py, !float.IsNaN(x) || mouse.Busy);
        if (tf.HoldStarted)
            Toast(scene.Hovered is Pick hp && hp.Kind != "Your ship" ? "Let go: set " + hp.Name + " as destination" : "Hold on a world, station or GPS: set destination");

        if (follow && scene.Snap.HasShip) { scene.Cam.GoalTarget = scene.Snap.ShipPos; scene.Cam.Target = scene.Snap.ShipPos; }
        if (Turning && scene.Snap.HasShip) heading.Update(scene.Cam, scene.Snap.ShipVel, scene.Snap.ShipFwd, dt);
        scene.Cam.Tick(dt);
        scene.MouseX = toUi || float.IsNaN(x) ? float.NaN : x; scene.MouseY = toUi || float.IsNaN(x) ? float.NaN : y;
        scene.Help = Help;

        // ---- draw
        bool wanted = MapControls.Prepare(scene, showControls, now, out bool card) && live;
        if (!live) scene.ControlsHeight = null;
        scene.Draw(c, box);
        ui.Input(c, toUi ? x : float.NaN, toUi ? y : float.NaN, toUi && down, toUi && pressed, toUi && released);
        if (released) uiGrab = false;
        controls = default;
        if (prompt != null) { bar = default; DrawPrompt(c, box); }
        else if (wanted)
        {
            controls = MapControls.Draw(ui, scene, box, card, now, out bool manual);
            if (manual) showControls = false;
        }
        destBox = toolKeep = default;
        if (prompt == null && live && showControls && destList) DrawDestinations(box, controls, card, now);
        if (prompt == null) bar = live ? Toolbar(box, now) : default;
        if (toast != null && now < toastUntil)
        {
            float tpx = Math.Max(16f, box.H / 45f);
            tpx = Math.Min(tpx, box.W * 0.9f / Math.Max(1f, c.TextWidth(toast, 1) + 2)); // a long notice fits the width
            float tw = c.TextWidth(toast, tpx) + tpx * 2;
            c.Rect((box.W - tw) / 2, box.H * 0.12f, tw, tpx * 1.8f, MapColor.Rgb(0x0A121C, 230));
            c.Text(toast, box.W / 2, box.H * 0.12f + tpx * 0.38f, tpx, MapColor.Rgb(0xD8E6F0), TextAnchor.Center);
        }
    }

    private string Help
    {
        get
        {
            const string s = MapScene.Sep;
            string t = "TOUCH|Drag orbit" + s + "Pinch zoom" + s + "Two fingers pan / turn" + s + "Tap focus" + s + "Hold set destination" + s
                    + "TAP button: tap mode (" + TapName + ")" + s + "Drag waypoint: move";
            if (MouseHelp)
                t += "\n" + "MOUSE|Drag orbit" + s + "Right-drag pan" + s + "Wheel zoom" + s + "Click focus" + s + "Shift+click set destination" + s + "Shift+right-click add / remove waypoint" + s + "Right-click destination: clear route";
            return t;
        }
    }

    private bool destList = true; // the list of places beside the Route Plan (CLOSE hides it until ROUTE PLAN is pressed again)
    private int destPage;
    private Box destBox, toolKeep; // where the list was drawn; what the side buttons keep clear of (the list, with the editor beside it)
    private double planAfterPick; // a place was picked here: open the Route Plan once its route is worked out
    private List<DestinationList.Entry> destItems;
    private double destBuilt = -1;

    /// <summary>
    /// The places to fly to, beside the Route Plan (Flip and Burn's own N list is drawn in the game's window and can't
    /// be shown here): a pick sets the destination, or adds a waypoint while ADD WAYPOINT is on. What the side
    /// buttons keep clear of is left in toolKeep.
    /// </summary>
    private void DrawDestinations(Box box, Box plan, bool card, double now)
    {
        if (destItems == null || now - destBuilt > 2) { destItems = DestinationList.Build(Scene.Snap); destBuilt = now; }
        float cpx = Math.Max(14f, box.H / 52f), w = cpx * 19, gap = cpx * 0.6f;
        float y = box.Y + box.H * 0.06f, h = box.H * 0.86f;
        bool editor = plan.W > 0 && !card;
        // beside the route editor, towards the middle; with no editor up, where it would stand
        float x = editor ? (Scene.PanelOnRight ? plan.Right + gap : plan.X - gap - w)
            : box.X + (Scene.PanelOnRight ? cpx : box.W - cpx - w);
        var hit = DestinationList.Draw(ui, destItems, x, y, w, h, cpx, Scene.Snap, SidePreview.Path?.TargetName, SidePreview.AddingWaypoint, ref destPage);
        if (hit.Close) destList = false;
        if (hit.Picked >= 0)
        {
            var e = destItems[hit.Picked];
            bool adding = SidePreview.AddingWaypoint;
            Toast(SidePreview.SetDestination(e.Name, e.Kind, e.Pos, e.Detail));
            if (!adding) planAfterPick = now + 3;
        }
        if (planAfterPick > 0)
        {
            if (now > planAfterPick || SidePreview.MapEditorOpen) planAfterPick = 0;
            else if (SidePreview.Path != null && SidePreview.MapAutopilotKey() == null) planAfterPick = 0;
        }
        destBox = toolKeep = hit.Panel;
        if (!editor) return;
        float l = Math.Min(plan.X, hit.Panel.X), t = Math.Min(plan.Y, hit.Panel.Y);
        toolKeep = new Box(l, t, Math.Max(plan.Right, hit.Panel.Right) - l, Math.Max(plan.Bottom, hit.Panel.Bottom) - t);
    }

    private string TapName => touch.Mode == TapMode.Focus ? "focus" : touch.Mode == TapMode.Destination ? "set destination" : "add / remove waypoint";

    /// <summary>The buttons down the side away from the route panel (and clear of the route editor); returns their box.</summary>
    private Box Toolbar(Box box, double now)
    {
        var o = Plugin.Settings.Options;
        var scene = Scene;
        float bpx = Math.Max(15f, box.H / 48f), bh = bpx * 2.3f, gap = bpx * 0.45f;
        var main = new List<(string Text, bool On, Action Act)>();
        if (hidden) main.Add(("TOOLS", false, () => hidden = false));
        else
        {
            main.Add(("TAP: " + (touch.Mode == TapMode.Focus ? "FOCUS" : touch.Mode == TapMode.Destination ? "DESTINATION" : "WAYPOINTS"), touch.Mode != TapMode.Focus, () =>
            {
                touch.Mode = (TapMode)(((int)touch.Mode + 1) % 3);
                Toast(touch.Mode == TapMode.Focus ? "Tap: focus (hold: set destination)"
                    : touch.Mode == TapMode.Destination ? "Tap: set destination"
                    : "Tap: add or remove a waypoint. Drag: place above or below");
            }));
            main.Add(("FOLLOW SHIP", follow, () =>
            {
                follow = !follow;
                var sn = SidePreview.Snap;
                if (follow && sn.HasShip) scene.Cam.FlyTo(sn.ShipPos, Math.Min(scene.Cam.GoalDistance, MapScene.ShipViewDistance));
                Toast(!follow ? "Follow ship: off" : sn.HasShip ? "Follow ship: on" : "Follow ship: on (sit in a cockpit)");
            }));
            main.Add(("TURN WITH SHIP", Plugin.Settings.FollowHeading, () =>
            {
                Plugin.Settings.FollowHeading = !Plugin.Settings.FollowHeading; heading.Offset = 0; Plugin.SaveSettings();
                Toast(Plugin.Settings.FollowHeading ? "Turn with ship: on (when following)" : "Turn with ship: off");
            }));
            main.Add(("FRAME ROUTE", false, () => { follow = false; scene.FrameDefault(false); }));
            main.Add(("WHOLE SYSTEM", false, () => { follow = false; scene.Cam.FlyTo(V3.Zero, 6e7); }));
            // the Route Plan, with the list of places to pick from beside it (with no route yet: the list alone)
            main.Add(("ROUTE PLAN", showControls, () =>
            {
                var why = SidePreview.MapAutopilotKey();
                if (why != null && SidePreview.Path != null) Toast(why);
                showControls = destList = true;
            }));
            main.Add(("RE-PLAN", false, () =>
            {
                bool back = SidePreview.Tracker.Skipped.Count > 0; SidePreview.Replan(true);
                Toast("Route re-planned" + (back ? " (removed detours restored)." : "."));
            }));
            main.Add(("DETOURS", Plugin.Settings.AvoidBodies, () =>
            {
                Plugin.Settings.AvoidBodies = !Plugin.Settings.AvoidBodies; SidePreview.Replan();
                Toast(Plugin.Settings.AvoidBodies ? "Detours: on" : "Detours: off (straight line)");
            }));
            bool armed = now < clearArmedUntil;
            main.Add((armed ? "TAP AGAIN: CLEAR" : "CLEAR ROUTE", armed, () =>
            {
                if (now < clearArmedUntil) { clearArmedUntil = 0; Toast(SidePreview.ClearRoute()); }
                else clearArmedUntil = now + 3;
            }));
            main.Add(("LAYERS", layers, () => layers = !layers));
            if (Full != null && SetFull != null) { bool full = Full(); main.Add((full ? "WINDOW" : "FULL SCREEN", false, () => SetFull(!full))); }
            main.Add(("HIDE", false, () => { hidden = true; layers = false; }));
        }
        var side = new List<(string Text, bool On, Action Act)>();
        if (layers && !hidden)
        {
            side.Add(("GRID", o.Grid, () => o.Grid = !o.Grid));
            side.Add(("ORBITS", o.Orbits, () => o.Orbits = !o.Orbits));
            side.Add(("SECTORS", o.Sectors, () => o.Sectors = !o.Sectors));
            side.Add(("STATIONS", o.Stations, () => o.Stations = !o.Stations));
            side.Add(("GPS", o.Gps, () => o.Gps = !o.Gps));
            side.Add(("LABELS", o.Labels, () => o.Labels = !o.Labels));
            side.Add(("MOONS", o.Moons, () => o.Moons = !o.Moons));
            side.Add(("SHIP ROUTES", o.Routes, () => o.Routes = !o.Routes));
            side.Add(("SIGNAL CONE", o.Cone, () => o.Cone = !o.Cone));
            side.Add(("COPY SHARE CODE", false, () => Toast(FleetRoutes.CopyCode(out _))));
            side.Add(("IMPORT SHARE CODE", false, () => Toast(FleetRoutes.ImportClipboard(out _))));
            side.Add(("THEME: " + MapTheme.Current.Name.ToUpperInvariant(), false, () => Toast(MapScreen.NextTheme())));
        }
        float colW = 0;
        foreach (var b in main) colW = Math.Max(colW, ui.C.TextWidth(b.Text, bpx));
        foreach (var b in side) colW = Math.Max(colW, ui.C.TextWidth(b.Text, bpx));
        colW += bpx * 2.4f;
        // the side away from the route panel; beside the route editor when that stands there
        bool right = !scene.PanelOnRight;
        float top = Math.Max(scene.TitleBottom, box.Y) + gap * 2, edge = gap * 2;
        float x = right ? box.Right - edge - colW : box.X + edge;
        var keep = toolKeep.W > 0 ? toolKeep : controls;
        if (keep.W > 0 && keep.X < x + colW && keep.Right > x) x = right ? keep.X - gap - colW : keep.Right + gap;
        float sx = right ? x - gap - colW : x + colW + gap;
        var all = new Box(x, top, colW, 0);
        Action act = null;
        float yy = top;
        foreach (var b in main)
        {
            if (ui.Button(new Box(x, yy, colW, bh), b.Text, bpx, AutopilotPanel.Go, b.On)) act = b.Act;
            yy += bh + gap;
        }
        all.H = yy - top;
        yy = top;
        foreach (var b in side)
        {
            if (ui.Button(new Box(sx, yy, colW, bh), b.Text, bpx, AutopilotPanel.Go, b.On)) act = b.Act;
            yy += bh + gap;
        }
        if (side.Count > 0) { float l = Math.Min(x, sx); all = new Box(l, top, colW * 2 + gap, Math.Max(all.H, yy - top)); }
        act?.Invoke();
        return all;
    }
}
