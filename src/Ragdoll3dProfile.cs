namespace Cthangover.Mods.Ragdoll3d
{
    using System;
    using System.Collections.Generic;
    using Godot;

    /// <summary>Segments follow the model's bone map. Radii are relative to the reference span in metres.</summary>
    public sealed class Ragdoll3dProfile
    {
        public sealed class Segment
        {
            public string Bone { get; }
            public string End { get; }
            public float Radius { get; }
            public float Mass { get; }
            public float Swing { get; }
            public float Twist { get; }

            public Segment(string bone, string end, float radius, float mass, float swing = 50, float twist = 25)
            {
                if (string.IsNullOrEmpty(bone) || radius is not (> 0 and <= 2) || mass is not (> 0 and <= 1000)
                    || swing is not (> 0 and <= 180) || twist is not (> 0 and <= 180))
                    throw new ArgumentException("Invalid ragdoll segment");
                Bone = bone;
                End = end;
                Radius = radius;
                Mass = mass;
                Swing = Mathf.DegToRad(swing);
                Twist = Mathf.DegToRad(twist);
            }
        }

        public string From { get; }
        public string To { get; }
        public IReadOnlyList<Segment> Parts { get; }
        /// <summary>Limit limb rotation from rest and relax the final low-poly skin around joints.</summary>
        public bool PreserveShape { get; init; }
        public double MinimumSeconds { get; init; } = 1;
        public double QuietSeconds { get; init; } = .7;
        public double MaximumSeconds { get; init; } = 8;
        public float LinearThreshold { get; init; } = .075f;
        public float AngularThreshold { get; init; } = .22f;

        public Ragdoll3dProfile(string from, string to, params Segment[] parts)
        {
            From = from;
            To = to;
            Parts = parts;
        }

        internal void Validate()
        {
            if (string.IsNullOrEmpty(From) || string.IsNullOrEmpty(To) || Parts == null || Parts.Count == 0
                || MinimumSeconds is not (>= 0 and <= 60) || MaximumSeconds is not (> 0 and <= 60)
                || MaximumSeconds < MinimumSeconds || QuietSeconds is not (> 0 and <= 60)
                || LinearThreshold is not (> 0 and <= 10) || AngularThreshold is not (> 0 and <= 10))
                throw new ArgumentException("Invalid ragdoll profile");
        }

        public static Ragdoll3dProfile Quadruped(float girth = .205f) => new("Pelvis", "Chest",
            new Segment("Pelvis", "Chest", girth, 12),
            new Segment("Neck", "Head", .115f, 1.25f, 35, 18),
            new Segment("Head", null, .15f, 2, 40, 20),
            new Segment("LeftFrontUpper", "LeftFrontLower", .065f, 1.15f),
            new Segment("LeftFrontLower", "LeftFrontPaw", .05f, .72f, 65, 12),
            new Segment("RightFrontUpper", "RightFrontLower", .065f, 1.15f),
            new Segment("RightFrontLower", "RightFrontPaw", .05f, .72f, 65, 12),
            new Segment("LeftRearUpper", "LeftRearLower", .092f, 1.6f),
            new Segment("LeftRearLower", "LeftRearPaw", .055f, .82f, 65, 12),
            new Segment("RightRearUpper", "RightRearLower", .092f, 1.6f),
            new Segment("RightRearLower", "RightRearPaw", .055f, .82f, 65, 12)) { PreserveShape = true };

        public static Ragdoll3dProfile Humanoid() => new("Hips", "Head",
            new Segment("Hips", "Spine", .2f, 6),
            new Segment("Spine", "Neck", .19f, 8, 35, 25),
            new Segment("Head", null, .15f, 2, 40, 25),
            new Segment("LeftUpperArm", "LeftLowerArm", .08f, 1.4f, 85, 40),
            new Segment("LeftLowerArm", "LeftHand", .065f, 1, 70, 18),
            new Segment("RightUpperArm", "RightLowerArm", .08f, 1.4f, 85, 40),
            new Segment("RightLowerArm", "RightHand", .065f, 1, 70, 18),
            new Segment("LeftUpperLeg", "LeftLowerLeg", .115f, 3),
            new Segment("LeftLowerLeg", "LeftFoot", .085f, 1.8f, 65, 12),
            new Segment("RightUpperLeg", "RightLowerLeg", .115f, 3),
            new Segment("RightLowerLeg", "RightFoot", .085f, 1.8f, 65, 12));
    }
}
