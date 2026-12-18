// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml.Design;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Layouts;

namespace MauiNT.Designer.Design;

/// <summary>Shared helpers of the built-in placement adapters.</summary>
internal static class Place
{
    /// <summary>Formats design units as written in XAML (whole units at 100%).</summary>
    public static string Format(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

    public static Thickness MarginOf(ModelItem item) => item.View?.Margin ?? default;

    /// <summary>
    /// The margin as the source has it now: none when it is not set (also when an edit just removed it), the written
    /// value otherwise, and the live margin for a value written as a markup extension.
    /// </summary>
    public static Thickness SourceMarginOf(ModelItem item)
    {
        string? text = item.Properties["Margin"].SourceText;
        if (string.IsNullOrWhiteSpace(text))
        {
            return default;
        }

        if (text.TrimStart().StartsWith('{'))
        {
            return MarginOf(item);
        }

        return ParseThickness(text) ?? MarginOf(item);
    }

    /// <summary>Parses a thickness as MAUI writes it: one, two (horizontal, vertical) or four values.</summary>
    public static Thickness? ParseThickness(string text)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        var values = new double[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }

        return values.Length switch
        {
            1 => new Thickness(values[0]),
            2 => new Thickness(values[0], values[1]),
            4 => new Thickness(values[0], values[1], values[2], values[3]),
            _ => null,
        };
    }

    /// <summary>Formats a thickness as MAUI reads it, as short as it can be written.</summary>
    public static string FormatThickness(Thickness m) =>
        m.Left == m.Right && m.Top == m.Bottom
            ? (m.Left == m.Top ? Format(m.Left) : $"{Format(m.Left)},{Format(m.Top)}")
            : $"{Format(m.Left)},{Format(m.Top)},{Format(m.Right)},{Format(m.Bottom)}";

    /// <summary>Writes WidthRequest/HeightRequest when resized, when already set, or when forced.</summary>
    public static void Size(PlacementRequest r, bool force)
    {
        ModelItem item = r.Item;
        if (force || r.IsResize || item.Properties["WidthRequest"].IsSet)
        {
            item.Properties["WidthRequest"].SetValue(Format(r.Bounds.Width));
        }

        if (force || r.IsResize || item.Properties["HeightRequest"].IsSet)
        {
            item.Properties["HeightRequest"].SetValue(Format(r.Bounds.Height));
        }
    }

    public static Rect ContentOf(ModelItem panel) => panel.View?.ContentBounds ?? panel.View?.Bounds ?? default;

    /// <summary>A layout alignment as written (<c>Start</c>, <c>Center</c>, <c>End</c>, <c>Fill</c>, and the obsolete <c>...AndExpand</c>), or null.</summary>
    public static LayoutAlignment? ParseAlignment(string? text)
    {
        string? value = text?.Trim();
        if (value is null)
        {
            return null;
        }

        if (value.EndsWith("AndExpand", StringComparison.Ordinal))
        {
            value = value[..^"AndExpand".Length];
        }

        return Enum.TryParse(value, ignoreCase: false, out LayoutAlignment alignment) ? alignment : null;
    }

    /// <summary>The horizontal alignment of an element: as written, else as live, else Fill.</summary>
    public static LayoutAlignment Horizontal(ModelItem item) =>
        ParseAlignment(item.Properties["HorizontalOptions"].SourceText)
            ?? (item.View?.PlatformObject is View v ? v.HorizontalOptions.Alignment : LayoutAlignment.Fill);

    /// <summary>The vertical alignment of an element: as written, else as live, else Fill.</summary>
    public static LayoutAlignment Vertical(ModelItem item) =>
        ParseAlignment(item.Properties["VerticalOptions"].SourceText)
            ?? (item.View?.PlatformObject is View v ? v.VerticalOptions.Alignment : LayoutAlignment.Fill);

    /// <summary>Whether the element is already laid out in this panel (a move inside it), rather than new or coming from another.</summary>
    public static bool IsChildOf(ModelItem item, ModelItem panel) =>
        item.View?.PlatformObject is Element element && panel.View?.PlatformObject is { } live && ReferenceEquals(element.Parent, live);
}

/// <summary>
/// AbsoluteLayout: <c>AbsoluteLayout.LayoutBounds="x,y,width,height"</c> inside the layout's padding. A dimension that is
/// <c>AutoSize</c> stays so unless that dimension is resized; a new element dropped without a size gets <c>AutoSize</c>.
/// Proportional components (<c>AbsoluteLayout.LayoutFlags</c>) stay proportional: the new proportion is written.
/// </summary>
public sealed class AbsoluteLayoutPlacementAdapter : PlacementAdapter
{
    private static readonly PropertyIdentifier[] Attached =
    [
        PropertyIdentifier.Attached(typeof(AbsoluteLayout), "LayoutBounds"), PropertyIdentifier.Attached(typeof(AbsoluteLayout), "LayoutFlags"),
    ];

    /// <inheritdoc/>
    public override bool IsFreeForm => true;

    /// <inheritdoc/>
    public override IEnumerable<PropertyIdentifier> GetAttachedProperties(ModelItem panel) => Attached;

    /// <inheritdoc/>
    public override void SetPosition(ModelItem panel, PlacementRequest request)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(request);
        ModelItem item = request.Item;
        Rect content = Place.ContentOf(panel);
        Thickness margin = Place.SourceMarginOf(item);
        AbsoluteLayoutFlags flags = Flags(item.Properties[typeof(AbsoluteLayout), "LayoutFlags"].SourceText);
        ModelProperty bounds = item.Properties[typeof(AbsoluteLayout), "LayoutBounds"];
        string[] old = bounds.SourceText?.Split(',', StringSplitOptions.TrimEntries) is { Length: 4 } parts ? parts : [];

        // The box the layout arranges the element in: its bounds with its margin around them.
        double width = request.Bounds.Width + margin.HorizontalThickness;
        double height = request.Bounds.Height + margin.VerticalThickness;
        double x = request.Bounds.X - margin.Left - content.X;
        double y = request.Bounds.Y - margin.Top - content.Y;

        // A resize changes the dimensions that changed: a side handle keeps the other dimension as written (it may be
        // AutoSize, or smaller than the control's minimum size on the surface).
        Rect? now = item.View?.Bounds;
        bool widthChanged = request.IsResize && (now is not Rect w0 || Math.Abs(w0.Width - request.Bounds.Width) > 0.5);
        bool heightChanged = request.IsResize && (now is not Rect h0 || Math.Abs(h0.Height - request.Bounds.Height) > 0.5);
        string w = Dimension(widthChanged, old.Length == 4 ? old[2] : null, width, content.Width, flags.HasFlag(AbsoluteLayoutFlags.WidthProportional));
        string h = Dimension(heightChanged, old.Length == 4 ? old[3] : null, height, content.Height, flags.HasFlag(AbsoluteLayoutFlags.HeightProportional));
        string left = flags.HasFlag(AbsoluteLayoutFlags.XProportional) ? Proportion(x, content.Width - width, old.Length == 4 ? old[0] : null) : Place.Format(x);
        string top = flags.HasFlag(AbsoluteLayoutFlags.YProportional) ? Proportion(y, content.Height - height, old.Length == 4 ? old[1] : null) : Place.Format(y);
        bounds.SetValue($"{left},{top},{w},{h}");

        if (request.IsResize)
        {
            // A size request written on the element follows its new size.
            if (widthChanged && item.Properties["WidthRequest"].IsSet)
            {
                item.Properties["WidthRequest"].SetValue(Place.Format(request.Bounds.Width));
            }

            if (heightChanged && item.Properties["HeightRequest"].IsSet)
            {
                item.Properties["HeightRequest"].SetValue(Place.Format(request.Bounds.Height));
            }
        }
    }

    // A size: kept as written when not resized (AutoSize stays AutoSize), AutoSize for a new element placed without a
    // size, else the new size (a proportion of the available size when the dimension is proportional).
    private static string Dimension(bool resized, string? old, double value, double available, bool proportional)
    {
        if (!resized)
        {
            return old ?? "AutoSize";
        }

        return proportional ? Proportion(value, available, old) : Place.Format(value);
    }

    // A proportional component, 0 to 1 with two decimals; the old value when there is no room to compute it.
    private static string Proportion(double value, double extent, string? old)
    {
        if (extent <= 0)
        {
            return old ?? "0";
        }

        return Math.Clamp(Math.Round(value / extent, 2), 0, 1).ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static AbsoluteLayoutFlags Flags(string? text)
    {
        AbsoluteLayoutFlags flags = AbsoluteLayoutFlags.None;
        foreach (string part in (text ?? string.Empty).Split([',', '|'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse(part, ignoreCase: true, out AbsoluteLayoutFlags flag))
            {
                flags |= flag;
            }
        }

        return flags;
    }
}

/// <summary>
/// Grid: <c>Grid.Row</c>/<c>Grid.Column</c> from the cell under the element's top-left corner, then a <c>Margin</c> from
/// that cell's corner with Start options when an element is dropped or comes from another layout; a filling element
/// then gets an explicit size so it keeps its size once aligned. A move, nudge or resize inside the same Grid keeps the
/// element's options and changes only its margin, cell and spans. Single-child containers use the same rule with one
/// cell. The cells are the Grid's columns and rows as its last arrange placed them (the spacing between tracks is in no
/// cell).
/// </summary>
public class GridPlacementAdapter : PlacementAdapter
{
    private static readonly PropertyIdentifier[] Attached =
    [
        PropertyIdentifier.Attached(typeof(Grid), "Row"), PropertyIdentifier.Attached(typeof(Grid), "Column"),
        PropertyIdentifier.Attached(typeof(Grid), "RowSpan"), PropertyIdentifier.Attached(typeof(Grid), "ColumnSpan"),
    ];

    /// <inheritdoc/>
    public override bool IsFreeForm => true;

    /// <summary>Gets a value indicating whether the panel has rows and columns (false for single-child containers).</summary>
    protected virtual bool HasCells => true;

    /// <inheritdoc/>
    public override IEnumerable<PropertyIdentifier> GetAttachedProperties(ModelItem panel) => HasCells ? Attached : [];

    /// <inheritdoc/>
    public override void SetPosition(ModelItem panel, PlacementRequest request)
    {
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(request);
        Rect content = Place.ContentOf(panel);
        (double[] columns, double[] rows, double columnSpacing, double rowSpacing) = HasCells && panel.View?.PlatformObject is Grid grid
            ? Tracks(grid, panel.View.Bounds, content)
            : ([content.Left, content.Right], [content.Top, content.Bottom], 0, 0);
        int column = Track(columns, request.Bounds.X);
        int row = Track(rows, request.Bounds.Y);
        ModelItem item = request.Item;
        if (Place.IsChildOf(item, panel))
        {
            // A move, nudge or resize inside the same panel: the element keeps its options, a filling element stays
            // filling; the cell and the spans follow the element's extent; only the margin sides the alignment uses
            // change, and a size only when it was written or the element was resized and does not fill.
            int lastColumn = Math.Max(column, Track(columns, request.Bounds.Right - 1));
            int lastRow = Math.Max(row, Track(rows, request.Bounds.Bottom - 1));
            if (HasCells)
            {
                Cell(item.Properties[typeof(Grid), "Column"], column);
                Cell(item.Properties[typeof(Grid), "Row"], row);
                Span(item.Properties[typeof(Grid), "ColumnSpan"], lastColumn - column + 1);
                Span(item.Properties[typeof(Grid), "RowSpan"], lastRow - row + 1);
            }

            LayoutAlignment h = Place.Horizontal(item);
            LayoutAlignment v = Place.Vertical(item);
            Thickness old = Place.SourceMarginOf(item);
            double left = request.Bounds.X - columns[column];
            double right = End(columns, lastColumn, columnSpacing) - request.Bounds.Right;
            double top = request.Bounds.Y - rows[row];
            double bottom = End(rows, lastRow, rowSpacing) - request.Bounds.Bottom;
            var margin = new Thickness(
                h == LayoutAlignment.End ? old.Left : left,
                v == LayoutAlignment.End ? old.Top : top,
                h == LayoutAlignment.Start ? old.Right : right,
                v == LayoutAlignment.Start ? old.Bottom : bottom);
            // A margin written as a markup extension ({StaticResource PagePadding}) stays while the live margin is what
            // the move asks for.
            ModelProperty marginProperty = item.Properties["Margin"];
            if (!IsExpression(marginProperty) || Place.FormatThickness(margin) != Place.FormatThickness(Place.MarginOf(item)))
            {
                marginProperty.SetValue(Place.FormatThickness(margin));
            }

            if (item.Properties["WidthRequest"].IsSet || (request.IsResize && h != LayoutAlignment.Fill))
            {
                item.Properties["WidthRequest"].SetValue(Place.Format(request.Bounds.Width));
            }

            if (item.Properties["HeightRequest"].IsSet || (request.IsResize && v != LayoutAlignment.Fill))
            {
                item.Properties["HeightRequest"].SetValue(Place.Format(request.Bounds.Height));
            }

            return;
        }

        if (HasCells)
        {
            Cell(item.Properties[typeof(Grid), "Column"], column);
            Cell(item.Properties[typeof(Grid), "Row"], row);
        }

        item.Properties["Margin"].SetValue($"{Place.Format(request.Bounds.X - columns[column])},{Place.Format(request.Bounds.Y - rows[row])},0,0");
        bool wasFilling = false;
        string? hs = item.Properties["HorizontalOptions"].SourceText;
        if (hs != "Start")
        {
            item.Properties["HorizontalOptions"].SetValue("Start");
            wasFilling |= hs is null || Place.ParseAlignment(hs) == LayoutAlignment.Fill;
        }

        string? vs = item.Properties["VerticalOptions"].SourceText;
        if (vs != "Start")
        {
            item.Properties["VerticalOptions"].SetValue("Start");
            wasFilling |= vs is null || Place.ParseAlignment(vs) == LayoutAlignment.Fill;
        }

        Place.Size(request, force: wasFilling);
    }

    // The end of a track: the next track's start less the spacing between them, or the last edge.
    private static double End(double[] edges, int track, double spacing) =>
        track + 1 < edges.Length - 1 ? edges[track + 1] - spacing : edges[^1];

    private static void Span(ModelProperty property, int value)
    {
        if (Unchanged(property, value))
        {
            return;
        }

        if (value <= 1)
        {
            if (property.IsSet)
            {
                property.ClearValue();
            }
        }
        else if (property.SourceText != value.ToString(CultureInfo.InvariantCulture))
        {
            property.SetValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }

    // Track edges of a live grid in root coordinates: each column's left edge and the last one's right edge (the same
    // for rows), as its last arrange placed them; before it was arranged, one cell over the content box.
    private static (double[] Columns, double[] Rows, double ColumnSpacing, double RowSpacing) Tracks(Grid grid, Rect bounds, Rect content)
    {
        if (!DesignXamlLoader.TryGetGridEdges(grid, out double[]? columns, out double[]? rows) || columns.Length < 2 || rows.Length < 2)
        {
            return ([content.Left, content.Right], [content.Top, content.Bottom], 0, 0);
        }

        return ([.. columns.Select(c => bounds.X + c)], [.. rows.Select(r => bounds.Y + r)], grid.ColumnSpacing, grid.RowSpacing);
    }

    // The track whose start is at or before the position (clamped to the tracks).
    private static int Track(double[] edges, double position)
    {
        int track = 0;
        for (int i = 0; i < edges.Length - 1; i++)
        {
            if (position >= edges[i] - 0.5)
            {
                track = i;
            }
        }

        return track;
    }

    // A cell or span written as a markup extension ({OnIdiom …}, {Binding …}) that the move leaves at its live value is
    // kept; a move to another cell replaces it.
    private static bool Unchanged(ModelProperty property, int value) =>
        IsExpression(property) && property.ComputedValue is int current && current == value;

    private static bool IsExpression(ModelProperty property) =>
        property.SourceText?.TrimStart() is { } text && text.StartsWith('{') && !text.StartsWith("{}", StringComparison.Ordinal);

    private static void Cell(ModelProperty property, int value)
    {
        string text = value.ToString(CultureInfo.InvariantCulture);
        if (property.SourceText?.Trim() == text || Unchanged(property, value))
        {
            // Unchanged: an explicit Grid.Column="0" stays as written.
            return;
        }

        if (value == 0)
        {
            if (property.IsSet)
            {
                property.ClearValue();
            }
        }
        else if (property.SourceText != text)
        {
            property.SetValue(text);
        }
    }
}

/// <summary>Single-child containers (ContentPage, ContentView, Border, ScrollView): a grid of one cell inside the content box.</summary>
public sealed class ContentPlacementAdapter : GridPlacementAdapter
{
    /// <inheritdoc/>
    protected override bool HasCells => false;
}

/// <summary>
/// Stack and flex layouts (VerticalStackLayout, HorizontalStackLayout, StackLayout, FlexLayout): the position comes from
/// the order; only the size changes.
/// </summary>
public sealed class FlowPlacementAdapter : PlacementAdapter
{
    // A FlexLayout's children (M2): their order, how they grow and shrink, their own alignment and their basis.
    private static readonly PropertyIdentifier[] FlexAttached =
    [
        PropertyIdentifier.Attached(typeof(FlexLayout), "Order"), PropertyIdentifier.Attached(typeof(FlexLayout), "Grow"),
        PropertyIdentifier.Attached(typeof(FlexLayout), "Shrink"), PropertyIdentifier.Attached(typeof(FlexLayout), "AlignSelf"),
        PropertyIdentifier.Attached(typeof(FlexLayout), "Basis"),
    ];

    /// <inheritdoc/>
    public override bool IsFreeForm => false;

    /// <inheritdoc/>
    public override IEnumerable<PropertyIdentifier> GetAttachedProperties(ModelItem panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        return panel.ItemType.IsAssignableTo(typeof(FlexLayout)) ? FlexAttached : [];
    }

    /// <inheritdoc/>
    public override void SetPosition(ModelItem panel, PlacementRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.IsResize)
        {
            Place.Size(request, force: true);
        }
    }
}
