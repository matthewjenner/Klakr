using CommunityToolkit.Mvvm.ComponentModel;
using Klakr.Core.Steps;

namespace Klakr.App.ViewModels.Steps;

/// <summary>Editor row for a <see cref="LoopStep"/> - has a nested, editable body.</summary>
public sealed partial class LoopStepViewModel : StepViewModel
{
    /// <summary>When true the loop repeats until toggled off (<c>Iterations == null</c>).</summary>
    [ObservableProperty]
    private bool _loopForever = true;

    [ObservableProperty]
    private int _iterations = 3;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBurst))]
    [NotifyPropertyChangedFor(nameof(InterleaveHint))]
    private SequenceType _ordering = SequenceType.Sequential;

    [ObservableProperty]
    private int _burstCount = 1;

    /// <summary>0 = off; otherwise the pinned child runs in every Nth slot.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InterleaveHint))]
    private int _interleavePeriod;

    public LoopStepViewModel(IEnumerable<IStep>? children = null)
    {
        Body = new StepListViewModel("Loop body", children);
        Body.Changed += RaiseChanged;
    }

    public StepListViewModel Body { get; }

    partial void OnOrderingChanged(SequenceType value) => RefreshPin();

    partial void OnInterleavePeriodChanged(int value) => RefreshPin();

    private void RefreshPin() => Body.SetInterleavePin(InterleaveChoices.PinFor(InterleavePeriod, Ordering));

    public override string Kind => "Loop";

    /// <summary>True when the burst count is relevant - drives field enablement in the editor.</summary>
    public bool IsBurst => Ordering == SequenceType.Burst;

    public IReadOnlyList<SequenceType> AllSequenceTypes => SequenceTypeChoices.All;

    public IReadOnlyList<int> AllInterleavePeriods => InterleaveChoices.All;

    /// <summary>Which body step the interleave pins, shown beside the picker.</summary>
    public string InterleaveHint => InterleaveChoices.PinnedHint(InterleavePeriod, Ordering);

    public override IStep ToStep() => new LoopStep
    {
        Iterations = LoopForever ? null : Math.Max(1, Iterations),
        Ordering = Ordering,
        BurstCount = Math.Max(1, BurstCount),
        InterleavePeriod = InterleavePeriod,
        Children = Body.ToSteps(),
    };

    public static LoopStepViewModel From(LoopStep step) => new(step.Children)
    {
        LoopForever = step.Iterations is null,
        Iterations = step.Iterations ?? 3,
        Ordering = step.Ordering,
        BurstCount = step.BurstCount > 0 ? step.BurstCount : 1,
        InterleavePeriod = step.InterleavePeriod >= 2 ? step.InterleavePeriod : 0,
    };
}
