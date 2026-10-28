using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Klakr.Core.Steps;

namespace Klakr.App.ViewModels.Steps;

/// <summary>
/// Editable view model for one <see cref="IStep"/>. Holds mutable fields the editor binds to and
/// produces an immutable step via <see cref="ToStep"/>.
/// </summary>
public abstract partial class StepViewModel : ObservableObject
{
    /// <summary>The list this step currently belongs to. Set by <see cref="StepListViewModel"/>.</summary>
    public StepListViewModel? Parent { get; set; }

    /// <summary>Human-readable step type, shown on the row.</summary>
    public abstract string Kind { get; }

    /// <summary>
    /// True when the owning loop's interleave pins this step. Display only - set by
    /// <see cref="StepListViewModel"/>, never saved, and not an edit (does not raise <see cref="Changed"/>).
    /// </summary>
    [ObservableProperty]
    private bool _isPinned;

    /// <summary>
    /// Raised when this step, or any step nested inside it, is edited. Bubbles up through
    /// <see cref="StepListViewModel.Changed"/> so the config window can autosave.
    /// </summary>
    public event Action? Changed;

    /// <summary>Builds the immutable step this view model represents.</summary>
    public abstract IStep ToStep();

    protected void RaiseChanged() => Changed?.Invoke();

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName != nameof(IsPinned))
            RaiseChanged();
    }

    [RelayCommand]
    private void Remove() => Parent?.Remove(this);

    [RelayCommand]
    private void MoveUp() => Parent?.MoveUp(this);

    [RelayCommand]
    private void MoveDown() => Parent?.MoveDown(this);
}
