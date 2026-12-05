using Stratosphere.Box3D;

namespace Stratosphere.Physics;

/// <summary> A handle for a shape on a body. Becomes invalid when body or world goes away, obviously. </summary>
public readonly struct PhysicsShape : IEquatable<PhysicsShape>
{
    internal readonly b3ShapeId Id;
    internal PhysicsShape(b3ShapeId id) { Id = id; }

    public bool IsValid => Id.index1 != 0 && Box3DNative.b3Shape_IsValid(Id);

    /// <summary>
    /// Number that's theoretically different for every single shape that has ever lived in the same exact world. Stays the same after shape destruction.
    /// Fit for dict keys.
    /// </summary>
    public ulong Key => ((ulong)Id.world0<<48)|((ulong)Id.generation<<32)|(uint)Id.index1;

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