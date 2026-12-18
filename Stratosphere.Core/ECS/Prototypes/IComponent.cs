namespace Stratosphere.Core.ECS.Prototypes;

public enum ComponentLifeStatus : byte
{
    Allocated,
    Adding, Added,
    Initializing, Initialized,
    Starting, Started,
    Stopping, Stopped,
    Deleting, Deleted
}

/// <summary>
/// The basic interface for a component in the ECS. Attached to prototypes at the hip.
/// </summary>
public interface IComponent
{
    ComponentLifeStatus LifeStatus { get; internal set; }

    /// <summary>
    /// True if the component has initialized or is undergoing initialization.
    /// </summary>
    bool Initialized { get; }

    /// <summary>
    /// True when the component is 'active'/running.
    /// </summary>
    bool Active { get; }

    /// <summary>
    /// True if this component should no longer exist/has been removed from its owner...
    /// </summary>
    bool Deleted { get; }

    /// <summary>
    /// The tick the component was created.
    /// </summary>
    GameTick CreationTick { get; internal set; }

    /// <summary>
    /// The last tick this component was said to have changed. This is what networking reads to track what needs replication.
    /// Writing to a networked component's fields doesn't do this by itself. Call <c>Dirty</c>.
    /// </summary>
    GameTick LastModifiedTick { get; internal set; }

    /// <summary>
    /// Makes a fresh copy of this component's data, as if it'd never been added to anything.
    /// Mainly used when an entity is spawned fresh from a prototype.
    /// </summary>
    IComponent Clone();
}
