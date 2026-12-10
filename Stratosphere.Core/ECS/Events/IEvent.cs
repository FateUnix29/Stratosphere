using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.ECS.Events;

/// <summary>
/// Events are a system that allow for things to be processed as they happen instead of being checked for by constantly querying.
/// Define one as a struct implementing this interface.
/// </summary>
public interface IEvent { }

/// <summary>
/// Handles an event aimed at an entity with a TComp. The entity and component arrive together due to Entity<T>.
/// <c>args</c> is by reference, meaning it is, at least to some extent, mutable. The changes will be seen by whatever raised the event and the handlers after, which is the important part.
/// </summary>
public delegate void ComponentEventHandler<TComp, TEvent>(Entity<TComp> ent, ref TEvent args)
    where TComp : class, IComponent
    where TEvent : struct, IEvent;


/// <summary>
/// Handles an event that was broadcast, not aimed at any specific entity. Systems hear these through SubscribeLocalEvent.
/// <c>args</c> is by reference, meaning it is, at least to some extent, mutable. The changes will be seen by whatever raised the event and the handlers after, which is the important part.
/// </summary>
public delegate void BroadcastEventHandler<TEvent>(ref TEvent args)
    where TEvent : struct, IEvent;
