using System;
using System.Globalization;
using System.IO;
using VRage.FileSystem;

namespace SDX2_SystemMap;

/// <summary>
/// What the game itself said about each world the last time its planet was loaded on this client: where its centre
/// is, its radius, its gravity well, gravity, highest hills and atmosphere. Kept in a file, so a world you have been
/// near once is drawn and routed round by those numbers from then on (in other sectors and after a restart too), in
/// place of the built-in table's. A world never seen loaded keeps the table's numbers.
/// </summary>
internal static class WorldStore
{
    private static string FilePath => Path.Combine(MyFileSystem.UserDataPath ?? "", "Storage", "SDX2_SystemMap_Worlds.txt");
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The built-in table's centre and radius of each world (what a loaded planet is matched against).</summary>
    public static readonly V3[] TablePos = Array.ConvertAll(SystemData.Worlds, w => w.Pos);
    public static readonly double[] TableRadius = Array.ConvertAll(SystemData.Worlds, w => w.Radius);

    /// <summary>Every world back to the table's numbers, then the stored readings over them.</summary>
    public static void Restore()
    {
        var worlds = SystemData.Worlds;
        for (int i = 0; i < worlds.Length; i++)
        {
            var w = worlds[i];
            w.Pos = TablePos[i]; w.Radius = TableRadius[i];
            w.Well = w.SurfaceG = w.Falloff = w.Hills = w.Atmosphere = 0;
        }
        try
        {
            if (!File.Exists(FilePath)) return;
            int n = 0;
            foreach (var line in File.ReadAllLines(FilePath))
            {
                var p = line.Split('|');
                if (p.Length < 10) continue;
                int i = Array.FindIndex(worlds, w => w.Name == p[0]);
                if (i < 0 || worlds[i].IsStar) continue;
                var v = new double[9];
                bool ok = true;
                for (int k = 0; k < 9 && ok; k++) ok = double.TryParse(p[k + 1], NumberStyles.Float, Inv, out v[k]) && !double.IsNaN(v[k]) && !double.IsInfinity(v[k]);
                var pos = new V3(v[0], v[1], v[2]);
                if (!ok || !Plausible(i, pos, v[3])) continue;
                var world = worlds[i];
                world.Pos = pos; world.Radius = v[3];
                world.Well = Math.Max(0, v[4]); world.SurfaceG = Math.Max(0, v[5]); world.Falloff = Math.Max(0, v[6]);
                world.Hills = Math.Max(0, v[7]); world.Atmosphere = Math.Max(0, v[8]);
                n++;
            }
            if (n > 0) Plugin.Log(n + " worlds use the numbers read from the game earlier");
        }
        catch (Exception e) { Plugin.Log("can't read the stored worlds: " + e.Message); }
    }

    /// <summary>A reading that can be this world: its centre within half the table's radius of the table's, its radius
    /// between half and twice the table's.</summary>
    public static bool Plausible(int i, V3 pos, double radius) =>
        V3.Distance(pos, TablePos[i]) < TableRadius[i] * 0.5 && radius >= TableRadius[i] * 0.5 && radius <= TableRadius[i] * 2;

    /// <summary>Writes every world that has a reading (one whose gravity well is known).</summary>
    public static void Save()
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var w in SystemData.Worlds)
            {
                if (w.IsStar || w.Well <= 0) continue;
                sb.Append(w.Name);
                foreach (var d in new[] { w.Pos.X, w.Pos.Y, w.Pos.Z, w.Radius, w.Well, w.SurfaceG, w.Falloff, w.Hills, w.Atmosphere })
                    sb.Append('|').Append(d.ToString("R", Inv));
                sb.Append('\n');
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, sb.ToString());
        }
        catch (Exception e) { Plugin.LogThrottled("can't store the worlds: " + e.Message); }
    }
}
