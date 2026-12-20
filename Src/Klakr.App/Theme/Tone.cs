using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Klakr.App.Theme;

/// <summary>
/// The status colors, shared with the Darkroom look in Modelr: one green, amber, red and gray, used for every
/// "is it on" signal (the overlay dot, the engine pill, profile dots, the Keep Awake bubble).
/// </summary>
public static class Tone
{
    public static readonly IBrush Good = new SolidColorBrush(Color.Parse("#5BB974"));
    public static readonly IBrush Warm = new SolidColorBrush(Color.Parse("#E8B339"));
    public static readonly IBrush Bad = new SolidColorBrush(Color.Parse("#F2684F"));
    public static readonly IBrush Off = new SolidColorBrush(Color.Parse("#7A7A7A"));

    /// <summary>True means Good, false means Off: for on/idle indicators.</summary>
    public static readonly FuncValueConverter<bool, IBrush> OnOff = new(on => on ? Good : Off);
}
