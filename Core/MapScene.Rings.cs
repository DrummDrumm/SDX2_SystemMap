using System;

namespace SDX2_SystemMap;

/// <summary>
/// Saturn's rings, and the rocks the Belt and the asteroid fields are filled with, each in the theme's own way.
/// <list type="bullet">
/// <item>Classic: three plain rings; round rocks.</item>
/// <item>Tachi: segmented red rings with a fine bright one; red shards.</item>
/// <item>UNN: two chart rings and a gold outer one; dots with a cross on the bigger rocks (a chart's rock marks).</item>
/// <item>Belter: dashed rings with a hazard-orange one; round rocks, some in the ship colour.</item>
/// <item>Protogen: a fine cyan band of rings with a bright magenta one; diamonds.</item>
/// <item>OPA: alternating dashed and solid rings; dots with a hexagon round the bigger rocks.</item>
/// </list>
/// The rings lie flat on the ecliptic and are sized by the planet as drawn (a far-off Saturn is drawn bigger than
/// life, and its rings with it): they are decoration, not something a route goes round.
/// </summary>
public sealed partial class MapScene
{
    /// <summary>Ring radii, in drawn planet radii: the C/B rings, the A ring past the Cassini gap, and the thin F ring.</summary>
    private static readonly double[] RingAt = { 1.45, 1.75, 2.05, 2.3 };

    private void SaturnRings(SystemData.World w, float x, float y, float r)
    {
        double depth = Cam.Depth(w.Pos), ppm = Cam.PixelsPerMetre(depth);
        if (ppm <= 0 || r < 3 * u) return;
        float lw = Math.Max(1f, 1.1f * u);
        var body = MapColor.Lerp(w.Color, TextCol, 0.25f);
        for (int k = 0; k < RingAt.Length; k++)
        {
            double rad = (r * RingAt[k] + 7 * u) / ppm;
            MapColor col; float width = lw; int on = 0, off = 0;
            switch (T.Style)
            {
                case ThemeStyle.Tachi: col = k == 2 ? T.Fine.WithAlpha(0.8f) : Accent.WithAlpha(0.7f); on = k == 2 ? 0 : 7; off = 2; break;
                case ThemeStyle.Naval: col = k == 3 ? T.Trim.WithAlpha(0.85f) : OrbitCol.WithAlpha(0.8f); if (k == 2) continue; break;
                case ThemeStyle.Belter: col = k == 1 ? Accent.WithAlpha(0.85f) : T.Trim.WithAlpha(0.65f); on = 5; off = 2; width = k == 1 ? lw * 1.4f : lw; break;
                case ThemeStyle.Protogen: col = k == 1 ? T.Trim.WithAlpha(0.85f) : Accent.WithAlpha(0.45f); break;
                case ThemeStyle.Contact: col = (k % 2 == 0 ? Accent : T.Trim).WithAlpha(0.7f); on = k % 2 == 0 ? 4 : 0; off = 2; break;
                default: col = body.WithAlpha(k == 3 ? 0.4f : 0.75f); width = k == 1 ? lw * 1.6f : lw; break;
            }
            PlanetRing(w.Pos, rad, depth, x, y, r, width, col, on, off);
            // Protogen: a band of fine rings between the main ones
            if (Proto && k < RingAt.Length - 1)
                for (int j = 1; j <= 2; j++)
                    PlanetRing(w.Pos, (r * (RingAt[k] + (RingAt[k + 1] - RingAt[k]) * j / 3) + 7 * u) / ppm, depth, x, y, r, Math.Max(1f, 0.7f * u), Accent.WithAlpha(0.22f), 0, 0);
        }
    }

    /// <summary>A flat ring round a planet; the part of it behind the planet's disc isn't drawn.</summary>
    private void PlanetRing(V3 centre, double rad, double depth, float px, float py, float pr, float w, MapColor col, int on, int off)
    {
        const int n = 96;
        V3 last = centre + new V3(rad, 0, 0);
        for (int i = 1; i <= n; i++)
        {
            double a = i * 2 * Math.PI / n;
            var p = centre + new V3(rad * Math.Cos(a), 0, rad * Math.Sin(a));
            bool draw = on == 0 || (i - 1) % (on + off) < on;
            if (draw && Cam.Depth(p) > depth && P(p, out var sx, out var sy) && (sx - px) * (sx - px) + (sy - py) * (sy - py) < pr * pr) draw = false;
            if (draw) Seg(last, p, w, col);
            last = p;
        }
    }

    /// <summary>The colour of the theme's rocks (a field's own colour where the theme has none for them).</summary>
    private MapColor RockCol(MapColor own)
    {
        switch (T.Style)
        {
            case ThemeStyle.Tachi: case ThemeStyle.Belter: return Accent;
            case ThemeStyle.Protogen: case ThemeStyle.Contact: return T.Trim;
            case ThemeStyle.Naval: return MapColor.Lerp(own, TextCol, 0.3f);
            default: return own;
        }
    }

    /// <summary>One rock of a scatter, in the theme's style. i picks its size and look (the same every frame).</summary>
    private void Rock(float x, float y, int i, MapColor col, float alpha)
    {
        float s = (1f + (i % 3) * 0.6f) * u;
        bool big = i % 3 == 2, odd = i % 5 == 0;
        float lw = Math.Max(1f, 0.9f * u);
        switch (T.Style)
        {
            case ThemeStyle.Tachi:
            {
                // a shard: a short sliver, leaning one of four ways
                double a = (i % 4) * 0.8 + 0.3;
                float dx = (float)Math.Cos(a) * s * 1.6f, dy = (float)Math.Sin(a) * s * 1.6f;
                c.Line(x - dx, y - dy, x + dx, y + dy, Math.Max(1f, s * 0.7f), (odd ? T.Fine : col).WithAlpha(0.6f * alpha));
                break;
            }
            case ThemeStyle.Naval:
                c.Disc(x, y, Math.Max(1f, s * 0.7f), (odd ? T.Trim : col).WithAlpha(0.6f * alpha));
                if (big)
                {
                    var cc = col.WithAlpha(0.5f * alpha);
                    c.Line(x - s * 2, y, x + s * 2, y, lw, cc); c.Line(x, y - s * 2, x, y + s * 2, lw, cc);
                }
                break;
            case ThemeStyle.Belter:
                c.Disc(x, y, s, (odd ? T.Ship : col).WithAlpha(0.55f * alpha));
                break;
            case ThemeStyle.Protogen:
                Diamond(x, y, s * 2.1f, (odd ? Accent : col).WithAlpha(0.55f * alpha));
                break;
            case ThemeStyle.Contact:
                c.Disc(x, y, Math.Max(1f, s * 0.75f), (odd ? TextCol : col).WithAlpha(0.6f * alpha));
                if (big && i % 2 == 0) Hexagon(x, y, s * 2.4f, lw, Accent.WithAlpha(0.45f * alpha));
                break;
            default:
                c.Disc(x, y, s, (odd ? TextCol : col).WithAlpha(0.55f * alpha));
                break;
        }
    }
}
