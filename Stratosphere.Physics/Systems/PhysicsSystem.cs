using System.Numerics;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Systems;
using Stratosphere.Core.Maths;
using Stratosphere.Physics.Components;

namespace Stratosphere.Physics.Systems;

public sealed record PhysicsSettings
{
    /// <summary>
    /// The physics simulation is completely decoupled from the current framerate.
    /// Instead, it runs at a constant 1/this seconds per tick. So, if this is 40, it ticks 40 times a second.
    /// </summary>
    public int TickRate { get; init; } = 40;
    public int SubSteps { get; init; } = 4;

    /// <summary> If a physframe takes long enough to need more steps than this, the rest of that time is just dropped rather than letting it snowball. </summary>
    public int MaxStepsPerUpdate { get; init; } = 8;

    /// <summary> Step the groups' worlds on several threads, as worlds never touch one another. Theoretically, results in identical results, but is obviously more performant. </summary>
    public bool ParallelWorlds { get; init; }

    /// <summary> Nothing will ever go faster than this, in meters per second. </summary>
    public float MaximumSpeed { get; init; } = PhysicsWorld.DefaultMaximumSpeed;

    public GroupSettings Groups { get; init; } = new();
}


[RegisterSystem]
public sealed class PhysicsSystem : EntitySystem, IDisposable
{
    [Dependency] private readonly TransformSystem _transforms = default!;

    private sealed class Tracked
    {
        public float Radius;
        public PhysicsGroup? Group;
        public PhysicsBody Body;
    }

    private sealed class GroupBodies
    {
        public readonly Dictionary<EntityUid, PhysicsBody> Members = new();
        public readonly Dictionary<EntityUid, PhysicsBody> Environment = new();
    }

    private const double TeleportTolerance = 1e-6;

    private PhysicsWorldPool _pool;
    private GroupManager _groups;
    private readonly Dictionary<EntityUid, Tracked> _tracked = new();
    private readonly Dictionary<int, GroupBodies> _bodies = new();
    private readonly List<GroupEvent> _events = new();
    private double _accumulator;
    private bool _disposed;

    public PhysicsSettings Settings { get; private set; }
    public IReadOnlyList<PhysicsGroup> Groups => _groups.Groups;
    public PhysicsGroup? GroupOf(EntityUid uid) => _groups.GroupOf(uid);

    /// <summary>
    /// Raised before every sim step, and is given the step's length in seconds. Apply forces here (<see cref="ApplyForce"/>).
    /// A force lasts for one step, so be sure to apply it for as many steps as you need.
    /// </summary>
    public event Action<float>? BeforeStep;

    public PhysicsSystem()
    {
        Settings = new PhysicsSettings();
        _pool = new PhysicsWorldPool(Settings.MaximumSpeed);
        _groups = new GroupManager(_pool, Settings.Groups);
    }

    public void Configure(PhysicsSettings settings)
    {
        if (settings.TickRate <= 0) throw new ArgumentOutOfRangeException(nameof(settings), "TickRate must be above zero!");

        DestroyAll();
        _pool.Dispose();
        _pool = new PhysicsWorldPool(settings.MaximumSpeed);
        Settings = settings;
        _groups = new GroupManager(_pool, settings.Groups);
        _accumulator = 0;
    }

    public override void Initialize()
    {
        SubscribeLocalEvent<PhysicsBodyComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PhysicsBodyComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnStartup(Entity<PhysicsBodyComponent> ent, ref ComponentStartup args) => _tracked[ent] = new Tracked { Radius = ent.Comp.BoundingRadius() };
    private void OnShutdown(Entity<PhysicsBodyComponent> ent, ref ComponentShutdown args)
    {
        _tracked.Remove(ent);
        _groups.RemoveProxy(ent);
    }

    private void Rebuild(EntityUid uid)
    {
        if (!_tracked.TryGetValue(uid, out var tracked)) return;
        tracked.Radius = Comp<PhysicsBodyComponent>(uid).BoundingRadius();
        _groups.RemoveProxy(uid);
    }

    public bool ApplyForce(EntityUid uid, Vector3 force)
    {
        if (!TryBody(uid, out var body)) return false;
        body.ApplyForce(force); return true;
    }

    public bool ApplyTorque(EntityUid uid, Vector3 torque)
    {
        if (!TryBody(uid, out var body)) return false;
        body.ApplyTorque(torque); return true;
    }

    public bool ApplyImpulse(EntityUid uid, Vector3 impulse)
    {
        if (!TryBody(uid, out var body)) return false;
        body.ApplyImpulse(impulse); return true;
    }

    public void SetLinearVelocity(EntityUid uid, Vector3 velocity)
    {
        Comp<PhysicsBodyComponent>(uid).LinearVelocity = velocity;
        if (TryBody(uid, out var body)) body.LinearVelocity = velocity;
    }

    public void SetAngularVelocity(EntityUid uid, Vector3 velocity)
    {
        Comp<PhysicsBodyComponent>(uid).AngularVelocity = velocity;
        if (TryBody(uid, out var body)) body.AngularVelocity = velocity;
    }

    public float GetMass(EntityUid uid) => TryBody(uid, out var body) ? body.Mass : 0f;

    private bool TryBody(EntityUid uid, out PhysicsBody body)
    {
        if (_tracked.TryGetValue(uid, out var tracked) && tracked.Group != null && tracked.Body.IsValid) { body = tracked.Body; return true; }
        body = default; return false;
    }


    public override void Update(float deltaTime)
    {
        if (_disposed) return;

        SyncProxies();
        _groups.Update(deltaTime);
        _events.Clear();
        _groups.DrainEvents(_events);
        foreach (var e in _events) Handle(e);
        FollowTeleports();

        double step = 1.0/Settings.TickRate;
        _accumulator += deltaTime;
        int steps = (int) (_accumulator/step);
        _accumulator -= steps*step;
        if (steps > Settings.MaxStepsPerUpdate) { steps = Settings.MaxStepsPerUpdate; _accumulator = 0; Log.Warning("Dropping steps!"); }
        for (int i = 0; i < steps; i++)
        {
            BeforeStep?.Invoke((float)step);
            StepWorlds((float)step);
            WriteBack();
        }
    }


    private void SyncProxies()
    {
        foreach (var (uid, body) in Query<PhysicsBodyComponent>().With<TransformComponent>())
        {
            if (!_tracked.TryGetValue(uid, out var tracked)) continue;
            var (position, _) = _transforms.GetExactPose(uid);
            _groups.SetProxy(uid, body.Kind, WorldBox.Around(position, tracked.Radius), body.LinearVelocity);
        }
    }

    private void Handle(in GroupEvent e)
    {
        switch (e.Kind)
        {
            case GroupEventKind.GroupCreated: _bodies[e.Group.Id] = new GroupBodies(); break;
            case GroupEventKind.GroupReleased: _bodies.Remove(e.Group.Id); break;
            case GroupEventKind.MemberJoined: Join(e.Group, e.Proxy); break;
            case GroupEventKind.MemberLeft:
                if (_bodies.TryGetValue(e.Group.Id, out var left) && left.Members.Remove(e.Proxy, out var body)) Destroy(e.Group, body);
                if (_tracked.TryGetValue(e.Proxy, out var t) && t.Group == e.Group) { t.Group = null; t.Body = default; }
                break;
            case GroupEventKind.EnvironmentEntered: Copy(e.Group, e.Proxy); break;
            case GroupEventKind.EnvironmentLeft: if (_bodies.TryGetValue(e.Group.Id, out var env) && env.Environment.Remove(e.Proxy, out var copy)) Destroy(e.Group, copy); break;
            case GroupEventKind.Reanchored: Reanchor(e.Group, e.OldAnchor); break;
        }
    }

    private void Join(PhysicsGroup group, EntityUid uid)
    {
        if (!_tracked.TryGetValue(uid, out var tracked) || !TryComp<PhysicsBodyComponent>(uid, out var comp)) return;
        var body = Make(group, uid, comp);
        _bodies[group.Id].Members[uid] = body;
        tracked.Group = group;
        tracked.Body = body;
    }

    private void Copy(PhysicsGroup group, EntityUid uid)
    {
        if (!_tracked.ContainsKey(uid) || !TryComp<PhysicsBodyComponent>(uid, out var comp)) return;
        _bodies[group.Id].Environment[uid] = Make(group, uid, comp);
    }

    private PhysicsBody Make(PhysicsGroup group, EntityUid uid, PhysicsBodyComponent comp)
    {
        var (position, rotation) = _transforms.GetExactPose(uid);
        var body = group.World.CreateBody(new BodySettings
        {
            Kind = comp.Kind,
            Position = group.ToLocal(position),
            Rotation = rotation,
            LinearVelocity = comp.LinearVelocity,
            AngularVelocity = comp.AngularVelocity,
            LinearDamping = comp.LinearDamping,
            AngularDamping = comp.AngularDamping,
            FixedRotation = comp.FixedRotation
        });

        foreach (var shape in comp.Shapes)
        {
            var settings = new ShapeSettings { Density = shape.Density, Friction = shape.Friction, Restitution = shape.Restitution, IsSensor = shape.Sensor };
            switch (shape.Kind)
            {
                case PhysicsShapeKind.Box: body.AddBox(shape.HalfExtents, shape.Center, settings); break;
                case PhysicsShapeKind.Sphere: body.AddSphere(shape.Radius, shape.Center, settings); break;
                case PhysicsShapeKind.Capsule: body.AddCapsule(shape.CapsuleA+shape.Center, shape.CapsuleB+shape.Center, shape.Radius, settings); break;
            }
        }

        return body;
    }

    private static void Destroy(PhysicsGroup group, PhysicsBody body) => group.World.DestroyBody(body);

    private void Reanchor(PhysicsGroup group, CellCoord oldAnchor)
    {
        var shift = (oldAnchor - group.Anchor).ToMeters();
        var bodies = _bodies[group.Id];
        foreach (var body in bodies.Members.Values.Concat(bodies.Environment.Values))
            body.SetTransform(body.Position+shift, body.Rotation);
    }

    private void FollowTeleports()
    {
        foreach (var group in _groups.Groups)
        {
            if (!_bodies.TryGetValue(group.Id, out var bodies)) continue;
            foreach (var (uid, body) in bodies.Members) Follow(group, uid, body, setVelocity:false);
            foreach (var (uid, body) in bodies.Environment) Follow(group, uid, body, setVelocity:true);
        }
    }

    private void Follow(PhysicsGroup group, EntityUid uid, PhysicsBody body, bool setVelocity)
    {
        if (!_tracked.ContainsKey(uid) || !TryComp<PhysicsBodyComponent>(uid, out var comp)) return;
        var (position, rotation) = _transforms.GetExactPose(uid);
        var local = group.ToLocal(position);
        if ((local-body.Position).Magnitude > TeleportTolerance || Math.Abs(Quaternion.Dot(rotation, body.Rotation)) < 1f - 1e-7f)
            body.SetTransform(local, rotation);

        if (setVelocity && comp.Kind == BodyKind.Kinematic)
        {
            body.LinearVelocity = comp.LinearVelocity;
            body.AngularVelocity = comp.AngularVelocity;
        }
    }

    private void StepWorlds(float dt)
    {
        var groups = _groups.Groups;
        if (Settings.ParallelWorlds && groups.Count > 1)
        {
            Parallel.For(0, groups.Count, i => groups[i].World.Step(dt, Settings.SubSteps));
            return;
        }

        foreach (var group in groups) group.World.Step(dt, Settings.SubSteps);
    }

    private void WriteBack()
    {
        foreach (var group in _groups.Groups)
        {
            if (!_bodies.TryGetValue(group.Id, out var bodies)) continue;

            foreach (var (uid, body) in bodies.Members)
            {
                if (!body.Awake || !TryComp<PhysicsBodyComponent>(uid, out var comp)) continue;

                _transforms.SetExactPose(uid, group.ToWorld(body.Position), body.Rotation);
                comp.LinearVelocity = body.LinearVelocity;
                comp.AngularVelocity = body.AngularVelocity;
            }
        }
    }

    private void DestroyAll()
    {
        _groups.Dispose();
        _bodies.Clear();
        foreach (var tracked in _tracked.Values) { tracked.Group = null; tracked.Body = default; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DestroyAll();
        _pool.Dispose();
    }
}
