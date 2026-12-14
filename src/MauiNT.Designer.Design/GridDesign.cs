// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Globalization;
using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Xaml.Design;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Design;

/// <summary>
/// Rows and columns of a Grid, as the rails and the smart tag edit them: insert a track by splitting the one under a
/// position (star and pixel sizes keep their kind, in proportion), insert next to a track, move, remove, resize a
/// track, and make it a pixel, star or Auto track. Children's <c>Grid.Row</c>/<c>Grid.Column</c> and spans follow.
/// Call inside an editing scope.
/// </summary>
/// <remarks>
/// MAUI writes a Grid's tracks in two forms: the compact attribute (<c>RowDefinitions="Auto,*,2*,40"</c>) and the
/// property element (<c>&lt;Grid.RowDefinitions&gt;&lt;RowDefinition Height="Auto"/&gt;</c>). An edit keeps the form the
/// Grid uses; a Grid without definitions of that axis gets the form of its other axis, or the property element when it
/// has none (Visual Studio's form, and the one the WPF designer writes). A track without a size (a
/// <c>&lt;RowDefinition/&gt;</c>) is a star track; the compact form writes it as <c>*</c>. The track sizes are those of
/// the Grid's last arrange (<see cref="DesignXamlLoader.TryGetGridEdges"/>); the <c>RowSpacing</c>/<c>ColumnSpacing</c>
/// between tracks belongs to no track.
/// </remarks>
public static class GridTracks
{
    /// <summary>Inserts a track by splitting the track under a position (root coordinates, design units).</summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="position">The split position, root coordinates.</param>
    /// <returns>The index of the new track.</returns>
    public static int Insert(ModelItem grid, bool rows, double position)
    {
        ArgumentNullException.ThrowIfNull(grid);
        (double[] starts, double[] sizes) = Tracks(grid, rows);
        var definitions = new Definitions(grid, rows);
        if (definitions.Count == 0)
        {
            // One implicit track becomes two.
            double total = sizes[0];
            double offset = Math.Clamp(position - starts[0], 1, Math.Max(1, total - 1));
            definitions.Create(Star(offset), Star(Math.Max(1, total - offset)));
            Shift(grid, rows, 0, starts[0] + offset);
            return 1;
        }

        int last = Math.Min(definitions.Count, sizes.Length) - 1;
        int index = 0;
        for (int i = 1; i <= last; i++)
        {
            if (position >= starts[i])
            {
                index = i;
            }
        }

        double left = Math.Clamp(position - starts[index], 1, Math.Max(1, sizes[index] - 1));
        double right = Math.Max(1, sizes[index] - left);
        // The track keeps its kind: pixels split into pixels, stars into stars, an Auto track into two Auto tracks.
        string? size = definitions.SizeOf(index);
        if (string.Equals(size?.Trim(), "Auto", StringComparison.OrdinalIgnoreCase))
        {
            definitions.Insert(index + 1, size!.Trim());
        }
        else
        {
            bool pixel = IsPixel(size);
            definitions.SetSize(index, pixel ? Format(left) : Star(left));
            definitions.Insert(index + 1, pixel ? Format(right) : Star(right));
        }

        Shift(grid, rows, index, starts[index] + left);
        return index + 1;
    }

    /// <summary>
    /// Inserts a new track before or after a track (Visual Studio's Insert Row/Column Before and After). The new track
    /// gets the size the track has as written (none when it has none). Children from the new track's position on move
    /// one track on; a child spanning across that position spans the new track too. A Grid without definitions (one
    /// implicit track) gets two.
    /// </summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="index">The track to insert next to.</param>
    /// <param name="after">After the track (true) or before it.</param>
    /// <returns>The index of the new track.</returns>
    public static int InsertAt(ModelItem grid, bool rows, int index, bool after)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var definitions = new Definitions(grid, rows);
        int count = Math.Max(1, definitions.Count);
        if (index < 0 || index >= count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"The Grid has {count} {(rows ? "rows" : "columns")}.");
        }

        int at = after ? index + 1 : index;
        if (definitions.Count == 0)
        {
            definitions.Create(null, null);
        }
        else
        {
            definitions.Insert(at, definitions.SizeOf(index));
        }

        foreach (ModelItem child in grid.Content.ToList())
        {
            ModelProperty cell = CellProperty(child, rows);
            ModelProperty span = SpanProperty(child, rows);
            if (IsExpression(cell))
            {
                // {OnIdiom …}, a binding: no number the designer can move; left as written.
                continue;
            }

            int start = Cell(cell);
            int length = Span(span);
            if (start >= at)
            {
                SetCell(cell, start + 1);
            }
            else if (start + length > at && !IsExpression(span))
            {
                SetSpan(span, length + 1);
            }
        }

        return at;
    }

    /// <summary>
    /// Swaps a track with the one before (-1) or after (+1) it (Visual Studio's Move Row/Column Before and After): the
    /// definitions trade places, attributes and all, and the children of the two tracks trade rows (or columns). Spans
    /// are kept; a child spanning both tracks stays where it is.
    /// </summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="index">The track.</param>
    /// <param name="by">-1 (before) or +1 (after).</param>
    public static void Move(ModelItem grid, bool rows, int index, int by)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var definitions = new Definitions(grid, rows);
        int other = index + by;
        if (by is not (-1 or 1) || index < 0 || index >= definitions.Count || other < 0 || other >= definitions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"Track {index} of {definitions.Count} {(rows ? "rows" : "columns")} cannot move {(by < 0 ? "before" : "after")}.");
        }

        int first = Math.Min(index, other);
        definitions.Swap(first);
        foreach (ModelItem child in grid.Content.ToList())
        {
            ModelProperty cell = CellProperty(child, rows);
            if (IsExpression(cell))
            {
                continue;
            }

            int value = Cell(cell);
            if (value == first && Span(SpanProperty(child, rows)) > 1)
            {
                // Spanning both tracks: still on the same two.
                continue;
            }

            if (value == first)
            {
                SetCell(cell, first + 1);
            }
            else if (value == first + 1)
            {
                SetCell(cell, first);
            }
        }
    }

    /// <summary>
    /// Removes a track (the rails' × and Visual Studio's Delete Row/Column): its children move to the previous track (or
    /// stay in the first), as Visual Studio does; a child spanning several tracks keeps its start and spans one track
    /// less. One track left is the same as none, so its definition goes too.
    /// </summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="index">The track.</param>
    public static void Remove(ModelItem grid, bool rows, int index)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var definitions = new Definitions(grid, rows);
        if (index < 0 || index >= definitions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"The Grid has {definitions.Count} {(rows ? "rows" : "columns")}.");
        }

        foreach (ModelItem child in grid.Content.ToList())
        {
            ModelProperty cell = CellProperty(child, rows);
            ModelProperty span = SpanProperty(child, rows);
            if (IsExpression(cell))
            {
                // {OnIdiom …}, a binding: no number the designer can move; left as written.
                continue;
            }

            int value = Cell(cell);
            int length = Span(span);
            if (length > 1 && value <= index && value + length > index && !IsExpression(span))
            {
                // Spanning the removed track: one track less, from the same start.
                SetSpan(span, length - 1);
            }
            else if (value > index || (value == index && index > 0))
            {
                SetCell(cell, value - 1);
            }
        }

        definitions.RemoveAt(index);
        if (definitions.Count == 1)
        {
            // One track is the same as none.
            definitions.RemoveAt(0);
        }
    }

    /// <summary>
    /// Resizes a track. When it and the next track are both star tracks, the two are resized together and stay stars:
    /// their total weight and total size are kept, so the rest of the Grid does not move (Visual Studio's rails). A star
    /// track before a pixel track stays a star: the pixel track gives or takes the space. Otherwise the track gets a size
    /// in pixels.
    /// </summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="index">The track.</param>
    /// <param name="size">The new size, design units.</param>
    public static void Resize(ModelItem grid, bool rows, int index, double size)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var definitions = new Definitions(grid, rows);
        if (index < 0 || index >= definitions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"The Grid has {definitions.Count} {(rows ? "rows" : "columns")}.");
        }

        string? own = definitions.SizeOf(index);
        string? next = index + 1 < definitions.Count ? definitions.SizeOf(index + 1) : null;
        bool hasNext = index + 1 < definitions.Count;
        (_, double[] sizes) = Tracks(grid, rows);
        if (hasNext && StarWeight(own) is double weight && StarWeight(next) is double nextWeight && index + 1 < sizes.Length)
        {
            double pair = sizes[index] + sizes[index + 1];
            if (pair > 2)
            {
                double first = Math.Clamp(size, 1, pair - 1);
                double total = weight + nextWeight;
                definitions.SetSize(index, Weight(total * first / pair));
                definitions.SetSize(index + 1, Weight(total * (pair - first) / pair));
                return;
            }
        }

        if (StarWeight(own) is not null && index < sizes.Length)
        {
            // A star track stays a star track (Visual Studio's rails): the gridline moves by taking the space from (or
            // giving it to) the pixel track after it, and the star weight is set so the track gets the new size next to
            // the Grid's other star tracks.
            double delta = size - sizes[index];
            bool nextPixel = hasNext && index + 1 < sizes.Length && IsPixel(next);
            double otherWeights = 0, otherLengths = 0;
            for (int i = 0; i < definitions.Count && i < sizes.Length; i++)
            {
                if (i != index && StarWeight(definitions.SizeOf(i)) is double w)
                {
                    otherWeights += w;
                    otherLengths += sizes[i];
                }
            }

            if (nextPixel)
            {
                double nextSize = Math.Max(1, sizes[index + 1] - delta);
                definitions.SetSize(index + 1, Format(nextSize));
                delta = sizes[index + 1] - nextSize;
                if (otherWeights > 0 && otherLengths > 0)
                {
                    // The star space grows by what the pixel track gave; this track takes all of it.
                    double mine = Math.Max(1, sizes[index] + delta);
                    definitions.SetSize(index, Weight(mine * otherWeights / otherLengths));
                }

                return;
            }

            if (otherWeights > 0 && otherLengths > 0)
            {
                // No pixel track to take from: the star space is shared again with the other star tracks.
                double space = sizes[index] + otherLengths;
                double mine = Math.Clamp(size, 1, Math.Max(1, space - 1));
                definitions.SetSize(index, Weight(mine * otherWeights / Math.Max(1, space - mine)));
                return;
            }
        }

        definitions.SetSize(index, Format(Math.Max(1, size)));
    }

    /// <summary>
    /// Makes a track a pixel, star or Auto track, keeping its current size where it can (Visual Studio's rail menu): a
    /// pixel track gets its laid-out size; a star track gets the weight that gives it its current size next to the
    /// Grid's other star tracks (or <c>*</c> when there are none); Auto sizes it to its content.
    /// </summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <param name="index">The track.</param>
    /// <param name="kind">pixel, star or auto.</param>
    public static void SetSizeKind(ModelItem grid, bool rows, int index, string kind)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var definitions = new Definitions(grid, rows);
        if (index < 0 || index >= definitions.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(index), $"The Grid has {definitions.Count} {(rows ? "rows" : "columns")}.");
        }

        (_, double[] sizes) = Tracks(grid, rows);
        double actual = index < sizes.Length ? sizes[index] : 0;
        switch (kind)
        {
            case "pixel":
                definitions.SetSize(index, Format(Math.Max(1, actual)));
                break;
            case "auto":
                definitions.SetSize(index, "Auto");
                break;
            case "star":
            {
                // Weight per unit of size of the other star tracks.
                double weights = 0, lengths = 0;
                for (int i = 0; i < definitions.Count && i < sizes.Length; i++)
                {
                    if (i != index && StarWeight(definitions.SizeOf(i)) is double w)
                    {
                        weights += w;
                        lengths += sizes[i];
                    }
                }

                definitions.SetSize(index, weights > 0 && lengths > 0 && actual > 0 ? Weight(actual * weights / lengths) : "*");
                break;
            }

            default:
                throw new ArgumentException($"'{kind}' is not a track size kind (pixel, star or auto).", nameof(kind));
        }
    }

    /// <summary>The number of rows or columns written (0 for a Grid without definitions of that axis).</summary>
    /// <param name="grid">The Grid.</param>
    /// <param name="rows">Rows (true) or columns.</param>
    /// <returns>The number of definitions.</returns>
    public static int Count(ModelItem grid, bool rows)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return new Definitions(grid, rows).Count;
    }

    /// <summary>
    /// The start (root coordinates) and size of each track as the Grid's last arrange placed them; one track over the
    /// Grid's content box before it was arranged.
    /// </summary>
    internal static (double[] Starts, double[] Sizes) Tracks(ModelItem grid, bool rows)
    {
        Rect bounds = grid.View?.Bounds ?? default;
        if (grid.View?.PlatformObject is Grid live && DesignXamlLoader.TryGetGridEdges(live, out double[]? columns, out double[]? rowEdges)
            && (rows ? rowEdges : columns) is { Length: >= 2 } edges)
        {
            double origin = rows ? bounds.Y : bounds.X;
            double spacing = rows ? live.RowSpacing : live.ColumnSpacing;
            int n = edges.Length - 1;
            double[] starts = new double[n];
            double[] sizes = new double[n];
            for (int i = 0; i < n; i++)
            {
                starts[i] = origin + edges[i];
                sizes[i] = Math.Max(0, edges[i + 1] - edges[i] - (i < n - 1 ? spacing : 0));
            }

            return (starts, sizes);
        }

        Rect content = grid.View?.ContentBounds ?? bounds;
        return ([rows ? content.Y : content.X], [rows ? content.Height : content.Width]);
    }

    // A size in pixels as written ("120", not "Auto" or a star).
    private static bool IsPixel(string? text) =>
        text is not null && double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _);

    // The weight of a star size ("*" or unset is 1, "2.5*" is 2.5), or null for pixel and Auto sizes.
    private static double? StarWeight(string? text)
    {
        string t = (text ?? "*").Trim();
        if (!t.EndsWith('*'))
        {
            return null;
        }

        return t.Length == 1 ? 1 : double.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double w) ? w : null;
    }

    // A star weight as written: "*" for 1, otherwise up to two decimals ("2*", "0.75*").
    private static string Weight(double weight)
    {
        double rounded = Math.Max(0.01, Math.Round(weight, 2));
        return rounded == 1 ? "*" : rounded.ToString("0.##", CultureInfo.InvariantCulture) + "*";
    }

    // Children after the split track move one on; children in the split track whose start is past the split move too.
    // A child that straddles the split (starts before it and ends after it) spans the new track too, so it keeps its
    // place and size (Visual Studio's rails).
    private static void Shift(ModelItem grid, bool rows, int index, double split)
    {
        foreach (ModelItem child in grid.Content.ToList())
        {
            ModelProperty cell = CellProperty(child, rows);
            ModelProperty span = SpanProperty(child, rows);
            if (IsExpression(cell))
            {
                // {OnIdiom …}, a binding: no number the designer can move; left as written.
                continue;
            }

            int value = Cell(cell);
            int length = Span(span);
            if (value > index)
            {
                SetCell(cell, value + 1);
                continue;
            }

            if (value + length - 1 < index)
            {
                // Ends before the split track.
                continue;
            }

            (double Start, double End)? extent = child.View is { } view
                ? rows ? (view.Bounds.Top, view.Bounds.Bottom) : (view.Bounds.Left, view.Bounds.Right)
                : null;
            if (value == index && extent is { } e && e.Start >= split)
            {
                SetCell(cell, value + 1);
            }
            else if ((extent is { } x ? x.End > split : value < index) && !IsExpression(span))
            {
                SetSpan(span, length + 1);
            }
        }
    }

    private static ModelProperty CellProperty(ModelItem child, bool rows) => child.Properties[typeof(Grid), rows ? "Row" : "Column"];

    private static ModelProperty SpanProperty(ModelItem child, bool rows) => child.Properties[typeof(Grid), rows ? "RowSpan" : "ColumnSpan"];

    // A markup extension ({OnIdiom}, {Binding}) rather than a number; "{}" escapes text.
    private static bool IsExpression(ModelProperty property) =>
        property.SourceText?.TrimStart() is { } text && text.StartsWith('{') && !text.StartsWith("{}", StringComparison.Ordinal);

    private static int Cell(ModelProperty cell) =>
        int.TryParse(cell.SourceText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? Math.Max(0, value) : 0;

    // The span as written; one written as a markup extension is its live value (1 without one), and is never rewritten.
    private static int Span(ModelProperty span) =>
        IsExpression(span) ? (span.ComputedValue is int live ? Math.Max(1, live) : 1)
        : int.TryParse(span.SourceText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? Math.Max(1, value) : 1;

    private static void SetSpan(ModelProperty span, int value)
    {
        if (value <= 1)
        {
            if (span.IsSet)
            {
                span.ClearValue();
            }
        }
        else
        {
            span.SetValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static void SetCell(ModelProperty cell, int value)
    {
        if (value <= 0)
        {
            if (cell.IsSet)
            {
                cell.ClearValue();
            }
        }
        else
        {
            cell.SetValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static string Star(double size) => Format(size) + "*";

    private static string Format(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>
    /// The definitions of one axis as written: the compact attribute (<c>RowDefinitions="Auto,*,40"</c>, every track
    /// with its size) or the property element (a <c>RowDefinition</c> each, the size optional).
    /// </summary>
    private sealed class Definitions(ModelItem grid, bool rows)
    {
        private string Name => rows ? "RowDefinitions" : "ColumnDefinitions";

        private string SizeName => rows ? "Height" : "Width";

        private ModelProperty Property => grid.Properties[Name];

        // The compact form's sizes, or null when the axis is not written that way.
        private List<string>? Compact
        {
            get
            {
                if (Property.SourceText is not { } text)
                {
                    return null;
                }

                if (text.TrimStart().StartsWith('{'))
                {
                    throw new InvalidOperationException($"The Grid's {Name} are set by a markup extension: edit them in the XAML.");
                }

                return text.Trim().Length == 0 ? [] : [.. text.Split(',').Select(s => s.Trim())];
            }
        }

        public int Count => Compact?.Count ?? Property.Collection.Count;

        /// <summary>A track's size as written; null for a definition without one.</summary>
        public string? SizeOf(int index) => Compact is { } list ? list[index] : Property.Collection[index].Properties[SizeName].SourceText;

        public void SetSize(int index, string? size)
        {
            if (Compact is { } list)
            {
                list[index] = size ?? "*";
                Write(list);
                return;
            }

            ModelProperty property = Property.Collection[index].Properties[SizeName];
            if (size is not null)
            {
                property.SetValue(size);
            }
            else if (property.IsSet)
            {
                property.ClearValue();
            }
        }

        public void Insert(int index, string? size)
        {
            if (Compact is { } list)
            {
                list.Insert(index, size ?? "*");
                Write(list);
                return;
            }

            Property.Collection.Insert(index, NewDefinition(size));
        }

        public void RemoveAt(int index)
        {
            if (Compact is { } list)
            {
                list.RemoveAt(index);
                Write(list);
                return;
            }

            ModelItemCollection collection = Property.Collection;
            collection.Remove(collection[index]);
        }

        // The track at first + 1 goes before the one at first: the definition element and everything in it.
        public void Swap(int first)
        {
            if (Compact is { } list)
            {
                (list[first], list[first + 1]) = (list[first + 1], list[first]);
                Write(list);
                return;
            }

            ModelItemCollection collection = Property.Collection;
            collection.Insert(first, collection[first + 1]);
        }

        /// <summary>The first definitions of the axis, in the form of the other axis (the property element when it has none).</summary>
        public void Create(params string?[] sizes)
        {
            var other = new Definitions(grid, !rows);
            if (other.Compact is not null)
            {
                Write([.. sizes.Select(s => s ?? "*")]);
                return;
            }

            foreach (string? size in sizes)
            {
                Property.Collection.Add(NewDefinition(size));
            }
        }

        private void Write(List<string> sizes)
        {
            if (sizes.Count == 0)
            {
                Property.ClearValue();
                return;
            }

            // The separator as the document writes it ("Auto,*" or "Auto, *").
            string separator = Property.SourceText?.Contains(", ", StringComparison.Ordinal) == true ? ", " : ",";
            Property.SetValue(string.Join(separator, sizes));
        }

        private ModelItem NewDefinition(string? size)
        {
            ModelItem definition = ModelFactory.CreateItem(grid.Context, rows ? typeof(RowDefinition) : typeof(ColumnDefinition));
            if (size is not null)
            {
                definition.Properties[SizeName].SetValue(size);
            }

            return definition;
        }
    }
}

/// <summary>
/// Smart-tag actions of a Grid: add a row or column (the last track split in two, as a click on the rail there would),
/// remove the last one, and the spacing between tracks.
/// </summary>
public sealed class GridActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        yield return new DesignerActionHeader("Grid");
        yield return new DesignerActionMethod("Add row", g => AddLast(g, rows: true));
        yield return new DesignerActionMethod("Add column", g => AddLast(g, rows: false));
        yield return new DesignerActionMethod("Remove last row", g => RemoveLast(g, rows: true));
        yield return new DesignerActionMethod("Remove last column", g => RemoveLast(g, rows: false));
        yield return new DesignerActionProperty("RowSpacing", PropertyIdentifier.Of("RowSpacing"));
        yield return new DesignerActionProperty("ColumnSpacing", PropertyIdentifier.Of("ColumnSpacing"));
    }

    // Splits the last track in half.
    private static void AddLast(ModelItem grid, bool rows)
    {
        (double[] starts, double[] sizes) = GridTracks.Tracks(grid, rows);
        int count = GridTracks.Count(grid, rows);
        int last = Math.Clamp(count - 1, 0, sizes.Length - 1);
        GridTracks.Insert(grid, rows, starts[last] + (sizes[last] / 2));
    }

    private static void RemoveLast(ModelItem grid, bool rows)
    {
        int count = GridTracks.Count(grid, rows);
        if (count > 0)
        {
            GridTracks.Remove(grid, rows, count - 1);
        }
    }
}
