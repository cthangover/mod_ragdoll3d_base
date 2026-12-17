# Physical falls and static mesh baking

Add `ragdoll3d_base>=0.1.0` to `depends`. This module works with Godot nodes independently of any game. For characters using `actor3d_base`, call `actor.Presentation.DetachRagdoll` or `Actor3dRagdoll.Start`.

## Handing off a model

For a custom controller, stop animation, pose modifiers and movement. Disable gameplay collisions. Create a stable remains node outside the retiring actor. Pass the current velocity in m/s and a single impulse in world coordinates.

```csharp
using Cthangover.Mods.Ragdoll3d;

var body = Ragdoll3dBody.Start(remains, model, skeleton, map,
    Ragdoll3dProfile.Quadruped(), worldMask, velocity, impulse);
```

- `model` contains the visible meshes and skeleton. Baking frees this node and all its descendants. Supply `sourceRoot` to remove the entire presentation subtree including its controller.
- `map` maps roles to model bones. Pass `null` for matching names. Both `Humanoid()` and `Quadruped()` define 11 physical bodies. For a custom profile, list parents before children. Radii are fractions of the distance between two reference bones. Use kilograms for mass and degrees for angles.
- `worldMask` selects solid surfaces. In streaming worlds keep ground collision resident until the `Baked` event. Removing the remains subtree during simulation also removes its child physics bodies.

## Settling and saving

The default simulation runs for at least one second. All parts must stay quiet for 0.7 seconds at thresholds of 0.075 m/s and 0.22 rad/s. Physics ends unconditionally at eight seconds. Adjust these values in `Ragdoll3dProfile`.

Settling removes the bodies and joints. At most one model is baked per rendered frame. The `Baked` event signals that `body.StaticModel` is available. The source is freed at the end of the frame.

Save `body.Pose` with the model identifier and owner transform. On load, create the same presentation and supply the pose to `Start` with zero velocity and impulse. Check compatibility with `pose.Matches(skeleton)`. Settled poses skip physics. Interrupted falls resume from saved bone transforms without per-part velocities.
