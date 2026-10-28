using Klakr.Core.Engine;

namespace Klakr.App.ViewModels;

/// <summary>One chip in the sequence preview. The flags drive the chip's style classes.</summary>
public sealed record PreviewChip(string Text, bool IsPinned, bool IsCondition, bool IsMarker)
{
    public static PreviewChip From(PreviewToken token) => token.Kind switch
    {
        PreviewTokenKind.Condition => new($"if {KeyDisplay.Format(token.Key)}?", token.IsPinned, IsCondition: true, IsMarker: false),
        PreviewTokenKind.RepeatsForever => new("repeats forever", token.IsPinned, IsCondition: false, IsMarker: true),
        _ => new(KeyDisplay.Format(token.Key), token.IsPinned, IsCondition: false, IsMarker: false),
    };

    public static PreviewChip Marker(string text) => new(text, IsPinned: false, IsCondition: false, IsMarker: true);
}

/// <summary>One iteration of the sequence preview: its number and the keys it presses.</summary>
public sealed record SequencePreviewRow(string Label, IReadOnlyList<PreviewChip> Chips)
{
    public static SequencePreviewRow From(PreviewIteration iteration)
    {
        List<PreviewChip> chips = iteration.Tokens.Select(PreviewChip.From).ToList();
        if (chips.Count == 0)
            chips.Add(PreviewChip.Marker("(no keys)"));
        if (iteration.Truncated)
            chips.Add(PreviewChip.Marker("..."));
        return new SequencePreviewRow(iteration.Number.ToString(), chips);
    }
}
