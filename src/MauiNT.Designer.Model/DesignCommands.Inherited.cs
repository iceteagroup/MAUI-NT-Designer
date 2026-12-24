// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace MauiNT.Designer.Model;

/// <summary>
/// Commands on elements that the document's root inherits (visual inheritance). They stay in the parent that the base class
/// gives them, which may have no name and so no element in the document: their placement is worked out from the live
/// tree, not by the parent's placement adapter.
/// </summary>
public sealed partial class DesignCommands
{
    // Moves or resizes an inherited element in the parent it has.
    private static void PlaceInherited(XamlModelItem item, Rect box, bool resize)
    {
        if (item.View is not { PlatformObject: View live } view)
        {
            throw new InvalidOperationException($"The inherited element '{item.Name}' is not on the surface.");
        }

        Rect old = view.Bounds;
        double left = box.Left - old.Left, top = box.Top - old.Top, right = box.Right - old.Right, bottom = box.Bottom - old.Bottom;
        bool wider = resize && Differs(box.Width, old.Width), higher = resize && Differs(box.Height, old.Height);
        if (live.Parent is AbsoluteLayout canvas)
        {
            PlaceAbsolute(item, canvas, live, left, top, wider ? box.Width : null, higher ? box.Height : null);
            return;
        }

        if (live.Parent is Layout and not Grid)
        {
            if (resize)
            {
                Size(item, wider ? box.Width : null, higher ? box.Height : null);
            }
            else
            {
                Reorder(item, (Layout)live.Parent, live, left, top);
            }

            return;
        }

        // In a cell: the margins of the sides that the alignment uses, and the size where the element has its own.
        bool fillX = live.HorizontalOptions.Alignment == LayoutAlignment.Fill && live.WidthRequest < 0;
        bool fillY = live.VerticalOptions.Alignment == LayoutAlignment.Fill && live.HeightRequest < 0;
        Size(item, wider && !fillX ? box.Width : null, higher && !fillY ? box.Height : null);
        Thickness m = live.Margin;
        (double l, double r) = Sides(live.HorizontalOptions.Alignment, fillX, left, right);
        (double t, double b) = Sides(live.VerticalOptions.Alignment, fillY, top, bottom);
        if (new[] { l, t, r, b }.Any(d => Differs(d, 0)))
        {
            item.SetAttributeText("Margin", string.Join(',', new[] { m.Left + l, m.Top + t, m.Right - r, m.Bottom - b }.Select(Whole)));
        }
    }

    // How far the margins of two opposite sides go with the edges of the box. A centred element moves by the difference
    // of its margins; its size changes around its centre (so does that of one that fills but has a size of its own).
    private static (double Near, double Far) Sides(LayoutAlignment alignment, bool stretched, double near, double far) => alignment switch
    {
        _ when stretched => (near, far),
        LayoutAlignment.Start => (near, 0),
        LayoutAlignment.End => (0, far),
        _ => ((near + far) / 2, (near + far) / 2),
    };

    private static void Size(XamlModelItem item, double? width, double? height)
    {
        if (width is double w)
        {
            item.SetAttributeText("WidthRequest", Whole(w));
        }

        if (height is double h)
        {
            item.SetAttributeText("HeightRequest", Whole(h));
        }
    }

    // AbsoluteLayout.LayoutBounds: what the edit does not change stays as the base class has it (AutoSize, proportions).
    private static void PlaceAbsolute(XamlModelItem item, AbsoluteLayout canvas, View live, double dx, double dy, double? width, double? height)
    {
        Rect bounds = AbsoluteLayout.GetLayoutBounds(live);
        AbsoluteLayoutFlags flags = AbsoluteLayout.GetLayoutFlags(live);
        double availableWidth = canvas.Width - canvas.Padding.HorizontalThickness;
        double availableHeight = canvas.Height - canvas.Padding.VerticalThickness;
        double laidOutWidth = (width ?? live.Width) + live.Margin.HorizontalThickness;
        double laidOutHeight = (height ?? live.Height) + live.Margin.VerticalThickness;
        string x = Position(flags.HasFlag(AbsoluteLayoutFlags.XProportional), bounds.X, live.X - canvas.Padding.Left - live.Margin.Left, dx, availableWidth - laidOutWidth);
        string y = Position(flags.HasFlag(AbsoluteLayoutFlags.YProportional), bounds.Y, live.Y - canvas.Padding.Top - live.Margin.Top, dy, availableHeight - laidOutHeight);
        string w = Extent(flags.HasFlag(AbsoluteLayoutFlags.WidthProportional), bounds.Width, width is null ? null : laidOutWidth, availableWidth);
        string h = Extent(flags.HasFlag(AbsoluteLayoutFlags.HeightProportional), bounds.Height, height is null ? null : laidOutHeight, availableHeight);
        item.Properties[typeof(AbsoluteLayout), "LayoutBounds"].SetValue($"{x},{y},{w},{h}");

        // A size of its own wins over the layout's.
        Size(item, width is not null && live.WidthRequest >= 0 ? width : null, height is not null && live.HeightRequest >= 0 ? height : null);
    }

    private static string Position(bool proportional, double value, double now, double change, double room) =>
        !proportional ? Whole(value + change)
        : room <= 0 ? Exact(value)
        : Exact(Math.Clamp(Math.Round((now + change) / room, 2), 0, 1));

    private static string Extent(bool proportional, double value, double? size, double available) =>
        size is not double s ? (value == AbsoluteLayout.AutoSize ? "AutoSize" : Exact(value))
        : !proportional ? Whole(s)
        : available <= 0 ? Exact(value)
        : Exact(Math.Clamp(Math.Round(s / available, 2), 0, 1));

    // In a stack or flex layout a move changes the order: x:ChildIndex is the position among the layout's children.
    private static void Reorder(XamlModelItem item, Layout layout, View live, double dx, double dy)
    {
        bool horizontal = layout is HorizontalStackLayout or StackLayout { Orientation: StackOrientation.Horizontal }
            or FlexLayout { Direction: FlexDirection.Row or FlexDirection.RowReverse };
        double center = horizontal ? live.X + (live.Width / 2) + dx : live.Y + (live.Height / 2) + dy;
        int index = layout.Children.OfType<View>().Count(c => c != live && (horizontal ? c.X + (c.Width / 2) : c.Y + (c.Height / 2)) < center);
        SetChildIndex(item, index);
    }

    private static void SetChildIndex(XamlModelItem item, int index)
    {
        if (item.View?.PlatformObject is View { Parent: Layout layout } live && layout.Children.IndexOf(live) == index)
        {
            return;
        }

        string prefix = item.Service.XamlPrefix ?? throw new InvalidOperationException("The document does not declare the XAML namespace, which x:ChildIndex needs.");
        item.SetAttributeText(prefix + ":ChildIndex", index.ToString(CultureInfo.InvariantCulture));
    }

    private static bool Differs(double a, double b) => Math.Abs(a - b) > 0.5;

    private static string Whole(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

    private static string Exact(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
