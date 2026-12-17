namespace Cthangover.Mods.Ragdoll3d
{
    using System;
    using System.Collections.Generic;
    using Godot;

    /// <summary>A temporary articulated body. The caller stops animation and relinquishes the source model.</summary>
    public sealed partial class Ragdoll3dBody : Node3D
    {
        private sealed class Link
        {
            public int Bone;
            public float Limit;
            public RigidBody3D Body;
            public Transform3D BoneOffset;
        }

        private readonly List<Link> links = new();
        private Node3D mechanism;
        private Node3D model;
        private Node3D source;
        private uint worldMask;
        private Skeleton3D skeleton;
        private Ragdoll3dProfile profile;
        private bool preserveShape;
        private double quiet;
        private int sampleInterval;
        private int frames;
        private static ulong lastBake = ulong.MaxValue;

        public Ragdoll3dPose Pose { get; private set; }
        public Node3D StaticModel { get; private set; }
        public bool Simulating => mechanism != null;
        public double Elapsed { get; private set; }
        public bool TimedOut { get; private set; }
        public event Action Baked;

        /// <summary>Pass a saved pose to resume a fall or rebuild a settled body without starting physics.</summary>
        public static Ragdoll3dBody Start(Node3D owner, Node3D model, Skeleton3D skeleton, BoneMap map,
            Ragdoll3dProfile profile, uint worldMask, Vector3 velocity, Vector3 impulse,
            Ragdoll3dPose pose = null, int sampleInterval = 1, Node3D sourceRoot = null)
        {
            sourceRoot ??= model;
            if (sourceRoot == owner || sourceRoot.IsAncestorOf(owner)
                || sourceRoot != model && !sourceRoot.IsAncestorOf(model)
                || sourceRoot != skeleton && !sourceRoot.IsAncestorOf(skeleton))
                throw new ArgumentException("Source must own the model and skeleton separately from the remains");
            if (!owner.IsInsideTree() || !model.IsInsideTree() || !skeleton.IsInsideTree()
                || !velocity.IsFinite() || !impulse.IsFinite() || sampleInterval < 1)
                throw new ArgumentException("Invalid ragdoll placement");
            profile.Validate();
            var body = new Ragdoll3dBody
            {
                Name = "Ragdoll", model = model, skeleton = skeleton, profile = profile,
                source = sourceRoot, worldMask = worldMask,
                Pose = pose ?? new Ragdoll3dPose(), sampleInterval = sampleInterval
            };
            try
            {
                owner.AddChild(body);
                var legacyClip = body.Pose.Bones == null && body.Pose.Settled;
                if (body.Pose.Bones == null) body.Pose.Initialize(skeleton);
                else if (!body.Pose.TryApply(skeleton))
                    throw new ArgumentException("Saved ragdoll does not match the skeleton");
                body.preserveShape = profile.PreserveShape && !legacyClip;
                if (body.preserveShape) body.AlignSkeleton(map);
                if (!body.Pose.Settled) body.Build(map, worldMask, velocity, impulse);
                return body;
            }
            catch
            {
                body.Free();
                throw;
            }
        }

        private int BoneIndex(BoneMap map, string role)
        {
            var index = skeleton.FindBone(map == null ? role : map.GetSkeletonBoneName(role).ToString());
            if (index < 0) throw new ArgumentException("Missing ragdoll bone " + role);
            return index;
        }

        private int RootOf(int bone)
        {
            while (skeleton.GetBoneParent(bone) >= 0) bone = skeleton.GetBoneParent(bone);
            return bone;
        }

        private void LimitRotation(int bone, float limit)
        {
            var rest = skeleton.GetBoneRest(bone).Basis.GetRotationQuaternion();
            var current = skeleton.GetBonePoseRotation(bone);
            var angle = rest.AngleTo(current);
            if (angle > limit) skeleton.SetBonePoseRotation(bone, rest.Slerp(current, limit / angle));
        }

        // Older poses drove the pelvis independently of its weighted ancestors. Transfer the
        // rigid motion to the skeleton root while preserving the pelvis in world space.
        private void AlignSkeleton(BoneMap map)
        {
            var pelvis = BoneIndex(map, profile.Parts[0].Bone);
            var shift = skeleton.GetBoneGlobalPose(pelvis) * skeleton.GetBoneGlobalRest(pelvis).AffineInverse();
            var top = RootOf(pelvis);
            for (var i = pelvis; i != top; i = skeleton.GetBoneParent(i))
                skeleton.SetBonePose(i, skeleton.GetBoneRest(i));
            skeleton.SetBonePose(top, shift * skeleton.GetBoneRest(top));
            var limits = new Dictionary<int, float>();
            foreach (var part in profile.Parts) limits.Add(BoneIndex(map, part.Bone), part.Swing);
            for (int i = 0; i < skeleton.GetBoneCount(); i++)
            {
                if (i != top)
                {
                    if (limits.TryGetValue(i, out var limit))
                    {
                        skeleton.SetBonePosePosition(i, skeleton.GetBoneRest(i).Origin);
                        LimitRotation(i, limit);
                    }
                    else LimitRotation(i, .3f);
                }
                Pose.Capture(skeleton, i);
            }
        }

        private void Build(BoneMap map, uint mask, Vector3 velocity, Vector3 impulse)
        {
            int Index(string role) => BoneIndex(map, role);
            Vector3 Point(int i) => skeleton.ToGlobal(skeleton.GetBoneGlobalPose(i).Origin);
            var span = Point(Index(profile.From)).DistanceTo(Point(Index(profile.To)));
            if (span < .01f || !float.IsFinite(span)) throw new ArgumentException("Invalid ragdoll scale");

            mechanism = new Node3D { Name = "Physics", TopLevel = true };
            AddChild(mechanism);
            mechanism.GlobalTransform = Transform3D.Identity;
            var parents = new Dictionary<int, Link>();
            foreach (var part in profile.Parts)
            {
                var bone = Index(part.Bone);
                var start = Point(bone);
                var end = part.End == null ? start : Point(Index(part.End));
                var direction = end - start;
                var radius = span * part.Radius;
                var axis = direction.LengthSquared() < 1e-8f ? Vector3.Up : direction.Normalized();
                var rigid = new RigidBody3D
                {
                    Name = "Part" + bone, CollisionLayer = 0, CollisionMask = mask,
                    Mass = part.Mass, LinearDamp = .75f, AngularDamp = 2.8f,
                    LinearVelocity = velocity, ContinuousCd = true, CanSleep = true,
                    Transform = new Transform3D(new Basis(new Quaternion(Vector3.Up, axis)), (start + end) * .5f)
                };
                rigid.AddChild(new CollisionShape3D
                {
                    Shape = new CapsuleShape3D
                    {
                        Radius = radius, Height = Mathf.Max(2 * radius, direction.Length() + .6f * radius)
                    }
                });
                mechanism.AddChild(rigid);
                // Only the root can translate. Joint solver drift must never change limb lengths.
                var driven = links.Count == 0 ? RootOf(bone) : bone;
                var link = new Link
                {
                    Bone = driven, Body = rigid, Limit = part.Swing,
                    BoneOffset = rigid.GlobalTransform.AffineInverse() * skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(driven)
                };
                var parent = skeleton.GetBoneParent(bone);
                while (parent >= 0 && !parents.ContainsKey(parent)) parent = skeleton.GetBoneParent(parent);
                if (parent >= 0)
                {
                    var joint = new ConeTwistJoint3D
                    {
                        Transform = new Transform3D(new Basis(new Quaternion(Vector3.Right, axis)), start),
                        SwingSpan = part.Swing, TwistSpan = part.Twist
                    };
                    mechanism.AddChild(joint);
                    joint.NodeA = joint.GetPathTo(parents[parent].Body);
                    joint.NodeB = joint.GetPathTo(rigid);
                }
                else if (links.Count > 0) throw new ArgumentException("Ragdoll parts must follow their parent");
                parents.Add(bone, link);
                links.Add(link);
            }

            // Apply once, slightly above the centre of mass so momentum can also turn the body.
            var trunk = links[0].Body;
            trunk.ApplyImpulse(impulse, Vector3.Up * span * .17f);
        }

        // Capsules approximate the flesh. Correct small penetrations under the lowest skinned vertex once.
        private float GroundLift(Vector3 bottom)
        {
            if (!bottom.IsFinite() || worldMask == 0) return 0;
            using var ray = PhysicsRayQueryParameters3D.Create(bottom + Vector3.Up * .65f, bottom, worldMask);
            using var hit = GetWorld3D().DirectSpaceState.IntersectRay(ray);
            if (hit.Count == 0 || hit["normal"].AsVector3().Y < .55f) return 0;
            return Mathf.Clamp(hit["position"].AsVector3().Y - bottom.Y, 0, .65f);
        }

        public override void _PhysicsProcess(double delta)
        {
            if (StaticModel != null) return;
            if (!GodotObject.IsInstanceValid(skeleton) || !GodotObject.IsInstanceValid(model))
            {
                QueueFree();
                return;
            }
            if (Simulating)
            {
                Elapsed += delta;
                var resting = true;
                foreach (var link in links)
                {
                    var body = link.Body;
                    if (!body.Sleeping && (body.LinearVelocity.LengthSquared() > profile.LinearThreshold * profile.LinearThreshold
                        || body.AngularVelocity.LengthSquared() > profile.AngularThreshold * profile.AngularThreshold))
                    {
                        resting = false;
                        break;
                    }
                }
                quiet = resting ? quiet + delta : 0;
                TimedOut = Elapsed >= profile.MaximumSeconds;
                var done = TimedOut || Elapsed >= profile.MinimumSeconds && quiet >= profile.QuietSeconds;
                if (++frames >= sampleInterval || done)
                {
                    frames = 0;
                    var local = skeleton.GlobalTransform.AffineInverse();
                    foreach (var link in links)
                    {
                        var transform = local * link.Body.GlobalTransform * link.BoneOffset;
                        if (link == links[0])
                            skeleton.SetBoneGlobalPose(link.Bone, transform);
                        else
                        {
                            var parent = skeleton.GetBoneParent(link.Bone);
                            var basis = skeleton.GetBoneGlobalPose(parent).Basis.Inverse() * transform.Basis;
                            skeleton.SetBonePoseRotation(link.Bone, basis.GetRotationQuaternion());
                            if (preserveShape) LimitRotation(link.Bone, link.Limit);
                        }
                        Pose.Capture(skeleton, link.Bone);
                    }
                }
                if (!done) return;
                Pose.Settled = true;
                RemoveChild(mechanism);
                mechanism.QueueFree();
                mechanism = null;
                links.Clear();
            }
            // Waiting bodies have already left the physics world. Bake at most one per rendered frame.
            var frame = Engine.GetProcessFrames();
            if (lastBake == frame) return;
            lastBake = frame;
            StaticModel = Ragdoll3dBaker.Bake(this, model, skeleton, preserveShape, out var bottom);
            Pose.GroundLift ??= GroundLift(bottom);
            StaticModel.Position = GlobalBasis.Inverse() * (Vector3.Up * Pose.GroundLift.Value);
            AddChild(StaticModel);
            source.Hide();
            source.QueueFree();
            source = null;
            model = null;
            skeleton = null;
            profile = null;
            SetPhysicsProcess(false);
            var callback = Baked;
            Baked = null;
            callback?.Invoke();
        }
    }
}
