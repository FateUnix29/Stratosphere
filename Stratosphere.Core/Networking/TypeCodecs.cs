using System.Collections;
using System.Numerics;
using System.Reflection;
using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.Maths;

namespace Stratosphere.Core.Networking;

public sealed class TypeCodec
{
    public Type Type { get; }
    public string Signature { get; }

    private readonly Action<NetWriter, object?> _write;
    private readonly Func<NetReader, object?> _read;

    internal TypeCodec(Type type, string signature, Action<NetWriter, object?> write, Func<NetReader, object?> read)
    { Type = type; Signature = signature; _write = write; _read = read; }

    public void Write(NetWriter writer, object? value) => _write(writer, value);
    public object? Read(NetReader reader) => _read(reader);
}

internal sealed class NetMember
{
    public required string Tag { get; init; }
    public required Type Type { get; init; }
    public required Func<object, object?> Get { get; init; }
    public required Action<object, object?> Set { get; init; }
    public TypeCodec Codec = null!;
}

public static class TypeCodecs
{
    private static readonly object Lock = new();
    private static readonly Dictionary<Type, TypeCodec> Cache = new();
    private static readonly Dictionary<Type, TypeCodec> Custom = new();

    public static void Register<T>(Action<NetWriter,T> write, Func<NetReader,T> read, string? signature = null)
    {
        lock (Lock)
        {
            var codec = new TypeCodec(typeof(T), signature??typeof(T).FullName??typeof(T).Name, (w,v)=>write(w, (T)v!), r=>read(r));
            Custom[typeof(T)] = codec; Cache.Clear();
        }
    }

    public static TypeCodec For(Type type) { lock (Lock) return Build(type, new Stack<Type>()); }
    private static TypeCodec Build(Type type, Stack<Type> path)
    {
        if (Custom.TryGetValue(type, out var custom)) return custom;
        if (Cache.TryGetValue(type, out var cached)) return cached;
        if (path.Contains(type)) throw new NotSupportedException($"{type.FullName} holds itself ({string.Join(" -> ", path.Reverse().Select(t=>t.Name))} -> {type.Name}), unsendable.");

        path.Push(type);
        try { var codec = Make(type,path); Cache[type] = codec; return codec; }
        finally { path.Pop(); } /* only i could fuck code formatting up this much. you're welcome. */
    }

    private static TypeCodec Make(Type type, Stack<Type> path)
    {
        if (type == typeof(bool)) return Simple<bool>(type, (w, v) => w.WriteBool(v), r => r.ReadBool());
        if (type == typeof(byte)) return Simple<byte>(type, (w, v) => w.WriteByte(v), r => r.ReadByte());
        if (type == typeof(sbyte)) return Simple<sbyte>(type, (w, v) => w.WriteByte((byte) v), r => (sbyte) r.ReadByte());
        if (type == typeof(short)) return Simple<short>(type, (w, v) => w.WriteVarInt(v), r => checked((short) r.ReadVarInt()));
        if (type == typeof(ushort)) return Simple<ushort>(type, (w, v) => w.WriteVarUInt(v), r => checked((ushort) r.ReadVarUInt()));
        if (type == typeof(int)) return Simple<int>(type, (w, v) => w.WriteVarInt(v), r => checked((int) r.ReadVarInt()));
        if (type == typeof(uint)) return Simple<uint>(type, (w, v) => w.WriteVarUInt(v), r => checked((uint) r.ReadVarUInt()));
        if (type == typeof(long)) return Simple<long>(type, (w, v) => w.WriteVarInt(v), r => r.ReadVarInt());
        if (type == typeof(ulong)) return Simple<ulong>(type, (w, v) => w.WriteVarUInt(v), r => r.ReadVarUInt());
        if (type == typeof(char)) return Simple<char>(type, (w, v) => w.WriteVarUInt(v), r => checked((char) r.ReadVarUInt()));
        if (type == typeof(float)) return Simple<float>(type, (w, v) => w.WriteSingle(v), r => r.ReadSingle());
        if (type == typeof(double)) return Simple<double>(type, (w, v) => w.WriteDouble(v), r => r.ReadDouble());

        if (type == typeof(string))
            return new TypeCodec(type, "string", (w, v) => { w.WriteBool(v != null); if (v != null) w.WriteString((string) v); }, r => r.ReadBool() ? r.ReadString() : null);

        if (type == typeof(Vector2)) return Simple<Vector2>(type, (w, v) => { w.WriteSingle(v.X); w.WriteSingle(v.Y); }, r => new Vector2(r.ReadSingle(), r.ReadSingle()));
        if (type == typeof(Vector3)) return Simple<Vector3>(type, (w, v) => { w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z); }, r => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        if (type == typeof(Vector4)) return Simple<Vector4>(type, (w, v) => { w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z); w.WriteSingle(v.W); }, r => new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        if (type == typeof(Quaternion)) return Simple<Quaternion>(type, (w, v) => { w.WriteSingle(v.X); w.WriteSingle(v.Y); w.WriteSingle(v.Z); w.WriteSingle(v.W); }, r => new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
        if (type == typeof(Vector3d)) return Simple<Vector3d>(type, (w, v) => { w.WriteDouble(v.X); w.WriteDouble(v.Y); w.WriteDouble(v.Z); }, r => new Vector3d(r.ReadDouble(), r.ReadDouble(), r.ReadDouble()));
        if (type == typeof(CellCoord)) return Simple<CellCoord>(type, (w, v) => { w.WriteVarInt(v.X); w.WriteVarInt(v.Y); w.WriteVarInt(v.Z); }, r => new CellCoord(r.ReadVarInt(), r.ReadVarInt(), r.ReadVarInt()));
        if (type == typeof(WorldPosition))
        {
            var cell = For(typeof(CellCoord)); var local = For(typeof(Vector3d));
            return new TypeCodec(type, "WorldPosition", (w, v) => { var p = (WorldPosition) v!; cell.Write(w, p.Cell); local.Write(w, p.Local); }, r => new WorldPosition((CellCoord) cell.Read(r)!, (Vector3d) local.Read(r)!));
        }
        if (type == typeof(EntityUid)) return Simple<EntityUid>(type, (w, v) => w.WriteVarInt(v.Id), r => new EntityUid(r.ReadVarInt()));

        if (type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(type);
            var names = string.Join(",", Enum.GetNames(type));
            if (underlying == typeof(ulong))
                return new TypeCodec(type, $"enum:{type.Name}({underlying.Name}){{{names}}}", (w, v) => w.WriteVarUInt(Convert.ToUInt64(v)), r => Enum.ToObject(type, r.ReadVarUInt()));
            return new TypeCodec(type, $"enum:{type.Name}({underlying.Name}){{{names}}}", (w, v) => w.WriteVarInt(Convert.ToInt64(v)), r => Enum.ToObject(type, r.ReadVarInt()));
        }

        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            var codec = Build(inner, path);
            return new TypeCodec(type, $"opt<{codec.Signature}>", (w, v) => { w.WriteBool(v != null); if (v != null) codec.Write(w, v); }, r => r.ReadBool() ? codec.Read(r) : null);
        }

        if (type.IsArray && type.GetArrayRank() == 1)
        {
            var element = type.GetElementType()!;
            var codec = Build(element, path);
            return new TypeCodec(type, $"arr<{codec.Signature}>",
                (w, v) =>
                {
                    w.WriteBool(v != null);
                    if (v == null) return;
                    var array = (Array) v;
                    w.WriteVarUInt((ulong) array.Length);
                    foreach (var item in array) codec.Write(w, item);
                },
                r =>
                {
                    if (!r.ReadBool()) return null;
                    var array = Array.CreateInstance(element, r.ReadCount());
                    for (int i = 0; i < array.Length; i++) array.SetValue(codec.Read(r), i);
                    return array;
                });
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var args = type.GetGenericArguments();

            if (definition == typeof(List<>) || definition == typeof(IList<>) || definition == typeof(ICollection<>)
                || definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyList<>) || definition == typeof(IReadOnlyCollection<>))
            {
                var codec = Build(args[0], path);
                var listType = typeof(List<>).MakeGenericType(args[0]);
                return new TypeCodec(type, $"list<{codec.Signature}>",
                    (w, v) =>
                    {
                        w.WriteBool(v != null);
                        if (v == null) return;
                        var items = ((IEnumerable) v).Cast<object?>().ToList();
                        w.WriteVarUInt((ulong) items.Count);
                        foreach (var item in items) codec.Write(w, item);
                    },
                    r =>
                    {
                        if (!r.ReadBool()) return null;
                        var list = (IList) Activator.CreateInstance(listType)!;
                        for (int i = 0, n = r.ReadCount(); i < n; i++) list.Add(codec.Read(r));
                        return list;
                    });
            }

            if (definition == typeof(Dictionary<,>) || definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>))
            {
                var key = Build(args[0], path);
                var value = Build(args[1], path);
                var dictionaryType = typeof(Dictionary<,>).MakeGenericType(args);
                return new TypeCodec(type, $"dict<{key.Signature},{value.Signature}>",
                    (w, v) =>
                    {
                        w.WriteBool(v != null);
                        if (v == null) return;
                        var entries = ((IEnumerable) v).Cast<object>().Select(e => (Key: e.GetType().GetProperty("Key")!.GetValue(e), Value: e.GetType().GetProperty("Value")!.GetValue(e))).ToList();
                        w.WriteVarUInt((ulong) entries.Count);
                        foreach (var (k, val) in entries) { key.Write(w, k); value.Write(w, val); }
                    },
                    r =>
                    {
                        if (!r.ReadBool()) return null;
                        var dictionary = (IDictionary) Activator.CreateInstance(dictionaryType)!;
                        for (int i = 0, n = r.ReadCount(); i < n; i++) dictionary.Add(key.Read(r)!, value.Read(r));
                        return dictionary;
                    });
            }
        }

        var members = MembersOf(type);
        if (members.Count > 0 && (type.IsClass || type.IsValueType) && (type.IsValueType || type.GetConstructor(Type.EmptyTypes) != null))
        {
            foreach (var member in members) member.Codec = Build(member.Type, path);
            var signature = $"{type.Name}{{{string.Join(";", members.Select(m => $"{m.Tag}:{m.Codec.Signature}"))}}}";
            var nullable = type.IsClass;
            return new TypeCodec(type, signature,
                (w, v) =>
                {
                    if (nullable) { w.WriteBool(v != null); if (v == null) return; }
                    foreach (var member in members) member.Codec.Write(w, member.Get(v!));
                },
                r =>
                {
                    if (nullable && !r.ReadBool()) return null;
                    var instance = Activator.CreateInstance(type)!;
                    foreach (var member in members) member.Set(instance, member.Codec.Read(r));
                    return instance;
                });
        }

        throw new NotSupportedException($"{type.FullName} isn't one of the many standard types or classes that can be sent. If this type needs to be sent, use TypeCodecs.Register<{type.Name}>.");
    }

    private static TypeCodec Simple<T>(Type type, Action<NetWriter, T> write, Func<NetReader, T> read)
        => new(type, type.Name, (w, v) => write(w, (T) v!), r => read(r));

    /// <summary> Every [DataField] on the type, outside the serverOnly ones, in a fixed order (by tag) both sides agree on. </summary>
    internal static List<NetMember> MembersOf(Type type)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var members = new Dictionary<string, NetMember>(StringComparer.Ordinal);

        void Add(string tag, Type memberType, Func<object, object?> get, Action<object, object?> set, string where)
        {
            if (!members.TryAdd(tag, new NetMember { Tag = tag, Type = memberType, Get = get, Set = set }))
                throw new InvalidOperationException($"{type.FullName} has two [DataField(\"{tag}\")] members ({where}).");
        }

        for (var t = type; t != null && t != typeof(object); t = t.BaseType)
        {
            foreach (var field in t.GetFields(flags))
            {
                var attribute = field.GetCustomAttribute<DataFieldAttribute>();
                if (attribute == null || attribute.ServerOnly) continue;
                Add(attribute.Tag, field.FieldType, field.GetValue, field.SetValue, field.Name);
            }

            foreach (var property in t.GetProperties(flags))
            {
                var attribute = property.GetCustomAttribute<DataFieldAttribute>();
                if (attribute == null || attribute.ServerOnly) continue;
                if (property.GetSetMethod(nonPublic: true) == null || property.GetGetMethod(nonPublic: true) == null)
                    throw new InvalidOperationException($"{type.FullName}.{property.Name} has [DataField] but not both a getter and a setter, can't be sent.");
                Add(attribute.Tag, property.PropertyType, property.GetValue, property.SetValue, property.Name);
            }
        }

        return members.Values.OrderBy(m => m.Tag, StringComparer.Ordinal).ToList();
    }
}
