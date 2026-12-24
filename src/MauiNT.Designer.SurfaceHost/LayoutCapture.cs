// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls.Xaml.Design;
using Microsoft.Maui.Layouts;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The layout of a document's elements as MAUI NT laid them out, in design units and window coordinates, for the
/// server's selection, hit tests, glyphs and snaplines (the server owns the decisions; the host only measures). Call on
/// the UI thread.
/// </summary>
internal static class LayoutCapture
{
    public static HostElementLayout[] Capture(LoadedDocument load, HostDesign? design = null)
    {
        if (load.Document is not { } document)
        {
            return [];
        }

        // Elements on the surface: mapped objects that are visual elements drawn in the window (resources, brushes and
        // definitions have no box of their own).
        var byIndex = new Dictionary<int, (VisualElement Element, MgView View)>();
        foreach ((int index, object instance) in load.Objects)
        {
            if (instance is VisualElement element && ViewOf(element) is { } view && view.Root is not null)
            {
                byIndex[index] = (element, view);
            }
        }

        // The parts of the template being edited (Phase 15g): their parent is the enclosing part, or the scope's element.
        IReadOnlyDictionary<int, VisualElement> parts = design?.TemplateParts ?? new Dictionary<int, VisualElement>();
        int scope = design?.TemplateScope ?? -1;
        var partParents = new Dictionary<int, int>();
        int preview = -1;
        if (design?.TemplatePreview is { } shown && scope >= 0 && !byIndex.ContainsKey(scope) && ViewOf(shown) is { Root: not null } shownView)
        {
            // A template previewed in App.xaml or a resource dictionary (Phase 15h): the preview stands for the
            // ControlTemplate element, under the document's root.
            byIndex[scope] = (shown, shownView);
            preview = scope;
        }

        foreach ((int index, VisualElement part) in parts)
        {
            if (byIndex.ContainsKey(index) || index >= document.Elements.Count || ViewOf(part) is not { Root: not null } partView)
            {
                continue;
            }

            int parent = scope;
            for (XamlElement? p = document.Elements[index].Parent; p is not null; p = p.Parent)
            {
                if (parts.ContainsKey(p.Index))
                {
                    parent = p.Index;
                    break;
                }
            }

            byIndex[index] = (part, partView);
            partParents[index] = parent;
        }

        // The chrome of page roots (M6): Shell's items, toolbar and menu bar items, the tabs of a TabbedPage.
        Dictionary<int, PageParts.Part> chrome = design?.TemplateScope is null ? PageParts.Capture(load) : [];
        foreach (int onSurface in byIndex.Keys)
        {
            chrome.Remove(onSurface);
        }

        // Inherited elements (visual inheritance): where they are in the live tree, not in the document, is their place.
        Dictionary<object, int>? liveIndexes = null;
        Dictionary<int, int>? order = null;
        if (document.Inherited.Count > 0 && load.Root is Element liveRoot)
        {
            liveIndexes = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
            foreach ((int index, (VisualElement element, _)) in byIndex)
            {
                liveIndexes[element] = index;
            }

            order = DrawingOrder(liveRoot, liveIndexes);
        }

        bool IsInherited(int index) => liveIndexes is not null && document.InheritedBy(document.Elements[index]) is not null;
        var result = new List<HostElementLayout>(byIndex.Count + chrome.Count);
        int LaidOutParentOf(int index)
        {
            for (XamlElement? p = document.Elements[index].Parent; p is not null; p = p.Parent)
            {
                if ((byIndex.ContainsKey(p.Index) && !partParents.ContainsKey(p.Index)) || chrome.ContainsKey(p.Index))
                {
                    return p.Index;
                }
            }

            return -1;
        }

        foreach ((int index, PageParts.Part part) in chrome)
        {
            object instance = load.Objects[index];
            HostContainerKind kind = PageParts.ContainerOf(instance);
            XamlElement own = document.Elements[index];
            result.Add(new HostElementLayout
            {
                Index = index,
                ParentIndex = LaidOutParentOf(index),
                TypeName = instance.GetType().Name,
                X = part.Bounds.X,
                Y = part.Bounds.Y,
                Width = part.Bounds.Width,
                Height = part.Bounds.Height,
                Margin = [0, 0, 0, 0],
                Container = kind,
                // A ShellContent takes a page while it has none (no page inside, no ContentTemplate).
                AcceptsChildren = kind == HostContainerKind.Panel
                    || (kind == HostContainerKind.Content && !own.Elements.Any(e => !e.IsPropertyElement || e.LocalName.EndsWith(".ContentTemplate", StringComparison.Ordinal)) && own.Attribute("ContentTemplate") is null),
                HasActions = design?.HasActions(index) == true,
                InMenu = part.Above,
            });
        }

        foreach ((int index, (VisualElement element, MgView view)) in byIndex.OrderBy(p => p.Key))
        {
            int parent = -1;
            if (partParents.TryGetValue(index, out int partParent))
            {
                parent = partParent;
            }
            else if (index == preview)
            {
                parent = 0;
            }
            else if (IsInherited(index))
            {
                parent = LiveParent(element, liveIndexes!) ?? 0;
            }
            else
            {
                parent = LaidOutParentOf(index);
            }

            Rect bounds = view.BoundsInRoot();
            (double[]? columns, double[]? rows) = element is Grid grid ? GridEdges(grid, bounds) : default;
            Thickness margin = element is View v ? v.Margin : default;
            HostContainerKind container = ContainerOf(element);
            LayoutOptions? horizontal = (element as View)?.HorizontalOptions;
            LayoutOptions? vertical = (element as View)?.VerticalOptions;
            // A snap line provider's baseline replaces the measured one.
            HostSnapLine[]? snapLines = design?.SnapLines(index);
            result.Add(new HostElementLayout
            {
                Index = index,
                ParentIndex = parent,
                Order = order?.GetValueOrDefault(index, index),
                TypeName = element.GetType().Name,
                X = bounds.X,
                Y = bounds.Y,
                Width = bounds.Width,
                Height = bounds.Height,
                Margin = [margin.Left, margin.Top, margin.Right, margin.Bottom],
                Container = container,
                Columns = columns,
                Rows = rows,
                Cell = element is View child && !IsInherited(index) ? CellOf(child) : null,
                ContentBox = container == HostContainerKind.None ? null : ContentBoxArray(element, bounds),
                AcceptsChildren = container is HostContainerKind.Grid or HostContainerKind.Canvas or HostContainerKind.Panel
                    || (container == HostContainerKind.Content && ContentOf(element) is null),
                // Placed by position (AbsoluteLayout.LayoutBounds, a Grid's cell and margin, a content host's margin)
                // rather than by order (stack and flex layouts), as the placement adapters of MauiNT.Designer.Design do.
                FreeForm = container is HostContainerKind.Canvas or HostContainerKind.Grid or HostContainerKind.Content,
                // MAUI NT's Tab order leaves out a view with MgSemanticProperties.IsTabStop="False".
                IsTabStop = element is View { IsEnabled: true } && element is not Layout && element is not ContentView && MgSemanticProperties.GetIsTabStop(element),
                // A templated view (ContentView, RadioButton, a TemplatedView) has a ControlTemplate to edit.
                IsControl = element is TemplatedView,
                // What F2 (HostDesign.TextEdit) edits the text of.
                HasText = element is Label or Button or Entry or Editor or SearchBar or RadioButton,
                IsPanel = element is Layout,
                ShowsDesignBorder = HasNoBorder(element),
                IsScrollViewer = element is ScrollView,
                HasActions = design?.HasActions(index) == true,
                DefaultEvent = design?.DefaultEvent(index),
                TemplateOf = partParents.ContainsKey(index) ? scope : null,
                AdditionalTemplates = design?.AdditionalTemplates(index),
                HorizontalAlignment = horizontal is { } h ? Alignment(h.Alignment, "Left", "Right") : null,
                VerticalAlignment = vertical is { } w ? Alignment(w.Alignment, "Top", "Bottom") : null,
                // The size limits of a resize. A layout that sizes the element itself (AbsoluteLayout.LayoutBounds)
                // wins over them, so a limit the element is already past (a theme's minimum height on a Button laid
                // out smaller) only keeps it from going further.
                Baseline = snapLines?.FirstOrDefault(l => l.Type == "baseline")?.Offset ?? Baseline(view),
                SnapLines = snapLines,
                MinWidth = element.MinimumWidthRequest > 0 ? Math.Min(element.MinimumWidthRequest, bounds.Width) : null,
                MinHeight = element.MinimumHeightRequest > 0 ? Math.Min(element.MinimumHeightRequest, bounds.Height) : null,
                MaxWidth = double.IsFinite(element.MaximumWidthRequest) ? Math.Max(element.MaximumWidthRequest, bounds.Width) : null,
                MaxHeight = double.IsFinite(element.MaximumHeightRequest) ? Math.Max(element.MaximumHeightRequest, bounds.Height) : null,

                // An open flyout (Shell's, a FlyoutPage's) is drawn above the page (M6).
                InMenu = PageParts.InOpenFlyout(view),
            });
        }

        result.Sort((a, b) => a.Index.CompareTo(b.Index));

        // The elements shown in open menus (Phase 16q): their parents are their XAML ancestors (the owner, the menu).
        if (design is not null)
        {
            int ParentOf(int index)
            {
                for (XamlElement? p = document.Elements[index].Parent; p is not null; p = p.Parent)
                {
                    if (byIndex.ContainsKey(p.Index) || chrome.ContainsKey(p.Index) || design.MenuParts.ContainsKey(p.Index))
                    {
                        return p.Index;
                    }
                }

                return -1;
            }

            result.AddRange(design.MenuLayouts(ParentOf).Where(e => !byIndex.ContainsKey(e.Index) && !chrome.ContainsKey(e.Index)));
        }

        return [.. result];
    }

    /// <summary>The index of the nearest element around one that the document has, or null.</summary>
    internal static int? LiveParent(Element element, IReadOnlyDictionary<object, int> indexes)
    {
        for (Element? e = element.Parent; e is not null; e = e.Parent)
        {
            if (indexes.TryGetValue(e, out int index))
            {
                return index;
            }
        }

        return null;
    }

    private static Dictionary<int, int> DrawingOrder(Element root, Dictionary<object, int> indexes)
    {
        var order = new Dictionary<int, int>();
        void Visit(IVisualTreeElement element)
        {
            if (indexes.TryGetValue(element, out int index))
            {
                order.TryAdd(index, order.Count);
            }

            foreach (IVisualTreeElement child in element.GetVisualChildren())
            {
                Visit(child);
            }
        }

        Visit(root);
        return order;
    }

    /// <summary>A Grid's column and row edges in root coordinates, or nulls before it has been arranged.</summary>
    public static (double[]? Columns, double[]? Rows) GridEdges(Grid grid, Rect bounds)
    {
        if (!DesignXamlLoader.TryGetGridEdges(grid, out double[]? columns, out double[]? rows))
        {
            return default;
        }

        return ([.. columns.Select(x => bounds.X + x)], [.. rows.Select(y => bounds.Y + y)]);
    }

    // The cell (x, y, width, height in root coordinates) a view is aligned in by its options and margin (its alignment
    // pins): a Grid child's cell, or the content box of a single-child container (ContentPage, ContentView, Border).
    // A container that draws no border of its own: a Layout (Grid, StackLayout, AbsoluteLayout ...), a ContentView, a
    // Border without a stroke, and an empty modern control that draws nothing of its extent (IsEmptyModern). The designer outlines it, as Visual Studio does a borderless Panel.
    internal static bool HasNoBorder(Element element) => element switch
    {
        Layout => true,
        // A plain ContentView, not a control built on it (QueryBuilder, NumericUpDown), which draws its own.
        ContentView when element.GetType() == typeof(ContentView) => true,
        Border border => border.Stroke is null || border.StrokeThickness <= 0,
        _ => IsEmptyModern(element),
    };

    // The modern controls that draw nothing of their extent while they are empty, by type (a derived one too), with
    // what they show: the collections, arrays or sources that are all empty or unset while they are.
    private static readonly Dictionary<string, string[]> EmptyModern = new(StringComparer.Ordinal)
    {
        ["MauiNt.Modern.ActivityTimeline"] = ["Items"],
        ["MauiNt.Modern.ApprovalTrail"] = ["Steps"],
        ["MauiNt.Modern.AvatarGroup"] = ["Items"],
        ["MauiNt.Modern.ChartView"] = ["Series"],
        ["MauiNt.Modern.ChipGroup"] = ["ItemsSource"],
        ["MauiNt.Modern.KanbanBoard"] = ["Columns"],
        ["MauiNt.Modern.OrgChart"] = ["Roots"],
        ["MauiNt.Modern.ProgressStepper"] = ["Steps"],
        ["MauiNt.Modern.SegmentedButton"] = ["Segments"],
        ["MauiNt.Modern.Sparkline"] = ["Values"],
    };

    // Whether an element is one of those modern controls, and empty: the designer outlines it until it shows something.
    internal static bool IsEmptyModern(object element)
    {
        for (Type? type = element.GetType(); type is not null; type = type.BaseType)
        {
            if (type.FullName is not { } name || !EmptyModern.TryGetValue(name, out string[]? shown))
            {
                continue;
            }

            foreach (string property in shown)
            {
                System.Reflection.PropertyInfo? info = null;
                for (Type? t = element.GetType(); t is not null && info is null; t = t.BaseType)
                {
                    info = t.GetProperty(property, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
                }

                object? value = info?.GetIndexParameters().Length == 0 ? info.GetValue(element) : null;
                bool empty = value switch
                {
                    null => true,
                    string text => text.Length == 0,
                    System.Collections.ICollection collection => collection.Count == 0,
                    System.Collections.IEnumerable sequence => !sequence.GetEnumerator().MoveNext(),
                    _ => false,
                };
                if (!empty)
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static double[]? CellOf(View child)
    {
        if (child.Parent is Grid grid)
        {
            return CellOf(grid, child);
        }

        return child.Parent is ContentPage or ContentView or Border && child.Parent is VisualElement parent && ViewOf(parent) is { } view
            ? ContentBoxArray(parent, view.BoundsInRoot())
            : null;
    }

    // A Grid child's cell: its columns and rows, spans clamped to the grid as the Grid's layout clamps them.
    private static double[]? CellOf(Grid grid, View child)
    {
        if (ViewOf(grid) is not { } view || GridEdges(grid, view.BoundsInRoot()) is not ({ } columns, { } rows))
        {
            return null;
        }

        int column = Math.Clamp(Grid.GetColumn(child), 0, columns.Length - 2);
        int columnSpan = Math.Clamp(Grid.GetColumnSpan(child), 1, columns.Length - 1 - column);
        int row = Math.Clamp(Grid.GetRow(child), 0, rows.Length - 2);
        int rowSpan = Math.Clamp(Grid.GetRowSpan(child), 1, rows.Length - 1 - row);
        double x = columns[column];
        double y = rows[row];
        // An edge before the last is the next column's left edge: the spacing before it is not in the cell.
        double right = columns[column + columnSpan] - (column + columnSpan < columns.Length - 1 ? grid.ColumnSpacing : 0);
        double bottom = rows[row + rowSpan] - (row + rowSpan < rows.Length - 1 ? grid.RowSpacing : 0);
        return [x, y, right - x, bottom - y];
    }

    /// <summary>
    /// The baseline of the first line of text an element shows (its own, or its first descendant's that draws text: a
    /// Border's Label), from its top, as MAUI NT's text layout placed it; null when it shows no text (Phase 16b).
    /// </summary>
    internal static double? Baseline(MgView view)
    {
        if (view.Width <= 0 || view.Height <= 0 || FirstText(view) is not ({ } text, double baseline))
        {
            return null;
        }

        double y = text.ToRoot(new Point(0, baseline)).Y - view.BoundsInRoot().Y;
        return double.IsFinite(y) ? Math.Round(y, 2) : null;
    }

    private static (MgView View, double Baseline)? FirstText(MgView view)
    {
        if (view is IMgTextBaseline { FirstBaseline: double baseline })
        {
            return (view, baseline);
        }

        foreach (MgView child in view.Children)
        {
            if (child.IsVisible && child.Width > 0 && child.Height > 0 && FirstText(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The MAUI NT view that draws an element, or null when it has none (not shown, or not created yet).</summary>
    public static MgView? ViewOf(VisualElement element) => element.Handler?.PlatformView as MgView;

    /// <summary>How a container places its children, as the server's placement adapters know them.</summary>
    public static HostContainerKind ContainerOf(VisualElement element) => element switch
    {
        Shell or TabbedPage => HostContainerKind.Panel,
        Grid => HostContainerKind.Grid,
        AbsoluteLayout => HostContainerKind.Canvas,
        Layout => HostContainerKind.Panel,
        ContentPage or ContentView or Border or ScrollView => HostContainerKind.Content,
        _ => HostContainerKind.None,
    };

    private static object? ContentOf(VisualElement element) => element switch
    {
        ContentPage page => page.Content,
        ContentView view => view.Content,
        Border border => border.Content,
        ScrollView scroll => scroll.Content,
        _ => null,
    };

    private static double[] ContentBoxArray(VisualElement element, Rect bounds)
    {
        Rect box = ContentBox(element, bounds);
        return [box.X, box.Y, box.Width, box.Height];
    }

    /// <summary>A container's bounds minus its padding (and a Border's stroke): where its children are laid out.</summary>
    internal static Rect ContentBox(VisualElement element, Rect bounds)
    {
        Thickness padding = element switch
        {
            Layout layout => layout.Padding,
            Page page => page.Padding,
            ContentView view => view.Padding,
            Border border => border.Padding,
            ScrollView scroll => scroll.Padding,
            _ => default,
        };
        double stroke = element is Border b ? b.StrokeThickness : 0;
        double left = bounds.X + padding.Left + stroke;
        double top = bounds.Y + padding.Top + stroke;
        double width = Math.Max(0, bounds.Width - padding.HorizontalThickness - (2 * stroke));
        double height = Math.Max(0, bounds.Height - padding.VerticalThickness - (2 * stroke));
        return new Rect(left, top, width, height);
    }

    private static string Alignment(LayoutAlignment alignment, string start, string end) => alignment switch
    {
        LayoutAlignment.Start => start,
        LayoutAlignment.Center => "Center",
        LayoutAlignment.End => end,
        _ => "Stretch",
    };
}
