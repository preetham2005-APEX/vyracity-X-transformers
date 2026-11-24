using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace VeyraCity.Core
{
    /// <summary>
    /// P0 vehicle event log: one <c>[VPhys]</c> line in Player.log per physics event (airborne start / end, bump-stop and
    /// load-clamp hits, a wheel standing on another body, teleports with their caller, stuck nudges and respawns,
    /// collisions with their Δv, weapon impulses with their Δv and Δω), plus a counter per kind for the QA scenarios.
    /// Off unless <c>-veyraPhysicsLog</c> is on the command line or a QA scenario switches it on: every call site tests
    /// <see cref="Enabled"/> first, so a normal run pays one static bool read. Events are rare (edges, not per step).
    /// </summary>
    public static class VehicleEventLog
    {
        /// <summary>An airborne episode needs this many seconds with at least two wheels off the ground...</summary>
        public const float AirborneSeconds = 0.15f;
        /// <summary>...and the body rising faster than this (m/s) at some point: cornering on two wheels is not airborne.</summary>
        public const float AirborneRiseSpeed = 1.5f;
        /// <summary>Collisions below this Δv (m/s) are not logged.</summary>
        public const float CollisionLogDv = 0.5f;

        public static bool Enabled;

        /// <summary>World registers a description of a spot (nearest road, s, grade, crest) for the log lines.</summary>
        public static Func<Vector3, string> Where;

        static readonly Dictionary<string, int> counts = new Dictionary<string, int>();
        static readonly StringBuilder sb = new StringBuilder(256);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            foreach (var a in Environment.GetCommandLineArgs())
                if (string.Equals(a, "-veyraPhysicsLog", StringComparison.OrdinalIgnoreCase)) Enable();
        }

        /// <summary>Switches the log on (a QA scenario does this itself) and keeps the lines one line each in Player.log.</summary>
        public static void Enable()
        {
            Enabled = true;
            Application.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
        }

        public static void Reset() => counts.Clear();

        public static int Count(string kind) => counts.TryGetValue(kind, out int n) ? n : 0;

        /// <summary>Events of this kind raised by one vehicle (its GameObject name).</summary>
        public static int Count(string kind, string who) => counts.TryGetValue(kind + "@" + who, out int n) ? n : 0;

        /// <summary>"airborne_start 2, collision 17" (kinds in the order first seen), or "none".</summary>
        public static string Summary()
        {
            if (counts.Count == 0) return "none";
            sb.Clear();
            foreach (var kv in counts) { if (kv.Key.IndexOf('@') >= 0) continue; if (sb.Length > 0) sb.Append(", "); sb.Append(kv.Key).Append(' ').Append(kv.Value); }
            return sb.ToString();
        }

        /// <summary>Counts and logs one event: <c>[VPhys] t=12.34 kind who at=(x, y, z) where | detail</c>.</summary>
        public static void Event(string kind, string who, Vector3 at, string detail)
        {
            counts[kind] = Count(kind) + 1;
            string key = kind + "@" + who;
            counts[key] = Count(kind, who) + 1;
            if (!Enabled) return;
            string where = Where != null ? Where(at) : "";
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "[VPhys] t={0:0.00} {1} {2} at=({3:0.0}, {4:0.0}, {5:0.0}) {6}| {7}",
                Time.time, kind, who, at.x, at.y, at.z, where.Length > 0 ? where + " " : "", detail));
        }

        /// <summary>
        /// Logs an impulse about to be applied to <paramref name="rb"/> (a weapon hit): the velocity change J/m and the
        /// spin change I⁻¹(r × J) it will cause, from the body's own inertia tensor.
        /// </summary>
        public static void Impulse(string source, Rigidbody rb, Vector3 point, Vector3 impulseNs)
        {
            if (!Enabled || rb == null) return;
            Vector3 dv = impulseNs / Mathf.Max(0.001f, rb.mass);
            Vector3 dw = SpinChange(rb, point, impulseNs);
            Event("impulse", rb.name, point, string.Format(CultureInfo.InvariantCulture,
                "{0} J={1:0} N*s dv={2:0.00} m/s (up {3:0.00}) dw={4:0.00} rad/s kinematic={5}", source, impulseNs.magnitude, dv.magnitude, dv.y, dw.magnitude, rb.isKinematic));
        }

        /// <summary>The spin change (rad/s, world) an impulse at <paramref name="point"/> gives the body: I⁻¹ (r × J) in its principal frame.</summary>
        public static Vector3 SpinChange(Rigidbody rb, Vector3 point, Vector3 impulseNs)
        {
            Quaternion frame = rb.rotation * rb.inertiaTensorRotation;
            Vector3 l = Quaternion.Inverse(frame) * Vector3.Cross(point - rb.worldCenterOfMass, impulseNs);
            Vector3 it = rb.inertiaTensor;
            return frame * new Vector3(l.x / Mathf.Max(1e-3f, it.x), l.y / Mathf.Max(1e-3f, it.y), l.z / Mathf.Max(1e-3f, it.z));
        }
    }
}
