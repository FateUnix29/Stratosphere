using System.Numerics;
using System.Text.RegularExpressions;
using Stratosphere.Core.ECS;
using Stratosphere.Core.Maths;
using Stratosphere.Core.Spatial;

namespace Stratosphere.Physics;

public sealed class GroupManager : IDisposable
{
    public sealed class Proxy
    {
        public EntityUid Id;
        public BodyKind Kind;
        public WorldBox Bounds;
        public Vector3 Velocity;
        public WorldBox Reach;
        public WorldBox Keep;
        public PhysicsGroup? Group;
        public bool Dynamic => Kind == BodyKind.Dynamic;
    }

    private readonly IWorldProvider _worlds;
    private readonly Dictionary<EntityUid, Proxy> _proxies = new();
    private readonly SpacialIndex<EntityUid> _reach = new();
    private readonly SpacialIndex<EntityUid> _keep = new();
    private readonly SpacialIndex<EntityUid> _environment = new();
    private readonly List<PhysicsGroup> _groups = new();
    private readonly List<PhysicsGroup> _retired = new();
    private readonly List<GroupEvent> _events = new();
    private int _nextGroupId = 1;
    private bool _disposed;

    public GroupSettings Settings { get; }

    public GroupManager(IWorldProvider worlds, GroupSettings? settings = null) { _worlds = worlds; Settings = settings ?? new GroupSettings(); }

    public IReadOnlyList<PhysicsGroup> Groups => _groups;
    public PhysicsGroup? GroupOf(EntityUid proxy) => _proxies.TryGetValue(proxy, out var p) ? p.Group : null;

    public void SetProxy(EntityUid id, BodyKind kind, in WorldBox bounds, Vector3 velocity)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!id.IsValid()) throw new ArgumentException("Cannot track an invalid entity!");
        if (!float.IsFinite(velocity.X) || !float.IsFinite(velocity.Y) || !float.IsFinite(velocity.Z)) throw new ArgumentException($"A velocity cannot be {velocity}!", nameof(velocity));

        if (!_proxies.TryGetValue(id, out var proxy)) _proxies.Add(id, proxy = new Proxy { Id = id, Kind = kind });
        else if (proxy.Kind != kind) { Detach(proxy); proxy.Kind = kind; }

        proxy.Bounds = bounds with { Center = bounds.Center.Normalized() };
        proxy.Velocity = velocity;

        var look = Settings.LookaheadSeconds;
        var travel = new Vector3d(Math.Abs(velocity.X) * look, Math.Abs(velocity.Y) * look, Math.Abs(velocity.Z) * look);

        if (proxy.Dynamic)
        {
            var margin = new Vector3d(Settings.Margin, Settings.Margin, Settings.Margin);
            proxy.Reach = proxy.Bounds.Expanded(margin + travel);
            proxy.Keep = proxy.Bounds.Expanded((margin + travel) * Settings.KeepFactor);
            _reach.Set(id, proxy.Reach);
            _keep.Set(id, proxy.Keep);
        }
        else { _environment.Set(id, proxy.Bounds.Expanded(travel)); }
    }

    public void RemoveProxy(EntityUid id)
    {
        if (!_proxies.Remove(id, out var proxy)) return;
        Detach(proxy);
    }

    private void Detach(Proxy proxy)
    {
        if (proxy.Group != null) Leave(proxy);
        _reach.Remove(proxy.Id);
        _keep.Remove(proxy.Id);
        _environment.Remove(proxy.Id);
    }

    public void DrainEvents(List<GroupEvent> into)
    {
        into.AddRange(_events);
        _events.Clear();
    }

    public void Update(float deltaTime)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var group in _retired) _worlds.Release(group.World);
        _retired.Clear();

        var dynamics = _proxies.Values.Where(p => p.Dynamic).OrderBy(p => p.Id).ToList();
        if (dynamics.Count > 0)
        {
            var near = Components(dynamics, _reach, p => p.Reach);
            var together = Components(dynamics, _keep, p => p.Keep);
            Merge(dynamics, near);
            Split(together, deltaTime);
        }

        RetireEmpty();
        Anchor();
        UpdateEnvironment();
    }

    private int[] Components(List<Proxy> dynamics, SpacialIndex<EntityUid> index, Func<Proxy, WorldBox> box)
    {
        var position = new Dictionary<EntityUid, int>(dynamics.Count);
        for (int i = 0; i < dynamics.Count; i++) position.Add(dynamics[i].Id, i);

        var parent = new int[dynamics.Count];
        for (int i = 0; i < parent.Length; i++) parent[i] = i;

        int Find(int x)
        {
            while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; }
            return x;
        }

        var found = new List<EntityUid>();
        for (int i = 0; i < dynamics.Count; i++)
        {
            found.Clear();
            index.Query(box(dynamics[i]), found);
            foreach (var other in found)
            {
                int a = Find(i), b = Find(position[other]);
                if (a!=b) parent[Math.Max(a,b)] = Math.Min(a,b);
            }
        }

        for (int i = 0; i < parent.Length; i++) parent[i] = Find(i);
        return parent;
    }

    private void Merge(List<Proxy> dynamics, int[] component)
    {
        var members = new Dictionary<int, List<Proxy>>();
        var order = new List<int>();
        for (int i = 0; i < dynamics.Count; i++)
        {
            if (!members.TryGetValue(component[i], out var list)) { members.Add(component[i], list = new List<Proxy>()); order.Add(component[i]); }
            list.Add(dynamics[i]);
        }

        foreach (var root in order)
        {
            var list = members[root];
            PhysicsGroup? winner = null;
            foreach (var proxy in list)
            {
                var g = proxy.Group;
                if (g == null || g == winner) continue;
                if (winner == null || g.MemberCount > winner.MemberCount || (g.MemberCount == winner.MemberCount && g.Id < winner.Id)) winner = g;
            }
            winner ??= CreateGroup();
            foreach (var proxy in list)
            {
                if (proxy.Group == winner) continue;
                if (proxy.Group != null) Leave(proxy);
                Join(proxy, winner);
            }
        }
    }

    private void Split(int[] together, double deltaTime)
    {
        var indexOf = new Dictionary<EntityUid, int>();
        int n = 0;
        foreach (var p in _proxies.Values.Where(p => p.Dynamic).OrderBy(p => p.Id)) indexOf[p.Id] = n++;

        foreach (var group in _groups.ToArray())
        {
            if (group.MemberCount < 2) { group.Splitting = false; continue; }

            var parts = new SortedDictionary<int, List<Proxy>>();
            foreach (var id in group.MembersSet.OrderBy(id => id))
            {
                int part = together[indexOf[id]];
                if (!parts.TryGetValue(part, out var list)) parts.Add(part, list = new List<Proxy>());
                list.Add(_proxies[id]);
            }

            if (parts.Count < 2) { group.Splitting = false; continue; }

            if (!group.Splitting) { group.Splitting = true; group.SplitTimer = 0; }
            group.SplitTimer += deltaTime;
            if (group.SplitTimer < Settings.SplitDelaySeconds) continue;

            var keeper = parts.Values.OrderByDescending(l => l.Count).ThenBy(l => l[0].Id).First();
            group.Splitting = false;
            foreach (var part in parts.Values.OrderBy(l => l[0].Id))
            {
                if (part == keeper) continue;
                var fresh = CreateGroup();
                foreach (var proxy in part) { Leave(proxy); Join(proxy, fresh); }
            }
        }
    }

    private PhysicsGroup CreateGroup()
    {
        var group = new PhysicsGroup(_nextGroupId++, _worlds.Acquire());
        _groups.Add(group);
        _events.Add(new GroupEvent(GroupEventKind.GroupCreated, group));
        return group;
    }

    private void Join(Proxy proxy, PhysicsGroup group)
    {
        group.MembersSet.Add(proxy.Id);
        proxy.Group = group;
        _events.Add(new GroupEvent(GroupEventKind.MemberJoined, group, proxy.Id));
    }

    private void Leave(Proxy proxy)
    {
        var group = proxy.Group!;
        group.MembersSet.Remove(proxy.Id);
        proxy.Group = null;
        _events.Add(new GroupEvent(GroupEventKind.MemberLeft, group, proxy.Id));
    }

    private void RetireEmpty()
    {
        for (int i = 0; i < _groups.Count; i++)
        {
            var group = _groups[i];
            if (group.MemberCount > 0) continue;

            foreach (var id in group.EnvironmentSet.OrderBy(id => id)) _events.Add(new GroupEvent(GroupEventKind.EnvironmentLeft, group, id));
            group.EnvironmentSet.Clear();
            group.Released = true;
            _events.Add(new GroupEvent(GroupEventKind.GroupReleased, group));
            _retired.Add(group);
            _groups.RemoveAt(i--);
        }
    }

    private void Anchor()
    {
        foreach (var group in _groups)
        {
            var centroid = Centroid(group);
            var cell = centroid.Cell;

            if (!group.HasAnchor)
            {
                group.Anchor = cell;
                group.HasAnchor = true;
            }
            else if ((centroid - new WorldPosition(group.Anchor, Vector3d.Zero)).Magnitude > Settings.MaxDriftMeters)
            {
                var old = group.Anchor;
                group.Anchor = cell;
                _events.Add(new GroupEvent(GroupEventKind.Reanchored, group, default, old));
            }
        }
    }

    private WorldPosition Centroid(PhysicsGroup group)
    {
        WorldPosition? first = null;
        Vector3d sum = Vector3d.Zero;
        int count = 0;
        foreach (var id in group.MembersSet.OrderBy(id => id))
        {
            var p = _proxies[id].Bounds.Center;
            first ??= p;
            sum += p - first.Value;
            count++;
        }

        return (first!.Value + sum / count).Normalized();
    }

    private void UpdateEnvironment()
    {
        var hits = new List<EntityUid>();
        foreach (var group in _groups)
        {
            var needed = new HashSet<EntityUid>();
            var stillNear = new HashSet<EntityUid>();

            foreach (var id in group.MembersSet)
            {
                var member = _proxies[id];
                hits.Clear(); _environment.Query(member.Reach, hits); needed.UnionWith(hits);
                hits.Clear(); _environment.Query(member.Keep, hits); stillNear.UnionWith(hits);
            }

            var next = new HashSet<EntityUid>(needed);
            foreach (var id in group.EnvironmentSet) if (stillNear.Contains(id)) next.Add(id);

            foreach (var id in group.EnvironmentSet.Where(id => !next.Contains(id)).OrderBy(id => id)) _events.Add(new GroupEvent(GroupEventKind.EnvironmentLeft, group, id));
            foreach (var id in next.Where(id => !group.EnvironmentSet.Contains(id)).OrderBy(id => id)) _events.Add(new GroupEvent(GroupEventKind.EnvironmentEntered, group, id));

            group.EnvironmentSet.Clear();
            group.EnvironmentSet.UnionWith(next);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var group in _retired) _worlds.Release(group.World);
        foreach (var group in _groups) _worlds.Release(group.World);
        _retired.Clear();
        _groups.Clear();
    }
}
