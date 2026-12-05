using System.Numerics;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Physics.Components;

public enum GravityShape { Box, Sphere }
public enum GravityMode { Directional, Radial }

[RegisterComponent]
public sealed partial class GravityVolumeComponent : Component
{
    [DataField("shape")] public GravityShape Shape = GravityShape.Box;

    /// <summary> Box only; How far, in each direction, this cube of gravity reaches from its center. </summary>
    [DataField("halfExtents")] public Vector3 HalfExtents = new(10f,10f,10f);

    /// <summary> Sphere only. </summary>
    [DataField("radius")] public float Radius = 10f;

    /// <summary> Where the volume's center is on its entity. </summary>
    [DataField("center")] public Vector3 Center;
    [DataField("mode")] public GravityMode Mode = GravityMode.Directional;

    /// <summary> Directional only. Which way is down, in the volume's own axes. Doesn't need normalization. </summary>
    [DataField("direction")] public Vector3 Direction = new(0f,-1f,0f);

    /// <summary> m/s^2. Earth is ~9.81. Negative will flip it (so, for example, Radial will push away, Directional forces will push up). </summary>
    [DataField("strength")] public float Strength = 9.81f;

    /// <summary>
    /// Radial only. How the pull changes with distance from the center.
    /// Pull is strength * (distance / falloffreference) ^ -falloff.
    /// 0 is the same everywhere. 1, inverse. 2, inverse-square (actual gravity), 3, inverse-cube, 1.5, ... etc.
    /// Negative exponents are ALSO possible, which means the gravity will actually *increase* as you get further. Which is really fun, if you ask me.
    /// </summary>
    [DataField("falloff")] public float Falloff;

    /// <summary>
    /// Radial only. The distance at which the pull will be exactly <see cref="Strength"/>.
    /// If you have, say, a planet, setting this to its radius will give you <see cref="Strength"/> at the surface.
    /// </summary>
    [DataField("falloffReference")] public float FalloffReference = 1f;

    /// <summary>
    /// Radial only.
    /// Values collapsing in on themselves until they hit infinity and become a literal singularity is fun, but unfortunately, probably not desirable.
    /// Distances closer than this are treated as this close, as to prevent positive falloffs doing... Just that, at the center.
    /// </summary>
    /* Go ahead. Set it to zero. You know you fucking want to. It'll end well. Surely. */
    [DataField("falloffMinDistance")] public float FalloffMinDistance = 1f;

    /// <summary> Where volumes overlap, who wins? If the priorities match, they sum, which is almost certainly the desired behavior in basically all cases. </summary>
    [DataField("priority")] public int Priority;

    [DataField("enabled")] public bool Enabled = true;
}
