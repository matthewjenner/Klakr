using Klakr.Core.Steps;

namespace Klakr.App.ViewModels.Steps;

/// <summary>Interleave periods for the editor's pickers: 0 (off), then every 2nd to every 10th slot.</summary>
public static class InterleaveChoices
{
    public static IReadOnlyList<int> All { get; } = [0, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    /// <summary>"Off", "Every 2nd", "Every 3rd", ... for the dropdown.</summary>
    public static string Describe(int period) => period < 2 ? "Off" : $"Every {Ordinal(period)}";

    /// <summary>Which child gets pinned, for the hint beside the picker. Empty when off.</summary>
    public static string PinnedHint(int period, SequenceType ordering)
        => period < 2
            ? ""
            : ordering == SequenceType.ReversePriority
                ? "pins the bottom step"
                : "pins the top step";

    /// <summary>Mirrors <c>LoopStep</c>: the top child is pinned, or the bottom one for ReversePriority.</summary>
    public static InterleavePin PinFor(int period, SequenceType ordering)
        => period < 2
            ? InterleavePin.None
            : ordering == SequenceType.ReversePriority ? InterleavePin.Bottom : InterleavePin.Top;

    private static string Ordinal(int n) => n switch
    {
        2 => "2nd",
        3 => "3rd",
        _ => $"{n}th",
    };
}

/// <summary>Which end of a step list the interleave pins, if any. Drives the editor highlight.</summary>
public enum InterleavePin
{
    None,
    Top,
    Bottom,
}
