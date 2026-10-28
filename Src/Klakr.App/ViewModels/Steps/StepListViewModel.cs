using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klakr.Core.Steps;

namespace Klakr.App.ViewModels.Steps;

/// <summary>
/// An ordered, editable list of steps - the root sequence, a loop body, or a conditional branch.
/// Owns add / remove / reorder and keeps each child's <see cref="StepViewModel.Parent"/> current.
/// </summary>
public sealed partial class StepListViewModel : ObservableObject
{
    public StepListViewModel(string title, IEnumerable<IStep>? steps = null)
    {
        Title = title;
        if (steps is not null)
            Load(steps);
        // Subscribed after the initial load: building the list is not an edit.
        Items.CollectionChanged += (_, _) =>
        {
            RefreshPinned();
            RaiseChanged();
        };
    }

    private InterleavePin _pin;

    /// <summary>Highlights the step the owning loop's interleave pins. Display only.</summary>
    public void SetInterleavePin(InterleavePin pin)
    {
        _pin = pin;
        RefreshPinned();
    }

    /// <summary>Re-marks the pinned row - it moves when steps are added, removed or reordered.</summary>
    private void RefreshPinned()
    {
        // Interleave does nothing with fewer than two steps, so nothing is highlighted then.
        int pinned = Items.Count < 2
            ? -1
            : _pin switch
            {
                InterleavePin.Top => 0,
                InterleavePin.Bottom => Items.Count - 1,
                _ => -1,
            };
        for (int i = 0; i < Items.Count; i++)
            Items[i].IsPinned = i == pinned;
    }

    /// <summary>Label shown above the list (e.g. "Then", "Else", "Loop body").</summary>
    public string Title { get; }

    public ObservableCollection<StepViewModel> Items { get; } = [];

    /// <summary>
    /// Raised when a step is added, removed, reordered or edited anywhere in this list,
    /// including inside nested loops and branches.
    /// </summary>
    public event Action? Changed;

    /// <summary>Replaces all items with view models built from the given steps.</summary>
    public void Load(IEnumerable<IStep> steps)
    {
        foreach (StepViewModel item in Items)
            item.Changed -= RaiseChanged;
        Items.Clear();
        foreach (IStep step in steps)
            Add(StepFactory.FromStep(step));
    }

    public void Add(StepViewModel step)
    {
        step.Parent = this;
        step.Changed += RaiseChanged;
        Items.Add(step);
    }

    public void Remove(StepViewModel step)
    {
        if (Items.Remove(step))
        {
            step.Changed -= RaiseChanged;
            step.Parent = null;
            step.IsPinned = false;
        }
    }

    private void RaiseChanged() => Changed?.Invoke();

    public void MoveUp(StepViewModel step)
    {
        int index = Items.IndexOf(step);
        if (index > 0)
            Items.Move(index, index - 1);
    }

    public void MoveDown(StepViewModel step)
    {
        int index = Items.IndexOf(step);
        if (index >= 0 && index < Items.Count - 1)
            Items.Move(index, index + 1);
    }

    /// <summary>Materializes the list as immutable steps, in order.</summary>
    public IReadOnlyList<IStep> ToSteps() => Items.Select(item => item.ToStep()).ToList();

    [RelayCommand]
    private void AddStep(string kind) => Add(StepFactory.CreateNew(kind));
}
