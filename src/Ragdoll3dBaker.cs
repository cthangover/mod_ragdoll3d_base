namespace Cthangover.Mods.Ragdoll3d
{
    using System;
    using Godot;

    /// <summary>Skin once on the CPU from the final bone transforms, independent of GPU upload timing.</summary>
    internal static class Ragdoll3dBaker
    {
        internal static Node3D Bake(Node3D owner, Node3D model, Skeleton3D skeleton, bool preserveShape, out Vector3 lowestPoint)
        {
            var bottom = new Vector3(0, float.PositiveInfinity, 0);
            var result = new Node3D { Name = "StaticRemains" };
            try
            {
                if (model is MeshInstance3D root) Add(root);
                foreach (MeshInstance3D mesh in model.FindChildren("*", "MeshInstance3D", true, false)) Add(mesh);
                if (result.GetChildCount() == 0) throw new InvalidOperationException("No visible mesh to bake");
                lowestPoint = bottom;
                return result;
            }
            catch
            {
                result.Free();
                throw;
            }

            void Add(MeshInstance3D source)
            {
                if (source.Mesh == null || !source.Visible) return;
                for (Node node = source; node != model && node != null; node = node.GetParent())
                    if (node is Node3D part && !part.Visible) return;
                var skin = source.Skin;
                var frame = source.GlobalTransform;
                Transform3D[] transforms = null;
                if (skin != null && skin.GetBindCount() > 0)
                {
                    if (source.GetNodeOrNull<Skeleton3D>(source.Skeleton) != skeleton) return;
                    frame = skeleton.GlobalTransform;
                    transforms = new Transform3D[skin.GetBindCount()];
                    for (var i = 0; i < transforms.Length; i++)
                    {
                        var name = skin.GetBindName(i);
                        var bone = name.IsEmpty ? skin.GetBindBone(i) : skeleton.FindBone(name);
                        if (bone < 0 || bone >= skeleton.GetBoneCount()) throw new InvalidOperationException("Invalid skin bind");
                        transforms[i] = skeleton.GetBoneGlobalPose(bone) * skin.GetBindPose(i);
                    }
                }

                var frozen = new ArrayMesh();
                var instance = new MeshInstance3D
                {
                    Name = source.Name, Transform = owner.GlobalTransform.AffineInverse() * frame,
                    Mesh = frozen, CastShadow = source.CastShadow, Layers = source.Layers,
                    MaterialOverlay = source.MaterialOverlay, LodBias = source.LodBias
                };
                result.AddChild(instance);
                var input = source.Mesh;
                for (int shape = 0; shape < source.GetBlendShapeCount(); shape++)
                    if (!Mathf.IsZeroApprox(source.GetBlendShapeValue(shape)))
                    {
                        input = source.BakeMeshFromCurrentBlendShapeMix();
                        break;
                    }
                for (int surface = 0; surface < input.GetSurfaceCount(); surface++)
                {
                    using var data = input.SurfaceGetArrays(surface);
                    var primitive = input is ArrayMesh array ? array.SurfaceGetPrimitiveType(surface) : Mesh.PrimitiveType.Triangles;
                    if (transforms != null)
                        Skin(data, transforms, frame, ref bottom, preserveShape && primitive == Mesh.PrimitiveType.Triangles);
                    frozen.AddSurfaceFromArrays(primitive, data);
                    frozen.SurfaceSetMaterial(surface, source.GetActiveMaterial(surface));
                }
            }
        }

        private static void Skin(Godot.Collections.Array data, Transform3D[] transforms, Transform3D frame, ref Vector3 bottom, bool relax)
        {
            const int bones = (int)Mesh.ArrayType.Bones, weights = (int)Mesh.ArrayType.Weights;
            const int vertices = (int)Mesh.ArrayType.Vertex, normals = (int)Mesh.ArrayType.Normal, tangents = (int)Mesh.ArrayType.Tangent;
            if (data[bones].VariantType == Variant.Type.Nil) return;
            var ids = data[bones].AsInt32Array();
            var influence = data[weights].AsFloat32Array();
            var v = data[vertices].AsVector3Array();
            var n = data[normals].VariantType == Variant.Type.Nil ? null : data[normals].AsVector3Array();
            var t = data[tangents].VariantType == Variant.Type.Nil ? null : data[tangents].AsFloat32Array();
            if (v.Length == 0 || ids.Length != influence.Length || ids.Length % v.Length != 0)
                throw new InvalidOperationException("Invalid ragdoll skin weights");
            var rest = relax ? (Vector3[])v.Clone() : null;
            var stride = ids.Length / v.Length;
            for (var i = 0; i < v.Length; i++)
            {
                var point = Vector3.Zero;
                var normal = Vector3.Zero;
                var tangent = Vector3.Zero;
                var total = 0f;
                for (var j = i * stride; j < (i + 1) * stride; j++)
                {
                    var w = influence[j];
                    if (w <= 0) continue;
                    var transform = transforms[ids[j]];
                    point += (transform * v[i]) * w;
                    if (n != null) normal += transform.Basis * n[i] * w;
                    if (t != null) tangent += transform.Basis * new Vector3(t[4*i], t[4*i+1], t[4*i+2]) * w;
                    total += w;
                }
                if (total <= 0) continue;
                v[i] = point / total;
                if (n != null) n[i] = normal.Normalized();
                if (t != null)
                {
                    tangent = tangent.Normalized();
                    t[4*i] = tangent.X;
                    t[4*i+1] = tangent.Y;
                    t[4*i+2] = tangent.Z;
                }
            }
            if (relax && data[(int)Mesh.ArrayType.Index].VariantType != Variant.Type.Nil)
                Ragdoll3dSurface.Relax(rest, v, data[(int)Mesh.ArrayType.Index].AsInt32Array(), n, t);
            foreach (var point in v)
            {
                var world = frame * point;
                if (world.Y < bottom.Y) bottom = world;
            }
            data[vertices] = v;
            if (n != null) data[normals] = n;
            if (t != null) data[tangents] = t;
            data[bones] = default;
            data[weights] = default;
        }
    }
}
