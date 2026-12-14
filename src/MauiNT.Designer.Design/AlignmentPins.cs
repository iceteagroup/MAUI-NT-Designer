// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml.Design;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Design;

/// <summary>
/// Margin and alignment pins of an element in a cell (a Grid cell, or the content box of a single-child container:
/// ContentPage, ContentView, Border). Each side is pinned or not: both sides pinned is <c>Fill</c>, one side is that
/// side's <c>Start</c> or <c>End</c>, none is <c>Center</c>. Toggling a pin rewrites <c>HorizontalOptions</c> or
/// <c>VerticalOptions</c> and the <c>Margin</c> so the element stays where it is. Call inside an editing scope.
/// </summary>
/// <remarks>
/// MAUI has no <c>Width="Auto"</c> and no Stretch: the closest to WPF's Stretch is <c>Fill</c> without a size request,
/// because an element with a <c>WidthRequest</c> keeps that width even when it fills (MAUI then places it in the middle of
/// its cell). So an element that becomes <c>Fill</c> loses its <c>WidthRequest</c>/<c>HeightRequest</c>, and one that stops
/// filling gets its current size as a request (else it would shrink to its content). The options are written explicitly,
/// <c>Fill</c> too, since a style may give the element others. The margin is written as short as MAUI reads it, and
/// removed when it is zero all round.
/// </remarks>
public static class AlignmentPins
{
    /// <summary>Toggles the pin on a side.</summary>
    /// <param name="item">The element.</param>
    /// <param name="side">left, top, right or bottom.</param>
    public static void Toggle(ModelItem item, string side)
    {
        ArgumentNullException.ThrowIfNull(item);
        bool horizontal = side is "left" or "right";
        if (!horizontal && side is not ("top" or "bottom"))
        {
            throw new ArgumentException($"Unknown side '{side}'.", nameof(side));
        }

        if (item.View is not { PlatformObject: View live } view || Cell(item, live) is not Rect cell)
        {
            throw new InvalidOperationException("Alignment pins apply to elements in a Grid cell or a single-child container (ContentView, Border, ContentPage).");
        }

        Rect b = view.Bounds;
        Thickness m = live.Margin;
        LayoutAlignment current = horizontal ? live.HorizontalOptions.Alignment : live.VerticalOptions.Alignment;
        bool start = current is LayoutAlignment.Start or LayoutAlignment.Fill;
        bool end = current is LayoutAlignment.End or LayoutAlignment.Fill;
        if (side is "left" or "top")
        {
            start = !start;
        }
        else
        {
            end = !end;
        }

        LayoutAlignment alignment = (start, end) switch
        {
            (true, true) => LayoutAlignment.Fill,
            (true, false) => LayoutAlignment.Start,
            (false, true) => LayoutAlignment.End,
            _ => LayoutAlignment.Center,
        };
        double before = horizontal ? b.Left - cell.Left : b.Top - cell.Top;
        double after = horizontal ? cell.Right - b.Right : cell.Bottom - b.Bottom;
        double near = start ? before : 0;
        double far = end ? after : 0;
        Thickness margin = horizontal ? new Thickness(near, m.Top, far, m.Bottom) : new Thickness(m.Left, near, m.Right, far);
        string sizeName = horizontal ? "WidthRequest" : "HeightRequest";
        double size = horizontal ? b.Width : b.Height;

        item.Properties[horizontal ? "HorizontalOptions" : "VerticalOptions"].SetValue(alignment.ToString());
        ModelProperty marginProperty = item.Properties["Margin"];
        string marginText = Place.FormatThickness(margin);
        if (marginText == "0")
        {
            if (marginProperty.IsSet)
            {
                marginProperty.ClearValue();
            }
        }
        else
        {
            marginProperty.SetValue(marginText);
        }

        if (alignment == LayoutAlignment.Fill)
        {
            if (item.Properties[sizeName].IsSet)
            {
                item.Properties[sizeName].ClearValue();
            }
        }
        else if (!item.Properties[sizeName].IsSet)
        {
            item.Properties[sizeName].SetValue(Format(size));
        }
    }

    /// <summary>The cell an element is aligned in, root coordinates (from its parent's view), or null.</summary>
    private static Rect? Cell(ModelItem item, View element)
    {
        if (item.Parent?.View is not { } parent)
        {
            return null;
        }

        if (element.Parent is Grid grid)
        {
            if (!DesignXamlLoader.TryGetGridEdges(grid, out double[]? columns, out double[]? rows) || columns.Length < 2 || rows.Length < 2)
            {
                return parent.ContentBounds;
            }

            Rect g = parent.Bounds;
            int c0 = Math.Clamp(Grid.GetColumn(element), 0, columns.Length - 2);
            int c1 = Math.Clamp(c0 + Grid.GetColumnSpan(element), c0 + 1, columns.Length - 1);
            int r0 = Math.Clamp(Grid.GetRow(element), 0, rows.Length - 2);
            int r1 = Math.Clamp(r0 + Grid.GetRowSpan(element), r0 + 1, rows.Length - 1);

            // An edge before the last is the next track's start: the spacing before it is in no cell.
            double right = columns[c1] - (c1 < columns.Length - 1 ? grid.ColumnSpacing : 0);
            double bottom = rows[r1] - (r1 < rows.Length - 1 ? grid.RowSpacing : 0);
            return new Rect(g.X + columns[c0], g.Y + rows[r0], right - columns[c0], bottom - rows[r0]);
        }

        return element.Parent is ContentPage or ContentView or Border ? parent.ContentBounds : null;
    }

    private static string Format(double value) => Place.Format(value);
}
