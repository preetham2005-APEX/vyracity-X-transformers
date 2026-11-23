using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace VeyraCity.EditorTools
{
    /// <summary>
    /// Card TF1: brings Kestrel, the Arden Kite's transformer (built by Tools/Blender/build_kestrel.py), into Unity and
    /// checks it.
    /// 1. Copies ArtSource/Vehicles/Kestrel/export/Kestrel.fbx to Assets/_Veyra/Art/Vehicles/Kestrel when it differs.
    /// 2. Imports it with the project's model rules (scale factor 1, convert units, bake axis conversion, Read/Write off)
    ///    plus its animation (Generic rig; the importer's userData opts in, see CollisionPrefixPostprocessor.AnimatedTag).
    /// 3. The car parts get the Arden Kite's own materials (Art/Vehicles/ArdenKite/Materials, made by
    ///    Veyra/Vehicles/Import Arden Kite (Stock)); the robot parts get four materials of their own (Kestrel/Materials).
    /// 4. Checks the take "Kestrel_CarToRobot": at its first frame every car part sits where it sits on the Arden Kite
    ///    (ArtSource/Vehicles/Kestrel/export/Kestrel_carmode_reference.txt, Unity space) and every robot part is hidden;
    ///    at its last frame the car-only parts are hidden and the robot stands about 5 m tall, facing +Z.
    /// 5. Renders car mode and robot mode to Screenshots/&lt;date&gt;_TF1_Kestrel.
    /// Writes Logs/TF1/kestrel_unity_check.txt. Re-runnable: a second run changes nothing.
    /// Menu: Veyra/Vehicles/Import Kestrel (Transformer). Batch: -executeMethod VeyraCity.EditorTools.KestrelImport.Run
    /// </summary>
    public static class KestrelImport
    {
        const string Dir = "Assets/_Veyra/Art/Vehicles/Kestrel";
        const string FbxPath = Dir + "/Kestrel.fbx";
        const string MaterialsDir = Dir + "/Materials";
        const string KiteMaterialsDir = VehicleAssetTools.KiteDir + "/Materials";
        const string SourceFbx = "ArtSource/Vehicles/Kestrel/export/Kestrel.fbx";
        const string ReferenceFile = "ArtSource/Vehicles/Kestrel/export/Kestrel_carmode_reference.txt";
        const float PositionTolerance = 0.01f;
        static readonly string[] CarOnlyParts = { "Interior", "Underbody", "Panel_Core" };
        static readonly string[] KiteMaterials =
        {
            "M_Paint", "M_Glass", "M_Rubber", "M_Rim", "M_Chrome", "M_PlasticBlack", "M_Interior", "M_Disc", "M_Caliper",
            "M_LightHead", "M_LightTail", "M_LightIndicator", "M_LightReverse",
        };

        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath) ?? ".";

        [MenuItem("Veyra/Vehicles/Import Kestrel (Transformer)")]
        public static void Menu()
        {
            // The renders use a scene of their own: offer to save the open scenes first and reopen them afterwards.
            bool render = EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo();
            var setup = EditorSceneManager.GetSceneManagerSetup();
            try { ImportAndCheck(render); }
            finally
            {
                if (render) RestoreScenes(setup);
            }
        }

        /// <summary>Batch entry: exit code 0 = all checks passed, 2 = a check failed, 1 = error.</summary>
        public static void Run()
        {
            int code = 1;
            try { code = ImportAndCheck(true) ? 0 : 2; }
            catch (Exception e) { Debug.LogException(e); }
            EditorApplication.Exit(code);
        }

        public static bool ImportAndCheck(bool render)
        {
            var log = new StringBuilder();
            bool ok = true;
            void Result(bool pass, string text)
            {
                ok &= pass;
                log.AppendLine((pass ? "PASS  " : "FAIL  ") + text);
            }

            log.AppendLine(CopyFromArtSource());
            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null)
                throw new FileNotFoundException("Kestrel FBX missing: run Tools/Blender/build_kestrel.py with --export", FbxPath);
            var materials = Materials();
            bool changed = false;
            if (importer.globalScale != 1f || !importer.useFileScale || !importer.useFileUnits || !importer.bakeAxisConversion
                || importer.isReadable || importer.animationType != ModelImporterAnimationType.Generic
                || !importer.importAnimation || !CollisionPrefixPostprocessor.IsAnimated(importer))
            {
                importer.userData = CollisionPrefixPostprocessor.AnimatedTag;  // keeps the take (Art/Vehicles imports drop animation otherwise)
                importer.globalScale = 1f;
                importer.useFileScale = true;
                importer.useFileUnits = true;
                importer.bakeAxisConversion = true;
                importer.isReadable = false;
                importer.animationType = ModelImporterAnimationType.Generic;
                importer.importAnimation = true;
                changed = true;
            }
            var remaps = importer.GetExternalObjectMap();
            foreach (var kv in materials)
            {
                var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), kv.Key);
                if (remaps.TryGetValue(id, out var current) && current == kv.Value) continue;
                importer.AddRemap(id, kv.Value);
                changed = true;
            }
            if (changed) importer.SaveAndReimport();
            log.AppendLine("Import: scale factor 1, convert units on, bake axis conversion on, Read/Write off, Generic rig, animation on"
                           + (changed ? " (import settings updated)" : " (already set)"));

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            var clip = AssetDatabase.LoadAllAssetsAtPath(FbxPath).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview", StringComparison.Ordinal));
            Result(clip != null && clip.name.Contains("CarToRobot"),
                $"take: {(clip != null ? clip.name : "none")}, {(clip != null ? clip.length : 0f):0.###} s at {(clip != null ? clip.frameRate : 0f):0} fps");
            if (clip == null) return Finish(log, false);

            // A preview scene keeps the open scenes untouched.
            var preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(model, preview);
                var renderers = go.GetComponentsInChildren<Renderer>(true);

                var bad = renderers.Where(r => r.sharedMaterials.Length == 0 || r.sharedMaterials.Any(m => !IsProjectMaterial(m)))
                    .Select(r => r.gameObject.name).ToList();
                var used = renderers.SelectMany(r => r.sharedMaterials).Where(m => m != null).Distinct().ToList();
                int kite = used.Count(m => AssetDatabase.GetAssetPath(m).StartsWith(KiteMaterialsDir + "/", StringComparison.Ordinal));
                int own = used.Count(m => AssetDatabase.GetAssetPath(m).StartsWith(MaterialsDir + "/", StringComparison.Ordinal));
                Result(bad.Count == 0, $"materials: every part uses a URP project material ({kite} of the Arden Kite, {own} of Kestrel)"
                                       + (bad.Count > 0 ? "; wrong on " + string.Join(", ", bad.Take(8)) : ""));

                clip.SampleAnimation(go, 0f);
                var reference = ReadReference();
                float worst = 0f;
                string worstName = "-";
                int matched = 0;
                foreach (var r in renderers)
                {
                    if (!reference.TryGetValue(r.gameObject.name, out var expected)) continue;
                    matched++;
                    float err = Vector3.Distance(r.bounds.center, expected);
                    if (err > worst) { worst = err; worstName = r.gameObject.name; }
                }
                Result(matched == reference.Count && worst <= PositionTolerance,
                    $"car mode: {matched}/{reference.Count} car parts where they are on the Arden Kite, worst {worst * 1000f:0.0} mm ({worstName})");
                var robotParts = renderers.Where(r => r.gameObject.name.StartsWith("Robot_", StringComparison.Ordinal)).ToList();
                Result(robotParts.Count > 0 && robotParts.All(Hidden), $"car mode: {robotParts.Count} robot parts hidden");
                var car = Bounds(renderers.Where(r => !Hidden(r)));
                log.AppendLine($"      car mode size (x, y, z): {car.size.x:0.000} x {car.size.y:0.000} x {car.size.z:0.000} m");

                clip.SampleAnimation(go, clip.length);
                var carOnly = renderers.Where(r => CarOnlyParts.Contains(r.gameObject.name)).ToList();
                Result(carOnly.Count == CarOnlyParts.Length && carOnly.All(Hidden), $"robot mode: {carOnly.Count} car-only parts hidden");
                Result(robotParts.All(r => !Hidden(r)), "robot mode: robot parts shown");
                var robot = Bounds(renderers.Where(r => !Hidden(r)));
                Result(Mathf.Abs(robot.size.y - 5f) < 0.1f,
                    $"robot mode: {robot.size.y:0.000} m tall, {robot.size.x:0.000} m wide, {robot.size.z:0.000} m deep");
                var nose = renderers.FirstOrDefault(r => r.gameObject.name == "Panel_Nose");
                Result(nose != null && nose.bounds.center.z > robot.center.z,
                    "robot mode: faces +Z (the headlight chest is in front of the robot's centre)");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }

            if (render) RenderModes(model, clip, log);
            return Finish(log, ok);
        }

        static bool Hidden(Renderer r) => r.transform.lossyScale.x < 0.01f;

        static bool IsProjectMaterial(Material m)
        {
            if (m == null || m.shader == null || !m.shader.name.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal))
                return false;
            string path = AssetDatabase.GetAssetPath(m);
            return path.StartsWith(KiteMaterialsDir + "/", StringComparison.Ordinal) || path.StartsWith(MaterialsDir + "/", StringComparison.Ordinal);
        }

        // -------------------------------------------------------------------------------------------- source and materials

        static string CopyFromArtSource()
        {
            string src = Path.Combine(ProjectRoot, SourceFbx);
            string dst = Path.Combine(ProjectRoot, FbxPath);
            if (!File.Exists(src)) return "Source: no Blender export in ArtSource, using " + FbxPath;
            if (File.Exists(dst) && SameBytes(src, dst)) return "Source: " + FbxPath + " is the current Blender export";
            Directory.CreateDirectory(Path.GetDirectoryName(dst) ?? ".");
            File.Copy(src, dst, overwrite: true);
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);
            return "Source: copied the Blender export " + SourceFbx + " to " + FbxPath;
        }

        static bool SameBytes(string a, string b) =>
            new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

        /// <summary>FBX material name → material: the Arden Kite's own 13, plus the 4 robot materials (created or updated).</summary>
        static Dictionary<string, Material> Materials()
        {
            var d = new Dictionary<string, Material>();
            foreach (var name in KiteMaterials)
            {
                string path = $"{KiteMaterialsDir}/{name}.mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (m == null)
                    throw new FileNotFoundException("Arden Kite material missing: run Veyra/Vehicles/Import Arden Kite (Stock) first", path);
                d[name] = m;
            }
            if (!AssetDatabase.IsValidFolder(MaterialsDir)) AssetDatabase.CreateFolder(Dir, "Materials");
            // Values of build_kestrel.py (Blender: linear colour, roughness); smoothness = 1 - roughness.
            d["M_RobotFrame"] = Lit("M_RobotFrame", Srgb(0.045f, 0.048f, 0.055f), 0.9f, 0.68f);
            d["M_RobotJoint"] = Lit("M_RobotJoint", Srgb(0.018f, 0.018f, 0.020f), 0.7f, 0.5f);
            d["M_Neon"] = Lit("M_Neon", Color.black, 0f, 0.6f, Srgb(0.05f, 0.85f, 1f, 2f));
            d["M_Visor"] = Lit("M_Visor", Srgb(0.01f, 0.02f, 0.03f), 0f, 0.92f, Srgb(0.1f, 0.9f, 1f, 2.4f));
            AssetDatabase.SaveAssets();
            return d;
        }

        /// <summary>A linear colour (as in Blender) times an HDR intensity, as the sRGB value Material.SetColor takes.</summary>
        static Color Srgb(float r, float g, float b, float intensity = 1f) =>
            new Color(r * intensity, g * intensity, b * intensity).gamma;

        /// <summary>URP Lit material in Kestrel/Materials, made the way VehicleAssetTools makes the Arden Kite's.</summary>
        static Material Lit(string name, Color colour, float metallic, float smoothness, Color? emission = null)
        {
            string path = $"{MaterialsDir}/{name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(m, path);
            }
            else if (m.shader != shader) m.shader = shader;
            m.SetColor("_BaseColor", colour);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue)
            {
                m.SetColor("_EmissionColor", emission.Value);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else m.DisableKeyword("_EMISSION");
            EditorUtility.SetDirty(m);
            return m;
        }

        // ---------------------------------------------------------------------------------------------------- renders

        /// <summary>Car mode and robot mode on a grey floor in a fresh scene (never saved), 1920 x 1080.</summary>
        static void RenderModes(GameObject model, AnimationClip clip, StringBuilder log)
        {
            string dir = Path.Combine(ProjectRoot, "Screenshots",
                DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_TF1_Kestrel");
            Directory.CreateDirectory(dir);
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Camera cam = null;
            Light sun = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (cam == null) cam = root.GetComponent<Camera>();
                if (sun == null) sun = root.GetComponent<Light>();
            }
            if (cam == null) cam = new GameObject("Camera").AddComponent<Camera>();
            if (sun == null)
            {
                sun = new GameObject("Sun").AddComponent<Light>();
                sun.type = LightType.Directional;
            }
            sun.transform.rotation = Quaternion.Euler(38f, 155f, 0f);  // key light from the front left, above
            sun.shadows = LightShadows.Soft;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 300f;

            var floorMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            floorMat.SetColor("_BaseColor", new Color(0.42f, 0.42f, 0.43f));
            floorMat.SetFloat("_Smoothness", 0.25f);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.localScale = new Vector3(4f, 1f, 4f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;
            DynamicGI.UpdateEnvironment();

            var go = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            try
            {
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                var shots = new[]
                {
                    (time: 0f, file: "unity_car_front34.png", view: new Vector3(0.8f, 0.34f, 1f), zoom: 0.75f),
                    (time: clip.length, file: "unity_robot_front34.png", view: new Vector3(0.6f, 0.22f, 1f), zoom: 1f),
                    (time: clip.length, file: "unity_robot_back34.png", view: new Vector3(-0.6f, 0.22f, -1f), zoom: 1f),
                };
                foreach (var s in shots)
                {
                    clip.SampleAnimation(go, s.time);
                    var b = Bounds(renderers.Where(r => !Hidden(r)));
                    float distance = b.extents.magnitude * 1.08f * s.zoom / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    cam.transform.position = b.center + s.view.normalized * distance;
                    cam.transform.LookAt(b.center);
                    log.AppendLine(Shot(cam, Path.Combine(dir, s.file)));
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(floorMat);
            }
        }

        static string Shot(Camera cam, string path)
        {
            // Offscreen renders skip objects whose shader variant is still compiling asynchronously: compile synchronously.
            bool asyncCompile = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32);
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.Render();
            ShaderUtil.allowAsyncCompilation = asyncCompile;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            cam.targetTexture = prev;
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            rt.Release();
            Object.DestroyImmediate(rt);
            return "render: " + Path.GetRelativePath(ProjectRoot, path).Replace('\\', '/');
        }

        /// <summary>
        /// Reopens the scenes in <paramref name="setup"/>. Unity refuses a list holding an unsaved (path-less) scene, so
        /// those are skipped; one scene is kept active, and a fresh scene opens when none had been saved.
        /// Also used by <see cref="CombatTestHarness"/>.
        /// </summary>
        internal static void RestoreScenes(SceneSetup[] setup)
        {
            var saved = setup.Where(s => !string.IsNullOrEmpty(s.path)).ToArray();
            if (saved.Length == 0)
            {
                EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                return;
            }
            if (!saved.Any(s => s.isActive)) saved[0].isActive = true;
            EditorSceneManager.RestoreSceneManagerSetup(saved);
        }

        // ---------------------------------------------------------------------------------------------------- helpers

        static Bounds Bounds(IEnumerable<Renderer> renderers)
        {
            Bounds? b = null;
            foreach (var r in renderers)
            {
                if (b == null) b = r.bounds;
                else
                {
                    var x = b.Value;
                    x.Encapsulate(r.bounds);
                    b = x;
                }
            }
            return b ?? new Bounds();
        }

        static Dictionary<string, Vector3> ReadReference()
        {
            string path = Path.Combine(ProjectRoot, ReferenceFile);
            var map = new Dictionary<string, Vector3>();
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.StartsWith("#", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(line)) continue;
                var f = line.Split(' ');
                map[f[0]] = new Vector3(float.Parse(f[1], CultureInfo.InvariantCulture),
                    float.Parse(f[2], CultureInfo.InvariantCulture), float.Parse(f[3], CultureInfo.InvariantCulture));
            }
            return map;
        }

        static bool Finish(StringBuilder log, bool ok)
        {
            log.AppendLine("RESULT: " + (ok ? "PASS" : "FAIL"));
            string dir = Path.Combine(ProjectRoot, "Logs", "TF1");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "kestrel_unity_check.txt"), log.ToString());
            Debug.Log("[KestrelImport]\n" + log);
            return ok;
        }
    }
}
