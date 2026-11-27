using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Sandbox;

[RegisterSystem, ParallelSystem(Reads=[typeof(PlayerComponent), typeof(ItemComponent), typeof(FacingComponent)], Writes=[typeof(PositionComponent)])]
public sealed class HandSystem : EntitySystem
{
    [Dependency] private readonly GameStateSystem _state = default!;
    [Dependency] private readonly CellIndexSystem _cells = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<PlayerComponent, UseEvent>(OnUse);
        SubscribeLocalEvent<PlayerComponent, DropEvent>(OnDrop);
    }

    public bool TryFrontCell(EntityUid holder, out int x, out int y)
    {
        x = y = 0;
        if (!TryComp<PositionComponent>(holder, out var position) || !TryComp<FacingComponent>(holder, out var facing))
            return false;

        x = position.X + facing.X;
        y = position.Y + facing.Y;
        return _state.InBounds(x, y);
    }

    private void OnUse(Entity<PlayerComponent> ent, ref UseEvent args)
    {
        var player = ent.Comp;
        if (player.HeldItem.IsValid())
        {
            var swing = new SwingEvent { User = ent };
            Commands.Raise(player.HeldItem, swing);

            var toss = new ThrowEvent { User = ent };
            Commands.Raise(player.HeldItem, toss);
            return;
        }

        if (!TryFrontCell(ent, out var x, out var y)) return;

        foreach (var candidate in _cells.At(x, y))
        {
            if (!TryComp<ItemComponent>(candidate, out var item)) continue;

            player.HeldItem = candidate;
            item.Hand = ent;
            _cells.Invalidate();
            return;
        }
    }

    private void OnDrop(Entity<PlayerComponent> ent, ref DropEvent args)
    {
        var player = ent.Comp;
        if (!player.HeldItem.IsValid()) return;

        if (TryComp<ItemComponent>(player.HeldItem, out var item))
            item.Hand = EntityUid.INVALID;

        player.HeldItem = EntityUid.INVALID;
        _cells.Invalidate();
    }

    public override void Update(float deltaTime)
    {
        foreach (var (holder, player) in Query<PlayerComponent>())
        {
            if (player.HeldItem.IsValid()
                && TryComp<PositionComponent>(player.HeldItem, out var itemPosition)
                && TryFrontCell(holder, out var x, out var y))
            {
                itemPosition.X = x;
                itemPosition.Y = y;
            }
        }
    }
}
