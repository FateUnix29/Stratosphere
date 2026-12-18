using Stratosphere.Core.ECS;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Stratosphere.Core.ECS.Prototypes;

namespace Stratosphere.Core.Networking;

/// <summary>
/// A registry of every networked component, and the ID that each and every one of them go by on the connection.
/// Server and client will build one each from their own component factory.
/// If the two come out different, their hashes will differ, and state from one shouldn't be applied to the other.
/// </summary>
public sealed class NetworkRegistry
{
    internal sealed class Entry
    {
        public required ushort Id { get; init; }
        public required Type Type { get; init; }
        public required string Name { get; init; }
        public required List<NetMember> Members { get; init; }
        public required bool Custom { get; init; }
        /* yeah so don't try to parse this next line */
        public string Signature => $"{Name}{{{string.Join(";",Members.Select(m=>$"{m.Tag}:{m.Codec.Signature}"))}}}{(Custom?"+custom":"")}";
    }

    private readonly Dictionary<Type, Entry> _byType = new();
    private readonly Entry[] _byId;

    public ulong Hash { get; }

    public int Count => _byId.Length;

    public NetworkRegistry(ComponentFactory factory)
    {
        var networked = new List<(string Name, Type Type)>();
        foreach (var name in factory.Names)
            if (factory.TryGetType(name, out var type) && type.GetCustomAttribute<NetworkedComponentAttribute>() != null)
                networked.Add((name,type));

        if (networked.Count > ushort.MaxValue) throw new InvalidOperationException("Too many networked components for a 16-bit ID. May have to revise the engine's networking system.");

        _byId = new Entry[networked.Count];
        var text = new StringBuilder();
        for (int i = 0; i < networked.Count; i++)
        {
            var (name,type) = networked[i];
            var members = TypeCodecs.MembersOf(type);
            foreach (var member in members)
            {
                try { member.Codec = TypeCodecs.For(member.Type); }
                catch (NotSupportedException e) { throw new NotSupportedException($"{type.Name}.{member.Tag} can't be networked. {e.Message}", e); }
            }

            var entry = new Entry { Id = (ushort)(i+1), Type = type, Name = name, Members = members, Custom = typeof(ICustomReplication).IsAssignableFrom(type) };
            _byId[i] = entry;
            _byType.Add(type,entry);
            text.Append(entry.Id).Append(';').Append(entry.Signature).Append('\n');
        }

        Hash = BitConverter.ToUInt64(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())), 0);
    }

    public bool IsNetworked(Type type) => _byType.ContainsKey(type);

    public bool TryGetId(Type type, out ushort id)
    {
        if (_byType.TryGetValue(type, out var entry)) { id = entry.Id; return true; }
        id = 0; return false;
    }

    internal IReadOnlyList<Entry> Entries => _byId;
    internal Entry? Find(Type type) => _byType.GetValueOrDefault(type);
    internal Entry? Find(ushort id) => id >= 1 && id <= _byId.Length ? _byId[id - 1] : null;

    internal void Write(Entry entry, NetWriter writer, IComponent component, World world)
    {
        foreach (var member in entry.Members) member.Codec.Write(writer, member.Get(component));
        if (component is ICustomReplication custom) custom.WriteState(writer, world);
    }

    internal void Read(Entry entry, NetReader reader, IComponent component, World world)
    {
        foreach (var member in entry.Members) member.Set(component, member.Codec.Read(reader));
        if (component is ICustomReplication custom) custom.ReadState(reader, world);
    }
}
