using Stratosphere.Core.ECS;

namespace Stratosphere.Core.Networking;


/// <summary>
/// Marks a component as one the server sends to clients.
/// Every DataField on it goes along, except those marked serverOnly.
/// Keep these components to data that can be copied (numbers, vectors, enums, strings, lists, nested data classes, EntityUid). Stray away from live handles.
/// Wherever one is written to, call Dirty afterward, or it won't know to replicate.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class NetworkedComponentAttribute : Attribute { }

public interface ICustomReplication
{
    void WriteState(NetWriter writer, World world);
    void ReadState(NetReader reader, World world);
}
