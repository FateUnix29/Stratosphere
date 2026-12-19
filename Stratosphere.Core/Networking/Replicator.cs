using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.Networking;

public sealed class Replicator
{
    public const long DefaultLocalIdStart = 1L << 62;
    private readonly World _world;

    public NetworkRegistry Registry { get; }
    public bool IsClient { get; }

    public GameTick AppliedTick { get; private set; }

    public Replicator(World world, bool isClient = false)
    {
        _world = world;
        IsClient = isClient;
        Registry = new NetworkRegistry(world.Prototypes.ComponentFactory);
        if (isClient) world.ReserveLocalIds(DefaultLocalIdStart);
        else world.TrackChanges(Registry.IsNetworked);
    }

    public bool IsReplicated(EntityUid uid) => uid.IsValid() && (_world.LocalIdStart == 0 || uid.Id < _world.LocalIdStart);

    public WorldState CreateState(GameTick from)
    {
        if (IsClient) throw new InvalidOperationException("Attempted to create a state as a client.");

        var history = _world.History!;
        var full = from == GameTick.Zero || from < history.Horizon;
        var state = new WorldState { RegistryHash = Registry.Hash, From = full ? GameTick.Zero : from, To = _world.CurTick, Full = full };
        var byEntity = new SortedDictionary<EntityUid,EntityState>();
        EntityState Of(EntityUid uid)
        {
            if (!byEntity.TryGetValue(uid, out var entity)) byEntity.Add(uid, entity = new EntityState { Uid = uid });
            return entity;
        }

        var writer = new NetWriter();
        foreach (var entry in Registry.Entries)
            foreach (var (owner, component) in _world.AllOfType(entry.Type))
            {
                if (!full && component.LastModifiedTick < from) continue;
                writer.Clear();
                Registry.Write(entry, writer, component, _world);
                Of(owner).Changed.Add(new ComponentState(entry.Id,writer.ToArray()));
            }

        if (!full)
        {
            foreach (var (tick,uid,type) in history.Removed)
            {
                if (tick<from || !_world.Exists(uid) || _world.TryGetBoxed(uid, type, out _)) continue;
                if (Registry.TryGetId(type, out var id)) Of(uid).Removed.Add(id);
            }

            foreach (var (tick,uid) in history.Deleted)
                if (tick>=from && !_world.Exists(uid)) state.Deleted.Add(uid);
        }

        state.Entities.AddRange(byEntity.Values);
        return state;
    }

    public void Apply(WorldState state)
    {
        if (!IsClient) throw new InvalidOperationException("Attempted to apply a state as a server.");
        if (state.RegistryHash != Registry.Hash)
            throw new NetDecodeException($"Hash mismatch... This state was made for a different set of networked components. Server hash is {state.RegistryHash:X}, but ours is {Registry.Hash:X}. Is the server a fork that obviously won't be compatible with a standard client?");

        foreach (var uid in state.Deleted)
            _world.Destroy(uid);

        foreach (var entity in state.Entities)
            _world.CreateEntityWithUid(entity.Uid);

        var applied = new List<(EntityUid Uid, IComponent Component)>();
        foreach (var entity in state.Entities)
        {
            foreach (var id in entity.Removed)
                if (Registry.Find(id) is { } removed) _world.RemoveBoxed(entity.Uid, removed.Type);
            var created = new List<IComponent>();
            foreach (var change in entity.Changed)
            {
                var entry = Registry.Find(change.Id) ?? throw new NetDecodeException($"The state has a component, {change.Id}, which the client doesn't know...? This should've been caught earlier. Investigate.");
                var existing = _world.TryGetBoxed(entity.Uid, entry.Type, out var found);
                var component = existing ? found! : (IComponent)Activator.CreateInstance(entry.Type)!;
                try
                {
                    var reader = new NetReader(change.Data);
                    Registry.Read(entry, reader, component, _world);
                    if (!reader.AtEnd) throw new NetDecodeException($"{reader.Remaining} bytes left over.");
                }
                catch (Exception e) when (e is NetDecodeException or InvalidCastException or OverflowException or ArgumentException)
                { throw new NetDecodeException($"Could not read '{entry.Name}' for {entity.Uid}: {e.Message}", e); }

                component.LastModifiedTick = _world.CurTick;
                if (!existing) created.Add(component);
                applied.Add((entity.Uid, component));
            }

            if (created.Count > 0) _world.AddBatch(entity.Uid, created);
        }

        if (state.Full)
        {
            var keep = state.Entities.Select(e => e.Uid).ToHashSet();
            var stale = new HashSet<EntityUid>();
            foreach (var entry in Registry.Entries)
                foreach (var (owner, _) in _world.AllOfType(entry.Type))
                    if (IsReplicated(owner) && !keep.Contains(owner)) stale.Add(owner);
            foreach (var uid in stale) _world.Destroy(uid);
        }

        foreach (var (uid,component) in applied)
            if (_world.Exists(uid) && !component.Deleted) _world.RaiseLifecycle<ComponentStateApplied>(uid,component);

        AppliedTick = state.To;
    }
}
