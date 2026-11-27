using System.Runtime.ExceptionServices;
using Stratosphere.Core.ECS.Prototypes;
using Stratosphere.Core.ECS.Components;
using Stratosphere.Core.ECS.Systems;

namespace Stratosphere.Core.ECS;

public sealed partial class World
{
    private int _parallelDepth;
    private SystemScheduler? _scheduler;
    private readonly Stack<CommandBuffer> _bufferPool = new();

    /// <summary>
    /// The most threads that'll be doing the World's work at the same time.
    /// 1 turns threading off, and while that's slower, it should produce identical results. Good for debugging.
    /// </summary>
    public int MaxParallelism { get; set; } = Math.Max(1, Environment.ProcessorCount);

    /// <summary>
    /// Decides whether or not to throw when a parallel system touches something it didn't ask to. Costs a tiny bit every component access.
    /// </summary>
    public bool CheckSystemAccess { get; set; } =
#if DEBUG
        true;
#else
        false;
#endif

    public bool InParallelSection => Volatile.Read(ref _parallelDepth) != 0;

    internal void EnterParallel() => Interlocked.Increment(ref _parallelDepth);
    internal void ExitParallel() => Interlocked.Decrement(ref _parallelDepth);

    private void ForbidInParallel(string operation)
    {
        if (Volatile.Read(ref _parallelDepth) != 0)
            throw new InvalidOperationException(
                $"{operation} cannot be directly carried out while systems run in parallel. Chances are, this is due to other threads being able to read the very things it'd change. "
                + "Instead, queue it so that it happens once the parallel work is over."
            );
    }

    internal void CheckAccess(Type component)
    {
        if (!CheckSystemAccess) return;

        var scope = AccessScope.Current;
        if (scope != null && !scope.Allows(component))
            throw new InvalidOperationException(
                $"{scope.SystemName} is a parallel system trying to read/write {component.Name}, which it did not declare. "
                + $"Please add it to [ParallelSystem(Reads = ..., Writes = ...)]. That way, the world's scheduler knows what it can run alongside."
            );
    }

    internal void FlushCommands()
    {
        for (int round = 0; ; round++)
        {
            bool any = false;
            for (int i = 0; i < _systems.Count; i++)
            {
                var buffer = _systems[i].CommandsBuffer;
                if (buffer.Count == 0) continue;

                any = true;
                buffer.Apply(this);
            }

            if (!any) return;
            if (round >= 128) throw new InvalidOperationException("Commands keep queueing more and more commands, 128 deep... Something is almost certainly looping.");
        }
    }

    internal void DiscardCommands() { foreach (var system in _systems) system.CommandsBuffer.Clear(); }

    internal IReadOnlyList<EntitySystem> Systems => _systems;

    private SystemScheduler Scheduler => _scheduler ??= SystemScheduler.Build(_systems);

    private CommandBuffer RentBuffer()
    { lock (_bufferPool) return _bufferPool.Count > 0 ? _bufferPool.Pop() : new CommandBuffer(); }

    private void ReturnBuffer(CommandBuffer buffer)
    { buffer.Clear(); lock (_bufferPool) _bufferPool.Push(buffer); }

    internal void RunChunked(int count, int chunkSize, CommandBuffer? into, Action<int, int, CommandBuffer?> body)
    {
        if (count == 0) return;
        if (chunkSize < 1) chunkSize = 1;

        int chunks = (count + chunkSize - 1) / chunkSize;
        CommandBuffer[]? buffers = null;

        if (into != null)
        {
            buffers = new CommandBuffer[chunks];
            for (int c = 0; c < chunks; c++) buffers[c] = RentBuffer();
        }

        var scope = AccessScope.Current;

        void Chunk(int c)
        {
            int start = c * chunkSize;
            int end = Math.Min(count, start+chunkSize);

            var previous = AccessScope.Current;
            AccessScope.Current = scope;
            try { body(start, end, buffers?[c]); }
            finally { AccessScope.Current = previous; }
        }
    
        EnterParallel();
        try
        {
            if (MaxParallelism > 1 && chunks > 1)
            {
                try { Parallel.For(0, chunks, new ParallelOptions { MaxDegreeOfParallelism = MaxParallelism }, Chunk); }
                catch (AggregateException e) when (e.InnerExceptions.Count > 0)
                { ExceptionDispatchInfo.Capture(e.InnerExceptions[0]).Throw(); }
            }
            else
            {
                for (int c = 0; c < chunks; c++) Chunk(c);
            }
        }
        finally { ExitParallel(); }

        if (buffers != null)
        {
            foreach (var buffer in buffers)
            {
                into!.AppendFrom(buffer);
                ReturnBuffer(buffer);
            }
        }
    }
}
