// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Extensibility.Interaction;
using MauiNT.Designer.Extensibility.Model;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Design;

/// <summary>
/// Visual Studio's Edit Additional Templates submenu (Phase 16q), as a context menu provider (Phase 16r): one
/// submenu per template property of the element (<see cref="PropertiesOf"/>), each with Edit
/// Current, Edit a Copy… and Create Empty…. The entries are the designer's own commands
/// (<c>additional:Property:current|copy|empty</c>), which the client runs: they open the resource dialog or the template
/// scope. Disabled when the element has none, or for several elements.
/// </summary>
public sealed class AdditionalTemplatesMenu : ContextMenuProvider
{
    /// <summary>The submenu's title.</summary>
    public const string Title = "Edit Additional Templates";

    /// <summary>Visual Studio's titles of the template properties.</summary>
    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>
    {
        ["ItemTemplate"] = "Edit Generated Items (ItemTemplate)",
        ["EmptyViewTemplate"] = "Edit Empty View (EmptyViewTemplate)",
        ["HeaderTemplate"] = "Edit Header (HeaderTemplate)",
        ["FooterTemplate"] = "Edit Footer (FooterTemplate)",
        ["FlyoutHeaderTemplate"] = "Edit Flyout Header (FlyoutHeaderTemplate)",
        ["FlyoutFooterTemplate"] = "Edit Flyout Footer (FlyoutFooterTemplate)",
        ["FlyoutContentTemplate"] = "Edit Flyout Content (FlyoutContentTemplate)",
        ["MenuItemTemplate"] = "Edit Menu Items (MenuItemTemplate)",
    };

    /// <summary>
    /// The template properties of a type, in menu order: <c>ItemTemplate</c> and <c>EmptyViewTemplate</c> for an
    /// ItemsView (CollectionView, CarouselView), then <c>HeaderTemplate</c> and <c>FooterTemplate</c> for a
    /// StructuredItemsView (CollectionView); <c>ItemTemplate</c>, <c>HeaderTemplate</c> and <c>FooterTemplate</c> for a
    /// ListView, as the designer's commands have them; the flyout's templates for a Shell (M6).
    /// </summary>
    /// <param name="type">The element's type.</param>
    /// <returns>The properties; empty for other types.</returns>
    public static string[] PropertiesOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var result = new List<string>();
        if (typeof(ItemsView).IsAssignableFrom(type))
        {
            result.AddRange(["ItemTemplate", "EmptyViewTemplate"]);
        }

        if (typeof(StructuredItemsView).IsAssignableFrom(type))
        {
            result.AddRange(["HeaderTemplate", "FooterTemplate"]);
        }

#pragma warning disable CS0618 // ListView is obsolete in MAUI, but pages still use it
        if (typeof(ListView).IsAssignableFrom(type))
#pragma warning restore CS0618
        {
            result.AddRange(["ItemTemplate", "HeaderTemplate", "FooterTemplate"]);
        }

        if (typeof(Shell).IsAssignableFrom(type))
        {
            // The flyout's templates (M6): its header, footer and content, and the rows of its items and menu items.
            result.AddRange(["FlyoutHeaderTemplate", "FlyoutFooterTemplate", "FlyoutContentTemplate", "ItemTemplate", "MenuItemTemplate"]);
        }

        return [.. result];
    }

    /// <inheritdoc/>
    public override IEnumerable<MenuAction> GetItems(IReadOnlyList<ModelItem> selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        string[] properties = selection.Count == 1 ? PropertiesOf(selection[0].ItemType) : [];
        var menu = new MenuAction(Title) { Enabled = properties.Length > 0 };
        foreach (string property in properties)
        {
            var submenu = new MenuAction(Labels.GetValueOrDefault(property, property));
            submenu.Children.Add(new MenuAction("Edit Current") { DesignerCommand = $"additional:{property}:current" });
            submenu.Children.Add(new MenuAction("Edit a Copy…") { DesignerCommand = $"additional:{property}:copy" });
            submenu.Children.Add(new MenuAction("Create Empty…") { DesignerCommand = $"additional:{property}:empty" });
            menu.Children.Add(submenu);
        }

        yield return menu;
    }
}
