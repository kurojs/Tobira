using Microsoft.UI.Xaml.Data;

namespace Tobira.Converters;

/// <summary>The line being spoken is fully opaque; the rest recede.</summary>
public sealed partial class ActiveOpacityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => value is true ? 1.0 : 0.38;

    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
