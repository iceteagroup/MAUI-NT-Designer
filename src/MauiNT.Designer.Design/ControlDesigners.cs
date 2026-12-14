// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Design;

/// <summary>
/// ScrollView (Phase 16e): selecting an element inside it that is scrolled out of view brings it into view on the
/// surface with the least scrolling, as WPF's <c>BringIntoView</c> does: an element that already covers the view stays
/// where it is. The source is unchanged.
/// </summary>
public sealed class ScrollViewSelection : SelectionBehavior
{
    /// <inheritdoc/>
    public override bool OnSelectionWithin(ModelItem item, ModelItem selected)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(selected);
        if (item == selected || item.GetCurrentValue() is not ScrollView scroll || selected.GetCurrentValue() is not VisualElement element
            || OffsetIn(element, scroll) is not { } at)
        {
            return false;
        }

        double x = Math.Clamp(Into(scroll.ScrollX, scroll.Width, at.X, element.Width), 0, Math.Max(0, scroll.ContentSize.Width - scroll.Width));
        double y = Math.Clamp(Into(scroll.ScrollY, scroll.Height, at.Y, element.Height), 0, Math.Max(0, scroll.ContentSize.Height - scroll.Height));
        if (x == scroll.ScrollX && y == scroll.ScrollY)
        {
            return false;
        }

        _ = scroll.ScrollToAsync(x, y, animated: false);
        return true;
    }

    // The least change of one axis's offset that shows [start, start + length] in a view of `view` at `offset`: none when
    // it is inside or covers the view, else its near edge (or its far edge, when it fits) at the view's edge.
    private static double Into(double offset, double view, double start, double length)
    {
        double end = start + length;
        if ((start >= offset && end <= offset + view) || (start <= offset && end >= offset + view))
        {
            return offset;
        }

        return start < offset || length > view ? start : end - view;
    }

    // Where an element is in the ScrollView's content (its position summed up to the content), or null when it is not inside.
    private static Point? OffsetIn(VisualElement element, ScrollView scroll)
    {
        double x = 0, y = 0;
        for (Element? e = element; e is not null; e = e.Parent)
        {
            if (e == scroll)
            {
                return new Point(x, y);
            }

            if (e is VisualElement visual)
            {
                x += visual.X;
                y += visual.Y;
            }
        }

        return null;
    }
}
