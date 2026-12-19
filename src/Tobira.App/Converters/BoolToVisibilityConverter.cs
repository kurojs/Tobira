using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;

namespace Tobira.Converters;

/// <summary>
/// bool to Visibility for x:Bind. Pass ConverterParameter="invert" to show the
/// element when the value is false (used for empty states).
/// </summary>
public sealed partial class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        var flag = value is true;
        if (parameter is string text && text.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        value is Visibility.Visible;
}
