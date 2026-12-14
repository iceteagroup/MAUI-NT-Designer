// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model;

/// <summary>
/// Visual Studio's Edit Additional Templates (Phase 16q) as MAUI has them: the DataTemplates of an items view (its
/// ItemTemplate and EmptyViewTemplate, and a CollectionView's HeaderTemplate and FooterTemplate) and of a ListView (its
/// ItemTemplate, whose cells are ViewCells, HeaderTemplate and FooterTemplate). Edit a Copy and Create Empty write them
/// as resources with <see cref="CreateStyleResource"/>.
/// </summary>
public sealed partial class DesignCommands
{
    /// <summary>
    /// The template properties Edit Additional Templates offers for a type, in menu order: <c>ItemTemplate</c> and
    /// <c>EmptyViewTemplate</c> for an ItemsView (CollectionView, CarouselView), then <c>HeaderTemplate</c> and
    /// <c>FooterTemplate</c> for a StructuredItemsView (CollectionView); <c>ItemTemplate</c>, <c>HeaderTemplate</c> and
    /// <c>FooterTemplate</c> for a ListView (its ItemTemplate makes cells: a ViewCell's view is edited).
    /// </summary>
    /// <param name="type">The element's type.</param>
    /// <returns>The properties; empty for other types.</returns>
    public static string[] AdditionalTemplates(Type type)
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

        return [.. result];
    }
}
