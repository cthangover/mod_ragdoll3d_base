namespace Cthangover.Mods.Ragdoll3d
{
    using System.Collections.Generic;
    using Godot;

    /// <summary>One-time distance constraints for low-poly skins with weights spanning distant joints.</summary>
    internal static class Ragdoll3dSurface
    {
        internal static void Relax(Vector3[] rest, Vector3[] posed, int[] indices, Vector3[] normals, float[] tangents)
        {
            // UV seams and flat shading split a single geometric vertex into several render vertices.
            var weld = new Dictionary<Vector3, int>();
            var map = new int[rest.Length];
            for (int i = 0; i < rest.Length; i++)
            {
                if (!weld.TryGetValue(rest[i], out var first)) weld[rest[i]] = first = i;
                map[i] = first;
            }
            var edges = new List<(int A, int B, float Length)>();
            var seen = new HashSet<(int, int)>();
            for (int j = 0; j < indices.Length; j++)
            {
                var a = map[indices[j]];
                var b = map[indices[j % 3 == 2 ? j - 2 : j + 1]];
                if (a == b || !seen.Add(a < b ? (a, b) : (b, a))) continue;
                edges.Add((a, b, rest[a].DistanceTo(rest[b])));
            }

            var before = (Vector3[])posed.Clone();
            for (int pass = 0; pass < 24; pass++)
            {
                var largest = 0f;
                foreach (var edge in edges)
                {
                    var offset = posed[edge.B] - posed[edge.A];
                    var length = offset.Length();
                    if (length <= .000001f) continue;
                    var error = length - Mathf.Clamp(length, edge.Length * .83f, edge.Length * 1.14f);
                    if (error == 0) continue;
                    largest = Mathf.Max(largest, Mathf.Abs(error));
                    var delta = offset * (.5f * error / length);
                    posed[edge.A] += delta;
                    posed[edge.B] -= delta;
                }
                if (largest < .0001f) break;
            }
            for (int i = 0; i < map.Length; i++) posed[i] = posed[map[i]];
            RotateFrames(before, posed, indices, normals, tangents);
        }

        // Rotate authored shading with the surface while retaining hard edges and tangent handedness.
        private static void RotateFrames(Vector3[] before, Vector3[] posed, int[] indices,
            Vector3[] normals, float[] tangents)
        {
            if (normals == null && tangents == null) return;
            var oldNormals = new Vector3[before.Length];
            var newNormals = new Vector3[before.Length];
            for (int j = 0; j < indices.Length; j += 3)
            {
                var a = indices[j];
                var b = indices[j + 1];
                var c = indices[j + 2];
                var n = (before[b] - before[a]).Cross(before[c] - before[a]);
                var m = (posed[b] - posed[a]).Cross(posed[c] - posed[a]);
                oldNormals[a] += n;
                oldNormals[b] += n;
                oldNormals[c] += n;
                newNormals[a] += m;
                newNormals[b] += m;
                newNormals[c] += m;
            }
            for (int i = 0; i < before.Length; i++)
            {
                if (oldNormals[i].LengthSquared() < 1e-14f || newNormals[i].LengthSquared() < 1e-14f) continue;
                var rotation = new Quaternion(oldNormals[i].Normalized(), newNormals[i].Normalized());
                if (normals != null) normals[i] = rotation * normals[i];
                if (tangents == null) continue;
                int t = i * 4;
                var tangent = rotation * new Vector3(tangents[t], tangents[t + 1], tangents[t + 2]);
                tangents[t] = tangent.X;
                tangents[t + 1] = tangent.Y;
                tangents[t + 2] = tangent.Z;
            }
        }
    }
}
