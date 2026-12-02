using System;
using UnityEngine;
using UnityEngine.Rendering;
using VeyraCity.AI;
using VeyraCity.Core;
using VeyraCity.World;
using Random = UnityEngine.Random;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// Pooled visuals and sound of the laser weapon, all created once: projectiles drawn as camera-facing tracers (CB17: a
    /// ribbon with a hot core, a glow and a fading trail, plus a round head that reads end-on), glow particles (muzzle and
    /// impact flashes, fireballs, flames), spark and dust particles, scorch marks on walls and roads (the oldest is reused
    /// first; CB 3.3: a mark on a car rides with it), smoke from wrecked cars (CB 3.3), pooled wreck debris (CB17), one
    /// muzzle light, a shot source and a few impact sources.
    /// Materials come from the library: the bolts and scorch marks use the shared FX templates with a property block,
    /// the particles use runtime copies of the particle template (RuntimeMaterials). The sounds are synthesized
    /// (no third-party audio). <see cref="Step"/> moves the projectiles and reports what they hit (CB13); <see cref="Tick"/> runs the timed effects. Nothing allocates after
    /// <see cref="Create"/>.
    /// </summary>
    public sealed class CombatFxPool : MonoBehaviour
    {
        const int BoltCount = 24, ImpactSources = 4, SparksPerImpact = 14, SmokeSlots = 6, WreckSparks = 40;
        const int MetalSparks = 22, WorldSparks = 8, DustPuffs = 5, FireballGlows = 6, ShockwaveDust = 28, DebrisCount = 16, DebrisPerWreck = 8, DebrisPanels = 10, PanelsPerWreck = 5;
        const float SmokePerSecond = 14f, FirePerSecond = 22f, FireSeconds = 10f, DebrisSeconds = 5f;
        // T5 (destroyed-car readability): while a wreck burns its smoke is a dense dark column (BurningSmokePerSecond, bigger and longer-lived
        // puffs) that reads against a daylight sky from 100 m; after the fire it smoulders thinner, with a few embers that read at night
        const float BurningSmokePerSecond = 26f, EmbersPerSecond = 5f;
        /// <summary>CB16: the muzzle flash, about a metre across and visible for at least 3 frames at 60 fps.</summary>
        public const float MuzzleFlashSize = 0.9f, MuzzleFlashSeconds = 0.075f;
        // CB 5.3: the muzzle light sits MuzzleLightAhead m in front of the barrel, at half the old strength and range: at
        // 0.3 m ahead it flooded our own roof and rear glass white on every shot (CB 4 playtest)
        const float FlashIntensity = 3f, DeployFlashSeconds = 0.3f, MuzzleLightAhead = 1.5f, FlashRange = 4f;
        /// <summary>T5: the muzzle flash seen from straight behind the barrel is this strong (1 seen from the side or the front), and never
        /// covers more than this share of the screen height (CAM-Q's 01_burst: the 0.9 m flash at 6 m glared over the target).</summary>
        public const float FlashBehindStrength = 0.22f, FlashMaxScreen = 0.045f;
        const float BoltFormMetres = 10f;
        /// <summary>T5: debris starts this far above the wreck's highest collider, m (more than half the largest piece's diagonal at 120 %).</summary>
        const float DebrisClearance = 0.75f;
        const int DeployRingSparks = 28;
        // CB17: the tracer's hot core is this share of its width; it never draws thinner than ~4 px at 1600x900 (width per metre
        // from the camera); the round head that reads end-on is this much wider than the ribbon
        const float CoreFraction = 0.3f, MinWidthPerMetre = 0.008f, HeadScale = 1.3f;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), BaseMap = Shader.PropertyToID("_BaseMap");

        /// <summary>CB13: a simulated projectile (it used to fly to a hit decided at fire time). CB17: drawn as a camera-facing
        /// tracer ribbon <see cref="T"/> and a round head <see cref="H"/>.</summary>
        struct Bolt
        {
            public Transform T, H;
            public bool Active;
            public Vector3 Pos, Vel;
            public float Travelled;
            public Rigidbody Ignore;   // the shooter's own body: a shot leaving it does not hit it
            public LaserImpact Shot;   // direction, dent strength and shooter; the hit fills the rest
        }

        static readonly RaycastHit[] sweepHits = new RaycastHit[16];

        CombatFormProfile profile;
        Action<LaserImpact> arrived;
        Bolt[] bolts;
        Transform[] scorch;
        Transform[] scorchFollow;              // the car a mark rides on, else null
        Vector3[] scorchLocalPos;
        Quaternion[] scorchLocalRot;
        int scorchNext, impactNext;
        ParticleSystem glow, sparks, smoke, dust, fire;
        readonly Transform[] smokers = new Transform[SmokeSlots];
        readonly float[] smokeDebt = new float[SmokeSlots], fireLeft = new float[SmokeSlots], fireDebt = new float[SmokeSlots];
        int smokeNext;
        Material smokeMat, dustMat;
        Texture2D softDot, tracerTex, smokeTex;
        Light flashLight;
        float flashAge = 99f, flashLength = MuzzleFlashSeconds, flashPeak = FlashIntensity;
        AudioSource shotSource;
        AudioSource[] impactSources;
        AudioClip zap, crack, clang, servoUp, servoDown, powerUp;
        Mesh boltMesh, headMesh, discMesh;
        Mesh[] debrisMeshes;
        MaterialPropertyBlock debrisPaint;
        readonly System.Collections.Generic.List<Collider> wreckColliders = new System.Collections.Generic.List<Collider>(16);
        Material glowMat, sparkMat;
        Rigidbody[] debris;
        float[] debrisAge;
        int panelNext, partNext = DebrisPanels;

        /// <summary>Bolts in flight.</summary>
        public int ActiveBolts { get; private set; }
        /// <summary>Scorch marks placed since creation.</summary>
        public int ScorchCount { get; private set; }
        /// <summary>Impact flashes since creation.</summary>
        public int ImpactCount { get; private set; }
        /// <summary>Wrecked cars smoking now.</summary>
        public int Smoking { get; private set; }
        /// <summary>Deploy flourishes played (CB 4.3).</summary>
        public int TransformFlashes { get; private set; }
        /// <summary>CB16: muzzle flashes played, and where the last one was.</summary>
        public int MuzzleFlashes { get; private set; }
        public Vector3 LastMuzzle { get; private set; }
        /// <summary>T5: the last muzzle flash's strength (0..1) and size (m) as the main camera saw it.</summary>
        public float LastFlashStrength { get; private set; } = 1f;
        public float LastFlashSize { get; private set; } = MuzzleFlashSize;
        /// <summary>CB16: where the last projectile was launched.</summary>
        public Vector3 LastLaunch { get; private set; }
        /// <summary>CB17: impacts by what was hit (<see cref="ImpactKind"/>), destructions played, debris pieces flying, cars burning.</summary>
        public int MetalImpacts { get; private set; }
        public int WorldImpacts { get; private set; }
        public int Destructions { get; private set; }
        public int DebrisActive { get; private set; }
        /// <summary>T5: the paint the last wreck's panels were given.</summary>
        public Color LastDebrisPaint { get; private set; }
        public int Burning { get; private set; }

        /// <summary>CB11: the pool for effects not caused by a shot (a car destroyed by a crash smokes and burns too). T6: the oldest live pool
        /// that is not a hostile's (the player's, also after a car swap mid-fight), so a despawned hostile never takes the city's wreck smoke
        /// with it. T6 follow-up: destroyed entries are dropped here (an edit-mode pool never gets OnDestroy, and domain reload is off).</summary>
        public static CombatFxPool Active
        {
            get
            {
                pools.RemoveAll(x => x == null);
                foreach (var p in pools) if (!p.aiOwned) return p;
                return pools.Count > 0 ? pools[0] : null;
            }
        }
        static readonly System.Collections.Generic.List<CombatFxPool> pools = new System.Collections.Generic.List<CombatFxPool>();
        bool aiOwned;
        const float ShotSpatial = 0.35f;

        /// <summary>T6 follow-up: a hostile's pool. It is never <see cref="Active"/> while another pool lives, and its shot and servo sounds
        /// are fully 3D (the player's own stay mostly 2D, at the listener).</summary>
        public bool AiOwned
        {
            get => aiOwned;
            set { aiOwned = value; if (shotSource != null) shotSource.spatialBlend = value ? 1f : ShotSpatial; }
        }

        /// <summary>T6 follow-up: a restored car (a respawn, a rival reset, a traffic car back from the pool) stops smoking and burning in
        /// every pool, and its scorch marks go.</summary>
        public static void ReleaseEverywhere(Transform car)
        {
            foreach (var p in pools) if (p != null) p.Release(car);
        }

        void Release(Transform car)
        {
            for (int i = 0; i < SmokeSlots; i++)
            {
                if (ReferenceEquals(smokers[i], null) || smokers[i] != car) continue;
                smokers[i] = null;
                Smoking--;
                if (fireLeft[i] > 0f) { fireLeft[i] = 0f; Burning--; }
            }
            if (scorch == null || scorchFollow == null) return;
            for (int i = 0; i < scorch.Length; i++)
                if (!ReferenceEquals(scorchFollow[i], null) && scorchFollow[i] == car) { scorchFollow[i] = null; scorch[i].gameObject.SetActive(false); }
        }

        public static CombatFxPool Create(CombatFormProfile profile, Action<LaserImpact> onArrived)
        {
            var go = new GameObject("CombatFX");   // world space: bolts and marks do not ride with the car
            var pool = go.AddComponent<CombatFxPool>();
            pool.Init(profile, onArrived);
            pools.Add(pool);
            return pool;
        }

        void Init(CombatFormProfile p, Action<LaserImpact> onArrived)
        {
            profile = p;
            arrived = onArrived;
            var lib = VeyraMaterialLibrary.Active;
            Material additive = null, alpha = null;
            if (lib != null)
            {
                lib.TryGet(VeyraMat.FxUnlitAdditive, out additive);
                lib.TryGet(VeyraMat.FxUnlitAlpha, out alpha);
            }

            // CB 5.1: the library's particle templates have no texture and URP draws such particles as hard squares (the
            // CB 4 playtest's deploy flash filled the screen with one); every particle here takes one soft round dot
            softDot = SoftDot(32);
            // CB17: the tracer is a camera-facing ribbon with a soft generated texture (hot core, glow, fading trail) and a round
            // head, replacing the 8 cm box
            boltMesh = TracerQuad();
            headMesh = HeadQuad();
            tracerTex = TracerTexture(32, 64, Mathf.Clamp01(p.TracerSeconds / Mathf.Max(1e-3f, p.TrailSeconds)));
            var tracerBlock = new MaterialPropertyBlock();
            tracerBlock.SetColor(BaseColor, p.BoltColour);
            tracerBlock.SetTexture(BaseMap, tracerTex);
            var headBlock = new MaterialPropertyBlock();
            headBlock.SetColor(BaseColor, p.BoltColour);
            headBlock.SetTexture(BaseMap, softDot);
            bolts = new Bolt[BoltCount];
            for (int i = 0; i < BoltCount; i++)
            {
                bolts[i].T = MeshObject("Tracer", boltMesh, additive, tracerBlock);
                bolts[i].T.gameObject.SetActive(false);
                bolts[i].H = MeshObject("TracerHead", headMesh, additive, headBlock);
                bolts[i].H.gameObject.SetActive(false);
            }

            discMesh = Disc(16);
            var scorchBlock = new MaterialPropertyBlock();
            scorchBlock.SetColor(BaseColor, new Color(0.02f, 0.018f, 0.015f, 0.78f));
            scorch = new Transform[Mathf.Clamp(p.ScorchMarks, 1, 256)];
            scorchFollow = new Transform[scorch.Length];
            scorchLocalPos = new Vector3[scorch.Length];
            scorchLocalRot = new Quaternion[scorch.Length];
            for (int i = 0; i < scorch.Length; i++)
            {
                scorch[i] = MeshObject("Scorch", discMesh, alpha, scorchBlock);
                scorch[i].gameObject.SetActive(false);
            }

            glowMat = RuntimeMaterials.NewParticle("CombatGlow", true);
            if (glowMat != null) { glowMat.SetColor(BaseColor, p.FlashColour); glowMat.SetTexture(BaseMap, softDot); }
            sparkMat = RuntimeMaterials.NewParticle("CombatSparks", true);
            if (sparkMat != null) { sparkMat.SetColor(BaseColor, new Color(4f, 2.2f, 0.8f, 1f)); sparkMat.SetTexture(BaseMap, softDot); }
            glow = Particles("Glow", glowMat, 0f, false, 64);
            sparks = Particles("Sparks", sparkMat, 1.2f, true, 400);
            smokeMat = RuntimeMaterials.NewParticleSoft("CombatSmoke");
            // T5: darker, and a soft noisy puff instead of the round dot: dense dark puffs of the dot read as black discs close up
            smokeTex = SmokePuff(64, 7);
            if (smokeMat != null) { smokeMat.SetColor(BaseColor, new Color(0.1f, 0.095f, 0.09f, 0.62f)); smokeMat.SetTexture(BaseMap, smokeTex); }
            smoke = Particles("Smoke", smokeMat, -0.03f, false, 700);
            dustMat = RuntimeMaterials.NewParticleSoft("CombatDust");   // CB17: world hits and the destruction shockwave
            if (dustMat != null) { dustMat.SetColor(BaseColor, new Color(0.52f, 0.48f, 0.42f, 0.55f)); dustMat.SetTexture(BaseMap, softDot); }
            dust = Particles("Dust", dustMat, 0.05f, false, 160);
            fire = Particles("Fire", glowMat, -0.15f, false, 300);   // CB17: a destroyed car burns (flames rise)

            // CB17: pooled wreck debris on the Debris layer (wheels never stand on it, P1), lent out round-robin. T5: car parts instead of
            // grey boxes: the first DebrisPanels pieces are body panels (bent, curved, stiffened) that take the wreck's paint by property
            // block, the rest dark mechanical bits (a wheel, a bracket, an exhaust pipe). All made here, once: nothing is added per wreck.
            Material paintMat = null, darkMat = null, rubberMat = null, pipeMat = null;
            if (lib != null)
            {
                lib.TryGet(VeyraMat.MetalPainted, out paintMat);
                lib.TryGet(VeyraMat.PlasticDark, out darkMat);
                lib.TryGet(VeyraMat.Rubber, out rubberMat);
                lib.TryGet(VeyraMat.MetalGalvanized, out pipeMat);
            }
            debrisMeshes = DebrisMeshes();
            debris = new Rigidbody[DebrisCount];
            debrisAge = new float[DebrisCount];
            debrisPaint = new MaterialPropertyBlock();
            for (int i = 0; i < DebrisCount; i++)
            {
                bool panel = i < DebrisPanels;
                int shape = panel ? i % 3 : 3 + (i - DebrisPanels) % 3;
                var mat = panel ? paintMat : shape == 3 ? rubberMat : shape == 4 ? darkMat : pipeMat;
                var d = MeshObject(panel ? "DebrisPanel" : "DebrisPart", debrisMeshes[shape], mat != null ? mat : darkMat, null);
                d.gameObject.layer = VeyraLayers.Debris;
                var mr = d.GetComponent<MeshRenderer>();
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
                d.gameObject.AddComponent<BoxCollider>();   // fitted to the mesh's bounds
                var rb = d.gameObject.AddComponent<Rigidbody>();
                rb.mass = panel ? 6f : shape == 3 ? 14f : 4f;
                debris[i] = rb;
                debrisAge[i] = 99f;
                d.gameObject.SetActive(false);
            }

            var lgo = new GameObject("MuzzleLight");
            lgo.transform.SetParent(transform, false);
            flashLight = lgo.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.range = FlashRange;
            flashLight.color = new Color(1f, 0.62f, 0.28f);
            flashLight.shadows = LightShadows.None;
            flashLight.intensity = 0f;
            flashLight.enabled = false;

            zap = Synth.Zap();
            crack = Synth.Crack();
            clang = Synth.Clang();
            servoUp = Synth.Servo(true);
            servoDown = Synth.Servo(false);
            powerUp = Synth.PowerUp();
            shotSource = Source("Shot", ShotSpatial);
            impactSources = new AudioSource[ImpactSources];
            for (int i = 0; i < ImpactSources; i++) impactSources[i] = Source("Impact", 1f);
        }

        /// <summary>
        /// T5: the debris shapes, in metres: 0 a bent body panel (a plate with a lip folded 40 degrees), 1 a curved wing panel, 2 a stiffened
        /// door skin (a plate with a ridge), 3 a wheel, 4 an L bracket with a boss, 5 an exhaust pipe.
        /// </summary>
        static Mesh[] DebrisMeshes()
        {
            var meshes = new Mesh[6];
            var b = new ProcMeshBuilder(1);
            var id = Matrix4x4.identity;
            b.Box(id, 0, Vector3.zero, new Vector3(0.9f, 0.03f, 0.6f));
            b.Box(Matrix4x4.TRS(new Vector3(0f, 0f, 0.3f), Quaternion.Euler(-40f, 0f, 0f), Vector3.one), 0, new Vector3(0f, 0f, 0.12f), new Vector3(0.9f, 0.03f, 0.24f));
            meshes[0] = b.ToMesh("DebrisPanelBent");
            b.Clear();
            for (int k = 0; k < 5; k++)   // five strips round a 0.55 m arc: a wing or a bumper corner
            {
                float a = (k - 2) * 22f;
                var rot = Quaternion.Euler(a, 0f, 0f);
                b.Box(Matrix4x4.TRS(rot * new Vector3(0f, 0.55f, 0f) - new Vector3(0f, 0.55f, 0f), rot, Vector3.one), 0, Vector3.zero, new Vector3(0.7f, 0.03f, 0.22f));
            }
            meshes[1] = b.ToMesh("DebrisPanelCurved");
            b.Clear();
            b.Box(id, 0, Vector3.zero, new Vector3(0.75f, 0.03f, 0.5f));
            b.Box(id, 0, new Vector3(0f, 0.035f, 0.1f), new Vector3(0.75f, 0.04f, 0.05f));
            b.Box(id, 0, new Vector3(0.33f, 0.035f, 0f), new Vector3(0.05f, 0.04f, 0.5f));
            meshes[2] = b.ToMesh("DebrisPanelDoor");
            b.Clear();
            var side = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0f, 0f, 90f), Vector3.one);   // axle along x
            b.Cylinder(side, 0, Vector3.zero, 0.32f, 0.22f, 14);
            meshes[3] = b.ToMesh("DebrisWheel");
            b.Clear();
            b.Box(id, 0, new Vector3(0.12f, 0f, 0f), new Vector3(0.36f, 0.06f, 0.08f));
            b.Box(id, 0, new Vector3(-0.03f, 0.12f, 0f), new Vector3(0.06f, 0.3f, 0.08f));
            b.Cylinder(side, 0, new Vector3(0.24f, 0.03f, 0f), 0.07f, 0.12f, 8);   // `side` maps (x, y, z) to (-y, x, z): the boss tops the upright
            meshes[4] = b.ToMesh("DebrisBracket");
            b.Clear();
            b.Cylinder(Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(90f, 0f, 0f), Vector3.one), 0, Vector3.zero, 0.05f, 0.75f, 8);
            b.Cylinder(Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(90f, 0f, 0f), Vector3.one), 0, new Vector3(0f, 0.4f, 0f), 0.09f, 0.18f, 10);
            meshes[5] = b.ToMesh("DebrisPipe");
            return meshes;
        }

        /// <summary>T5: a smoke puff (white; the material tints it): a soft round falloff broken up by two octaves of value noise, so overlapping
        /// puffs build a billowing column instead of a stack of discs. Deterministic (<paramref name="seed"/>).</summary>
        static Texture2D SmokePuff(int s, int seed)
        {
            var rnd = new System.Random(seed);
            float[,] lo = new float[9, 9], hi = new float[17, 17];
            for (int y = 0; y < 9; y++) for (int x = 0; x < 9; x++) lo[x, y] = (float)rnd.NextDouble();
            for (int y = 0; y < 17; y++) for (int x = 0; x < 17; x++) hi[x, y] = (float)rnd.NextDouble();
            float Sample(float[,] g, int n, float u, float v)
            {
                float fx = u * n, fy = v * n;
                int x0 = Mathf.Min(n - 1, (int)fx), y0 = Mathf.Min(n - 1, (int)fy);
                float tx = Mathf.SmoothStep(0f, 1f, fx - x0), ty = Mathf.SmoothStep(0f, 1f, fy - y0);
                return Mathf.Lerp(Mathf.Lerp(g[x0, y0], g[x0 + 1, y0], tx), Mathf.Lerp(g[x0, y0 + 1], g[x0 + 1, y0 + 1], tx), ty);
            }
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CombatSmokePuff" };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float u = (x + 0.5f) / s, v = (y + 0.5f) / s;
                    float d = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
                    float noise = 0.65f * Sample(lo, 8, u, v) + 0.35f * Sample(hi, 16, u, v);
                    float edge = Mathf.Clamp01(1f - d * (0.85f + 0.3f * noise));   // a ragged rim
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(edge * edge * (0.45f + 0.75f * noise))));
                }
            tex.Apply();
            return tex;
        }

        /// <summary>A soft round dot (white, alpha falling to 0 at the edge), as the nitro ring and the spray mist do.</summary>
        static Texture2D SoftDot(int s)
        {
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CombatSoftDot" };
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(s * 0.5f, s * 0.5f)) / (s * 0.5f);
                    float a = Mathf.Clamp01(1f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            tex.Apply();
            return tex;
        }

        /// <summary>CB17: the tracer ribbon: a double-sided quad 1 wide (x) and 1 long, head at z 0 and tail at z -1, facing +Y;
        /// v runs from 1 at the head to 0 at the tail.</summary>
        static Mesh TracerQuad()
        {
            var m = new Mesh { name = "Tracer" };
            m.vertices = new[] { new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 0f, -1f), new Vector3(-0.5f, 0f, -1f) };
            m.uv = new[] { new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f), new Vector2(0f, 0f) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>CB17: the tracer's round head: a double-sided unit quad in the XY plane, turned to the camera.</summary>
        static Mesh HeadQuad()
        {
            var m = new Mesh { name = "TracerHead" };
            m.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            m.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2 };
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// CB17: the tracer's soft texture (white; the colour comes from the bolt colour). Across: a hot core (<see cref="CoreFraction"/>
        /// of the width) inside a soft glow. Along: the front <paramref name="bright"/> share (speed x TracerSeconds of the
        /// speed x TrailSeconds ribbon) at full strength, fading to nothing at the tail.
        /// </summary>
        static Texture2D TracerTexture(int w, int h, float bright)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "CombatTracer" };
            float fadeEnd = Mathf.Max(1e-3f, 1f - bright);
            for (int y = 0; y < h; y++)
            {
                float v = (y + 0.5f) / h;   // 1 at the head
                float along = v >= fadeEnd ? 1f : (v / fadeEnd) * (v / fadeEnd);
                for (int x = 0; x < w; x++)
                {
                    float c = Mathf.Abs((x + 0.5f) / w - 0.5f) * 2f;   // 0 at the centre line, 1 at the edge
                    float core = Mathf.Clamp01((CoreFraction - c) / (CoreFraction * 0.4f));
                    float halo = 0.3f * (1f - c) * (1f - c);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Max(core, halo) * along)));
                }
            }
            tex.Apply();
            return tex;
        }

        Transform MeshObject(string name, Mesh mesh, Material mat, MaterialPropertyBlock block)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.SetPropertyBlock(block);
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        ParticleSystem Particles(string name, Material mat, float gravity, bool stretched, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = max;
            main.gravityModifier = gravity;
            var em = ps.emission;
            em.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            if (!stretched)
            {
                var size = ps.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 1.4f));
            }
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            if (stretched)
            {
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.velocityScale = 0.035f;
                rend.lengthScale = 1f;
            }
            ps.Play();
            return ps;
        }

        AudioSource Source(string name, float spatial)
        {
            var go = new GameObject(name + "Audio");
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = spatial;
            s.dopplerLevel = 0f;
            s.rolloffMode = AudioRolloffMode.Linear;
            s.minDistance = 4f;
            s.maxDistance = 140f;
            return s;
        }

        static Mesh Disc(int sides)
        {
            var v = new Vector3[sides + 1];
            var tris = new int[sides * 6];
            for (int i = 0; i < sides; i++)
            {
                float a = i * Mathf.PI * 2f / sides;
                v[i + 1] = new Vector3(Mathf.Cos(a) * 0.5f, Mathf.Sin(a) * 0.5f, 0f);
                int j = i + 1, k = i == sides - 1 ? 1 : i + 2;
                tris[i * 6] = 0; tris[i * 6 + 1] = j; tris[i * 6 + 2] = k;          // front
                tris[i * 6 + 3] = 0; tris[i * 6 + 4] = k; tris[i * 6 + 5] = j;      // back (double-sided)
            }
            var m = new Mesh { name = "ScorchDisc", vertices = v, triangles = tris };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        /// <summary>
        /// CB13: fires a projectile from <paramref name="origin"/> at <paramref name="velocity"/> (the muzzle speed plus the shooter's
        /// velocity). <see cref="Step"/> moves it every physics step and reports what it meets through <c>onArrived</c>; nothing is
        /// decided at fire time, so a moving target can be missed and a wall in the way takes the shot.
        /// </summary>
        public void Launch(Vector3 origin, Vector3 velocity, in LaserImpact shot)
        {
            int k = -1;
            for (int i = 0; i < bolts.Length; i++)
                if (!bolts[i].Active) { k = i; break; }
            if (k < 0) { k = 0; Expire(ref bolts[0]); }   // pool full (it never is at the default fire rate): the oldest goes, no hit
            ref Bolt b = ref bolts[k];
            b.Active = true;
            b.Pos = origin;
            b.Vel = velocity;
            b.Travelled = 0f;
            b.Shot = shot;
            b.Ignore = shot.Shooter != null ? shot.Shooter.Body : null;
            LastLaunch = origin;
            // CB16: visible at the barrel on the shot's own frame (Present turns it to the camera from the next frame on)
            b.T.SetPositionAndRotation(origin, velocity.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(velocity) : Quaternion.identity);
            b.T.localScale = new Vector3(profile.TracerWidth, 1f, 0.05f);
            b.H.position = origin;
            b.H.localScale = Vector3.one * (profile.TracerWidth * HeadScale);
            b.T.gameObject.SetActive(true);
            b.H.gameObject.SetActive(true);
            ActiveBolts++;
        }

        void Expire(ref Bolt b)
        {
            if (!b.Active) return;
            b.Active = false;
            b.T.gameObject.SetActive(false);
            b.H.gameObject.SetActive(false);
            ActiveBolts--;
        }

        void LateUpdate()
        {
            if (ActiveBolts == 0) return;
            var cam = Camera.main;
            if (cam != null) Present(cam.transform.position, cam.transform.rotation);
        }

        /// <summary>
        /// CB17: lays every tracer out for a camera at <paramref name="camPos"/>: a ribbon along the flight, turned about it to face the
        /// camera, as long as the trail (speed x TrailSeconds, shorter just out of the barrel) and never thinner than ~4 px; and a round
        /// head facing the camera, so a shot flying straight away still reads. Allocation-free; FrameCost "CombatFx".
        /// </summary>
        public void Present(Vector3 camPos, Quaternion camRot)
        {
            long t0 = FrameCost.Start();
            for (int i = 0; i < bolts.Length; i++)
            {
                ref Bolt b = ref bolts[i];
                if (!b.Active) continue;
                float speed = b.Vel.magnitude;
                if (speed < 1e-3f) continue;
                Vector3 dir = b.Vel / speed;
                Vector3 toCam = camPos - b.Pos;
                // T5: a bolt forms over its first BoltFormMetres (40 % of its width at the barrel), so a fresh shot's head is not a second
                // flash over the turret in the chase view
                float formed = Mathf.Lerp(0.4f, 1f, Mathf.Clamp01(b.Travelled / BoltFormMetres));
                float width = Mathf.Max(profile.TracerWidth * formed, toCam.magnitude * MinWidthPerMetre);
                Vector3 up = toCam - dir * Vector3.Dot(toCam, dir);   // the ribbon's face toward the camera
                if (up.sqrMagnitude < 1e-6f) up = Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.forward;
                b.T.SetPositionAndRotation(b.Pos, Quaternion.LookRotation(dir, up));
                b.T.localScale = new Vector3(width, 1f, Mathf.Clamp(b.Travelled, 0.05f, speed * profile.TrailSeconds));
                b.H.SetPositionAndRotation(b.Pos, camRot);
                float hs = width * HeadScale;
                b.H.localScale = new Vector3(hs, hs, 1f);
            }
            FrameCost.Stop("CombatFx", t0);
        }

        /// <summary>CB17: a tracer's ribbon length, width, which way its face looks and which way it runs, and its head's position (tests).</summary>
        public bool TracerShape(int activeIndex, out float length, out float width, out Vector3 face, out Vector3 along, out Vector3 head)
        {
            length = width = 0f;
            face = along = head = default;
            for (int i = 0, n = 0; i < bolts.Length; i++)
            {
                if (!bolts[i].Active || n++ != activeIndex) continue;
                var t = bolts[i].T;
                length = t.localScale.z;
                width = t.localScale.x;
                face = t.up;
                along = t.forward;
                head = bolts[i].H.position;
                return true;
            }
            return false;
        }

        /// <summary>
        /// CB13: one physics step of every projectile: a sphere of <see cref="CombatFormProfile.BoltRadius"/> swept from where it is to where
        /// it will be (so no thin wall is skipped however fast it flies), the nearest hit that is not the shooter taking the shot; a walker
        /// (walkers have no colliders) nearer than that takes it instead. Allocation-free.
        /// </summary>
        public void Step(float dt, Pedestrians walkers)
        {
            if (dt <= 0f || ActiveBolts == 0) return;
            bool people = walkers != null && walkers.enabled && walkers.gameObject.activeInHierarchy;
            float radius = Mathf.Max(0.01f, profile.BoltRadius);
            for (int i = 0; i < bolts.Length; i++)
            {
                ref Bolt b = ref bolts[i];
                if (!b.Active) continue;
                Vector3 move = b.Vel * dt;
                float dist = move.magnitude;
                if (dist < 1e-5f) { Expire(ref b); continue; }
                Vector3 dir = move / dist;
                int n = Physics.SphereCastNonAlloc(b.Pos, radius, dir, sweepHits, dist, VeyraLayers.CombatMask, QueryTriggerInteraction.Ignore);
                int best = -1;
                for (int k = 0; k < n; k++)
                    if ((b.Ignore == null || sweepHits[k].rigidbody != b.Ignore) && (best < 0 || sweepHits[k].distance < sweepHits[best].distance)) best = k;
                float reach = best >= 0 ? sweepHits[best].distance : dist;
                var impact = b.Shot;
                impact.Direction = dir;
                if (people && walkers.Raycast(b.Pos, dir, reach, out float walkerDistance, out int walker))
                {
                    impact.Point = b.Pos + dir * walkerDistance; impact.Normal = -dir; impact.HitWalker = true; impact.Walker = walker;
                    Expire(ref b);
                    arrived?.Invoke(impact);
                    continue;
                }
                if (best >= 0)
                {
                    var h = sweepHits[best];
                    bool inside = h.distance <= 0f;   // the sweep started inside the collider: no contact point is reported
                    impact.Point = inside ? b.Pos : h.point; impact.Normal = inside ? -dir : h.normal;
                    impact.Collider = h.collider; impact.Body = h.rigidbody;
                    Expire(ref b);
                    arrived?.Invoke(impact);
                    continue;
                }
                b.Pos += move;
                b.Travelled += dist;
                if (b.Travelled >= profile.RangeMetres) Expire(ref b);   // CB17: drawn per frame in Present
            }
        }

        /// <summary>
        /// T5: how the muzzle flash looks from a camera at <paramref name="camPos"/> looking along <paramref name="camFwd"/>. Directional: full
        /// strength seen from the side or the front, down to <see cref="FlashBehindStrength"/> seen from behind the barrel (the chase view of our
        /// own shot, where the old flash covered the road and the target at the middle of the screen). <paramref name="size"/> is capped so the
        /// flash never covers more than <see cref="FlashMaxScreen"/> of the screen height at <paramref name="fovDeg"/>.
        /// </summary>
        public static void FlashLook(Vector3 muzzle, Vector3 direction, Vector3 camPos, Vector3 camFwd, float fovDeg, out float strength, out float size)
        {
            Vector3 toFlash = muzzle - camPos;
            float dist = toFlash.magnitude;
            float behind = dist > 1e-3f ? Mathf.Clamp01(Vector3.Dot(direction, toFlash / dist)) : 1f;   // 1: the barrel points straight away from the camera
            bool inView = Vector3.Dot(camFwd, toFlash) > 0f;
            strength = Mathf.Lerp(1f, FlashBehindStrength, behind * behind);
            float cap = inView ? FlashMaxScreen * 2f * dist * Mathf.Tan(0.5f * Mathf.Clamp(fovDeg, 20f, 120f) * Mathf.Deg2Rad) : MuzzleFlashSize;
            size = Mathf.Min(MuzzleFlashSize, cap);
        }

        /// <summary>Muzzle flash, light and shot sound. CB16: a soft flash about a metre across (<see cref="MuzzleFlashSize"/>) with a
        /// smaller tongue along the shot and a hot core at the barrel, for <see cref="MuzzleFlashSeconds"/> (at least 3 frames at 60 fps).
        /// T5: directional and capped on screen (<see cref="FlashLook"/>): most of it is a tongue out along the barrel, and the light dims
        /// with it, so our own chase view keeps the target and the tracer readable through the flash.</summary>
        public void Muzzle(Vector3 position, Vector3 direction)
        {
            MuzzleFlashes++;
            LastMuzzle = position;
            float strength = 1f, size = MuzzleFlashSize;
            var cam = Camera.main;
            if (cam != null) FlashLook(position, direction, cam.transform.position, cam.transform.forward, cam.fieldOfView, out strength, out size);
            LastFlashStrength = strength;
            LastFlashSize = size;
            byte c = (byte)Mathf.RoundToInt(255f * strength);
            var ep = new ParticleSystem.EmitParams
            {
                position = position + direction * 0.05f, velocity = Vector3.zero, startSize = size * 0.4f, startLifetime = MuzzleFlashSeconds,
                startColor = new Color32(c, c, c, 255), applyShapeToPosition = false,   // additive: the colour sets the strength (alpha would square it)
            };
            glow.Emit(ep, 1);   // the hot core at the barrel
            ep.position = position + direction * 0.35f;
            ep.startSize = size * 0.75f;
            glow.Emit(ep, 1);   // the flash, pushed out along the shot
            ep.position = position + direction * 0.9f;
            ep.startSize = size * 0.5f;
            glow.Emit(ep, 1);   // the tongue
            flashLight.transform.position = position + direction * MuzzleLightAhead;
            flashAge = 0f;
            flashLength = MuzzleFlashSeconds;
            flashPeak = FlashIntensity * strength;
            flashLight.intensity = flashPeak;
            flashLight.enabled = true;
            if (Application.isPlaying)
            {
                shotSource.transform.position = position;
                shotSource.pitch = Random.Range(0.94f, 1.06f);
                shotSource.PlayOneShot(zap, profile.Volume * VehicleAudio.MasterVolume);
            }
        }

        /// <summary>
        /// Impact flash, sparks and sound at a hit. CB17, by what was hit: a vehicle or other loose body throws a burst of bright metal
        /// sparks and clangs; the world (its scorch mark is placed by the caller) throws a few sparks and a dust puff and cracks; a
        /// walker only flashes.
        /// </summary>
        public void Impact(Vector3 point, Vector3 normal, ImpactKind kind = ImpactKind.Static)
        {
            ImpactCount++;
            bool metal = kind == ImpactKind.Body || kind == ImpactKind.Traffic || kind == ImpactKind.Wreck;
            bool world = kind == ImpactKind.Static;
            if (metal) MetalImpacts++;
            if (world) WorldImpacts++;
            var ep = new ParticleSystem.EmitParams
            {
                position = point + normal * 0.06f, velocity = Vector3.zero, startSize = metal ? 1.2f : world ? 0.9f : 0.6f, startLifetime = 0.16f,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            int count = metal ? MetalSparks : world ? WorldSparks : 0;
            var sp = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = metal ? new Color32(255, 235, 190, 255) : new Color32(255, 200, 140, 255) };
            for (int i = 0; i < count; i++)
            {
                sp.position = point + normal * 0.03f;
                float fast = metal ? 1.5f : 1f;
                sp.velocity = (normal * Random.Range(1.5f, 6f) + Random.insideUnitSphere * 4f) * fast + Vector3.up * Random.Range(0.5f, 3f);
                sp.startLifetime = Random.Range(0.25f, 0.6f);
                sp.startSize = Random.Range(0.025f, 0.05f);
                sparks.Emit(sp, 1);
            }
            if (world)
            {
                var puff = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 255, 255, 255) };
                for (int i = 0; i < DustPuffs; i++)
                {
                    puff.position = point + normal * 0.1f;
                    puff.velocity = normal * Random.Range(0.6f, 1.6f) + Random.insideUnitSphere * 0.4f + Vector3.up * 0.3f;
                    puff.startSize = Random.Range(0.5f, 0.9f);
                    puff.startLifetime = Random.Range(0.8f, 1.3f);
                    dust.Emit(puff, 1);
                }
            }
            if (Application.isPlaying)
            {
                var s = impactSources[impactNext];
                impactNext = (impactNext + 1) % impactSources.Length;
                s.transform.position = point;
                s.pitch = Random.Range(0.85f, 1.15f);
                s.PlayOneShot(metal ? clang : crack, profile.Volume * VehicleAudio.MasterVolume);
            }
        }

        /// <summary>A scorch mark (the oldest mark is reused when all are placed). With <paramref name="follow"/> (a car)
        /// the smaller mark rides with it and disappears when the car is pooled or destroyed.</summary>
        public void Scorch(Vector3 point, Vector3 normal, Transform follow = null)
        {
            if (normal.sqrMagnitude < 1e-6f) return;
            int i = scorchNext;
            var t = scorch[i];
            scorchNext = (scorchNext + 1) % scorch.Length;
            Vector3 pos = point + normal * 0.015f;
            Quaternion rot = Quaternion.LookRotation(-normal) * Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
            t.SetPositionAndRotation(pos, rot);
            float s = follow != null ? Random.Range(0.22f, 0.36f) : Random.Range(0.35f, 0.6f);
            t.localScale = new Vector3(s, s, s);
            scorchFollow[i] = follow;
            if (follow != null)
            {
                scorchLocalPos[i] = follow.InverseTransformPoint(pos);
                scorchLocalRot[i] = Quaternion.Inverse(follow.rotation) * rot;
            }
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
            ScorchCount++;
        }

        /// <summary>
        /// CB 3.3: a wrecked car: a big flash and a burst of sparks at the hit, then smoke from the engine bay until the
        /// car is pooled or destroyed. Up to <see cref="SmokeSlots"/> cars smoke at once; the oldest gives way. CB17: also a fireball,
        /// a shockwave ring of dust along the ground, pooled debris (Debris layer), and flames from the engine bay for
        /// <see cref="FireSeconds"/>. T5: the debris is car parts, the panels in <paramref name="paint"/> (the wreck's own paint, else grey).
        /// </summary>
        public void Wreck(Transform car, Vector3 point, Color? paint = null)
        {
            Destructions++;
            var ep = new ParticleSystem.EmitParams
            {
                position = point, velocity = Vector3.zero, startSize = 3.2f, startLifetime = 0.3f,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            ep.startColor = new Color32(255, 150, 70, 255);   // the fireball: big flame-coloured glows swelling as they rise
            for (int i = 0; i < FireballGlows; i++)
            {
                ep.position = point + Random.insideUnitSphere * 0.6f + Vector3.up * 0.3f;
                ep.velocity = Vector3.up * Random.Range(1.5f, 3f) + Random.insideUnitSphere;
                ep.startSize = Random.Range(2.2f, 3.4f);
                ep.startLifetime = Random.Range(0.6f, 0.9f);
                glow.Emit(ep, 1);
            }
            var sp = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 200, 120, 255) };
            for (int i = 0; i < WreckSparks; i++)
            {
                sp.position = point;
                sp.velocity = Random.insideUnitSphere * 7f + Vector3.up * Random.Range(1f, 5f);
                sp.startLifetime = Random.Range(0.4f, 1f);
                sp.startSize = Random.Range(0.03f, 0.06f);
                sparks.Emit(sp, 1);
            }
            float groundY = car != null ? car.position.y + 0.2f : point.y;   // the car's origin is at its wheels' contact height
            var ring = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 255, 255, 255) };
            for (int i = 0; i < ShockwaveDust; i++)
            {
                float a = i * (2f * Mathf.PI / ShockwaveDust);
                var outward = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                ring.position = new Vector3(point.x, groundY, point.z) + outward * 0.8f;
                ring.velocity = outward * Random.Range(9f, 11f);
                ring.startSize = Random.Range(0.8f, 1.2f);
                ring.startLifetime = Random.Range(0.4f, 0.55f);
                dust.Emit(ring, 1);
            }
            var pc = paint ?? new Color(0.45f, 0.45f, 0.47f, 1f);
            // T5: the pieces start clear above the wreck's own colliders: the bigger panels thrown from inside its roof shoved it
            // (depenetration), and CB 5.2 allows a wreck only the small bounded push of a hit
            float top = point.y + 1f;
            if (car != null)
            {
                car.GetComponentsInChildren(false, wreckColliders);
                foreach (var c in wreckColliders) if (!c.isTrigger) top = Mathf.Max(top, c.bounds.max.y + DebrisClearance);
            }
            for (int i = 0; i < DebrisPerWreck; i++) ThrowDebris(point, top, i < PanelsPerWreck, pc);
            if (car == null) return;
            for (int i = 0; i < SmokeSlots; i++)
                if (smokers[i] == car) { if (fireLeft[i] <= 0f) Burning++; fireLeft[i] = FireSeconds; return; }   // already smoking: burns again
            if (ReferenceEquals(smokers[smokeNext], null)) Smoking++;
            if (fireLeft[smokeNext] > 0f) Burning--;
            smokers[smokeNext] = car;
            smokeDebt[smokeNext] = 0f;
            fireLeft[smokeNext] = FireSeconds;
            fireDebt[smokeNext] = 0f;
            Burning++;
            smokeNext = (smokeNext + 1) % SmokeSlots;
        }

        /// <summary>CB17: lends out the next debris piece (round-robin), thrown up and out from above the wreck's hit point. T5: a body panel
        /// wearing <paramref name="paint"/> (scuffed a little darker, by property block) or a mechanical part, at 80-120 % of its size.</summary>
        void ThrowDebris(Vector3 point, float startY, bool panel, Color paint)
        {
            int k;
            if (panel) { k = panelNext; panelNext = (panelNext + 1) % DebrisPanels; }
            else { k = partNext; partNext = partNext + 1 >= debris.Length ? DebrisPanels : partNext + 1; }
            var rb = debris[k];
            var t = rb.transform;
            if (!rb.gameObject.activeSelf) DebrisActive++;
            debrisAge[k] = 0f;
            if (panel && rb.TryGetComponent<MeshRenderer>(out var mr))
            {
                debrisPaint.SetColor(BaseColor, Color.Lerp(paint, Color.black, Random.Range(0.05f, 0.3f)));
                mr.SetPropertyBlock(debrisPaint);
            }
            LastDebrisPaint = paint;
            Vector2 flat = Random.insideUnitCircle.normalized;
            t.localScale = Vector3.one * Random.Range(0.8f, 1.2f);
            t.SetPositionAndRotation(new Vector3(point.x, startY + Random.value * 0.6f, point.z) + new Vector3(flat.x, 0f, flat.y) * 0.4f, Random.rotation);
            rb.gameObject.SetActive(true);
            rb.position = t.position;
            rb.rotation = t.rotation;
            rb.linearVelocity = new Vector3(flat.x, 0f, flat.y) * Random.Range(2f, 5f) + Vector3.up * Random.Range(3.5f, 7f);
            rb.angularVelocity = Random.insideUnitSphere * 8f;
        }

        /// <summary>The transformation at the roof: the servo both ways; deploying also flashes, throws a ring of sparks,
        /// pulses the light and hums up (CB 4.3).</summary>
        public void PlayTransform(Vector3 position, bool deploying)
        {
            if (deploying)   // CB 4.3: a flash, a ring of sparks and a light pulse at the roof, and a power-up hum
            {
                TransformFlashes++;
                var ep = new ParticleSystem.EmitParams
                {
                    position = position, velocity = Vector3.zero, startSize = 1f, startLifetime = DeployFlashSeconds,   // ~4 m from the chase camera
                    startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
                };
                glow.Emit(ep, 1);
                var sp = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 220, 160, 255) };
                for (int i = 0; i < DeployRingSparks; i++)
                {
                    float a = i * (2f * Mathf.PI / DeployRingSparks);
                    sp.position = position;
                    sp.velocity = new Vector3(Mathf.Cos(a), 0.25f, Mathf.Sin(a)) * Random.Range(4f, 6f);
                    sp.startLifetime = Random.Range(0.3f, 0.5f);
                    sp.startSize = Random.Range(0.03f, 0.05f);
                    sparks.Emit(sp, 1);
                }
                flashLight.transform.position = position + Vector3.up * 0.3f;
                flashAge = 0f;
                flashLength = DeployFlashSeconds;
                flashPeak = FlashIntensity * 1.5f;
                flashLight.intensity = flashPeak;
                flashLight.enabled = true;
            }
            if (!Application.isPlaying) return;
            shotSource.transform.position = position;
            shotSource.pitch = 1f;
            float volume = profile.Volume * VehicleAudio.MasterVolume;
            shotSource.PlayOneShot(deploying ? servoUp : servoDown, 0.7f * volume);
            if (deploying) shotSource.PlayOneShot(powerUp, 0.55f * volume);
        }

        /// <summary>Fades the muzzle light and runs the timed effects (the projectiles move in <see cref="Step"/>).</summary>
        public void Tick(float dt)
        {
            if (flashLight.enabled)
            {
                flashAge += dt;
                float k = 1f - flashAge / flashLength;
                if (k <= 0f) { flashLight.enabled = false; flashLight.intensity = 0f; }
                else flashLight.intensity = flashPeak * k;
            }
            for (int i = 0; i < scorch.Length; i++)
            {
                var f = scorchFollow[i];
                if (ReferenceEquals(f, null)) continue;
                if (f == null || !f.gameObject.activeInHierarchy)   // the car was destroyed or pooled
                {
                    scorchFollow[i] = null;
                    scorch[i].gameObject.SetActive(false);
                    continue;
                }
                scorch[i].SetPositionAndRotation(f.TransformPoint(scorchLocalPos[i]), f.rotation * scorchLocalRot[i]);
            }
            var puff = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 255, 255, 255) };
            var flame = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 140, 60, 255) };
            for (int i = 0; i < SmokeSlots; i++)
            {
                var car = smokers[i];
                if (ReferenceEquals(car, null)) continue;
                if (car == null || !car.gameObject.activeInHierarchy)
                {
                    smokers[i] = null;
                    Smoking--;
                    if (fireLeft[i] > 0f) { fireLeft[i] = 0f; Burning--; }
                    continue;
                }
                bool burning = fireLeft[i] > 0f;
                if (burning)   // CB17: flames from the engine bay for the first FireSeconds
                {
                    fireLeft[i] -= dt;
                    if (fireLeft[i] <= 0f) Burning--;
                    fireDebt[i] += dt * FirePerSecond;
                    while (fireDebt[i] >= 1f)
                    {
                        fireDebt[i] -= 1f;
                        flame.position = car.TransformPoint(new Vector3(Random.Range(-0.5f, 0.5f), 0.8f, Random.Range(0.6f, 1.6f)));
                        flame.velocity = Vector3.up * Random.Range(1.8f, 3f) + Random.insideUnitSphere * 0.3f;
                        flame.startSize = Random.Range(0.5f, 1f);
                        flame.startLifetime = Random.Range(0.35f, 0.6f);
                        fire.Emit(flame, 1);
                    }
                }
                else
                {
                    fireDebt[i] += dt * EmbersPerSecond;   // T5: embers glow in the engine bay after the flames die
                    while (fireDebt[i] >= 1f)
                    {
                        fireDebt[i] -= 1f;
                        flame.position = car.TransformPoint(new Vector3(Random.Range(-0.45f, 0.45f), 0.75f, Random.Range(0.7f, 1.5f)));
                        flame.velocity = Vector3.up * Random.Range(0.4f, 1f) + Random.insideUnitSphere * 0.2f;
                        flame.startSize = Random.Range(0.18f, 0.35f);
                        flame.startLifetime = Random.Range(0.4f, 0.8f);
                        fire.Emit(flame, 1);
                    }
                }
                smokeDebt[i] += dt * (burning ? BurningSmokePerSecond : SmokePerSecond);
                while (smokeDebt[i] >= 1f)
                {
                    smokeDebt[i] -= 1f;
                    puff.position = car.TransformPoint(new Vector3(Random.Range(-0.4f, 0.4f), 0.9f, 1.2f));   // engine bay
                    puff.velocity = Vector3.up * (burning ? Random.Range(2f, 3.2f) : Random.Range(1.2f, 2.2f)) + Random.insideUnitSphere * 0.4f;
                    puff.startSize = burning ? Random.Range(1.7f, 2.9f) : Random.Range(1f, 1.8f);
                    puff.rotation = Random.Range(0f, 360f);   // T5: the noisy puffs never line up
                    puff.startLifetime = burning ? Random.Range(3f, 4.2f) : Random.Range(2.2f, 3.4f);
                    smoke.Emit(puff, 1);
                }
            }
            for (int i = 0; i < debris.Length; i++)   // CB17: debris goes back to the pool after DebrisSeconds
            {
                if (debrisAge[i] >= DebrisSeconds) continue;
                debrisAge[i] += dt;
                if (debrisAge[i] >= DebrisSeconds && debris[i].gameObject.activeSelf) { debris[i].gameObject.SetActive(false); DebrisActive--; }
            }
        }

        void OnDestroy()
        {
            pools.Remove(this);
            Kill(boltMesh);
            Kill(headMesh);
            Kill(discMesh);
            if (debrisMeshes != null) foreach (var m in debrisMeshes) Kill(m);
            Kill(glowMat);
            Kill(sparkMat);
            Kill(smokeMat);
            Kill(dustMat);
            Kill(softDot);
            Kill(smokeTex);
            Kill(tracerTex);
            Kill(zap);
            Kill(crack);
            Kill(clang);
            Kill(servoUp);
            Kill(servoDown);
            Kill(powerUp);
        }

        static void Kill(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        /// <summary>Synthesized weapon sounds (original, generated at start-up).</summary>
        static class Synth
        {
            static int Rate => AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;

            /// <summary>Laser shot: a fast falling sweep over a short noise burst.</summary>
            public static AudioClip Zap()
            {
                int sr = Rate, n = Mathf.RoundToInt(sr * 0.17f);
                var d = new float[n];
                var r = new System.Random(4127);
                float phase = 0f, phase2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float f = 260f + 1700f * Mathf.Exp(-t * 26f);
                    phase += 2f * Mathf.PI * f / sr;
                    phase2 += 2f * Mathf.PI * f * 1.51f / sr;
                    float env = Mathf.Min(1f, t * 900f) * Mathf.Exp(-t * 19f);
                    float tone = (float)System.Math.Tanh(Mathf.Sin(phase) * 2.2f) * 0.55f + Mathf.Sin(phase2) * 0.2f;
                    float noise = (float)(r.NextDouble() * 2 - 1) * Mathf.Exp(-t * 60f) * 0.35f;
                    d[i] = (tone + noise) * env;
                }
                var c = AudioClip.Create("LaserZap", n, 1, sr, false);
                c.SetData(d, 0);
                return c;
            }

            /// <summary>Impact: a filtered noise crack with a low thump.</summary>
            public static AudioClip Crack()
            {
                int sr = Rate, n = Mathf.RoundToInt(sr * 0.24f);
                var d = new float[n];
                var r = new System.Random(9311);
                float lp = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    lp += ((float)(r.NextDouble() * 2 - 1) - lp) * 0.35f;
                    float env = Mathf.Min(1f, t * 1500f) * Mathf.Exp(-t * 22f);
                    d[i] = (lp * 1.4f + Mathf.Sin(2f * Mathf.PI * 70f * t) * 0.6f * Mathf.Exp(-t * 30f)) * env;
                }
                var c = AudioClip.Create("LaserCrack", n, 1, sr, false);
                c.SetData(d, 0);
                return c;
            }

            /// <summary>CB17: a hit on metal: a short inharmonic ring (four decaying partials) over a noise tick.</summary>
            public static AudioClip Clang()
            {
                int sr = Rate, n = Mathf.RoundToInt(sr * 0.35f);
                var d = new float[n];
                var r = new System.Random(5521);
                float[] f = { 523f, 1187f, 2213f, 3371f }, a = { 0.5f, 0.32f, 0.2f, 0.12f }, k = { 9f, 14f, 22f, 30f };
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr, s = 0f;
                    for (int j = 0; j < 4; j++) s += Mathf.Sin(2f * Mathf.PI * f[j] * t) * a[j] * Mathf.Exp(-t * k[j]);
                    float noise = (float)(r.NextDouble() * 2 - 1) * Mathf.Exp(-t * 90f) * 0.5f;
                    d[i] = (s + noise) * Mathf.Min(1f, t * 2000f) * 0.9f;
                }
                var c = AudioClip.Create("LaserClang", n, 1, sr, false);
                c.SetData(d, 0);
                return c;
            }

            /// <summary>Transformation servo: a rising (deploy) or falling (retract) motor whine with clicks.</summary>
            public static AudioClip Servo(bool up)
            {
                int sr = Rate, n = Mathf.RoundToInt(sr * 0.75f);
                var d = new float[n];
                float phase = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr, u = t / 0.75f;
                    float f = up ? Mathf.Lerp(150f, 430f, u) : Mathf.Lerp(430f, 150f, u);
                    phase += 2f * Mathf.PI * f / sr;
                    float saw = (phase / (2f * Mathf.PI)) % 1f * 2f - 1f;
                    float env = Mathf.Min(1f, t * 40f) * Mathf.Clamp01((0.75f - t) * 8f);
                    float click = (i % (sr / 9)) < 40 ? 0.5f : 0f;
                    d[i] = (saw * 0.35f + Mathf.Sin(phase * 0.5f) * 0.25f + click * 0.4f) * env * (0.8f + 0.2f * Mathf.Sin(t * 60f));
                }
                var c = AudioClip.Create(up ? "ServoDeploy" : "ServoRetract", n, 1, sr, false);
                c.SetData(d, 0);
                return c;
            }

            /// <summary>CB 4.3: a rising power-up hum for the deploy: two detuned sines sweeping up, a shimmer at the top.</summary>
            public static AudioClip PowerUp()
            {
                const float len = 0.9f;
                int sr = Rate, n = Mathf.RoundToInt(sr * len);
                var d = new float[n];
                float p1 = 0f, p2 = 0f;
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr, u = t / len;
                    float f = Mathf.Lerp(70f, 280f, u * u);
                    p1 += 2f * Mathf.PI * f / sr;
                    p2 += 2f * Mathf.PI * f * 1.503f / sr;
                    float env = Mathf.Min(1f, t * 6f) * Mathf.Clamp01((len - t) * 5f);
                    d[i] = (Mathf.Sin(p1) * 0.5f + Mathf.Sin(p2) * 0.25f + Mathf.Sin(p1 * 4f) * 0.08f * u) * env;
                }
                var c = AudioClip.Create("PowerUp", n, 1, sr, false);
                c.SetData(d, 0);
                return c;
            }
        }
    }
}
