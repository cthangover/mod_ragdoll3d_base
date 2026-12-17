namespace Cthangover.Mods.Ragdoll3d
{
    using System;
    using Godot;

    /// <summary>Local bone poses only. A scene can rebuild the static surfaces from its own model.</summary>
    public sealed class Ragdoll3dPose
    {
        private const int Stride = 10;
        public uint Rig { get; set; }
        public float[] Bones { get; set; }
        public bool Settled { get; set; }
        public float? GroundLift { get; set; }

        public bool IsValid()
        {
            if (GroundLift.HasValue && GroundLift.Value is not (>= 0 and <= .65f)) return false;
            if (Bones == null || Bones.Length < Stride || Bones.Length > 1024 * Stride || Bones.Length % Stride != 0)
                return false;
            for (var i = 0; i < Bones.Length; i += Stride)
            {
                for (var j = 0; j < Stride; j++)
                    if (!float.IsFinite(Bones[i + j])) return false;
                if (Position(i).LengthSquared() > 1e8f || !Mathf.IsEqualApprox(Rotation(i).LengthSquared(), 1))
                    return false;
                for (var j = 7; j < Stride; j++)
                    if (Mathf.Abs(Bones[i + j]) is < .000001f or > 10000) return false;
            }
            return true;
        }

        private Vector3 Position(int i) => new(Bones[i], Bones[i + 1], Bones[i + 2]);
        private Quaternion Rotation(int i) => new(Bones[i + 3], Bones[i + 4], Bones[i + 5], Bones[i + 6]);

        private static uint Signature(Skeleton3D skeleton)
        {
            uint hash = 2166136261;
            unchecked
            {
                for (var i = 0; i < skeleton.GetBoneCount(); i++)
                {
                    foreach (var c in skeleton.GetBoneName(i).ToString()) hash = (hash ^ c) * 16777619;
                    hash = (hash ^ (uint)skeleton.GetBoneParent(i)) * 16777619;
                }
            }
            return hash;
        }

        internal void Initialize(Skeleton3D skeleton)
        {
            var count = skeleton.GetBoneCount();
            if (count < 1 || count > 1024) throw new ArgumentException("Unsupported ragdoll skeleton size");
            Rig = Signature(skeleton);
            Bones = new float[count * Stride];
            GroundLift = null;
            for (var bone = 0; bone < count; bone++) Capture(skeleton, bone);
        }

        internal void Capture(Skeleton3D skeleton, int bone)
        {
            var p = skeleton.GetBonePosePosition(bone);
            var q = skeleton.GetBonePoseRotation(bone).Normalized();
            var s = skeleton.GetBonePoseScale(bone);
            var i = bone * Stride;
            Bones[i] = p.X; Bones[i + 1] = p.Y; Bones[i + 2] = p.Z;
            Bones[i + 3] = q.X; Bones[i + 4] = q.Y; Bones[i + 5] = q.Z; Bones[i + 6] = q.W;
            Bones[i + 7] = s.X; Bones[i + 8] = s.Y; Bones[i + 9] = s.Z;
        }

        public bool Matches(Skeleton3D skeleton) => IsValid() && Bones.Length == Stride * skeleton.GetBoneCount()
            && Rig == Signature(skeleton);

        public bool TryApply(Skeleton3D skeleton)
        {
            if (!Matches(skeleton)) return false;
            for (var i = 0; i < Bones.Length; i += Stride)
            {
                var bone = i / Stride;
                skeleton.SetBonePosePosition(bone, Position(i));
                skeleton.SetBonePoseRotation(bone, Rotation(i));
                skeleton.SetBonePoseScale(bone, new Vector3(Bones[i + 7], Bones[i + 8], Bones[i + 9]));
            }
            return true;
        }
    }
}
