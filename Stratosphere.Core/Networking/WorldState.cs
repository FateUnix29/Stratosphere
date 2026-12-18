using Stratosphere.Core.ECS;

namespace Stratosphere.Core.Networking;

public readonly record struct ComponentState(ushort Id, ReadOnlyMemory<byte> Data);

public sealed class EntityState
{
    public EntityUid Uid { get; init; }
    public List<ComponentState> Changed { get; } = new();
    public List<ushort> Removed { get; } = new();
}

public sealed class WorldState
{
    public ulong RegistryHash { get; init; }
    public GameTick From { get; init; }
    public GameTick To { get; init; }
    public bool Full { get; init; }

    public List<EntityState> Entities { get; } = new();
    public List<EntityUid> Deleted { get; } = new();

    public void Write(NetWriter writer)
    {
        writer.WriteUInt64(RegistryHash);
        writer.WriteVarUInt(From.Value);
        writer.WriteVarUInt(To.Value);
        writer.WriteBool(Full);

        writer.WriteVarUInt((ulong) Entities.Count);
        foreach (var entity in Entities)
        {
            writer.WriteVarInt(entity.Uid.Id);
            writer.WriteVarUInt((ulong) entity.Changed.Count);
            foreach (var component in entity.Changed) { writer.WriteVarUInt(component.Id); writer.WriteBytes(component.Data.Span); }
            writer.WriteVarUInt((ulong) entity.Removed.Count);
            foreach (var id in entity.Removed) writer.WriteVarUInt(id);
        }

        writer.WriteVarUInt((ulong) Deleted.Count);
        foreach (var uid in Deleted) writer.WriteVarInt(uid.Id);
    }

    public static WorldState Read(NetReader reader)
    {
        var state = new WorldState
        {
            RegistryHash = reader.ReadUInt64(),
            From = new GameTick(reader.ReadVarUInt()),
            To = new GameTick(reader.ReadVarUInt()),
            Full = reader.ReadBool()
        };

        for (int i = 0, n = reader.ReadCount(); i < n; i++)
        {
            var entity = new EntityState { Uid = new EntityUid(reader.ReadVarInt()) };
            for (int c = 0, m = reader.ReadCount(); c < m; c++)
            {
                var id = reader.ReadVarUInt();
                if (id > ushort.MaxValue) throw new NetDecodeException($"Component id {id} is out of range.");
                entity.Changed.Add(new ComponentState((ushort) id, reader.ReadBytes()));
            }
            for (int c = 0, m = reader.ReadCount(); c < m; c++)
            {
                var id = reader.ReadVarUInt();
                if (id > ushort.MaxValue) throw new NetDecodeException($"Component id {id} is out of range.");
                entity.Removed.Add((ushort) id);
            }
            state.Entities.Add(entity);
        }

        for (int i = 0, n = reader.ReadCount(); i < n; i++) state.Deleted.Add(new EntityUid(reader.ReadVarInt()));
        return state;
    }
}
