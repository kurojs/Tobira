using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;

namespace Tobira.Views;

/// <summary>Thin drag handle that shows the horizontal resize cursor.</summary>
public sealed partial class ResizeGrip : Grid
{
    public ResizeGrip() => ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
}
