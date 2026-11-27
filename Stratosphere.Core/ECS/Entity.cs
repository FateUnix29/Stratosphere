using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.ECS;


/// <summary>
/// An entity and one of its components bundled together, looked up in advance.
/// Converts implicitly to <see cref="EntityUid"/> and to the component in question, so it can be passed as either of them.
/// </summary>
/// <remarks>
/// There is no guarantee that <c>Entity&lt;T?&gt;</c> will hold anything. It may only hold the <see cref="EntityUid"/>.
/// <c>Resolve</c> on <see cref="Systems.EntitySystem"/> should fill that component in.
/// </remarks>
public record struct Entity<T>
    where T : class?, IComponent?
{
    public EntityUid Owner;
    public T Comp;

    public Entity(EntityUid owner, T comp) { Owner = owner; Comp = comp; }

    public static implicit operator Entity<T>((EntityUid Owner, T Comp) tuple) => new(tuple.Owner, tuple.Comp);
    public static implicit operator Entity<T?>(EntityUid owner) => new(owner, default);
    public static implicit operator EntityUid(Entity<T> ent) => ent.Owner;
    public static implicit operator EntityRef(Entity<T> ent) => ent.Owner;
    public static implicit operator T(Entity<T> ent) => ent.Comp;

    public readonly void Deconstruct(out EntityUid owner, out T comp) { owner = Owner; comp = Comp; }

    public readonly Entity<T?> AsNullable() => new(Owner, Comp);

    public override readonly string ToString() => $"{Owner} ({typeof(T).Name})";
}

/* and time for the up to four others. yay. */
/// <summary>
/// An entity and two of its components bundled together, looked up in advance.
/// See <see cref="Entity{T}"/>.
/// </summary>
public record struct Entity<T1, T2>
    where T1 : class?, IComponent?
    where T2 : class?, IComponent?
{
    public EntityUid Owner;
    public T1 Comp1;
    public T2 Comp2;

    public Entity(EntityUid owner, T1 comp1, T2 comp2) { Owner = owner; Comp1 = comp1; Comp2 = comp2; }

    public static implicit operator Entity<T1, T2>((EntityUid Owner, T1 Comp1, T2 Comp2) tuple) => new(tuple.Owner, tuple.Comp1, tuple.Comp2);
    public static implicit operator Entity<T1?, T2?>(EntityUid owner) => new(owner, default, default);
    public static implicit operator EntityUid(Entity<T1, T2> ent) => ent.Owner;
    public static implicit operator EntityRef(Entity<T1, T2> ent) => ent.Owner;
    public static implicit operator T1(Entity<T1, T2> ent) => ent.Comp1;
    public static implicit operator T2(Entity<T1, T2> ent) => ent.Comp2;
    public static implicit operator Entity<T1>(Entity<T1, T2> ent) => new(ent.Owner, ent.Comp1);
    public static implicit operator Entity<T2>(Entity<T1, T2> ent) => new(ent.Owner, ent.Comp2);

    public readonly void Deconstruct(out EntityUid owner, out T1 comp1, out T2 comp2) { owner = Owner; comp1 = Comp1; comp2 = Comp2; }

    public readonly Entity<T1?, T2?> AsNullable() => new(Owner, Comp1, Comp2);

    public override readonly string ToString() => $"{Owner} ({typeof(T1).Name}, {typeof(T2).Name})";
}

/// <summary>
/// An entity and three of its components bundled together, looked up in advance.
/// See <see cref="Entity{T}"/>.
/// </summary>
public record struct Entity<T1, T2, T3>
    where T1 : class?, IComponent?
    where T2 : class?, IComponent?
    where T3 : class?, IComponent?
{
    public EntityUid Owner;
    public T1 Comp1;
    public T2 Comp2;
    public T3 Comp3;

    public Entity(EntityUid owner, T1 comp1, T2 comp2, T3 comp3) { Owner = owner; Comp1 = comp1; Comp2 = comp2; Comp3 = comp3; }

    public static implicit operator Entity<T1, T2, T3>((EntityUid Owner, T1 Comp1, T2 Comp2, T3 Comp3) tuple) => new(tuple.Owner, tuple.Comp1, tuple.Comp2, tuple.Comp3);
    public static implicit operator Entity<T1?, T2?, T3?>(EntityUid owner) => new(owner, default, default, default);
    public static implicit operator EntityUid(Entity<T1, T2, T3> ent) => ent.Owner;
    public static implicit operator EntityRef(Entity<T1, T2, T3> ent) => ent.Owner;
    public static implicit operator T1(Entity<T1, T2, T3> ent) => ent.Comp1;
    public static implicit operator T2(Entity<T1, T2, T3> ent) => ent.Comp2;
    public static implicit operator T3(Entity<T1, T2, T3> ent) => ent.Comp3;
    public static implicit operator Entity<T1>(Entity<T1, T2, T3> ent) => new(ent.Owner, ent.Comp1);
    public static implicit operator Entity<T2>(Entity<T1, T2, T3> ent) => new(ent.Owner, ent.Comp2);
    public static implicit operator Entity<T3>(Entity<T1, T2, T3> ent) => new(ent.Owner, ent.Comp3);

    public readonly void Deconstruct(out EntityUid owner, out T1 comp1, out T2 comp2, out T3 comp3) { owner = Owner; comp1 = Comp1; comp2 = Comp2; comp3 = Comp3; }

    public readonly Entity<T1?, T2?, T3?> AsNullable() => new(Owner, Comp1, Comp2, Comp3);

    public override readonly string ToString() => $"{Owner} ({typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name})";
}

/// <summary>
/// An entity and four of its components bundled together, looked up in advance.
/// See <see cref="Entity{T}"/>.
/// </summary>
public record struct Entity<T1, T2, T3, T4>
    where T1 : class?, IComponent?
    where T2 : class?, IComponent?
    where T3 : class?, IComponent?
    where T4 : class?, IComponent?
{
    public EntityUid Owner;
    public T1 Comp1;
    public T2 Comp2;
    public T3 Comp3;
    public T4 Comp4;

    public Entity(EntityUid owner, T1 comp1, T2 comp2, T3 comp3, T4 comp4) { Owner = owner; Comp1 = comp1; Comp2 = comp2; Comp3 = comp3; Comp4 = comp4; }

    public static implicit operator Entity<T1, T2, T3, T4>((EntityUid Owner, T1 Comp1, T2 Comp2, T3 Comp3, T4 Comp4) tuple) => new(tuple.Owner, tuple.Comp1, tuple.Comp2, tuple.Comp3, tuple.Comp4);
    public static implicit operator Entity<T1?, T2?, T3?, T4?>(EntityUid owner) => new(owner, default, default, default, default);
    public static implicit operator EntityUid(Entity<T1, T2, T3, T4> ent) => ent.Owner;
    public static implicit operator EntityRef(Entity<T1, T2, T3, T4> ent) => ent.Owner;
    public static implicit operator T1(Entity<T1, T2, T3, T4> ent) => ent.Comp1;
    public static implicit operator T2(Entity<T1, T2, T3, T4> ent) => ent.Comp2;
    public static implicit operator T3(Entity<T1, T2, T3, T4> ent) => ent.Comp3;
    public static implicit operator T4(Entity<T1, T2, T3, T4> ent) => ent.Comp4;
    public static implicit operator Entity<T1>(Entity<T1, T2, T3, T4> ent) => new(ent.Owner, ent.Comp1);
    public static implicit operator Entity<T2>(Entity<T1, T2, T3, T4> ent) => new(ent.Owner, ent.Comp2);
    public static implicit operator Entity<T3>(Entity<T1, T2, T3, T4> ent) => new(ent.Owner, ent.Comp3);
    public static implicit operator Entity<T4>(Entity<T1, T2, T3, T4> ent) => new(ent.Owner, ent.Comp4);

    public readonly void Deconstruct(out EntityUid owner, out T1 comp1, out T2 comp2, out T3 comp3, out T4 comp4) { owner = Owner; comp1 = Comp1; comp2 = Comp2; comp3 = Comp3; comp4 = Comp4; }

    public readonly Entity<T1?, T2?, T3?, T4?> AsNullable() => new(Owner, Comp1, Comp2, Comp3, Comp4);

    public override readonly string ToString() => $"{Owner} ({typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}, {typeof(T4).Name})";
}

/*
public record struct Entity<T1, T2, T3, T4, T5>
    where T1 : class?, IComponent?
    where T2 : class?, IComponent?
    where T3 : class?, IComponent?
    where T4 : class?, IComponent?
    where T5 : class?, IComponent?
{
    public EntityUid Owner;
    public T1 Comp1;
    public T2 Comp2;
    public T3 Comp3;
    public T4 Comp4;
    public T5 Comp5;

    public Entity(EntityUid owner, T1 comp1, T2 comp2, T3 comp3, T4 comp4, T5 comp5) { Owner = owner; Comp1 = comp1; Comp2 = comp2; Comp3 = comp3; Comp4 = comp4; Comp5 = comp5; }

    public static implicit operator Entity<T1, T2, T3, T4, T5>((EntityUid Owner, T1 Comp1, T2 Comp2, T3 Comp3, T4 Comp4, T5 Comp5) tuple) => new(tuple.Owner, tuple.Comp1, tuple.Comp2, tuple.Comp3, tuple.Comp4, tuple.Comp5);
    public static implicit operator Entity<T1?, T2?, T3?, T4?, T5?>(EntityUid owner) => new(owner, default, default, default, default, default);
    public static implicit operator EntityUid(Entity<T1, T2, T3, T4, T5> ent) => ent.Owner;
    public static implicit operator EntityRef(Entity<T1, T2, T3, T4, T5> ent) => ent.Owner;
    public static implicit operator T1(Entity<T1, T2, T3, T4, T5> ent) => ent.Comp1;
    public static implicit operator T2(Entity<T1, T2, T3, T4, T5> ent) => ent.Comp2;
    public static implicit operator T3(Entity<T1, T2, T3, T4, T5> ent) => ent.Comp3;
    public static implicit operator T4(Entity<T1, T2, T3, T4, T5> ent) => ent.Comp4;
    public static implicit operator T5(Entity<T1, T2, T3, T4, T5> ent) => ent.Comp5;
    public static implicit operator Entity<T1>(Entity<T1, T2, T3, T4, T5> ent) => new(ent.Owner, ent.Comp1);
    public static implicit operator Entity<T2>(Entity<T1, T2, T3, T4, T5> ent) => new(ent.Owner, ent.Comp2);
    public static implicit operator Entity<T3>(Entity<T1, T2, T3, T4, T5> ent) => new(ent.Owner, ent.Comp3);
    public static implicit operator Entity<T4>(Entity<T1, T2, T3, T4, T5> ent) => new(ent.Owner, ent.Comp4);
    public static implicit operator Entity<T5>(Entity<T1, T2, T3, T4, T5> ent) => new(ent.Owner, ent.Comp5);

    public readonly void Deconstruct(out EntityUid owner, out T1 comp1, out T2 comp2, out T3 comp3, out T4 comp4, out T5 comp5) { owner = Owner; comp1 = Comp1; comp2 = Comp2; comp3 = Comp3; comp4 = Comp4; comp5 = Comp5; }

    public readonly Entity<T1?, T2?, T3?, T4?, T5?> AsNullable() => new(Owner, Comp1, Comp2, Comp3, Comp4, Comp5);

    public override readonly string ToString() => $"{Owner} ({typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}, {typeof(T4).Name}, {typeof(T5).Name})";
}
*/
/* no jk. i guess in all seriousness just uncomment this struct if its needed. */
/* this will be really good for the "line additions" stat in the commit. evil. */