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
        const int MetalSparks = 22, WorldSparks = 8, DustPuffs = 5, FireballGlows = 6, ShockwaveDust = 28, DebrisCount = 16, DebrisPerWreck = 8;
        const float SmokePerSecond = 14f, FirePerSecond = 22f, FireSeconds = 10f, DebrisSeconds = 5f;
        /// <summary>CB16: the muzzle flash, about a metre across and visible for at least 3 frames at 60 fps.</summary>
        public const float MuzzleFlashSize = 0.9f, MuzzleFlashSeconds = 0.075f;
        // CB 5.3: the muzzle light sits MuzzleLightAhead m in front of the barrel, at half the old strength and range: at
        // 0.3 m ahead it flooded our own roof and rear glass white on every shot (CB 4 playtest)
        const float FlashIntensity = 3f, DeployFlashSeconds = 0.3f, MuzzleLightAhead = 1.5f, FlashRange = 4f;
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
        Texture2D softDot, tracerTex;
        Light flashLight;
        float flashAge = 99f, flashLength = MuzzleFlashSeconds, flashPeak = FlashIntensity;
        AudioSource shotSource;
        AudioSource[] impactSources;
        AudioClip zap, crack, clang, servoUp, servoDown, powerUp;
        Mesh boltMesh, headMesh, discMesh, debrisMesh;
        Material glowMat, sparkMat;
        Rigidbody[] debris;
        float[] debrisAge;
        int debrisNext;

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
        /// <summary>CB16: where the last projectile was launched.</summary>
        public Vector3 LastLaunch { get; private set; }
        /// <summary>CB17: impacts by what was hit (<see cref="ImpactKind"/>), destructions played, debris pieces flying, cars burning.</summary>
        public int MetalImpacts { get; private set; }
        public int WorldImpacts { get; private set; }
        public int Destructions { get; private set; }
        public int DebrisActive { get; private set; }
        public int Burning { get; private set; }

        /// <summary>CB11: the newest pool, for effects not caused by a shot (a car destroyed by a crash smokes and burns too).</summary>
        public static CombatFxPool Active { get; private set; }

        public static CombatFxPool Create(CombatFormProfile profile, Action<LaserImpact> onArrived)
        {
            var go = new GameObject("CombatFX");   // world space: bolts and marks do not ride with the car
            var pool = go.AddComponent<CombatFxPool>();
            pool.Init(profile, onArrived);
            Active = pool;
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
            if (smokeMat != null) { smokeMat.SetColor(BaseColor, new Color(0.16f, 0.15f, 0.14f, 0.6f)); smokeMat.SetTexture(BaseMap, softDot); }
            smoke = Particles("Smoke", smokeMat, -0.03f, false, 400);
            dustMat = RuntimeMaterials.NewParticleSoft("CombatDust");   // CB17: world hits and the destruction shockwave
            if (dustMat != null) { dustMat.SetColor(BaseColor, new Color(0.52f, 0.48f, 0.42f, 0.55f)); dustMat.SetTexture(BaseMap, softDot); }
            dust = Particles("Dust", dustMat, 0.05f, false, 160);
            fire = Particles("Fire", glowMat, -0.15f, false, 300);   // CB17: a destroyed car burns (flames rise)

            // CB17: pooled wreck debris on the Debris layer (wheels never stand on it, P1), lent out round-robin
            Material debrisMat = null;
            if (lib != null) lib.TryGet(VeyraMat.PlasticDark, out debrisMat);
            var dm = new ProcMeshBuilder(1);
            dm.Box(Matrix4x4.identity, 0, Vector3.zero, Vector3.one);
            debrisMesh = dm.ToMesh("WreckDebris");
            debris = new Rigidbody[DebrisCount];
            debrisAge = new float[DebrisCount];
            for (int i = 0; i < DebrisCount; i++)
            {
                var d = MeshObject("Debris", debrisMesh, debrisMat, null);
                d.gameObject.layer = VeyraLayers.Debris;
                d.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                d.gameObject.AddComponent<BoxCollider>();
                var rb = d.gameObject.AddComponent<Rigidbody>();
                rb.mass = 4f;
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
            shotSource = Source("Shot", 0.35f);
            impactSources = new AudioSource[ImpactSources];
            for (int i = 0; i < ImpactSources; i++) impactSources[i] = Source("Impact", 1f);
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
                float width = Mathf.Max(profile.TracerWidth, toCam.magnitude * MinWidthPerMetre);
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

        /// <summary>Muzzle flash, light and shot sound. CB16: a soft flash about a metre across (<see cref="MuzzleFlashSize"/>) with a
        /// smaller tongue along the shot and a hot core at the barrel, for <see cref="MuzzleFlashSeconds"/> (at least 3 frames at 60 fps).</summary>
        public void Muzzle(Vector3 position, Vector3 direction)
        {
            MuzzleFlashes++;
            LastMuzzle = position;
            var ep = new ParticleSystem.EmitParams
            {
                position = position + direction * 0.2f, velocity = Vector3.zero, startSize = MuzzleFlashSize, startLifetime = MuzzleFlashSeconds,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            ep.position = position + direction * 0.6f;
            ep.startSize = MuzzleFlashSize * 0.55f;
            glow.Emit(ep, 1);
            ep.position = position + direction * 0.05f;
            ep.startSize = MuzzleFlashSize * 0.4f;
            glow.Emit(ep, 1);
            flashLight.transform.position = position + direction * MuzzleLightAhead;
            flashAge = 0f;
            flashLength = MuzzleFlashSeconds;
            flashPeak = FlashIntensity;
            flashLight.intensity = FlashIntensity;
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
        /// <see cref="FireSeconds"/>.
        /// </summary>
        public void Wreck(Transform car, Vector3 point)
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
            for (int i = 0; i < DebrisPerWreck; i++) ThrowDebris(point);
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

        /// <summary>CB17: lends out the next debris piece (round-robin), thrown up and out from above the wreck's hit point.</summary>
        void ThrowDebris(Vector3 point)
        {
            int k = debrisNext;
            debrisNext = (debrisNext + 1) % debris.Length;
            var rb = debris[k];
            var t = rb.transform;
            if (!rb.gameObject.activeSelf) DebrisActive++;
            debrisAge[k] = 0f;
            Vector2 flat = Random.insideUnitCircle.normalized;
            t.localScale = new Vector3(Random.Range(0.12f, 0.35f), Random.Range(0.04f, 0.12f), Random.Range(0.12f, 0.4f));
            t.SetPositionAndRotation(point + new Vector3(flat.x, 0f, flat.y) * 0.4f + Vector3.up * 1.0f, Random.rotation);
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
                if (fireLeft[i] > 0f)   // CB17: flames from the engine bay for the first FireSeconds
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
                smokeDebt[i] += dt * SmokePerSecond;
                while (smokeDebt[i] >= 1f)
                {
                    smokeDebt[i] -= 1f;
                    puff.position = car.TransformPoint(new Vector3(Random.Range(-0.4f, 0.4f), 0.9f, 1.2f));   // engine bay
                    puff.velocity = Vector3.up * Random.Range(1.2f, 2.2f) + Random.insideUnitSphere * 0.4f;
                    puff.startSize = Random.Range(1f, 1.8f);
                    puff.startLifetime = Random.Range(2.2f, 3.4f);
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
            if (Active == this) Active = null;
            Kill(boltMesh);
            Kill(headMesh);
            Kill(discMesh);
            Kill(debrisMesh);
            Kill(glowMat);
            Kill(sparkMat);
            Kill(smokeMat);
            Kill(dustMat);
            Kill(softDot);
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
