using System.Numerics;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;

/// <summary> Two shapes that have started and stopped contacting one another. </summary>
public readonly record struct ContactTouch(PhysicsShape A, PhysicsShape B);
/// <summary> Hard impact, point in the world's own space (see <see cref="PhysicsGroup.ToWorld"/>). Normal points from A toward B. </summary>
public readonly record struct ContactHit(PhysicsShape A, PhysicsShape B, Vector3d Point, Vector3 Normal, float ApproachSpeed);
/// <summary> Something started, or stopped, overlapping a sensor. </summary>
public readonly record struct SensorTouch(PhysicsShape Sensor, PhysicsShape Visitor);

/// <summary>
/// What happened in a world in the last step.
/// Fill with <see cref="PhysicsWorld.ReadEvents"/> after each <see cref="PhysicsWorld.Step"/>.
/// Shapes here can be dead already (as a body destroyed last step will still report what it'd touched), check <see cref="PhysicsShape.IsValid"/>.
/// </summary>
public sealed class PhysicsEventBuffer
{
    public readonly List<ContactTouch> ContactBegin = new();
    public readonly List<ContactTouch> ContactEnd = new();
    public readonly List<ContactHit> Hits = new();
    public readonly List<SensorTouch> SensorBegin = new();
    public readonly List<SensorTouch> SensorEnd = new();

    public bool IsEmpty => ContactBegin.Count == 0 && ContactEnd.Count == 0 && Hits.Count == 0 && SensorBegin.Count == 0 && SensorEnd.Count == 0;

    public void Clear() { ContactBegin.Clear(); ContactEnd.Clear(); Hits.Clear(); SensorBegin.Clear(); SensorEnd.Clear(); }
}
