using Microsoft.UI.Xaml.Controls;

namespace Tobira.Views;

/// <summary>Sections of the library (shows, new episodes, saved, downloads, history), one visible at a time.</summary>
public sealed partial class LibraryTabs : UserControl
{
    private bool _selecting;

    public LibraryTabs()
    {
        InitializeComponent();
    }

    /// <summary>Raised when the person picks a section; not raised by <see cref="Select"/>.</summary>
    public event EventHandler<string>? SectionChosen;

    public void Select(string section)
    {
        _selecting = true;
        try
        {
            Bar.SelectedItem = Bar.Items.FirstOrDefault(item => item.Tag as string == section) ?? Bar.Items[0];
        }
        finally
        {
            _selecting = false;
        }
    }

    private void Bar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (!_selecting && sender.SelectedItem?.Tag is string section)
        {
            SectionChosen?.Invoke(this, section);
        }
    }
}
