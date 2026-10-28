namespace Klakr.Core.Steps;

/// <summary>
/// Repeats its child steps. <see cref="Ordering"/> decides how children are scheduled; with a
/// fixed <see cref="Iterations"/> count the loop ends after that many passes (or cascade cycles,
/// for the priority orderings), otherwise it runs until the run is canceled. Loops may nest.
/// </summary>
public sealed record LoopStep : IStep
{
    /// <summary>
    /// Number of passes (Sequential / Burst) or cascade cycles (Priority / ReversePriority),
    /// or <c>null</c> to run until toggled off.
    /// </summary>
    public int? Iterations { get; init; }

    /// <summary>How children are scheduled. Defaults to <see cref="SequenceType.Sequential"/>.</summary>
    public SequenceType Ordering { get; init; } = SequenceType.Sequential;

    /// <summary>Repeats per child when <see cref="Ordering"/> is <see cref="SequenceType.Burst"/>.</summary>
    public int BurstCount { get; init; } = 1;

    /// <summary>
    /// Interleave period, or 0 (any value below 2) for off. When on, one child is pinned - the
    /// top one, or the bottom one for <see cref="SequenceType.ReversePriority"/> - and taken out
    /// of the base pattern. The base pattern runs as normal over the remaining children, and the
    /// pinned child runs in every <c>N</c>th slot: <c>1 2 1 3 1 4</c> for Sequential at period 2.
    /// For Burst a whole burst group is one slot (<c>1 222 1 333</c>). The rhythm carries on
    /// across passes. Ignored with fewer than two children.
    /// </summary>
    public int InterleavePeriod { get; init; }

    public IReadOnlyList<IStep> Children { get; init; } = [];

    public async Task ExecuteAsync(ExecutionContext ctx, CancellationToken ct)
    {
        if (Children.Count == 0)
            return;

        IReadOnlyList<IStep> body = Children;
        Interleaver? interleave = null;
        if (InterleavePeriod >= 2 && Children.Count >= 2)
        {
            bool pinBottom = Ordering == SequenceType.ReversePriority;
            IStep pinned = pinBottom ? Children[^1] : Children[0];
            body = pinBottom ? Children.Take(Children.Count - 1).ToList() : Children.Skip(1).ToList();
            interleave = new Interleaver(pinned, InterleavePeriod);
        }

        Task run = Ordering switch
        {
            SequenceType.Priority or SequenceType.ReversePriority => RunCascadeAsync(body, interleave, ctx, ct),
            SequenceType.Burst => RunBurstAsync(body, interleave, ctx, ct),
            _ => RunSequentialAsync(body, interleave, ctx, ct),
        };
        await run;
    }

    private async Task RunSequentialAsync(
        IReadOnlyList<IStep> body, Interleaver? interleave, ExecutionContext ctx, CancellationToken ct)
    {
        for (int pass = 0; NotDone(pass); pass++)
        {
            ct.ThrowIfCancellationRequested();
            foreach (IStep child in body)
            {
                if (interleave is not null)
                    await interleave.BeforeSlotAsync(ctx, ct);
                await child.ExecuteAsync(ctx, ct);
            }
        }
    }

    private async Task RunBurstAsync(
        IReadOnlyList<IStep> body, Interleaver? interleave, ExecutionContext ctx, CancellationToken ct)
    {
        int reps = Math.Max(1, BurstCount);
        for (int pass = 0; NotDone(pass); pass++)
        {
            foreach (IStep child in body)
            {
                // The whole burst group is one slot, so the pinned child never splits a burst.
                if (interleave is not null)
                    await interleave.BeforeSlotAsync(ctx, ct);
                for (int r = 0; r < reps; r++)
                {
                    ct.ThrowIfCancellationRequested();
                    await child.ExecuteAsync(ctx, ct);
                }
            }
        }
    }

    private async Task RunCascadeAsync(
        IReadOnlyList<IStep> body, Interleaver? interleave, ExecutionContext ctx, CancellationToken ct)
    {
        // A cascading priority list. Each cycle grows: the first child, then the first two,
        // then the first three, ... up to all of them - so the top child runs every pass and
        // the bottom child only on the deepest. ReversePriority cascades from the bottom up.
        int n = body.Count;
        bool reverse = Ordering == SequenceType.ReversePriority;

        for (int cycle = 0; NotDone(cycle); cycle++)
        {
            for (int depth = 1; depth <= n; depth++)
            {
                ct.ThrowIfCancellationRequested();
                for (int i = 0; i < depth; i++)
                {
                    int index = reverse ? n - 1 - i : i;
                    if (interleave is not null)
                        await interleave.BeforeSlotAsync(ctx, ct);
                    await body[index].ExecuteAsync(ctx, ct);
                }
            }
        }
    }

    /// <summary>True while another pass/cycle is allowed - always, for an unbounded loop.</summary>
    private bool NotDone(int completed) => Iterations is not { } max || completed < max;

    /// <summary>
    /// Runs the pinned child ahead of every <c>period - 1</c> base slots. One instance per
    /// <see cref="ExecuteAsync"/>, so the rhythm continues across passes instead of resetting
    /// (a reset could fire the pinned child twice in a row at a pass boundary).
    /// </summary>
    private sealed class Interleaver(IStep pinned, int period)
    {
        // Starts "due" so the pinned child opens the pattern.
        private int _sincePinned = int.MaxValue;

        public async Task BeforeSlotAsync(ExecutionContext ctx, CancellationToken ct)
        {
            if (_sincePinned >= period - 1)
            {
                await pinned.ExecuteAsync(ctx, ct);
                _sincePinned = 0;
            }
            _sincePinned++;
        }
    }
}
