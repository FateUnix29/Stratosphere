using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Sandbox;

[RegisterSystem, UpdatesAfter(typeof(ThrowSystem), typeof(EnemyAISystem), typeof(RegenSystem))]
[ParallelSystem(Writes=[typeof(HealthComponent), typeof(RegenComponent)])]
public sealed class HealthSystem : EntitySystem
{
    public override void Initialize()
        => SubscribeLocalEvent<HealthComponent, DamageEvent>(OnDamage);

    private void OnDamage(Entity<HealthComponent> ent, ref DamageEvent args)
    {
        /* have to change the actual value, cant use a var */
        ent.Comp.Hp -= args.Amount;

        if (TryComp<RegenComponent>(ent, out var regen))
            regen.LastDamage = World.CurTick;
    }

    public override void Update(float deltaTime)
    {
        foreach (var (uid, health) in Query<HealthComponent>().ToArray())
        {
            if (health.Hp > 0) continue;

            var death = new DeathEvent();
            Commands.Raise(uid, death);
            Commands.Destroy(uid);
        }
    }
}

[RegisterSystem, ParallelSystem(Reads=[typeof(RegenComponent)], Writes=[typeof(HealthComponent)])]
public sealed class RegenSystem : EntitySystem
{
    public override void Update(float deltaTime)
    {
        foreach (var (_, health, regen) in Query<HealthComponent, RegenComponent>())
        {
            ulong quietFor = World.CurTick.Value - regen.LastDamage.Value;
            if (quietFor > (ulong) regen.Delay)
                health.Hp = Math.Min(health.MaxHp, health.Hp + regen.Amount);
        }
    }
}
