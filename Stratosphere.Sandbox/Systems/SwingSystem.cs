using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Sandbox;

[RegisterSystem, ParallelSystem(Reads=[typeof(HealthComponent), typeof(PlayerComponent)])]
public sealed class SwingSystem : EntitySystem
{
    [Dependency] private readonly CellIndexSystem _cells = null!;
    [Dependency] private readonly HandSystem _hands = null!;

    public override void Initialize()
        => SubscribeLocalEvent<SwingableComponent, SwingEvent>(OnSwing);

    private void OnSwing(Entity<SwingableComponent> item, ref SwingEvent args)
    {
        if (!_hands.TryFrontCell(args.User, out var x, out var y)) return;

        foreach (var target in _cells.At(x, y).ToArray())
        {
            if (!HasComp<HealthComponent>(target) || HasComp<PlayerComponent>(target)) continue;

            var damage = new DamageEvent { Amount = item.Comp.SwingDamage, Source = item };
            Commands.Raise(target, damage);
            args.Hit = true;
        }
    }
}