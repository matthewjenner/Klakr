using Klakr.Core.Input;
using Klakr.Core.Steps;

namespace Klakr.Core.Engine;

/// <summary>What a preview token stands for.</summary>
public enum PreviewTokenKind
{
    /// <summary>A key tap.</summary>
    Key,

    /// <summary>An if-key-held branch, shown as its watch key rather than expanded.</summary>
    Condition,

    /// <summary>A nested loop that never ends: the run stays inside it from here on.</summary>
    RepeatsForever,
}

/// <summary>One item in a preview row. <see cref="Key"/> is unused for <see cref="PreviewTokenKind.RepeatsForever"/>.</summary>
public readonly record struct PreviewToken(PreviewTokenKind Kind, Key Key, bool IsPinned);

/// <summary>One root iteration (pass or cascade cycle) of the sequence.</summary>
public sealed record PreviewIteration(int Number, IReadOnlyList<PreviewToken> Tokens, bool Truncated);

/// <summary>
/// Flattens a sequence into the keys it presses, one row per root iteration, without running it.
/// Built on <see cref="LoopStep.Schedule"/>, so it shows exactly the order the engine uses.
/// Delays are left out (timing is jittered anyway); if-key-held branches show as their watch key,
/// since which side runs depends on what is held at the time.
/// </summary>
public static class SequencePreview
{
    /// <summary>Never show fewer iterations than this, even when one already covers the pattern.</summary>
    public const int MinIterations = 5;

    /// <summary>Tokens per row before it is cut short (a nested loop can make a row very long).</summary>
    public const int MaxTokensPerIteration = 300;

    // Steps visited per row before giving up - catches nested loops of delays or empty loops
    // that would otherwise be walked forever without producing a token.
    private const int MaxVisitsPerIteration = 5000;

    /// <summary>
    /// Shows <see cref="MinIterations"/> iterations, or one full cycle of the pattern if that is
    /// longer (an interleave whose rhythm does not line up with the iteration length takes several
    /// iterations to come back round). Stops early if a nested loop never ends.
    /// </summary>
    public static IReadOnlyList<PreviewIteration> Build(LoopStep root)
    {
        int count = Math.Max(MinIterations, root.PassesUntilRepeat());
        if (root.Iterations is { } fixedCount)
            count = Math.Min(count, fixedCount);

        var rows = new List<PreviewIteration>();
        Row? row = null;
        foreach (ScheduledStep scheduled in root.Schedule())
        {
            if (scheduled.Pass >= count)
                break;

            if (row is null || row.Pass != scheduled.Pass)
            {
                if (row is not null)
                    rows.Add(row.ToIteration());
                row = new Row(scheduled.Pass);
            }

            row.Expand(scheduled.Step, scheduled.IsPinned);
            if (row.Stuck)
                break; // the run never leaves this nested loop, so there is no next iteration
        }

        if (row is not null)
            rows.Add(row.ToIteration());
        return rows;
    }

    /// <summary>Accumulates one iteration's tokens, expanding nested steps within a budget.</summary>
    private sealed class Row(int pass)
    {
        private readonly List<PreviewToken> _tokens = [];
        private int _visits;
        private bool _truncated;

        public int Pass { get; } = pass;

        /// <summary>True once an infinite nested loop has been entered.</summary>
        public bool Stuck { get; private set; }

        public PreviewIteration ToIteration() => new(Pass + 1, _tokens, _truncated);

        public void Expand(IStep step, bool pinned)
        {
            if (_truncated || Stuck)
                return;
            if (++_visits > MaxVisitsPerIteration)
            {
                _truncated = true;
                return;
            }

            switch (step)
            {
                case KeyTapStep tap:
                    Add(new PreviewToken(PreviewTokenKind.Key, tap.Key, pinned));
                    break;
                case ConditionalBranchStep branch:
                    Add(new PreviewToken(PreviewTokenKind.Condition, branch.WatchKey, pinned));
                    break;
                case LoopStep loop:
                    ExpandLoop(loop, pinned);
                    break;
                // DelayStep and anything else press no keys.
            }
        }

        private void ExpandLoop(LoopStep loop, bool pinned)
        {
            // An unbounded nested loop traps the run: show one full cycle of it, then say so.
            int? stopAt = loop.Iterations is null ? loop.PassesUntilRepeat() : null;
            foreach (ScheduledStep inner in loop.Schedule())
            {
                if (stopAt is { } n && inner.Pass >= n)
                {
                    _tokens.Add(new PreviewToken(PreviewTokenKind.RepeatsForever, Key.None, pinned));
                    Stuck = true;
                    return;
                }

                Expand(inner.Step, pinned || inner.IsPinned);
                if (_truncated || Stuck)
                    return;
            }
        }

        private void Add(PreviewToken token)
        {
            if (_tokens.Count >= MaxTokensPerIteration)
            {
                _truncated = true;
                return;
            }
            _tokens.Add(token);
        }
    }
}
