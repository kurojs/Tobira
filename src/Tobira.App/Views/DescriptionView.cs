using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Tobira.Core.Feeds;

namespace Tobira.Views;

/// <summary>Episode notes with spaced paragraphs, clickable links and clickable timestamps.</summary>
public sealed partial class DescriptionView : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(DescriptionView),
        new PropertyMetadata(string.Empty, (d, _) => ((DescriptionView)d).Render()));

    private readonly RichTextBlock _block = new() { IsTextSelectionEnabled = true, LineHeight = 22 };

    public DescriptionView() => Content = _block;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public event EventHandler<TimeSpan>? TimeRequested;

    private void Render()
    {
        _block.Blocks.Clear();
        var gap = false;
        foreach (var raw in (Text ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                gap = true;
                continue;
            }

            var paragraph = new Paragraph { Margin = new Thickness(0, gap && _block.Blocks.Count > 0 ? 14 : 2, 0, 0) };
            gap = false;
            foreach (var part in DescriptionText.Split(line))
            {
                var run = new Run { Text = part.Text };
                if (part.Link is null && part.Time is null)
                {
                    paragraph.Inlines.Add(run);
                    continue;
                }

                var link = new Hyperlink { UnderlineStyle = UnderlineStyle.None };
                link.Inlines.Add(run);
                if (part.Link is { } uri)
                {
                    link.NavigateUri = uri;
                }
                else if (part.Time is { } time)
                {
                    link.Click += (_, _) => TimeRequested?.Invoke(this, time);
                }

                paragraph.Inlines.Add(link);
            }

            _block.Blocks.Add(paragraph);
        }
    }
}