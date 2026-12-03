using System;
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace VeyraCity.Core
{
    /// <summary>
    /// T7 (frame rate): <c>-veyraFrameProfile [warm-up s]</c> samples Unity's own markers every frame (physics, scripts, animation, particles,
    /// render submission, GC, the main thread waiting for the GPU) and FrameTimingManager's GPU and CPU times, and logs avg / p95 per marker
    /// at quit, plus the biggest markers of each frame over 50 ms. FrameCost names the game's own systems but covers only about
    /// a third of an arena frame; this names the rest. Markers a player does not have (most of them in a Release build) are left out.
    /// </summary>
    public sealed class FrameProfile : MonoBehaviour
    {
        /// <summary>The player-loop phases: every marker "<phase>.<system>" is a step of one frame on the main thread, and the steps do not
        /// overlap, so together they account for the whole frame (a spike cannot hide in an unnamed marker).</summary>
        static readonly string[] Phases = { "Initialization.", "EarlyUpdate.", "FixedUpdate.", "PreUpdate.", "Update.", "PreLateUpdate.", "PostLateUpdate." };

        /// <summary>Details inside the phases (or on other threads), reported apart.</summary>
        static readonly string[] Details =
        {
            "PlayerLoop", "Physics.Simulate", "Physics.SyncColliderTransform", "Physics.SyncRigidbodyTransform", "Physics.Interpolation",
            "GC.Collect", "Loading.ReadObject", "Loading.AwakeFromLoad", "Application.Integrate Assets in Background", "UnloadScene",
            "GarbageCollectAssetsProfile", "Shader.CreateGPUProgram", "CreateGPUProgram", "CullScriptable", "RenderLoop.ScheduleDraw",
            "Gfx.UploadTexture", "Mesh.UploadMeshData", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread",
            "Gfx.WaitForGfxCommandsFromMainThread",
        };

        /// <summary>Not work: the whole frame, and the render thread idling until the main thread hands it commands.</summary>
        static bool IsWait(string n) => n == "PlayerLoop" || n == "Gfx.WaitForGfxCommandsFromMainThread";

        const float HitchMs = 50f;   // the report runs once, at quit: sorting every list mid-run would itself be a hitch
        const int MaxHitches = 12;

        sealed class Track { public string Name; public bool Phase; public ProfilerRecorder Rec; public readonly List<float> Ms = new List<float>(8192); public float Now; public double SlowSum; }

        readonly List<Track> tracks = new List<Track>();
        readonly List<float> frameMs = new List<float>(8192), gpuMs = new List<float>(8192), mainMs = new List<float>(8192), renderMs = new List<float>(8192);
        readonly List<string> hitches = new List<string>();
        readonly FrameTiming[] timing = new FrameTiming[1];
        float warmUp = 20f, started = -1f;
        int hitchCount, slowFrames, captureFrames, skipNext;
        Track capture;   // PostLateUpdate.UpdateCaptureScreenshot: a QA screenshot (120-135 ms at 1080p), not the game
        const float SlowMs = 20f;   // the p99 target: which steps grow in frames over it

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, "-veyraFrameProfile");
            if (i < 0) return;
            var go = new GameObject("FrameProfile");
            DontDestroyOnLoad(go);
            var p = go.AddComponent<FrameProfile>();
            if (i + 1 < a.Length && float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float w))
                p.warmUp = Mathf.Max(0f, w);
        }

        void Begin()
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            var byName = new Dictionary<string, ProfilerRecorderHandle>();
            foreach (var h in handles)
            {
                var d = ProfilerRecorderHandle.GetDescription(h);
                if (d.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds && !byName.ContainsKey(d.Name)) byName[d.Name] = h;
            }
            var missing = new StringBuilder();
            foreach (var kv in byName)
                if (Array.Exists(Phases, ph => kv.Key.StartsWith(ph, StringComparison.Ordinal))) Add(kv.Key, kv.Value, true);
            foreach (var n in Details)
            {
                if (byName.TryGetValue(n, out var h)) Add(n, h, false);
                else missing.Append(' ').Append(n);
            }
            capture = tracks.Find(t => t.Name == "PostLateUpdate.UpdateCaptureScreenshot");
            started = Time.unscaledTime;
            Debug.Log($"[FrameProfile] sampling {tracks.Count} markers ({tracks.FindAll(t => t.Phase).Count} player-loop steps) after {warmUp:0} s; frame timing {(FrameTimingManager.IsFeatureEnabled() ? "on" : "off")}; not in this player:{missing}");
        }

        void Add(string name, ProfilerRecorderHandle h, bool phase)
        {
            // capacity 1 needs WrapAround, or the recorder stops after its first frame (every value then reads that frame)
            var rec = new ProfilerRecorder(h, 1, ProfilerRecorderOptions.SumAllSamplesInFrame | ProfilerRecorderOptions.WrapAroundWhenCapacityReached
                                                 | ProfilerRecorderOptions.StartImmediately);
            if (rec.Valid) tracks.Add(new Track { Name = name, Phase = phase, Rec = rec });
        }

        void Update()
        {
            if (started < 0f)
            {
                if (Time.unscaledTime >= warmUp) Begin();
                return;
            }
            // this frame's Update reads the frame that just ended
            float f = Time.unscaledDeltaTime * 1000f;
            foreach (var t in tracks) t.Now = t.Rec.LastValue * 1e-6f;
            // a QA screenshot frame and the one after it are the test's cost, not the game's (the tests skip them too)
            if (capture != null && capture.Now > 5f) { captureFrames++; skipNext = 1; return; }
            if (skipNext > 0) { skipNext--; return; }
            frameMs.Add(f);
            foreach (var t in tracks) t.Ms.Add(t.Now);
            if (f > SlowMs) { slowFrames++; foreach (var t in tracks) t.SlowSum += t.Now; }
            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) == 1)
            {
                if (timing[0].gpuFrameTime > 0.0) gpuMs.Add((float)timing[0].gpuFrameTime);
                mainMs.Add((float)(timing[0].cpuMainThreadFrameTime - timing[0].cpuMainThreadPresentWaitTime));
                renderMs.Add((float)timing[0].cpuRenderThreadFrameTime);
            }
            if (f > HitchMs)
            {
                hitchCount++;
                if (hitches.Count < MaxHitches) hitches.Add($"{f:0}ms[{Top(3, true)} | {Top(2, false)}]");
            }
        }

        void OnApplicationQuit() { if (started >= 0f) Log("at quit"); }

        void OnDestroy() { foreach (var t in tracks) t.Rec.Dispose(); tracks.Clear(); }

        /// <summary>The <paramref name="n"/> biggest player-loop steps (<paramref name="phase"/>) or details of the frame that just ended.</summary>
        string Top(int n, bool phase)
        {
            var sb = new StringBuilder();
            var used = new HashSet<Track>();
            for (int k = 0; k < n; k++)
            {
                Track best = null;
                foreach (var t in tracks)
                    if (t.Phase == phase && !IsWait(t.Name) && !used.Contains(t) && (best == null || t.Now > best.Now)) best = t;
                if (best == null || best.Now < 0.5f) break;
                used.Add(best);
                sb.Append(k > 0 ? ", " : "").Append(best.Name).Append(' ').Append(best.Now.ToString("0.0"));
            }
            return sb.ToString();
        }

        static float Avg(List<float> v) { if (v.Count == 0) return 0f; double s = 0; foreach (var x in v) s += x; return (float)(s / v.Count); }

        static float Pct(List<float> v, float p)
        {
            if (v.Count == 0) return 0f;
            var c = new List<float>(v);
            c.Sort();
            return c[Mathf.Clamp(Mathf.CeilToInt(p * c.Count) - 1, 0, c.Count - 1)];
        }

        void Log(string when)
        {
            var sb = new StringBuilder($"[FrameProfile] {when}: {Time.unscaledTime - started:0} s, {frameMs.Count} frames | frame avg {Avg(frameMs):0.0} / p95 {Pct(frameMs, 0.95f):0.0} / p99 {Pct(frameMs, 0.99f):0.0} ms" +
                $" | gpu avg {Avg(gpuMs):0.0} / p95 {Pct(gpuMs, 0.95f):0.0} | cpu main avg {Avg(mainMs):0.0} / p95 {Pct(mainMs, 0.95f):0.0} | render thread avg {Avg(renderMs):0.0} / p95 {Pct(renderMs, 0.95f):0.0}" +
                $" | frames over {HitchMs:0} ms: {hitchCount}, over {SlowMs:0} ms: {slowFrames}; QA screenshot frames left out: {captureFrames}\n[FrameProfile] markers avg / p95 ms (~ = detail inside a step or on another thread):");
            var avg = new Dictionary<Track, float>();
            foreach (var t in tracks) avg[t] = Avg(t.Ms);
            var order = new List<Track>(tracks);
            order.Sort((x, y) => avg[y].CompareTo(avg[x]));
            float steps = 0f;
            foreach (var t in order) if (t.Phase) steps += avg[t];
            sb.Append($" player-loop steps {steps:0.00} (the sum: the main thread's frame);");
            foreach (var t in order)
            {
                float a = avg[t], p95 = Pct(t.Ms, 0.95f);
                if (t.Phase && a < 0.05f && p95 < 0.5f) continue;   // the dozens of near-idle steps
                sb.Append($" {(t.Phase ? "" : "~")}{t.Name} {a:0.00}/{p95:0.0};");
            }
            if (slowFrames > 0)
            {
                // what grows in the slow frames: each step's average there minus its average over all frames
                var grow = tracks.FindAll(t => !IsWait(t.Name));
                grow.Sort((x, y) => (y.SlowSum / slowFrames - avg[y]).CompareTo(x.SlowSum / slowFrames - avg[x]));
                sb.Append($"\n[FrameProfile] in the {slowFrames} frames over {SlowMs:0} ms, ms above each step's own average:");
                for (int k = 0; k < Mathf.Min(8, grow.Count); k++)
                    sb.Append($" {(grow[k].Phase ? "" : "~")}{grow[k].Name} +{grow[k].SlowSum / slowFrames - avg[grow[k]]:0.00};");
            }
            if (hitches.Count > 0) sb.Append("\n[FrameProfile] frames over 50 ms (first ").Append(hitches.Count).Append("): ").Append(string.Join(" ", hitches));
            Debug.Log(sb.ToString());
        }
    }
}
