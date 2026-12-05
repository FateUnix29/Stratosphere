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

    /// <summary> Where volumes overlap, who wins? If the priorities match, they sum, which is almost certainly the desired behavior in basically all cases. </summary>
    [DataField("priority")] public int Priority;

    [DataField("enabled")] public bool Enabled = true;
}
