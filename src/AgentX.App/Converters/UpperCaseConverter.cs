using System.Globalization;
using Microsoft.UI.Xaml.Data;

namespace AgentX.App.Converters;

/// <summary>
/// Upper-cases bound text for the Archivo caps styles (badges, overlines, placards).
/// Those faces are drawn as capitals only (DESIGN.md), and a label that comes from a
/// view model is written in sentence case because the same text is also spoken by
/// Narrator and shown in body copy. Localized literals are stored upper-case instead.
/// </summary>
public sealed class UpperCaseConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value?.ToString()?.ToUpper(CultureInfo.CurrentUICulture) ?? string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotSupportedException("UpperCaseConverter is one-way: the original casing is not recoverable.");
    }
}
