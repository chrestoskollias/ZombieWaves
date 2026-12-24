using System.Collections.Generic;
using UnityEngine;

namespace ZombieWaves.Net
{
    /// <summary>
    /// Received positions with the time they were sent. Playing them back a moment late and blending
    /// between them hides the gaps and jitter of the network.
    /// </summary>
    public class PoseBuffer
    {
        private struct Entry { public double T; public Vector3 Pos; public float Yaw, Pitch; public Vector3 Vel; }
        private readonly List<Entry> list = new List<Entry>();
        /// <summary>Further apart than this is a teleport, not movement.</summary>
        private const float SnapDistance = 4f;

        public int Count => list.Count;
        public double NewestTime => list.Count > 0 ? list[list.Count - 1].T : 0;
        public void Clear() => list.Clear();

        public void Add(double t, Vector3 pos, float yaw, float pitch, Vector3 vel)
        {
            if (list.Count > 0 && t <= list[list.Count - 1].T) return; // late or doubled packet
            list.Add(new Entry { T = t, Pos = pos, Yaw = yaw, Pitch = pitch, Vel = vel });
            if (list.Count > 40) list.RemoveAt(0);
        }

        public bool Sample(double t, out Vector3 pos, out float yaw, out float pitch, out Vector3 vel)
        {
            pos = vel = Vector3.zero; yaw = pitch = 0f;
            if (list.Count == 0) return false;
            while (list.Count > 2 && list[1].T <= t) list.RemoveAt(0);
            var a = list[0];
            if (list.Count == 1 || t <= a.T) { pos = a.Pos; yaw = a.Yaw; pitch = a.Pitch; vel = a.Vel; return true; }
            var b = list[1];
            float k = Mathf.Clamp01((float)((t - a.T) / System.Math.Max(1e-5, b.T - a.T)));
            if ((b.Pos - a.Pos).sqrMagnitude > SnapDistance * SnapDistance) k = 1f;
            pos = Vector3.Lerp(a.Pos, b.Pos, k);
            yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, k);
            pitch = Mathf.Lerp(a.Pitch, b.Pitch, k);
            vel = Vector3.Lerp(a.Vel, b.Vel, k);
            return true;
        }
    }
}
