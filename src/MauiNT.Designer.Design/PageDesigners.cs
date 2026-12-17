// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;

namespace MauiNT.Designer.Design;

/// <summary>
/// The designers of MAUI's page roots (M6): Shell, TabbedPage, FlyoutPage and the pages' toolbar and menu bar items.
/// What the surface shows of a page root (the current Shell item, the shown tab, the open flyout) follows the
/// selection, as a WPF TabControl shows the selected TabItem; it is design-time view state and never written to the
/// source.
/// </summary>
public static class PageRootDesign
{
    /// <summary>The live object and its MAUI parents, from the object up to (and with) the first page root.</summary>
    /// <param name="value">The object.</param>
    /// <returns>The chain.</returns>
    public static IEnumerable<Element> Chain(object? value)
    {
        for (Element? e = value as Element; e is not null; e = e.Parent)
        {
            yield return e;
        }
    }

    /// <summary>Whether a Shell item is the item MAUI makes for a MenuItem written in a Shell (a flyout row).</summary>
    /// <param name="item">The item.</param>
    /// <returns>True for a menu item's.</returns>
    public static bool IsMenuShellItem(ShellItem item) => item?.GetType().Name == "MenuShellItem";

    /// <summary>
    /// Shows a Shell content, section or item: it becomes the current one of its section, item and Shell. Returns whether
    /// anything changed.
    /// </summary>
    /// <param name="element">A ShellContent, ShellSection or ShellItem.</param>
    /// <returns>Whether the Shell shows something else.</returns>
    public static bool Show(Element element)
    {
        bool changed = false;
        for (Element? e = element; e is not null and not Shell; e = e.Parent)
        {
            switch (e)
            {
                case ShellContent content when content.Parent is ShellSection section && section.CurrentItem != content:
                    section.CurrentItem = content;
                    changed = true;
                    break;
                case ShellSection section when section.Parent is ShellItem item && item.CurrentItem != section:
                    item.CurrentItem = section;
                    changed = true;
                    break;
                case ShellItem item when item.Parent is Shell shell && shell.CurrentItem != item && !IsMenuShellItem(item):
                    shell.CurrentItem = item;
                    changed = true;
                    break;
            }
        }

        return changed;
    }

    /// <summary>Opens or closes a Shell's flyout on the surface (only a flyout that slides over the page).</summary>
    /// <param name="shell">The Shell.</param>
    /// <param name="open">Whether it is open.</param>
    /// <returns>Whether it changed.</returns>
    public static bool SetFlyoutOpen(Shell shell, bool open)
    {
        ArgumentNullException.ThrowIfNull(shell);
        if (shell.FlyoutBehavior != Microsoft.Maui.FlyoutBehavior.Flyout || shell.FlyoutIsPresented == open)
        {
            return false;
        }

        shell.FlyoutIsPresented = open;
        return true;
    }

    /// <summary>Opens or closes a FlyoutPage's flyout on the surface, when it is not docked beside the detail.</summary>
    /// <param name="page">The FlyoutPage.</param>
    /// <param name="open">Whether it is open.</param>
    /// <returns>Whether it changed.</returns>
    public static bool SetFlyoutOpen(FlyoutPage page, bool open)
    {
        ArgumentNullException.ThrowIfNull(page);
        if (page.IsPresented == open || page is IFlyoutPageController { CanChangeIsPresented: false })
        {
            return false;
        }

        try
        {
            page.IsPresented = open;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // docked (split): always shown
        }
    }

    /// <summary>Whether an element is in a Shell's flyout: a flyout item or menu item, or inside its header, footer or content.</summary>
    /// <param name="shell">The Shell.</param>
    /// <param name="value">The selected object.</param>
    /// <returns>True in the flyout.</returns>
    public static bool InFlyout(Shell shell, object? value)
    {
        ArgumentNullException.ThrowIfNull(shell);
        if (value is MenuItem and not MenuFlyoutItem)
        {
            return true;
        }

        if (value is ShellItem item && item is not TabBar && Shell.GetFlyoutItemIsVisible(item))
        {
            return true;
        }

        return Chain(value).Any(e => ReferenceEquals(e, shell.FlyoutHeader) || ReferenceEquals(e, shell.FlyoutFooter) || ReferenceEquals(e, shell.FlyoutContent));
    }

    /// <summary>Moves an element one place up or down among its parent's content (one undo step of the caller's scope).</summary>
    /// <param name="item">The element.</param>
    /// <param name="delta">-1 up, +1 down.</param>
    public static void Move(ModelItem item, int delta)
    {
        ArgumentNullException.ThrowIfNull(item);
        ModelItem parent = item.Parent ?? throw new InvalidOperationException("The root element cannot be moved.");
        int index = parent.Content.IndexOf(item);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= parent.Content.Count)
        {
            throw new InvalidOperationException(delta < 0 ? $"{item.ItemType.Name} is first already." : $"{item.ItemType.Name} is last already.");
        }

        parent.Content.Insert(target, item);
    }

    /// <summary>Whether an element can move up (or down) among its parent's content.</summary>
    /// <param name="item">The element.</param>
    /// <param name="delta">-1 up, +1 down.</param>
    /// <returns>True when it can.</returns>
    public static bool CanMove(ModelItem item, int delta)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Parent is not { } parent)
        {
            return false;
        }

        int index = parent.Content.IndexOf(item);
        return index >= 0 && index + delta >= 0 && index + delta < parent.Content.Count;
    }

    /// <summary>
    /// A title for a new element not used by its siblings yet: the stem numbered by how many siblings of its type there
    /// are with it ("Tab 2" for a second Tab), the next free number when that one is taken.
    /// </summary>
    /// <param name="item">The new element, in its parent already.</param>
    /// <param name="stem">The stem.</param>
    /// <param name="property">The property the titles are in.</param>
    /// <returns>The title.</returns>
    public static string NewTitle(ModelItem item, string stem, string property = "Title")
    {
        ArgumentNullException.ThrowIfNull(item);
        IReadOnlyList<ModelItem> siblings = SiblingsOf(item);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (ModelItem sibling in siblings)
        {
            if (sibling != item && sibling.Properties[property].SourceText is { } text)
            {
                used.Add(text);
            }
        }

        for (int n = Math.Max(1, siblings.Count(s => s.ItemType == item.ItemType)); ; n++)
        {
            string title = $"{stem} {n}";
            if (!used.Contains(title))
            {
                return title;
            }
        }
    }

    // The collection an element is in: its page's toolbar or menu bar items, else its parent's content.
    private static IReadOnlyList<ModelItem> SiblingsOf(ModelItem item)
    {
        if (item.Parent is not { } parent)
        {
            return [item];
        }

        string? collection = typeof(ToolbarItem).IsAssignableFrom(item.ItemType) ? "ToolbarItems" : typeof(MenuBarItem).IsAssignableFrom(item.ItemType) ? "MenuBarItems" : null;
        if (collection is not null && typeof(Page).IsAssignableFrom(parent.ItemType) && parent.Properties[collection].Collection.IndexOf(item) >= 0)
        {
            return parent.Properties[collection].Collection;
        }

        return parent.Content;
    }

    /// <summary>
    /// Adds a new element at the end of a parent's content, with a title: a ShellContent gets a ContentPage of its own
    /// (so the new tab shows a page right away), a FlyoutItem, TabBar or Tab a ShellContent.
    /// </summary>
    /// <param name="parent">The parent.</param>
    /// <param name="type">The new element's type.</param>
    /// <returns>The new element.</returns>
    public static ModelItem Add(ModelItem parent, Type type)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(type);
        ModelItem item = ModelFactory.CreateItem(parent.Context, type);
        parent.Content.Add(item);
        Populate(item);
        Select(item);
        return item;
    }

    /// <summary>Selects an element a command added: the designer selects it, and shows it, once the command is done.</summary>
    /// <param name="item">The element.</param>
    public static void Select(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        item.Context.Items.SetValue(new Extensibility.Selection([item]));
    }

    /// <summary>
    /// Gives a new page-root element (in its parent already) a title not used by its siblings, and what it needs to show
    /// something: a ShellContent a ContentPage, a FlyoutItem, TabBar or Tab a ShellContent; a menu or toolbar item a text.
    /// </summary>
    /// <param name="item">The new element.</param>
    public static void Populate(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Type type = item.ItemType;
        if (typeof(MenuFlyoutSeparator).IsAssignableFrom(type))
        {
            return;
        }

        if (typeof(MenuItem).IsAssignableFrom(type) || typeof(MenuBarItem).IsAssignableFrom(type))
        {
            string stem = typeof(MenuBarItem).IsAssignableFrom(type) ? "Menu" : typeof(ToolbarItem).IsAssignableFrom(type) || typeof(MenuFlyoutItem).IsAssignableFrom(type) ? "Item" : "Menu item";
            if (!item.Properties["Text"].IsSet)
            {
                item.Properties["Text"].SetValue(NewTitle(item, stem, "Text"));
            }

            return;
        }

        string? stemOfTitle = typeof(TabBar).IsAssignableFrom(type) ? null
            : typeof(Page).IsAssignableFrom(type) || typeof(ShellContent).IsAssignableFrom(type) ? "Page"
            : typeof(Tab).IsAssignableFrom(type) ? "Tab"
            : "Item";
        if (stemOfTitle is not null && !item.Properties["Title"].IsSet)
        {
            item.Properties["Title"].SetValue(NewTitle(item, stemOfTitle));
        }

        if (typeof(ShellContent).IsAssignableFrom(type) && item.Content.Count == 0 && !item.Properties["ContentTemplate"].IsSet)
        {
            ModelItem page = ModelFactory.CreateItem(item.Context, typeof(ContentPage));
            item.Content.Add(page);
            page.Properties["Title"].SetValue(item.Properties["Title"].SourceText ?? "Page");
        }
        else if (typeof(ShellGroupItem).IsAssignableFrom(type) && item.Content.Count == 0)
        {
            Add(item, typeof(ShellContent));
        }
    }

    /// <summary>
    /// Converts a Tab into a FlyoutItem of its own: it becomes a FlyoutItem (its contents, title, icon and route stay)
    /// placed in the Shell after the item it was in.
    /// </summary>
    /// <param name="tab">The Tab.</param>
    public static void ConvertToFlyoutItem(ModelItem tab)
    {
        ArgumentNullException.ThrowIfNull(tab);
        if (tab.Parent is not { } owner || owner.Parent is not { } shell || !typeof(Shell).IsAssignableFrom(shell.ItemType))
        {
            throw new InvalidOperationException("Only a Tab in a FlyoutItem or TabBar of a Shell becomes a FlyoutItem.");
        }

        int at = shell.Content.IndexOf(owner) + 1;
        shell.Content.Insert(at, tab);
        tab.ChangeType(typeof(FlyoutItem));
    }
}

/// <summary>
/// Shell (M6): selecting a ShellContent, a Tab or a FlyoutItem (or anything on its page) shows it on the surface;
/// selecting a flyout item, a menu item or something in the flyout's header, footer or content opens the flyout, and
/// selecting anything else of the Shell closes it. The source is unchanged.
/// </summary>
public sealed class ShellSelection : SelectionBehavior
{
    /// <inheritdoc/>
    public override bool OnSelectionWithin(ModelItem item, ModelItem selected)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(selected);
        if (item.GetCurrentValue() is not Shell shell || item == selected)
        {
            return false;
        }

        object? value = selected.GetCurrentValue();
        bool changed = false;
        if (ShownBy(item, selected) is { } shown)
        {
            changed |= PageRootDesign.Show(shown);
        }

        changed |= PageRootDesign.SetFlyoutOpen(shell, PageRootDesign.InFlyout(shell, value));
        return changed;
    }

    // The Shell content, section or item that shows the selection: the nearest one around it in the document (a page
    // inside a ShellContent, or a page MAUI wrapped in one), else among its live parents.
    private static Element? ShownBy(ModelItem shell, ModelItem selected)
    {
        for (ModelItem? m = selected; m is not null && m != shell; m = m.Parent)
        {
            switch (m.GetCurrentValue())
            {
                case BaseShellItem item:
                    return item;
                case Page { Parent: ShellContent content }:
                    return content;
            }
        }

        return PageRootDesign.Chain(selected.GetCurrentValue()).FirstOrDefault(e => e is BaseShellItem);
    }
}

/// <summary>TabbedPage (M6): selecting a page (or anything on it) shows its tab; the source is unchanged.</summary>
public sealed class TabbedPageSelection : SelectionBehavior
{
    /// <inheritdoc/>
    public override bool OnSelectionWithin(ModelItem item, ModelItem selected)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(selected);
        if (item.GetCurrentValue() is not TabbedPage tabbed || item == selected)
        {
            return false;
        }

        Page? page = null;
        for (ModelItem? m = selected; m is not null && m != item && page is null; m = m.Parent)
        {
            page = m.Parent == item ? m.GetCurrentValue() as Page : null;
        }

        page ??= PageRootDesign.Chain(selected.GetCurrentValue()).OfType<Page>().FirstOrDefault(p => p.Parent == tabbed);
        if (page is null || !tabbed.Children.Contains(page) || tabbed.CurrentPage == page)
        {
            return false;
        }

        tabbed.CurrentPage = page;
        return true;
    }
}

/// <summary>
/// FlyoutPage (M6): selecting the flyout page (or anything on it) opens the flyout on the surface, selecting the detail
/// closes it (a flyout docked beside the detail is always shown); the source is unchanged.
/// </summary>
public sealed class FlyoutPageSelection : SelectionBehavior
{
    /// <inheritdoc/>
    public override bool OnSelectionWithin(ModelItem item, ModelItem selected)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(selected);
        if (item.GetCurrentValue() is not FlyoutPage page || item == selected)
        {
            return false;
        }

        var chain = new List<object?>();
        for (ModelItem? m = selected; m is not null && m != item; m = m.Parent)
        {
            chain.Add(m.GetCurrentValue());
        }

        chain.AddRange(PageRootDesign.Chain(selected.GetCurrentValue()));
        return chain.Contains(page.Flyout) ? PageRootDesign.SetFlyoutOpen(page, true)
            : chain.Contains(page.Detail) && PageRootDesign.SetFlyoutOpen(page, false);
    }
}

/// <summary>Smart-tag actions of a Shell (M6): the flyout shown open or closed, its behavior, and new items.</summary>
public sealed class ShellActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        yield return new DesignerActionHeader("Shell");
        bool open = item.GetCurrentValue() is Shell { FlyoutIsPresented: true };
        yield return new DesignerActionMethod("Flyout open in designer", e =>
        {
            if (e.GetCurrentValue() is Shell shell)
            {
                PageRootDesign.SetFlyoutOpen(shell, !shell.FlyoutIsPresented);
            }
        })
        {
            Description = open
                ? "On: the flyout is shown open while designing. Click to close it on the surface; the source keeps its FlyoutIsPresented."
                : "Off: click to show the flyout open while designing (a flyout that slides over the page); the source keeps its FlyoutIsPresented.",
        };
        yield return new DesignerActionProperty("FlyoutBehavior", PropertyIdentifier.Of("FlyoutBehavior"));
        yield return new DesignerActionMethod("Add FlyoutItem", e => PageRootDesign.Add(e, typeof(FlyoutItem))) { Description = "Adds a FlyoutItem with a page." };
        yield return new DesignerActionMethod("Add TabBar", e => PageRootDesign.Add(e, typeof(TabBar))) { Description = "Adds a TabBar with a page." };
        yield return new DesignerActionMethod("Add MenuItem", e => PageRootDesign.Add(e, typeof(MenuItem))) { Description = "Adds a menu item to the flyout." };
    }
}

/// <summary>
/// Smart-tag actions of Shell's items, sections and contents (M6): new tabs and pages, moving up and down, and turning a
/// Tab into a FlyoutItem.
/// </summary>
public sealed class ShellItemActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Type type = item.ItemType;
        yield return new DesignerActionHeader(type.Name);
        yield return new DesignerActionProperty("Title", PropertyIdentifier.Of("Title"));
        yield return new DesignerActionProperty("Route", PropertyIdentifier.Of("Route"));
        if (typeof(ShellItem).IsAssignableFrom(type))
        {
            if (typeof(FlyoutItem).IsAssignableFrom(type))
            {
                yield return new DesignerActionProperty("FlyoutDisplayOptions", PropertyIdentifier.Of("FlyoutDisplayOptions"));
            }

            yield return new DesignerActionMethod("Add Tab", e => PageRootDesign.Add(e, typeof(Tab))) { Description = "Adds a Tab with a page." };
            yield return new DesignerActionMethod("Add ShellContent", e => PageRootDesign.Add(e, typeof(ShellContent))) { Description = "Adds a page." };
        }
        else if (typeof(ShellSection).IsAssignableFrom(type))
        {
            yield return new DesignerActionMethod("Add ShellContent", e => PageRootDesign.Add(e, typeof(ShellContent))) { Description = "Adds a page: a top tab." };
            if (item.Parent?.Parent is { } shell && typeof(Shell).IsAssignableFrom(shell.ItemType))
            {
                yield return new DesignerActionMethod("Convert to FlyoutItem", PageRootDesign.ConvertToFlyoutItem) { Description = "Makes the Tab a FlyoutItem of the Shell." };
            }
        }

        foreach (DesignerAction move in MoveActions.For(item))
        {
            yield return move;
        }
    }
}

/// <summary>Move up and Move down among the parent's content (M6: tabs, flyout items, pages, toolbar items).</summary>
public static class MoveActions
{
    /// <summary>The actions an element has: those that apply where it is.</summary>
    /// <param name="item">The element.</param>
    /// <returns>The actions.</returns>
    public static IEnumerable<DesignerAction> For(ModelItem item)
    {
        if (PageRootDesign.CanMove(item, -1))
        {
            yield return new DesignerActionMethod("Move up", e => PageRootDesign.Move(e, -1)) { Description = "Moves it before the one before it." };
        }

        if (PageRootDesign.CanMove(item, +1))
        {
            yield return new DesignerActionMethod("Move down", e => PageRootDesign.Move(e, +1)) { Description = "Moves it after the one after it." };
        }
    }
}

/// <summary>Smart-tag actions of a MenuItem in a Shell's flyout and of toolbar items (M6).</summary>
public sealed class MenuItemActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        yield return new DesignerActionHeader(item.ItemType.Name);
        yield return new DesignerActionProperty("Text", PropertyIdentifier.Of("Text"));
        if (typeof(ToolbarItem).IsAssignableFrom(item.ItemType))
        {
            yield return new DesignerActionProperty("Order", PropertyIdentifier.Of("Order"));
        }

        foreach (DesignerAction move in MoveActions.For(item))
        {
            yield return move;
        }
    }
}

/// <summary>Smart-tag actions of a TabbedPage (M6): a new page (a tab).</summary>
public sealed class TabbedPageActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        yield return new DesignerActionHeader("Tabbed page");
        yield return new DesignerActionMethod("Add page", e => PageRootDesign.Add(e, typeof(ContentPage))) { Description = "Adds a ContentPage: a tab." };
        yield return new DesignerActionProperty("BarBackgroundColor", PropertyIdentifier.Of("BarBackgroundColor"));
    }
}

/// <summary>Smart-tag actions of a FlyoutPage (M6): the flyout shown open or closed, and its layout behavior.</summary>
public sealed class FlyoutPageActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        yield return new DesignerActionHeader("Flyout page");
        yield return new DesignerActionMethod("Flyout open in designer", e =>
        {
            if (e.GetCurrentValue() is FlyoutPage page)
            {
                PageRootDesign.SetFlyoutOpen(page, !page.IsPresented);
            }
        })
        {
            Description = "Shows the flyout open or closed while designing (when it is not docked beside the detail); the source keeps its IsPresented.",
        };
        yield return new DesignerActionProperty("FlyoutLayoutBehavior", PropertyIdentifier.Of("FlyoutLayoutBehavior"));
    }
}

/// <summary>
/// Smart-tag actions of a page (M6): toolbar items and menu bar items, and, for a page that is a tab of a TabbedPage,
/// moving it.
/// </summary>
public sealed class PageActions : ActionProvider
{
    /// <inheritdoc/>
    public override IEnumerable<DesignerAction> GetActions(ModelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        yield return new DesignerActionHeader("Page");
        yield return new DesignerActionProperty("Title", PropertyIdentifier.Of("Title"));
        yield return new DesignerActionMethod("Add ToolbarItem", e => AddTo(e, "ToolbarItems", typeof(ToolbarItem))) { Description = "Adds a toolbar item to the navigation bar." };
        yield return new DesignerActionMethod("Add MenuBarItem", e => AddTo(e, "MenuBarItems", typeof(MenuBarItem))) { Description = "Adds a menu to the window's menu bar." };
        if (item.Parent is { } parent && typeof(TabbedPage).IsAssignableFrom(parent.ItemType))
        {
            foreach (DesignerAction move in MoveActions.For(item))
            {
                yield return move;
            }
        }
    }

    /// <summary>Adds an item with a text to one of a page's collections (ToolbarItems, MenuBarItems).</summary>
    /// <param name="page">The page.</param>
    /// <param name="property">The collection.</param>
    /// <param name="type">The item's type.</param>
    /// <returns>The new item.</returns>
    public static ModelItem AddTo(ModelItem page, string property, Type type)
    {
        ArgumentNullException.ThrowIfNull(page);
        ModelItem added = ModelFactory.CreateItem(page.Context, type);
        page.Properties[property].Collection.Add(added);
        PageRootDesign.Populate(added);
        PageRootDesign.Select(added);
        return added;
    }
}

/// <summary>
/// The context menu of Shell's elements and of pages (M6): the same commands as their smart tags (add, move, convert),
/// and Open Page, which opens the XAML of the page a ShellContent's template (or a page element) names in its designer.
/// </summary>
public sealed class PageRootMenu : ContextMenuProvider
{
    /// <summary>The designer command of Open Page; the surface host makes it <c>openFile:&lt;path&gt;</c>.</summary>
    public const string OpenPageCommand = "openPage";

    /// <inheritdoc/>
    public override IEnumerable<MenuAction> GetItems(IReadOnlyList<ModelItem> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.Count != 1)
        {
            yield break;
        }

        ModelItem item = selection[0];
        Type type = item.ItemType;
        if (typeof(Shell).IsAssignableFrom(type))
        {
            yield return new MenuAction("Flyout Open in Designer", items => ToggleFlyout(items[0])) { Checked = item.GetCurrentValue() is Shell { FlyoutIsPresented: true } };
            yield return new MenuAction("Add FlyoutItem", items => PageRootDesign.Add(items[0], typeof(FlyoutItem)));
            yield return new MenuAction("Add TabBar", items => PageRootDesign.Add(items[0], typeof(TabBar)));
            yield return new MenuAction("Add MenuItem", items => PageRootDesign.Add(items[0], typeof(MenuItem)));
            yield break;
        }

        if (typeof(ShellItem).IsAssignableFrom(type))
        {
            yield return new MenuAction("Add Tab", items => PageRootDesign.Add(items[0], typeof(Tab)));
            yield return new MenuAction("Add ShellContent", items => PageRootDesign.Add(items[0], typeof(ShellContent)));
        }
        else if (typeof(ShellSection).IsAssignableFrom(type))
        {
            yield return new MenuAction("Add ShellContent", items => PageRootDesign.Add(items[0], typeof(ShellContent)));
            yield return new MenuAction("Convert to FlyoutItem", items => PageRootDesign.ConvertToFlyoutItem(items[0]))
            {
                Enabled = item.Parent?.Parent is { } shell && typeof(Shell).IsAssignableFrom(shell.ItemType),
            };
        }
        else if (typeof(ShellContent).IsAssignableFrom(type) || (typeof(Page).IsAssignableFrom(type) && !typeof(ContentPage).Equals(type) && type.Namespace?.StartsWith("Microsoft.Maui", StringComparison.Ordinal) != true))
        {
            yield return new MenuAction("Open Page") { DesignerCommand = OpenPageCommand, Enabled = typeof(Page).IsAssignableFrom(type) || item.Properties["ContentTemplate"].IsSet };
        }
        else if (typeof(TabbedPage).IsAssignableFrom(type))
        {
            yield return new MenuAction("Add Page", items => PageRootDesign.Add(items[0], typeof(ContentPage)));
            yield break;
        }
        else if (typeof(FlyoutPage).IsAssignableFrom(type))
        {
            yield return new MenuAction("Flyout Open in Designer", items => ToggleFlyout(items[0])) { Checked = item.GetCurrentValue() is FlyoutPage { IsPresented: true } };
            yield break;
        }
        else if (!(typeof(BaseShellItem).IsAssignableFrom(type) || typeof(MenuItem).IsAssignableFrom(type) || IsTab(item)))
        {
            yield break;
        }

        yield return new MenuAction("Move Up", items => PageRootDesign.Move(items[0], -1)) { Enabled = PageRootDesign.CanMove(item, -1) };
        yield return new MenuAction("Move Down", items => PageRootDesign.Move(items[0], +1)) { Enabled = PageRootDesign.CanMove(item, +1) };
    }

    private static bool IsTab(ModelItem item) => typeof(Page).IsAssignableFrom(item.ItemType) && item.Parent is { } parent && typeof(TabbedPage).IsAssignableFrom(parent.ItemType);

    private static void ToggleFlyout(ModelItem item)
    {
        switch (item.GetCurrentValue())
        {
            case Shell shell:
                PageRootDesign.SetFlyoutOpen(shell, !shell.FlyoutIsPresented);
                break;
            case FlyoutPage page:
                PageRootDesign.SetFlyoutOpen(page, !page.IsPresented);
                break;
        }
    }
}

/// <summary>
/// Where children go in Shell, its items and sections, and a TabbedPage (M6): a Shell takes FlyoutItems, TabBars, Tabs,
/// ShellContents, pages and MenuItems (MAUI wraps what is not an item); an item takes Tabs, ShellContents and pages; a
/// section ShellContents and pages; a TabbedPage pages. They are placed in order: a dragged tab or flyout row goes
/// before the first sibling (tab or row) whose centre is past the drop point, along the bar or list it is shown in.
/// </summary>
public sealed class PageRootParentAdapter : ParentAdapter
{
    /// <inheritdoc/>
    public override bool CanParent(ModelItem parent, Type childType)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(childType);
        Type type = parent.ItemType;
        bool page = typeof(TemplatedPage).IsAssignableFrom(childType) && !typeof(Shell).IsAssignableFrom(childType);
        if (typeof(Shell).IsAssignableFrom(type))
        {
            return typeof(ShellItem).IsAssignableFrom(childType) || typeof(ShellSection).IsAssignableFrom(childType) || typeof(ShellContent).IsAssignableFrom(childType)
                || (typeof(MenuItem).IsAssignableFrom(childType) && !typeof(MenuFlyoutItem).IsAssignableFrom(childType) && !typeof(ToolbarItem).IsAssignableFrom(childType)) || page;
        }

        if (typeof(ShellItem).IsAssignableFrom(type))
        {
            return typeof(ShellSection).IsAssignableFrom(childType) || typeof(ShellContent).IsAssignableFrom(childType) || page;
        }

        if (typeof(ShellSection).IsAssignableFrom(type))
        {
            return typeof(ShellContent).IsAssignableFrom(childType) || page;
        }

        if (typeof(TabbedPage).IsAssignableFrom(type))
        {
            return typeof(Page).IsAssignableFrom(childType) && !typeof(Shell).IsAssignableFrom(childType);
        }

        return false;
    }

    /// <inheritdoc/>
    public override int GetInsertionIndex(ModelItem parent, ModelItem? child, Point position)
    {
        ArgumentNullException.ThrowIfNull(parent);
        ModelItem[] others = [.. parent.Content.Where(c => c != child)];

        // The siblings shown where the child is: in the same bar (a row of tabs) or the same list (a column of rows).
        // Tabs and rows are small; what a current item shows (its page area) is not a place to drop between.
        Rect? own = child?.View?.Bounds is { Width: > 0, Height: > 0 } b ? b : null;
        var headers = new List<(int Index, Rect Bounds)>();
        for (int i = 0; i < others.Length; i++)
        {
            if (others[i].View?.Bounds is { Width: > 0, Height: > 0 and <= 120 } bounds)
            {
                headers.Add((i, bounds));
            }
        }

        bool horizontal = own is { } o
            ? headers.Any(h => Math.Abs(h.Bounds.Y - o.Y) < 1 && Math.Abs(h.Bounds.Height - o.Height) < 1)
            : headers.Count > 1 && Math.Abs(headers[0].Bounds.Y - headers[1].Bounds.Y) < 1;
        IEnumerable<(int Index, Rect Bounds)> line = own is { } at
            ? headers.Where(h => horizontal ? Math.Abs(h.Bounds.Y - at.Y) < 1 : Math.Abs(h.Bounds.X - at.X) < 1)
            : headers;
        int last = -1;
        foreach ((int index, Rect bounds) in line)
        {
            if (horizontal ? position.X < bounds.X + (bounds.Width / 2) : position.Y < bounds.Y + (bounds.Height / 2))
            {
                return index;
            }

            last = index;
        }

        return last >= 0 ? last + 1 : others.Length;
    }
}

/// <summary>A ShellContent takes one page, while it has none (no page inside, no ContentTemplate).</summary>
public sealed class ShellContentParentAdapter : ParentAdapter
{
    /// <inheritdoc/>
    public override bool CanParent(ModelItem parent, Type childType)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return typeof(TemplatedPage).IsAssignableFrom(childType) && !typeof(Shell).IsAssignableFrom(childType)
            && parent.Content.Count == 0 && !parent.Properties["ContentTemplate"].IsSet && !parent.Properties["Content"].IsSet;
    }
}

/// <summary>
/// The items of a Shell, a Shell item or a Shell section (M6): FlyoutItems, TabBars and MenuItems in a Shell, Tabs and
/// ShellContents in an item, ShellContents in a section. A new FlyoutItem, TabBar or Tab gets a page of its own, as the
/// smart tag's Add does; the typed text is its title (a MenuItem's text).
/// </summary>
public sealed class ShellItemsEditor : CollectionEditor
{
    /// <inheritdoc/>
    public override string Title => "Items";

    /// <inheritdoc/>
    protected override string DefaultName => "Item";

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => ItemTypes(owner)[0];

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return typeof(Shell).IsAssignableFrom(owner.ItemType) ? [typeof(FlyoutItem), typeof(TabBar), typeof(Tab), typeof(ShellContent), typeof(MenuItem)]
            : typeof(ShellItem).IsAssignableFrom(owner.ItemType) ? [typeof(Tab), typeof(ShellContent)]
            : [typeof(ShellContent)];
    }

    /// <inheritdoc/>
    protected override string? TextProperty(Type type) => typeof(MenuItem).IsAssignableFrom(type) ? "Text" : typeof(TabBar).IsAssignableFrom(type) ? null : "Title";

    /// <inheritdoc/>
    protected override void AddItem(ModelItem owner, ModelItemCollection items, Type type, string text)
    {
        ModelItem item = PageRootDesign.Add(owner, type);
        if (TextProperty(type) is { } property)
        {
            item.Properties[property].SetValue(text);
        }
    }
}

/// <summary>A TabbedPage's pages (M6): ContentPages, or the project's pages; the typed text is the page's title.</summary>
public sealed class TabbedPageChildrenEditor : CollectionEditor
{
    /// <inheritdoc/>
    public override string Title => "Children";

    /// <inheritdoc/>
    protected override string DefaultName => "Page";

    /// <inheritdoc/>
    protected override Type DefaultItemType(ModelItem owner) => typeof(ContentPage);

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> ItemTypes(ModelItem owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        ItemTypeCatalog? catalog = owner.Context.Services.GetService<ItemTypeCatalog>();
        return [.. new[] { typeof(ContentPage), typeof(NavigationPage) }
            .Concat((catalog?.ProjectTypes ?? []).Where(t => typeof(Page).IsAssignableFrom(t) && !typeof(Shell).IsAssignableFrom(t)))
            .Distinct()];
    }
}

/// <summary>A page's toolbar items (M6): the typed text is the item's Text.</summary>
public sealed class ToolbarItemsEditor : PropertyCollectionEditor
{
    /// <inheritdoc/>
    protected override string PropertyName => "ToolbarItems";

    /// <inheritdoc/>
    protected override string DefaultName => "Item";

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> Types => [typeof(ToolbarItem)];
}

/// <summary>A page's menu bar items (M6): the menus of the window's menu bar; the typed text is the menu's Text.</summary>
public sealed class MenuBarItemsEditor : PropertyCollectionEditor
{
    /// <inheritdoc/>
    protected override string PropertyName => "MenuBarItems";

    /// <inheritdoc/>
    protected override string DefaultName => "Menu";

    /// <inheritdoc/>
    protected override IReadOnlyList<Type> Types => [typeof(MenuBarItem)];
}

/// <summary>
/// The defaults of page-root elements dropped from the toolbox (M6): a title or text, and for Shell's items a page to
/// show (see <see cref="PageRootDesign.Populate(ModelItem)"/>).
/// </summary>
public sealed class PageRootInitializer : DefaultInitializer
{
    /// <inheritdoc/>
    public override void InitializeDefaults(ModelItem item) => PageRootDesign.Populate(item);
}

/// <summary>A menu bar menu or a submenu takes menu items, submenus and separators (M6).</summary>
public sealed class MenuParentAdapter : ParentAdapter
{
    /// <inheritdoc/>
    public override bool CanParent(ModelItem parent, Type childType)
    {
        ArgumentNullException.ThrowIfNull(childType);
        return typeof(MenuFlyoutItem).IsAssignableFrom(childType) || typeof(MenuFlyoutSeparator).IsAssignableFrom(childType);
    }
}

/// <summary>
/// The route editor of Shell's elements (M6): every FlyoutItem, TabBar, Tab and ShellContent of the Shell with its route,
/// indented as the Shell nests them, so the routes are seen and changed together. A route typed (Enter or leaving the
/// box) is one undo step; an emptied box removes the route. The line below says which routes are used twice or are not a
/// single path segment, as the problems list does.
/// </summary>
public sealed class ShellRoutesEditor : DialogPropertyValueEditor
{
    // Two lines per element, its name above its route box, so the editor fits VS Code's ~290 px side bar too.
    private const double RowHeight = 54;

    /// <inheritdoc/>
    public override string Title => "Routes";

    /// <inheritdoc/>
    public override Size DialogSize => new(280, 440);

    /// <summary>The Shell's elements that have routes, in document order, with how deep each is nested.</summary>
    /// <param name="shell">The Shell (or any element: its root is used).</param>
    /// <returns>The elements.</returns>
    public static IReadOnlyList<(ModelItem Item, int Depth)> Routable(ModelItem shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        var result = new List<(ModelItem, int)>();
        void Walk(ModelItem item, int depth)
        {
            foreach (ModelItem child in item.Content)
            {
                if (typeof(BaseShellItem).IsAssignableFrom(child.ItemType))
                {
                    result.Add((child, depth));
                    Walk(child, depth + 1);
                }
            }
        }

        Walk(shell.Root, 0);
        return result;
    }

    /// <summary>What is wrong with the routes: those used twice, and those that are not one path segment; null when nothing.</summary>
    /// <param name="items">The elements.</param>
    /// <returns>The text, or null.</returns>
    public static string? Problems(IEnumerable<ModelItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        string[] routes = [.. items.Select(i => i.Properties["Route"].SourceText).OfType<string>()];
        string[] twice = [.. routes.Where(r => r.Length > 0).GroupBy(r => r, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key)];
        string[] invalid = [.. routes.Where(r => string.IsNullOrWhiteSpace(r) || r.IndexOfAny(['/', '\\', ' ']) >= 0)];
        var parts = new List<string>();
        if (twice.Length > 0)
        {
            parts.Add($"Used twice: {string.Join(", ", twice)}.");
        }

        if (invalid.Length > 0)
        {
            parts.Add($"Not one path segment: {string.Join(", ", invalid.Select(r => $"'{r}'"))}.");
        }

        return parts.Count == 0 ? null : string.Join(" ", parts);
    }

    /// <inheritdoc/>
    public override View CreateDialogContent(PropertyValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        ModelItem owner = value.Property.Parent;
        IReadOnlyList<(ModelItem Item, int Depth)> items = Routable(owner);
        AbsoluteLayout surface = EditorParts.Surface(DialogSize.Width, DialogSize.Height);
        var rows = new AbsoluteLayout { WidthRequest = DialogSize.Width - 16, HeightRequest = Math.Max(1, items.Count * RowHeight), HorizontalOptions = LayoutOptions.Start, VerticalOptions = LayoutOptions.Start };
        for (int i = 0; i < items.Count; i++)
        {
            (ModelItem item, int depth) = items[i];
            string? title = item.Properties["Title"].SourceText;
            Label name = EditorParts.Label(new string(' ', depth * 4) + (title is null ? item.ItemType.Name : $"{item.ItemType.Name}: {title}"));
            name.WidthRequest = DialogSize.Width - 28;
            name.LineBreakMode = Microsoft.Maui.LineBreakMode.TailTruncation;
            name.FontAttributes = item == owner ? FontAttributes.Bold : FontAttributes.None;
            EditorParts.Place(rows, name, 0, (i * RowHeight) + 4);
            Entry route = EditorParts.Box(DialogSize.Width - 44 - (depth * 8), item.Properties["Route"].SourceText ?? string.Empty);
            route.AutomationId = $"route-{i}";
            void Commit()
            {
                string typed = route.Text?.Trim() ?? string.Empty;
                if (typed == (item.Properties["Route"].SourceText ?? string.Empty))
                {
                    return;
                }

                using ModelEditingScope scope = item.BeginEdit("Set route");
                if (typed.Length == 0)
                {
                    item.Properties["Route"].ClearValue();
                }
                else
                {
                    item.Properties["Route"].SetValue(typed);
                }

                scope.Complete();
            }

            route.Completed += (_, _) => Commit();
            route.Unfocused += (_, _) => Commit();
            EditorParts.Place(rows, route, 16 + (depth * 8), (i * RowHeight) + 24);
        }

        var scroll = new ScrollView { Content = rows, WidthRequest = DialogSize.Width - 8, HeightRequest = DialogSize.Height - 52 };
        EditorParts.Place(surface, scroll, 8, 8);
        Label status = EditorParts.Label(items.Count == 0 ? "The Shell has no items yet." : Problems(items.Select(i => i.Item)) ?? "Every route is unique.");
        status.WidthRequest = DialogSize.Width - 16;
        status.HeightRequest = 36;
        status.LineBreakMode = Microsoft.Maui.LineBreakMode.WordWrap;
        EditorParts.Place(surface, status, 8, DialogSize.Height - 40);
        return surface;
    }
}
