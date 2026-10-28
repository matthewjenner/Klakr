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

    private bool IsInterleaved => InterleavePeriod >= 2 && Children.Count >= 2;

    public async Task ExecuteAsync(ExecutionContext ctx, CancellationToken ct)
    {
        foreach (ScheduledStep scheduled in Schedule())
        {
            ct.ThrowIfCancellationRequested();
            await scheduled.Step.ExecuteAsync(ctx, ct);
        }
    }

    /// <summary>
    /// The order this loop runs its children in, one entry per child execution, tagged with the
    /// pass (or cascade cycle) it belongs to. Infinite for an unbounded loop - enumerate lazily.
    /// This is the single source of truth for scheduling: <see cref="ExecuteAsync"/> runs it and
    /// the editor's preview reads it, so the two cannot disagree.
    /// </summary>
    public IEnumerable<ScheduledStep> Schedule()
    {
        if (Children.Count == 0)
            yield break;

        IStep? pinned = null;
        IReadOnlyList<IStep> body = Children;
        if (IsInterleaved)
        {
            bool pinBottom = Ordering == SequenceType.ReversePriority;
            pinned = pinBottom ? Children[^1] : Children[0];
            body = pinBottom ? Children.Take(Children.Count - 1).ToList() : Children.Skip(1).ToList();
        }

        IReadOnlyList<(IStep Step, int Reps)> slots = PassSlots(body);

        // The pinned child runs ahead of every (period - 1) base slots. The counter lives across
        // passes so the rhythm carries on: a per-pass reset could fire the pin twice in a row at
        // the seam. It starts "due" so the pinned child opens the pattern.
        int sincePinned = int.MaxValue;
        for (int pass = 0; NotDone(pass); pass++)
        {
            foreach ((IStep step, int reps) in slots)
            {
                if (pinned is not null)
                {
                    if (sincePinned >= InterleavePeriod - 1)
                    {
                        yield return new ScheduledStep(pass, pinned, IsPinned: true);
                        sincePinned = 0;
                    }
                    sincePinned++;
                }

                // A burst group is one slot, so the pinned child never splits a burst.
                for (int r = 0; r < reps; r++)
                    yield return new ScheduledStep(pass, step, IsPinned: false);
            }
        }
    }

    /// <summary>
    /// How many passes before the schedule repeats exactly - 1, unless an interleave rhythm
    /// does not line up with the pass length, in which case it is the passes until it does
    /// (e.g. 3 slots per pass with the pin every 2nd slot repeats after 2 passes).
    /// </summary>
    public int PassesUntilRepeat()
    {
        if (!IsInterleaved)
            return 1;

        int slotsPerPass = PassSlots(Children.Count - 1).Count;
        int pinEvery = InterleavePeriod - 1;
        return pinEvery / Gcd(slotsPerPass, pinEvery);
    }

    /// <summary>One pass (or cascade cycle) over <paramref name="body"/>, as slots.</summary>
    private IReadOnlyList<(IStep Step, int Reps)> PassSlots(IReadOnlyList<IStep> body)
        => PassSlots(body.Count).Select(s => (body[s.Index], s.Reps)).ToList();

    private IReadOnlyList<(int Index, int Reps)> PassSlots(int n)
    {
        var slots = new List<(int Index, int Reps)>();
        switch (Ordering)
        {
            case SequenceType.Priority:
            case SequenceType.ReversePriority:
                // A cascading priority list. Each cycle grows: the first child, then the first
                // two, then the first three, ... up to all of them - so the top child runs every
                // pass and the bottom child only on the deepest. ReversePriority cascades from
                // the bottom up.
                bool reverse = Ordering == SequenceType.ReversePriority;
                for (int depth = 1; depth <= n; depth++)
                    for (int i = 0; i < depth; i++)
                        slots.Add((reverse ? n - 1 - i : i, 1));
                break;
            case SequenceType.Burst:
                int reps = Math.Max(1, BurstCount);
                for (int i = 0; i < n; i++)
                    slots.Add((i, reps));
                break;
            default:
                for (int i = 0; i < n; i++)
                    slots.Add((i, 1));
                break;
        }
        return slots;
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);

    /// <summary>True while another pass/cycle is allowed - always, for an unbounded loop.</summary>
    private bool NotDone(int completed) => Iterations is not { } max || completed < max;
}

/// <summary>
/// One child execution in a <see cref="LoopStep.Schedule"/>: which pass it belongs to, the
/// step, and whether it is the interleave's pinned child.
/// </summary>
public readonly record struct ScheduledStep(int Pass, IStep Step, bool IsPinned);
