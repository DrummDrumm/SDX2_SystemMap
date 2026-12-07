using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace SDX2_SystemMap;

/// <summary>
/// The full map on a second screen (setting "Map on a second screen", or its key): a window of its own
/// (<see cref="MapWindow"/>) showing the same map as the full map, with its own view, and the same route and autopilot
/// controls. The game thread draws it here (30 frames a second at most) into a <see cref="DrawList"/>; the window plays
/// it back on its own thread.
/// Touch: drag orbit, pinch zoom, two fingers move pan / twist turn, tap focus, hold then let go: set the destination;
/// the TAP button makes a tap set the destination or add / remove waypoints. A mouse on that screen works as in the
/// full map (Shift+click and so on). The buttons down its side do what the full map's keys do.
/// </summary>
internal static class SecondScreen
{
    private const double FrameTime = 1 / 30.0;
    private static MapWindow win;
    /// <summary>The map, touch and buttons.</summary>
    private static readonly MapSurface surface = new MapSurface(() => Plugin.Settings.PreviewFollow, v => Plugin.Settings.PreviewFollow = v)
    {
        Full = () => win != null && win.Full,
        SetFull = f => win?.SetFull(f),
        Shift = () => MapWindow.ShiftHeld,
    };
    private static GdiCanvas measurer;
    private static Func<string, float, float> measure;
    private static double lastFrame;
    private static bool opening, closedHere;

    public static bool IsOpen => win != null && !win.Gone;

    /// <summary>The setting / key: open or close it (saved, so it comes back with the next world).</summary>
    public static void Set(bool on)
    {
        Plugin.Settings.SecondScreen = on;
        Plugin.SaveSettings();
        if (on) { closedHere = false; Open(); }
        else Close();
    }

    public static void Toggle()
    {
        Set(!IsOpen);
        SidePreview.Notify(IsOpen ? "Second screen: on" + (win.Full ? "" : " (one monitor: windowed)") : Plugin.Settings.SecondScreen ? "Second screen: can't open a window" : "Second screen: off");
    }

    /// <summary>The monitors, for the setting: "Auto" then each screen.</summary>
    public static List<string> ScreenNames()
    {
        var l = new List<string> { "Auto (the last one it was on)" };
        try
        {
            var all = Screen.AllScreens;
            for (int i = 0; i < all.Length; i++) l.Add("Screen " + (i + 1) + ": " + all[i].Bounds.Width + "x" + all[i].Bounds.Height + (all[i].Primary ? " (main)" : ""));
        }
        catch { }
        return l;
    }

    private static void Open()
    {
        if (IsOpen || opening) return;
        opening = true;
        try
        {
            // the monitor it was last on (moved there, or opened there), if it's still connected; else the one picked
            // in the settings; else the first that isn't the main one
            var all = Screen.AllScreens;
            int pick = Plugin.Settings.SecondScreenMonitor;
            string was = Plugin.Settings.SecondScreenLast;
            Screen s = null;
            if (!string.IsNullOrEmpty(was)) foreach (var a in all) if (a.DeviceName == was) { s = a; break; }
            s ??= pick >= 1 && pick <= all.Length ? all[pick - 1] : null;
            if (s == null) foreach (var a in all) if (!a.Primary) { s = a; break; }
            s ??= Screen.PrimaryScreen;
            // as it was last: filling the monitor or a normal window (the first time: a window on the main monitor, filling any other)
            string mode = Plugin.Settings.SecondScreenMode;
            win = MapWindow.Start(s.Bounds, mode == "full" || (mode != "window" && !s.Primary), Plugin.Settings.SecondScreenWindow);
            seen = s.DeviceName;
            if (win == null) { Plugin.Log("second screen: the window didn't start"); return; }
            lastFrame = 0; surface.Reset();
            measurer ??= GdiCanvas.Measurer();
            measure ??= measurer.TextWidth;
        }
        catch (Exception e) { Plugin.Log("second screen failed to open: " + e); win = null; }
        finally { opening = false; }
    }

    private static void Close()
    {
        surface.Answer(false); // a question left open here would hold the autopilot's pop-ups shut
        win?.CloseSoon();
        win = null;
        try { AppDomain.CurrentDomain.SetData(MapNote, null); } catch { }
    }

    // Sharing the monitor with Damage Control's second screen. The two plugins don't know each other's code: each
    // leaves a short note in the process. This one says which monitor its window is on and whether it fills it
    // ("device|1 or 0|ticks"); Damage Control says which monitor and how wide a strip it wants
    // ("device|side|pixels|ticks"). While this window fills that monitor it leaves the strip free.
    private const string MapNote = "Protogen.SecondScreen.Map", SideNote = "Protogen.SecondScreen.Side";
    private static double nextShare;

    private static void Share(double now)
    {
        if (now < nextShare) return;
        nextShare = now + 0.5;
        try
        {
            string d = win.Display ?? "";
            long ticks = DateTime.UtcNow.Ticks;
            AppDomain.CurrentDomain.SetData(MapNote, d + "|" + (win.Full ? "1" : "0") + "|" + ticks);
            string side = ""; int px = 0;
            var p = (AppDomain.CurrentDomain.GetData(SideNote) as string)?.Split('|');
            // (a note older than a few seconds: that window has gone)
            if (p != null && p.Length >= 4 && p[0] == d && int.TryParse(p[2], out int want) && long.TryParse(p[3], out long t)
                && Math.Abs(ticks - t) < TimeSpan.TicksPerSecond * 4) { side = p[1]; px = want; }
            win.Reserve(side, px);
        }
        catch { }
    }

    /// <summary>The world is closing: the window goes, the setting stays (it opens again with the next world).</summary>
    public static void Reset() { Close(); closedHere = false; }

    /// <summary>
    /// A yes/no question from a click on the second screen (engage with the drives off, low water,
    /// take control...): asked there, over the map, instead of in the game window. False when the click came from elsewhere.
    /// </summary>
    public static bool Ask(string caption, string text, string yes, string no, Action<bool> done)
    {
        var s = MapSurface.Current;
        if (s == null) return false;
        s.Ask(caption, text, yes, no, done);
        return true;
    }

    /// <summary>The game's HUD notices (autopilot engaged, errors, pop-ups to answer) shown on the second screens too.</summary>
    public static void Echo(string text, bool ok)
    {
        if (IsOpen) surface.Echo(text, ok);
    }

    /// <summary>Every frame, from Plugin.Update (also while paused: it then says so).</summary>
    public static void Update(double now)
    {
        if (!PlayGuard.Blocked && Binds.SecondScreen.Pressed()) Toggle();
        if (win == null)
        {
            if (Plugin.Settings.SecondScreen && !closedHere && WorldGate.Active) { Open(); if (win == null) closedHere = true; }
            return;
        }
        if (win.Gone)
        {
            // closed with its own close button (or Alt+F4): the setting goes off
            win = null; closedHere = true;
            try { AppDomain.CurrentDomain.SetData(MapNote, null); } catch { }
            Plugin.Settings.SecondScreen = false; Plugin.SaveSettings();
            return;
        }
        if (now - lastFrame < FrameTime) return;
        Remember();
        RememberWindow();
        Share(now);
        if (PlayGuard.ViewOnly && !win.Inputs.IsEmpty)
        {
            PlayGuard.NoteInput(now); // a touch here is input too: back from AFK, and the queue is read next frame
            return;
        }
        var list = win.TakeFree();
        if (list == null) return; // the window is still drawing the last one
        double dt = lastFrame == 0 ? 0 : Math.Min(0.2, now - lastFrame);
        lastFrame = now;
        int w = win.ClientW, h = win.ClientH;
        list.Clear(w, h); list.Measure = measure;
        try
        {
            if (PlayGuard.Blocked && !PlayGuard.ViewOnly || SidePreview.OutOfCockpit)
            {
                surface.Drop(win.Inputs);
                if (SidePreview.OutOfCockpit) surface.Answer(false); // out of the seat: nothing it asked about can go ahead
                Message(list, w, h, SidePreview.OutOfCockpit ? "Sit in a cockpit, seat or remote control to see the map." : SidePreview.Paused);
            }
            else
            {
                surface.Frame(list, new Box(0, 0, w, h), now, dt, !PlayGuard.ViewOnly, win.Inputs);
            }
        }
        catch (Exception e) { Plugin.LogThrottled("second screen draw failed: " + e); }
        win.Publish(list);
    }

    /// <summary>When the window is moved to another monitor, that one is kept in the settings: it opens there next time.</summary>
    private static void Remember()
    {
        string d = win.Display;
        if (string.IsNullOrEmpty(d) || d == seen) return;
        seen = d; // only a move counts: a screen picked in the settings isn't overruled by where the window stands now
        if (d == Plugin.Settings.SecondScreenLast) return;
        Plugin.Settings.SecondScreenLast = d;
        Plugin.SaveSettings();
    }
    private static string seen = "";

    /// <summary>Filling a monitor or a normal window, and where the normal window stands: kept too.</summary>
    private static void RememberWindow()
    {
        var s = Plugin.Settings;
        string mode = win.Full ? "full" : "window", at = win.Windowed;
        if (mode == s.SecondScreenMode && (at.Length == 0 || at == s.SecondScreenWindow)) return;
        s.SecondScreenMode = mode; if (at.Length > 0) s.SecondScreenWindow = at;
        Plugin.SaveSettings();
    }

    private static void Message(DrawList c, int w, int h, string text)
    {
        float t = Math.Max(16f, h / 40f);
        c.Rect(0, 0, w, h, MapColor.Rgb(0x05080C));
        c.Text(text, w / 2f, h / 2f - t / 2, t, MapColor.Rgb(0xB8C6D0), TextAnchor.Center);
    }
}
