using System.Numerics;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.Maths;
using Stratosphere.Core.Networking;

namespace Stratosphere.Core.ECS.Components;

[RegisterComponent]
[NetworkedComponent]
public sealed partial class TransformComponent : Component, ICustomReplication
{
    /// <summary>
    /// Position local to parent's origin, in the parent's orientation.
    /// Without a parent, it is the offset from the center of <see cref="Cell"/> instead.
    /// </summary>
    [DataField("pos")] public Vector3d LocalPosition;

    /// <summary>
    /// Which cell of the world's octree this entity is in. It's only meaningful without a parent... Anything with a parent is placed by the parent, this kept at zero.
    /// Together with <see cref="LocalPosition"/>, the hope is that it makes a position that stays accurate no matter how far you are.
    /// </summary>
    [DataField("cell")] public CellCoord Cell;

    /// <summary>
    /// Orientation local to parent's orientation. Identity just matches parent's rotation.
    /// </summary>
    [DataField("rot")] public Quaternion LocalRotation = Quaternion.Identity;

    /// <summary>
    /// The 'parent' of this entity. What entity this one is attached to, if any.
    /// No parent means the "parent" is functionally the world the entity is in itself.
    /// </summary>
    public EntityUid Parent { get; internal set; } = EntityUid.INVALID;

    internal List<EntityUid>? _children;

    /// <summary>
    /// Entities directly attached to this one as 'children.' These entities have their Parent field set to this entity.
    /// </summary>
    public IReadOnlyList<EntityUid> Children => _children ?? (IReadOnlyList<EntityUid>)Array.Empty<EntityUid>();

    /// <summary> Who the server says the parent of this entity is. Exclusively modified by the replicator. Transform system handles resolving it. </summary>
    internal EntityUid _replicatedParent = EntityUid.INVALID;

    void ICustomReplication.WriteState(NetWriter writer, World world) => writer.WriteVarInt(Parent.Id);
    void ICustomReplication.ReadState(NetReader reader, World world) => _replicatedParent = new EntityUid(reader.ReadVarInt());

    public override IComponent Clone()
    {
        /* Due to shallowcopy logic, the base implementation would hand the new entity pointers to the parent and the children. To avoid this, we nullify. */
        var copy = (TransformComponent)base.Clone();
        copy.Parent = EntityUid.INVALID;
        copy._children = null;
        copy._replicatedParent = EntityUid.INVALID;
        return copy;
    }
}
