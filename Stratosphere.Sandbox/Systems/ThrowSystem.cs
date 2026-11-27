using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Sandbox;

[RegisterSystem, UpdatesAfter(typeof(HandSystem))]
[ParallelSystem(Reads=[typeof(HealthComponent)], Writes=[typeof(PositionComponent), typeof(ThrowableComponent), typeof(ItemComponent), typeof(PlayerComponent), typeof(SolidComponent)])]
public sealed class ThrowSystem : EntitySystem
{
    [Dependency] private readonly GameStateSystem _state = null!;
    [Dependency] private readonly CellIndexSystem _cells = null!;

    public override void Initialize()
        => SubscribeLocalEvent<ThrowableComponent, ThrowEvent>(OnThrow);

    private void OnThrow(Entity<ThrowableComponent> item, ref ThrowEvent args)
    {
        if (!TryComp<FacingComponent>(args.User, out var facing)) return;

        var thrown = item.Comp;
        thrown.DirX = facing.X;
        thrown.DirY = facing.Y;
        thrown.TimeRemaining = thrown.MaxDistance;
        thrown.HasBeenThrown = true;

        if (TryComp<ItemComponent>(item, out var held)) held.Hand = EntityUid.INVALID;
        if (TryComp<PlayerComponent>(args.User, out var player) && player.HeldItem == item.Owner)
            player.HeldItem = EntityUid.INVALID;
        _cells.Invalidate();

        if (TryComp<PositionComponent>(item, out var position))
            TryHit(item, thrown, position.X, position.Y);
    }

    public override void Update(float deltaTime)
    {
        foreach (var (item, thrown, position) in Query<ThrowableComponent, PositionComponent>().ToArray())
        {
            if (!thrown.HasBeenThrown) continue;

            int x = position.X + thrown.DirX;
            int y = position.Y + thrown.DirY;

            if (thrown.TimeRemaining <= 0 || !_state.InBounds(x, y))
            {
                Commands.Destroy(item);
                continue;
            }

            if (TryHit(item, thrown, x, y)) continue;

            position.X = x;
            position.Y = y;
            thrown.TimeRemaining--;
            _cells.Invalidate();
        }
    }

    private bool TryHit(EntityUid item, ThrowableComponent thrown, int x, int y)
    {
        var target = _cells.SolidAt(x, y, item);
        if (!target.IsValid()) return false;

        if (HasComp<HealthComponent>(target) && !HasComp<PlayerComponent>(target))
        {
            var damage = new DamageEvent { Amount = thrown.ThrowDamage, Source = item };
            Commands.Raise(target, damage);
        }

        Commands.Destroy(item);
        return true;
    }
}
