using System.Numerics;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Physics.Components;

public enum PhysicsShapeKind
{
    Box,
    Sphere,
    Capsule
}

public sealed class PhysicsShapeData
{
    [DataField("type")] public PhysicsShapeKind Kind = PhysicsShapeKind.Box;

    /// <summary> Box only... How far it reaches from its center in each direction. </summary>
    [DataField("halfExtents")] public Vector3 HalfExtents = new(0.5f,0.5f,0.5f);

    /// <summary> Spheres and capsules only. </summary>
    [DataField("radius")] public float Radius = 0.5f;

    /// <summary> Capsule only. The line's two endpoints. </summary>
    [DataField("a")] public Vector3 CapsuleA = new(0f, -0.5f, 0f);
    [DataField("b")] public Vector3 CapsuleB = new(0f, 0.5f, 0f);

    /// <summary> Where the shape sits on the body. </summary>
    [DataField("center")] public Vector3 Center;

    /// <summary> kg/m^3. Density times volume, summed over every shape, is what the body will weigh. </summary>
    [DataField("density")] public float Density = 1000f;
    [DataField("friction")] public float Friction = 0.6f;
    [DataField("restitution")] public float Restitution;

    /// <summary> Detects a collision/overlap instead of applying forces to prevent it. </summary>
    [DataField("sensor")] public bool Sensor;

    /// <summary> Report when this shape begins and stops touching another shape (StartCollideEvent and EndCollideEvent). This costs, off by default. </summary>
    [DataField("contactEvents")] public bool ContactEvents;

    /// <summary> Report hard impacts (CollisionHitEvent). Either shape can have it to catch it. </summary>
    [DataField("hitEvents")] public bool HitEvents;

    /// <summary> Let sensors see this shape (SensorEnteredEvent, SensorExitedEvent). Sensors themselves will always report. </summary>
    [DataField("sensorEvents")] public bool SensorEvents;

    internal float BoundingRadius() => Kind switch
    {
        PhysicsShapeKind.Box     => Center.Length() + HalfExtents.Length(),
        PhysicsShapeKind.Sphere  => Center.Length() + Radius,
        PhysicsShapeKind.Capsule => Math.Max((CapsuleA+Center).Length(), (CapsuleB+Center).Length()) + Radius,
        _ => 0f
    };
}



[RegisterComponent]
public sealed partial class PhysicsBodyComponent : Component
{
    [DataField("kind")] public BodyKind Kind = BodyKind.Dynamic;
    [DataField("shapes")] public List<PhysicsShapeData> Shapes = new();

    /// <summary>
    /// Meters per second. For a dynamic body, sim keeps this up to date (to change, see <see cref="PhysicsSystem.SetLinearVelocity"/>).
    /// For kinematic bodies, though, it simply goes this fast in this direction.
    /// </summary>
    [DataField("linearVelocity")] public Vector3 LinearVelocity;

    /// <summary> Radians per second around each axis. </summary>
    [DataField("angularVelocity")] public Vector3 AngularVelocity;

    [DataField("linearDampening")] public float LinearDamping;
    [DataField("angularDampening")] public float AngularDamping;

    /// <summary> Never rotates, no matter what! </summary>
    [DataField("fixedRotation")] public bool FixedRotation;

    internal float BoundingRadius()
    {
        float radius = 0f;
        foreach (var shape in Shapes) radius = Math.Max(radius, shape.BoundingRadius());
        return radius;
    }
}
