using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Klakr.App.ViewModels.Steps;

namespace Klakr.App.Converters;

/// <summary>
/// Each step type's own color, on its card and in the add-step bar, so a long sequence can be read at a glance.
/// </summary>
public sealed class StepTintConverter : IValueConverter
{
    public static readonly StepTintConverter Instance = new();

    public static readonly IBrush KeyTap = new SolidColorBrush(Color.Parse("#8DB2FF"));
    public static readonly IBrush Delay = new SolidColorBrush(Color.Parse("#A3A19C"));
    public static readonly IBrush Loop = new SolidColorBrush(Color.Parse("#A78BFA"));
    public static readonly IBrush Branch = new SolidColorBrush(Color.Parse("#F2B84B"));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        KeyTapStepViewModel => KeyTap,
        DelayStepViewModel => Delay,
        LoopStepViewModel => Loop,
        ConditionalBranchStepViewModel => Branch,
        _ => Delay,
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
