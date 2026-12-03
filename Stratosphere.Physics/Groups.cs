using Stratosphere.Core.ECS;
using Stratosphere.Core.Maths;

namespace Stratosphere.Physics;

public interface IWorldProvider
{
    PhysicsWorld Acquire();
    void Release(PhysicsWorld world);
}

public sealed class PhysicsWorldPool : IWorldProvider, IDisposable
{
    private readonly Stack<PhysicsWorld> _free = new();
    private readonly float _maximumSpeed;
    private int _inUse;
    private bool _disposed;

    public PhysicsWorldPool(float maximumSpeed = PhysicsWorld.DefaultMaximumSpeed) { _maximumSpeed = maximumSpeed; }

    public int InUse => _inUse;
    public int Idle => _free.Count;

    public PhysicsWorld Acquire()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var world = _free.Count > 0 ? _free.Pop() : new PhysicsWorld(maximumSpeed: _maximumSpeed);
        _inUse++;
        return world;
    }

    public void Release(PhysicsWorld world)
    {
        _inUse--;
        if (_disposed) world.Dispose();
        else _free.Push(world);
    }

    public void Dispose()
    {
        _disposed = true;
        while (_free.Count > 0) _free.Pop().Dispose();
    }
}

public sealed record GroupSettings
{
    /// <summary> Meters of slack added around everything, regardless of how fast it's going. Just a basic safety margin. </summary>
    public double Margin { get; init; } = 50;
    /// <summary> How far ahead, in seconds, to look at where something is going.
    /// Faster things will reach much further, which makes sense, since we want to give groups this many seconds to react. </summary>
    public double LookaheadSeconds { get; init; } = 2;
    /// <summary> Things will stay in the same group until they're this many times further apart than the distance took to put them there.
    /// Stops weird behavior at the edges of groups. </summary>
    public double KeepFactor { get; init; } = 1.5;
    /// <summary> How long, in seconds, a group has to be truly separate before everyone gets a divorce and it splits. </summary>
    public double SplitDelaySeconds { get; init; } = 5;
    /// <summary> When a group's average position wanders this far off from the anchor point, the anchor slides over. </summary>
    public double MaxDriftMeters { get; init; } = 4096;
}

public enum GroupEventKind
{
    GroupCreated,
    GroupReleased,
    MemberJoined,
    MemberLeft,
    EnvironmentEntered,
    EnvironmentLeft,
    Reanchored
}

public readonly record struct GroupEvent(GroupEventKind Kind, PhysicsGroup Group, EntityUid Proxy = default, CellCoord OldAnchor = default);

/// <summary>
/// A group of everything that could currently affect one another in the current moment.
/// It groups things together and creates a physics world for them.
/// This does mean that isolated objects also get a physics world allocated all to themselves. Such is the cost. Oh well.
/// It's like QuickSort. On average, the system is going to be vastly better than the alternatives, and it only finds its downfall in the worst of worst cases.
/// 
/// Positions inside the world are relative to <see cref="Anchor"/>, so they'll stay small, as is Stratosphere's philosophy... Infinite universe through relative coordinates only.
/// </summary>
public sealed class PhysicsGroup
{
    internal readonly HashSet<EntityUid> MembersSet = new();
    internal readonly HashSet<EntityUid> EnvironmentSet = new();
    internal bool HasAnchor;
    internal bool Splitting;
    internal double SplitTimer;

    internal PhysicsGroup(int id, PhysicsWorld world) { Id = id; World = world; }

    public int Id { get; }
    public PhysicsWorld World { get; internal set; }
    public CellCoord Anchor { get; internal set; }
    public bool Released { get; internal set; }

    public int MemberCount => MembersSet.Count;
    public IReadOnlyCollection<EntityUid> Members => MembersSet;
    public IReadOnlyCollection<EntityUid> Environment => EnvironmentSet;

    public Vector3d ToLocal(WorldPosition position) => (position.Cell - Anchor).ToMeters() + position.Local;
    public WorldPosition ToWorld(Vector3d local) => new WorldPosition(Anchor, local).Normalized();
    public override string ToString() => $"group {Id} ({MemberCount} members, anchor {Anchor})";
}
