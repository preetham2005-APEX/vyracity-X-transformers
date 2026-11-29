using System;
using UnityEngine;
using UnityEngine.Rendering;
using VeyraCity.AI;
using VeyraCity.World;
using Random = UnityEngine.Random;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// Pooled visuals and sound of the laser weapon, all created once: bolts (thin glowing streaks flying from the muzzle
    /// to the hit and following a moving target), glow particles (muzzle and impact flashes), spark particles, scorch
    /// marks on walls and roads (the oldest is reused first; CB 3.3: a mark on a car rides with it), smoke from wrecked
    /// cars (CB 3.3), one muzzle light, a shot source and a few impact sources.
    /// Materials come from the library: the bolts and scorch marks use the shared FX templates with a property block,
    /// the particles use runtime copies of the particle template (RuntimeMaterials). The sounds are synthesized
    /// (no third-party audio). <see cref="Tick"/> moves everything and reports arrived bolts. Nothing allocates after
    /// <see cref="Create"/>.
    /// </summary>
    public sealed class CombatFxPool : MonoBehaviour
    {
        const int BoltCount = 24, ImpactSources = 4, SparksPerImpact = 14, SmokeSlots = 6, WreckSparks = 40;
        const float SmokePerSecond = 14f;
        // CB 5.3: the muzzle light sits MuzzleLightAhead m in front of the barrel, at half the old strength and range: at
        // 0.3 m ahead it flooded our own roof and rear glass white on every shot (CB 4 playtest)
        const float FlashSeconds = 0.06f, FlashIntensity = 3f, DeployFlashSeconds = 0.3f, MuzzleLightAhead = 1.5f, FlashRange = 4f;
        const int DeployRingSparks = 28;
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor"), BaseMap = Shader.PropertyToID("_BaseMap");

        struct Bolt
        {
            public Transform T;
            public bool Active, HasHit;
            public Vector3 Origin, End, LocalPoint, LocalNormal;
            public float Travelled;
            public Transform Target;
            public LaserImpact Hit;
        }

        CombatFormProfile profile;
        Action<LaserImpact> arrived;
        Bolt[] bolts;
        Transform[] scorch;
        Transform[] scorchFollow;              // the car a mark rides on, else null
        Vector3[] scorchLocalPos;
        Quaternion[] scorchLocalRot;
        int scorchNext, impactNext;
        ParticleSystem glow, sparks, smoke;
        readonly Transform[] smokers = new Transform[SmokeSlots];
        readonly float[] smokeDebt = new float[SmokeSlots];
        int smokeNext;
        Material smokeMat;
        Texture2D softDot;
        Light flashLight;
        float flashAge = 99f, flashLength = FlashSeconds, flashPeak = FlashIntensity;
        AudioSource shotSource;
        AudioSource[] impactSources;
        AudioClip zap, crack, servoUp, servoDown, powerUp;
        Mesh boltMesh, discMesh;
        Material glowMat, sparkMat;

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

            var mb = new ProcMeshBuilder(1);
            mb.Box(Matrix4x4.identity, 0, new Vector3(0f, 0f, -0.5f), Vector3.one);   // head at the origin, tail behind
            boltMesh = mb.ToMesh("LaserBolt");
            var boltBlock = new MaterialPropertyBlock();
            boltBlock.SetColor(BaseColor, p.BoltColour);
            bolts = new Bolt[BoltCount];
            for (int i = 0; i < BoltCount; i++)
            {
                bolts[i].T = MeshObject("Bolt", boltMesh, additive, boltBlock);
                bolts[i].T.gameObject.SetActive(false);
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

            // CB 5.1: the library's particle templates have no texture and URP draws such particles as hard squares (the
            // CB 4 playtest's deploy flash filled the screen with one); every particle here takes one soft round dot
            softDot = SoftDot(32);
            glowMat = RuntimeMaterials.NewParticle("CombatGlow", true);
            if (glowMat != null) { glowMat.SetColor(BaseColor, p.FlashColour); glowMat.SetTexture(BaseMap, softDot); }
            sparkMat = RuntimeMaterials.NewParticle("CombatSparks", true);
            if (sparkMat != null) { sparkMat.SetColor(BaseColor, new Color(4f, 2.2f, 0.8f, 1f)); sparkMat.SetTexture(BaseMap, softDot); }
            glow = Particles("Glow", glowMat, 0f, false, 64);
            sparks = Particles("Sparks", sparkMat, 1.2f, true, 400);
            smokeMat = RuntimeMaterials.NewParticleSoft("CombatSmoke");
            if (smokeMat != null) { smokeMat.SetColor(BaseColor, new Color(0.16f, 0.15f, 0.14f, 0.6f)); smokeMat.SetTexture(BaseMap, softDot); }
            smoke = Particles("Smoke", smokeMat, -0.03f, false, 360);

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

        /// <summary>Starts a bolt from the muzzle to the end point. With a hit, the end point rides on the hit
        /// collider (a moving car stays hit) and <c>onArrived</c> fires when the bolt gets there.</summary>
        public void Launch(Vector3 origin, Vector3 end, bool hasHit, in LaserImpact hit)
        {
            int k = -1;
            for (int i = 0; i < bolts.Length; i++)
                if (!bolts[i].Active) { k = i; break; }
            if (k < 0)
            {
                k = 0;                       // pool full (it never is at the default fire rate): land the oldest now
                Land(ref bolts[0]);
            }
            ref Bolt b = ref bolts[k];
            b.Active = true;
            b.HasHit = hasHit;
            b.Origin = origin;
            b.End = end;
            b.Travelled = 0f;
            b.Hit = hit;
            b.Target = hasHit && hit.Collider != null ? hit.Collider.transform : null;
            if (b.Target != null)
            {
                b.LocalPoint = b.Target.InverseTransformPoint(hit.Point);
                b.LocalNormal = b.Target.InverseTransformDirection(hit.Normal);
            }
            Vector3 d = end - origin;
            b.T.SetPositionAndRotation(origin, d.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(d) : Quaternion.identity);
            b.T.localScale = new Vector3(profile.BoltWidth, profile.BoltWidth, 0.05f);
            b.T.gameObject.SetActive(true);
            ActiveBolts++;
        }

        void Land(ref Bolt b)
        {
            if (!b.Active) return;
            b.Active = false;
            b.T.gameObject.SetActive(false);
            ActiveBolts--;
            if (!b.HasHit) return;
            var hit = b.Hit;
            if (b.Target != null)
            {
                hit.Point = b.Target.TransformPoint(b.LocalPoint);
                hit.Normal = b.Target.TransformDirection(b.LocalNormal);
            }
            arrived?.Invoke(hit);
        }

        /// <summary>Muzzle flash, light and shot sound.</summary>
        public void Muzzle(Vector3 position, Vector3 direction)
        {
            var ep = new ParticleSystem.EmitParams
            {
                position = position + direction * 0.15f, velocity = Vector3.zero, startSize = 0.55f, startLifetime = FlashSeconds,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            flashLight.transform.position = position + direction * MuzzleLightAhead;
            flashAge = 0f;
            flashLength = FlashSeconds;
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

        /// <summary>Impact flash, sparks and crack at a hit.</summary>
        public void Impact(Vector3 point, Vector3 normal)
        {
            ImpactCount++;
            var ep = new ParticleSystem.EmitParams
            {
                position = point + normal * 0.06f, velocity = Vector3.zero, startSize = 1.1f, startLifetime = 0.16f,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            var sp = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 220, 160, 255) };
            for (int i = 0; i < SparksPerImpact; i++)
            {
                sp.position = point + normal * 0.03f;
                sp.velocity = normal * Random.Range(1.5f, 6f) + Random.insideUnitSphere * 4f + Vector3.up * Random.Range(0.5f, 3f);
                sp.startLifetime = Random.Range(0.25f, 0.6f);
                sp.startSize = Random.Range(0.025f, 0.05f);
                sparks.Emit(sp, 1);
            }
            if (Application.isPlaying)
            {
                var s = impactSources[impactNext];
                impactNext = (impactNext + 1) % impactSources.Length;
                s.transform.position = point;
                s.pitch = Random.Range(0.85f, 1.15f);
                s.PlayOneShot(crack, profile.Volume * VehicleAudio.MasterVolume);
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
        /// car is pooled or destroyed. Up to <see cref="SmokeSlots"/> cars smoke at once; the oldest gives way.
        /// </summary>
        public void Wreck(Transform car, Vector3 point)
        {
            var ep = new ParticleSystem.EmitParams
            {
                position = point, velocity = Vector3.zero, startSize = 3.2f, startLifetime = 0.3f,
                startColor = new Color32(255, 255, 255, 255), applyShapeToPosition = false,
            };
            glow.Emit(ep, 1);
            var sp = new ParticleSystem.EmitParams { applyShapeToPosition = false, startColor = new Color32(255, 200, 120, 255) };
            for (int i = 0; i < WreckSparks; i++)
            {
                sp.position = point;
                sp.velocity = Random.insideUnitSphere * 7f + Vector3.up * Random.Range(1f, 5f);
                sp.startLifetime = Random.Range(0.4f, 1f);
                sp.startSize = Random.Range(0.03f, 0.06f);
                sparks.Emit(sp, 1);
            }
            if (car == null) return;
            for (int i = 0; i < SmokeSlots; i++) if (smokers[i] == car) return;   // already smoking
            if (ReferenceEquals(smokers[smokeNext], null)) Smoking++;
            smokers[smokeNext] = car;
            smokeDebt[smokeNext] = 0f;
            smokeNext = (smokeNext + 1) % SmokeSlots;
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

        /// <summary>Moves the bolts (landing the ones that arrive) and fades the muzzle light.</summary>
        public void Tick(float dt)
        {
            float speed = Mathf.Max(10f, profile.BoltSpeed);
            for (int i = 0; i < bolts.Length; i++)
            {
                ref Bolt b = ref bolts[i];
                if (!b.Active) continue;
                Vector3 end = b.Target != null ? b.Target.TransformPoint(b.LocalPoint) : b.End;
                Vector3 path = end - b.Origin;
                float dist = path.magnitude;
                b.Travelled += speed * dt;
                if (b.Travelled >= dist)
                {
                    Land(ref b);
                    continue;
                }
                Vector3 dir = path / Mathf.Max(1e-4f, dist);
                b.T.SetPositionAndRotation(b.Origin + dir * b.Travelled, Quaternion.LookRotation(dir));
                b.T.localScale = new Vector3(profile.BoltWidth, profile.BoltWidth, Mathf.Clamp(b.Travelled, 0.05f, profile.BoltLength));
            }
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
            for (int i = 0; i < SmokeSlots; i++)
            {
                var car = smokers[i];
                if (ReferenceEquals(car, null)) continue;
                if (car == null || !car.gameObject.activeInHierarchy) { smokers[i] = null; Smoking--; continue; }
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
        }

        void OnDestroy()
        {
            if (Active == this) Active = null;
            Kill(boltMesh);
            Kill(discMesh);
            Kill(glowMat);
            Kill(sparkMat);
            Kill(smokeMat);
            Kill(softDot);
            Kill(zap);
            Kill(crack);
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
