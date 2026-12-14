// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Context flyouts shown open on the surface (Phase 16q), Visual Studio's ContextMenu designer as MAUI has it: while
/// an element with a <c>FlyoutBase.ContextFlyout</c>, its MenuFlyout or one of the flyout's items is selected, the
/// menu is shown below its owner, and a selected MenuFlyoutSubItem (or one holding the selection) shows its items to
/// the right. This is view state only: nothing is written to the XAML.
/// </summary>
/// <remarks>
/// MAUI NT draws a context flyout as a popup of its own while it is open, from the flyout's items; it cannot be opened
/// without a pointer. The designer shows a stand-in instead: a card per menu with a row per item (text, a separator
/// line, a submenu arrow), in the window's overlay layer above the document, each card and row standing for its
/// element of the document (its bounds; the property grid still reads the flyout's own objects).
/// </remarks>
internal sealed partial class HostDesign
{
    private readonly Dictionary<int, View> menuParts = [];
    private MgViewOverlay? menuOverlay;
    private string menusShownFor = string.Empty;

    /// <summary>Gets the document's elements shown in the open menus: element index to the stand-in view.</summary>
    public IReadOnlyDictionary<int, View> MenuParts => menuParts;

    /// <summary>Gets the path of the element the menus are shown for, kept across reloads, or null.</summary>
    public int[]? MenuPath { get; private set; }

    /// <summary>
    /// Shows the menus for a selected element (or none for -1). Returns whether the shown menus changed. Use on the
    /// UI thread, with the document laid out.
    /// </summary>
    /// <param name="index">The primary selection, or -1.</param>
    /// <param name="layout">Lays the window out again (the menus are laid out with it).</param>
    public bool ShowMenusFor(int index, Action layout)
    {
        XamlDocument document = Model.Document;
        XamlElement? selected = TemplateScope is null && index >= 0 && index < document.Elements.Count ? document.Elements[index] : null;
        (XamlElement Owner, XamlElement Menu)? flyout = null;
        var open = new List<XamlElement>();
        for (XamlElement? e = selected; e is not null; e = e.Parent)
        {
            if (e.LocalName == "MenuFlyoutSubItem" && (e != selected || e.Elements.Any(c => !c.IsPropertyElement)))
            {
                open.Insert(0, e);
            }

            if (flyout is null && e.LocalName == "MenuFlyout" && e.Parent is { IsPropertyElement: true } property
                && property.LocalName.EndsWith(".ContextFlyout", StringComparison.Ordinal) && property.Parent is { } menuOwner)
            {
                flyout = (menuOwner, e);
            }
        }

        // The owner itself selected: its flyout.
        if (flyout is null && selected is not null
            && selected.Elements.FirstOrDefault(c => c.IsPropertyElement && c.LocalName.EndsWith(".ContextFlyout", StringComparison.Ordinal))?.Elements.FirstOrDefault(c => c.LocalName == "MenuFlyout") is { } menu)
        {
            flyout = (selected, menu);
        }

        string key = flyout is { } f ? string.Join(',', new[] { f.Menu.Index }.Concat(open.Select(o => o.Index))) : string.Empty;
        if (key == menusShownFor)
        {
            return false;
        }

        bool closed = menuParts.Count > 0;
        CloseMenus();
        menusShownFor = key;
        if (flyout is not { } shown || load.Objects.GetValueOrDefault(shown.Owner.Index) is not VisualElement owner
            || LayoutCapture.ViewOf(owner) is not { Root: { } root } ownerView || owner.Handler?.MauiContext is not { } context)
        {
            // Nothing could be shown (the owner is not on the surface yet): asked again on the next selection.
            menusShownFor = string.Empty;
            return closed;
        }

        var layer = new AbsoluteLayout { InputTransparent = true };
        Rect at = ownerView.BoundsInRoot();
        View card = MenuCard(shown.Menu);
        AbsoluteLayout.SetLayoutBounds(card, new Rect(at.X, at.Bottom, -1, -1));
        layer.Add(card);
        menuOverlay = MgViewOverlay.Show(root, layer, context, isModal: false);
        layout();
        foreach (XamlElement submenu in open)
        {
            // A submenu opens to the right of its item's row (the overlay covers the window: root coordinates).
            if (menuParts.TryGetValue(submenu.Index, out View? row) && LayoutCapture.ViewOf(row) is { Root: not null } rowView)
            {
                Rect bounds = rowView.BoundsInRoot();
                View inner = MenuCard(submenu);
                AbsoluteLayout.SetLayoutBounds(inner, new Rect(bounds.Right, bounds.Y, -1, -1));
                layer.Add(inner);
                layout();
            }
        }

        MenuPath = selected is null ? null : XamlTextQueries.PathOf(selected);
        return true;
    }

    /// <summary>Closes the open menus: their elements are no longer on the surface.</summary>
    public void CloseMenus()
    {
        menuOverlay?.Close();
        menuOverlay = null;
        menuParts.Clear();
        menusShownFor = string.Empty;
        MenuPath = null;
    }

    /// <summary>Shows the menus of the element at a path again (after a reload).</summary>
    public void ShowMenusAt(int[] path, Action layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (XamlTextQueries.AtPath(Model.Document, path) is { } element)
        {
            ShowMenusFor(element.Index, layout);
        }
    }

    /// <summary>The layout of a shown menu element: its stand-in's bounds and the flyout object's type.</summary>
    internal IEnumerable<HostElementLayout> MenuLayouts(Func<int, int> parentOf)
    {
        foreach ((int index, View part) in menuParts.OrderBy(p => p.Key))
        {
            if (LayoutCapture.ViewOf(part) is not { Root: not null } view)
            {
                continue;
            }

            Rect bounds = view.BoundsInRoot();
            yield return new HostElementLayout
            {
                Index = index,
                ParentIndex = parentOf(index),
                TypeName = load.Objects.GetValueOrDefault(index)?.GetType().Name ?? Model.Document.Elements[index].LocalName,
                X = bounds.X,
                Y = bounds.Y,
                Width = bounds.Width,
                Height = bounds.Height,
                Margin = [0, 0, 0, 0],
                Container = HostContainerKind.None,
                InMenu = true,
            };
        }
    }

    // A card of a menu: a row per item (a MenuFlyoutItem's text, a separator line, a submenu's text and arrow).
    private View MenuCard(XamlElement menu)
    {
        var rows = new VerticalStackLayout();
        foreach (XamlElement item in menu.Elements.Where(e => !e.IsPropertyElement))
        {
            object? instance = load.Objects.GetValueOrDefault(item.Index);
            View row = instance switch
            {
                MenuFlyoutSeparator => new ContentView { Padding = new Thickness(8, 4), Content = new BoxView { HeightRequest = 1, Color = Color.FromArgb("#cccccc") } },
                MenuFlyoutSubItem sub => MenuRow(sub.Text, submenu: true),
                MenuFlyoutItem entry => MenuRow(entry.Text, submenu: false),
                _ => MenuRow(item.LocalName, submenu: false),
            };
            menuParts[item.Index] = row;
            rows.Add(row);
        }

        var card = new Border
        {
            BackgroundColor = Colors.White,
            Stroke = Color.FromArgb("#a0a0a0"),
            StrokeThickness = 1,
            Padding = new Thickness(0, 4),
            MinimumWidthRequest = 160,
            MinimumHeightRequest = 12,
            Content = rows,
        };
        // The flyout is its card; a submenu's element is its row in the menu above, which keeps standing for it.
        menuParts.TryAdd(menu.Index, card);
        return card;
    }

    private static View MenuRow(string? text, bool submenu) => new Grid
    {
        Padding = new Thickness(12, 6),
        ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
        Children =
        {
            new Label { Text = text ?? string.Empty, FontSize = 14, TextColor = Colors.Black },
            new Label { Text = submenu ? "›" : string.Empty, FontSize = 14, TextColor = Colors.Black, Margin = new Thickness(16, 0, 0, 0) }.Column(1),
        },
    };
}

internal static class MenuViewExtensions
{
    // Grid.SetColumn as an expression.
    public static T Column<T>(this T view, int column)
        where T : BindableObject
    {
        Grid.SetColumn(view, column);
        return view;
    }
}
