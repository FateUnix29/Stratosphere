using System.Numerics;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Events;
using Stratosphere.Core.Maths;

namespace Stratosphere.Core.ECS.Systems;

[RegisterSystem]
public sealed class TransformSystem : EntitySystem
{
    private const int MaxDepth = 4096; /* anything that got this fucking deep is a loop. */
    private const int WarningDepth = 1024; /* warning log because this is concerning and potentially bad for performance. */

    public override void Initialize()
    {
        SubscribeLocalEvent<TransformComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<TransformComponent, ComponentStateApplied>(OnStateApplied);
    }

    private void OnStateApplied(Entity<TransformComponent> ent, ref ComponentStateApplied args)
    {
        var wanted = ent.Comp._replicatedParent;
        if (wanted == ent.Comp.Parent) return;
        if (wanted.IsValid() && !TryComp<TransformComponent>(wanted, out _)) return; /* not yet here. next state. */
        SetParent(ent, wanted, keepWorldPose: false); /* state's position already local... */
    }

    private void OnShutdown(Entity<TransformComponent> ent, ref ComponentShutdown args)
    {
        var transform = ent.Comp; /* just make a new variable so the old code still works... */
        if (transform._children is { Count: > 0 })
            foreach (var child in transform._children.ToArray())
                Del(child); /* ruthlessly murder children */

        if (transform.Parent.IsValid() && TryComp<TransformComponent>(transform.Parent, out var parent))
            parent._children?.Remove(ent); /* fuck yes implicit casting */

        transform.Parent = EntityUid.INVALID;
    }

    public override void Update(float deltaTime)
    {
        foreach (var (_, transform) in Query<TransformComponent>())
        {
            if (transform.Parent.IsValid()) continue;
            var local = transform.LocalPosition;

            if (Math.Abs(local.X) < WorldGrid.HalfCell &&
                Math.Abs(local.Y) < WorldGrid.HalfCell &&
                Math.Abs(local.Z) < WorldGrid.HalfCell) continue;

            var normalized = new WorldPosition(transform.Cell, local).Normalized();
            (transform.Cell, transform.LocalPosition) = (normalized.Cell, normalized.Local);
            Dirty(transform);
        }
    }

    /// <summary> Where a thing is, as well as its orientation, hopefully without losing accuracy to distance. </summary>
    public (WorldPosition Position, Quaternion Rotation) GetExactPose(EntityUid entity)
    {
        var (position, rotation, top) = Walk(entity, EntityUid.INVALID);
        return (new WorldPosition(Transform(top).Cell, position).Normalized(), rotation);
    }

    /// <summary>
    /// Where a thing is, as well as its orientation. However, this returns the raw doubles. As a result, going far will cause precision loss. Try to avoid.
    /// Instead, use <see cref="GetExactPose"/> or <see cref="GetRelativePose"/>.
    /// </summary>
    public (Vector3d Position, Quaternion Rotation) GetWorldPose(EntityUid entity)
    {
        var (position, rotation) = GetExactPose(entity);
        return (position.ToMeters(), rotation);
    }

    public Vector3d GetWorldPosition(EntityUid entity) => GetWorldPose(entity).Position;
    public Quaternion GetWorldRotation(EntityUid entity) => GetWorldPose(entity).Rotation;

    public (Vector3d Position, Quaternion Rotation) GetRelativePose(EntityUid observer, EntityUid target)
    {
        if (observer == target) return (Vector3d.Zero, Quaternion.Identity);

        var shared = FindSharedAncestor(observer, target);
        if (shared.IsValid())
        {
            var (op, orot) = PoseIn(observer, shared);
            var (tp, trot) = PoseIn(target, shared);
            return Relate(op, orot, tp, trot, Vector3d.Zero);
        }

        /* Mmm. Separate trees. Suboptimal. */
        var (observerPosition, observerRotation, observerRoot) = Walk(observer, EntityUid.INVALID);
        var (targetPosition, targetRotation, targetRoot) = Walk(target, EntityUid.INVALID);
        var cells = (Transform(targetRoot).Cell - Transform(observerRoot).Cell).ToMeters();
        return Relate(observerPosition, observerRotation, targetPosition, targetRotation, cells);
    }

    public double GetDistance(EntityUid a, EntityUid b) => GetRelativePose(a,b).Position.Magnitude;

    public void SetExactPose(EntityUid entity, WorldPosition position, Quaternion rotation)
    {
        var transform = Transform(entity);
        position = position.Normalized();

        if (!transform.Parent.IsValid())
        {
            transform.Cell = position.Cell;
            transform.LocalPosition = position.Local;
            transform.LocalRotation = rotation;
            Dirty(transform);
            return;
        }

        var (parentPosition, parentRotation) = GetExactPose(transform.Parent);
        var inverse = Quaternion.Conjugate(parentRotation);
        transform.LocalPosition = Vector3d.Rotate(inverse, position - parentPosition);
        transform.LocalRotation = Quaternion.Concatenate(rotation, inverse);
        Dirty(transform);
    }

    public void SetWorldPose(EntityUid entity, Vector3d position, Quaternion rotation)
        => /* JUST KIDDING!!! SetExactPose inside. */ SetExactPose(entity, WorldPosition.FromMeters(position), rotation);

    public void SetWorldPosition(EntityUid entity, Vector3d position) => SetWorldPose(entity, position, GetWorldRotation(entity));

    public void SetParent(EntityUid child, EntityUid newParent, bool keepWorldPose = true)
    {
        var transform = Transform(child);
        if (transform.Parent == newParent) return;

        if (newParent.IsValid())
        {
            if (!TryComp<TransformComponent>(newParent, out _)) throw new InvalidOperationException($"Can't parent {child} to {newParent} because where the fuck is the parent's transform.");
            if (newParent == child || IsDescendantOf(newParent, child)) throw new InvalidOperationException($"Can't parent {child} to itself (or an descendant of itself).");
        }

        var (worldPosition, worldRotation) = GetExactPose(child);

        if (transform.Parent.IsValid() && TryComp<TransformComponent>(transform.Parent, out var oldParent))
            oldParent._children?.Remove(child);

        transform.Parent = newParent;
        transform.Cell = CellCoord.Zero; /* Cell only means something for roots. */
        Dirty(transform);

        if (newParent.IsValid())
        {
            var newParentTransform = Transform(newParent);
            (newParentTransform._children ??= new()).Add(child);
        }

        if (keepWorldPose)
            SetExactPose(child, worldPosition, worldRotation);
    }

    public void Detach(EntityUid entity, bool keepWorldPose = true) => SetParent(entity, EntityUid.INVALID, keepWorldPose);

    public bool IsDescendantOf(EntityUid entity, EntityUid ancestor)
    {
        if (!TryComp<TransformComponent>(entity, out var transform)) return false; /* ???? */
        var parent = transform.Parent;

        for (int depth = 0; parent.IsValid() && depth <= MaxDepth; depth++)
        {
            if (parent == ancestor) return true;
            if (!TryComp<TransformComponent>(parent, out var up)) return false;
            parent = up.Parent;
        }

        return false;
    }

    private (Vector3d Position, Quaternion Rotation, EntityUid Top) Walk(EntityUid entity, EntityUid stop)
    {
        var transform = Transform(entity);
        var position = transform.LocalPosition;
        var rotation = transform.LocalRotation;

        var top = entity;
        var parent = transform.Parent;
        for (int depth = 0; parent.IsValid() && parent != stop; depth++)
        {
            if (depth > MaxDepth) throw new InvalidOperationException($"Transform hierarchy above {entity} is cyclic or absurdly deep.");
            if (depth > WarningDepth) Log.Warning($"Depth {depth} (for the transform hierarchy above {entity}) is above warning threshold {WarningDepth}. Whatever you've done, it's created a very deep hierarchy. Fix it.");
            var up = Transform(parent);

            /* To move from child to parent space, turn the way the parent is turned, then shift by where it is. */
            position = up.LocalPosition + Vector3d.Rotate(up.LocalRotation, position);
            /* Then concatenate in a-then-b, which is important, for the parent's rotation has to come out first. */
            rotation = Quaternion.Concatenate(rotation, up.LocalRotation);
            top = parent;
            parent = up.Parent;
        }

        return (position, rotation, top);
    }

    /// <summary> Pose of <paramref name="entity"/>, relative to the frame of <paramref name="ancestor"/>. </summary>
    private (Vector3d Position, Quaternion Rotation) PoseIn(EntityUid entity, EntityUid ancestor)
    {
        if (entity == ancestor) return (Vector3d.Zero, Quaternion.Identity);
        var (position, rotation, _) = Walk(entity, ancestor);
        return (position, rotation);
    }

    /// <summary> Closest entity that both entities are under (or are). INVALID if they're in different trees. </summary>
    private EntityUid FindSharedAncestor(EntityUid a, EntityUid b)
    {
        var chain = new HashSet<EntityUid>();
        var current = a;
        for (int depth = 0; current.IsValid(); depth++)
        {
            if (depth > MaxDepth) throw new InvalidOperationException($"Transform hierarchy above {a} is cyclic or absurdly deep.");
            if (depth > WarningDepth) Log.Warning($"Depth {depth} (for the transform hierarchy above {a}) is above warning threshold {WarningDepth}. Whatever you've done, it's created a very deep hierarchy. Fix it.");
            chain.Add(current);
            current = Transform(current).Parent;
        }

        current = b;
        for (int depth = 0; current.IsValid(); depth++)
        {
            if (depth > MaxDepth) throw new InvalidOperationException($"Transform hierarchy above {b} is cyclic or absurdly deep.");
            if (depth > WarningDepth) Log.Warning($"Depth {depth} (for the transform hierarchy above {b}) is above warning threshold {WarningDepth}. Whatever you've done, it's created a very deep hierarchy. Fix it.");
            if (chain.Contains(current)) return current;
            current = Transform(current).Parent;
        }

        return EntityUid.INVALID;
    }

    private static (Vector3d Position, Quaternion Rotation) Relate(Vector3d observerPosition, Quaternion observerRotation, Vector3d targetPosition, Quaternion targetRotation, Vector3d extra)
    {
        var inverse = Quaternion.Conjugate(observerRotation);
        return (Vector3d.Rotate(inverse, (targetPosition - observerPosition) + extra), Quaternion.Concatenate(targetRotation, inverse));
    }
}
