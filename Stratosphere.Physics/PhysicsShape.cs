using Stratosphere.Box3D;

namespace Stratosphere.Physics;

/// <summary> A handle for a shape on a body. Becomes invalid when body or world goes away, obviously. </summary>
public readonly struct PhysicsShape : IEquatable<PhysicsShape>
{
    internal readonly b3ShapeId Id;
    internal PhysicsShape(b3ShapeId id) { Id = id; }

    public bool IsValid => Id.index1 != 0 && Box3DNative.b3Shape_IsValid(Id);

    public PhysicsBody Body => new(Box3DNative.b3Shape_GetBody(Id));

    public float Friction { set => Box3DNative.b3Shape_SetFriction(Id, value); }
    public float Restitution { set => Box3DNative.b3Shape_SetRestitution(Id, value); }

    public void SetDensity(float density, bool updateBodyMass = true) => Box3DNative.b3Shape_SetDensity(Id, density, updateBodyMass);

    public bool Equals(PhysicsShape other) => Id.index1 == other.Id.index1 && Id.world0 == other.Id.world0 && Id.generation == other.Id.generation;
    public override bool Equals(object? obj) => obj is PhysicsShape s && Equals(s);
    public override int GetHashCode() => HashCode.Combine(Id.index1, Id.world0, Id.generation);
    public static bool operator ==(PhysicsShape a, PhysicsShape b) => a.Equals(b);
    public static bool operator !=(PhysicsShape a, PhysicsShape b) => !a.Equals(b);
}