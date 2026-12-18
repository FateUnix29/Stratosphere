using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.RegularExpressions;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.ECS.Systems;
using Stratosphere.Core.Logging;

namespace Stratosphere.Core.ECS;

public sealed partial class World
{
    private readonly PrototypeManager _prototypes;
    private readonly HashSet<EntityUid> _alive = new();
    private readonly Dictionary<Type, IComponentStore> _stores = new();
    private readonly List<EntityUid> _queuedForDestruction = new();

	/* Ran in order of addition */
	private readonly List<EntitySystem> _systems = new();
    private readonly Dictionary<Type, EntitySystem> _systemsByType = new();
    private int _initializedSystems;
    private int _injectedSystems;

    private readonly EventBus _events;

    private long _nextId = 1;

    /// <summary> Where entites on this side start counting on a client, in order to stay clear of the server's numbers. Zero, if not a client. </summary>
    public long LocalIdStart { get; private set; }

    /// <summary> Everything networking needs to know what was removed since, if anything has asked. </summary>
    internal ChangeHistory? History { get; private set; }
    public GameTick CurTick { get; private set; } = GameTick.Zero;

    public int EntityCount => _alive.Count;

    public PrototypeManager Prototypes => _prototypes;

    public LogManager Logs { get; }
    private readonly Sawmill _log;

    public World(PrototypeManager prototypes, LogManager? logs = null)
    {
    	_prototypes = prototypes;
    	_events = new EventBus(this);
        Logs = logs ?? new LogManager();
        _log = Logs.GetSawmill("world");

        /* The engine's own systems (for now, just the transforms system) are always present, same as the engine's own components! */
        AddSystemsFromAssembly(typeof(World).Assembly);
	}

    /// <summary>
    /// Advances world by a single tick. Systems update, destruction happens, etc.
    /// </summary>
    public void Tick(float deltaTime)
    {
        InitializeSystems();

        try { Scheduler.Run(this, deltaTime, MaxParallelism); }
        catch { DiscardCommands(); throw; }

        FlushCommands();
		FlushQueuedDestructions();

        CurTick += 1;
    }

	/// <summary>Advancss world by one tick in which no time passes. Useful for turn-based games and the likes. */
	public void Tick() => Tick(0f);

    internal void RunSystemUpdate(EntitySystem system, float deltaTime)
    {
        try { system.Update(deltaTime); }
        catch (Exception e)
        {
            _log.Error(e, $"{system.GetType().Name} threw during tick {CurTick}!");
            throw;
        }
    }

	private void FlushQueuedDestructions()
	{
		if (_queuedForDestruction.Count == 0) return;

		/* Copy the list and clear it rather than just iterating jt directly, in case a destruction queues more destructions. */
		var batch = _queuedForDestruction.ToArray();
		_queuedForDestruction.Clear();

		foreach (EntityUid queued in batch) Destroy(queued);
	}
	

	public T AddSystem<T>(T system) where T : EntitySystem
	{
		if (!_systemsByType.TryAdd(system.GetType(), system))
			throw new InvalidOperationException($"A {system.GetType().Name} has already been added.");

		system.Attach(this);
		_systems.Add(system);
        _scheduler = null; /* must rebuild our scheduler plan now... */
        _log.Debug($"Added system {system.GetType().Name} (#{_systems.Count}).");
		return system;
	}

	public T GetSystem<T>() where T : EntitySystem
		=> _systemsByType.TryGetValue(typeof(T), out var system)
            ? (T) system
            : throw new InvalidOperationException($"No {typeof(T).Name} has been added.");

    /// <summary>
    /// Creates and adds every system in the given assembly marked with the RegisterSystem attribute,
    /// in an order that respects their UpdatesAfter attributes UpdatesBefore attributes.
    /// Systems with no specified ordering between them are simply sorted by name, in order to keep the order the same every run.
    /// Manually added systems remain unaffected by this.
    /// </summary>
    public void AddSystemsFromAssembly(Assembly assembly)
    {
        foreach (var type in SystemScanner.FindInOrder(assembly, _systemsByType.Keys))
            AddSystem((EntitySystem)Activator.CreateInstance(type)!);
    }

    /// <summary>
    /// Calls the initialization function of all systems that have (theoretically) not had Initialize called yet.
    /// </summary>
	public void InitializeSystems()
	{
		while (_initializedSystems < _systems.Count)
        {
            while (_injectedSystems < _systems.Count)
                SystemInjector.Inject(_systems[_injectedSystems++], ResolveDependency);

			var system = _systems[_initializedSystems++];
            _log.Debug($"Initializing {system.GetType().Name}...");
            system.Initialize();
        }
	}

    private (object? Value, string? Problem) ResolveDependency(Type type)
    {
        if (type == typeof(World)) return (this, null);
        if (type == typeof(PrototypeManager)) return (_prototypes, null);
        if (type == typeof(LogManager)) return (Logs, null);

        if (!typeof(EntitySystem).IsAssignableFrom(type))
            return (null, "that isn't something that can be provided. A dependency must be another EntitySystem, or the World, or its PrototypeManager or LogManager.");

        if (_systemsByType.TryGetValue(type, out var exact)) return (exact, null);

        var matches = _systems.Where(type.IsInstanceOfType).ToList();
        return matches.Count switch
        {
            1 => (matches[0], null),
            0 => (null, $"no {type.Name} has been added to this World. Was it left out of AddSystemsFromAssembly? Or, perhaps, marked without RegisterSystem?"),
            _ => (null, $"{matches.Count} systems are a {type.Name} ({string.Join(",", matches.Select(m => m.GetType().Name))}), so which one is meant is ambiguous. Ask for the exact type.")
        };
    }

	internal void SubscribeLocalEvent<TComp, TEvent>(ComponentEventHandler<TComp, TEvent> handler)
    	where TComp : class, IComponent
        where TEvent : struct, IEvent
        => _events.Subscribe(handler);

    internal void SubscribeLocalEvent<TEvent>(BroadcastEventHandler<TEvent> handler) where TEvent : struct, IEvent
        => _events.SubscribeBroadcast(handler);

	public void RaiseLocalEvent<TEvent>(EntityUid entity, ref TEvent args, bool broadcast = false) where TEvent : struct, IEvent
    {
        ForbidInParallel("Raising an event");
        _events.Raise(entity, ref args);
        if (broadcast) _events.RaiseBroadcast(ref args);
    }

	public void RaiseLocalEvent<TEvent>(EntityUid entity, TEvent args, bool broadcast = false) where TEvent : struct, IEvent
        => RaiseLocalEvent(entity, ref args, broadcast);

    public void RaiseLocalEvent<TEvent>(ref TEvent args) where TEvent : struct, IEvent
    {
        ForbidInParallel("Raising an event");
        _events.RaiseBroadcast(ref args);
    }

    public void RaiseLocalEvent<TEvent>(TEvent args) where TEvent : struct, IEvent => RaiseLocalEvent(ref args);


    /// <summary>
    /// Creates a new, blank entity.
    /// </summary>
    public EntityUid CreateEntity()
    {
        ForbidInParallel("Creating an entity");
        EntityUid uid = new EntityUid(_nextId++);
        _alive.Add(uid);
        return uid;
    }

    /// <summary> Create an entity with a specific uid, used for creating entities the server says now exist. Pretty much only useful for replication. </summary>
    internal bool CreateEntityWithUid(EntityUid uid)
    {
        ForbidInParallel("Creating an entity");
        if (!uid.IsValid()) throw new ArgumentException($"{uid} isn't a valid entity id.", nameof(uid));
        return _alive.Add(uid);
    }

    /// <summary>
    /// Makes entities on this side count up from <paramref name="start"/> from this point onward, in order to prevent collisions with the server's IDs.
    /// A client should set this up before anything else happens.
    /// </summary>
    public void ReserveLocalIds(long start)
    {
        if (_nextId > start && LocalIdStart == 0) throw new InvalidOperationException($"Entities up to {_nextId-1} were already made, which is past {start}.");
        LocalIdStart = start;
        _nextId = Math.Max(_nextId, start);
    }

    /// <summary> Every alive entity. Not for per-frame use. </summary>
    public IReadOnlyCollection<EntityUid> AllEntities => _alive;

    /// <summary> Marks a component as modified this tick, so replication picks it up. Use after writing to networked components' fields. </summary>
    public void Dirty(IComponent component) => component.LastModifiedTick = CurTick;

    internal void TrackChanges(Func<Type, bool> isNetworked) => History ??= new ChangeHistory(isNetworked) { Horizon = CurTick };
    public void PruneHistory(GameTick before) => History?.Prune(before);
    internal bool TryGetBoxed(EntityUid entity, Type type, [NotNullWhen(true)] out IComponent? component)
    {
        if (_stores.TryGetValue(type, out var store)) return store.TryGetBoxed(entity, out component);
        component = null; return false;
    }

    /// <summary> Everything of this type, as well as its owner. </summary>
    internal IEnumerable<(EntityUid Owner, IComponent Component)> AllOfType(Type type)
    {
        if (!_stores.TryGetValue(type, out var store)) yield break;
        for (int i = 0; i < store.Count; i++)
            if (store.TryGetBoxed(store.OwnerAt(i), out var component))
                yield return (store.OwnerAt(i), component);
    }

    /// <summary> Adds several components made outside of the world in one single chunk, so all of them are there before they hear the others starting. </summary>
    internal void AddBatch(EntityUid entity, IReadOnlyList<IComponent> components)
    {
        ForbidInParallel("Adding components");
        RequireExists(entity);
        foreach (var component in components) AddRaw(entity, component);
        foreach (var component in components) component.LifeStatus = ComponentLifeStatus.Started;
        foreach (var component in components) RaiseLifecycle<ComponentStartup>(entity, component);
    }

    /// <summary>
    /// Create a basic entity with the initial components you'd get from a blank prototype.
    /// </summary>
    public EntityUid CreateBasic()
    {
        ForbidInParallel("Creating an entity (empty/basic)");
        EntityUid uid = CreateEntity();
        List<IComponent> added = new();
        MetadataComponent meta = new();
        TransformComponent transform = new();
        AddRaw(uid,meta); added.Add(meta);
        AddRaw(uid,transform); added.Add(transform);
        foreach (var component in added) component.LifeStatus = ComponentLifeStatus.Started;
        foreach (var component in added) RaiseLifecycle<ComponentStartup>(uid,component);
        return uid;
    }

    /// <summary>
    /// True if this ID refers to an alive/existing entity.
    /// </summary>
    public bool Exists(EntityUid entity) => _alive.Contains(entity);

    /// <summary>
    /// Creates an entity from a prototype, thus giving it the prototype's components.
    /// </summary>
    public EntityUid Spawn(string prototypeId)
    {
        ForbidInParallel("Spawning an entity");
        var prototype = _prototypes.Index(prototypeId);
        if (prototype.Abstract) throw new InvalidOperationException($"Prototype '{prototypeId}' is abstract and can't be spawned.");

        /* Parents, eventually, should go here. */

        var uid = CreateEntity();
        try
        {
            var added = new List<IComponent>();
            foreach (var entry in prototype.Components.Values)
            {
                var copy = entry.Component.Clone();
                AddRaw(uid, copy);
                added.Add(copy);
            }

            /* Every entity has Metadata. If the prototype listed it's own for some reason, use that. */
            if (!TryGet<MetadataComponent>(uid, out var meta))
            {
                meta = new MetadataComponent();
                AddRaw(uid, meta);
                added.Add(meta);
            }
            meta._entityPrototype = prototype;

            /* Every entity also has a Transform, so that every entity has a place in the World, even if that's... Nowhere in particular. */
            if (!Has<TransformComponent>(uid))
            {
                var transform = new TransformComponent();
                AddRaw(uid, transform);
                added.Add(transform);
            }

            /* Only now, with everyone safely added, do we start them. */
            foreach (var component in added)
                component.LifeStatus = ComponentLifeStatus.Started;
            foreach (var component in added)
                RaiseLifecycle<ComponentStartup>(uid, component);
        }
        catch
        {
            Destroy(uid);
            throw;
        }

        return uid;
    }

    /// <summary>
    /// Gets all components from an entity.
    /// </summary>
    public IEnumerable<IComponent> GetComponents(EntityUid entity)
    {
        foreach (var store in _stores.Values)
            if (store.TryGetBoxed(entity, out var component))
                yield return component;
    }

    /// <summary>
    /// Removes an entity and all of its components.
    /// Destroying a nonexistent entity is a no-op.
    /// </summary>
    public void Destroy(EntityUid entity)
    {
        ForbidInParallel("Destroying an entity");
        if (!_alive.Remove(entity)) return;

        if (History != null)
            foreach (var component in GetComponents(entity))
                if (History.IsNetworked(component.GetType())) { History.Deleted.Add((CurTick,entity)); break; }

        List<IComponent>? stopping = null;
        foreach (var component in GetComponents(entity))
        {
            if (!component.Active) continue;
            (stopping ??= new()).Add(component);
        }

        if (stopping != null)
        {
            foreach (var component in stopping)
            {
                component.LifeStatus = ComponentLifeStatus.Stopping;
                RaiseLifecycle<ComponentShutdown>(entity, component);
            }
        }

        /* Handlers can do damn near anything, so we need to look at the stores fresh. */
        foreach (var store in _stores.Values)
        { if (store.Remove(entity, out var removed)) removed.LifeStatus = ComponentLifeStatus.Deleted; }
    }

    /// <summary>
    /// Destroy this entity at the end of the tick. Recommended over Destroy in environments with queries.
    /// </summary>
    public void QueueDestroy(EntityUid entity)
    {
        ForbidInParallel("QueueDestroy");
        _queuedForDestruction.Add(entity);
    }

    /// <summary>
    /// Attempts to read from the MetadataComponent of an entity to return a display name.
    /// Empty string if it has none (somehow, what the fuck).
    /// </summary>
    public string NameOf(EntityUid entity) => TryGet<MetadataComponent>(entity, out var meta) ? meta.EntityName : string.Empty;

    /// <summary>
    /// Adds a component to an entity. The entity cannot have more than one component of a certain type.
    /// </summary>
    public T Add<T>(EntityUid entity, T component) where T : class, IComponent
    {
        ForbidInParallel("Adding a component");
        RequireExists(entity);
        GetOrCreateStore<T>().Add(entity, component);
        component.CreationTick = CurTick;
        component.LastModifiedTick = CurTick;
        component.LifeStatus = ComponentLifeStatus.Started;
        RaiseLifecycle<ComponentStartup>(entity, component);
        return component;
    }

    /// <summary>
    /// Adds a new, default-constructed component to an entity.
    /// </summary>
    public T Add<T>(EntityUid entity) where T : class, IComponent, new() => Add(entity, new T());

    /// <summary> Returns whether the provided entity has this specific component. </summary>
    public bool Has<T>(EntityUid entity) where T : class, IComponent
    {
        CheckAccess(typeof(T));
        return _stores.TryGetValue(typeof(T), out var store) && ((ComponentStore<T>)store).Has(entity);
    }

    /// <summary>
    /// Attempts to retrieve a component of a certain type from an entity.
    /// </summary>
    public bool TryGet<T>(EntityUid entity, [NotNullWhen(true)] out T? component) where T : class, IComponent
    {
        CheckAccess(typeof(T));
        if (_stores.TryGetValue(typeof(T), out var store))
            return ((ComponentStore<T>)store).TryGet(entity, out component);

        component = null;
        return false;
    }

    /// <summary>
    /// Gets an entity's component, throwing if said entity does not have said component.
    /// </summary>
    public T Get<T>(EntityUid entity) where T : class, IComponent
        => TryGet<T>(entity, out var component) ? component : throw new InvalidOperationException($"Entity {entity} has no {typeof(T).Name} member.");

    /// <summary>
    /// Removes a component of a specified type from an entity.
    /// </summary>
    public bool Remove<T>(EntityUid entity) where T : class, IComponent => RemoveBoxed(entity, typeof(T));

    /// <summary>
    /// Removes a component whose type is only known at runtime.
    /// </summary>
    internal bool RemoveBoxed(EntityUid entity, Type type)
    {
        ForbidInParallel("Removing a component");
        if (!_stores.TryGetValue(type, out var store) || !store.TryGetBoxed(entity, out var component)) return false;

        if (component.Active)
        {
            component.LifeStatus = ComponentLifeStatus.Stopping;
            RaiseLifecycle<ComponentShutdown>(entity, component);
        }

        if (!store.Remove(entity, out var removed)) return false;
        removed.LifeStatus = ComponentLifeStatus.Deleted;
        if (History != null && History.IsNetworked(type)) History.Removed.Add((CurTick, entity, type));
        return true;
    }

    /// <summary>
    /// Adds a component whose type is only known at runtime.
    /// </summary>
    internal void AddBoxed(EntityUid entity, IComponent component)
    {
        ForbidInParallel("Adding a component");
        RequireExists(entity);
        AddRaw(entity, component);
        component.LifeStatus = ComponentLifeStatus.Started;
        RaiseLifecycle<ComponentStartup>(entity, component);
    }


    public EntityPrototype? PrototypeOf(EntityUid entity)
    {
        RequireExists(entity);
        if (TryGet<MetadataComponent>(entity, out var meta))
            return meta._entityPrototype;
        return null;
    }

    /// <summary> The store holding every T, or null if one was never there. </summary>
    internal ComponentStore<T>? FindStore<T>() where T : class, IComponent
        => _stores.TryGetValue(typeof(T), out var store) ? (ComponentStore<T>)store : null;

    /// <summary> Every entity with the given component. See <see cref="ComponentQuery{T1}"/> for more information. </summary>
    public ComponentQuery<T1> Query<T1>() where T1 : class, IComponent
    {
        CheckAccess(typeof(T1));
        return new ComponentQuery<T1>(this, FindStore<T1>());
    }
    /// <summary> Every entity with the given components. See <see cref="ComponentQuery{T1,T2}"/> (up to <see cref="ComponentQuery{T1,T2,T3,T4}"/>) for more information. </summary>
    public ComponentQuery<T1,T2> Query<T1,T2>()
        where T1 : class, IComponent
        where T2 : class, IComponent
    {
        CheckAccess(typeof(T1));
        CheckAccess(typeof(T2));
        return new ComponentQuery<T1, T2>(this, FindStore<T1>(), FindStore<T2>());
    }
    /// <inheritdoc cref="Query{T1,T2}"/>
    public ComponentQuery<T1,T2,T3> Query<T1,T2,T3>()
        where T1 : class, IComponent
        where T2 : class, IComponent
        where T3 : class, IComponent
    {
        CheckAccess(typeof(T1));
        CheckAccess(typeof(T2));
        CheckAccess(typeof(T3));
        return new ComponentQuery<T1,T2,T3>(this, FindStore<T1>(), FindStore<T2>(), FindStore<T3>());
    }
    /// <inheritdoc cref="Query{T1,T2}"/>
    public ComponentQuery<T1,T2,T3,T4> Query<T1,T2,T3,T4>()
        where T1 : class, IComponent
        where T2 : class, IComponent
        where T3 : class, IComponent
        where T4 : class, IComponent
    {
        CheckAccess(typeof(T1));
        CheckAccess(typeof(T2));
        CheckAccess(typeof(T3));
        CheckAccess(typeof(T4));
        return new ComponentQuery<T1,T2,T3,T4>(this, FindStore<T1>(), FindStore<T2>(), FindStore<T3>(), FindStore<T4>());
    }



    internal void RaiseLifecycle<TEvent>(EntityUid entity, IComponent component) where TEvent : struct, IEvent
    {
        var args = default(TEvent);
        _events.RaiseForComponent(entity, component.GetType(), ref args);
    }

    private void RequireExists(EntityUid entity)
    { if (!Exists(entity)) throw new InvalidOperationException($"Entity {entity} does not exist."); }

    private ComponentStore<T> GetOrCreateStore<T>() where T : class, IComponent
    {
        if (_stores.TryGetValue(typeof(T), out var store)) return (ComponentStore<T>)store;

        var created = new ComponentStore<T>();
        _stores.Add(typeof(T), created);
        return created;
    }

    private void AddRaw(EntityUid entity, IComponent component)
    {
        var type = component.GetType();

        if (!_stores.TryGetValue(type, out var store))
        {
            store = (IComponentStore)Activator.CreateInstance(typeof(ComponentStore<>).MakeGenericType(type))!;
            _stores.Add(type, store);
        }

        store.AddBoxed(entity, component);
        component.CreationTick = CurTick;
        component.LastModifiedTick = CurTick;
        component.LifeStatus = ComponentLifeStatus.Added;
    }
}


/// <summary> What vanished and what time it did. Kept only while something wants to send changes since a tick that passed. </summary>
internal sealed class ChangeHistory
{
    public readonly Func<Type, bool> IsNetworked;
    public readonly List<(GameTick Tick, EntityUid Entity)> Deleted = new();
    public readonly List<(GameTick Tick, EntityUid Entity, Type Component)> Removed = new();

    /// <summary> Changes since a tick before this one are incomplete. </summary>
    public GameTick Horizon { get; internal set; }

    public ChangeHistory(Func<Type, bool> isNetworked) { IsNetworked = isNetworked; }

    public void Prune(GameTick before)
    {
        Deleted.RemoveAll(d => d.Tick < before);
        Removed.RemoveAll(r => r.Tick < before);
        if (before > Horizon) Horizon = before;
    }
}
