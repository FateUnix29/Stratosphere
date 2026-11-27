using Stratosphere.Core.ECS;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Sandbox;

[RegisterSystem, ParallelSystem(Writes=[typeof(PositionComponent), typeof(FacingComponent)])]
public sealed class MovementSystem : EntitySystem
{
    [Dependency] private readonly GameStateSystem _state = null!;
    [Dependency] private readonly CellIndexSystem _cells = null!;

    public override void Initialize()
        => SubscribeLocalEvent<PositionComponent, MoveAttemptEvent>(OnMoveAttempt);

    private void OnMoveAttempt(Entity<PositionComponent> ent, ref MoveAttemptEvent args)
    {
        if (args.Dx == 0 && args.Dy == 0) return;

        var position = ent.Comp;
        if (TryComp<FacingComponent>(ent, out var facing))
        {
            facing.X = Math.Sign(args.Dx);
            facing.Y = Math.Sign(args.Dy);
        }

        int x = position.X + args.Dx;
        int y = position.Y + args.Dy;
        if (!_state.InBounds(x, y)) return;

        var blocker = _cells.SolidAt(x, y, ent);
        if (blocker.IsValid())
        {
            args.Blocker = blocker;
            return;
        }

        position.X = x;
        position.Y = y;
        args.Moved = true;
        _cells.Invalidate();
    }
}
