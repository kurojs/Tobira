using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Markup;
using Microsoft.Windows.ApplicationModel.Resources;

namespace Tobira;

/// <summary>Strings from Strings/&lt;language&gt;/Resources.resw. A missing key shows the key instead of failing.</summary>
public static class L
{
    private static ResourceLoader? _loader;

    public static string T(string key)
    {
        try
        {
            var value = (_loader ??= new ResourceLoader()).GetString(key);
            return value.Length == 0 ? key : value;
        }
        catch (COMException)
        {
            return key;
        }
    }

    public static string F(string key, params object[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(key), args);
}

/// <summary>XAML access to <see cref="L"/>: the Loc markup extension.</summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class Loc : MarkupExtension
{
    public string Key { get; set; } = "";

    protected override object ProvideValue() => L.T(Key);
}
