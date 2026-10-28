namespace Klakr.Core.Tests;

public sealed class PreviewTests
{
    private static LoopStep Root(SequenceType ordering, int interleave, params IStep[] children) => new()
    {
        Iterations = null,
        Ordering = ordering,
        InterleavePeriod = interleave,
        Children = children,
    };

    private static KeyTapStep Tap(Key key) => new() { Key = key };

    private static IEnumerable<Key> Keys(PreviewIteration row) => row.Tokens.Select(t => t.Key);

    [Fact]
    public void Shows_at_least_five_iterations()
    {
        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 0, Tap(Key.A), Tap(Key.B)));

        rows.Should().HaveCount(SequencePreview.MinIterations);
        rows.Select(r => r.Number).Should().Equal(1, 2, 3, 4, 5);
        rows.Should().AllSatisfy(r => Keys(r).Should().Equal(Key.A, Key.B));
    }

    [Fact]
    public void Each_row_is_one_cascade_cycle()
    {
        var rows = SequencePreview.Build(Root(SequenceType.Priority, 0, Tap(Key.A), Tap(Key.B), Tap(Key.C)));

        Keys(rows[0]).Should().Equal(Key.A, Key.A, Key.B, Key.A, Key.B, Key.C);
    }

    [Fact]
    public void Shows_one_full_interleave_cycle_when_it_is_longer_than_the_minimum()
    {
        // 5 base slots per pass with the pin every 6th slot (period 7): the rhythm lines back
        // up with the pass only after 6 passes.
        LoopStep root = Root(SequenceType.Sequential, 7,
            Tap(Key.A), Tap(Key.B), Tap(Key.C), Tap(Key.D), Tap(Key.E), Tap(Key.F));

        root.PassesUntilRepeat().Should().Be(6);
        SequencePreview.Build(root).Should().HaveCount(6);
    }

    [Fact]
    public void Interleave_rhythm_carries_across_rows_and_pinned_keys_are_flagged()
    {
        // Period 3 pins A ahead of every 2 base slots of B C D, carrying across rows:
        // row 1 = A B C A D, row 2 = B A C D.
        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 3, Tap(Key.A), Tap(Key.B), Tap(Key.C), Tap(Key.D)));

        Keys(rows[0]).Should().Equal(Key.A, Key.B, Key.C, Key.A, Key.D);
        Keys(rows[1]).Should().Equal(Key.B, Key.A, Key.C, Key.D);
        rows[0].Tokens.Where(t => t.IsPinned).Select(t => t.Key).Should().Equal(Key.A, Key.A);
    }

    [Fact]
    public void Delays_are_left_out_and_branches_show_their_watch_key()
    {
        var branch = new ConditionalBranchStep { WatchKey = Key.LeftShift, ThenSteps = [Tap(Key.Q)] };
        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 0,
            Tap(Key.A), new DelayStep { MinMs = 100, MaxMs = 200 }, branch));

        rows[0].Tokens.Should().Equal(
            new PreviewToken(PreviewTokenKind.Key, Key.A, false),
            new PreviewToken(PreviewTokenKind.Condition, Key.LeftShift, false));
    }

    [Fact]
    public void Finite_nested_loops_are_expanded_inline()
    {
        var inner = new LoopStep { Iterations = 2, Children = [Tap(Key.B), Tap(Key.C)] };

        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 0, Tap(Key.A), inner));

        Keys(rows[0]).Should().Equal(Key.A, Key.B, Key.C, Key.B, Key.C);
        rows.Should().HaveCount(SequencePreview.MinIterations);
    }

    [Fact]
    public void An_infinite_nested_loop_ends_the_preview_after_one_cycle_of_it()
    {
        var inner = new LoopStep { Iterations = null, Children = [Tap(Key.B)] };

        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 0, Tap(Key.A), inner, Tap(Key.C)));

        rows.Should().ContainSingle();
        rows[0].Tokens.Select(t => t.Kind).Should().Equal(
            PreviewTokenKind.Key, PreviewTokenKind.Key, PreviewTokenKind.RepeatsForever);
    }

    [Fact]
    public void Huge_nested_loops_are_cut_short_rather_than_hanging()
    {
        var inner = new LoopStep { Iterations = 1_000_000, Children = [Tap(Key.B)] };

        var rows = SequencePreview.Build(Root(SequenceType.Sequential, 0, inner));

        rows.Should().HaveCount(SequencePreview.MinIterations);
        rows[0].Truncated.Should().BeTrue();
        rows[0].Tokens.Should().HaveCount(SequencePreview.MaxTokensPerIteration);
    }

    [Fact]
    public void An_empty_sequence_has_no_rows()
    {
        SequencePreview.Build(Root(SequenceType.Sequential, 0)).Should().BeEmpty();
    }
}
