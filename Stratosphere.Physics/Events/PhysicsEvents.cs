using System.Numerics;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics.Events;

public struct StartCollideEvent : IEvent
{
    public EntityUid Other;
    public int ShapeIndex;
    public int OtherShapeIndex;
}

public struct EndCollideEvent : IEvent
{
    public EntityUid Other;
    public int ShapeIndex;
    public int OtherShapeIndex;
}

public struct CollisionHitEvent : IEvent
{
    public EntityUid Other;
    public int ShapeIndex;
    public int OtherShapeIndex;
    public WorldPosition Point;
    public Vector3 Normal;
    public float ApproachSpeed;
}

public struct SensorEnteredEvent : IEvent
{
    public EntityUid Sensor;
    public int SensorShapeIndex;
    public EntityUid Visitor;
    public int VisitorShapeIndex;
}

public struct SensorExitedEvent : IEvent
{
    public EntityUid Sensor;
    public int SensorShapeIndex;
    public EntityUid Visitor;
    public int VisitorShapeIndex;
}
