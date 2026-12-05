using System.Numerics;
using Stratosphere.Box3D;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;

/// <summary>
/// A single Box3D world. They're completely isolated from one another, and only a fixed number of them can exist within the entire process (see <see cref="MaxWorlds"/>).
/// So... Don't make them casually. Dispose it to free it and everything in it.
/// </summary>
public sealed class PhysicsWorld : IDisposable
{
    private b3WorldId _id;
    private bool _disposed;

    public static int MaxWorlds => Box3DNative.B3_MAX_WORLDS;
    public const float DefaultMaximumSpeed = 100_000f; /* you can go 100 kilometers a second */

    public unsafe PhysicsWorld(Vector3 gravity = default, float maximumSpeed = DefaultMaximumSpeed)
    {
        Box3DLibrary.Load();
        var def = Box3DNative.b3DefaultWorldDef();
        def.gravity = gravity.ToBox3D();
        def.maximumLinearSpeed = maximumSpeed;
        _id = Box3DNative.b3CreateWorld(&def);
        if (!Box3DNative.b3World_IsValid(_id)) throw new InvalidOperationException($"Box3D couldn't make a world. You probably hit the {MaxWorlds} world limit... Are that many worlds already alive?");
    }

    public Vector3 Gravity
    {
        get { ThrowIfDisposed(); return Box3DNative.b3World_GetGravity(_id).ToVector3(); }
        set { ThrowIfDisposed(); Box3DNative.b3World_SetGravity(_id, value.ToBox3D()); }
    }

    public int AwakeBodyCount { get { ThrowIfDisposed(); return Box3DNative.b3World_GetAwakeBodyCount(_id); } }

    public void Step(float deltaTime, int subSteps = 4)
    {
        ThrowIfDisposed();
        if (deltaTime <= 0) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        Box3DNative.b3World_Step(_id, deltaTime, subSteps);
    }

    public unsafe PhysicsBody CreateBody(in BodySettings settings)
    {
        ThrowIfDisposed();
        var def = Box3DNative.b3DefaultBodyDef();
        def.type = (b3BodyType) settings.Kind;
        def.position = settings.Position.ToBox3D();
        def.rotation = settings.Rotation.ToBox3D();
        def.linearVelocity = settings.LinearVelocity.ToBox3D();
        def.angularVelocity = settings.AngularVelocity.ToBox3D();
        def.linearDamping = settings.LinearDamping;
        def.angularDamping = settings.AngularDamping;
        def.gravityScale = settings.GravityScale;
        def.fixedRotation = settings.FixedRotation;
        def.enableSleep = settings.AllowSleep;
        return new PhysicsBody(Box3DNative.b3CreateBody(_id, &def));
    }

    public PhysicsBody CreateBody(BodyKind kind, Vector3d position, Quaternion? rotation = null)
        => CreateBody(new BodySettings { Kind = kind, Position = position, Rotation = rotation ?? Quaternion.Identity });

    public void DestroyBody(PhysicsBody body)
    {
        ThrowIfDisposed();
        if (body.IsValid) Box3DNative.b3DestroyBody(body.Id);
    }

    /// <summary> 
    /// Cast a ray! <paramref name="hit"/> stores the first shape it runs into on success.
    /// Do note that <paramref name="translation"/> is not the direction of the ray, but rather, the dimensions of the ray. The entire length.
    /// Attempting to use a direction for <paramref name="translation"/> will result in the ray only going a single unit.
    /// </summary>
    public bool CastRay(Vector3d origin, Vector3 translation, out RayHit hit)
    {
        ThrowIfDisposed();
        var result = Box3DNative.b3World_CastRayClosest(_id, origin.ToBox3D(), translation.ToBox3D(), Box3DNative.b3DefaultQueryFilter());
        if (result.shapeId.index1 == 0 || result.fraction >= 1f) { hit = default; return false; }

        hit = new RayHit(new PhysicsShape(result.shapeId), result.point.ToVector3d(), result.normal.ToVector3(), result.fraction);
        return true;
    }

    public unsafe void ReadEvents(PhysicsEventBuffer into)
    {
        ThrowIfDisposed();
        var contacts = Box3DNative.b3World_GetContactEvents(_id);
        for (int i = 0; i < contacts.beginCount; i++) into.ContactBegin.Add(
            new ContactTouch(
                new PhysicsShape(contacts.beginEvents[i].shapeIdA),
                new PhysicsShape(contacts.beginEvents[i].shapeIdB)
            )
        );

        for (int i = 0; i < contacts.endCount; i++) into.ContactEnd.Add(
            new ContactTouch(
                new PhysicsShape(contacts.endEvents[i].shapeIdA),
                new PhysicsShape(contacts.endEvents[i].shapeIdB)
            )
        );

        for (int i = 0; i < contacts.hitCount; i++)
        {
            ref var hit = ref contacts.hitEvents[i];
            into.Hits.Add(new ContactHit(new PhysicsShape(hit.shapeIdA), new PhysicsShape(hit.shapeIdB), hit.point.ToVector3d(), hit.normal.ToVector3(), hit.approachSpeed));
        }

        var sensors = Box3DNative.b3World_GetSensorEvents(_id);

        for (int i = 0; i < sensors.beginCount; i++) into.SensorBegin.Add(
            new SensorTouch(
                new PhysicsShape(sensors.beginEvents[i].sensorShapeId),
                new PhysicsShape(sensors.beginEvents[i].visitorShapeId)
            )
        );

        for (int i = 0; i < sensors.endCount; i++) into.SensorEnd.Add(
            new SensorTouch(
                new PhysicsShape(sensors.endEvents[i].sensorShapeId),
                new PhysicsShape(sensors.endEvents[i].visitorShapeId)
            )
        );
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Box3DNative.b3DestroyWorld(_id);
    }
}