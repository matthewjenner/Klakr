using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Klakr.App.ViewModels.Steps;

namespace Klakr.App.Converters;

/// <summary>Shows an interleave period as "Off" / "Every 2nd" / ... in the editor's pickers.</summary>
public sealed class InterleaveConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int period ? InterleaveChoices.Describe(period) : value?.ToString() ?? string.Empty;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
