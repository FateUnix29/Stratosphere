using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Xml;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.ECS.Systems;

public abstract partial class EntitySystem
{
    #region Entities
    /* let's see how regions go i guess. */

    /// <inheritdoc cref="World.Spawn"/>
    protected EntityUid Spawn(string prototypeId) => World.Spawn(prototypeId);

    /// <inheritdoc cref="World.Exists"/>
    protected bool Exists(EntityUid uid) => World.Exists(uid);

    /// <summary> The opposite of <see cref="Exists"/>. True if the entity does NOT exist. </summary>
    protected bool Deleted(EntityUid uid) => !World.Exists(uid);

    /// <summary>
    /// Deletes entity and all components IMMEDIATELY.
    /// Must use <see cref="QueueDel"/> if anything is looping over components.
    /// </summary>
    protected void Del(EntityUid uid) => World.Destroy(uid);

    /// <summary> Deletes this entity at the end of the tick. </summary>
    protected void QueueDel(EntityUid uid) => World.QueueDestroy(uid);

    /// <inheritdoc cref="World.NameOf"/>
    protected string Name(EntityUid uid) => World.NameOf(uid);

    #endregion

    #region Components

    /// <summary> Fetches a required specified component from an entity. Throws if not present. Use <see cref="TryComp{T}"/> should the component be more of a "maybe". </summary>
    protected T Comp<T>(EntityUid uid) where T : class, IComponent => World.Get<T>(uid);

    /// <summary> Attempts to fetch a possibly nonexistent specified component from an entity. Returns true (and <c>component</c> isn't null) if present, else false. </summary>
    protected bool TryComp<T>(EntityUid uid, [NotNullWhen(true)] out T? component) where T : class, IComponent => World.TryGet(uid, out component);

    /// <inheritdoc cref="World.Has{T}"/>
    protected bool HasComp<T>(EntityUid uid) where T : class, IComponent => World.Has<T>(uid);

    /// <summary> Adds the passed component, which can be set up beforehand, to the given entity. It mustn't already have one. </summary>
    protected T AddComp<T>(EntityUid uid, T component) where T : class, IComponent => World.Add(uid, component);

    /// <summary> Attempts to remove the given component type from the entity. False on failure (the entity never had one to begin with). </summary>
    protected bool RemComp<T>(EntityUid uid) where T : class, IComponent => World.Remove<T>(uid);

    /// <summary> Similar to <see cref="Comp"/>, but with one key difference. Instead of throwing if the component is not found, it adds it, <i>ensuring</i> it exists. </summary>
    protected T EnsureComp<T>(EntityUid uid) where T : class, IComponent, new() => World.TryGet<T>(uid, out var existing) ? existing : World.Add<T>(uid);

    /// <summary>
    /// Similar to <see cref="Comp"/>, but with one key difference. Instead of throwing if the component is not found, it adds it, <i>ensuring</i> it exists.
    /// This specific overload places it into <c>component<c/>, and instead returns whether or not it was already there.
    /// </summary>
    protected bool EnsureComp<T>(EntityUid uid, out T component) where T : class, IComponent, new()
    {
        if (World.TryGet<T>(uid, out var existing))
        { component = existing; return true; }
        component = World.Add<T>(uid);
        return false;
    }

    /// <summary>
    /// Makes sure that this entity has this component, and should it not, adds it.
    /// Returns true if the entity was already present.
    /// Pretty much just the <see cref="Entity{T}"/> flavor of <c>EnsureComp</c>.
    /// </summary>
    protected bool EnsureComp<T>(ref Entity<T?> entity) where T : class, IComponent, new()
    {
        if (entity.Comp is { Deleted: false }) return false;
        if (World.TryGet<T>(entity.Owner, out var existing))
        { entity.Comp = existing; return true; }
        entity.Comp = World.Add<T>(entity);
        return false;
    }

    /// <summary> Fetches the TransformComponent of an entity. Throws if not present, for EVERY entity should have one. </summary>
    protected TransformComponent Transform(EntityUid uid) => World.Get<TransformComponent>(uid);
    /// <summary> Fetches the MetadataComponent of an entity. Throws if not present, for EVERY entity should have one. </summary>
    protected MetadataComponent Meta(EntityUid uid) => World.Get<MetadataComponent>(uid);

    #endregion

    #region So Much Resolve

    protected bool Resolve<T>(EntityUid uid, [NotNullWhen(true)] ref T? component, bool logMissing = true) where T : class, IComponent
    {
        if (component is { Deleted: false }) return true;

        bool found = World.TryGet(uid, out component);
        if (!found && logMissing)
            Log.Error($"Resolution failure for {typeof(T).Name} on {uid} ({World.NameOf(uid)})!\n{Environment.StackTrace}");

        return found;
    }

    /// <inheritdoc cref="Resolve{T}(EntityUid, ref T?, bool)"/>
    protected bool Resolve<T>(ref Entity<T?> entity, bool logMissing = true) where T : class, IComponent
        => Resolve(entity.Owner, ref entity.Comp, logMissing);

     protected bool Resolve<T1, T2>(EntityUid uid, [NotNullWhen(true)] ref T1? comp1, [NotNullWhen(true)] ref T2? comp2, bool logMissing = true)
        where T1 : class, IComponent
        where T2 : class, IComponent
        => Resolve(uid, ref comp1, logMissing) & Resolve(uid, ref comp2, logMissing);

     protected bool Resolve<T1, T2, T3>(EntityUid uid, [NotNullWhen(true)] ref T1? comp1, [NotNullWhen(true)] ref T2? comp2, [NotNullWhen(true)] ref T2? comp3, bool logMissing = true)
        where T1 : class, IComponent
        where T2 : class, IComponent
        where T3 : class, IComponent
        => Resolve(uid, ref comp1, logMissing) & Resolve(uid, ref comp2, logMissing) & Resolve(uid, ref comp3, logMissing);

     protected bool Resolve<T1, T2, T3, T4>(EntityUid uid, [NotNullWhen(true)] ref T1? comp1, [NotNullWhen(true)] ref T2? comp2, [NotNullWhen(true)] ref T2? comp3, [NotNullWhen(true)] ref T2? comp4, bool logMissing = true)
        where T1 : class, IComponent
        where T2 : class, IComponent
        where T3 : class, IComponent
        where T4 : class, IComponent
        => Resolve(uid, ref comp1, logMissing) & Resolve(uid, ref comp2, logMissing) & Resolve(uid, ref comp3, logMissing) & Resolve(uid, ref comp4, logMissing);

    #endregion
}
