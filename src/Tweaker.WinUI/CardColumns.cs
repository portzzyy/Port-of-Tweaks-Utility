using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace Tweaker.WinUI;

/// <summary>
/// Cards side by side in two columns, or one column in a narrow window. Hidden cards leave no gap, and a
/// nested section (an Expander) takes the whole width.
/// </summary>
public sealed partial class CardColumns : Panel
{
    private const double Gap = 10, TwoColumnsFrom = 700;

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
        var columns = width >= TwoColumnsFrom ? 2 : 1;
        var columnWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        var row = new List<UIElement>();
        double y = 0;

        void Flush()
        {
            if (row.Count == 0) return;
            var height = row.Max(c => c.DesiredSize.Height);
            if (arrange)
                for (var i = 0; i < row.Count; i++) row[i].Arrange(new Rect(i * (columnWidth + Gap), y, columnWidth, height));
            y += height;
            row.Clear();
        }

        foreach (var child in Children.Where(c => c.Visibility == Visibility.Visible))
        {
            var whole = child is Expander;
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
