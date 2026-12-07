using System;

namespace SDX2_SystemMap;

/// <summary>
/// Your ship's own signature on the map, from the figures Spectrum's HUD shows for it now: the drives' exhaust lobe
/// behind the ship, as far as it is seen, at two tiers (Weak: first detection, drawn dim; Strong: faction, drawn
/// brighter), for baseline sensors. The lobe is Spectrum's directional emission: full gain inside the drive's narrow
/// beam (the SDX2 drives: 3 degrees across), falling off to the all-round range at acos(1 / gain) off the exhaust,
/// and the all-round range everywhere else. A louder all-round emission in another band (antenna, beacon, power
/// draw) is a plain dim circle. Nothing is drawn while the drives are off or Spectrum's figures aren't known.
/// </summary>
public sealed partial class MapScene
{
    /// <summary>Half the SDX2 drives' full-gain beam, radians (their definitions give 3 degrees across; the Torch 7).</summary>
    private const double ConeBeam = 1.5 * Math.PI / 180;

    private void SignalCone()
    {
        var sig = Snap.Signature;
        if (!Snap.HasShip || sig == null || sig.LiveCone <= 0 || sig.Gain <= 1) return;
        var axis = sig.ExhaustDir;
        if (axis.Length < 0.5) axis = Snap.ShipFwd * -1;
        if (axis.Length < 0.5) return;
        axis = axis.Normalized;
        // the lobe is round about the exhaust: its outline is drawn in the plane through the exhaust that faces the view most
        var look = Snap.ShipPos - Cam.Eye;
        var side = axis.Cross(look);
        if (side.Length < 1e-6 * Math.Max(1, look.Length)) side = axis.Cross(Math.Abs(axis.Y) < 0.9 ? new V3(0, 1, 0) : new V3(1, 0, 0));
        side = side.Normalized;
        double baseStrength = sig.LiveCone / (sig.Gain * sig.Gain);
        double edge = Math.Acos(1 / sig.Gain) + ConeBeam;
        float w = Math.Max(1f, 1.2f * u);
        for (int tier = 0; tier < 2; tier++)
        {
            double r0 = DriveSignature.RangeKm(baseStrength, tier == 0 ? DriveSignature.WeakThreshold : DriveSignature.StrongThreshold) * 1000;
            if (r0 * sig.Gain * Cam.PixelsPerMetre(Cam.Depth(Snap.ShipPos)) < 6 * u) continue; // too small to see at this zoom
            var col = (tier == 0 ? ShipCol.WithAlpha(0.4f) : WarnCol.WithAlpha(0.75f));
            const int n = 96;
            V3 last = default;
            for (int i = 0; i <= n; i++)
            {
                double a = -Math.PI + i * 2 * Math.PI / n, off = Math.Abs(a);
                double r = off <= ConeBeam ? r0 * sig.Gain : off < edge ? r0 / Math.Cos(edge - off) : r0;
                var p = Snap.ShipPos + (axis * Math.Cos(a) + side * Math.Sin(a)) * r;
                if (i > 0) Seg(last, p, w, col);
                last = p;
            }
            // the beam itself: a line down the middle of the lobe
            var tip = Snap.ShipPos + axis * (r0 * sig.Gain);
            Seg(Snap.ShipPos, tip, Math.Max(1f, u), col.WithAlpha(col.A * 0.5f));
            if (Opt.Labels && !Mini && P(tip, out var tx, out var ty) && OnView(tx, ty))
                Label((tier == 0 ? "WEAK " : "STRONG ") + Fmt.Dist(r0 * sig.Gain), tx, ty, 3 * u, col.WithAlpha(0.9f), 9, 9 * u);
        }
        if (sig.LiveAllRound > baseStrength * 1.02 && P(Snap.ShipPos, out var x, out var y))
        {
            float rr = (float)(DriveSignature.RangeKm(sig.LiveAllRound, DriveSignature.WeakThreshold) * 1000 * Cam.PixelsPerMetre(Cam.Depth(Snap.ShipPos)));
            if (rr > 6 * u && rr < 4 * Math.Max(view.W, view.H)) DashedCircle(x, y, rr, w, ShipCol.WithAlpha(0.3f), 48);
        }
    }
}
