// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui.Platform.MauiGraphics;
using Microsoft.Maui.Platform.MauiGraphics.Controls;
using Microsoft.Maui.Platform.MauiGraphics.Handlers;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// The elements of page roots that MAUI NT draws as chrome rather than as views of their own (M6): Shell's items,
/// sections and contents (a flyout row, a tab, or the area they show), menu items in the flyout, a page's toolbar items
/// (their buttons in the navigation bar) and menu bar items (their titles), and the pages of a TabbedPage (their tabs).
/// Each is laid out at what stands for it on the surface, so it is selected there and listed in the outline; one that
/// nothing shows (a flyout item while the flyout is closed, a SearchHandler) is laid out empty: the outline still lists
/// it and selecting it there shows it. Call on the UI thread, with the window laid out.
/// </summary>
internal static class PageParts
{
    /// <summary>A part: where it is in the window, and whether it is drawn above the page (an open flyout).</summary>
    internal readonly record struct Part(Rect Bounds, bool Above);

    /// <summary>
    /// The element a live object stands for, as its index: itself, or for an item MAUI made around a page or a content
    /// (implicit conversions), the element inside it; a menu item's flyout row stands for the MenuItem; -1 for none.
    /// </summary>
    /// <param name="load">The load.</param>
    /// <param name="intoPages">Whether a ShellContent MAUI made around a page stands for the page (not for chrome: the page has a view of its own).</param>
    public static Func<object?, int> Indexer(LoadedDocument load, bool intoPages = false)
    {
        var indexOf = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        int count = load.Document?.Elements.Count ?? 0;
        foreach ((int index, object instance) in load.Objects)
        {
            if (index < count)
            {
                indexOf.TryAdd(instance, index);
            }
        }

        return element =>
        {
            for (object? e = element; e is not null;)
            {
                if (indexOf.TryGetValue(e, out int index))
                {
                    return index;
                }

                e = e switch
                {
                    ShellItem item when MenuItemOf(item) is { } menu => menu,
                    ShellItem item => item.Items.Count == 1 ? item.Items[0] : null,
                    ShellSection section => section.Items.Count == 1 ? section.Items[0] : null,
                    ShellContent content when intoPages => content.Content as Page,
                    _ => null,
                };
            }

            return -1;
        };
    }

    /// <summary>The MenuItem of the item MAUI makes for a MenuItem written in a Shell (MenuShellItem is internal), or null.</summary>
    public static MenuItem? MenuItemOf(ShellItem item) =>
        item.GetType().GetProperty("MenuItem", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)?.GetValue(item) as MenuItem;

    /// <summary>The parts of a load's page roots by element index.</summary>
    public static Dictionary<int, Part> Capture(LoadedDocument load)
    {
        var parts = new Dictionary<int, Part>();
        if (load.Document is not { } document)
        {
            return parts;
        }

        Func<object?, int> IndexOf = Indexer(load);

        void Add(object? element, Rect bounds, bool above = false)
        {
            int index = IndexOf(element);
            if (index >= 0 && (!parts.TryGetValue(index, out Part known) || known.Bounds.IsEmpty || known.Bounds.Width <= 0))
            {
                parts[index] = new Part(bounds, above);
            }
        }

        MgRoot? root = load.Page.Handler?.PlatformView is MgView pageView ? pageView.Root : null;
        foreach (object instance in load.Objects.Values)
        {
            switch (instance)
            {
                case Shell shell when shell.Handler?.PlatformView is MgShellView view && view.Root is not null:
                    ShellParts(shell, view, Add);
                    break;
                case TabbedPage tabbed when tabbed.Handler?.PlatformView is MgTabbedView view && view.Root is not null:
                    MgTabBar bar = view.TabBar;
                    Rect barBounds = bar.BoundsInRoot();
                    for (int i = 0; i < tabbed.Children.Count; i++)
                    {
                        if (tabbed.Children[i] != tabbed.CurrentPage && bar.IsVisible)
                        {
                            Add(tabbed.Children[i], Offset(bar.TabBounds(i), barBounds));
                        }
                    }

                    break;
                case FlyoutPage { Flyout: { } flyoutPage } flyout when flyout.Handler?.PlatformView is MgFlyoutView view && view.Root is not null
                    && LayoutCapture.ViewOf(flyoutPage) is not { Root: not null }:
                    Add(flyoutPage, Rect.Zero);
                    break;
            }
        }

        // Toolbar items: their buttons in the navigation bars on the surface.
        MgNavigationBar[] bars = root is null ? [] : [.. Descendants(root.Content).OfType<MgNavigationBar>().Where(b => b.IsVisible)];
        foreach (ToolbarItem item in load.Objects.Values.OfType<ToolbarItem>())
        {
            MgView? button = bars.Select(b => b.ToolbarItemView(item)).FirstOrDefault(v => v is { IsVisible: true });
            Add(item, button?.BoundsInRoot() ?? Rect.Zero);
        }

        // Menu bar items: their titles in the window's menu bar.
        if (root?.MenuBar is { IsVisible: true } menuBar)
        {
            Rect barBounds = menuBar.BoundsInRoot();
            for (int i = 0; i < menuBar.Items.Count; i++)
            {
                Add(menuBar.Items[i], Offset(menuBar.TitleBounds(i), barBounds));
            }
        }

        foreach (object instance in load.Objects.Values)
        {
            if (instance is MenuBarItem or SearchHandler or BaseShellItem or ToolbarItem or MenuItem && instance is not MenuFlyoutItem and not MenuFlyoutSubItem)
            {
                Add(instance, Rect.Zero);
            }
        }

        return parts;
    }

    // Shell: flyout rows (when the flyout shows), tabs (bottom: the current item's sections; top: the current section's
    // contents), and the area the current item, section and content show.
    private static void ShellParts(Shell shell, MgShellView view, Action<object?, Rect, bool> add)
    {
        bool open = shell.FlyoutIsPresented && view.Pane is { IsOverlay: true, IsVisible: true };
        if (view.Pane.IsVisible && view.Items.IsVisible)
        {
            Rect list = view.Items.BoundsInRoot();
            foreach (Element element in ((IShellController)shell).GenerateFlyoutGrouping().SelectMany(g => g))
            {
                if (view.Items.RowBounds(element) is { } row && Offset(row, list).Intersect(list) is { Width: > 0, Height: > 0 } shown)
                {
                    add(element, shown, true);
                }
            }
        }

        ShellItem? item = shell.CurrentItem;
        ShellSection? section = item?.CurrentItem;
        if (item is not null && view.BottomTabs.IsVisible)
        {
            Rect bar = view.BottomTabs.BoundsInRoot();
            IReadOnlyList<ShellSection> sections = ((IShellItemController)item).GetItems();
            for (int i = 0; i < sections.Count; i++)
            {
                add(sections[i], Offset(view.BottomTabs.TabBounds(i), bar), false);
            }
        }

        // The current content is its top tab and the page it shows (a click on the page selects it), the others their
        // top tabs, above it (unless an open flyout is above them all).
        Rect page = view.PageHost.BoundsInRoot();
        if (section is not null && view.TopTabs.IsVisible)
        {
            Rect bar = view.TopTabs.BoundsInRoot();
            IReadOnlyList<ShellContent> contents = ((IShellSectionController)section).GetItems();
            for (int i = 0; i < contents.Count; i++)
            {
                Rect tab = Offset(view.TopTabs.TabBounds(i), bar);
                bool current = contents[i] == section.CurrentItem;
                add(contents[i], current ? Union(tab, page) : tab, !current && !open);
            }
        }

        // What the current item, section and content show: below the navigation bar, with their tabs.
        Rect main = view.Main.BoundsInRoot();
        double top = view.Bar.IsVisible ? view.Bar.BoundsInRoot().Bottom : main.Top;
        add(item, new Rect(main.X, top, main.Width, Math.Max(0, main.Bottom - top)), false);
        add(section, view.TopTabs.IsVisible ? Union(view.TopTabs.BoundsInRoot(), page) : page, false);
        add(section?.CurrentItem, page, false);
    }

    /// <summary>Whether a view is inside an open Shell or FlyoutPage flyout that slides over the page.</summary>
    public static bool InOpenFlyout(MgView view)
    {
        for (MgView? v = view.Parent; v is not null; v = v.Parent)
        {
            if (v is MgFlyoutPane { IsOverlay: true, IsVisible: true })
            {
                return true;
            }
        }

        return false;
    }

    private static Rect Offset(Rect rect, Rect origin) => new(origin.X + rect.X, origin.Y + rect.Y, rect.Width, rect.Height);

    private static Rect Union(Rect a, Rect b)
    {
        double left = Math.Min(a.Left, b.Left);
        double top = Math.Min(a.Top, b.Top);
        return new Rect(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
    }

    private static IEnumerable<MgView> Descendants(MgView? view)
    {
        if (view is null)
        {
            yield break;
        }

        yield return view;
        foreach (MgView child in view.Children)
        {
            foreach (MgView d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    /// <summary>Whether an object is one of the chrome's (laid out by <see cref="Capture"/>) rather than a view.</summary>
    public static bool IsPart(object instance) =>
        instance is BaseShellItem or ToolbarItem or MenuBarItem or SearchHandler or Page || (instance is MenuItem && instance is not MenuFlyoutItem and not MenuFlyoutSubItem);

    /// <summary>How a part takes children, as the server's placement adapters know them.</summary>
    public static HostContainerKind ContainerOf(object instance) => instance switch
    {
        // A menu takes its items (B17: a MenuFlyoutItem added from the toolbox goes into the selected menu).
        Shell or ShellItem or ShellSection or TabbedPage or MenuBarItem => HostContainerKind.Panel,
        ShellContent => HostContainerKind.Content,
        _ => HostContainerKind.None,
    };
}
