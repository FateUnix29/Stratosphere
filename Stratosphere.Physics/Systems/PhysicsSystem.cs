using System.Numerics;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Systems;
using Stratosphere.Core.Maths;
using Stratosphere.Physics.Components;
using Stratosphere.Physics.Events;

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

    private readonly record struct ShapeOwner(EntityUid Entity, int Index);

    private readonly record struct PairKey(bool Sensor, EntityUid A, int IndexA, EntityUid B, int IndexB);

    private enum PendingKind { Start, End, Hit, SensorEnter, SensorExit }

    private struct Pending
    {
        public PendingKind Kind;
        public EntityUid Target;
        public EntityUid A, B;
        public int IndexA, IndexB;
        public WorldPosition Point;
        public Vector3 Normal;
        public float Speed;
    }

    private PhysicsWorldPool _pool;
    private GroupManager _groups;
    private readonly Dictionary<EntityUid, Tracked> _tracked = new();
    private readonly Dictionary<int, GroupBodies> _bodies = new();
    private readonly List<GroupEvent> _events = new();
    private double _accumulator;
    private bool _disposed;

    private readonly Dictionary<ulong, ShapeOwner> _shapes = new(); /* Box3D shape key to whose it is */
    private readonly Dictionary<PhysicsBody, ulong[]> _shapeKeys = new(); /* Keys a live body owns */
    private readonly List<(ulong Key, long Step)> _graveyard = new(); /* Temporary keys of destroyed shapes because their end-touch events show up later */
    private readonly Dictionary<PairKey, int> _pairs = new(); /* Who's touching who, in which group's world */
    private readonly Dictionary<EntityUid, HashSet<PairKey>> _pairsOf = new();
    private readonly PhysicsEventBuffer _buffer = new();
    private List<Pending> _pending = new();
    private List<Pending> _spare = new();
    private long _stepCounter;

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
        EndPairsOf(ent);
        RaisePending();
    }

    public void Rebuild(EntityUid uid)
    {
        if (!_tracked.TryGetValue(uid, out var tracked)) return;
        tracked.Radius = Comp<PhysicsBodyComponent>(uid).BoundingRadius();
        _groups.RemoveProxy(uid);
    }

    public bool ApplyForce(EntityUid uid, Vector3 force, bool wake = true)
    {
        if (!TryBody(uid, out var body)) return false;
        body.ApplyForce(force,wake); return true;
    }

    public bool ApplyForceAt(EntityUid uid, Vector3 force, WorldPosition point, bool wake = true)
    {
        if (!TryBody(uid, out var body) || _tracked[uid].Group is not { } group) return false;
        body.ApplyForceAt(force, group.ToLocal(point), wake); return true;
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

    public bool IsAwake(EntityUid uid) => TryBody(uid, out var body) && body.Awake;
    public bool SetAwake(EntityUid uid, bool value) { if (!TryBody(uid, out var body)) { return false; } body.Awake = value; return true; }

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
        RaisePending();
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
            CollectEvents();
            RaisePending();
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
            case GroupEventKind.GroupReleased: _bodies.Remove(e.Group.Id); EndPairsOfGroup(e.Group.Id); break;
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

        var keys = new ulong[comp.Shapes.Count];
        for (int i = 0; i < comp.Shapes.Count; i++)
        {
            var shape = comp.Shapes[i];
            var settings = new ShapeSettings
            {
                Density = shape.Density, Friction = shape.Friction, Restitution = shape.Restitution, IsSensor = shape.Sensor,
                ContactEvents = shape.ContactEvents, HitEvents = shape.HitEvents, SensorEvents = shape.SensorEvents
            };

            var made = shape.Kind switch
            {
                PhysicsShapeKind.Box => body.AddBox(shape.HalfExtents, shape.Center, settings),
                PhysicsShapeKind.Sphere => body.AddSphere(shape.Radius, shape.Center, settings),
                _ => body.AddCapsule(shape.CapsuleA+shape.Center, shape.CapsuleB+shape.Center, shape.Radius, settings)
            };
            keys[i] = made.Key;
            _shapes[made.Key] = new ShapeOwner(uid, i);
        }

        _shapeKeys[body] = keys;
        return body;
    }

    private void Destroy(PhysicsGroup group, PhysicsBody body)
    {
        group.World.DestroyBody(body);
        if (!_shapeKeys.Remove(body, out var keys)) return;
        foreach (var key in keys)  _graveyard.Add((key, _stepCounter));
    }

    private void CollectEvents()
    {
        _stepCounter++;
        foreach (var group in _groups.Groups)
        {
            _buffer.Clear();
            group.World.ReadEvents(_buffer);
            if (!_buffer.IsEmpty) Translate(group, _buffer);
        }

        _graveyard.RemoveAll(g =>
        {
            if (g.Step > _stepCounter - 2) return false;
            _shapes.Remove(g.Key);
            return true;
        });
    }

    private bool Owner(PhysicsShape shape, out ShapeOwner owner) => _shapes.TryGetValue(shape.Key, out owner);

    private void Translate(PhysicsGroup group, PhysicsEventBuffer events)
    {
        foreach (var touch in events.ContactBegin) if (Owner(touch.A, out var a) && Owner(touch.B, out var b)) Touch(Contact(a,b),group.Id);
        foreach (var touch in events.ContactEnd) if (Owner(touch.A, out var a) && Owner(touch.B, out var b)) Untouch(Contact(a,b),group.Id);
        foreach (var touch in events.SensorBegin) if (Owner(touch.Sensor, out var sensor) && Owner(touch.Visitor, out var visitor)) Touch(Sensor(sensor,visitor),group.Id);
        foreach (var touch in events.SensorEnd) if (Owner(touch.Sensor, out var sensor) && Owner(touch.Visitor, out var visitor)) Untouch(Sensor(sensor,visitor),group.Id);

        foreach (var hit in events.Hits)
        {
            if (!Owner(hit.A, out var a) || !Owner(hit.B, out var b)) continue;
            var point = group.ToWorld(hit.Point);
            _pending.Add(new Pending { Kind = PendingKind.Hit, Target = a.Entity, A = a.Entity, IndexA = a.Index, B = b.Entity, IndexB = b.Index, Point = point, Normal = hit.Normal, Speed = hit.ApproachSpeed });
            _pending.Add(new Pending { Kind = PendingKind.Hit, Target = b.Entity, A = b.Entity, IndexA = b.Index, B = a.Entity, IndexB = a.Index, Point = point, Normal = -hit.Normal,Speed = hit.ApproachSpeed });
        }
    }

    private static PairKey Contact(ShapeOwner a, ShapeOwner b)
        => (a.Entity, a.Index).CompareTo((b.Entity, b.Index)) <= 0
        ? new PairKey(false, a.Entity, a.Index, b.Entity, b.Index)
        : new PairKey(false, a.Entity, a.Index, b.Entity, b.Index);

    private static PairKey Sensor(ShapeOwner sensor, ShapeOwner visitor) => new(true, sensor.Entity, sensor.Index, visitor.Entity, visitor.Index);

    private void Touch(PairKey pair, int groupId)
    {
        if (_pairs.TryGetValue(pair, out _)) { /* already touching */ _pairs[pair]=groupId; return; }
        _pairs[pair]=groupId;
        Index(pair.A).Add(pair);
        Index(pair.B).Add(pair);
        Announce(pair, entering:true);
    }

    private void Untouch(PairKey pair, int groupId)
    {
        if (!_pairs.TryGetValue(pair, out var recorded) || recorded != groupId) return;
        Remove(pair); Announce(pair, entering:false);
    }

    private HashSet<PairKey> Index(EntityUid uid)
    {
        if (!_pairsOf.TryGetValue(uid, out var set)) _pairsOf.Add(uid, set = new HashSet<PairKey>());
        return set;
    }

    private void Remove(PairKey pair)
    {
        _pairs.Remove(pair);
        foreach (var uid in new[] { pair.A, pair.B })
        {
            if (!_pairsOf.TryGetValue(uid, out var set)) continue;
            set.Remove(pair);
            if (set.Count == 0) _pairsOf.Remove(uid);
        }
    }

    private void Announce(PairKey pair, bool entering, EntityUid? except = null)
    {
        if (pair.Sensor)
        {
            var kind = entering ? PendingKind.SensorEnter : PendingKind.SensorExit;
            foreach (var target in new[] { pair.A, pair.B }) if (target != except) _pending.Add(new Pending { Kind = kind, Target = target, A = pair.A, IndexA = pair.IndexA, B = pair.B, IndexB = pair.IndexB });
            return;
        }

        var contact = entering ? PendingKind.Start : PendingKind.End;
        if (pair.A != except) _pending.Add(new Pending { Kind = contact, Target = pair.A, A = pair.A, IndexA = pair.IndexA, B = pair.B, IndexB = pair.IndexB });
        if (pair.B != except) _pending.Add(new Pending { Kind = contact, Target = pair.B, A = pair.B, IndexA = pair.IndexB, B = pair.A, IndexB = pair.IndexA });
    }

    private void EndPairsOf(EntityUid uid)
    {
        if (!_pairsOf.TryGetValue(uid, out var set)) return;
        foreach (var pair in set.ToArray())
        {
            Remove(pair);
            Announce(pair, entering:false, except:uid);
        }
    }

    private void EndPairsOfGroup(int groupId)
    {
        foreach (var (pair, recorded) in _pairs.ToArray())
        {
            if (recorded != groupId) continue;
            Remove(pair);
            Announce(pair, entering: false);
        }
    }

    private void RaisePending()
    {
        while (_pending.Count > 0)
        {
            var batch = _pending;
            _pending = _spare;
            _spare = batch;

            foreach (var p in batch)
            {
                if (!Exists(p.Target)) continue;
                switch (p.Kind)
                {
                    case PendingKind.Start:       { var e = new StartCollideEvent  { Other = p.B, ShapeIndex = p.IndexA, OtherShapeIndex = p.IndexB }; RaiseLocalEvent(p.Target, ref e); break; }
                    case PendingKind.End:         { var e = new EndCollideEvent    { Other = p.B, ShapeIndex = p.IndexA, OtherShapeIndex = p.IndexB }; RaiseLocalEvent(p.Target, ref e); break; }
                    case PendingKind.Hit:         { var e = new CollisionHitEvent  { Other = p.B, ShapeIndex = p.IndexA, OtherShapeIndex = p.IndexB, Point = p.Point, Normal = p.Normal, ApproachSpeed = p.Speed }; RaiseLocalEvent(p.Target, ref e); break; }
                    case PendingKind.SensorEnter: { var e = new SensorEnteredEvent { Sensor = p.A, SensorShapeIndex = p.IndexA, Visitor = p.B, VisitorShapeIndex = p.IndexB }; RaiseLocalEvent(p.Target, ref e); break; }
                    case PendingKind.SensorExit:  { var e = new SensorExitedEvent  { Sensor = p.A, SensorShapeIndex = p.IndexA, Visitor = p.B, VisitorShapeIndex = p.IndexB }; RaiseLocalEvent(p.Target, ref e); break; }
                }
            }

            batch.Clear();
        }
    }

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
