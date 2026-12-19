using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.Networking;

namespace Stratosphere.Core.ECS.Components;

[RegisterComponent]
[NetworkedComponent]
public sealed partial class MetadataComponent : Component, ICustomReplication
{
    /* This RobustToolbox inspired stuff looks weird at first, but it's pretty clever.
       What we're doing here is allowing for individual entities to have different names, instead of being locked to the name the prototype provides. */
    [DataField("name")] public string? _entityName;
    [DataField("desc")] public string? _entityDesc;
    internal EntityPrototype? _entityPrototype;

    public string EntityName
    {
        get
        {
            if (_entityName == null)
            {
                if (_entityPrototype != null && _entityPrototype.DisplayName != null) return _entityPrototype.DisplayName;
                return string.Empty;
            }
            return _entityName;
        }
    }

    public string EntityDescription
    {
        get
        {
            if (_entityDesc == null)
            {
                if (_entityPrototype != null && _entityPrototype.Description != null) return _entityPrototype.Description;
                return string.Empty;
            }
            return _entityDesc;
        }
    }

    public string EntityPrototype
    {
        get
        {
            if (_entityPrototype != null) return _entityPrototype.ID;
            return string.Empty;
        }
    }

    /* Currently, this component is only used to store per-entity name and description information. */

    /* Prototype isn't a data field, so a client would otherwise forget where it came from (as well as what it's called when nothing overrides it). */
    void ICustomReplication.WriteState(NetWriter writer, World world) => writer.WriteString(_entityPrototype?.ID ?? "");
    void ICustomReplication.ReadState(NetReader reader, World world)
    {
        var id = reader.ReadString();
        _entityPrototype = id.Length > 0 && world.Prototypes.TryIndex(id, out var prototype) ? prototype : null;
    }
}
