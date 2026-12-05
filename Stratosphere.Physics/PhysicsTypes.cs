using System.Numerics;
using Stratosphere.Box3D;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;

public enum BodyKind
{
    /// <summary> Never moves by itself. </summary>
    Static = 0,
    /// <summary> Moves at the velocity given and shoves everything else around, but isn't affected by anything else.
    /// Generally how a copy of something from another world should be played back. </summary>
    Kinematic = 1,
    /// <summary> Shoves and is shoved. Fully simulated, obeying forces, collisions, everything. </summary>
    Dynamic = 2
}

public record struct BodySettings
{
    public BodyKind Kind = BodyKind.Dynamic;
    public Vector3d Position = Vector3d.Zero;
    public Quaternion Rotation = Quaternion.Identity;
    public Vector3 LinearVelocity = Vector3.Zero;
    public Vector3 AngularVelocity = Vector3.Zero;
    public float LinearDamping = 0f;
    public float AngularDamping = 0f;
    /// <summary> Effectively a multiplier on the world's gravity setting. Meaningless if the world gravity is 0. </summary>
    public float GravityScale = 1f;
    public bool FixedRotation = false;
    public bool AllowSleep = true;

    public BodySettings() { }
}

public record struct ShapeSettings
{
    /// <summary> Kilograms per cubic meter. </summary>
    public float Density = 1000f;
    public float Friction = 0.6f;
    public float Restitution = 0f;
    /// <summary> Sensor bodies detect overlaps from collisions, but don't apply collision forces. </summary>
    public bool IsSensor = false;

    /// <summary> Report when this shape begins and stops touching another shape (StartCollideEvent and EndCollideEvent). This costs, off by default. </summary>
    public bool ContactEvents = false;
    /// <summary> Report hard impacts (CollisionHitEvent). Either shape can have it to catch it. </summary>
    public bool HitEvents = false;
    /// <summary> Let sensors see this shape (SensorEnteredEvent, SensorExitedEvent). Sensors themselves will always report. </summary>
    public bool SensorEvents = false;

    public ShapeSettings() { }
}

public readonly record struct RayHit(PhysicsShape Shape, Vector3d Point, Vector3 Normal, float Fraction);
