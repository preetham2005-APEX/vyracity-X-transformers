using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using VeyraCity.Nitro;
using VeyraCity.VehiclePhysics;

namespace VeyraCity.Gameplay
{
    /// <summary>
    /// Chase / close-chase / bonnet camera with racing "juice" (GTA framing + Asphalt sense of speed):
    ///  * follows the interpolated body, leans toward the direction of travel so the drift angle reads;
    ///  * FOV widens with speed and kicks on nitro; the camera drops a little lower and closer in drifts;
    ///  * trauma shake (shake = trauma²) from collisions, wall scrapes, kerb hits and hard landings, plus a light
    ///    high-speed rumble;
    ///  * speed-scaled camera motion blur (its own global Volume) and wind streaks past the lens above ~140 km/h.
    /// Every effect scales with <see cref="SpeedEffectsIntensity"/> (comfort setting).
    /// CAM-Q: a mode change blends over <see cref="BlendSeconds"/> instead of cutting; while the assault form is out
    /// (<see cref="Combat"/>) the chase modes frame higher and further back, looking further ahead, so the turret and its tracers
    /// stay in view; the bonnet eye is per car (<see cref="HoodEyeFor"/>), never inside the body.
    /// C3: while the player aims the turret (<see cref="Aiming"/>) the chase modes orbit to look along the aim, behind and above the
    /// turret with the car still in frame, and ease back behind the car when the aim goes back to the nose. The bonnet view stays
    /// forward (the aim turns only the turret), look-back still looks back, and only static geometry pulls the camera in.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(Camera))]
    public sealed class ChaseCamera : MonoBehaviour
    {
        public enum Mode { Chase, CloseChase, Bonnet }

        [SerializeField] VehicleController target;
        [Tooltip("Camera roll toward the slide at full drift, degrees")] public float DriftDutchDeg = 4f;
        public Mode CurrentMode = Mode.Chase;
        public bool LookBack;
        /// <summary>CAM-Q: the assault form is out: combat framing in the chase modes (blended in and out).</summary>
        public bool Combat;
        /// <summary>CAM-Q: mode changes and the combat framing blend over this long, s.</summary>
        public const float BlendSeconds = 0.4f;
        /// <summary>CAM-Q combat framing: camera height and distance behind the car, look-at height and distance ahead, m.</summary>
        public const float CombatHeight = 2.4f, CombatDistance = 7f, CombatLookUp = 1.2f, CombatLookAhead = 10f;
        /// <summary>C3: the player is aiming the turret: the chase modes look along <see cref="AimDirection"/>.</summary>
        public bool Aiming;
        /// <summary>C3: the turret's aim, flat, in world space (read while <see cref="Aiming"/>).</summary>
        public Vector3 AimDirection = Vector3.forward;
        /// <summary>C3: the camera turns to the aim over this long, and back behind the car over this long, s.</summary>
        public const float AimInSeconds = 0.3f, AimOutSeconds = 0.8f;
        /// <summary>CAM-Q: the bonnet eye clears the car's own colliders by at least this much, m (the camera tour's check). T5: only for a
        /// model without a readable body mesh; otherwise the eye sits <see cref="HoodMeshClearance"/> over the visible body.</summary>
        public const float HoodClearance = 0.2f;
        /// <summary>T5: the bonnet eye sits this far over the car's visible body (its Body render mesh) at the eye point, m. Over the convex
        /// hull the eye was 1.55 m up on the Kite and most bonnets were out of frame (BUG-182).</summary>
        public const float HoodMeshClearance = 0.25f;
        public float BaseFov = 60f;
        [Tooltip("Extra FOV at the reference speed (comfort setting scales it)")] public float SpeedFov = 14f;
        public float FovSpeedRef = 70f;
        [Tooltip("Extra FOV at full nitro")] public float NitroFov = 8f;
        [Range(0f, 1f)] public float SpeedEffectsIntensity = 1f;
        [Tooltip("Camera shake strength at full trauma: metres and degrees")] public float ShakeMetres = 0.22f, ShakeDegrees = 2.2f;
        [Tooltip("Motion blur at 250 km/h")] [Range(0f, 1f)] public float MaxMotionBlur = 0.45f;

        Camera cam;
        Vector3 smoothedDir = Vector3.forward;
        Vector3 smoothedOffset;
        bool snapped;
        NitroSystem nitro;
        float trauma, nitroKick, driftK, fov, roll, camDistance = 99f, gLag;
        readonly RaycastHit[] castHits = new RaycastHit[12];
        readonly float[] lastCompression = new float[4];
        float lastAirTime;
        Volume blurVolume;
        MotionBlur blur;
        Volume nitroVolume;
        ParticleSystem streaks;
        float combatK, blendT = 1f, aimK;
        Vector3 blendFromLocal, hoodEye = new Vector3(0f, 1.12f, 0.35f);   // CAM-Q: the blend's start pose is kept in the car's space
        Quaternion blendFromRot = Quaternion.identity;
        static readonly RaycastHit[] hoodHits = new RaycastHit[16];
        static readonly Collider[] hoodOverlap = new Collider[16];

        public VehicleController Target => target;
        /// <summary>CAM-Q: the bonnet view's eye for the current car, in its local space.</summary>
        public Vector3 HoodEye => hoodEye;
        /// <summary>CAM-Q: 0..1, how far the combat framing is blended in.</summary>
        public float CombatBlend => combatK;
        /// <summary>C3: 0..1, how far the chase camera has turned to the turret's aim.</summary>
        public float AimBlend => aimK;
        /// <summary>Adds camera trauma 0..1 (shake grows with its square and decays over about a second).</summary>
        public void AddTrauma(float amount) => trauma = Mathf.Clamp01(trauma + amount);

        void Awake()
        {
            cam = GetComponent<Camera>();
            fov = BaseFov;
        }

        void OnDestroy()
        {
            Unhook();
            if (blurVolume != null) Kill(blurVolume.gameObject);
            if (nitroVolume != null) Kill(nitroVolume.gameObject);
        }

        static void Kill(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);   // edit-mode tests
        }

        public void SetTarget(VehicleController v)
        {
            Unhook();
            target = v;
            snapped = false;
            blendT = 1f;
            trauma = 0f;
            nitro = v != null ? v.GetComponent<NitroSystem>() : null;
            if (v != null)
            {
                hoodEye = HoodEyeFor(v);
                v.Collided += OnCollided;
                v.Scraped += OnScraped;
                for (int i = 0; i < 4; i++) lastCompression[i] = 0f;
            }
        }

        void Unhook()
        {
            if (target == null) return;
            target.Collided -= OnCollided;
            target.Scraped -= OnScraped;
        }

        void OnCollided(VehicleController v, Collision c)
        {
            float hit = c.relativeVelocity.magnitude;
            if (hit > 3f) AddTrauma(Mathf.Clamp01((hit - 3f) / 25f) * 0.8f);
        }

        void OnScraped(Vector3 point, Vector3 normal, float intensity) => AddTrauma(intensity * 0.05f);

        /// <summary>The camera jumps to its framing behind the car instead of gliding there (after a placement or a teleport).</summary>
        public void Cut()
        {
            snapped = false;
            blendT = 1f;
        }

        public void Cycle() => SetMode((Mode)(((int)CurrentMode + 1) % 3));

        /// <summary>CAM-Q: changes the view, blending over <see cref="BlendSeconds"/> from where the camera is now (no cut).</summary>
        public void SetMode(Mode m)
        {
            if (m == CurrentMode) return;
            if (target != null && isActiveAndEnabled)
            {
                var t = target.transform;
                blendFromLocal = t.InverseTransformPoint(transform.position);
                blendFromRot = Quaternion.Inverse(t.rotation) * transform.rotation;
                blendT = 0f;
            }
            CurrentMode = m;
            snapped = false;   // the new mode's own smoothing starts at its framing; the blend carries the picture there
        }

        /// <summary>
        /// CAM-Q: the bonnet eye for a car, in its local space: a <c>Cam_Hood</c> empty when the model has one (0.35 m over its render mesh,
        /// process_downloaded_car.py). T5: else over the hood (a quarter of the body length ahead of the centre), <see cref="HoodMeshClearance"/>
        /// above the car's visible body there (<see cref="BodyTopAt"/>), so the bonnet shows at the bottom of the frame. Only a model without a
        /// readable body mesh falls back to the CAM-Q eye: 0.35 m above the car's own colliders, raised until <see cref="HoodClearance"/> clear.
        /// </summary>
        public static Vector3 HoodEyeFor(VehicleController v)
        {
            var t = v.transform;
            Physics.SyncTransforms();   // a car spawned this frame: its colliders must be where its transform is
            Vector3 dims = v.Definition != null && v.Definition.Chassis.Dimensions.sqrMagnitude > 0.01f ? v.Definition.Chassis.Dimensions : new Vector3(1.9f, 1.4f, 4.5f);
            Vector3 eye = new Vector3(0f, dims.y + 0.35f, dims.z * 0.25f);   // without colliders under the hood: above the roof line
            var marker = FindDeep(t, "Cam_Hood");
            if (marker != null) return t.InverseTransformPoint(marker.position);
            if (BodyTopAt(t, new Vector2(0f, eye.z), dims.y + 2f, out float top)) return new Vector3(0f, top + HoodMeshClearance, eye.z);
            {   // no readable body mesh: the CAM-Q eye over the colliders
                Vector3 from = t.TransformPoint(new Vector3(0f, dims.y + 2f, dims.z * 0.25f));
                int n = Physics.RaycastNonAlloc(from, -t.up, hoodHits, dims.y + 4f, ~0, QueryTriggerInteraction.Ignore);
                float best = float.MaxValue;
                for (int i = 0; i < n; i++)
                    if (hoodHits[i].collider.attachedRigidbody == v.Body && hoodHits[i].distance < best) best = hoodHits[i].distance;
                if (best < float.MaxValue) eye = t.InverseTransformPoint(from - t.up * best) + Vector3.up * 0.35f;
            }
            for (int k = 0; k < 40 && TouchesOwn(v, t.TransformPoint(eye)); k++) eye.y += 0.05f;
            return eye;
        }

        static Mesh rayMesh;          // the last body mesh read (its arrays are kept: the camera tour asks many times per car)
        static Vector3[] rayVerts;
        static int[] rayTris;

        /// <summary>
        /// T5: the top of the car's visible body straight under car-local (<paramref name="xz"/>.x, <paramref name="xz"/>.y), as car-local
        /// height: a ray down from <paramref name="fromHeight"/> against its readable Body render meshes (Body_LOD0 on imported models, Body*
        /// on procedural ones; LOD1/LOD2 skipped). False when no such mesh is under that point.
        /// </summary>
        public static bool BodyTopAt(Transform car, Vector2 xz, float fromHeight, out float top)
        {
            top = 0f;
            Vector3 origin = car.TransformPoint(new Vector3(xz.x, fromHeight, xz.y)), down = -car.up;
            float best = float.MaxValue;
            foreach (var mf in car.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = mf.sharedMesh;
                string n = mf.name;
                if (m == null || !n.StartsWith("Body") || n.StartsWith("Body_LOD1") || n.StartsWith("Body_LOD2") || !m.isReadable) continue;
                if (m != rayMesh) { rayMesh = m; rayVerts = m.vertices; rayTris = m.triangles; }
                var mt = mf.transform;
                Vector3 o = mt.InverseTransformPoint(origin), d = mt.InverseTransformVector(down);
                if (!RayTriangles(rayVerts, rayTris, o, d, out float k)) continue;
                float dist = Vector3.Distance(origin, mt.TransformPoint(o + d * k));
                if (dist < best) best = dist;
            }
            if (best == float.MaxValue) return false;
            top = fromHeight - best;
            return true;
        }

        /// <summary>Nearest hit of the ray o + d k (k > 0) with a triangle list, both sides (Moller-Trumbore).</summary>
        static bool RayTriangles(Vector3[] v, int[] tris, Vector3 o, Vector3 d, out float nearest)
        {
            nearest = float.MaxValue;
            for (int i = 0; i + 2 < tris.Length; i += 3)
            {
                Vector3 a = v[tris[i]], e1 = v[tris[i + 1]] - a, e2 = v[tris[i + 2]] - a;
                Vector3 p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p);
                if (det > -1e-9f && det < 1e-9f) continue;
                float inv = 1f / det;
                Vector3 s = o - a;
                float u = Vector3.Dot(s, p) * inv;
                if (u < 0f || u > 1f) continue;
                Vector3 q = Vector3.Cross(s, e1);
                float w = Vector3.Dot(d, q) * inv;
                if (w < 0f || u + w > 1f) continue;
                float k = Vector3.Dot(e2, q) * inv;
                if (k > 0f && k < nearest) nearest = k;
            }
            return nearest < float.MaxValue;
        }

        static bool TouchesOwn(VehicleController v, Vector3 p)
        {
            int n = Physics.OverlapSphereNonAlloc(p, HoodClearance, hoodOverlap, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) if (hoodOverlap[i].attachedRigidbody == v.Body) return true;
            return false;
        }

        static Transform FindDeep(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                var f = FindDeep(t.GetChild(i), name);
                if (f != null) return f;
            }
            return null;
        }

        void LateUpdate() => Tick(Time.unscaledDeltaTime);

        /// <summary>One frame of the camera (public so a script-simulated test can drive it).</summary>
        public void Tick(float frameDt)
        {
            if (target == null || target.Body == null) return;
            float dt = Mathf.Max(1e-4f, frameDt);
            Transform t = target.transform;
            Rigidbody rb = target.Body;
            Vector3 pos = t.position;
            Vector3 v = rb.linearVelocity;
            float speed = v.magnitude;
            var st = target.State;
            float boost = nitro != null ? nitro.BoostScalar : 0f;
            nitroKick = Mathf.Lerp(nitroKick, boost, 1f - Mathf.Exp(-6f * dt));
            driftK = Mathf.Lerp(driftK, st.DriftBlend, 1f - Mathf.Exp(-4f * dt));
            GatherTrauma(st, speed, dt);
            combatK = Mathf.MoveTowards(combatK, Combat ? 1f : 0f, dt / BlendSeconds);
            bool aiming = Aiming && Combat;
            aimK = Mathf.MoveTowards(aimK, aiming ? 1f : 0f, dt / (aiming ? AimInSeconds : AimOutSeconds));

            if (CurrentMode == Mode.Bonnet)
            {
                transform.SetPositionAndRotation(t.TransformPoint(hoodEye),   // CAM-Q: per car, clear of its own colliders
                    LookBack ? t.rotation * Quaternion.Euler(0f, 180f, 0f) : t.rotation);
                Finish(t, dt, speed, boost, 0.4f);
                return;
            }

            Vector3 fwdFlat = Vector3.ProjectOnPlane(t.forward, Vector3.up);
            if (fwdFlat.sqrMagnitude < 1e-4f) fwdFlat = smoothedDir;
            fwdFlat.Normalize();
            Vector3 velFlat = Vector3.ProjectOnPlane(v, Vector3.up);
            Vector3 dir = fwdFlat;
            if (velFlat.magnitude > 3f && Vector3.Dot(velFlat, fwdFlat) > 0f)
            {
                // Frame the direction of travel (more so in a drift) so the slide angle is visible.
                float follow = Mathf.Lerp(0.45f, 0.7f, driftK) * Mathf.Clamp01((speed - 3f) / 15f);
                dir = Vector3.Slerp(fwdFlat, velFlat.normalized, follow);
            }
            float aimSmooth = aimK * aimK * (3f - 2f * aimK);
            if (aimSmooth > 0f && !LookBack)
            {
                // C3: orbit to look along the turret's aim, the short way round (the combat framing keeps the car in frame)
                Vector3 aimFlat = Vector3.ProjectOnPlane(AimDirection, Vector3.up);
                if (aimFlat.sqrMagnitude > 1e-4f)
                {
                    float h = Mathf.LerpAngle(Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, Mathf.Atan2(aimFlat.x, aimFlat.z) * Mathf.Rad2Deg, aimSmooth);
                    dir = Quaternion.Euler(0f, h, 0f) * Vector3.forward;
                }
            }
            if (LookBack) dir = -dir;

            // Lower and closer than before (iteration 1): the car fills more of the frame and the road rushes past,
            // between GTA V's chase view and Asphalt's low racing camera.
            float distance = CurrentMode == Mode.Chase ? 5.5f : 4.3f;
            float height = CurrentMode == Mode.Chase ? 1.6f : 1.3f;
            distance += Mathf.Clamp01(speed / 80f) * 1.2f * SpeedEffectsIntensity;
            distance += nitroKick * 0.6f * SpeedEffectsIntensity;     // pulled back by the boost
            distance -= driftK * 0.5f;
            height -= driftK * 0.25f;
            // iteration 8: the camera lags under acceleration and closes in under braking (Asphalt / GTA weight)
            gLag = Mathf.Lerp(gLag, Mathf.Clamp(st.LongitudinalG * 0.7f, -0.45f, 0.6f) * SpeedEffectsIntensity, 1f - Mathf.Exp(-3f * dt));
            distance += gLag;
            // CAM-Q: combat framing while the turret is out: higher and further back, so the turret and its tracers stay in view
            float smoothK = combatK * combatK * (3f - 2f * combatK);
            distance = Mathf.Lerp(distance, CombatDistance + gLag, smoothK);
            height = Mathf.Lerp(height, CombatHeight, smoothK);

            if (!snapped)
            {
                smoothedDir = dir;
                smoothedOffset = -dir * distance + Vector3.up * height;
                snapped = true;
            }
            smoothedDir = Vector3.Slerp(smoothedDir, dir, 1f - Mathf.Exp(-Mathf.Lerp(5f, 12f, aimSmooth) * dt)).normalized;   // C3: it keeps up with the aim
            Vector3 desiredOffset = -smoothedDir * distance + Vector3.up * height;
            smoothedOffset = Vector3.Lerp(smoothedOffset, desiredOffset, 1f - Mathf.Exp(-10f * dt));

            Vector3 camPos = pos + smoothedOffset;
            camPos.y = Mathf.Max(camPos.y, pos.y + 0.6f);
            // Camera collision (G1): never inside a building, wall or terrain. Sphere-cast from above the car toward
            // the desired position; pull in to the hit, ease back out when the view clears.
            Vector3 pivot = pos + Vector3.up * 1.1f;
            Vector3 toCam = camPos - pivot;
            float want = toCam.magnitude;
            float allowed = want;
            if (want > 0.1f)
            {
                int hits = Physics.SphereCastNonAlloc(pivot, 0.3f, toCam / want, castHits, want, VeyraCity.Core.VeyraLayers.WorldMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < hits; i++)
                {
                    var h = castHits[i];
                    // T5 (rest of BUG-182): only static world geometry pulls the camera in; any body (our car, moving cars, and kinematic
                    // far traffic, parked cars or props) is skipped, so the view never jerks in for a car that drives past
                    if (h.collider.attachedRigidbody != null) continue;
                    if (h.distance > 0f) allowed = Mathf.Min(allowed, Mathf.Max(1.2f, h.distance - 0.15f));
                }
            }
            // pull in instantly, release slowly
            camDistance = allowed < camDistance ? allowed : Mathf.Lerp(camDistance, allowed, 1f - Mathf.Exp(-2.5f * dt));
            if (camDistance < want - 0.01f) camPos = pivot + toCam / want * camDistance;
            Vector3 lookAt = pos + Vector3.up * Mathf.Lerp(0.85f, CombatLookUp, smoothK) + smoothedDir * Mathf.Lerp(3.0f, CombatLookAhead, smoothK);
            transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(lookAt - camPos, Vector3.up));
            // Asphalt-style bank: the camera rolls a little into the turn with lateral g.
            // D2 (round 3): plus a drift dutch angle, leaning the frame toward the slide (about 4 deg at full drift)
            float dutch = -Mathf.Sign(st.SlipAngleDeg) * DriftDutchDeg * driftK * Mathf.Clamp01(Mathf.Abs(st.SlipAngleDeg) / 25f);
            roll = Mathf.Lerp(roll, Mathf.Clamp(-st.LateralG * 2.4f + dutch, -6f, 6f) * SpeedEffectsIntensity, 1f - Mathf.Exp(-4f * dt));
            transform.rotation *= Quaternion.Euler(0f, 0f, roll);
            Finish(t, dt, speed, boost, 1f);
        }

        /// <summary>CAM-Q: blends from the previous mode's pose (kept in the car's space) for BlendSeconds, then shake, FOV and speed effects.</summary>
        void Finish(Transform t, float dt, float speed, float boost, float shake)
        {
            if (blendT < 1f)
            {
                blendT = Mathf.Min(1f, blendT + dt / BlendSeconds);
                float k = blendT * blendT * (3f - 2f * blendT);
                transform.SetPositionAndRotation(Vector3.Lerp(t.TransformPoint(blendFromLocal), transform.position, k),
                                                 Quaternion.Slerp(t.rotation * blendFromRot, transform.rotation, k));
            }
            ApplyShake(dt, shake);
            ApplyFov(speed, dt);
            UpdateSpeedEffects(speed, boost);
        }

        /// <summary>CAM-Q: 0..1 through the current mode blend (1 = done).</summary>
        public float ModeBlend => blendT;

        void GatherTrauma(in VehicleState st, float speed, float dt)
        {
            // kerbs and potholes: fast suspension compression. Rate-based and integrated over time (BUG-083: the old
            // per-frame threshold shook more at low frame rates).
            for (int i = 0; i < 4; i++)
            {
                var w = target.GetWheel(i);
                float rate = (w.Compression - lastCompression[i]) / dt;
                lastCompression[i] = w.Compression;
                if (w.Grounded && rate > 2f) AddTrauma(Mathf.Clamp01((rate - 2f) / 4f) * 6f * dt);
            }
            // hard landings
            if (lastAirTime > 0.35f && st.AirTime <= 0f) AddTrauma(Mathf.Clamp01(lastAirTime * 0.5f));
            lastAirTime = st.AirTime;
            trauma = Mathf.Max(0f, trauma - 1.4f * dt);
        }

        void ApplyShake(float dt, float scale)
        {
            float kmh = target.State.Speed * 3.6f;
            float rumble = Mathf.Clamp01((kmh - 150f) / 150f) * 0.18f + nitroKick * 0.12f;
            float s = (trauma * trauma + rumble * rumble) * SpeedEffectsIntensity * scale;
            if (s <= 1e-4f) return;
            float time = Time.unscaledTime * 22f;
            Vector3 offset = new Vector3(Mathf.PerlinNoise(time, 0.1f) - 0.5f, Mathf.PerlinNoise(0.7f, time) - 0.5f, 0f) * (2f * ShakeMetres * s);
            Vector3 angles = new Vector3(Mathf.PerlinNoise(time, 3.3f) - 0.5f, Mathf.PerlinNoise(5.1f, time) - 0.5f, Mathf.PerlinNoise(time, 8.9f) - 0.5f) * (2f * ShakeDegrees * s);
            transform.position += transform.rotation * offset;
            transform.rotation *= Quaternion.Euler(angles);
        }

        void ApplyFov(float speed, float dt)
        {
            if (cam == null) return;
            float goal = BaseFov + SpeedFov * SpeedEffectsIntensity * Mathf.Clamp01(speed / FovSpeedRef)
                         + NitroFov * SpeedEffectsIntensity * nitroKick - 2f * driftK;
            fov = Mathf.Lerp(fov, goal, 1f - Mathf.Exp(-6f * dt));
            cam.fieldOfView = fov;
        }

        void UpdateSpeedEffects(float speed, float boost)
        {
            EnsureSpeedEffects();
            float kmh = speed * 3.6f;
            if (blur != null)
                blur.intensity.value = Mathf.Clamp01((kmh - 90f) / 160f) * MaxMotionBlur * SpeedEffectsIntensity + 0.15f * boost * SpeedEffectsIntensity;
            // Asphalt's nitro tunnel: a separate volume whose weight is the boost, so it changes nothing without nitro
            if (nitroVolume != null) nitroVolume.weight = Mathf.Clamp01(boost) * SpeedEffectsIntensity;
            if (streaks != null)
            {
                var em = streaks.emission;
                // Iteration 2: subtler (Asphalt keeps the streaks to the screen edges, the centre stays readable)
                // Iteration 7: start at 130 km/h and brighten under nitro (at 1440p the iteration-2 streaks were invisible)
                float k = Mathf.Clamp01((kmh - 130f) / 150f) + boost * 0.7f;
                em.rateOverTime = k * 80f * SpeedEffectsIntensity;
                var main = streaks.main;
                main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.9f + 20f, speed * 1.2f + 30f);
                main.startColor = new Color(1f, 1f, 1f, 0.22f + 0.16f * boost);
            }
        }

        void EnsureSpeedEffects()
        {
            if (blurVolume == null)
            {
                var go = new GameObject("SpeedBlurVolume");
                blurVolume = go.AddComponent<Volume>();
                blurVolume.isGlobal = true;
                blurVolume.priority = 50f;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                blur = profile.Add<MotionBlur>(true);
                // Per-object motion vectors: the car moves with the camera, so it stays sharp while the road and
                // buildings streak (Asphalt's look). Camera-only blur smeared the car too.
                blur.mode.Override(MotionBlurMode.CameraAndObjects);
                blur.quality.Override(MotionBlurQuality.Medium);
                blur.clamp.Override(0.06f);
                blur.intensity.Override(0f);
                blurVolume.sharedProfile = profile;
            }
            if (nitroVolume == null)
            {
                var go = new GameObject("NitroTunnelVolume");
                nitroVolume = go.AddComponent<Volume>();
                nitroVolume.isGlobal = true;
                nitroVolume.priority = 60f;
                nitroVolume.weight = 0f;
                var profile = ScriptableObject.CreateInstance<VolumeProfile>();
                var vig = profile.Add<Vignette>(true);
                vig.intensity.Override(0.34f);
                vig.smoothness.Override(0.5f);
                vig.color.Override(new Color(0.02f, 0.05f, 0.12f));
                var ca = profile.Add<ChromaticAberration>(true);
                ca.intensity.Override(0.4f);
                var lens = profile.Add<LensDistortion>(true);
                lens.intensity.Override(-0.12f);
                nitroVolume.sharedProfile = profile;
            }
            if (streaks == null)
            {
                var go = new GameObject("SpeedStreaks");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, 0f, 22f);
                go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // particles fly toward the lens
                streaks = go.AddComponent<ParticleSystem>();
                streaks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = streaks.main;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.04f);
                main.startColor = new Color(1f, 1f, 1f, 0.2f);
                main.simulationSpace = ParticleSystemSimulationSpace.Local;
                main.maxParticles = 300;
                var em = streaks.emission;
                em.rateOverTime = 0f;
                var shape = streaks.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;   // emitted along the axis, toward the lens
                shape.angle = 0f;
                shape.radius = 8.5f;
                shape.radiusThickness = 0.3f;             // an outer ring: keep the centre of the view clear
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Stretch;
                r.velocityScale = 0.035f;
                r.lengthScale = 1.2f;
                r.sharedMaterial = VeyraCity.World.RuntimeMaterials.NewParticle("SpeedStreak", true);
                r.shadowCastingMode = ShadowCastingMode.Off;
                streaks.Play();
            }
        }
    }
}
