namespace Tobira.Core;

/// <summary>Where one block of the floating window sits, as fractions of the window, so it follows resizing.</summary>
public readonly record struct BlockRect(double X, double Y, double W, double H)
{
    public const double MinW = 0.15;
    public const double MinH = 0.07;

    public BlockRect Clamp()
    {
        var w = Math.Clamp(W, MinW, 1);
        var h = Math.Clamp(H, MinH, 1);
        return new BlockRect(Math.Clamp(X, 0, 1 - w), Math.Clamp(Y, 0, 1 - h), w, h);
    }
}

/// <summary>The choices Settings offers for the floating window and how a stored value is read back.</summary>
public static class PopupArrangement
{
    /// <summary>Where the artwork or video goes: off, above the lines, or beside them.</summary>
    public static readonly string[] MediaOptions = ["off", "top", "left", "right"];

    /// <summary>Where the episode title goes relative to the artwork: off, above it, below it or beside it.</summary>
    public static readonly string[] TitleOptions = ["off", "top", "bottom", "side"];

    /// <summary>Where the player controls go; below keeps them under the artwork, hover shows them over the lines only while the pointer is in the window.</summary>
    public static readonly string[] ControlsOptions = ["bottom", "top", "below", "hover", "hidden"];

    /// <summary>Where the optional visualizer sits: a band at the bottom or top edge, or a full half on the left or right.</summary>
    public static readonly string[] VizOptions = ["bottom", "top", "left", "right"];

    /// <summary>The direction the visualizer's bars point: up (the default), down, left or right.</summary>
    public static readonly string[] VizRotations = ["up", "down", "left", "right"];

    public static string Pick(string? value, string[] options, string fallback) =>
        value is not null && Array.IndexOf(options, value) >= 0 ? value : fallback;
}

public sealed record PopupBlocks(BlockRect Media, BlockRect Title, BlockRect Lines, BlockRect Controls, BlockRect Seek = default)
{
    /// <summary>Small edge kept above the first block; the window buttons and drag strip hover over the content.</summary>
    public const double TopStrip = 8;

    /// <summary>
    /// A fixed arrangement from the three choices in Settings. The subtitles take whatever the other blocks leave.
    /// The title is placed relative to the artwork: above, below or beside it (top/bottom when there is no artwork).
    /// The title grows with its chosen font size.
    /// A block that is off or hidden gets an empty rectangle and is not shown.
    /// </summary>
    public static PopupBlocks Compute(double width, double height, string media, string title, string controls, double titleSize = 17, bool showLines = true, bool fitMedia = false)
    {
        if (!showLines && media is "left" or "right")
        {
            // Without the transcript the artwork has the whole width, like the "top" arrangement.
            media = "top";
        }

        // Without artwork there is nothing to sit below, so the controls go to the bottom edge.
        if (controls == "below" && media == "off")
        {
            controls = "bottom";
        }

        var below = controls == "below";
        height = Math.Max(height, 200);
        const double edge = 8;
        const double gap = 4;
        var titleHeight = Math.Clamp(52 * titleSize / 17.0, 30, 150);
        var controlsHeight = Math.Min(132, height * 0.34);

        BlockRect At(double x, double y, double w, double h) => new BlockRect(x, y / height, w, h / height).Clamp();

        var y = TopStrip;
        var bottom = height - edge;
        BlockRect titleRect = default, controlsRect = default, mediaRect = default;

        switch (controls)
        {
            case "top":
                controlsRect = At(0.05, y, 0.9, controlsHeight);
                y += controlsHeight + gap;
                break;
            case "bottom":
                bottom -= controlsHeight;
                controlsRect = At(0.05, bottom, 0.9, controlsHeight);
                bottom -= gap;
                break;
            case "hover":
                controlsRect = At(0.05, height - edge - controlsHeight, 0.9, controlsHeight);
                break;
        }

        if (title == "top")
        {
            titleRect = At(0.05, y, 0.9, titleHeight);
            y += titleHeight + gap;
        }
        else if (media == "off" && title is "bottom" or "side")
        {
            // Without artwork, bottom is the bottom of the window and side falls back to the top.
            if (title == "bottom")
            {
                bottom -= titleHeight;
                titleRect = At(0.05, bottom, 0.9, titleHeight);
                bottom -= gap;
            }
            else
            {
                titleRect = At(0.05, y, 0.9, titleHeight);
                y += titleHeight + gap;
            }
        }

        double linesX = 0.02, linesW = 0.96;
        // "Below the artwork" keeps the controls with the artwork instead of at the window edge.
        var reserve = below ? controlsHeight + gap : 0;
        if (media == "top")
        {
            var topHeight = showLines
                ? Math.Min(height * 0.34, Math.Max(0, bottom - y - 80 - reserve))
                : Math.Max(0, bottom - y - 6 - reserve - (title == "bottom" ? titleHeight + gap : 0));
            if (title == "side")
            {
                // Beside the artwork: artwork on the left, the title to its right.
                mediaRect = At(0.05, y, 0.45, topHeight);
                titleRect = At(0.54, y + Math.Max(0, (topHeight - titleHeight) / 2), 0.41, Math.Min(titleHeight, Math.Max(0.01, topHeight)));
                y += topHeight + 6;
            }
            else
            {
                mediaRect = At(0.05, y, 0.9, topHeight);
                y += topHeight + 6;
                if (title == "bottom")
                {
                    // Directly under the artwork, not at the bottom of the window.
                    titleRect = At(0.05, y, 0.9, titleHeight);
                    y += titleHeight + gap;
                }
            }

            if (below)
            {
                controlsRect = At(0.05, y, 0.9, controlsHeight);
                y += controlsHeight + gap;
            }

            if (fitMedia && title != "side" && width > 0)
            {
                // The artwork is square, so it is as wide as the block is tall unless the window is narrower.
                var fitW = Math.Max(0.4, Math.Min(mediaRect.W, mediaRect.H * height / width));
                var fitX = mediaRect.X + (mediaRect.W - fitW) / 2;
                if (title is "top" or "bottom" && titleRect != default)
                {
                    titleRect = At(fitX, titleRect.Y * height, fitW, titleRect.H * height);
                }

                if (below)
                {
                    controlsRect = At(fitX, controlsRect.Y * height, fitW, controlsRect.H * height);
                }
            }
        }
        else if (media is "left" or "right")
        {
            var left = media == "left";
            var mediaX = left ? 0.03 : 0.59;
            var columnHeight = Math.Max(0, bottom - y);
            var mediaHeight = Math.Max(0, columnHeight - reserve - (title == "bottom" ? titleHeight + gap : 0));
            mediaRect = At(mediaX, y, 0.38, mediaHeight);
            var columnY = y + mediaHeight + gap;
            if (title == "bottom")
            {
                // Directly under the artwork, inside its column.
                titleRect = At(mediaX, columnY, 0.38, titleHeight);
                columnY += titleHeight + gap;
            }

            if (below)
            {
                controlsRect = At(mediaX, columnY, 0.38, controlsHeight);
            }

            linesX = left ? 0.43 : 0.02;
            linesW = 0.55;
            if (title == "side")
            {
                // Beside the artwork: at the top of the transcript column, opposite the artwork.
                titleRect = At(linesX, y, linesW, titleHeight);
                y += titleHeight + gap;
            }
        }

        var lines = showLines ? At(linesX, y, linesW, Math.Max(0, bottom - y)) : default;
        return new PopupBlocks(mediaRect, titleRect, lines, controlsRect);
    }

    /// <summary>
    /// The compact card: artwork on the left, the title and the buttons on its right, and the progress bar
    /// with both times across the bottom. There is no transcript. Sizes are in pixels, so the artwork stays square.
    /// </summary>
    public static PopupBlocks Compact(double width, double height, double titleSize = 17)
    {
        width = Math.Max(width, 240);
        height = Math.Max(height, 110);
        const double pad = 12;
        const double gap = 14;
        const double seek = 34;
        var cover = Math.Max(40, height - (pad * 2) - seek);
        var titleHeight = Math.Clamp(46 * titleSize / 17.0, 28, Math.Max(28, cover - 30));
        var rightX = pad + cover + gap;
        var rightWidth = Math.Max(60, width - rightX - pad);

        BlockRect At(double x, double y, double w, double h) => new BlockRect(x / width, y / height, w / width, h / height).Clamp();

        return new PopupBlocks(
            Media: At(pad, pad, cover, cover),
            Title: At(rightX, pad, rightWidth, titleHeight),
            Lines: default,
            Controls: At(rightX, pad + titleHeight, rightWidth, Math.Max(30, cover - titleHeight)),
            Seek: At(pad, height - pad - seek, width - (pad * 2), seek));
    }

    /// <summary>
    /// The rectangle the visualizer covers for its chosen zone: a band along the bottom or top edge,
    /// or the left or right half of the window. Anything else falls back to the bottom band.
    /// </summary>
    public static BlockRect ComputeViz(double height, string zone)
    {
        height = Math.Max(height, 200);
        var band = Math.Min(170, height * 0.35) / height;
        return zone switch
        {
            "top" => new BlockRect(0, 0, 1, band),
            "left" => new BlockRect(0, 0, 0.5, 1),
            "right" => new BlockRect(0.5, 0, 0.5, 1),
            _ => new BlockRect(0, 1 - band, 1, band),
        };
    }
}
