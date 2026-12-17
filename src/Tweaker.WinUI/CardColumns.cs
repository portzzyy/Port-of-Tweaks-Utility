using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Tweaker.WinUI;

/// <summary>
/// Cards side by side in two columns (three in a wide window, one in a narrow one). Hidden cards leave no gap, and a
/// nested section (an Expander) takes the whole width.
/// </summary>
public sealed partial class CardColumns : Panel
{
    private const double Gap = 10, TwoColumnsFrom = 700;

    /// <summary>Width from which there are three columns. Pages with long lists of small cards lower it.</summary>
    public double ThreeColumnsFrom { get; set; } = 1150;

    /// <summary>Width from which there are four. Only pages of one-line tiles ask for it.</summary>
    public double FourColumnsFrom { get; set; } = double.PositiveInfinity;

    /// <summary>Height to fill: a short list gets taller rows instead of leaving the page half empty.</summary>
    public double FillHeight { get; set; }

    /// <summary>Tallest a row gets when filling.</summary>
    public double MaxFilledRow { get; set; } = 96;

    /// <summary>Set for small tiles: as many columns as fit at this width.</summary>
    public double MinColumnWidth { get; set; }

    /// <summary>Every card as tall as the tallest, not just as tall as its own row.</summary>
    public bool Uniform { get; set; }

    /// <summary>One card per line at any width.</summary>
    public bool OneColumn { get; set; }

    /// <summary>A nested section takes the whole width. Off where the sections themselves are the cards (Guides).</summary>
    public bool ExpandersSpanAll { get; set; } = true;

    /// <summary>A closed section sits in a column like a card, and takes the whole width once opened.</summary>
    public bool OpenSectionsSpanAll { get; set; }

    protected override Size MeasureOverride(Size availableSize) => new(Finite(availableSize.Width), Layout(Finite(availableSize.Width), false));

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private static double Finite(double width) => double.IsInfinity(width) ? TwoColumnsFrom : width;

    /// <summary>Walks the rows once; measures, or places when <paramref name="arrange"/> is set. Returns the height used.</summary>
    private double Layout(double width, bool arrange)
    {
        var columns = OneColumn ? 1 : MinColumnWidth > 0 ? Math.Max(1, (int)((width + Gap) / (MinColumnWidth + Gap))) : width >= FourColumnsFrom ? 4 : width >= ThreeColumnsFrom ? 3 : width >= TwoColumnsFrom ? 2 : 1;
        var columnWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        var row = new List<UIElement>();
        double y = 0;
        var rows = (Children.Count(c => c.Visibility == Visibility.Visible) + columns - 1) / columns;
        // Capped, so a search that leaves two cards doesn't blow them up.
        var shortest = rows > 0 ? Math.Min(MaxFilledRow, Math.Floor(FillHeight / rows)) : 0;
        if (Uniform)
            foreach (var child in Children.Where(c => c.Visibility == Visibility.Visible))
            {
                if (!arrange) child.Measure(new Size(columnWidth, double.PositiveInfinity));
                shortest = Math.Max(shortest, child.DesiredSize.Height);
            }

        void Flush()
        {
            if (row.Count == 0) return;
            var height = Math.Max(shortest, row.Max(c => c.DesiredSize.Height));
            if (arrange)
                for (var i = 0; i < row.Count; i++) row[i].Arrange(new Rect(i * (columnWidth + Gap), y, columnWidth, row[i] is Expander ? row[i].DesiredSize.Height : height));
            y += height;
            row.Clear();
        }

        foreach (var child in Children.Where(c => c.Visibility == Visibility.Visible))
        {
            var whole = child is Expander section && (ExpandersSpanAll || (OpenSectionsSpanAll && section.IsExpanded));
            if (whole) Flush();
            if (!arrange) child.Measure(new Size(whole ? width : columnWidth, double.PositiveInfinity));
            if (whole)
            {
                if (arrange) child.Arrange(new Rect(0, y, width, child.DesiredSize.Height));
                y += child.DesiredSize.Height;
                continue;
            }
            row.Add(child);
            if (row.Count == columns) Flush();
        }
        Flush();
        return y;
    }
}

/// <summary>Groups in two or three columns, each under the shortest one so far. Nothing moves when a group grows.</summary>
public sealed partial class GroupColumns : Panel
{
    private const double Gap = 16;

    /// <summary>Deal the groups in turn instead, so each keeps its column when one is opened.</summary>
    public bool Fixed { get; set; }

    public int MaxColumns { get; set; } = 3;

    /// <summary>Width from which there are three columns.</summary>
    public double ThreeColumnsFrom { get; set; } = 1100;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 700 : availableSize.Width;
        return new Size(width, Layout(width, false));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private double Layout(double width, bool arrange)
    {
        var count = Math.Min(MaxColumns, width >= ThreeColumnsFrom ? 3 : width >= 640 ? 2 : 1);
        var columnWidth = Math.Max(0, (width - Gap * (count - 1)) / count);
        var heights = new double[count];
        var n = 0;
        foreach (var child in Children.Where(c => c.Visibility == Visibility.Visible))
        {
            if (!arrange) child.Measure(new Size(columnWidth, double.PositiveInfinity));
            var column = Fixed ? n++ % count : Array.IndexOf(heights, heights.Min());
            if (arrange) child.Arrange(new Rect(column * (columnWidth + Gap), heights[column], columnWidth, child.DesiredSize.Height));
            heights[column] += child.DesiredSize.Height;
        }
        return heights.Max();
    }
}

/// <summary>Buttons side by side that move to the next line when the window is too narrow, so none is cut off.</summary>
public sealed partial class WrapRow : Panel
{
    private const double Gap = 8;

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 700 : availableSize.Width;
        return new Size(width, Layout(width, false));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Layout(finalSize.Width, true);
        return finalSize;
    }

    private double Layout(double width, bool arrange)
    {
        double x = 0, y = 0, line = 0;
        foreach (var child in Children)
        {
            if (!arrange) child.Measure(new Size(width, double.PositiveInfinity));
            var size = child.DesiredSize;
            if (x > 0 && x + size.Width > width) { x = 0; y += line + Gap; line = 0; }
            if (arrange) child.Arrange(new Rect(x, y, size.Width, size.Height));
            x += size.Width + Gap;
            line = Math.Max(line, size.Height);
        }
        return y + line;
    }
}
