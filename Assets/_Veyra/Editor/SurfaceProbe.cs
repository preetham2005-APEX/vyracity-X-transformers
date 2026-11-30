using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VeyraCity.Core;
using VeyraCity.World;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// BUG-190 follow-up (T1): what stands in a carriageway. Every 2 m along a road's stretch and every 0.5 m across it (to 1.5 m past
    /// each edge), a ray straight down through everything on the world layers: the road's own drive surface (DS_&lt;road&gt;_*) and any
    /// terrain or other collider above it. Read-only (never saves). Batch:
    /// <c>-executeMethod VeyraCity.EditorTools.SurfaceProbe.BatchRun -veyraProbe &lt;road&gt;:&lt;s0&gt;:&lt;s1&gt;[,&lt;road&gt;:&lt;s0&gt;:&lt;s1&gt;...] -veyraProbeOut &lt;csv&gt;</c>.
    /// </summary>
    public static class SurfaceProbe
    {
        static readonly RaycastHit[] hits = new RaycastHit[16];

        public static void BatchRun()
        {
            int code = 0;
            try
            {
                var args = Environment.GetCommandLineArgs();
                int a = Array.IndexOf(args, "-veyraProbe"), o = Array.IndexOf(args, "-veyraProbeOut");
                string spec = args[a + 1], outPath = o >= 0 ? args[o + 1] : "Logs/surface_probe.csv";
                EditorSceneManager.OpenScene(CellDistributor.AuthoringScene);
                Physics.SyncTransforms();
                WorldData.EnsureLoaded();
                var inv = CultureInfo.InvariantCulture;
                var csv = new StringBuilder("road,s,lateral,ds_y,highest_other,highest_other_name,other_above_ds_m,eased_y,design_y,hits\n");
                DriveSurface.PrepareDesign();   // T3: the designed height beside the built one
                var sum = new StringBuilder();
                foreach (var part in spec.Split(','))
                {
                    var f = part.Split(':');
                    var road = WorldData.Road(f[0]);
                    if (road == null) { sum.AppendLine($"{f[0]}: no such road"); continue; }
                    float s0 = float.Parse(f[1], inv), s1 = float.Parse(f[2], inv);
                    int ri = 0;
                    while (WorldData.Roads[ri] != road) ri++;
                    var hints = new System.Collections.Generic.Dictionary<int, int>();
                    int above = 0, n = 0; float worst = 0f; string worstAt = "";
                    for (float s = s0; s <= s1; s += 2f)
                    {
                        var c = road.Path.PositionAt(s); var t = road.Path.TangentAt(s); t.y = 0f; t.Normalize();
                        var right = new Vector3(t.z, 0f, -t.x);
                        float hw = road.HalfWidthAt(s);
                        for (float l = -hw - 1.5f; l <= hw + 1.5f; l += 0.5f)
                        {
                            var p = c + right * l;
                            int k = Physics.RaycastNonAlloc(new Vector3(p.x, c.y + 15f, p.z), Vector3.down, hits, 35f, VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                            float ds = float.NaN, other = float.NegativeInfinity; string otherName = "";
                            var all = new StringBuilder();
                            for (int i = 0; i < k; i++)
                            {
                                var col = hits[i].collider;
                                if (Mathf.Abs(l) < 0.3f) all.Append(col.name).Append('@').Append(hits[i].point.y.ToString("0.00", inv)).Append(' ');
                                if (col.name.StartsWith("DS_" + road.Data.id + "_")) ds = float.IsNaN(ds) ? hits[i].point.y : Mathf.Max(ds, hits[i].point.y);
                                else if (hits[i].point.y > other && hits[i].point.y < c.y + 6f) { other = hits[i].point.y; otherName = (col.transform.parent != null ? col.transform.parent.name + "/" : "") + col.name; }
                            }
                            if (float.IsNaN(ds)) continue;
                            n++;
                            float d = other - ds;
                            bool inLane = Mathf.Abs(l) <= hw;
                            if (inLane && d > 0.05f) { above++; if (d > worst) { worst = d; worstAt = $"s {s:0} lateral {l:0.0} ({otherName})"; } }
                            csv.Append(road.Data.id).Append(',').Append(s.ToString("0", inv)).Append(',').Append(l.ToString("0.0", inv)).Append(',').Append(ds.ToString("0.000", inv)).Append(',')
                               .Append(float.IsNegativeInfinity(other) ? "" : other.ToString("0.000", inv)).Append(',').Append(otherName).Append(',')
                               .Append(float.IsNegativeInfinity(other) ? "" : d.ToString("0.000", inv)).Append(',')
                               .Append((c.y + RoadProfileEaser.Delta(ri, s)).ToString("0.000", inv)).Append(',')
                               .Append(DriveSurface.DesignHeight(ri, s, p, hints).ToString("0.000", inv)).Append(',').Append(all).Append('\n');
                        }
                    }
                    sum.AppendLine($"{f[0]} s {s0:0}-{s1:0}: {n} samples on its drive surface, {above} inside the carriageway with something more than 5 cm above it; worst {worst:0.00} m at {worstAt}");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
                File.WriteAllText(outPath, csv.ToString());
                File.WriteAllText(Path.ChangeExtension(outPath, ".txt"), sum.ToString());
                Debug.Log("[SurfaceProbe]\n" + sum);
            }
            catch (Exception e) { Debug.LogException(e); code = 1; }
            EditorApplication.Exit(code);
        }
    }
}
