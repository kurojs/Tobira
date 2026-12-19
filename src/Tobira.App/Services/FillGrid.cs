using Microsoft.UI.Xaml.Controls;

namespace Tobira.Services;

/// <summary>Sizes wrap-grid cells so each row uses the full width. Templates sit in a Viewbox.</summary>
public static class FillGrid
{
    /// <summary>Same for text rows: columns share the width and keep their height.</summary>
    public static void AttachRows(GridView grid, double minWidth, double height)
    {
        void Fit()
        {
            if (grid.ItemsPanelRoot is not ItemsWrapGrid panel || grid.ActualWidth <= 0) return;
            var columns = Math.Max(1, (int)(grid.ActualWidth / minWidth));
            panel.ItemWidth = Math.Floor((grid.ActualWidth - 1) / columns);
            panel.ItemHeight = height;
        }

        grid.SizeChanged += (_, _) => Fit();
        grid.Loaded += (_, _) => Fit();
    }

    /// <summary>Square cover cards: the cell grows with its width, plus a fixed block for the text.</summary>
    public static void AttachCards(GridView grid, double minWidth, double textHeight)
    {
        void Fit()
        {
            if (grid.ItemsPanelRoot is not ItemsWrapGrid panel || grid.ActualWidth <= 0) return;
            var columns = Math.Max(1, (int)(grid.ActualWidth / minWidth));
            panel.ItemWidth = Math.Floor((grid.ActualWidth - 1) / columns);
            panel.ItemHeight = Math.Ceiling(panel.ItemWidth + textHeight);
        }

        grid.SizeChanged += (_, _) => Fit();
        grid.Loaded += (_, _) => Fit();
        // The panel does not exist until the first results arrive.
        grid.Items.VectorChanged += (_, _) => grid.DispatcherQueue.TryEnqueue(Fit);
    }

    public static void Attach(GridView grid, double minWidth, double aspect)
    {
        void Fit()
        {
            if (grid.ItemsPanelRoot is not ItemsWrapGrid panel || grid.ActualWidth <= 0) return;
            var columns = Math.Max(1, (int)(grid.ActualWidth / minWidth));
            panel.ItemWidth = Math.Floor((grid.ActualWidth - 1) / columns);
            panel.ItemHeight = Math.Ceiling(panel.ItemWidth * aspect);
        }

        grid.SizeChanged += (_, _) => Fit();
        grid.Loaded += (_, _) => Fit();
    }
}