using System.Globalization;
using System.Text;
using Avalonia.Data.Converters;

namespace Klakr.App.Converters;

/// <summary>Shows an enum value as words for a picker: <c>TopRight</c> becomes "Top right".</summary>
public sealed class EnumWordsConverter : IValueConverter
{
    public static readonly EnumWordsConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not Enum e)
            return value;
        string name = e.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c))
                sb.Append(' ').Append(char.ToLowerInvariant(c));
            else
                sb.Append(c);
        }
        return sb.ToString();
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
