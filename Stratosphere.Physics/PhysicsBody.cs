using System.Numerics;
using Stratosphere.Box3D;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;


/// <summary>
/// A body in a <see cref="PhysicsWorld"/>. Merely a handle... Cheap to copy, invalidates if the body or the body's world are destroyed.
/// Not thread-safe against a world that's stepping.
/// </summary>
public readonly struct PhysicsBody : IEquatable<PhysicsBody>
{
    internal readonly b3BodyId Id;
    internal PhysicsBody(b3BodyId id) { Id = id; }

    public bool IsValid => Id.index1 != 0 && Box3DNative.b3Body_IsValid(Id);

    public BodyKind Kind
    {
        get => (BodyKind)Box3DNative.b3Body_GetType(Id);
        set => Box3DNative.b3Body_SetType(Id, (b3BodyType)value);
    }

    public Vector3d Position => Box3DNative.b3Body_GetPosition(Id).ToVector3d();
    public Quaternion Rotation => Box3DNative.b3Body_GetRotation(Id).ToQuaternion();

    /// <summary> Teleportation. </summary>
    public void SetTransform(Vector3d position, Quaternion rotation) => Box3DNative.b3Body_SetTransform(Id, position.ToBox3D(), rotation.ToBox3D());

    public Vector3 LinearVelocity
    {
        get => Box3DNative.b3Body_GetLinearVelocity(Id).ToVector3();
        set => Box3DNative.b3Body_SetLinearVelocity(Id, value.ToBox3D());
    }

    public Vector3 AngularVelocity
    {
        get => Box3DNative.b3Body_GetAngularVelocity(Id).ToVector3();
        set => Box3DNative.b3Body_SetAngularVelocity(Id, value.ToBox3D());
    }

    public float Mass => Box3DNative.b3Body_GetMass(Id);

    public float GravityScale
    {
        get => Box3DNative.b3Body_GetGravityScale(Id);
        set => Box3DNative.b3Body_SetGravityScale(Id, value);
    }

    public bool Awake
    {
        get => Box3DNative.b3Body_IsAwake(Id);
        set => Box3DNative.b3Body_SetAwake(Id, value);
    }

    /// <summary> Apply a force, in newtons, through the center of mass. For the next step only. Box3D will clear this after every step. </summary>
    public void ApplyForce(Vector3 force, bool wake = true) => Box3DNative.b3Body_ApplyForceToCenter(Id, force.ToBox3D(), wake);

    /// <summary> A force at a coordinate in the world, which twists the body if that point isn't the center of mass. Just how you'd expect forces to work, really. </summary>
    public void ApplyForceAt(Vector3 force, Vector3d worldPoint, bool wake = true) => Box3DNative.b3Body_ApplyForce(Id, force.ToBox3D(), worldPoint.ToBox3D(), wake);

    public void ApplyTorque(Vector3 torque, bool wake = true) => Box3DNative.b3Body_ApplyTorque(Id, torque.ToBox3D(), wake);

    /// <summary> Instant kick, in newton-seconds, through the center of mass. </summary>
    public void ApplyImpulse(Vector3 impulse, bool wake = true) => Box3DNative.b3Body_ApplyLinearImpulseToCenter(Id, impulse.ToBox3D(), wake);

    public unsafe PhysicsShape AddBox(Vector3 halfExtents, Vector3? center = null, ShapeSettings? settings = null)
    {
        if (halfExtents.X <= 0 || halfExtents.Y <= 0 || halfExtents.Z <= 0) throw new ArgumentOutOfRangeException(nameof(halfExtents), "Box needs a positive size on every axis.");

        var hull = Box3DNative.b3MakeBoxHull(halfExtents.X, halfExtents.Y, halfExtents.Z);
        var def = MakeShapeDef(settings);

        if (center is { } c && c != Vector3.Zero)
        {
            var transform = new b3Transform { p = c.ToBox3D(), q = Quaternion.Identity.ToBox3D() };
            return new PhysicsShape(Box3DNative.b3CreateTransformedHullShape(Id, &def, &hull.@base, transform, new b3Vec3 { x = 1, y = 1, z = 1 }));
        }

        return new PhysicsShape(Box3DNative.b3CreateHullShape(Id, &def, &hull.@base));
    }

    public unsafe PhysicsShape AddSphere(float radius, Vector3? center = null, ShapeSettings? settings = null)
    {
        if (radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius));
        var sphere = new b3Sphere { center = (center ?? Vector3.Zero).ToBox3D(), radius = radius };
        var def = MakeShapeDef(settings);
        return new PhysicsShape(Box3DNative.b3CreateSphereShape(Id, &def, &sphere));
    }

    /// <summary> The shape everyone worships. </summary>
    public unsafe PhysicsShape AddCapsule(Vector3 a, Vector3 b, float radius, ShapeSettings? settings = null)
    {
        if (radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius));
        var capsule = new b3Capsule { center1 = a.ToBox3D(), center2 = b.ToBox3D(), radius = radius };
        var def = MakeShapeDef(settings);
        return new PhysicsShape(Box3DNative.b3CreateCapsuleShape(Id, &def, &capsule));
    }

    private static b3ShapeDef MakeShapeDef(ShapeSettings? settings)
    {
        var s = settings ?? new ShapeSettings();
        var def = Box3DNative.b3DefaultShapeDef();
        def.density = s.Density;
        def.baseMaterial.friction = s.Friction;
        def.baseMaterial.restitution = s.Restitution;
        def.isSensor = s.IsSensor;
        def.enableContactEvents = s.ContactEvents;
        def.enableHitEvents = s.HitEvents;
        def.enableSensorEvents = s.SensorEvents || s.IsSensor;
        return def;
    }

    public bool Equals(PhysicsBody other) => Id.index1 == other.Id.index1 && Id.world0 == other.Id.world0 && Id.generation == other.Id.generation;
    public override bool Equals(object? obj) => obj is PhysicsBody b && Equals(b);
    public override int GetHashCode() => HashCode.Combine(Id.index1, Id.world0, Id.generation);
    public static bool operator ==(PhysicsBody a, PhysicsBody b) => a.Equals(b);
    public static bool operator !=(PhysicsBody a, PhysicsBody b) => !a.Equals(b);
}
