using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.Logging;

namespace Stratosphere.Core.ECS.Systems;

public abstract partial class EntitySystem : IEntitySystem
{
	protected World World { get; private set; } = null!;
	internal void Attach(World world) => World = world;

	private Sawmill? _log;

	internal bool IsParallel { get; set; }
	internal CommandBuffer CommandsBuffer { get; } = new();

	/// <summary>
	/// Changes to the world, such as spawning, destroying, adding and removing components, and raising events, to be made later, at the next sync point.
	/// Required in parallel systems, and fine to use anywhere.
	/// See <see cref="CommandBuffer"/>.
	/// </summary>
	protected CommandBuffer Commands => CommandsBuffer;

	/// <summary>
	/// Every entity that has these components, together as a pair. Loop over, add <c>.With&lt;T&gt;()</c> and <c>.Without&lt;T&gt;()</c> to narrow your search down.
	/// See <see cref="ComponentQuery{T1}"/>.
	/// </summary>
	protected ComponentQuery<T1> Query<T1>()
		where T1 : class, IComponent
		=> World.Query<T1>();

	protected ComponentQuery<T1, T2> Query<T1, T2>()
		where T1 : class, IComponent
		where T2 : class, IComponent
		=> World.Query<T1, T2>();

	protected ComponentQuery<T1, T2, T3> Query<T1, T2, T3>()
		where T1 : class, IComponent
		where T2 : class, IComponent
		where T3 : class, IComponent
		=> World.Query<T1, T2, T3>();

	protected ComponentQuery<T1, T2, T3, T4> Query<T1, T2, T3, T4>()
		where T1 : class, IComponent
		where T2 : class, IComponent
		where T3 : class, IComponent
		where T4 : class, IComponent
		=> World.Query<T1, T2, T3, T4>();

	/// <summary>
	/// Runs <paramref name="body"/> for every entity the query matches, spread across all the threads. Only touch the specific entity you're given.
	/// Whatever the body does to the World must go through the CommandBuffer due to the parallelism.
	/// </summary>
	protected void ParallelForEach<T1>(ComponentQuery<T1> query, Action<Entity<T1>> body, int chunkSize = 64)
		where T1 : class, IComponent
		=> query.RunParallel(chunkSize, null, (entity, _) => body(entity));

	/// <inheritdoc cref="ParallelForEach{T1}(ComponentQuery{T1}, Action{Entity{T1}}, int)"/>
	protected void ParallelForEach<T1>(ComponentQuery<T1> query, Action<Entity<T1>, CommandBuffer> body, int chunkSize = 64)
		where T1 : class, IComponent
		=> query.RunParallel(chunkSize, Commands, (entity, commands) => body(entity, commands!));

	protected void ParallelForEach<T1, T2>(ComponentQuery<T1, T2> query, Action<Entity<T1, T2>> body, int chunkSize = 64)
		where T1 : class, IComponent
		where T2 : class, IComponent
		=> query.RunParallel(chunkSize, null, (entity, _) => body(entity));

	/// <inheritdoc cref="ParallelForEach{T1}(ComponentQuery{T1}, Action{Entity{T1}}, int)"/>
	protected void ParallelForEach<T1, T2>(ComponentQuery<T1, T2> query, Action<Entity<T1, T2>, CommandBuffer> body, int chunkSize = 64)
		where T1 : class, IComponent
		where T2 : class, IComponent
		=> query.RunParallel(chunkSize, Commands, (entity, commands) => body(entity, commands!));

	protected void ParallelForEach<T1, T2, T3>(ComponentQuery<T1, T2, T3> query, Action<Entity<T1, T2, T3>> body, int chunkSize = 64)
		where T1 : class, IComponent
		where T2 : class, IComponent
		where T3 : class, IComponent
		=> query.RunParallel(chunkSize, null, (entity, _) => body(entity));

	/// <inheritdoc cref="ParallelForEach{T1}(ComponentQuery{T1}, Action{Entity{T1}}, int)"/>
	protected void ParallelForEach<T1, T2, T3>(ComponentQuery<T1, T2, T3> query, Action<Entity<T1, T2, T3>, CommandBuffer> body, int chunkSize = 64)
		where T1 : class, IComponent
		where T2 : class, IComponent
		where T3 : class, IComponent
		=> query.RunParallel(chunkSize, Commands, (entity, commands) => body(entity, commands!));

	protected void ParallelForEach<T1, T2, T3, T4>(ComponentQuery<T1, T2, T3, T4> query, Action<Entity<T1, T2, T3, T4>> body, int chunkSize = 64)
 		where T1 : class, IComponent
 		where T2 : class, IComponent
		where T3 : class, IComponent
		where T4 : class, IComponent
		=> query.RunParallel(chunkSize, null, (entity, _) => body(entity));

	/// <inheritdoc cref="ParallelForEach{T1}(ComponentQuery{T1}, Action{Entity{T1}}, int)"/>
	protected void ParallelForEach<T1, T2, T3, T4>(ComponentQuery<T1, T2, T3, T4> query, Action<Entity<T1, T2, T3, T4>, CommandBuffer> body, int chunkSize = 64)
 		where T1 : class, IComponent
 		where T2 : class, IComponent
		where T3 : class, IComponent
		where T4 : class, IComponent
		=> query.RunParallel(chunkSize, Commands, (entity, commands) => body(entity, commands!));

	protected Sawmill Log => _log ??= World.Logs.GetSawmill(GetType().Name);

    public virtual void Initialize() {}
    public virtual void Update(float deltaTime) {}

	/// <summary> Marks a networked component as having changed, allowing for replication of the new state. Call after writing to its fields. </summary>
	protected void Dirty(IComponent component) => World.Dirty(component);

    protected void SubscribeLocalEvent<TComp, TEvent>(ComponentEventHandler<TComp, TEvent> handler)
    	where TComp :  class,  IComponent
    	where TEvent : struct, IEvent
    	=> World.SubscribeLocalEvent(handler);

	protected void SubscribeLocalEvent<TEvent>(BroadcastEventHandler<TEvent> handler) where TEvent : struct, IEvent
		=> World.SubscribeLocalEvent(handler);

    protected void RaiseLocalEvent<TEvent>(EntityUid entity, ref TEvent args, bool broadcast = false) where TEvent : struct, IEvent
    	=> World.RaiseLocalEvent(entity, ref args, broadcast);

	protected void RaiseLocalEvent<TEvent>(EntityUid entity, TEvent args, bool broadcast = false) where TEvent : struct, IEvent
		=> World.RaiseLocalEvent(entity, args, broadcast);

	protected void RaiseLocalEvent<TEvent>(ref TEvent args) where TEvent : struct, IEvent
		=> World.RaiseLocalEvent(ref args);
	protected void RaiseLocalEvent<TEvent>(TEvent args) where TEvent : struct, IEvent
		=> World.RaiseLocalEvent(args);
}
