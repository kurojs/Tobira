using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tobira.Core;
using Tobira.Core.Study;
using Tobira.Views.Lookup;
using Tobira.Views.Settings;
using Windows.Foundation;

namespace Tobira.Views;

/// <summary>
/// One subtitle line drawn with ruby: each kanji run gets its reading in small type above it.
/// With no segments it shows <see cref="PlainText"/>, so the line never disappears if the
/// reading data is missing.
/// </summary>
public sealed class FuriganaText : UserControl
{
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(object), typeof(FuriganaText), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty PlainTextProperty = DependencyProperty.Register(
        nameof(PlainText), typeof(string), typeof(FuriganaText), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty LineFontSizeProperty = DependencyProperty.Register(
        nameof(LineFontSize), typeof(double), typeof(FuriganaText), new PropertyMetadata(15d, OnChanged));

    private readonly RichTextBlock _block = new()
    {
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = false,
    };

    /// <summary>True while some of this line's text (the line itself or its translation) is selected.</summary>
    public bool HasSelection => _block.SelectedText.Length > 0 || _translation.SelectedText.Length > 0;

    /// <summary>The views that list lines let the listener select and copy; over video the text stays plain.</summary>
    private bool Selectable => Scope is "popup" or "np" or "side";

    private readonly List<(Run Run, int Start)> _runs = [];
    private string _lineText = string.Empty;
    private readonly List<(Run Run, TextBlock Label)> _readings = [];
    private bool _unplaced;
    private readonly Border _frame = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6) };
    private readonly Canvas _ruby = new() { IsHitTestVisible = false };
    private readonly StackPanel _root = new();
    private readonly Grid layer = new();

    public FuriganaText()
    {
        layer.Children.Add(_block);
        layer.Children.Add(_ruby);
        _root.Children.Add(layer);
        _frame.Child = _root;
        Content = _frame;
        _block.SizeChanged += (_, _) => _unplaced = true;
        LayoutUpdated += (_, _) =>
        {
            if (_unplaced) PlaceReadings();
        };
        _block.PointerMoved += Block_PointerMoved;
        _block.PointerExited += (_, _) => YomitanPopup.Leave();
        var settings = App.Services.GetRequiredService<AppSettings>();
        EventHandler changed = (_, _) =>
        {
            if (Style() != _style) Rebuild();
        };
        Loaded += (_, _) =>
        {
            settings.Changed -= changed;
            settings.Changed += changed;
            changed(this, EventArgs.Empty);
            if (ContentLanguage.IsJapanese(null, _lineText)) YomitanPopup.Warm();
        };
        Unloaded += (_, _) => settings.Changed -= changed;
    }

    /// <summary>An <c>IReadOnlyList&lt;FuriganaSegment&gt;</c> (typed as object for the XAML property system).</summary>
    public object? Segments
    {
        get => GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public string PlainText
    {
        get => (string)GetValue(PlainTextProperty);
        set => SetValue(PlainTextProperty, value);
    }

    public double LineFontSize
    {
        get => (double)GetValue(LineFontSizeProperty);
        set => SetValue(LineFontSizeProperty, value);
    }

    private string _style = string.Empty;
    private (int Start, int Length) _lookup;

    /// <summary>Marks the characters Yomitan is looking up; a zero length clears the mark.</summary>
    public void SetLookupRange(int start, int length)
    {
        if (_lookup == (start, length)) return;
        _lookup = (start, length);
        ApplyMark();
    }
    private readonly TextBlock _translation = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 0) };

    public static readonly DependencyProperty TranslationProperty = DependencyProperty.Register(
        nameof(Translation), typeof(string), typeof(FuriganaText), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(FuriganaText), new PropertyMetadata(false, static (d, _) => ((FuriganaText)d).ApplyMark()));

    /// <summary>Which view this line belongs to: "popup", "np" or "side". Each keeps its own style.</summary>
    public string Scope
    {
        get => _scope;
        set
        {
            _scope = value;
            ApplySelection();
        }
    }

    private string _scope = string.Empty;

    // Over a video or its floating window: centered, light ink, and sized by the picture alone.
    private bool OverPicture => Scope is "video" or "pip";

    public new string Translation
    {
        get => (string)GetValue(TranslationProperty);
        set => SetValue(TranslationProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    private new string Style()
    {
        var settings = App.Services.GetRequiredService<AppSettings>();
        return string.Join('|', new[] { "subBold", "subColor", "rubySize", "rubyColor", "rubyOpacity", "transFont", "transSize", "transBold", "transColor", "transFirst", "subMark", "markColor", "subSpacing", "transcriptFont", "transcriptFontSize", "showFurigana", "subBox", "boxColor", "boxOpacity", "selColor", "selOpacity" }
            .Select(k => SubtitleStyle.Text(k, "", Scope)).Append(Services.Appearance.Font));
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((FuriganaText)d).Rebuild();

    private void Rebuild()
    {
        _style = Style();
        _lookup = default;
        var settings = App.Services.GetRequiredService<AppSettings>();
        var size = (OverPicture ? LineFontSize : LineFontSize * SubtitleStyle.Size(Scope) / AppSettings.DefaultTranscriptFontSize);
        var family = SubtitleStyle.Text("transcriptFont", "", Scope) is { Length: > 0 } own ? own : Services.Appearance.Font;
        var font = family.Length > 0 ? new FontFamily(family) : FontFamily.XamlAutoFontFamily;
        var rubyPercent = SubtitleStyle.Number("rubySize", 55, Scope);
        _block.FontSize = size;
        _block.FontFamily = font;
        _block.FontWeight = SubtitleStyle.Text("subBold", "true", Scope) == "true" ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        _block.Blocks.Clear();
        _ruby.Children.Clear();
        _runs.Clear();
        _readings.Clear();
        var paragraph = new Paragraph();
        var position = 0;
        var segments = Segments as IReadOnlyList<FuriganaSegment>;
        if (segments is not null && SubtitleStyle.Text("showFurigana", "false", Scope) == "true" && segments.Any(static s => s.HasReading))
        {
            var secondary = SecondaryInk();
            var rubyInk = SubtitleStyle.Color("rubyColor", Scope) ?? secondary;
            var rubyOpacity = Math.Clamp(SubtitleStyle.Number("rubyOpacity", 100, Scope), 10, 100) / 100.0;
            foreach (var segment in segments)
            {
                var run = new Run { Text = segment.Text };
                paragraph.Inlines.Add(run);
                _runs.Add((run, position));
                position += segment.Text.Length;
                if (segment.HasReading)
                {
                    var label = new TextBlock { Text = segment.Reading, FontSize = Math.Max(9, size * rubyPercent / 100), FontFamily = font, Foreground = rubyInk, Opacity = rubyOpacity };
                    _ruby.Children.Add(label);
                    _readings.Add((run, label));
                }
            }

            _lineText = string.Concat(segments.Select(static s => s.Text));
        }
        else
        {
            var run = new Run { Text = PlainText ?? string.Empty };
            paragraph.Inlines.Add(run);
            _runs.Add((run, 0));
            _lineText = run.Text;
        }

        var rubyHeight = _readings.Count > 0 ? Math.Max(9, size * rubyPercent / 100) * 1.3 : 0;
        _block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        _block.LineHeight = (size * SubtitleStyle.Number("subSpacing", 140, Scope) / 100) + rubyHeight;
        layer.Padding = new Thickness(0, rubyHeight * 0.65, 0, 0);
        _block.Blocks.Add(paragraph);
        ApplySelection();
        ApplyMark();

        _translation.Text = Translation ?? string.Empty;
        _translation.Visibility = _translation.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _translation.FontSize = size * SubtitleStyle.Number("transSize", 72, Scope) / 100;
        var translationFont = SubtitleStyle.Text("transFont", "", Scope);
        _translation.FontFamily = translationFont.Length > 0 ? new FontFamily(translationFont) : font;
        _translation.FontWeight = SubtitleStyle.Text("transBold", "false", Scope) == "true" ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        _translation.Foreground = SubtitleStyle.Color("transColor", Scope) ?? SecondaryInk();
        _block.TextAlignment = _translation.TextAlignment = OverPicture ? TextAlignment.Center : TextAlignment.Left;
        _root.Children.Remove(_translation);
        _root.Children.Insert(SubtitleStyle.Text("transFirst", "false", Scope) == "true" ? 0 : _root.Children.Count, _translation);
        _unplaced = true;
        InvalidateArrange();
    }

    /// <summary>Selection on or off for this view, and the color and opacity of the selected text's highlight.</summary>
    private void ApplySelection()
    {
        var selectable = Selectable;
        _block.IsTextSelectionEnabled = selectable;
        _translation.IsTextSelectionEnabled = selectable;
        if (!selectable)
        {
            return;
        }

        var color = (SubtitleStyle.Color("selColor", Scope) as SolidColorBrush)?.Color
            ?? (Windows.UI.Color)Application.Current.Resources["SystemAccentColor"];
        var opacity = Math.Clamp(SubtitleStyle.Number("selOpacity", 45, Scope), 5, 100);
        var highlight = Windows.UI.Color.FromArgb((byte)Math.Round(255 * opacity / 100.0), color.R, color.G, color.B);
        _block.SelectionHighlightColor = new SolidColorBrush(highlight);
        _translation.SelectionHighlightColor = new SolidColorBrush(highlight);
    }

    /// <summary>Over video the text is light whatever the app theme is.</summary>
    private Brush SecondaryInk() => OverPicture
        ? new SolidColorBrush(Windows.UI.Color.FromArgb(215, 255, 255, 255))
        : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];

    /// <summary>Centers each reading over its kanji once the line has been laid out.</summary>
    private void ApplyMark()
    {
        var mark = IsActive ? SubtitleStyle.Text("subMark", "none", Scope) : "none";
        var brush = SubtitleStyle.Color("markColor", Scope) ?? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        if ((mark == "color" ? brush : SubtitleStyle.Color("subColor", Scope)) is { } ink) _block.Foreground = ink;
        else if (OverPicture) _block.Foreground = new SolidColorBrush(Microsoft.UI.Colors.White);
        else _block.ClearValue(RichTextBlock.ForegroundProperty);

        if (_block.Blocks.FirstOrDefault() is Paragraph paragraph)
        {
            paragraph.TextDecorations = mark == "underline" ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None;
        }

        _block.TextHighlighters.Clear();
        if (mark == "marker" && _lineText.Length > 0)
        {
            var marker = new TextHighlighter { Background = brush };
            marker.Ranges.Add(new TextRange { StartIndex = 0, Length = _lineText.Length });
            _block.TextHighlighters.Add(marker);
        }

        if (_lookup.Length > 0 && _lookup.Start + _lookup.Length <= _lineText.Length)
        {
            var accent = (Windows.UI.Color)Application.Current.Resources["SystemAccentColor"];
            var selection = new TextHighlighter { Background = new SolidColorBrush(accent) { Opacity = 0.55 } };
            selection.Ranges.Add(new TextRange { StartIndex = _lookup.Start, Length = _lookup.Length });
            _block.TextHighlighters.Add(selection);
        }

        var box = IsActive && SubtitleStyle.Text("subBox", Scope == "side" ? "true" : "false", Scope) == "true";
        var fill = (SubtitleStyle.Color("boxColor", Scope) as SolidColorBrush)?.Color ?? Windows.UI.Color.FromArgb(255, 128, 128, 128);
        _frame.Background = box ? new SolidColorBrush(fill) { Opacity = SubtitleStyle.Number("boxOpacity", 30, Scope) / 100.0 } : null;
        _unplaced = true;
    }

    private void PlaceReadings()
    {
        if (_readings.Count == 0 || _block.ActualWidth <= 0)
        {
            return;
        }

        // Not measured yet: stay pending and try again on the next layout pass.
        if (_readings[0].Run.ContentStart.GetCharacterRect(LogicalDirection.Forward).Height <= 0)
        {
            return;
        }

        _unplaced = false;
        var right = 0d;
        var lastLine = -1;
        foreach (var (run, label) in _readings)
        {
            var start = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            var end = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            var line = (int)((start.Y + (start.Height / 2)) / _block.LineHeight);
            var x1 = Math.Abs(end.Y - start.Y) < 1 ? end.X : _block.ActualWidth;
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var left = Math.Max(0, ((start.X + x1) / 2) - (label.DesiredSize.Width / 2));
            if (line == lastLine)
            {
                left = Math.Max(left, right + 2);
            }

            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, _block.BaselineOffset + (line * _block.LineHeight) - (_block.FontSize * 1.0) - (label.DesiredSize.Height * 0.95));
            right = left + label.DesiredSize.Width;
            lastLine = line;
        }
    }

    private void Block_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!Services.Yomitan.Active || !ContentLanguage.IsJapanese(null, _lineText))
        {
            return;
        }

        var point = e.GetCurrentPoint(_block);
        var held = new HashSet<string>();
        if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Shift)) held.Add("shift");
        if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Control)) held.Add("ctrl");
        if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Menu)) held.Add("alt");
        if (e.KeyModifiers.HasFlag(Windows.System.VirtualKeyModifiers.Windows)) held.Add("meta");
        if (point.Properties.IsLeftButtonPressed) held.Add("mouse0");
        if (point.Properties.IsRightButtonPressed) held.Add("mouse1");
        if (point.Properties.IsMiddleButtonPressed) held.Add("mouse2");
        YomitanPopup.Hover(this, _lineText, IndexAt(point.Position), held);
    }

    /// <summary>The character drawn under <paramref name="point"/>, or -1. The caret position alone is
    /// not enough: over the right half of a character it already points at the next one.</summary>
    private int IndexAt(Point point)
    {
        try
        {
            var offset = _block.GetPositionFromPoint(point).Offset;
            var caret = -1;
            foreach (var (run, start) in _runs)
            {
                var from = run.ContentStart.Offset;
                if (offset >= from && offset <= run.ContentEnd.Offset)
                {
                    caret = start + Math.Clamp(offset - from, 0, run.Text.Length);
                    break;
                }
            }

            if (caret < 0) return -1;
            foreach (var candidate in new[] { caret, caret - 1, caret + 1, caret - 2 })
            {
                if (CharacterBox(candidate) is { } box && box.Contains(point)) return candidate;
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Hit testing can fail while the block is being rebuilt; treat it as no word.
        }

        return -1;
    }

    private Rect? CharacterBox(int index)
    {
        foreach (var (run, start) in _runs)
        {
            var local = index - start;
            if (local < 0 || local >= run.Text.Length) continue;
            var a = run.ContentStart.GetPositionAtOffset(local, LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Forward);
            var b = run.ContentStart.GetPositionAtOffset(local + 1, LogicalDirection.Forward).GetCharacterRect(LogicalDirection.Backward);
            var right = Math.Abs(b.Y - a.Y) < 1 && b.X > a.X ? b.X : a.X + _block.FontSize;
            return new Rect(a.X, a.Y, right - a.X, a.Height);
        }

        return null;
    }
}
