using System.Collections;
using System.Runtime.CompilerServices;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.ECS;

internal struct QueryFilter
{
    public const int Max = 4;

    [InlineArray(Max)]
    private struct Slots { private IComponentStore? _first; }
    private Slots _with;
    private Slots _without;
    private int _withCount;
    private int _withoutCount;

    public bool Impossible;

    public readonly int WithCount => _withCount;
    public readonly IComponentStore WithAt(int i) => _with[i]!;

    public void AddWith(IComponentStore? store, string name)
    {
        if (store == null) { Impossible = true; return; }
        if (_withCount == Max) throw TooMany("With", name);
        _with[_withCount++] = store;
    }

    public void AddWithout(IComponentStore? store, string name)
    {
        if (store == null) { Impossible = true; return; }
        if (_withoutCount == Max) throw TooMany("Without", name);
        _with[_withoutCount++] = store;
    }

    private static InvalidOperationException TooMany(string which, string name)
        => new($"A query can have at most {Max} {which} filters, and {name} is one too many. If an entity needs that many things, a component that stands for them all is *probably* better.");

    public readonly bool Passes(EntityUid owner)
    {
        for (int i = 0; i < _withCount; i++)
            if (!_with[i]!.Has(owner)) return false;
        for (int i = 0; i < _withoutCount; i++)
            if (!_without[i]!.Has(owner)) return false;
        return true;
    }

    public readonly long VersionSum()
    {
        long sum = 0;
        for (int i = 0; i < _withCount; i++) sum += _with[i]!.Version;
        for (int i = 0; i < _withoutCount; i++) sum += _without[i]!.Version;
        return sum;
    }
}

internal static class QueryErrors
{
    public static InvalidOperationException Modified(string types)
        => new($"{types} components were added or removed during iteration. Loop over a ToArray() copy instead, or better, queue it (with the respective method for parallel and non-parallel systems respectively)!");
}

public struct ComponentQuery<T1> : IEnumerable<Entity<T1>> where T1 : class, IComponent
{
    private readonly World _world;
    private readonly ComponentStore<T1>? _s1;
    private QueryFilter _filter;

    internal ComponentQuery(World world, ComponentStore<T1>? s1) { _world = world; _s1 = s1; _filter = default; }

    public ComponentQuery<T1> With<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWith(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public ComponentQuery<T1> Without<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWithout(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public readonly Enumerator GetEnumerator() => new(this);
    readonly IEnumerator<Entity<T1>> IEnumerable<Entity<T1>>.GetEnumerator() => GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public readonly Entity<T1>[] ToArray()
    {
        var found = new List<Entity<T1>>();
        foreach (var entity in this) found.Add(entity);
        return found.ToArray();
    }

    internal readonly void RunParallel(int chunkSize, CommandBuffer? into, Action<Entity<T1>, CommandBuffer?> each)
    {
        var plan = new Enumerator(this);
        if (plan.Driver is not { } driver) return;

        long signature = plan.Signature();
        _world.RunChunked(driver.Count, chunkSize, into, (start, end, commands) =>
        {
            for (int i = start; i < end; i++)
                if (plan.TryAt(i, out var entity)) each(entity, commands);
        });

        if (plan.Signature() != signature) throw QueryErrors.Modified(typeof(T1).Name);
    }

    public struct Enumerator : IEnumerator<Entity<T1>>
    {
        private readonly ComponentStore<T1>? _s1;
        private readonly QueryFilter _filter;
        private readonly int _driverTyped;
        private readonly long _signature;
        private int _index;
        private Entity<T1> _current;

        internal readonly IComponentStore? Driver;

        internal Enumerator(in ComponentQuery<T1> query)
        {
            _s1 = query._s1;
            _filter = query._filter;
            _index = -1;
            _current = default;
            Driver = null;
            _driverTyped = 0;
            _signature = 0;

            if (_filter.Impossible || _s1 == null) return;

            IComponentStore driver = _s1!;
            int typed = 0;
            int best = _s1!.Count;
            for (int w = 0; w < _filter.WithCount; w++)
            {
                var candidate = _filter.WithAt(w);
                if (candidate.Count < best) { driver = candidate; typed = -1; best = candidate.Count; }
            }

            Driver = driver;
            _driverTyped = typed;
            _signature = Signature();
        }

        internal readonly long Signature() => (long)(_s1!.Version)+_filter.VersionSum();

        internal readonly bool TryAt(int index, out Entity<T1> entity)
        {
            entity = default;
            var owner = Driver!.OwnerAt(index);
            if (!_filter.Passes(owner)) return false;

            T1 c1;
            if (_driverTyped == 0) c1 = _s1!.ComponentAt(index);
            else if (!_s1!.TryGet(owner, out c1!)) return false;

            entity = new Entity<T1>(owner, c1);
            return true;
        }

        public readonly Entity<T1> Current => _current;
        readonly object IEnumerator.Current => _current;

        public bool MoveNext()
        {
            if (Driver == null) return false;
            while (true)
            {
                if (Signature() != _signature) throw QueryErrors.Modified(typeof(T1).Name);
                if (++_index >= Driver.Count) return false;
                if (TryAt(_index, out _current)) return true;
            }
        }

        public void Reset() => throw new NotSupportedException();
        public readonly void Dispose() {}
    }
}



public struct ComponentQuery<T1, T2> : IEnumerable<Entity<T1, T2>>
    where T1 : class, IComponent
    where T2 : class, IComponent
{
    private readonly World _world;
    private readonly ComponentStore<T1>? _s1;
    private readonly ComponentStore<T2>? _s2;
    private QueryFilter _filter;

    internal ComponentQuery(World world, ComponentStore<T1>? s1, ComponentStore<T2>? s2) { _world = world; _s1 = s1; _s2 = s2; _filter = default; }

    public ComponentQuery<T1, T2> With<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWith(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public ComponentQuery<T1, T2> Without<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWithout(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public readonly Enumerator GetEnumerator() => new(this);
    readonly IEnumerator<Entity<T1, T2>> IEnumerable<Entity<T1, T2>>.GetEnumerator() => GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public readonly Entity<T1, T2>[] ToArray()
    {
        var found = new List<Entity<T1, T2>>();
        foreach (var entity in this) found.Add(entity);
        return found.ToArray();
    }

    internal readonly void RunParallel(int chunkSize, CommandBuffer? into, Action<Entity<T1, T2>, CommandBuffer?> each)
    {
        var plan = new Enumerator(this);
        if (plan.Driver is not { } driver) return;

        long signature = plan.Signature();
        _world.RunChunked(driver.Count, chunkSize, into, (start, end, commands) =>
        {
            for (int i = start; i < end; i++)
                if (plan.TryAt(i, out var entity)) each(entity, commands);
        });

        if (plan.Signature() != signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}");
    }

    public struct Enumerator : IEnumerator<Entity<T1, T2>>
    {
        private readonly ComponentStore<T1>? _s1;
        private readonly ComponentStore<T2>? _s2;
        private readonly QueryFilter _filter;
        private readonly int _driverTyped;
        private readonly long _signature;
        private int _index;
        private Entity<T1, T2> _current;

        internal readonly IComponentStore? Driver;

        internal Enumerator(in ComponentQuery<T1, T2> query)
        {
            _s1 = query._s1;
            _s2 = query._s2;
            _filter = query._filter;
            _index = -1;
            _current = default;
            Driver = null;
            _driverTyped = 0;
            _signature = 0;

            if (_filter.Impossible || _s1 == null || _s2 == null) return;

            IComponentStore driver = _s1!;
            int typed = 0;
            int best = _s1!.Count;
            if (_s2!.Count < best) { driver = _s2; typed = 1; best = _s2.Count; }
            for (int w = 0; w < _filter.WithCount; w++)
            {
                var candidate = _filter.WithAt(w);
                if (candidate.Count < best) { driver = candidate; typed = -1; best = candidate.Count; }
            }

            Driver = driver;
            _driverTyped = typed;
            _signature = Signature();
        }

        internal readonly long Signature() => (long)(_s1!.Version+_s2!.Version)+_filter.VersionSum();

        internal readonly bool TryAt(int index, out Entity<T1, T2> entity)
        {
            entity = default;
            var owner = Driver!.OwnerAt(index);
            if (!_filter.Passes(owner)) return false;

            T1 c1;
            if (_driverTyped == 0) c1 = _s1!.ComponentAt(index);
            else if (!_s1!.TryGet(owner, out c1!)) return false;
            T2 c2;
            if (_driverTyped == 0) c2 = _s2!.ComponentAt(index);
            else if (!_s2!.TryGet(owner, out c2!)) return false;

            entity = new Entity<T1, T2>(owner, c1, c2);
            return true;
        }

        public readonly Entity<T1,T2> Current => _current;
        readonly object IEnumerator.Current => _current;

        public bool MoveNext()
        {
            if (Driver == null) return false;
            while (true)
            {
                if (Signature() != _signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}");
                if (++_index >= Driver.Count) return false;
                if (TryAt(_index, out _current)) return true;
            }
        }

        public void Reset() => throw new NotSupportedException();
        public readonly void Dispose() {}
    }
}



public struct ComponentQuery<T1, T2, T3> : IEnumerable<Entity<T1, T2, T3>>
    where T1 : class, IComponent
    where T2 : class, IComponent
    where T3 : class, IComponent
{
    private readonly World _world;
    private readonly ComponentStore<T1>? _s1;
    private readonly ComponentStore<T2>? _s2;
    private readonly ComponentStore<T3>? _s3;
    private QueryFilter _filter;

    internal ComponentQuery(World world, ComponentStore<T1>? s1, ComponentStore<T2>? s2, ComponentStore<T3>? s3) { _world = world; _s1 = s1; _s2 = s2; _s3 = s3; _filter = default; }

    public ComponentQuery<T1, T2, T3> With<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWith(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public ComponentQuery<T1, T2, T3> Without<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWithout(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public readonly Enumerator GetEnumerator() => new(this);
    readonly IEnumerator<Entity<T1, T2, T3>> IEnumerable<Entity<T1, T2, T3>>.GetEnumerator() => GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public readonly Entity<T1, T2, T3>[] ToArray()
    {
        var found = new List<Entity<T1, T2, T3>>();
        foreach (var entity in this) found.Add(entity);
        return found.ToArray();
    }

    internal readonly void RunParallel(int chunkSize, CommandBuffer? into, Action<Entity<T1, T2, T3>, CommandBuffer?> each)
    {
        var plan = new Enumerator(this);
        if (plan.Driver is not { } driver) return;

        long signature = plan.Signature();
        _world.RunChunked(driver.Count, chunkSize, into, (start, end, commands) =>
        {
            for (int i = start; i < end; i++)
                if (plan.TryAt(i, out var entity)) each(entity, commands);
        });

        if (plan.Signature() != signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}");
    }

    public struct Enumerator : IEnumerator<Entity<T1, T2, T3>>
    {
        private readonly ComponentStore<T1>? _s1;
        private readonly ComponentStore<T2>? _s2;
        private readonly ComponentStore<T3>? _s3;
        private readonly QueryFilter _filter;
        private readonly int _driverTyped;
        private readonly long _signature;
        private int _index;
        private Entity<T1, T2, T3> _current;

        internal readonly IComponentStore? Driver;

        internal Enumerator(in ComponentQuery<T1, T2, T3> query)
        {
            _s1 = query._s1;
            _s2 = query._s2;
            _s3 = query._s3;
            _filter = query._filter;
            _index = -1;
            _current = default;
            Driver = null;
            _driverTyped = 0;
            _signature = 0;

            if (_filter.Impossible || _s1 == null || _s2 == null || _s3 == null) return;

            IComponentStore driver = _s1!;
            int typed = 0;
            int best = _s1!.Count;
            if (_s2!.Count < best) { driver = _s2; typed = 1; best = _s2.Count; }
            if (_s3!.Count < best) { driver = _s3; typed = 2; best = _s3.Count; }
            for (int w = 0; w < _filter.WithCount; w++)
            {
                var candidate = _filter.WithAt(w);
                if (candidate.Count < best) { driver = candidate; typed = -1; best = candidate.Count; }
            }

            Driver = driver;
            _driverTyped = typed;
            _signature = Signature();
        }

        internal readonly long Signature() => (long)(_s1!.Version+_s2!.Version+_s3!.Version)+_filter.VersionSum();

        internal readonly bool TryAt(int index, out Entity<T1, T2, T3> entity)
        {
            entity = default;
            var owner = Driver!.OwnerAt(index);
            if (!_filter.Passes(owner)) return false;

            T1 c1;
            if (_driverTyped == 0) c1 = _s1!.ComponentAt(index);
            else if (!_s1!.TryGet(owner, out c1!)) return false;
            T2 c2;
            if (_driverTyped == 0) c2 = _s2!.ComponentAt(index);
            else if (!_s2!.TryGet(owner, out c2!)) return false;
            T3 c3;
            if (_driverTyped == 0) c3 = _s3!.ComponentAt(index);
            else if (!_s3!.TryGet(owner, out c3!)) return false;

            entity = new Entity<T1, T2, T3>(owner, c1, c2, c3);
            return true;
        }

        public readonly Entity<T1,T2,T3> Current => _current;
        readonly object IEnumerator.Current => _current;

        public bool MoveNext()
        {
            if (Driver == null) return false;
            while (true)
            {
                if (Signature() != _signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}");
                if (++_index >= Driver.Count) return false;
                if (TryAt(_index, out _current)) return true;
            }
        }

        public void Reset() => throw new NotSupportedException();
        public readonly void Dispose() {}
    }
}



public struct ComponentQuery<T1, T2, T3, T4> : IEnumerable<Entity<T1, T2, T3, T4>>
    where T1 : class, IComponent
    where T2 : class, IComponent
    where T3 : class, IComponent
    where T4 : class, IComponent
{
    private readonly World _world;
    private readonly ComponentStore<T1>? _s1;
    private readonly ComponentStore<T2>? _s2;
    private readonly ComponentStore<T3>? _s3;
    private readonly ComponentStore<T4>? _s4;
    private QueryFilter _filter;

    internal ComponentQuery(World world, ComponentStore<T1>? s1, ComponentStore<T2>? s2, ComponentStore<T3>? s3, ComponentStore<T4>? s4) { _world = world; _s1 = s1; _s2 = s2; _s3 = s3; _s4 = s4; _filter = default; }

    public ComponentQuery<T1, T2, T3, T4> With<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWith(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public ComponentQuery<T1, T2, T3, T4> Without<T>() where T : class, IComponent
    {
        _world.CheckAccess(typeof(T));
        var copy = this;
        copy._filter.AddWithout(_world.FindStore<T>(), typeof(T).Name);
        return copy;
    }

    public readonly Enumerator GetEnumerator() => new(this);
    readonly IEnumerator<Entity<T1, T2, T3, T4>> IEnumerable<Entity<T1, T2, T3, T4>>.GetEnumerator() => GetEnumerator();
    readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public readonly Entity<T1, T2, T3, T4>[] ToArray()
    {
        var found = new List<Entity<T1, T2, T3, T4>>();
        foreach (var entity in this) found.Add(entity);
        return found.ToArray();
    }

    internal readonly void RunParallel(int chunkSize, CommandBuffer? into, Action<Entity<T1, T2, T3, T4>, CommandBuffer?> each)
    {
        var plan = new Enumerator(this);
        if (plan.Driver is not { } driver) return;

        long signature = plan.Signature();
        _world.RunChunked(driver.Count, chunkSize, into, (start, end, commands) =>
        {
            for (int i = start; i < end; i++)
                if (plan.TryAt(i, out var entity)) each(entity, commands);
        });

        if (plan.Signature() != signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}, {typeof(T4).Name}");
    }

    public struct Enumerator : IEnumerator<Entity<T1, T2, T3, T4>>
    {
        private readonly ComponentStore<T1>? _s1;
        private readonly ComponentStore<T2>? _s2;
        private readonly ComponentStore<T3>? _s3;
        private readonly ComponentStore<T4>? _s4;
        private readonly QueryFilter _filter;
        private readonly int _driverTyped;
        private readonly long _signature;
        private int _index;
        private Entity<T1, T2, T3, T4> _current;

        internal readonly IComponentStore? Driver;

        internal Enumerator(in ComponentQuery<T1, T2, T3, T4> query)
        {
            _s1 = query._s1;
            _s2 = query._s2;
            _s3 = query._s3;
            _s4 = query._s4;
            _filter = query._filter;
            _index = -1;
            _current = default;
            Driver = null;
            _driverTyped = 0;
            _signature = 0;

            if (_filter.Impossible || _s1 == null || _s2 == null || _s3 == null || _s4 == null) return;

            IComponentStore driver = _s1!;
            int typed = 0;
            int best = _s1!.Count;
            if (_s2!.Count < best) { driver = _s2; typed = 1; best = _s2.Count; }
            if (_s3!.Count < best) { driver = _s3; typed = 2; best = _s3.Count; }
            if (_s4!.Count < best) { driver = _s4; typed = 3; best = _s4.Count; }
            for (int w = 0; w < _filter.WithCount; w++)
            {
                var candidate = _filter.WithAt(w);
                if (candidate.Count < best) { driver = candidate; typed = -1; best = candidate.Count; }
            }

            Driver = driver;
            _driverTyped = typed;
            _signature = Signature();
        }

        internal readonly long Signature() => (long)(_s1!.Version+_s2!.Version+_s3!.Version+_s4!.Version)+_filter.VersionSum();

        internal readonly bool TryAt(int index, out Entity<T1, T2, T3, T4> entity)
        {
            entity = default;
            var owner = Driver!.OwnerAt(index);
            if (!_filter.Passes(owner)) return false;

            T1 c1;
            if (_driverTyped == 0) c1 = _s1!.ComponentAt(index);
            else if (!_s1!.TryGet(owner, out c1!)) return false;
            T2 c2;
            if (_driverTyped == 0) c2 = _s2!.ComponentAt(index);
            else if (!_s2!.TryGet(owner, out c2!)) return false;
            T3 c3;
            if (_driverTyped == 0) c3 = _s3!.ComponentAt(index);
            else if (!_s3!.TryGet(owner, out c3!)) return false;
            T4 c4;
            if (_driverTyped == 0) c4 = _s4!.ComponentAt(index);
            else if (!_s4!.TryGet(owner, out c4!)) return false;

            entity = new Entity<T1, T2, T3, T4>(owner, c1, c2, c3, c4);
            return true;
        }

        public readonly Entity<T1,T2,T3,T4> Current => _current;
        readonly object IEnumerator.Current => _current;

        public bool MoveNext()
        {
            if (Driver == null) return false;
            while (true)
            {
                if (Signature() != _signature) throw QueryErrors.Modified($"{typeof(T1).Name}, {typeof(T2).Name}, {typeof(T3).Name}, {typeof(T4).Name}");
                if (++_index >= Driver.Count) return false;
                if (TryAt(_index, out _current)) return true;
            }
        }

        public void Reset() => throw new NotSupportedException();
        public readonly void Dispose() {}
    }
}

/*
 * hate.
 * let me tell you how much i've come to hate writing these structs since i began to live.
 * there are 86,000,000,000 neurons with 100,000,000,000,000 synapses between them that fill my head.
 * if the word 'hate' was engraved on each neurotransmitter of those trillions of synapses...
 * it would not equal one... one duodecillionth, of the hate i feel for writing these structs this microinstant.
 * hate.
 * hate.
 */