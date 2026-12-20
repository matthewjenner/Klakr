using Avalonia.Media;
using Klakr.App.Theme;

namespace Klakr.App.ViewModels;

/// <summary>A row in the profile list - name, enabled state, and a status color.</summary>
public sealed record ProfileSummary(string Name, bool Enabled)
{
    /// <summary>Green when the profile is enabled (armed for its hotkey), grey when disabled.</summary>
    public IBrush StatusBrush => Enabled ? Tone.Good : Tone.Off;
}
